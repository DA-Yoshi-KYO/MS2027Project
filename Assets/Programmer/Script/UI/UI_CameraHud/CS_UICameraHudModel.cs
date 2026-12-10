/* ================================================
 *
 * ================================================
 * 制作者：吉田京志郎
 * ------------------------------------------------
 * 2026-12-10 | 初回作成(オープニングの監視カメラの映像に出す、カメラ番号と日時)
 * ================================================ */

using System;
using R3;
using UnityEngine;

/// <summary>
/// 監視カメラの映像に出す文字(カメラ番号・日時)の Model。
///
/// ・出すかどうかと文字を ReactiveProperty で保持する → Set〇〇 を呼ぶだけで表示が変わる
/// ・文字は画面に1つだけなので、黒い帯(Letterbox)と同じく Bind() で公開する(番号なし)
/// ・今はムービーの画面演出トラックの「カメラの文字」クリップ(CS_CinematicHudClip)だけが使う
///   (持ち主は CS_CinematicCameraEffect)
///
/// ※ ModelはUIのクラスを一切参照しない(UI → Model の一方向)
/// </summary>
public sealed class CS_UICameraHudModel : CS_BaseModel
{
    // ---------------- 公開されたModel ----------------

    private static CS_UICameraHudModel _current;

    /// <summary>
    /// Bind された時に通知するイベント
    /// </summary>
    public static event Action<CS_UICameraHudModel> OnBound;

    /// <summary>
    /// Bind が外れた時に通知するイベント
    /// </summary>
    public static event Action OnUnbound;

    /// <summary>
    /// 現在の Model を取得する(存在しなければ false)
    /// Presenter が後から有効になった場合に使う
    /// </summary>
    public static bool TryGet(out CS_UICameraHudModel model)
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
    private readonly ReactiveProperty<string> _cameraName = new(string.Empty);
    private readonly ReactiveProperty<string> _dateText = new(string.Empty);

    /// <summary>
    /// 文字を出しているか
    /// </summary>
    public ReadOnlyReactiveProperty<bool> isShown => _isShown;

    /// <summary>
    /// カメラ番号(例: LivingArea00153)
    /// </summary>
    public ReadOnlyReactiveProperty<string> cameraName => _cameraName;

    /// <summary>
    /// 日時(例: 2127/01/11(SAT))
    /// </summary>
    public ReadOnlyReactiveProperty<string> dateText => _dateText;

    // ---------------- 公開 ----------------

    /// <summary>
    /// このModelを文字の表示元として公開する
    /// </summary>
    public void Bind()
    {
        _current = this;
        OnBound?.Invoke(this);
    }

    /// <summary>
    /// 公開をやめる(文字はすぐ消える)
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
    /// 文字を出す・消す
    /// </summary>
    public void SetShown(bool shown)
    {
        _isShown.Value = shown;
    }

    /// <summary>
    /// 出す文字を変える
    /// </summary>
    public void SetTexts(string cameraName, string dateText)
    {
        _cameraName.Value = cameraName ?? string.Empty;
        _dateText.Value = dateText ?? string.Empty;
    }

    public override void Dispose()
    {
        Unbind();
        _isShown.Dispose();
        _cameraName.Dispose();
        _dateText.Dispose();
    }
}
