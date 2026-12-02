/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-10-21 | 初回作成
 * ================================================ */

using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ロックオンマーカーのView。
/// ・入力方式によって画像を切り替える
/// ・表示中は最小倍率と最大倍率の間で拡縮を繰り返す
/// ・拡縮するのは「ボタン部分」だけにできる(入力方式ごとに指定する)。
///   「Attack」などの文字や枠は拡縮せず、そのまま動かない。
///   ボタン部分を指定しなかった時は、これまでどおり _animationRoot 全体を拡縮する
/// </summary>
public class CS_UILockOnView :
    CS_BaseView<CS_UILockOnPresenter>
{
    // =========================================================
    // Inspector
    // =========================================================

    [Header("位置を変更するロックオンマーカー")]
    [SerializeField]
    private RectTransform _markerRect;

    [Header("拡縮対象")]
    [SerializeField]
    private RectTransform _animationRoot;

    [Header("キーボード＆マウス用")]
    [SerializeField]
    private GameObject _keyboardMouseMarkerRoot;

    [SerializeField]
    private Image _keyboardMouseLockOnImage;

    // 追加
    [Tooltip("任意。キーボード＆マウスの時に拡縮する「ボタン部分」。設定すると、ここだけが拡縮する。空なら _animationRoot 全体を拡縮する(これまでどおり)")]
    [SerializeField]
    private RectTransform _keyboardMouseButtonRect;

    [Header("コントローラー用")]
    [SerializeField]
    private GameObject _controllerMarkerRoot;

    [SerializeField]
    private Image _controllerLockOnImage;

    // 追加
    [Tooltip("任意。コントローラーの時に拡縮する「ボタン部分」。設定すると、ここだけが拡縮する。空なら _animationRoot 全体を拡縮する(これまでどおり)")]
    [SerializeField]
    private RectTransform _controllerButtonRect;

    [Header("拡縮アニメーション")]

    [Tooltip("最小倍率から最大倍率へ変化する秒数")]
    [Min(0.01f)]
    [SerializeField]
    private float _scaleAnimationDuration = 0.5f;

    [Tooltip("拡縮アニメーションの最小倍率")]
    [Min(0.01f)]
    [SerializeField]
    private float _minimumScale = 0.7f;

    [Tooltip("拡縮アニメーションの最大倍率")]
    [Min(0.01f)]
    [SerializeField]
    private float _maximumScale = 1f;

    // =========================================================
    // 内部フィールド
    // =========================================================

    private float _animationElapsed;
    private bool _isVisible;

    // 追加: 今の入力方式(拡縮するボタン部分を選ぶために覚えておく)
    private bool _isKeyboardMouse = true;

    // =========================================================
    // 初期化
    // =========================================================

    private void Awake()
    {
        if (_keyboardMouseLockOnImage != null)
        {
            _keyboardMouseLockOnImage.raycastTarget =
                false;
        }

        if (_controllerLockOnImage != null)
        {
            _controllerLockOnImage.raycastTarget =
                false;
        }

        SetVisible(false);
    }

    private void OnEnable()
    {
        CS_CustomInputActionManager.instance
            .onInputTypeChanged +=
            HandleInputTypeChanged;

        ApplyInputType(
            CS_CustomInputActionManager.instance
                .currentInputType
        );
    }

    private void OnDisable()
    {
        CS_CustomInputActionManager.instance
            .onInputTypeChanged -=
            HandleInputTypeChanged;

        ResetScaleAnimation();
    }

    public override void SetPresenter(
        CS_UILockOnPresenter presenter)
    {
        base.SetPresenter(presenter);
    }

    // =========================================================
    // 更新
    // =========================================================

    private void Update()
    {
        if (!_isVisible)
            return;

        UpdateScaleAnimation();
    }

    // =========================================================
    // 表示・非表示
    // =========================================================

    /// <summary>
    /// ロックオンマーカー全体の表示を切り替える。
    /// </summary>
    public void SetVisible(
        bool isVisible,
        bool playAnimation = true)
    {
        if (_markerRect == null)
            return;

        bool wasVisible = _isVisible;

        _isVisible = isVisible;

        _markerRect.gameObject.SetActive(
            isVisible
        );

        if (!isVisible)
        {
            ResetScaleAnimation();
            return;
        }

        if (!wasVisible && playAnimation)
        {
            RestartScaleAnimation();
        }
        else if (!wasVisible)
        {
            SetScale(_maximumScale);
        }
    }

    /// <summary>
    /// Canvas上のロックオン位置を設定する。
    /// </summary>
    public void SetPosition(
        Vector2 anchoredPosition)
    {
        if (_markerRect == null)
            return;

        _markerRect.anchoredPosition =
            anchoredPosition;
    }

    // =========================================================
    // 入力方式による画像切り替え
    // =========================================================

    private void HandleInputTypeChanged(
        CS_CustomInputActionManager.InputType inputType)
    {
        ApplyInputType(inputType);

        // 表示中に画像が切り替わった場合は、
        // 拡縮アニメーションを最初から再生する。
        if (_isVisible)
        {
            RestartScaleAnimation();
        }
    }

    private void ApplyInputType(
        CS_CustomInputActionManager.InputType inputType)
    {
        bool isKeyboardMouse =
            inputType ==
            CS_CustomInputActionManager.InputType
                .KeyboardMouse;

        // 追加: 入力方式が変わると、拡縮する対象も変わる。
        // 前の対象が、拡縮の途中の大きさのまま残らないように、元の大きさに戻しておく
        RectTransform previousTarget = GetScaleTarget();

        _isKeyboardMouse = isKeyboardMouse;

        RectTransform nextTarget = GetScaleTarget();

        if (previousTarget != null &&
            previousTarget != nextTarget)
        {
            previousTarget.localScale =
                Vector3.one * _maximumScale;
        }

        if (_keyboardMouseMarkerRoot != null)
        {
            _keyboardMouseMarkerRoot.SetActive(
                isKeyboardMouse
            );
        }

        if (_controllerMarkerRoot != null)
        {
            _controllerMarkerRoot.SetActive(
                !isKeyboardMouse
            );
        }
    }

    // =========================================================
    // ループ拡縮アニメーション
    // =========================================================

    private void UpdateScaleAnimation()
    {
        if (GetScaleTarget() == null)
            return;

        if (_scaleAnimationDuration <= 0f)
        {
            SetScale(_maximumScale);
            return;
        }

        _animationElapsed +=
            Time.unscaledDeltaTime;

        float animationRate =
            _animationElapsed /
            _scaleAnimationDuration;

        // 0 → 1 → 0 → 1を繰り返す。
        float pingPongRate = Mathf.PingPong(
            animationRate,
            1f
        );

        // 切り返しを滑らかにする。
        float smoothRate = Mathf.SmoothStep(
            0f,
            1f,
            pingPongRate
        );

        float scale = Mathf.Lerp(
            _minimumScale,
            _maximumScale,
            smoothRate
        );

        SetScale(scale);
    }

    private void RestartScaleAnimation()
    {
        _animationElapsed = 0f;
        SetScale(_minimumScale);
    }

    private void ResetScaleAnimation()
    {
        _animationElapsed = 0f;
        SetScale(_maximumScale);
    }

    private void SetScale(float scale)
    {
        RectTransform target = GetScaleTarget();

        if (target == null)
            return;

        target.localScale =
            Vector3.one * scale;
    }

    /// <summary>
    /// 追加: 今の入力方式で、拡縮する対象を返す。
    /// ・入力方式ごとの「ボタン部分」が設定されていれば、そこだけを拡縮する
    /// ・設定されていなければ、これまでどおり _animationRoot 全体を拡縮する
    /// </summary>
    private RectTransform GetScaleTarget()
    {
        RectTransform buttonRect =
            _isKeyboardMouse
                ? _keyboardMouseButtonRect
                : _controllerButtonRect;

        return
            buttonRect != null
                ? buttonRect
                : _animationRoot;
    }

    // =========================================================
    // Inspector値補正
    // =========================================================

    private void OnValidate()
    {
        _scaleAnimationDuration =
            Mathf.Max(
                0.01f,
                _scaleAnimationDuration
            );

        _minimumScale =
            Mathf.Max(
                0.01f,
                _minimumScale
            );

        _maximumScale =
            Mathf.Max(
                _minimumScale,
                _maximumScale
            );
    }
}
