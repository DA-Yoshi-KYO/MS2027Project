/* ================================================
 *
 * ================================================
 * 制作者：吉田京志郎
 * ------------------------------------------------
 * 2026-12-10 | 初回作成(オープニングの映像に挟む、黒背景の上の文字とロゴ)
 * 2026-12-12 | 描くカメラを指定できるようにした(画面全体のグリッジを一緒にかけるため)
 * ================================================ */

using System;
using R3;
using UnityEngine;

/// <summary>
/// ムービーに挟む、黒背景の上の文字とロゴ(PRESENT BY + チームロゴ、タイトルロゴなど)の Model。
///
/// ・出すかどうかと中身を ReactiveProperty で保持する → Set〇〇 を呼ぶだけで表示が変わる
/// ・画面に1つだけなので、監視カメラの文字(CameraHud)と同じく Bind() で公開する(番号なし)
/// ・今はムービーの画面演出トラックの「タイトル」クリップ(CS_CinematicTitleClip)だけが使う
///   (持ち主は CS_CinematicCameraEffect)
/// ・ロゴの画像が空なら、ロゴの代わりに文字(logoText)を出す(画像が無い間の仮置き)
///
/// ※ ModelはUIのクラスを一切参照しない(UI → Model の一方向)
/// </summary>
public sealed class CS_UIMovieTitleModel : CS_BaseModel
{
    // ---------------- 公開されたModel ----------------

    private static CS_UIMovieTitleModel _current;

    /// <summary>
    /// Bind された時に通知するイベント
    /// </summary>
    public static event Action<CS_UIMovieTitleModel> OnBound;

    /// <summary>
    /// Bind が外れた時に通知するイベント
    /// </summary>
    public static event Action OnUnbound;

    /// <summary>
    /// 現在の Model を取得する(存在しなければ false)
    /// Presenter が後から有効になった場合に使う
    /// </summary>
    public static bool TryGet(out CS_UIMovieTitleModel model)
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
    private readonly ReactiveProperty<string> _headText = new(string.Empty);
    private readonly ReactiveProperty<string> _logoText = new(string.Empty);
    private readonly ReactiveProperty<Sprite> _logoSprite = new(null);
    private readonly ReactiveProperty<Camera> _renderCamera = new(null);

    /// <summary>
    /// 出しているか
    /// </summary>
    public ReadOnlyReactiveProperty<bool> isShown => _isShown;

    /// <summary>
    /// ロゴの上に出す文字(例: PRESENT BY。空なら出さない)
    /// </summary>
    public ReadOnlyReactiveProperty<string> headText => _headText;

    /// <summary>
    /// ロゴの画像が無い時に、代わりに出す文字(例: MS2027)
    /// </summary>
    public ReadOnlyReactiveProperty<string> logoText => _logoText;

    /// <summary>
    /// ロゴの画像(空なら logoText を出す)
    /// </summary>
    public ReadOnlyReactiveProperty<Sprite> logoSprite => _logoSprite;

    /// <summary>
    /// 描くカメラ(空なら画面に直接重ねる。カメラで描くと、そのカメラのポストプロセスがかかる)
    /// </summary>
    public ReadOnlyReactiveProperty<Camera> renderCamera => _renderCamera;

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
    /// 公開をやめる(すぐ消える)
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
    /// 出す・消す
    /// </summary>
    public void SetShown(bool shown)
    {
        _isShown.Value = shown;
    }

    /// <summary>
    /// 出す中身を変える
    /// </summary>
    public void SetContent(string headText, string logoText, Sprite logoSprite)
    {
        _headText.Value = headText ?? string.Empty;
        _logoText.Value = logoText ?? string.Empty;
        _logoSprite.Value = logoSprite;
    }

    /// <summary>
    /// 描くカメラを変える(nullで画面に直接重ねる)
    /// </summary>
    public void SetRenderCamera(Camera camera)
    {
        _renderCamera.Value = camera;
    }

    public override void Dispose()
    {
        Unbind();
        _isShown.Dispose();
        _headText.Dispose();
        _logoText.Dispose();
        _logoSprite.Dispose();
        _renderCamera.Dispose();
    }
}
