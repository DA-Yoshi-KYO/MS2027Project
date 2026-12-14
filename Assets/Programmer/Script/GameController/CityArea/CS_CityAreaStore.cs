using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/* ================================================
 *
 * ================================================
 * 制作者：秋野翔太
 * ------------------------------------------------
 * 2026-12-14 | 初回作成
 * ================================================ */

// ========================================
/*
 * メモ
 * ・街の地区(CityArea01 などのシーン)を読み込んで、置く場所(CS_CityAreaSlot)に付ける
 * ・地区のシーンは読み込んだら中身を取り出し、空になったシーンは消す(地区は、置く場所のシーンの物になる)
 * ・次のシーンでも同じ街を使う時は、KeepAll で地区を外して持ち越す(読み込み直さないので速い)
 *   持ち越している間は、非アクティブにして DontDestroyOnLoad に置く(ロード画面に映らない)
 *   次のシーン(Single)の読み込みで使われなかった地区は消す
 * ・持ち越すのは、ロード画面(CS_LoadingController)と、マルチのシーンの切り替え(NetworkSceneManager の Load)の時
 * ・ロード画面では PreloadRoutine で、足りない地区を先に1つずつ読み込む(止まる時間を地区ごとに分ける)
 * ・それ以外で地区が無い時は、置く場所の Awake で読み込む(1フレーム遅れて出る)
 * ・エディタでは、Play用の軽い地区のシーンがあれば、そちらを読む(CSED_CityAreaLite)
 */
// ========================================

/// <summary>
/// 街の地区のシーンを読み込み、置く場所に付ける。シーンの切り替えをまたいで持ち越す。
/// </summary>
public static class CS_CityAreaStore
{
    // Play用の軽い地区のシーン名の後ろに付く文字(エディタだけ)
    public const string liteSuffix = "_Lite";

    // 持ち越している地区(シーン名 → 地区の一番上)
    private static readonly Dictionary<string, GameObject> _held = new Dictionary<string, GameObject>();

    // 今ある置く場所と、地区を待っている置く場所
    private static readonly HashSet<CS_CityAreaSlot> _slots = new HashSet<CS_CityAreaSlot>();
    private static readonly List<CS_CityAreaSlot> _waiting = new List<CS_CityAreaSlot>();

    // 読み込み中の地区のシーン名
    private static readonly HashSet<string> _loading = new HashSet<string>();

    private static bool _isHooked;
    private static NetworkSceneManager _networkSceneManager;

#if UNITY_EDITOR
    /// <summary>
    /// エディタだけ: 地区のシーン名から、Play用の軽い地区のシーンのパスを返す(使えなければ null)。CSED_CityAreaLite が入れる。
    /// </summary>
    public static System.Func<string, string> editorLiteScenePath;
#endif

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        _held.Clear();
        _slots.Clear();
        _waiting.Clear();
        _loading.Clear();
        _networkSceneManager = null;

