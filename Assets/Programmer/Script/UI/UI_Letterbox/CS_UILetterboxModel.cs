/* ================================================
 *
 * ================================================
 * 制作者：吉田京志郎
 * ------------------------------------------------
 * 2026-12-08 | 初回作成(オープニングのムービーの間の上下の黒い帯)
 * ================================================ */

using System;
using R3;
using UnityEngine;

/// <summary>
/// ムービーの間に出す、上下の黒い帯(Letterbox)の Model。
///
/// ・帯を出すかどうかを ReactiveProperty で保持する → SetShown を呼ぶだけで帯が出入りする
/// ・帯は画面に1つだけなので、ハイドマーカーと同じく Bind() で公開する(番号なし)
/// ・今はソロのオープニング(CS_PlayerOpening)だけが使う
///
/// ※ ModelはUIのクラスを一切参照しない(UI → Model の一方向)
/// </summary>
public sealed class CS_UILetterboxModel : CS_BaseModel
{
    // ---------------- 公開されたModel ----------------

    private static CS_UILetterboxModel _current;

    /// <summary>
    /// Bind された時に通知するイベント
    /// </summary>
    public static event Action<CS_UILetterboxModel> OnBound;

    /// <summary>
    /// Bind が外れた時に通知するイベント
    /// </summary>
    public static event Action OnUnbound;

    /// <summary>
    /// 現在の Model を取得する(存在しなければ false)
    /// Presenter が後から有効になった場合に使う
    /// </summary>
    public static bool TryGet(out CS_UILetterboxModel model)
    {
        model = _current;
        return model != null;
    }

    //Domain Reloadを切っている場合に、前回の再生の状態が残らないようにする
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        _current = null;
        OnBound = null;
        OnUnbound = null;
    }

    // ---------------- 状態 ----------------

    private readonly ReactiveProperty<bool> _isShown = new(false);

    /// <summary>
    /// 帯を出しているか
    /// </summary>
    public ReadOnlyReactiveProperty<bool> isShown => _isShown;

    // ---------------- 公開 ----------------

    /// <summary>
    /// このModelを帯の表示元として公開する
    /// </summary>
    public void Bind()
    {
        _current = this;
        OnBound?.Invoke(this);
    }

    /// <summary>
    /// 公開をやめる(帯はすぐ消える)
    /// </summary>
    public void Unbind()
    {
        //別のModelで上書きされていなければ外す
        if (_current != this) return;

        _current = null;
        OnUnbound?.Invoke();
    }

    // ---------------- 値の変更 ----------------

    /// <summary>
    /// 帯を出す・しまう(Viewが上下からスライドさせる)
    /// </summary>
    public void SetShown(bool shown)
    {
        _isShown.Value = shown;
    }

    public override void Dispose()
    {
        Unbind();
        _isShown.Dispose();
    }
}
