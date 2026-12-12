/* ================================================
 *
 * ================================================
 * 制作者：吉田京志郎
 * ------------------------------------------------
 * 2026-12-10 | 初回作成(仮の見た目。黒い全画面に、文字1行とロゴを真ん中に出すだけ)
 * 2026-12-12 | 画面全体のグリッジの間だけ、カメラで描けるようにした
 * ================================================ */

using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ムービーに挟む、黒背景の上の文字とロゴを表示するView。
///
/// ・_root の表示・非表示で出し入れする(Presenterが付いているGameObjectは消さない。消すと購読が止まるため)
/// ・ロゴの画像があれば画像を、無ければ代わりの文字(_logoText)を出す
/// ・黒背景は画面全体を覆う(上下の黒い帯・監視カメラの文字より手前に出す。CanvasのSort Orderで決める)
/// </summary>
public class CS_UIMovieTitleView :
    CS_BaseView<CS_UIMovieTitlePresenter>
{
    // =========================================================
    // Inspector
    // =========================================================

    [Tooltip("出し入れする親(黒背景・文字・ロゴをまとめた物)")]
    [SerializeField] private GameObject _root;

    [Tooltip("ロゴの上の文字(PRESENT BY など)")]
    [SerializeField] private TextMeshProUGUI _headText;

    [Tooltip("ロゴの画像")]
    [SerializeField] private Image _logoImage;

    [Tooltip("ロゴの画像が無い時に代わりに出す文字")]
    [SerializeField] private TextMeshProUGUI _logoText;

    private const float _cameraPlaneMargin = 0.05f;     // カメラで描く時の、カメラの手前の限界からの距離(m)。ほかの物より手前に出す

    private Sprite _logoSprite;
    private Canvas _canvas;

    // =========================================================
    // 表示
    // =========================================================

    /// <summary>
    /// 出す・消す
    /// </summary>
    public void SetShown(bool isShown)
    {
        if (_root != null && _root.activeSelf != isShown) _root.SetActive(isShown);
    }

    /// <summary>
    /// ロゴの上の文字を変える(空なら隠す)
    /// </summary>
    public void SetHeadText(string text)
    {
        if (_headText == null) return;

        _headText.text = text;
        _headText.gameObject.SetActive(!string.IsNullOrEmpty(text));
    }

    /// <summary>
    /// ロゴの代わりの文字を変える
    /// </summary>
    public void SetLogoText(string text)
    {
        if (_logoText != null) _logoText.text = text;
        RefreshLogo();
    }

    /// <summary>
    /// ロゴの画像を変える(空なら代わりの文字を出す)
    /// </summary>
    public void SetLogoSprite(Sprite sprite)
    {
        _logoSprite = sprite;
        if (_logoImage != null) _logoImage.sprite = sprite;
        RefreshLogo();
    }

    /// <summary>
    /// 描くカメラを変える(nullなら画面に直接重ねる)
    /// 画面に直接重ねるUIにはポストプロセスがかからないので、一緒に乱したい間だけカメラで描く
    /// </summary>
    public void SetRenderCamera(Camera targetCamera)
    {
        if (_canvas == null) _canvas = GetComponent<Canvas>();
        if (_canvas == null) return;

        if (targetCamera == null)
        {
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.worldCamera = null;
            return;
        }

        _canvas.worldCamera = targetCamera;
        _canvas.planeDistance = targetCamera.nearClipPlane + _cameraPlaneMargin;
        _canvas.renderMode = RenderMode.ScreenSpaceCamera;
    }

    // 画像があれば画像、無ければ文字を出す
    private void RefreshLogo()
    {
        bool hasSprite = _logoSprite != null;
        if (_logoImage != null) _logoImage.gameObject.SetActive(hasSprite);
        if (_logoText != null) _logoText.gameObject.SetActive(!hasSprite);
    }
}
