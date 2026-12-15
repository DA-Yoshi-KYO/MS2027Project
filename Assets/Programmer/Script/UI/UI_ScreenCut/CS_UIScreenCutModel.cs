/* ================================================
 *
 * ================================================
 * 制作者：吉田京志郎
 * ------------------------------------------------
 * 2026-12-13 | 初回作成(オープニングの最後に、鎌の軌跡で画面を切る)
 * ================================================ */

using System;
using R3;
using UnityEngine;

/// <summary>
/// 画面を2つに切る表示(ScreenCut)の Model。
///
/// ・Play に「切る直前の画面の絵」と「切る線」を渡すと、絵が線で2つに切れてずれていき、後ろの画面が見える
/// ・切れた絵が画面の外へ出たら isPlaying が false になる(使う側はこれを見て次へ進む)
/// ・絵(Texture)を作る・消すのは使う側。消す前に Stop を呼ぶ
/// ・表示は画面に1つだけなので、黒い帯と同じく Bind() で公開する(番号なし)
/// ・今はソロのオープニング(CS_PlayerOpening)だけが使う
///
/// ※ ModelはUIのクラスを一切参照しない(UI → Model の一方向)
/// </summary>
public sealed class CS_UIScreenCutModel : CS_BaseModel
{
    // ---------------- 公開されたModel ----------------

    private static CS_UIScreenCutModel _current;

    /// <summary>
    /// Bind された時に通知するイベント
    /// </summary>
    public static event Action<CS_UIScreenCutModel> OnBound;

    /// <summary>
    /// Bind が外れた時に通知するイベント
    /// </summary>
    public static event Action OnUnbound;

    /// <summary>
    /// 現在の Model を取得する(存在しなければ false)
    /// Presenter が後から有効になった場合に使う
    /// </summary>
    public static bool TryGet(out CS_UIScreenCutModel model)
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

    private readonly ReactiveProperty<bool> _isPlaying = new(false);

    /// <summary>
    /// 切れた絵を表示しているか
    /// </summary>
    public ReadOnlyReactiveProperty<bool> isPlaying => _isPlaying;

    /// <summary>
    /// 切る直前の画面の絵
    /// </summary>
    public Texture picture { get; private set; }

    /// <summary>
    /// 切る線の始め(画面の左下が(0,0)、右上が(1,1))。線はここから終わりの方へ走る
    /// </summary>
    public Vector2 lineStart { get; private set; }

    /// <summary>
    /// 切る線の終わり(画面の左下が(0,0)、右上が(1,1))
    /// </summary>
    public Vector2 lineEnd { get; private set; }

    // ---------------- 公開 ----------------

    /// <summary>
    /// このModelを表示元として公開する
    /// </summary>
    public void Bind()
    {
        _current = this;
        OnBound?.Invoke(this);
    }

    /// <summary>
    /// 公開をやめる(表示はすぐ消える)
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
    /// 画面を切る。lineStart・lineEndは、画面の左下を(0,0)、右上を(1,1)とした位置(線は画面の端まで延ばす)
    /// </summary>
    public void Play(Texture picture, Vector2 lineStart, Vector2 lineEnd)
    {
        this.picture = picture;
        this.lineStart = lineStart;
        this.lineEnd = lineEnd;
        _isPlaying.Value = true;
    }

    /// <summary>
    /// 表示を終える(切れた絵が画面の外へ出た時にPresenterが呼ぶ。途中でやめる時は使う側が呼ぶ)
    /// </summary>
    public void Stop()
    {
        _isPlaying.Value = false;
        picture = null;
    }

    public override void Dispose()
    {
        Stop();
        Unbind();
        _isPlaying.Dispose();
    }
}
