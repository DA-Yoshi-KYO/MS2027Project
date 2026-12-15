/* ================================================
 *
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-04 | 初回作成
 * ================================================ */

/* ================================================
 *
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-04 | 初回作成
 * 2026-12-07 | シェーダーの事前準備、先読みを追加
 * 2026-12-13 | 秋野翔太: 読み込み中に画面が止まらないように直した
 *              ・シェーダーの準備を毎フレーム待たない(終わったら次を始める)
 *              ・Resources の先読みを、シーンの読み込みより先にする(後だと、切り替えまで進まない)
 *              ・ゲージに、シーン・シェーダー・先読みの進み具合をまとめて出す
 *              ・読み込み中だけ、裏の読み込みの優先度を上げる
 *              ・前のシーンを重ねたまま来た時は、ここで前のシーンを消す(CS_LoadingScreenKeeper.LoadLoadingScene)
 *              ・切り替えた後も、次のシーンが落ち着くまでロード画面を出しておく(CS_LoadingScreenKeeper)
 * 2026-12-14 | 秋野翔太: 街の地区(CityArea01 など)を、次のシーンより先に1つずつ読み込む(CS_CityAreaStore)
 *              ・前のシーンの地区は、読み込み直さずに持ち越す
 * ================================================ */

using System.Collections;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// ローディング画面の Controller
/// ・Model を生成して Presenter に渡す
/// ・次のシーンを裏で読み込む
/// ・読み込み中に、次を先読みする(すべて任意)
///     シェーダーの準備 / Resources のアセット / 音声 / プレハブのプール
/// ・次のシーンより先に、街の地区のシーンを1つずつ読み込む(止まる時間を地区ごとに分ける)
/// ・次の4つがそろったら、シーンを切り替える
///     1. シーンの読み込みが終わった
///     2. シェーダーの準備が終わった
///     3. 先読みが終わった
///     4. ゲージが満タンになった
/// </summary>
public class CS_LoadingController : MonoBehaviour
{
    // プールするプレハブと、その数
    [System.Serializable]
    private struct PoolEntry
    {
        public GameObject prefab;
        [Min(1)] public int count;
    }

    // =========================================================
    // 定数
    // =========================================================

    // 切り替えを止めている間、読み込みの進み具合は 0.9 で止まる
    private const float loadedProgress = 0.9f;

    // ゲージの中の割合(街の地区 / シーン / シェーダー / 先読み。合計 1)
    private const float _areaWeight = 0.35f;
    private const float _sceneWeight = 0.35f;
    private const float _shaderWeight = 0.2f;
    private const float _preloadWeight = 0.1f;

    // =========================================================
    // Inspector
    // =========================================================

    [Header("ローディングのPresenter(ゲージのオブジェクト)")]
    [SerializeField]
    private CS_UILoadingPresenter _presenter;

    [Header("読み込むシーン名(Build Settings への登録が必要)")]
    [SerializeField]
    private string _targetSceneName;

    [Header("先に読み込む街の地区のシーン(Build Settings への登録が必要)")]
    [Tooltip("次のシーンの CS_CityAreaSlot が使う地区。前のシーンから持ち越した地区は読み込まない")]
    [SerializeField]
    private string[] _cityAreaScenes = { "CityArea01", "CityArea02", "CityArea03" };

    [Header("ゲージの動き")]
    [Min(0.05f)]
    [SerializeField]
    private float _fillSpeed = 1f;

    [Min(0.01f)]
    [SerializeField]
    private float _maxStepSeconds = 0.05f;

    [Min(0f)]
    [SerializeField]
    private float _holdAfterFull = 0.3f;

    [Header("裏の読み込み")]
    [Tooltip("読み込み中だけ使う優先度。高いほど早く終わるが、1フレームに使う時間が増えて、画面の動きが粗くなる。" +
             "BelowNormal(初期値)は1フレーム約4ms、Normal は約10ms、High は約50ms")]
    [SerializeField]
    private ThreadPriority _loadingPriority = ThreadPriority.Normal;

    [Header("シェーダーの事前準備(任意)")]
    [SerializeField]
    private GraphicsStateCollection _shaderCollection;

    [Min(1)]
    [SerializeField]
    private int _warmUpPerFrame = 5;

    [Tooltip("シェーダーの準備をこの秒数以上待たない(終わらない時に、ずっと止まらないように)。" +
             "1回の長いフレームは 0.1 秒として数える")]
    [Min(1f)]
    [SerializeField]
    private float _maxShaderWaitSeconds = 30f;

    [Header("先読み(任意)")]
    [Tooltip("Resources フォルダ内のパス(拡張子なし)。例: Prefabs/Enemy")]
    [SerializeField]
    private string[] _resourcePaths;

    [Tooltip("先に読み込んでおく音声")]
    [SerializeField]
    private AudioClip[] _audioClips;

