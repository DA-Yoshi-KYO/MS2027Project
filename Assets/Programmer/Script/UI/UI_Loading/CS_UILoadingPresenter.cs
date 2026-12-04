/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-04 | 初回作成
 * ================================================ */

using R3;
using UnityEngine;

/// <summary>
/// ローディング画面の Presenter
/// ・Model の進み具合が変わったら、View のゲージと時間の文字を更新する
/// ・走るモデル(CS_UILoadingRunnerView)が設定されていれば、同じ進み具合で、モデルも動かす(任意)
/// ・Model は生成しない。Controller から BindModel() で受け取る
/// ・View と同じ GameObject にアタッチする
/// </summary>
[RequireComponent(typeof(CS_UILoadingView))]
public class CS_UILoadingPresenter : CS_BasePresenter
{
    // =========================================================
    // Inspector
    // =========================================================

    [Header("走るモデル(任意)")]
    [Tooltip("ゲージの進み具合に合わせて動かす3Dモデル。空なら、ゲージだけが動く")]
    [SerializeField]
    private CS_UILoadingRunnerView _runnerView;

    // =========================================================
    // 内部フィールド
    // =========================================================

    private CS_UILoadingView _view;

    // Model の購読。新しく入れると、前の購読は自動で解除される
    private readonly SerialDisposable _modelSubscription = new SerialDisposable();

    // =========================================================
    // 初期化
    // =========================================================

    private void Awake()
    {
        _view = GetComponent<CS_UILoadingView>();

        if (_view == null)
        {
            Debug.LogError(
                $"{nameof(CS_UILoadingPresenter)}: " +
                "同じGameObjectに CS_UILoadingView が必要です。",
                this
            );

            return;
        }

        _modelSubscription.AddTo(_disposables);
        _view.SetPresenter(this);

        if (_runnerView != null)
        {
            _runnerView.SetPresenter(this);
        }
    }

    /// <summary>
    /// Controller から呼ばれる。Model の進み具合を購読して View に反映する。
    /// 購読した瞬間に現在の値で1回呼ばれるので、最初の表示(0:00 / 0:09)と、モデルの最初の位置は、ここで決まる。
    /// </summary>
    public void BindModel(CS_UILoadingModel model)
    {
        if (_view == null ||
            model == null)
        {
            return;
        }

        _modelSubscription.Disposable = model.progress
            .Subscribe(HandleProgressChanged);
    }

    // =========================================================
    // Model イベントハンドラ
    // =========================================================

    private void HandleProgressChanged(float progress)
    {
        _view.SetProgress(progress);

        // 走るモデルを、ゲージと同じ進み具合で動かす
        if (_runnerView != null)
        {
            _runnerView.SetProgress(progress);
        }
    }
}
