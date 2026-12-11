/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-11 | 初回作成
 * ================================================ */

using R3;
using System;
using UnityEngine;

/// <summary>
/// ローカルプレイヤーの顔アイコンの映像(RenderTexture)を保持するModel
/// ・CS_PortraitCamera が ActivateAsLocal() で生成し、BindAsLocal() で公開する
/// ・Presenter は OnLocalBound / TryGetLocal でローカルプレイヤーのModelを受け取る
/// ・映像そのものの生成と破棄は CS_PortraitCamera が行う(このModelは参照だけを持つ)
/// ・Presenter / View のことは知らない
/// </summary>
public class CS_UIPlayerPortraitModel : CS_BaseModel
{
    // =========================================================
    // ローカルプレイヤーのModel
    // =========================================================

    private static CS_UIPlayerPortraitModel _local;

    // ローカルプレイヤーのModelが公開された時の通知
    public static event Action<CS_UIPlayerPortraitModel> OnLocalBound;

    // ローカルプレイヤーのModelが外れた時の通知
    public static event Action OnLocalUnbound;

    /// <summary>公開されているローカルプレイヤーのModelを取得する</summary>
    public static bool TryGetLocal(out CS_UIPlayerPortraitModel model)
    {
        model = _local;
        return model != null;
    }

    // Domain Reload 対策
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        _local = null;
        OnLocalBound = null;
        OnLocalUnbound = null;
    }

    // =========================================================
    // 状態
    // =========================================================

    // 顔アイコンの映像。値が変わった時に Presenter へ自動で知らせる
    private readonly ReactiveProperty<Texture> _texture =
        new ReactiveProperty<Texture>(null);

    /// <summary>顔アイコンの映像(外には読み取り専用で公開)</summary>
    public ReadOnlyReactiveProperty<Texture> texture => _texture;

    // =========================================================
    // 操作
    // =========================================================

    /// <summary>映像を設定する</summary>
    public void SetTexture(Texture texture)
    {
        _texture.Value = texture;
    }

    /// <summary>
    /// このModelをローカルプレイヤーのものとして公開する
    /// すでに別のModelが公開されている場合は、先に外す
    /// </summary>
    public void BindAsLocal()
    {
        if (_local == this)
            return;

        if (_local != null)
        {
            _local = null;
            OnLocalUnbound?.Invoke();
        }

        _local = this;
        OnLocalBound?.Invoke(this);
    }

    /// <summary>ローカルプレイヤーのModelとしての公開を外す</summary>
    public void UnbindLocal()
    {
        if (_local != this)
            return;

        _local = null;
        OnLocalUnbound?.Invoke();
    }

    // =========================================================
    // 破棄
    // =========================================================

    public override void Dispose()
    {
        UnbindLocal();
        _texture.Dispose();
    }
}