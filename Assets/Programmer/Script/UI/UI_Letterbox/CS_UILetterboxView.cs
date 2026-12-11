/* ================================================
 *
 * ================================================
 * 制作者：吉田京志郎
 * ------------------------------------------------
 * 2026-12-08 | 初回作成(仮の見た目。黒いImageを上下に置くだけ)
 * ================================================ */

using UnityEngine;

/// <summary>
/// 上下の黒い帯(Letterbox)を表示するView。
///
/// ・上の帯は画面の上端、下の帯は画面の下端に貼り付けたRectTransform(高さ0〜帯の高さ)
/// ・出す・しまう時は、帯の高さを _slideDuration 秒かけて変える(画面の外から入ってくるように見える)
///   時間はゲームの時間の速さの影響を受けない(ムービーはゲームの時間と別に流れるため)
/// ・帯の高さは画面の高さに対する割合(_barHeightRate)。2.39:1(シネマスコープ)なら 0.128 くらい
/// </summary>
public class CS_UILetterboxView :
    CS_BaseView<CS_UILetterboxPresenter>
{
    // =========================================================
    // Inspector
    // =========================================================

    [Header("帯")]
    [Tooltip("上の帯(画面の上端に貼り付ける)")]
    [SerializeField] private RectTransform _topBar;

    [Tooltip("下の帯(画面の下端に貼り付ける)")]
    [SerializeField] private RectTransform _bottomBar;

    [Tooltip("帯を描くキャンバス(高さを測るのに使う。空なら親から探す)")]
    [SerializeField] private RectTransform _canvasRect;

    [Header("見た目")]
    [Tooltip("帯1本の高さ(画面の高さに対する割合)")]
    [Range(0f, 0.5f)]
    [SerializeField] private float _barHeightRate = 0.12f;

    [Tooltip("出す・しまうのにかける秒数")]
    [Min(0f)]
    [SerializeField] private float _slideDuration = 0.35f;

    // =========================================================
    // 内部フィールド
    // =========================================================

    private float _rate;        // 今の出具合(0 = しまっている、1 = 出ている)
    private float _targetRate;  // 目指す出具合

    // =========================================================
    // 初期化
    // =========================================================

    private void Awake()
    {
        if (_canvasRect == null)
        {
            Canvas canvas = GetComponentInParent<Canvas>();
            if (canvas != null) _canvasRect = canvas.rootCanvas.transform as RectTransform;
        }

        Apply();
    }

    // =========================================================
    // 更新
    // =========================================================

    private void Update()
    {
        if (Mathf.Approximately(_rate, _targetRate)) return;

        float step = _slideDuration > 0f ? Time.unscaledDeltaTime / _slideDuration : 1f;
        _rate = Mathf.MoveTowards(_rate, _targetRate, step);
        Apply();
    }

    // =========================================================
    // 表示・非表示
    // =========================================================

    /// <summary>
    /// 帯を出す・しまう(スライドさせる)
    /// </summary>
    public void SetShown(bool isShown)
    {
        _targetRate = isShown ? 1f : 0f;
    }

    /// <summary>
    /// 帯を出す・しまう(スライドさせずにすぐ)
    /// </summary>
    public void SetShownImmediate(bool isShown)
    {
        _targetRate = isShown ? 1f : 0f;
        _rate = _targetRate;
        Apply();
    }

    // 今の出具合を帯の高さに反映する(しまっている時は帯を消す)
    private void Apply()
    {
        float canvasHeight = _canvasRect != null ? _canvasRect.rect.height : Screen.height;
        float eased = Mathf.SmoothStep(0f, 1f, _rate);
        float height = canvasHeight * _barHeightRate * eased;

        SetBar(_topBar, height);
        SetBar(_bottomBar, height);
    }

    private static void SetBar(RectTransform bar, float height)
    {
        if (bar == null) return;

        bar.sizeDelta = new Vector2(bar.sizeDelta.x, height);
        bool visible = height > 0.01f;
        if (bar.gameObject.activeSelf != visible) bar.gameObject.SetActive(visible);
    }
}