    [Tooltip("先に生成して、非表示で置いておくプレハブ")]
    [SerializeField]
    private PoolEntry[] _pools;

    [Tooltip("1フレームで生成する数。多いほど早いが、カクつきやすい")]
    [Min(1)]
    [SerializeField]
    private int _instantiatePerFrame = 2;

    [Header("切り替えた後")]
    [Tooltip("切り替えた後も、次のシーンが落ち着くまで、ロード画面を出しておく(最長この秒数)。0 ならすぐ消す")]
    [Min(0f)]
    [SerializeField]
    private float _keepAfterSwitchSeconds = 5f;

    [Header("診断")]
    [SerializeField]
    private bool _enableDebugLog = true;

    // =========================================================
    // 内部フィールド
    // =========================================================

    private CS_UILoadingModel _model;

    // 先読みが終わったか
    private bool _isPreloadDone;

    // 街の地区の読み込みの進み具合(0〜1)
    private float _areaProgress;

    // 先読みする物の数と、終わった数
    private int _preloadTotal;
    private int _preloadDone;

    // ログを出すまでの時間
    private float _logTimer;

    // シェーダーの準備(今進めている分)
    private JobHandle _warmUpHandle;
    private bool _isWarmingUp;
    private bool _isShaderGivenUp;
    private float _shaderWaitSeconds;

    // 元の読み込みの優先度(終わったら戻す)
    private ThreadPriority _originalPriority;
    private bool _isPriorityChanged;

    // =========================================================
    // 初期化
    // =========================================================

    private void Awake()
    {
        _model = new CS_UILoadingModel(_fillSpeed);
    }

    private void Start()
    {
        if (_presenter == null)
        {
            Debug.LogError("[CS_LoadingController] _presenterが未設定です。");
            return;
        }

        _presenter.BindModel(_model);

        // 前のシーンが残っている間も、ロード画面を手前に出す
        CS_LoadingScreenKeeper.BringCamerasToFront(gameObject.scene);

        // 読み込み中だけ、裏の読み込みを早くする
        _originalPriority = Application.backgroundLoadingPriority;
        Application.backgroundLoadingPriority = _loadingPriority;
        _isPriorityChanged = true;

        StartCoroutine(LoadRoutine());
    }

    // =========================================================
    // 先読み
    // =========================================================

    // 先読みする物の数(進み具合の計算用)
    private int CountPreloadItems()
    {
        int count = 0;

        if (_resourcePaths != null)
        {
            foreach (string path in _resourcePaths)
            {
                if (!string.IsNullOrEmpty(path))
                {
                    count++;
                }
            }
        }

        if (_audioClips != null)
        {
            foreach (AudioClip clip in _audioClips)
            {
                if (clip != null)
                {
                    count++;
                }
            }
        }

        if (_pools != null)
        {
            foreach (PoolEntry entry in _pools)
            {
                if (entry.prefab != null)
                {
                    count += entry.count;
                }
            }
        }

        return count;
    }

    private IEnumerator PreloadResourcesRoutine(CS_PreloadHolder holder)
    {
        if (_resourcePaths == null)
        {
            yield break;
        }

        // Resources のアセットを、1つずつ読み込む
        // (シーンの切り替えを止めている間は Resources.LoadAsync が終わらないので、シーンより先に読む)
        foreach (string path in _resourcePaths)
        {
            if (string.IsNullOrEmpty(path))
            {
                continue;
            }

            ResourceRequest request = Resources.LoadAsync<Object>(path);
            yield return request;

            _preloadDone++;

            if (request.asset == null)
            {
                Debug.LogWarning($"[CS_LoadingController] Resources に見つかりません: {path}");
                continue;
            }

            holder.Keep(request.asset);
        }
    }

    private IEnumerator PreloadRoutine(CS_PreloadHolder holder)
    {
        // 音声を、メモリに読み込む
        if (_audioClips != null)
        {
            foreach (AudioClip clip in _audioClips)
            {
                if (clip == null)
                {
                    continue;
                }

                clip.LoadAudioData();

                // 読み込みが終わるまで待つ
                while (clip.loadState == AudioDataLoadState.Loading)
                {
                    yield return null;
                }

                holder.Keep(clip);
                _preloadDone++;
            }
        }

        yield return PoolRoutine(holder);

        _isPreloadDone = true;
    }

    // プレハブを生成して、プールに入れる(1フレームの数を制限して、固まらないようにする)
    private IEnumerator PoolRoutine(CS_PreloadHolder holder)
    {
        if (_pools == null)
        {
            yield break;
        }

        int createdThisFrame = 0;

        foreach (PoolEntry entry in _pools)
        {
            for (int i = 0; entry.prefab != null && i < entry.count; i++)
            {
                holder.AddToPool(entry.prefab);
                _preloadDone++;
                createdThisFrame++;

                if (createdThisFrame < _instantiatePerFrame)
                {
                    continue;
                }

                createdThisFrame = 0;
                yield return null;
            }
        }
    }

