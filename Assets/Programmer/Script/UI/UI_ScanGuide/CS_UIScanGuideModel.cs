/* ================================================
 * 悪人への道案内(空中の点線)のModel
 * ================================================
 * 制作者：吉田京志郎
 * ------------------------------------------------
 * 2026-11-30 | 初回作成(Issue #566)
 * ================================================ */

using System;
using System.Collections.Generic;
using R3;
using UnityEngine;

/// <summary>
/// 道案内の点線の Model。
///
/// ・点線の点の位置(ワールド)を保持する。点が無ければ表示しない
/// ・画面に1つだけなので、Bind() で公開する(番号なし)
/// ・SetDots で点を入れ替え、Hide で消す
///
/// ※ ModelはUIのクラスを一切参照しない(UI → Model の一方向)
/// </summary>
public sealed class CS_UIScanGuideModel : CS_BaseModel
{
    // ---------------- 公開されたModel ----------------

    /// <summary>現在 Bind されている Model(画面に1つだけなので static で保持する)</summary>
    private static CS_UIScanGuideModel _current;

    /// <summary>Bind された時に通知するイベント</summary>
    public static event Action<CS_UIScanGuideModel> OnBound;

    /// <summary>Bind が外れた時に通知するイベント</summary>
    public static event Action OnUnbound;

    /// <summary>現在の Model を取得する(存在しなければ false)。Presenter が後から有効になった場合に使う</summary>
    public static bool TryGet(out CS_UIScanGuideModel model)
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

    private readonly List<Vector3> _dots = new List<Vector3>();
    private readonly Subject<IReadOnlyList<Vector3>> _changed = new();

    /// <summary>今の点の位置(ワールド。空なら表示しない)</summary>
    public IReadOnlyList<Vector3> dots => _dots;

    /// <summary>点の並びが変わった時</summary>
    public Observable<IReadOnlyList<Vector3>> onChanged => _changed;

    // ---------------- 公開 ----------------

    /// <summary>このModelを道案内の表示元として公開する</summary>
    public void Bind()
    {
        _current = this;
        OnBound?.Invoke(this);
    }

    /// <summary>公開をやめる(点線は消える)</summary>
    public void Unbind()
    {
        // 別のModelで上書きされていなければ外す
        if (_current != this) return;

        _current = null;
        OnUnbound?.Invoke();
    }

    // ---------------- 値の変更 ----------------

    /// <summary>点の並びを入れ替える</summary>
    public void SetDots(IReadOnlyList<Vector3> worldPositions)
    {
        _dots.Clear();
        for (int i = 0; i < worldPositions.Count; i++) _dots.Add(worldPositions[i]);

        _changed.OnNext(_dots);
    }

    /// <summary>点線を消す(すでに消えていれば何もしない)</summary>
    public void Hide()
    {
        if (_dots.Count == 0) return;

        _dots.Clear();
        _changed.OnNext(_dots);
    }

    public override void Dispose()
    {
        Unbind();
        _changed.Dispose();
        _dots.Clear();
    }
}
