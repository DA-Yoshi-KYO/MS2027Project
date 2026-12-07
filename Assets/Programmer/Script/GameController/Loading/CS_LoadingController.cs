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
 * ================================================ */

using System.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// ローディング画面の Controller
/// ・Model を生成して Presenter に渡す
/// ・次のシーンを裏で読み込む
/// ・読み込み中に、次を先読みする(すべて任意)
///     シェーダーの準備 / Resources のアセット / 音声 / プレハブのプール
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

    // =========================================================
    // Inspector
    // =========================================================

    [Header("ローディングのPresenter(ゲージのオブジェクト)")]
    [SerializeField]
    private CS_UILoadingPresenter _presenter;

    [Header("読み込むシーン名(Build Settings への登録が必要)")]
    [SerializeField]
    private string _targetSceneName;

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

    [Header("シェーダーの事前準備(任意)")]
    [SerializeField]
    private GraphicsStateCollection _shaderCollection;

    [Min(1)]
    [SerializeField]
    private int _warmUpPerFrame = 5;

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

    [Header("診断")]
    [SerializeField]
    private bool _enableDebugLog = true;

    // =========================================================
    // 内部フィールド
    // =========================================================

    private CS_UILoadingModel _model;

    // 先読みが終わったか
    private bool _isPreloadDone;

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

        // シーンの読み込みと、先読みを、同時に進める
        StartCoroutine(PreloadRoutine());
        StartCoroutine(LoadRoutine());
    }

    // =========================================================
    // 先読み
    // =========================================================

    private IEnumerator PreloadRoutine()
    {
        // 先読みしたものを残す入れ物
        CS_PreloadHolder holder = CS_PreloadHolder.GetOrCreate();

        // Resources のアセットを、1つずつ読み込む
        if (_resourcePaths != null)
        {
            foreach (string path in _resourcePaths)
            {
                if (string.IsNullOrEmpty(path))
                {
                    continue;
                }

                ResourceRequest request = Resources.LoadAsync<Object>(path);
                yield return request;

                if (request.asset == null)
                {
                    Debug.LogWarning($"[CS_LoadingController] Resources に見つかりません: {path}");
                    continue;
                }

                holder.Keep(request.asset);
            }
        }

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
            }
        }

        // プレハブを生成して、プールに入れる(1フレームの数を制限して、固まらないようにする)
        if (_pools != null)
        {
            int createdThisFrame = 0;

            foreach (PoolEntry entry in _pools)
            {
                for (int i = 0; i < entry.count; i++)
                {
                    holder.AddToPool(entry.prefab);
                    createdThisFrame++;

                    if (createdThisFrame >= _instantiatePerFrame)
                    {
                        createdThisFrame = 0;
                        yield return null;
                    }
                }
            }
        }

        _isPreloadDone = true;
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

        AsyncOperation operation = SceneManager.LoadSceneAsync(_targetSceneName);

        if (operation == null)
        {
            Debug.LogError("[CS_LoadingController] 読み込みを始められませんでした。");
            yield break;
        }

        // 許可するまで、切り替えない
        operation.allowSceneActivation = false;

        float logTimer = 0f;

        while (true)
        {
            _model.SetTarget(operation.progress / loadedProgress);
            _model.Advance(Mathf.Min(Time.unscaledDeltaTime, _maxStepSeconds));

            // シーンの読み込みが終わったか
            bool isLoaded = operation.progress >= loadedProgress;

            // シェーダーの準備が終わったか(未設定なら、終わった扱い)
            bool isShaderReady =
                _shaderCollection == null || _shaderCollection.isWarmedUp;

            if (!isShaderReady)
            {
                _shaderCollection.WarmUpProgressively(_warmUpPerFrame).Complete();
            }

            if (_enableDebugLog)
            {
                logTimer += Time.unscaledDeltaTime;

                if (logTimer >= 0.5f)
                {
                    logTimer = 0f;

                    Debug.Log(
                        "[CS_LoadingController] " +
                        $"読み込み={operation.progress:F2} / ゲージ={_model.currentProgress:F2} / " +
                        $"シェーダー={isShaderReady} / 先読み={_isPreloadDone}"
                    );
                }
            }

            // 4つそろったら、待つのを終える
            if (isLoaded &&
                isShaderReady &&
                _isPreloadDone &&
                _model.isFull)
            {
                break;
            }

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
                $"時刻={Time.realtimeSinceStartup:F2}s"
            );
        }

        operation.allowSceneActivation = true;
    }

    private void OnDestroy()
    {
        _model?.Dispose();
    }
}