#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// エディタで Play する時だけ使う「Play用の軽い地区」のシーンを作り、使う。
/// 地区のシーン(CityArea01 など)には建物の部品が約24万個あり、エディタでは読み込みに長くかかるため。
///
/// ・軽い地区は、地区のシーンから建物の部品(見た目)を抜いた物。当たり判定などは、そのまま残る
///   見た目は、Play開始時に「編集用の街」の結合したメッシュ(CSED_CityPreviewCache)を付ける
/// ・保存先は Assets/_LocalCache/CityAreaLite(Git に入らない。PCごとに作る)。ビルドには入らない
/// ・建物や地区のシーンが変わったら使わない(作り直すまで、元の地区のシーンを読み込む)
/// ・メニュー「Tools/建物/Play用の軽い地区を作る」(このPCで1回。建物が変わった時も押し直す)
/// ・メニュー「Tools/建物/Play用の軽い地区を使う」で、使うかどうかを切り替える
/// ・法線を8bitに縮めたメッシュなので、エディタのPlayだけ、見た目がわずかに違うことがある
/// </summary>
[InitializeOnLoad]
public class CSED_CityAreaLite : IProcessSceneWithReport
{
    private const string _liteFolder = "Assets/_LocalCache/CityAreaLite";
    private const string _hashFolder = "Library/CityAreaLite";
    private const string _menuBuild = "Tools/建物/Play用の軽い地区を作る";
    private const string _menuUse = "Tools/建物/Play用の軽い地区を使う";
    private const string _useKey = "CSED_CityAreaLite.use";

    // 確かめた結果(シーン名 → 軽い地区のパス。使えなければ null)。アセットが変わったら消す
    private static readonly Dictionary<string, string> _checked = new Dictionary<string, string>();

    private static bool isEnabled
    {
        get => EditorPrefs.GetBool(_useKey, true);
        set => EditorPrefs.SetBool(_useKey, value);
    }

    static CSED_CityAreaLite()
    {
        CS_CityAreaStore.editorLiteScenePath = GetLiteScenePath;
    }

    // ----------------------------------------
    // メニュー
    // ----------------------------------------

    [MenuItem(_menuBuild)]
    private static void BuildAll()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;

        string[] guids = AssetDatabase.FindAssets("t:Scene", new[] { CSED_CityAreaSplitter.sceneFolder });
        if (guids.Length == 0)
        {
            Debug.LogWarning($"[CityAreaLite] {CSED_CityAreaSplitter.sceneFolder} に地区のシーンがありません。");
            return;
        }