    private float GetPreloadProgress()
    {
        if (_isPreloadDone || _preloadTotal <= 0)
        {
            return 1f;
        }

        return Mathf.Clamp01((float)_preloadDone / _preloadTotal);
    }

    // =========================================================
    // シェーダーの準備
    // =========================================================

    // 準備を少しずつ進める。前の分が終わるまで、次は始めない(終わるのを待って止まらないように)
    // 戻り値: 準備が終わったか
    private bool UpdateShaderWarmUp()
    {
        if (_shaderCollection == null || _isShaderGivenUp)
        {
            return true;
        }

        // 読み込みで1フレームが長くなっても、待つ時間を一気に使い切らないようにする
        _shaderWaitSeconds += Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        float elapsedSeconds = _shaderWaitSeconds;

        if (_isWarmingUp)
        {
            if (!_warmUpHandle.IsCompleted)
            {
                if (elapsedSeconds >= _maxShaderWaitSeconds)
                {
                    GiveUpShaderWarmUp();
                    return true;
                }

                return false;
            }

            _warmUpHandle.Complete();
            _isWarmingUp = false;
        }

        if (_shaderCollection.isWarmedUp)
        {
            return true;
        }

        if (elapsedSeconds >= _maxShaderWaitSeconds)
        {
            GiveUpShaderWarmUp();
            return true;
        }

        _warmUpHandle = _shaderCollection.WarmUpProgressively(_warmUpPerFrame);
        _isWarmingUp = true;

        // 待たずに、すぐ別のスレッドで動かし始める
        JobHandle.ScheduleBatchedJobs();

        return false;
    }

    private void GiveUpShaderWarmUp()
    {
        _isShaderGivenUp = true;

        Debug.LogWarning(
            $"[CS_LoadingController] シェーダーの準備が {_maxShaderWaitSeconds:F0} 秒で終わらないため、待たずに進めます。" +
            $"({_shaderCollection.completedWarmupCount}/{_shaderCollection.totalGraphicsStateCount})"
        );
    }

    private float GetShaderProgress()
    {
        if (_shaderCollection == null || _isShaderGivenUp || _shaderCollection.isWarmedUp)
        {
            return 1f;
        }

        int total = _shaderCollection.totalGraphicsStateCount;

        return total > 0 ? Mathf.Clamp01((float)_shaderCollection.completedWarmupCount / total) : 1f;
    }

    // =========================================================
    // シーンの読み込み
    // =========================================================

    private IEnumerator LoadRoutine()
    {
        if (string.IsNullOrEmpty(_targetSceneName) ||
            !Application.CanStreamedLevelBeLoaded(_targetSceneName))
        {
            Debug.LogError(
                "[CS_LoadingController] シーン名か Build Settings を確認してください: " +
                _targetSceneName
            );
            yield break;
        }

        float startTime = Time.realtimeSinceStartup;

        // 前のシーンの街の地区は、消さずに持ち越す
        CS_CityAreaStore.KeepAll();

        // 前のシーンを重ねたまま来た時は、ここで消す
        yield return UnloadOtherScenesRoutine();

        // 先読みしたものを残す入れ物
        CS_PreloadHolder holder = CS_PreloadHolder.GetOrCreate();
        _preloadTotal = CountPreloadItems();
        _preloadDone = 0;

        // Resources だけは、シーンの読み込みより先に終わらせる
        yield return PreloadResourcesRoutine(holder);

        // 街の地区を、1つずつ読み込む(その間も、ゲージと画面は動き続ける)
        yield return LoadCityAreasRoutine(startTime);

        AsyncOperation operation = SceneManager.LoadSceneAsync(_targetSceneName);

        if (operation == null)
        {
            Debug.LogError("[CS_LoadingController] 読み込みを始められませんでした。");
            yield break;
        }

        // 許可するまで、切り替えない
        operation.allowSceneActivation = false;

        // 音声・プールの先読みを、シーンの読み込みと同時に進める
        StartCoroutine(PreloadRoutine(holder));

        // 4つそろうまで待つ(その間も、ゲージと画面は動き続ける)
        while (!UpdateLoading(operation, Time.realtimeSinceStartup - startTime))
        {
            yield return null;
        }

        if (_holdAfterFull > 0f)
        {
            yield return new WaitForSecondsRealtime(_holdAfterFull);
        }

        if (_enableDebugLog)
        {
            Debug.Log(
                "[CS_LoadingController] 切り替えを許可します。 " +
                $"かかった時間={Time.realtimeSinceStartup - startTime:F2}s"
            );
        }

        // 切り替えた後も、ロード画面を出しておく(切り替え直後に止まる間、黒い画面にしないため)
        GameObject[] keptRoots = _keepAfterSwitchSeconds > 0f
            ? CS_LoadingScreenKeeper.KeepAcrossSwitch(gameObject.scene)
            : null;

        // 次のシーンでは、元の優先度に戻す(インゲームの読み込みの動きを変えないため)
        RestorePriority();

        operation.allowSceneActivation = true;

        if (keptRoots == null)
        {
            yield break;
        }

        // 切り替わるまで待ってから、次のシーンが落ち着くまで出しておく(このオブジェクトも一緒に消える)
        yield return operation;
        yield return CS_LoadingScreenKeeper.WaitAndDestroy(keptRoots, _keepAfterSwitchSeconds);
    }

