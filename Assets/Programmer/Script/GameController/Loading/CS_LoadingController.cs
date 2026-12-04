/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-04 | 初回作成
 * ================================================ */

using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// ローディング画面の Controller
/// ・Model を生成して Presenter に渡す
/// ・次のシーンを、バックグラウンドで読み込み始める(読み込みが終わっても、すぐには切り替えない)
/// ・ゲージは「実際の読み込みの進み具合」に合わせて進む
///     AsyncOperation.progress は、切り替えを止めている間 0 → 0.9 までしか進まない。
///     そこで 0.9 を「満タン(1)」として、割り算で 0〜1 に直して Model に渡す
/// ・ゲージは、Model が決まった速さ(_fillSpeed)で動かす。読み込みが一瞬で終わっても、
///   ゲージは瞬間移動せず、_fillSpeed の速さで満タンまで動く
/// ・次のシーンへ切り替える条件(両方そろったら切り替える)
///     1. 次のシーンの読み込みが終わった
///     2. ゲージが満タンになった
///
/// 使い方(ソロ)
///   タイトルの CS_TitleMenuController の _soloSceneName に、このローディングのシーン名を入れる。
///   このシーンの _targetSceneName に、インゲームのシーン名を入れる。
///   両方のシーンを Build Settings に登録する。
/// </summary>
public class CS_LoadingController : MonoBehaviour
{
    // =========================================================
    // 定数
    // =========================================================

    // allowSceneActivation を false にしている間、AsyncOperation.progress は、この値で止まる
    // (読み込みが終わって、切り替えの許可を待っている状態)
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

    [Tooltip("ゲージが1秒に進む最大の量。1 なら、0 から満タンまで最低でも1秒かかる。" +
             "大きいほど速く追いつく(読み込みが一瞬でも、ゲージが瞬間移動するのを防ぐ)。小さいほどゆっくり")]
    [Min(0.05f)]
    [SerializeField]
    private float _fillSpeed = 1f;

    [Tooltip("1フレームでゲージを進める時間の上限(秒)。読み込み中に画面が止まって(ヒッチ)、" +
             "1フレームが長くなっても、ゲージが一気に満タンにならないようにする")]
    [Min(0.01f)]
    [SerializeField]
    private float _maxStepSeconds = 0.05f;

    [Tooltip("ゲージが満タンになってから、シーンを切り替えるまでの待ち(秒)。満タンの状態を少し見せる")]
    [Min(0f)]
    [SerializeField]
    private float _holdAfterFull = 0.3f;

    [Header("診断")]

    [Tooltip("ON: 読み込みの様子を Console に出す(0.5秒ごと)。動作が確認できたら OFF にする")]
    [SerializeField]
    private bool _enableDebugLog = true;

    // =========================================================
    // 内部フィールド
    // =========================================================

    private CS_UILoadingModel _model;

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
            Debug.LogError(
                "[CS_LoadingController] _presenterが未設定です。"
            );
            return;
        }

        _presenter.BindModel(_model);

        if (_enableDebugLog)
        {
            Debug.Log(
                "[CS_LoadingController] 開始: " +
                $"読み込み先='{_targetSceneName}' / Fill Speed={_fillSpeed} / Max Step Seconds={_maxStepSeconds}"
            );
        }

        StartCoroutine(LoadRoutine());
    }

    // =========================================================
    // 読み込み
    // =========================================================

    private IEnumerator LoadRoutine()
    {
        if (string.IsNullOrEmpty(_targetSceneName))
        {
            Debug.LogError(
                "[CS_LoadingController] 読み込むシーン名が未設定です。"
            );
            yield break;
        }

        // Build Settings に無いシーンは読み込めないので、先に確認する
        if (!Application.CanStreamedLevelBeLoaded(_targetSceneName))
        {
            Debug.LogError(
                "[CS_LoadingController] " +
                $"シーンを読み込めません(Build Settings に登録されているか確認): {_targetSceneName}"
            );
            yield break;
        }

        AsyncOperation operation =
            SceneManager.LoadSceneAsync(_targetSceneName);

        if (operation == null)
        {
            Debug.LogError(
                "[CS_LoadingController] 読み込みを始められませんでした: " +
                _targetSceneName
            );
            yield break;
        }

        // 読み込みが終わっても、こちらが許可するまでは、切り替えない
        operation.allowSceneActivation = false;

        float logTimer = 0f;

        // 「読み込みが終わる」と「ゲージが満タンになる」の、両方がそろうまで待つ
        while (true)
        {
            // 実際の読み込みの進み具合(0〜0.9)を、0〜1 に直して、目標として渡す
            _model.SetTarget(operation.progress / loadedProgress);

            // ゲージを、目標へ向けて動かす(決まった速さで)。
            // unscaledDeltaTime = timeScale=0 でも進む時間。
            // 画面が止まって1フレームが長くなった時に、一気に進まないよう、上限を付ける
            _model.Advance(Mathf.Min(Time.unscaledDeltaTime, _maxStepSeconds));

            bool isLoaded = operation.progress >= loadedProgress;

            if (_enableDebugLog)
            {
                logTimer += Time.unscaledDeltaTime;

                if (logTimer >= 0.5f)
                {
                    logTimer = 0f;

                    Debug.Log(
                        "[CS_LoadingController] " +
                        $"読み込み={operation.progress:F2} / ゲージ={_model.currentProgress:F2} / " +
                        $"読み込み完了={isLoaded}"
                    );
                }
            }

            if (isLoaded &&
                _model.isFull)
            {
                break;
            }

            yield return null;
        }

        if (_holdAfterFull > 0f)
        {
            // WaitForSecondsRealtime = timeScale=0 でも進む待ち時間
            yield return new WaitForSecondsRealtime(_holdAfterFull);
        }

        if (_enableDebugLog)
        {
            // 時刻(realtimeSinceStartup)とフレーム番号を付ける。切り替えの後に出る CS_SceneActivationProbe の行と比べて、
            // 「許可してから、インゲームの Awake が始まるまで」の時間を測るため
            Debug.Log(
                "[CS_LoadingController] ゲージが満タンで、読み込みも完了。切り替えを許可します。 " +
                $"時刻={Time.realtimeSinceStartup:F2}s / フレーム={Time.frameCount}"
            );
        }

        // 切り替えを許可する
        operation.allowSceneActivation = true;
    }

    // =========================================================
    // OnDestroy
    // =========================================================

    private void OnDestroy()
    {
        _model?.Dispose();
    }
}
