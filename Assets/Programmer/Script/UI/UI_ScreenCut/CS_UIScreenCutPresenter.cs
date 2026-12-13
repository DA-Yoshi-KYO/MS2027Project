/* ================================================
 *
 * ================================================
 * 制作者：吉田京志郎
 * ------------------------------------------------
 * 2026-12-13 | 初回作成
 * ================================================ */

using R3;
using UnityEngine;

/// <summary>
/// 画面を2つに切る表示(ScreenCut)の Presenter
/// Bind されたModelの「表示しているか」を購読して、Viewに絵と線を渡す。切れた絵が出ていったら、Modelに終わりを伝える
///
/// ・Model・UIのどちらが先に生成されても紐づく
/// Modelの破棄は持ち主(使用者)が行うので、ここでは購読解除だけ行う
/// </summary>
[RequireComponent(typeof(CS_UIScreenCutView))]
public class CS_UIScreenCutPresenter : CS_BasePresenter
{
    private CS_UIScreenCutView _view;
    private CS_UIScreenCutModel _model;

    //今紐づいているModelの購読(新しいModelを入れると前の購読は自動で解除される)
    private readonly SerialDisposable _modelSubscription = new SerialDisposable();

    private void Awake()
    {
        _view = GetComponent<CS_UIScreenCutView>();
        _view.SetPresenter(this);
        _modelSubscription.AddTo(_disposables);
    }

    private void OnEnable()
    {
        CS_UIScreenCutModel.OnBound += BindModel;
        CS_UIScreenCutModel.OnUnbound += UnbindModel;

        // UIより先にModelがBindされていた場合
        if (CS_UIScreenCutModel.TryGet(out CS_UIScreenCutModel model))
            BindModel(model);
        else
            _view.Hide();
    }

    private void OnDisable()
    {
        CS_UIScreenCutModel.OnBound -= BindModel;
        CS_UIScreenCutModel.OnUnbound -= UnbindModel;
        UnbindModel();
    }

    /// <summary>
    /// 切れた絵が画面の外へ出た(Viewが呼ぶ)
    /// </summary>
    public void NotifyFinished()
    {
        _model?.Stop();
    }

    private void BindModel(CS_UIScreenCutModel model)
    {
        _model = model;
        _modelSubscription.Disposable = model.isPlaying.Subscribe(HandlePlayingChanged);
    }

    private void UnbindModel()
    {
        _modelSubscription.Disposable = null;
        _model = null;
        _view.Hide();
    }

    private void HandlePlayingChanged(bool isPlaying)
    {
        if (isPlaying) _view.Play(_model.picture, _model.lineStart, _model.lineEnd);
        else _view.Hide();
    }
}
