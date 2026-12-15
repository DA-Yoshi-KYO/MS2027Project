/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-11-20 | 初回作成
 * 2026-12-13 | 秋野翔太: シーンの読み込みを非同期にした。ソロはロード画面を重ねて読み込む(CS_LoadingScreenKeeper)
 * ================================================ */

using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// タイトルメニューの Controller
/// ・Model を生成して Presenter に渡す
/// ・決定された項目に応じて、シーン遷移 / ゲーム終了を行う
///     SoloMode  → _soloSceneName のシーンへ
///     MultiMode → _multiSceneName のシーンへ
///     End       → ゲームを終了(エディタでは再生を停止)
/// </summary>
public class CS_TitleMenuController : MonoBehaviour
{
    // =========================================================
    // Inspector
    // =========================================================

    [Header("タイトルメニューのPresenter(TitleMenuオブジェクト)")]
    [SerializeField]
    private CS_UITitleMenuPresenter _presenter;

    [Header("遷移先のシーン名(Build Settings への登録が必要)")]

    [Tooltip("SoloMode を決定した時に読み込むシーン")]
    [SerializeField]
    private string _soloSceneName;

    [Tooltip("MultiMode を決定した時に読み込むシーン")]
    [SerializeField]
    private string _multiSceneName;

    // =========================================================
    // 内部フィールド
    // =========================================================

    private CS_UITitleMenuModel _model;

    // シーンの読み込みを始めたか
    private bool _isLoading;

    // =========================================================
    // 初期化
    // =========================================================

    private void Awake()
    {
        _model = new CS_UITitleMenuModel();
        _model.OnDecided += HandleDecided;
    }

    private void Start()
    {
        if (_presenter == null)
        {
            Debug.LogError(
                "[CS_TitleMenuController] _presenterが未設定です。"
            );
            return;
        }

        _presenter.BindModel(_model);
    }

    // =========================================================
    // 決定時の処理
    // =========================================================

    private void HandleDecided(CSE_TitleMenuItem item)
    {
        switch (item)
        {
            case CSE_TitleMenuItem.SoloMode:
                LoadScene(_soloSceneName, true);
                break;

            case CSE_TitleMenuItem.MultiMode:
                LoadScene(_multiSceneName, false);
                break;

            case CSE_TitleMenuItem.End:
                QuitGame();
                break;
        }
    }

    // isLoadingScene: ロード画面へ行くか(重ねて読み込み、前のシーンはロード画面が消す)
    private void LoadScene(string sceneName, bool isLoadingScene)
    {
        if (string.IsNullOrEmpty(sceneName))
        {
            Debug.LogError(
                "[CS_TitleMenuController] 遷移先のシーン名が未設定です。"
            );
            return;
        }

        // Build Settings に無いシーンは読み込めないので、先に確認する
        if (!Application.CanStreamedLevelBeLoaded(sceneName))
        {
            Debug.LogError(
                "[CS_TitleMenuController] " +
                $"シーンを読み込めません(Build Settings に登録されているか確認): {sceneName}"
            );
            return;
        }

        // 2回決定されても、読み込みは1回だけにする
        if (_isLoading)
        {
            return;
        }

        _isLoading = true;

        if (isLoadingScene)
        {
            // ロード画面を重ねて読み込む(このシーンを消す時の、アセットの片付けで止まらないように)
            CS_LoadingScreenKeeper.LoadLoadingScene(sceneName);
            return;
        }

        // 裏で読み込む(同期で読むと、次のシーンが使う音声などを読み終わるまで、画面が止まる)
        SceneManager.LoadSceneAsync(sceneName);
    }

    private void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    // =========================================================
    // OnDestroy
    // =========================================================

    private void OnDestroy()
    {
        _model?.Dispose();
    }
}