/* ================================================
 * AIガイドの頭上の「！」マークのPresenter
 * ================================================
 * 制作者：吉田京志郎
 * ------------------------------------------------
 * 2026-12-04 | 初回作成(Issue #649)
 * ================================================ */

using R3;
using UnityEngine;

/// <summary>
/// AIガイドの頭上の「！」マークの Presenter
/// Bind されたModelの相手(AIガイドの体)の位置を、毎フレームUICanvas上の座標へ変換してViewに渡す
///
/// ・Model・UIのどちらが先に生成されても紐づく
/// ・カメラの後ろ・画面の外にある時は出さない
/// ・位置の計算はカメラの位置が確定した後に行う(CS_UIAfterCameraUpdate。先に計算するとマークが震える)
/// Modelの破棄は持ち主(使用者)が行うので、ここでは購読解除だけ行う
/// </summary>
[RequireComponent(typeof(CS_UIAIGuideAlertView))]
public class CS_UIAIGuideAlertPresenter : CS_BasePresenter
{
    [Header("座標変換")]
    [SerializeField] private RectTransform _canvasRect;
    [SerializeField] private Canvas _canvas;
    [SerializeField] private Camera _targetCamera;     // 空ならCamera.mainを使う

    [Header("マークの位置の補正")]
    [SerializeField] private Vector3 _worldOffset = new(0f, 0.55f, 0f);   // AIガイドの体から、マークを出す位置までのずれ(m。頭上)

    private CS_UIAIGuideAlertView _view;
    private CS_UIAIGuideAlertModel _model;

    // 今紐づいているModelの購読(新しいModelを入れると前の購読は自動で解除される)
    private readonly SerialDisposable _modelSubscription = new SerialDisposable();

    private CS_UIAfterCameraUpdate _afterCameraUpdate;

    private void Awake()
    {
        _view = GetComponent<CS_UIAIGuideAlertView>();
        _view.SetPresenter(this);
        _modelSubscription.AddTo(_disposables);
        _afterCameraUpdate = new CS_UIAfterCameraUpdate(GetTargetCamera, UpdateMark);

        if (_canvas == null) _canvas = GetComponentInParent<Canvas>();
        if (_canvasRect == null && _canvas != null) _canvasRect = _canvas.transform as RectTransform;
    }

    private void OnEnable()
    {
        CS_UIAIGuideAlertModel.OnBound += BindModel;
        CS_UIAIGuideAlertModel.OnUnbound += UnbindModel;
        _afterCameraUpdate.Enable();

        // UIより先にModelがBindされていた場合
        if (CS_UIAIGuideAlertModel.TryGet(out CS_UIAIGuideAlertModel model)) BindModel(model);
        else _view.SetVisible(false);
    }

    private void OnDisable()
    {
        CS_UIAIGuideAlertModel.OnBound -= BindModel;
        CS_UIAIGuideAlertModel.OnUnbound -= UnbindModel;
        _afterCameraUpdate.Disable();
        UnbindModel();
    }

    private void LateUpdate()
    {
        // Brainが動いていないシーンでは、ここで計算する
        _afterCameraUpdate.LateUpdateFallback();
    }

    // マークを出すカメラ(空ならCamera.main)
    private Camera GetTargetCamera()
    {
        if (_targetCamera == null) _targetCamera = Camera.main;
        return _targetCamera;
    }

    // 相手の位置をUICanvas上の座標へ変換して、Viewに渡す
    private void UpdateMark()
    {
        Transform target = _model != null ? _model.currentTarget : null;
        if (target == null)
        {
            _view.SetVisible(false);
            return;
        }

        bool isVisible = CS_UIWorldToCanvas.TryConvert(GetTargetCamera(), _canvas, _canvasRect, target.position + _worldOffset, out Vector2 localPosition);
        if (isVisible) _view.SetPosition(localPosition);
        _view.SetVisible(isVisible);
    }

    // Modelの相手を購読する(相手が無くなったら隠す。位置はUpdateMarkで追う)
    private void BindModel(CS_UIAIGuideAlertModel model)
    {
        _model = model;
        _modelSubscription.Disposable = model.target.Subscribe(target =>
        {
            if (target == null) _view.SetVisible(false);
        });
    }

    // Modelの購読をやめて隠す
    private void UnbindModel()
    {
        _model = null;
        _modelSubscription.Disposable = null;
        _view.SetVisible(false);
    }
}
