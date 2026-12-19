/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-19 | 初回作成
 * ================================================ */

using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// SAオブジェクトの目印1つ分(Prefabに付ける)。
///
/// 通常の状態(視界にある間):
///   StealthAction_Icon と、その左右の Move(矢印)を出す。動きなし。
///
/// 展開(視界と照準が合って、RTを押せばSAできる状態になった時):
///   1. Iconが、右に360度回りながら、スケール0まで縮む
///   2. 縮み終わると同時に、Move が左右に開く。
///      その中心から、左右に広がる拡縮で、RTの画像が出てくる
///   3. 開ききると同時に、Move をもう1組、左右に出して、
///      外側へ動かしながら、フェードアウトさせる
///   3つの動きは、合わせて30フレーム(0.5秒)。頭の波が大きいイージング(EaseOutBack)
///
/// 展開が終わった(RTを押せなくなった)時は、すぐ通常の状態に戻す。
/// </summary>
public sealed class CS_UIStealthActionMarkerItem :
    MonoBehaviour
{
    // =========================================================
    // 動きの段階
    // =========================================================

    private enum Phase
    {
        // 通常の状態(動かない)
        Idle,

        // 1. Iconが回りながら縮む
        Icon,

        // 2. Moveが開き、RTが出てくる
        Open,

        // 3. 2組目のMoveが、外へ動きながら消える
        Extra,

        // 展開が終わった状態(RTが出ている)
        Expanded,
    }

    // =========================================================
    // Inspector
    // =========================================================

    [Header("通常の状態")]

    [Tooltip("StealthAction_Icon")]
    [SerializeField]
    private RectTransform _iconRect;

    [Tooltip("左のMove(矢印)")]
    [SerializeField]
    private RectTransform _arrowLeftRect;

    [Tooltip("右のMove(矢印)")]
    [SerializeField]
    private RectTransform _arrowRightRect;

    [Header("展開(RTの画像)")]

    [Tooltip("コントローラーのとき出るRTの画像(MOVEの文字つき)。非表示にしておく")]
    [SerializeField]
    private RectTransform _controllerBadgeRect;

    [Tooltip("キーボードのとき出るキーの画像。無ければ空にする(その時はRTの画像を使う)。非表示にしておく")]
    [SerializeField]
    private RectTransform _keyboardBadgeRect;

    [Header("展開のあとに、外へ動いて消える矢印")]

    [Tooltip("左側の矢印の画像。通常の矢印と同じ画像にする。非表示にしておく")]
    [SerializeField]
    private Image _extraArrowLeftImage;

    [Tooltip("右側の矢印の画像。通常の矢印と同じ画像にする。非表示にしておく")]
    [SerializeField]
    private Image _extraArrowRightImage;

    [Header("動きの時間(フレーム)")]

    [Tooltip("1秒のフレーム数(30フレームを0.5秒にするなら60)")]
    [Min(1f)]
    [SerializeField]
    private float _frameRate = 60f;

    [Tooltip("1. Iconが回りながら縮む長さ(フレーム)")]
    [Min(1f)]
    [SerializeField]
    private float _iconFrames = 10f;

    [Tooltip("2. Moveが開き、RTが出てくる長さ(フレーム)")]
    [Min(1f)]
    [SerializeField]
    private float _openFrames = 10f;

    [Tooltip("3. 2組目のMoveが、外へ動きながら消える長さ(フレーム)")]
    [Min(1f)]
    [SerializeField]
    private float _extraFrames = 10f;

    [Header("動きの大きさ")]

    [Tooltip("Moveが外へ開く距離(ピクセル)")]
    [Min(0f)]
    [SerializeField]
    private float _arrowOpenDistance = 60f;

    [Tooltip("2組目のMoveが、外へ動く距離(ピクセル)")]
    [Min(0f)]
    [SerializeField]
    private float _extraTravel = 60f;

    [Tooltip(
        "頭の波(行き過ぎる量)。大きいほど、最初に大きく行き過ぎてから戻る。" +
        "標準は1.7、初期値は少し強め"
    )]
    [Min(0f)]
    [SerializeField]
    private float _easeOvershoot = 2.5f;

    // =========================================================
    // 内部フィールド
    // =========================================================

    private Phase _phase = Phase.Idle;
    private float _elapsed;

    private bool _isExpanded;
    private bool _isKeyboardMouse = true;

    // シーン上の元の状態(Awakeで覚える)
    private Vector3 _iconBaseScale = Vector3.one;
    private Vector2 _arrowLeftBasePosition;
    private Vector2 _arrowRightBasePosition;
    private Vector3 _controllerBadgeBaseScale = Vector3.one;
    private Vector3 _keyboardBadgeBaseScale = Vector3.one;
    private float _extraLeftBaseAlpha = 1f;
    private float _extraRightBaseAlpha = 1f;

    // 2組目の矢印が、動き始める位置
    private Vector2 _extraLeftStart;
    private Vector2 _extraRightStart;

    // =========================================================
    // 初期化
    // =========================================================

    private void Awake()
    {
        if (_iconRect != null)
        {
            _iconBaseScale =
                _iconRect.localScale;
        }

        if (_arrowLeftRect != null)
        {
            _arrowLeftBasePosition =
                _arrowLeftRect.anchoredPosition;
        }

        if (_arrowRightRect != null)
        {
            _arrowRightBasePosition =
                _arrowRightRect.anchoredPosition;
        }

        if (_controllerBadgeRect != null)
        {
            _controllerBadgeBaseScale =
                _controllerBadgeRect.localScale;
        }

        if (_keyboardBadgeRect != null)
        {
            _keyboardBadgeBaseScale =
                _keyboardBadgeRect.localScale;
        }

        if (_extraArrowLeftImage != null)
        {
            _extraLeftBaseAlpha =
                _extraArrowLeftImage.color.a;
        }

        if (_extraArrowRightImage != null)
        {
            _extraRightBaseAlpha =
                _extraArrowRightImage.color.a;
        }

        DisableRaycastTargets();

        ResetState();
    }

    /// <summary>目印が入力を遮らないようにする。</summary>
    private void DisableRaycastTargets()
    {
        Graphic[] graphics =
            GetComponentsInChildren<Graphic>(true);

        for (int i = 0;
             i < graphics.Length;
             i++)
        {
            graphics[i].raycastTarget = false;
        }
    }

    // =========================================================
    // 公開
    // =========================================================

    /// <summary>Canvas上の位置を設定する。</summary>
    public void SetPosition(Vector2 anchoredPosition)
    {
        (transform as RectTransform).anchoredPosition =
            anchoredPosition;
    }

    /// <summary>
    /// 展開するかを設定する。
    /// trueになった時に、展開の動きを再生する。falseになったら、すぐ通常の状態に戻す。
    /// </summary>
    public void SetExpanded(bool isExpanded)
    {
        if (_isExpanded == isExpanded)
        {
            return;
        }

        _isExpanded = isExpanded;

        if (isExpanded)
        {
            StartExpand();
        }
        else
        {
            ResetState();
        }
    }

    /// <summary>入力方式を設定する(出すRTの画像を切り替える)。</summary>
    public void SetInputType(bool isKeyboardMouse)
    {
        _isKeyboardMouse = isKeyboardMouse;

        // 展開中や展開後なら、出す画像を入れ替える
        if (_phase == Phase.Open ||
            _phase == Phase.Extra ||
            _phase == Phase.Expanded)
        {
            ShowBadge();
        }
    }

    /// <summary>通常の状態に戻す。</summary>
    public void ResetState()
    {
        _phase = Phase.Idle;
        _elapsed = 0f;
        _isExpanded = false;

        if (_iconRect != null)
        {
            _iconRect.localScale = _iconBaseScale;
            _iconRect.localRotation = Quaternion.identity;
        }

        if (_arrowLeftRect != null)
        {
            _arrowLeftRect.anchoredPosition =
                _arrowLeftBasePosition;
        }

        if (_arrowRightRect != null)
        {
            _arrowRightRect.anchoredPosition =
                _arrowRightBasePosition;
        }

        HideBadges();
        HideExtraArrows();
    }

    // =========================================================
    // 展開の動き
    // =========================================================

    private void StartExpand()
    {
        _phase = Phase.Icon;
        _elapsed = 0f;
    }

    private void Update()
    {
        if (_phase == Phase.Idle ||
            _phase == Phase.Expanded)
        {
            return;
        }

        _elapsed += Time.unscaledDeltaTime;

        switch (_phase)
        {
            case Phase.Icon:
                UpdateIcon();
                break;

            case Phase.Open:
                UpdateOpen();
                break;

            case Phase.Extra:
                UpdateExtra();
                break;
        }
    }

    /// <summary>1. Iconを、右に360度回しながら、スケール0まで縮める。</summary>
    private void UpdateIcon()
    {
        float rate =
            GetRate(_iconFrames);

        float eased =
            EaseOutBack(rate);

        if (_iconRect != null)
        {
            // 行き過ぎて、マイナスの大きさ(裏返り)にならないようにする
            float scale =
                Mathf.Max(
                    0f,
                    1f - eased
                );

            _iconRect.localScale =
                _iconBaseScale *
                scale;

            // 右回り(時計回り)に360度
            _iconRect.localRotation =
                Quaternion.Euler(
                    0f,
                    0f,
                    -360f * eased
                );
        }

        if (rate < 1f)
        {
            return;
        }

        // 縮み終わり。Iconは消えて、Moveが開く段階へ
        if (_iconRect != null)
        {
            _iconRect.localScale = Vector3.zero;
            _iconRect.localRotation = Quaternion.identity;
        }

        _phase = Phase.Open;
        _elapsed = 0f;

        ShowBadge();

        SetBadgeScaleX(0f);
    }

    /// <summary>2. Moveを左右に開き、中心から、RTの画像を左右に広げる。</summary>
    private void UpdateOpen()
    {
        float rate =
            GetRate(_openFrames);

        float eased =
            EaseOutBack(rate);

        SetArrowOpen(eased);

        // 中心から、左右に広がる拡縮
        SetBadgeScaleX(
            Mathf.Max(
                0f,
                eased
            )
        );

        if (rate < 1f)
        {
            return;
        }

        // 開ききった。2組目のMoveを出す段階へ
        SetArrowOpen(1f);
        SetBadgeScaleX(1f);

        _phase = Phase.Extra;
        _elapsed = 0f;

        StartExtraArrows();
    }

    /// <summary>3. 2組目のMoveを、外へ動かしながら、フェードアウトさせる。</summary>
    private void UpdateExtra()
    {
        float rate =
            GetRate(_extraFrames);

        float eased =
            EaseOutBack(rate);

        float alphaRate =
            1f - rate;

        MoveExtraArrow(
            _extraArrowLeftImage,
            _extraLeftStart,
            -1f,
            eased,
            _extraLeftBaseAlpha * alphaRate
        );

        MoveExtraArrow(
            _extraArrowRightImage,
            _extraRightStart,
            1f,
            eased,
            _extraRightBaseAlpha * alphaRate
        );

        if (rate < 1f)
        {
            return;
        }

        HideExtraArrows();

        _phase = Phase.Expanded;
        _elapsed = 0f;
    }

    // =========================================================
    // Move(矢印)
    // =========================================================

    /// <summary>Moveを、元の位置から、外側へ openRate の割合だけ開く。</summary>
    private void SetArrowOpen(float openRate)
    {
        if (_arrowLeftRect != null)
        {
            _arrowLeftRect.anchoredPosition =
                _arrowLeftBasePosition +
                Vector2.left *
                _arrowOpenDistance *
                openRate;
        }

        if (_arrowRightRect != null)
        {
            _arrowRightRect.anchoredPosition =
                _arrowRightBasePosition +
                Vector2.right *
                _arrowOpenDistance *
                openRate;
        }
    }

    /// <summary>開ききったMoveの位置に、2組目のMoveを出す。</summary>
    private void StartExtraArrows()
    {
        _extraLeftStart =
            _arrowLeftBasePosition +
            Vector2.left *
            _arrowOpenDistance;

        _extraRightStart =
            _arrowRightBasePosition +
            Vector2.right *
            _arrowOpenDistance;

        MoveExtraArrow(
            _extraArrowLeftImage,
            _extraLeftStart,
            -1f,
            0f,
            _extraLeftBaseAlpha
        );

        MoveExtraArrow(
            _extraArrowRightImage,
            _extraRightStart,
            1f,
            0f,
            _extraRightBaseAlpha
        );
    }

    private void MoveExtraArrow(
        Image image,
        Vector2 start,
        float direction,
        float eased,
        float alpha)
    {
        if (image == null)
        {
            return;
        }

        if (!image.gameObject.activeSelf)
        {
            image.gameObject.SetActive(true);
        }

        image.rectTransform.anchoredPosition =
            start +
            Vector2.right *
            direction *
            _extraTravel *
            eased;

        Color color =
            image.color;

        color.a =
            Mathf.Clamp01(alpha);

        image.color = color;
    }

    private void HideExtraArrows()
    {
        if (_extraArrowLeftImage != null)
        {
            _extraArrowLeftImage.gameObject.SetActive(false);
        }

        if (_extraArrowRightImage != null)
        {
            _extraArrowRightImage.gameObject.SetActive(false);
        }
    }

    // =========================================================
    // RTの画像
    // =========================================================

    /// <summary>今の入力方式のRTの画像を返す。無ければ、もう一方を返す。</summary>
    private RectTransform GetBadgeRect()
    {
        RectTransform preferred =
            _isKeyboardMouse
                ? _keyboardBadgeRect
                : _controllerBadgeRect;

        if (preferred != null)
        {
            return preferred;
        }

        return
            _isKeyboardMouse
                ? _controllerBadgeRect
                : _keyboardBadgeRect;
    }

    private Vector3 GetBadgeBaseScale()
    {
        RectTransform badge =
            GetBadgeRect();

        if (badge == _keyboardBadgeRect)
        {
            return _keyboardBadgeBaseScale;
        }

        return _controllerBadgeBaseScale;
    }

    /// <summary>今の入力方式の画像だけを表示する。</summary>
    private void ShowBadge()
    {
        RectTransform current =
            GetBadgeRect();

        SetActive(
            _controllerBadgeRect,
            _controllerBadgeRect == current
        );

        SetActive(
            _keyboardBadgeRect,
            _keyboardBadgeRect == current
        );

        // 展開が終わっている時は、そのまま、全部開いた大きさにする
        if (_phase == Phase.Extra ||
            _phase == Phase.Expanded)
        {
            SetBadgeScaleX(1f);
        }
    }

    private void HideBadges()
    {
        SetActive(_controllerBadgeRect, false);
        SetActive(_keyboardBadgeRect, false);
    }

    /// <summary>RTの画像の横の大きさを、中心から広げる(0で見えない、1で元の大きさ)。</summary>
    private void SetBadgeScaleX(float rate)
    {
        RectTransform badge =
            GetBadgeRect();

        if (badge == null)
        {
            return;
        }

        Vector3 baseScale =
            GetBadgeBaseScale();

        badge.localScale =
            new Vector3(
                baseScale.x * rate,
                baseScale.y,
                baseScale.z
            );
    }

    private static void SetActive(
        RectTransform rect,
        bool isActive)
    {
        if (rect == null ||
            rect.gameObject.activeSelf == isActive)
        {
            return;
        }

        rect.gameObject.SetActive(isActive);
    }

    // =========================================================
    // 時間・イージング
    // =========================================================

    /// <summary>今の段階の進み具合(0〜1)。フレーム数を秒に直して求める。</summary>
    private float GetRate(float frames)
    {
        float duration =
            frames /
            Mathf.Max(
                1f,
                _frameRate
            );

        return Mathf.Clamp01(
            _elapsed /
            duration
        );
    }

    /// <summary>
    /// 頭の波が大きいイージング(EaseOutBack)。
    /// 最初に目標を行き過ぎてから、目標へ戻る。
    /// </summary>
    private float EaseOutBack(float rate)
    {
        float c1 = _easeOvershoot;
        float c3 = c1 + 1f;

        float shifted =
            rate - 1f;

        return
            1f +
            c3 * shifted * shifted * shifted +
            c1 * shifted * shifted;
    }

    // =========================================================
    // Inspector値の補正
    // =========================================================

    private void OnValidate()
    {
        _frameRate =
            Mathf.Max(
                1f,
                _frameRate
            );

        _iconFrames =
            Mathf.Max(
                1f,
                _iconFrames
            );

        _openFrames =
            Mathf.Max(
                1f,
                _openFrames
            );

        _extraFrames =
            Mathf.Max(
                1f,
                _extraFrames
            );

        _arrowOpenDistance =
            Mathf.Max(
                0f,
                _arrowOpenDistance
            );

        _extraTravel =
            Mathf.Max(
                0f,
                _extraTravel
            );

        _easeOvershoot =
            Mathf.Max(
                0f,
                _easeOvershoot
            );
    }
}