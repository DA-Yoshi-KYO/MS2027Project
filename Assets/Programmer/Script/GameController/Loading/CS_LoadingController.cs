/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-04 | 初回作成
 * ================================================ */

using System.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;   // GraphicsStateCollection を使うために必要
using UnityEngine.SceneManagement;

/// <summary>
/// ローディング画面の Controller
/// ・Model を生成して Presenter に渡す
/// ・次のシーンを裏で読み込む
/// ・読み込み中に、シェーダーの事前準備をする(任意)
/// ・次の3つがそろったら、シーンを切り替える
///     1. シーンの読み込みが終わった
///     2. シェーダーの準備が終わった
///     3. ゲージが満タンになった
/// </summary>
public class CS_LoadingController : MonoBehaviour
{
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
    [Tooltip("ゲージが1秒に進む最大の量。小さいほどゆっくり")]
    [Min(0.05f)]
    [SerializeField]
    private float _fillSpeed = 1f;

    [Tooltip("1フレームで進める時間の上限(秒)。画面が止まった後に、ゲージが飛ぶのを防ぐ")]
    [Min(0.01f)]
    [SerializeField]
    private float _maxStepSeconds = 0.05f;

    [Tooltip("ゲージが満タンになってから、切り替えるまでの待ち(秒)")]
    [Min(0f)]
    [SerializeField]
    private float _holdAfterFull = 0.3f;

    [Header("シェーダーの事前準備(任意)")]
    [Tooltip("CS_ShaderTrace で記録した .graphicsstate ファイル。空なら準備しない")]
    [SerializeField]
    private GraphicsStateCollection _shaderCollection;

    [Tooltip("1フレームで準備する数。大きいほど早く終わるが、カクつきやすい")]
    [Min(1)]
    [SerializeField]
    private int _warmUpPerFrame = 5;

    [Header("診断")]
    [Tooltip("ON: 読み込みの様子を Console に出す")]
    [SerializeField]
    private bool _enableDebugLog = true;

    // =========================================================
    // 内部フィールド
    // =========================================================

    // ゲージの進み具合を管理する Model
    private CS_UILoadingModel _model;

    // =========================================================
    // 初期化
    // =========================================================

    private void Awake()
    {
        // Model を作る
        _model = new CS_UILoadingModel(_fillSpeed);
    }

    private void Start()
    {
        if (_presenter == null)
        {
            Debug.LogError("[CS_LoadingController] _presenterが未設定です。");
            return;
        }

        // Model を Presenter に渡す(ゲージとモデルが動くようになる)
        _presenter.BindModel(_model);

        // 読み込みを開始する
        StartCoroutine(LoadRoutine());
    }

    // =========================================================
    // 読み込み
    // =========================================================

    private IEnumerator LoadRoutine()
    {
        // シーン名が空、または Build Settings に無い場合は中止する
        if (string.IsNullOrEmpty(_targetSceneName) ||
            !Application.CanStreamedLevelBeLoaded(_targetSceneName))
        {
            Debug.LogError(
                "[CS_LoadingController] シーン名か Build Settings を確認してください: " +
                _targetSceneName
            );
            yield break;
        }

        // 次のシーンを裏で読み込み始める
        AsyncOperation operation = SceneManager.LoadSceneAsync(_targetSceneName);

        if (operation == null)
        {
            Debug.LogError("[CS_LoadingController] 読み込みを始められませんでした。");
            yield break;
        }

        // 許可するまで、シーンを切り替えない
        operation.allowSceneActivation = false;

        // ログを出す間隔を数えるタイマー
        float logTimer = 0f;

        while (true)
        {
            // 0〜0.9 の進み具合を 0〜1 に直して、ゲージの目標にする
            _model.SetTarget(operation.progress / loadedProgress);

            // ゲージを目標へ向けて進める
            _model.Advance(Mathf.Min(Time.unscaledDeltaTime, _maxStepSeconds));

            // シーンの読み込みが終わったか
            bool isLoaded = operation.progress >= loadedProgress;

            // シェーダーの準備が終わったか(未設定なら、終わった扱い)
            bool isShaderReady =
                _shaderCollection == null || _shaderCollection.isWarmedUp;

            // まだなら、このフレームの分だけ準備する
            if (!isShaderReady)
            {
                // Complete() = このフレーム内で、頼んだ分が終わるまで待つ
                _shaderCollection.WarmUpProgressively(_warmUpPerFrame).Complete();
            }

            // 0.5秒ごとに様子を表示する
            if (_enableDebugLog)
            {
                logTimer += Time.unscaledDeltaTime;

                if (logTimer >= 0.5f)
                {
                    logTimer = 0f;

                    Debug.Log(
                        "[CS_LoadingController] " +
                        $"読み込み={operation.progress:F2} / " +
                        $"ゲージ={_model.currentProgress:F2} / " +
                        $"シェーダー準備完了={isShaderReady}"
                    );
                }
            }

            // 3つそろったら、待つのを終える
            if (isLoaded &&
                isShaderReady &&
                _model.isFull)
            {
                break;
            }

            // 次のフレームまで待つ
            yield return null;
        }

        // 満タンの状態を少し見せる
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

        // シーンの切り替えを許可する
        operation.allowSceneActivation = true;
    }

    // =========================================================
    // 破棄
    // =========================================================

    private void OnDestroy()
    {
        _model?.Dispose();
    }
}