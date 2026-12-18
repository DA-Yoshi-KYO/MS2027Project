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
/// ロックオンマーカー(奇襲できる悪人に出るUI)のView。
///
/// レイヤー順(下から): 円(ATTACKの文字が回る輪) → 星形 → X → 中央のATTACK
///
/// ・入力方式によって画像を切り替える
/// ・表示中は、円をゆっくり右回転させ続ける(確定したあとも続ける)
/// ・1段階目(画面に出た瞬間):
///   フェードインなしで、一瞬で出す。星形の先端が、円に軽く刺さる
/// ・2段階目(Xボタンで奇襲が確定した瞬間):
///   ・星形が、円の内側へ、星が円から出ない位置まで動く
///   ・円が、スケール0まで一気に縮み、そのあと1.2倍ほどまで広がる(回転は続く)
///   ・中央のATTACKとXが、1.5倍ほどに大きくなる
///   この3つの動きは、同じタイミングで始まって、同じタイミングで終わる
/// ・動きは、頭の波が大きいイージング(行き過ぎてから戻る EaseOutBack)
/// </summary>
public class CS_UILockOnView :
    CS_BaseView<CS_UILockOnPresenter>
{
    // =========================================================
    // 星形1つ分の設定
    // =========================================================

    /// <summary>
    /// 星形の画像1つ分。
    /// 円の上・下・左・右などに置いた星形を、1つずつ入れる。
    /// シーン上の位置が、「先端が円に軽く刺さった位置」になる。
    /// </summary>
    [System.Serializable]
    private sealed class StarPart
    {
        [Tooltip("星形の画像")]
        [SerializeField]
        private RectTransform _rect;

        [Tooltip(
            "円の中心から見て、この星形が出ている向き。" +
            "上なら(0,1)、下なら(0,-1)、右なら(1,0)、左なら(-1,0)。" +
            "星形は、この向きと反対(円の内側)へ動く"
        )]
        [SerializeField]
        private Vector2 _outwardDirection = Vector2.up;

        public RectTransform rect =>
            _rect;

        public Vector2 outwardDirection =>
            _outwardDirection;
    }

    // =========================================================
    // 動きの段階
    // =========================================================

    private enum AmbushPhase
    {
        // 動いていない(刺さった状態、または確定後の状態で止まっている)
        Idle,

        // 1段階目: 出現
        Appear,

        // 2段階目: 確定
        Confirm,
    }

    // =========================================================
    // Inspector
    // =========================================================

    [Header("位置を変更するロックオンマーカー")]
    [SerializeField]
    private RectTransform _markerRect;

    [Header("拡縮対象(未使用でも可。これまでの設定を残してある)")]
    [SerializeField]
    private RectTransform _animationRoot;

    [Header("キーボード＆マウス用")]
    [SerializeField]
    private GameObject _keyboardMouseMarkerRoot;

    [SerializeField]
    private Image _keyboardMouseLockOnImage;

    [Tooltip("キーボード＆マウスの時の「Xボタン」の画像。確定の時に大きくなる")]
    [SerializeField]
    private RectTransform _keyboardMouseButtonRect;

    [Header("コントローラー用")]
    [SerializeField]
    private GameObject _controllerMarkerRoot;

    [SerializeField]
    private Image _controllerLockOnImage;

    [Tooltip("コントローラーの時の「Xボタン」の画像。確定の時に大きくなる")]
    [SerializeField]
    private RectTransform _controllerButtonRect;

    [Header("円(ATTACKの文字が回る輪)")]

    [Tooltip("回転と、確定の時の拡縮をする円の画像")]
    [SerializeField]
    private RectTransform _circleRect;

    [Tooltip("円の回転の速さ(1秒に何度)。プラスで右回り(時計回り)")]
    [SerializeField]
    private float _rotationSpeed = 30f;

    [Header("星形")]

    [Tooltip("星形の画像と、出ている向き。上下左右にある星形を、1つずつ入れる")]
    [SerializeField]
    private StarPart[] _starParts;

    [Tooltip(
        "出現の始まりの位置。刺さった位置(シーン上の位置)から、外へ離れている距離(ピクセル)。" +
        "ここから刺さる位置へ動く"
    )]
    [Min(0f)]
    [SerializeField]
    private float _appearStarDistance = 30f;

    [Tooltip(
        "確定の時の位置。刺さった位置から、円の内側へ入る距離(ピクセル)。" +
        "星形が円から出ない位置になるまで大きくする"
    )]
    [Min(0f)]
    [SerializeField]
    private float _confirmStarInwardDistance = 60f;

    [Header("中央のATTACK")]

    [Tooltip("確定の時に大きくなる、中央のATTACKの画像")]
    [SerializeField]
    private RectTransform _attackRect;

    [Header("1段階目: 出現")]

    [Tooltip("星形が、円に刺さるまでの時間(秒)")]
    [Min(0.01f)]
    [SerializeField]
    private float _appearDuration = 0.3f;

    [Header("2段階目: 確定")]

    [Tooltip("星形・円・ATTACKとXの動きの時間(秒)。3つは同じ時間で動く")]
    [Min(0.01f)]
    [SerializeField]
    private float _confirmDuration = 0.4f;

    [Tooltip("確定のあと、円が広がる大きさ(元の大きさに対する倍率)")]
    [Min(0.01f)]
    [SerializeField]
    private float _circleConfirmScale = 1.2f;

    [Tooltip("確定のあと、中央のATTACKとXが大きくなる倍率")]
    [Min(0.01f)]
    [SerializeField]
    private float _textConfirmScale = 1.5f;

    [Header("イージング")]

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

    private bool _isVisible;

    // 今の入力方式
    private bool _isKeyboardMouse = true;

    // 奇襲が確定している状態か(非表示の間に確定しても、覚えておく)
    private bool _isConfirmed;

    private AmbushPhase _phase = AmbushPhase.Idle;
    private float _phaseElapsed;

    // 円の今の回転角(度)
    private float _circleAngle;

    // シーン上の元の状態(Awakeで覚える)
    private Vector2[] _starBasePositions;
    private Vector3 _circleBaseScale = Vector3.one;
    private Vector3 _attackBaseScale = Vector3.one;
    private Vector3 _keyboardButtonBaseScale = Vector3.one;
    private Vector3 _controllerButtonBaseScale = Vector3.one;

    // 今の動きの値(毎フレーム、これを各画像へ反映する)
    // 星形が、刺さった位置から、外へ離れている距離(マイナスなら内側)
    private float _starOffset;

    // 円と、文字(ATTACKとX)の、元の大きさに対する倍率
    private float _circleScale = 1f;
    private float _textScale = 1f;

    // 確定が始まった時の、星形の位置(そこから動き出す)
    private float _confirmStartStarOffset;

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

        CaptureBaseState();

        SetVisible(false);
    }

    /// <summary>シーン上の元の位置と大きさを覚える。</summary>
    private void CaptureBaseState()
    {
        int starCount =
            _starParts != null
                ? _starParts.Length
                : 0;

        _starBasePositions =
            new Vector2[starCount];

        for (int i = 0;
             i < starCount;
             i++)
        {
            if (_starParts[i] != null &&
                _starParts[i].rect != null)
            {
                _starBasePositions[i] =
                    _starParts[i].rect.anchoredPosition;
            }
        }

        if (_circleRect != null)
        {
            _circleBaseScale =
                _circleRect.localScale;
        }

        if (_attackRect != null)
        {
            _attackBaseScale =
                _attackRect.localScale;
        }

        if (_keyboardMouseButtonRect != null)
        {
            _keyboardButtonBaseScale =
                _keyboardMouseButtonRect.localScale;
        }

        if (_controllerButtonRect != null)
        {
            _controllerButtonBaseScale =
                _controllerButtonRect.localScale;
        }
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

        ResetPose();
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

        float deltaTime =
            Time.unscaledDeltaTime;

        UpdateRotation(deltaTime);
        UpdatePhase(deltaTime);

        ApplyPose();
    }

    // =========================================================
    // 表示・非表示
    // =========================================================

    /// <summary>
    /// ロックオンマーカー全体の表示を切り替える。
    /// 表示された瞬間は、フェードインなしで、一瞬で出る。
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
            ResetPose();
            return;
        }

        if (wasVisible)
            return;

        if (_isConfirmed)
        {
            // 非表示の間に確定していた時は、確定後の姿で、すぐ出す。
            SetConfirmedPose();
        }
        else if (playAnimation)
        {
            StartAppear();
        }
        else
        {
            SetRestPose();
        }

        ApplyPose();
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
    // 奇襲(出現・確定)
    // =========================================================

    /// <summary>
    /// 奇襲が確定した瞬間の動きを再生する(Xボタンで確定した時)。
    /// 表示していない間に呼ばれた時は、確定した状態だけを覚えておく。
    /// </summary>
    public void PlayConfirm()
    {
        if (_isConfirmed)
            return;

        _isConfirmed = true;

        if (!_isVisible)
            return;

        _confirmStartStarOffset =
            _starOffset;

        _phase = AmbushPhase.Confirm;
        _phaseElapsed = 0f;
    }

    /// <summary>
    /// 確定の状態を解除する(対象が変わった時など)。
    /// 表示中なら、出現の動きを、最初から再生する。
    /// </summary>
    public void ResetAmbush()
    {
        if (!_isConfirmed)
            return;

        _isConfirmed = false;

        if (!_isVisible)
            return;

        StartAppear();
        ApplyPose();
    }

    /// <summary>
    /// 表示中に、対象が別の悪人に変わった時、出現の動きを最初から再生する。
    /// </summary>
    public void RestartAppear()
    {
        if (!_isVisible ||
            _isConfirmed)
        {
            return;
        }

        StartAppear();
        ApplyPose();
    }

    private void StartAppear()
    {
        _phase = AmbushPhase.Appear;
        _phaseElapsed = 0f;

        _starOffset = _appearStarDistance;
        _circleScale = 1f;
        _textScale = 1f;
    }

    // =========================================================
    // 動きの更新
    // =========================================================

    /// <summary>円を、右回り(時計回り)に回し続ける。</summary>
    private void UpdateRotation(float deltaTime)
    {
        _circleAngle -=
            _rotationSpeed *
            deltaTime;

        // 値が大きくなりすぎないようにする
        if (_circleAngle < -360f)
        {
            _circleAngle += 360f;
        }
        else if (_circleAngle > 360f)
        {
            _circleAngle -= 360f;
        }
    }

    private void UpdatePhase(float deltaTime)
    {
        switch (_phase)
        {
            case AmbushPhase.Appear:
                UpdateAppear(deltaTime);
                break;

            case AmbushPhase.Confirm:
                UpdateConfirm(deltaTime);
                break;
        }
    }

    /// <summary>1段階目: 星形が、外から、円に刺さる。</summary>
    private void UpdateAppear(float deltaTime)
    {
        _phaseElapsed += deltaTime;

        float rate =
            Mathf.Clamp01(
                _phaseElapsed /
                _appearDuration
            );

        float eased =
            EaseOutBack(rate);

        _starOffset =
            Mathf.LerpUnclamped(
                _appearStarDistance,
                0f,
                eased
            );

        if (rate >= 1f)
        {
            SetRestPose();
        }
    }

    /// <summary>
    /// 2段階目: 星形・円・文字を、同じ時間で動かす。
    /// 円は、最初にスケール0になり、そこから広がる。
    /// </summary>
    private void UpdateConfirm(float deltaTime)
    {
        _phaseElapsed += deltaTime;

        float rate =
            Mathf.Clamp01(
                _phaseElapsed /
                _confirmDuration
            );

        float eased =
            EaseOutBack(rate);

        // 星形: 今の位置から、円の内側へ
        _starOffset =
            Mathf.LerpUnclamped(
                _confirmStartStarOffset,
                -_confirmStarInwardDistance,
                eased
            );

        // 円: スケール0から、1.2倍へ(開始の瞬間は、必ず0)
        _circleScale =
            Mathf.LerpUnclamped(
                0f,
                _circleConfirmScale,
                eased
            );

        // ATTACKとX: 1倍から、1.5倍へ
        _textScale =
            Mathf.LerpUnclamped(
                1f,
                _textConfirmScale,
                eased
            );

        if (rate >= 1f)
        {
            SetConfirmedPose();
        }
    }

    // =========================================================
    // 姿勢(星形・円・文字の値)
    // =========================================================

    /// <summary>刺さった状態(通常の状態)で止める。</summary>
    private void SetRestPose()
    {
        _phase = AmbushPhase.Idle;

        _starOffset = 0f;
        _circleScale = 1f;
        _textScale = 1f;
    }

    /// <summary>確定後の状態で止める。</summary>
    private void SetConfirmedPose()
    {
        _phase = AmbushPhase.Idle;

        _starOffset = -_confirmStarInwardDistance;
        _circleScale = _circleConfirmScale;
        _textScale = _textConfirmScale;
    }

    /// <summary>非表示になる時や無効になる時に、元の状態へ戻す。</summary>
    private void ResetPose()
    {
        _phase = AmbushPhase.Idle;
        _phaseElapsed = 0f;

        _starOffset = 0f;
        _circleScale = 1f;
        _textScale = 1f;

        ApplyPose();
    }

    /// <summary>今の値を、星形・円・ATTACK・Xの画像へ反映する。</summary>
    private void ApplyPose()
    {
        ApplyStars();

        if (_circleRect != null)
        {
            _circleRect.localRotation =
                Quaternion.Euler(
                    0f,
                    0f,
                    _circleAngle
                );

            _circleRect.localScale =
                _circleBaseScale *
                _circleScale;
        }

        if (_attackRect != null)
        {
            _attackRect.localScale =
                _attackBaseScale *
                _textScale;
        }

        // Xは、入力方式ごとの画像の、両方へ反映する(見えている方だけが、画面に出る)
        if (_keyboardMouseButtonRect != null)
        {
            _keyboardMouseButtonRect.localScale =
                _keyboardButtonBaseScale *
                _textScale;
        }

        if (_controllerButtonRect != null)
        {
            _controllerButtonRect.localScale =
                _controllerButtonBaseScale *
                _textScale;
        }
    }

    /// <summary>星形を、出ている向きに沿って動かす。</summary>
    private void ApplyStars()
    {
        if (_starParts == null ||
            _starBasePositions == null)
        {
            return;
        }

        for (int i = 0;
             i < _starParts.Length &&
             i < _starBasePositions.Length;
             i++)
        {
            StarPart star =
                _starParts[i];

            if (star == null ||
                star.rect == null)
            {
                continue;
            }

            Vector2 direction =
                star.outwardDirection;

            if (direction.sqrMagnitude > 0.0001f)
            {
                direction.Normalize();
            }

            star.rect.anchoredPosition =
                _starBasePositions[i] +
                direction *
                _starOffset;
        }
    }

    // =========================================================
    // イージング
    // =========================================================

    /// <summary>
    /// 頭の波が大きいイージング(EaseOutBack)。
    /// 最初に目標を行き過ぎてから、目標へ戻る。_easeOvershoot が大きいほど、行き過ぎる。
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
    // 入力方式による画像切り替え
    // =========================================================

    private void HandleInputTypeChanged(
        CS_CustomInputActionManager.InputType inputType)
    {
        ApplyInputType(inputType);
    }

    private void ApplyInputType(
        CS_CustomInputActionManager.InputType inputType)
    {
        bool isKeyboardMouse =
            inputType ==
            CS_CustomInputActionManager.InputType
                .KeyboardMouse;

        _isKeyboardMouse = isKeyboardMouse;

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
    // Inspector値補正
    // =========================================================

    private void OnValidate()
    {
        _appearDuration =
            Mathf.Max(
                0.01f,
                _appearDuration
            );

        _confirmDuration =
            Mathf.Max(
                0.01f,
                _confirmDuration
            );

        _circleConfirmScale =
            Mathf.Max(
                0.01f,
                _circleConfirmScale
            );

        _textConfirmScale =
            Mathf.Max(
                0.01f,
                _textConfirmScale
            );

        _appearStarDistance =
            Mathf.Max(
                0f,
                _appearStarDistance
            );

        _confirmStarInwardDistance =
            Mathf.Max(
                0f,
                _confirmStarInwardDistance
            );

        _easeOvershoot =
            Mathf.Max(
                0f,
                _easeOvershoot
            );
    }
}