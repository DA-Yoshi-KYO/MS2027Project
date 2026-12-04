/* ================================================
 * AIガイドの頭上の「！」マークのModel
 * ================================================
 * 制作者：吉田京志郎
 * ------------------------------------------------
 * 2026-12-04 | 初回作成(Issue #649)
 * ================================================ */

using System;
using R3;
using UnityEngine;

/// <summary>
/// AIガイドの頭上の「！」マーク(道案内の点線に沿って先を飛んでいる間に出す)の Model。
///
/// ・マークを出す相手(AIガイドの体の Transform)を ReactiveProperty で保持する
///   → SetTarget を呼ぶだけでマークが付いていく(null なら非表示)
/// ・画面に1つだけなので、Bind() で公開する(番号なし)
///
/// ※ ModelはUIのクラスを一切参照しない(UI → Model の一方向)
/// </summary>
public sealed class CS_UIAIGuideAlertModel : CS_BaseModel
{
    // ---------------- 公開されたModel ----------------

    /// <summary>現在 Bind されている Model(画面に1つだけなので static で保持する)</summary>
    private static CS_UIAIGuideAlertModel _current;

    /// <summary>Bind された時に通知するイベント</summary>
    public static event Action<CS_UIAIGuideAlertModel> OnBound;

    /// <summary>Bind が外れた時に通知するイベント</summary>
    public static event Action OnUnbound;

    /// <summary>現在の Model を取得する(存在しなければ false)。Presenter が後から有効になった場合に使う</summary>
    public static bool TryGet(out CS_UIAIGuideAlertModel model)
    {
        model = _current;
        return model != null;
    }

    // Domain Reloadを切っている場合に、前回の再生の状態が残らないようにする
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        _current = null;
        OnBound = null;
        OnUnbound = null;
    }

    // ---------------- 状態 ----------------

    private readonly ReactiveProperty<Transform> _target = new(null);

    /// <summary>マークを出す相手(null = マークなし)</summary>
    public ReadOnlyReactiveProperty<Transform> target => _target;
    public Transform currentTarget => _target.Value;

    // ---------------- 公開 ----------------

    /// <summary>このModelをマークの表示元として公開する</summary>
    public void Bind()
    {
        _current = this;
        OnBound?.Invoke(this);
    }

    /// <summary>公開をやめる(マークは非表示になる)</summary>
    public void Unbind()
    {
        // 別のModelで上書きされていなければ外す
        if (_current != this) return;

        _current = null;
        OnUnbound?.Invoke();
    }

    // ---------------- 値の変更 ----------------

    /// <summary>マークを出す相手をセットする(null を渡すと非表示)</summary>
    public void SetTarget(Transform targetTransform)
    {
        _target.Value = targetTransform;
    }

    public override void Dispose()
    {
        Unbind();
        _target.Dispose();
    }
}
