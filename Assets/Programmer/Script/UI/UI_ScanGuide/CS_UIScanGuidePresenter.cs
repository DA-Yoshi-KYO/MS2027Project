/* ================================================
 * 悪人への道案内(空中の点線)のPresenter
 * ================================================
 * 制作者：吉田京志郎
 * ------------------------------------------------
 * 2026-11-30 | 初回作成(Issue #566)
 * ================================================ */

using R3;
using UnityEngine;

/// <summary>
/// 道案内の点線の Presenter
/// Bind されたModelの点の並びを、Viewに渡す
///
/// ・Model・UIのどちらが先に生成されても紐づく
/// Modelの破棄は持ち主(使用者)が行うので、ここでは購読解除だけ行う
/// </summary>
[RequireComponent(typeof(CS_UIScanGuideView))]
public class CS_UIScanGuidePresenter : CS_BasePresenter
{
    private CS_UIScanGuideView _view;
    private CS_UIScanGuideModel _model;

    // 今紐づいているModelの購読(新しいModelを入れると前の購読は自動で解除される)
    private readonly SerialDisposable _modelSubscription = new SerialDisposable();

    private void Awake()
    {
        _view = GetComponent<CS_UIScanGuideView>();
        _view.SetPresenter(this);
        _modelSubscription.AddTo(_disposables);
    }

    private void OnEnable()
    {
        CS_UIScanGuideModel.OnBound += BindModel;
        CS_UIScanGuideModel.OnUnbound += UnbindModel;

        // UIより先にModelがBindされていた場合
        if (CS_UIScanGuideModel.TryGet(out CS_UIScanGuideModel model))
            BindModel(model);
    }

    private void OnDisable()
    {
        CS_UIScanGuideModel.OnBound -= BindModel;
        CS_UIScanGuideModel.OnUnbound -= UnbindModel;
        UnbindModel();
    }

    private void BindModel(CS_UIScanGuideModel model)
    {
        if (_model == model) return;

        _model = model;
        _view.Show(model.dots);
        _modelSubscription.Disposable = model.onChanged.Subscribe(_view.Show);
    }

    private void UnbindModel()
    {
        _model = null;
        _modelSubscription.Disposable = Disposable.Empty;
        _view.Clear();
    }
}