        if (_isHooked)
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            _isHooked = false;
        }
    }

    // =========================================================
    // 置く場所から呼ぶ
    // =========================================================

    /// <summary>
    /// 置く場所に地区を付ける。持ち越した地区があればそれを使い、無ければ読み込む。
    /// </summary>
    public static void Attach(CS_CityAreaSlot slot)
    {
        Hook();
        HookNetwork();
        _slots.Add(slot);

        string sceneName = slot.sceneName;

        if (string.IsNullOrEmpty(sceneName))
        {
            Debug.LogWarning($"[CS_CityAreaStore] {slot.name} に地区のシーン名がありません。");
            return;
        }

        if (_held.TryGetValue(sceneName, out GameObject held))
        {
            _held.Remove(sceneName);

            if (held != null)
            {
                slot.SetArea(held);
                return;
            }
        }

        _waiting.Add(slot);

        // 編集中に、地区のシーンを一緒に開いたまま Play した時は、それを使う
        if (TryTakeLoadedScene(sceneName))
        {
            return;
        }

        if (!_loading.Contains(sceneName))
        {
            LoadNow(sceneName);
        }
    }

    public static void Forget(CS_CityAreaSlot slot)
    {
        _slots.Remove(slot);
        _waiting.Remove(slot);
    }

    // =========================================================
    // ロード画面・シーンの切り替えから呼ぶ
    // =========================================================

    /// <summary>
    /// 今の置く場所から地区を外して、次のシーンへ持ち越す。
    /// </summary>
    public static void KeepAll()
    {
        foreach (CS_CityAreaSlot slot in _slots)
        {
            if (slot == null || slot.area == null)
            {
                continue;
            }

            Hold(slot.sceneName, slot.TakeArea());
        }
    }

    /// <summary>
    /// 持ち越していない地区を、1つずつ読み込んで持ち越す(ロード画面で使う)。
    /// onProgress には 0〜1 の進み具合を渡す。
    /// </summary>
    public static IEnumerator PreloadRoutine(IReadOnlyList<string> sceneNames, System.Action<float> onProgress)
    {
        Hook();

        for (int i = 0; i < sceneNames.Count; i++)
        {
            string sceneName = sceneNames[i];

            if (string.IsNullOrEmpty(sceneName) || _held.ContainsKey(sceneName))
            {
                continue;
            }

            if (!_loading.Contains(sceneName))
            {
                AsyncOperation operation = LoadAsync(sceneName);

                while (operation != null && !operation.isDone)
                {
                    onProgress?.Invoke((i + operation.progress) / sceneNames.Count);
                    yield return null;
                }
            }

            // 読み込んだ後、地区を取り出すまで待つ(OnSceneLoaded)
            while (_loading.Contains(sceneName))
            {
                yield return null;
            }
        }

        onProgress?.Invoke(1f);
    }

    // =========================================================
    // 読み込み
    // =========================================================

    private static void Hook()
    {
        if (_isHooked)
        {
            return;
        }

        _isHooked = true;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    // マルチでシーンを切り替える時(Single)に、地区を持ち越す
    private static void HookNetwork()
    {
        NetworkManager networkManager = NetworkManager.Singleton;

        if (networkManager == null || networkManager.SceneManager == null || networkManager.SceneManager == _networkSceneManager)
        {
            return;
        }

        _networkSceneManager = networkManager.SceneManager;
        _networkSceneManager.OnSceneEvent += OnNetworkSceneEvent;
    }

    private static void OnNetworkSceneEvent(SceneEvent sceneEvent)
    {
        NetworkManager networkManager = NetworkManager.Singleton;

        if (sceneEvent.SceneEventType != SceneEventType.Load || sceneEvent.LoadSceneMode != LoadSceneMode.Single ||
            networkManager == null || sceneEvent.ClientId != networkManager.LocalClientId)
        {
            return;
        }

        KeepAll();
    }

    // すぐに読み込む(このフレームの終わりに読み込まれる)
    private static void LoadNow(string sceneName)
    {
        _loading.Add(sceneName);

#if UNITY_EDITOR
        string litePath = editorLiteScenePath?.Invoke(sceneName);

        if (litePath != null)
        {
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(litePath, new LoadSceneParameters(LoadSceneMode.Additive));
            return;
        }
#endif

        SceneManager.LoadScene(sceneName, LoadSceneMode.Additive);
    }

    private static AsyncOperation LoadAsync(string sceneName)
    {
        _loading.Add(sceneName);

#if UNITY_EDITOR
        string litePath = editorLiteScenePath?.Invoke(sceneName);

        if (litePath != null)
        {
            return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(litePath, new LoadSceneParameters(LoadSceneMode.Additive));
        }
#endif

        AsyncOperation operation = SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Additive);

        if (operation == null)
        {
            _loading.Remove(sceneName);
            Debug.LogError($"[CS_CityAreaStore] 地区のシーン {sceneName} を読み込めません(Build Settings を確認してください)。");
        }

        return operation;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        string sceneName = ToAreaSceneName(scene.name);

        if (_loading.Remove(sceneName))
        {
            Deliver(sceneName, TakeRoot(scene));
            SceneManager.UnloadSceneAsync(scene);
            return;
        }

        // 次のシーン(Single)で使われなかった地区は消す(置く場所の Awake は、これより先に呼ばれる)
        if (mode == LoadSceneMode.Single)
        {
            ReleaseHeld();
        }
    }

    // 編集中に一緒に開いていた地区のシーンから、地区を取り出す
    private static bool TryTakeLoadedScene(string sceneName)
    {
        Scene scene = SceneManager.GetSceneByName(sceneName);

        if (!scene.IsValid() || !scene.isLoaded)
        {
            return false;
        }

        Deliver(sceneName, TakeRoot(scene));
        SceneManager.UnloadSceneAsync(scene);
        return true;
    }

    // 地区を待っている置く場所に付ける。待っている場所が無ければ持ち越す
    private static void Deliver(string sceneName, GameObject root)
    {
        if (root == null)
        {
            return;
        }

        for (int i = 0; i < _waiting.Count; i++)
        {
            CS_CityAreaSlot slot = _waiting[i];

            if (slot == null || slot.sceneName != sceneName)
            {
                continue;
            }

            _waiting.RemoveAt(i);
            slot.SetArea(root);
            return;
        }

        Hold(sceneName, root);
    }

    private static void Hold(string sceneName, GameObject root)
    {
        if (_held.TryGetValue(sceneName, out GameObject old) && old != null && old != root)
        {
            Object.Destroy(old);
        }

        root.SetActive(false);
        root.transform.SetParent(null, false);
        Object.DontDestroyOnLoad(root);
        _held[sceneName] = root;
    }

    private static void ReleaseHeld()
    {
        foreach (GameObject root in _held.Values)
        {
            if (root != null)
            {
                Object.Destroy(root);
            }
        }

        _held.Clear();
    }

    // 地区のシーンの一番上の物を1つにまとめて返す(ふつうは1つだけ)
    private static GameObject TakeRoot(Scene scene)
    {
        GameObject[] roots = scene.GetRootGameObjects();

        if (roots.Length == 0)
        {
            Debug.LogWarning($"[CS_CityAreaStore] 地区のシーン {scene.name} が空です。");
            return null;
        }

        if (roots.Length == 1)
        {
            return roots[0];
        }

        var wrapper = new GameObject(ToAreaSceneName(scene.name));
        SceneManager.MoveGameObjectToScene(wrapper, scene);

        foreach (GameObject root in roots)
        {
            root.transform.SetParent(wrapper.transform, true);
        }

        return wrapper;
    }

    private static string ToAreaSceneName(string sceneName)
    {
        return sceneName.EndsWith(liteSuffix) ? sceneName.Substring(0, sceneName.Length - liteSuffix.Length) : sceneName;
    }
}
