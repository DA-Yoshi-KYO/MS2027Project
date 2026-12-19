/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-10-29 | 初回作成
 * ================================================ */

using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 警戒中に、画面の四隅(左上・右上・左下・右下)の赤画像を
/// UVスクロールによってループ表示するView。
///
/// ・左上・左下 : 左から右へ移動する
/// ・右上・右下 : 右から左へ移動する
///
/// RectTransformの位置は変更しないため、
/// Inspectorで設定したX・Y座標は維持される。
/// </summary>
public sealed class CS_UIAttentionAlertView :
    CS_BaseView<CS_UIAttentionAlertPresenter>
{
    // =========================================================
    // Inspector
    // =========================================================

    [Header("表示・非表示を切り替えるルート")]
    [SerializeField]
    private GameObject _displayRoot;

    [Header("赤画像(左は左から右へ、右は右から左へ移動)")]

    [Tooltip("左上(左から右へ移動)")]
    [SerializeField]
    private RawImage _upLeftImage;

    [Tooltip("右上(右から左へ移動)")]
    [SerializeField]
    private RawImage _upRightImage;

    [Tooltip("左下(左から右へ移動)")]
    [SerializeField]
    private RawImage _downLeftImage;

    [Tooltip("右下(右から左へ移動)")]
    [SerializeField]
    private RawImage _downRightImage;

    [Header("UVスクロール")]

    [Tooltip("UVが横方向へ1周する秒数")]
    [Min(0.01f)]
    [SerializeField]
    private float _loopDuration = 2f;

    [Tooltip("横方向の移動量。1でUVを1周する")]
    [SerializeField]
    private float _uvScrollAmount = 1f;

    [Tooltip(
        "下の画像(左下・右下)の開始位置をずらす。"
        + "0なら上下同時、0.5なら半周ずらす"
    )]
    [Range(0f, 1f)]
    [SerializeField]
    private float _bottomPhaseOffset;

    [Header("フェードアウト")]

    [Tooltip(
        "警戒状態でなくなった時に、赤帯が消えるまでの秒数。"
        + "0なら即座に消える"
    )]
    [Min(0f)]
    [SerializeField]
    private float _fadeOutDuration = 0.3f;

    // =========================================================
    // 内部フィールド
    // =========================================================

    private float _loopElapsed;
    private bool _isAlerted;
    private bool _isFadingOut;
    private float _fadeElapsed;
    private CanvasGroup _canvasGroup;

    private Rect _upLeftInitialUv;
    private Rect _upRightInitialUv;
    private Rect _downLeftInitialUv;
    private Rect _downRightInitialUv;

    // =========================================================
    // 初期化
    // =========================================================

    private void Awake()
    {
        _upLeftInitialUv =
            InitializeImage(_upLeftImage);

        _upRightInitialUv =
            InitializeImage(_upRightImage);

        _downLeftInitialUv =
            InitializeImage(_downLeftImage);

        _downRightInitialUv =
            InitializeImage(_downRightImage);

        // 初期状態は必ず非表示にする。
        _isAlerted = false;

        if (_displayRoot != null)
        {
            _displayRoot.SetActive(false);
        }

        ResetUvAnimation();
    }

    // Raycastを切って、元のUVを覚える(画像が無ければ空のRect)
    private static Rect InitializeImage(RawImage image)
    {
        if (image == null)
        {
            return default;
        }

        image.raycastTarget = false;

        return image.uvRect;
    }

    // 表示ルートのCanvasGroup(無ければ追加する。プレハブは編集しない)
    private CanvasGroup GetCanvasGroup()
    {
        if (_canvasGroup == null && _displayRoot != null)
        {
            _canvasGroup =
                _displayRoot.GetComponent<CanvasGroup>();

            if (_canvasGroup == null)
            {
                _canvasGroup =
                    _displayRoot.AddComponent<CanvasGroup>();
            }
        }

        return _canvasGroup;
    }

    public override void SetPresenter(
        CS_UIAttentionAlertPresenter presenter)
    {
        base.SetPresenter(presenter);
    }

    // =========================================================
    // 更新
    // =========================================================

    private void Update()
    {
        if (_isFadingOut)
        {
            // フェード中もUVスクロールは続ける
            UpdateUvAnimation();
            UpdateFadeOut();
            return;
        }

        if (!_isAlerted)
            return;

        UpdateUvAnimation();
    }

    private void UpdateFadeOut()
    {
        _fadeElapsed += Time.unscaledDeltaTime;

        float rate = _fadeOutDuration > 0f
            ? Mathf.Clamp01(_fadeElapsed / _fadeOutDuration)
            : 1f;

        CanvasGroup group = GetCanvasGroup();
        if (group != null)
            group.alpha = 1f - rate;

        if (rate >= 1f)
            FinishFadeOut();
    }

    private void FinishFadeOut()
    {
        _isFadingOut = false;
        _fadeElapsed = 0f;

        if (_displayRoot != null)
            _displayRoot.SetActive(false);

        ResetUvAnimation();
        SetAlpha(1f);
    }

    private void SetAlpha(float alpha)
    {
        CanvasGroup group = GetCanvasGroup();
        if (group != null)
            group.alpha = alpha;
    }

    // =========================================================
    // 表示・非表示
    // =========================================================

    /// <summary>
    /// 警戒UIの表示状態を変更する。
    /// </summary>
    public void SetAlerted(bool isAlerted)
    {
        bool stateChanged =
            _isAlerted != isAlerted;

        _isAlerted = isAlerted;

        if (isAlerted)
        {
            // フェード中に再び発見された場合は、フェードを止めて表示に戻す
            _isFadingOut = false;
            _fadeElapsed = 0f;
            SetAlpha(1f);

            if (_displayRoot != null &&
                !_displayRoot.activeSelf)
            {
                _displayRoot.SetActive(true);
            }

            if (stateChanged)
                RestartUvAnimation();

            return;
        }

        if (!stateChanged)
            return;

        // 非表示にする時はフェードアウトする
        bool isVisible =
            _displayRoot != null &&
            _displayRoot.activeInHierarchy;

        if (_fadeOutDuration > 0f && isVisible)
        {
            _isFadingOut = true;
            _fadeElapsed = 0f;
            return;
        }

        _isFadingOut = false;

        if (_displayRoot != null)
            _displayRoot.SetActive(false);

        ResetUvAnimation();
        SetAlpha(1f);
    }

    // =========================================================
    // UVスクロール
    // =========================================================

    private void UpdateUvAnimation()
    {
        if (_loopDuration <= 0f)
            return;

        _loopElapsed +=
            Time.unscaledDeltaTime;

        float loopRate = Mathf.Repeat(
            _loopElapsed / _loopDuration,
            1f
        );

        ApplyAll(loopRate);
    }

    // 上は同じ位相、下は_bottomPhaseOffsetだけずらして、4枚に反映する
    private void ApplyAll(float loopRate)
    {
        float topRate = loopRate;

        float bottomRate = Mathf.Repeat(
            loopRate + _bottomPhaseOffset,
            1f
        );

        // 左は左から右(-1)、右は右から左(+1)
        ApplyUvOffset(_upLeftImage, _upLeftInitialUv, topRate, true);
        ApplyUvOffset(_upRightImage, _upRightInitialUv, topRate, false);
        ApplyUvOffset(_downLeftImage, _downLeftInitialUv, bottomRate, true);
        ApplyUvOffset(_downRightImage, _downRightInitialUv, bottomRate, false);
    }

    private void ApplyUvOffset(
        RawImage rawImage,
        Rect initialUvRect,
        float rate,
        bool moveLeftToRight)
    {
        if (rawImage == null)
            return;

        float direction =
            moveLeftToRight ? -1f : 1f;

        float offsetX =
            rate *
            _uvScrollAmount *
            direction;

        rawImage.uvRect = new Rect(
            initialUvRect.x + offsetX,
            initialUvRect.y,
            initialUvRect.width,
            initialUvRect.height
        );
    }

    private void RestartUvAnimation()
    {
        _loopElapsed = 0f;

        ApplyAll(0f);
    }

    private void ResetUvAnimation()
    {
        _loopElapsed = 0f;

        if (_upLeftImage != null)
            _upLeftImage.uvRect = _upLeftInitialUv;

        if (_upRightImage != null)
            _upRightImage.uvRect = _upRightInitialUv;

        if (_downLeftImage != null)
            _downLeftImage.uvRect = _downLeftInitialUv;

        if (_downRightImage != null)
            _downRightImage.uvRect = _downRightInitialUv;
    }

    // =========================================================
    // Inspector値の補正
    // =========================================================

    private void OnValidate()
    {
        _loopDuration =
            Mathf.Max(
                0.01f,
                _loopDuration
            );

        _fadeOutDuration =
            Mathf.Max(
                0f,
                _fadeOutDuration
            );
    }
}