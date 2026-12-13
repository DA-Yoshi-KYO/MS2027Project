/* ================================================
 *
 * ================================================
 * 制作者：吉田京志郎
 * ------------------------------------------------
 * 2026-12-10 | 初回作成
 * ================================================ */

using R3;
using UnityEngine;

/// <summary>
/// ムービーに挟む、黒背景の上の文字とロゴの Presenter
/// Bind されたModelの「出すか」「中身」を購読して、Viewに渡す
///
/// ・Model・UIのどちらが先に生成されても紐づく
/// ・Modelが外れたら消す
/// Modelの破棄は持ち主(使用者)が行うので、ここでは購読解除だけ行う
/// </summary>
[RequireComponent(typeof(CS_UIMovieTitleView))]
public class CS_UIMovieTitlePresenter : CS_BasePresenter
{
    private CS_UIMovieTitleView _view;

    //今紐づいているModelの購読(新しいModelを入れると前の購読は自動で解除される)
    private readonly SerialDisposable _modelSubscription = new SerialDisposable();

    private void Awake()
    {
        _view = GetComponent<CS_UIMovieTitleView>();
        _view.SetPresenter(this);
        _modelSubscription.AddTo(_disposables);
    }

    private void OnEnable()
    {
        CS_UIMovieTitleModel.OnBound += BindModel;
        CS_UIMovieTitleModel.OnUnbound += UnbindModel;

        // UIより先にModelがBindされていた場合
        if (CS_UIMovieTitleModel.TryGet(out CS_UIMovieTitleModel model))
            BindModel(model);
        else
            _view.SetShown(false);
    }

    private void OnDisable()
    {
        CS_UIMovieTitleModel.OnBound -= BindModel;
        CS_UIMovieTitleModel.OnUnbound -= UnbindModel;
        UnbindModel();
    }

    //Modelの「出すか」「中身」を購読する(今の値もすぐ反映される)
    private void BindModel(CS_UIMovieTitleModel model)
    {
        _modelSubscription.Disposable = Disposable.Combine(
            model.isShown.Subscribe(_view.SetShown),
            model.headText.Subscribe(_view.SetHeadText),
            model.logoText.Subscribe(_view.SetLogoText),
            model.logoSprite.Subscribe(_view.SetLogoSprite),
            model.renderCamera.Subscribe(_view.SetRenderCamera));
    }

    //Modelの購読をやめて消す
    private void UnbindModel()
    {
        _modelSubscription.Disposable = null;
        _view.SetShown(false);
        _view.SetRenderCamera(null);
    }
}