    // 街の地区を、次のシーンより先に読み込む(次のシーンを読み込み中だと、その後ろに並んで進まないため)
    private IEnumerator LoadCityAreasRoutine(float startTime)
    {
        _areaProgress = 0f;

        if (_cityAreaScenes == null || _cityAreaScenes.Length == 0)
        {
            _areaProgress = 1f;
            yield break;
        }

        bool isDone = false;
        StartCoroutine(RunCityAreas(() => isDone = true));

        while (!isDone)
        {
            UpdateLoading(null, Time.realtimeSinceStartup - startTime);
            yield return null;
        }
    }

    private IEnumerator RunCityAreas(System.Action onDone)
    {
        yield return CS_CityAreaStore.PreloadRoutine(_cityAreaScenes, progress => _areaProgress = progress);
        _areaProgress = 1f;
        onDone();
    }

    // ロード画面より前のシーンが残っていたら消す
    // (CS_LoadingScreenKeeper.LoadLoadingScene で重ねて読んだ時。消すだけで、使わなくなったアセットの片付けはしないので、止まる時間が短い)
    private IEnumerator UnloadOtherScenesRoutine()
    {
        Scene ownScene = gameObject.scene;
        SceneManager.SetActiveScene(ownScene);

        for (int i = SceneManager.sceneCount - 1; i >= 0; i--)
        {
            Scene scene = SceneManager.GetSceneAt(i);

            if (scene == ownScene || !scene.isLoaded)
            {
                continue;
            }

            AsyncOperation unload = SceneManager.UnloadSceneAsync(scene);

            if (unload != null)
            {
                yield return unload;
            }
        }
    }

    // 1フレーム分、読み込みを進めて、ゲージを動かす
    // 戻り値: 4つそろったか(シーン・シェーダー・先読み・ゲージ満タン)
    // (operation が null の間は、街の地区を読み込んでいる)
    private bool UpdateLoading(AsyncOperation operation, float elapsed)
    {
        float operationProgress = operation != null ? operation.progress : 0f;

        // シーンの読み込みが終わったか
        bool isLoaded = operationProgress >= loadedProgress;

        // シェーダーの準備が終わったか(未設定なら、終わった扱い)
        bool isShaderReady = UpdateShaderWarmUp();

        bool isAllReady = isLoaded && isShaderReady && _isPreloadDone;

        // 全部終わるまでは満タンにしない(満タンのまま待たせないため)
        float target = 1f;

        if (!isAllReady)
        {
            float sceneProgress = Mathf.Clamp01(operationProgress / loadedProgress);
            target = Mathf.Min(
                _areaProgress * _areaWeight +
                sceneProgress * _sceneWeight +
                GetShaderProgress() * _shaderWeight +
                GetPreloadProgress() * _preloadWeight,
                0.99f
            );
        }

        _model.SetTarget(target);
        _model.Advance(Mathf.Min(Time.unscaledDeltaTime, _maxStepSeconds));

        LogProgress(operationProgress, elapsed);

        return isAllReady && _model.isFull;
    }

    private void LogProgress(float operationProgress, float elapsed)
    {
        if (!_enableDebugLog)
        {
            return;
        }

        _logTimer += Time.unscaledDeltaTime;

        if (_logTimer < 0.5f)
        {
            return;
        }

        _logTimer = 0f;

        Debug.Log(
            "[CS_LoadingController] " +
            $"経過={elapsed:F1}s / 地区={_areaProgress:F2} / 読み込み={operationProgress:F2} / ゲージ={_model.currentProgress:F2} / " +
            $"シェーダー={GetShaderProgress():F2} / 先読み={GetPreloadProgress():F2}"
        );
    }

    // 裏の読み込みの優先度を、元に戻す
    private void RestorePriority()
    {
        if (_isPriorityChanged)
        {
            Application.backgroundLoadingPriority = _originalPriority;
            _isPriorityChanged = false;
        }
    }

    private void OnDestroy()
    {
        if (_isWarmingUp)
        {
            _warmUpHandle.Complete();
            _isWarmingUp = false;
        }

        RestorePriority();
        _model?.Dispose();
    }
}
