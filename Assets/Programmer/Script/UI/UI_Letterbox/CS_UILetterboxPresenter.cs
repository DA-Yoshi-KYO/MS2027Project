/* ================================================
 *
 * ================================================
 * 制作者：吉田京志郎
 * ------------------------------------------------
 * 2026-12-08 | 初回作成
 * ================================================ */

using R3;
using UnityEngine;

/// <summary>
/// 上下の黒い帯(Letterbox)の Presenter
/// Bind されたModelの「帯を出すか」を購読して、Viewに渡す
///
/// ・Model・UIのどちらが先に生成されても紐づく
/// ・Modelが外れたら、帯はすぐ消す(スライドしない)
/// Modelの破棄は持ち主(使用者)が行うので、ここでは購読解除だけ行う
/// </summary>
[RequireComponent(typeof(CS_UILetterboxView))]
public class CS_UILetterboxPresenter : CS_BasePresenter
{
    private CS_UILetterboxView _view;

    //今紐づいているModelの購読(新しいModelを入れると前の購読は自動で解除される)
    private readonly SerialDisposable _modelSubscription = new SerialDisposable();

    private void Awake()
    {
        _view = GetComponent<CS_UILetterboxView>();
        _view.SetPresenter(this);
        _modelSubscription.AddTo(_disposables);
    }

    private void OnEnable()
    {
        CS_UILetterboxModel.OnBound += BindModel;
        CS_UILetterboxModel.OnUnbound += UnbindModel;

        // UIより先にModelがBindされていた場合
        if (CS_UILetterboxModel.TryGet(out CS_UILetterboxModel model))
            BindModel(model);
        else
            _view.SetShownImmediate(false);
    }

    private void OnDisable()
    {
        CS_UILetterboxModel.OnBound -= BindModel;
        CS_UILetterboxModel.OnUnbound -= UnbindModel;
        UnbindModel();
    }

    //Modelの「帯を出すか」を購読する(最初の値はスライドせずにそのまま出す)
    private void BindModel(CS_UILetterboxModel model)
    {
        _view.SetShownImmediate(model.isShown.CurrentValue);
        _modelSubscription.Disposable = model.isShown.Skip(1).Subscribe(_view.SetShown);
    }

    //Modelの購読をやめて帯を消す
    private void UnbindModel()
    {
        _modelSubscription.Disposable = null;
        _view.SetShownImmediate(false);
    }
}
