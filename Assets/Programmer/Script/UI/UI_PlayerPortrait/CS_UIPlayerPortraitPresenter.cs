/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-11 | 初回作成
 * ================================================ */

using R3;

/// <summary>
/// 顔アイコンの映像をViewに通知する
/// ・ローカルプレイヤーのModelが公開されたら購読する
/// ・Modelが外れたら、アイコンを非表示にする
/// ・View と同じ GameObject にアタッチする
/// </summary>
public class CS_UIPlayerPortraitPresenter : CS_BasePresenter
{
    // =========================================================
    // 内部フィールド
    // =========================================================

    private CS_UIPlayerPortraitView _view;
    private readonly SerialDisposable _modelSubscription = new SerialDisposable();

    // =========================================================
    // 初期化
    // =========================================================

    void Awake()
    {
        _view = GetComponent<CS_UIPlayerPortraitView>();
        _modelSubscription.AddTo(_disposables);
        _view.SetPresenter(this);

        // 映像が届くまでは、何も表示しない。
        _view.SetTexture(null);
    }

    void OnEnable()
    {
        CS_UIPlayerPortraitModel.OnLocalBound += HandleBound;
        CS_UIPlayerPortraitModel.OnLocalUnbound += HandleUnbound;

        // すでに公開済みのローカルプレイヤーのModelがあれば、すぐに購読
        if (CS_UIPlayerPortraitModel.TryGetLocal(out var model))
            BindModel(model);
    }

    void OnDisable()
    {
        CS_UIPlayerPortraitModel.OnLocalBound -= HandleBound;
        CS_UIPlayerPortraitModel.OnLocalUnbound -= HandleUnbound;
        UnbindModel();
    }

    // =========================================================
    // Bind / Unbind ハンドラ
    // =========================================================

    private void HandleBound(CS_UIPlayerPortraitModel model)
    {
        BindModel(model);
    }

    private void HandleUnbound()
    {
        UnbindModel();
    }

    // =========================================================
    // Model 購読
    // =========================================================

    private void BindModel(CS_UIPlayerPortraitModel model)
    {
        // 購読した瞬間に現在の映像で1回呼ばれる
        _modelSubscription.Disposable = model.texture
            .Subscribe(texture => _view.SetTexture(texture));
    }

    private void UnbindModel()
    {
        _modelSubscription.Disposable = null;
        _view.SetTexture(null);
    }

    // =========================================================
    // OnDestroy
    // =========================================================

    protected override void OnDestroy()
    {
        base.OnDestroy();
    }
}