        double startTime = EditorApplication.timeSinceStartup;
        Directory.CreateDirectory(_liteFolder);
        Directory.CreateDirectory(_hashFolder);
        try
        {
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                EditorUtility.DisplayProgressBar("Play用の軽い地区を作る", path, (float)i / guids.Length);
                BuildOne(path);
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            _checked.Clear();
        }
        AssetDatabase.Refresh();
        double seconds = EditorApplication.timeSinceStartup - startTime;
        Debug.Log($"[CityAreaLite] Play用の軽い地区を {guids.Length} 個作りました({seconds:F1}秒)。");
    }

    [MenuItem(_menuUse)]
    private static void ToggleUse()
    {
        isEnabled = !isEnabled;
        _checked.Clear();
    }

    [MenuItem(_menuUse, true)]
    private static bool ToggleUseValidate()
    {
        Menu.SetChecked(_menuUse, isEnabled);
        return true;
    }

    // ----------------------------------------
    // 作る
    // ----------------------------------------

    private static void BuildOne(string sourcePath)
    {
        string sceneName = Path.GetFileNameWithoutExtension(sourcePath);
        Scene source = SceneManager.GetSceneByPath(sourcePath);
        bool isOpened = !source.isLoaded;
        if (isOpened) source = EditorSceneManager.OpenScene(sourcePath, OpenSceneMode.Additive);

        try
        {
            GameObject root = FindAreaRoot(source);
            CS_BuildingPartsRoot partsRoot = root != null ? root.GetComponentInChildren<CS_BuildingPartsRoot>(true) : null;
            if (partsRoot == null)
            {
                Debug.LogWarning($"[CityAreaLite] {sceneName} に建物の部品(CS_BuildingPartsRoot)がありません。");
                return;
            }

            // 見た目は編集用の街のメッシュを使うので、先に作っておく
            string key = CSED_CityPreview.GetKey(partsRoot);
            CSED_CityPreview.BuildData(partsRoot, key);

            Scene lite = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            GameObject copy = Object.Instantiate(root);
            SceneManager.MoveGameObjectToScene(copy, lite);
            copy.name = key;    // Play開始時に、この名前で編集用の街のメッシュを探す
            foreach (CS_BuildingPartsRoot parts in copy.GetComponentsInChildren<CS_BuildingPartsRoot>(true))
            {
                parts.gameObject.SetActive(true);
            }

            var sources = new List<MeshRenderer>();
            foreach (MeshRenderer renderer in copy.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (CSED_BuildingMeshCombiner.IsPart(renderer, true)) sources.Add(renderer);
            }
            var districts = new HashSet<Transform>();
            foreach (MeshRenderer renderer in sources) districts.Add(CSED_BuildingMeshCombiner.FindDistrict(renderer.transform));
            CSED_BuildingMeshCombiner.RemoveSources(sources);

            // 建物ごとのオブジェクトに分けて保存する(Play開始時に、結合したメッシュをこの下に付ける)
            foreach (Transform district in districts) new CSED_BuildingSplitter(district).MoveColliders();

            string litePath = GetLitePath(sceneName);
            EditorSceneManager.SaveScene(lite, litePath);
            EditorSceneManager.CloseScene(lite, true);
            File.WriteAllText(GetHashPath(sceneName), ComputeHash(sourcePath) + "\n" + key);
            Debug.Log($"[CityAreaLite] {sceneName}: 建物の部品 {sources.Count} 個を抜いて、{litePath} に保存しました。");
        }
        finally
        {
            if (isOpened) EditorSceneManager.CloseScene(source, true);
        }
    }

    private static GameObject FindAreaRoot(Scene scene)
    {
        foreach (GameObject rootObject in scene.GetRootGameObjects())
        {
            if ((rootObject.hideFlags & HideFlags.DontSave) == 0) return rootObject;
        }
        return null;
    }

    // ----------------------------------------
    // 使う
    // ----------------------------------------

    /// <summary>
    /// 地区のシーン名から、使える軽い地区のパスを返す(作っていない・古い・使わない設定なら null)。
    /// </summary>
    private static string GetLiteScenePath(string sceneName)
    {
        if (!isEnabled) return null;
        if (_checked.TryGetValue(sceneName, out string cached)) return cached;

        string result = CheckLiteScene(sceneName);
        _checked[sceneName] = result;
        return result;
    }

    private static string CheckLiteScene(string sceneName)
    {
        string litePath = GetLitePath(sceneName);
        string hashPath = GetHashPath(sceneName);
        if (!File.Exists(litePath) || !File.Exists(hashPath))
        {
            Debug.Log($"[CityAreaLite] {sceneName} のPlay用の軽い地区がありません。メニュー「{_menuBuild}」を押すと、エディタのPlayが速くなります。");
            return null;
        }

        string sourcePath = CSED_CityPreview.FindScenePath(sceneName);
        string[] lines = File.ReadAllLines(hashPath);
        if (sourcePath == null || lines.Length < 2 || lines[0] != ComputeHash(sourcePath))
        {
            Debug.LogWarning($"[CityAreaLite] {sceneName} の建物が、Play用の軽い地区を作った後に変わっています。元の地区を読み込みます(メニュー「{_menuBuild}」で作り直してください)。");
            return null;
        }
        if (CSED_CityPreviewCache.Load(lines[1]) == null)
        {
            Debug.LogWarning($"[CityAreaLite] {lines[1]} の編集用の街がありません。元の地区を読み込みます(メニュー「{_menuBuild}」で作り直してください)。");
            return null;
        }
        return litePath;
    }

    /// <summary>
    /// 地区のシーンと、使っているプレハブ・メッシュなどの状態をまとめた値(変わったら作り直す)。
    /// </summary>
    private static string ComputeHash(string scenePath)
    {
        string[] dependencies = AssetDatabase.GetDependencies(scenePath, true);
        System.Array.Sort(dependencies, System.StringComparer.Ordinal);
        var hash = new Hash128();
        foreach (string dependency in dependencies)
        {
            if (dependency.EndsWith(".cs")) continue;
            hash.Append(dependency);
            hash.Append(AssetDatabase.GetAssetDependencyHash(dependency).ToString());
        }
        return hash.ToString();
    }

    private static string GetLitePath(string sceneName) => $"{_liteFolder}/{sceneName}{CS_CityAreaStore.liteSuffix}.unity";

    private static string GetHashPath(string sceneName) => $"{_hashFolder}/{sceneName}.txt";

    // ----------------------------------------
    // Play開始時: 軽い地区に、編集用の街のメッシュを付ける
    // ----------------------------------------

    // 部品をオンにする処理(-10)と結合(0)の後に動く
    public int callbackOrder => 10;

    public void OnProcessScene(Scene scene, BuildReport report)
    {
        if (BuildPipeline.isBuildingPlayer || !scene.name.EndsWith(CS_CityAreaStore.liteSuffix)) return;

        foreach (GameObject rootObject in scene.GetRootGameObjects())
        {
            CSED_CityPreviewCache.Area area = CSED_CityPreviewCache.Load(rootObject.name);
            if (area == null)
            {
                Debug.LogWarning($"[CityAreaLite] {rootObject.name} の編集用の街がないので、{scene.name} の建物が見えません。");
                continue;
            }
            CSED_CityPreview.CreateRenderers(rootObject.transform, area, HideFlags.None, CSED_BuildingSplitter.FindBuildings(rootObject.transform));
        }
    }

    // アセットが変わったら、確かめ直す
    private class Watcher : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            _checked.Clear();
        }
    }
}
#endif
