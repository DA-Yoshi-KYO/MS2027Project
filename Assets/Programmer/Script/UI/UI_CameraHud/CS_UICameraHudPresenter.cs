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
/// 監視カメラの映像に出す文字(カメラ番号・日時)の Presenter
/// Bind されたModelの「出すか」「文字」を購読して、Viewに渡す
///
/// ・Model・UIのどちらが先に生成されても紐づく
/// ・Modelが外れたら、文字は消す
/// Modelの破棄は持ち主(使用者)が行うので、ここでは購読解除だけ行う
/// </summary>
[RequireComponent(typeof(CS_UICameraHudView))]
public class CS_UICameraHudPresenter : CS_BasePresenter
{
    private CS_UICameraHudView _view;

    //今紐づいているModelの購読(新しいModelを入れると前の購読は自動で解除される)
    private readonly SerialDisposable _modelSubscription = new SerialDisposable();

    private void Awake()
    {
        _view = GetComponent<CS_UICameraHudView>();
        _view.SetPresenter(this);
        _modelSubscription.AddTo(_disposables);
    }

    private void OnEnable()
    {
        CS_UICameraHudModel.OnBound += BindModel;
        CS_UICameraHudModel.OnUnbound += UnbindModel;

        // UIより先にModelがBindされていた場合
        if (CS_UICameraHudModel.TryGet(out CS_UICameraHudModel model))
            BindModel(model);
        else
            _view.SetShown(false);
    }

    private void OnDisable()
    {
        CS_UICameraHudModel.OnBound -= BindModel;
        CS_UICameraHudModel.OnUnbound -= UnbindModel;
        UnbindModel();
    }

    //Modelの「出すか」「文字」を購読する(今の値もすぐ反映される)
    private void BindModel(CS_UICameraHudModel model)
    {
        _modelSubscription.Disposable = Disposable.Combine(
            model.isShown.Subscribe(_view.SetShown),
            model.cameraName.Subscribe(_view.SetCameraName),
            model.dateText.Subscribe(_view.SetDateText));
    }

    //Modelの購読をやめて文字を消す
    private void UnbindModel()
    {
        _modelSubscription.Disposable = null;
        _view.SetShown(false);
    }
}
