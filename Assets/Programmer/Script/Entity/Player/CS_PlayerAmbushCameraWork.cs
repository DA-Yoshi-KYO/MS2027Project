using UnityEngine;

/*
 * 奇襲のカメラワーク(自分の画面だけ)
 * 飛び込みを追いかける・当たる瞬間にプレイヤーへ寄せる・命中で一瞬ズームする・当ててからプレイヤーに注目させる・次の標的と2人を画面に収める、をそれぞれオン・オフして試せるようにしたもの
 * (ゲームロジック側はこのクラスの存在を知らない。外しても奇襲は動く)
 *
 * 制作者：　中出峻輔
 */

// ========================================
/*
 * メモ
 * ・飛び込みを追いかける(_useChase): 飛び込み〜当たる瞬間(CS_PlayerAmbush.isLunging)の間、カメラの注視点がプレイヤーに少し遅れて付いていく
 *   (プレイヤーが画面の奥へ飛び込んでいくように見える)。遅れは水平だけで、_chaseMaxLag(m)まで。同時にカメラを_chaseDistanceAdd(m)引く
 *   当たったら、_chaseReturnTime秒かけて普段の位置へ戻す
 * ・当たる瞬間にプレイヤーへ寄せる(_useHitCloseUp): 当たる瞬間(onAmbushHitTiming)に、カメラを_closeUpDistance(m)だけ_closeUpInTime秒でプレイヤーへ寄せ、
 *   _closeUpHoldTime秒保ってから、_closeUpOutTime秒で戻す(プレイヤーが画面に大きく映る)
 *   飛び込みの追いかけで遅れていた注視点も、寄せる間(_closeUpInTime秒)にプレイヤーへ戻す(プレイヤーが画面の真ん中に来る)
 *   連続奇襲の2体目以降は、1体ごとに_closeUpGrowPerChain倍ずつ強くする(_closeUpMaxScale倍まで)
 * ・命中で一瞬ズーム(_usePunchZoom): 当たる瞬間(onAmbushHitTiming)に、画角を_punchFov(度)だけ_punchInTime秒で狭め、_punchOutTime秒で戻す
 *   連続奇襲の2体目以降は、1体ごとに_punchGrowPerChain倍ずつ強くする(_punchMaxScale倍まで)
 *   画角はCS_PlayerCameraFovが、いつもの画角にfovOffsetを足して決める(飛び込み中に広げた画角から一気に狭まるので、当たった感じが出る)
 * ・プレイヤーに注目させる(_usePlayerFocus): 当たる瞬間から、カメラをプレイヤーの斜め前(正面から_focusAngle度)の低い位置(_focusPitch度)へ回り込ませ、
 *   _focusDistance(m)寄せて、プレイヤーの顔・体を大きく映す(次の悪人は映さない)
 *   回り込ませる側は、カメラが動く量の少ない方。カメラだけを回す(CS_Player.SetCameraOrbit)ので、視点の向き(移動の向き)は変わらない
 *   続けるのは、当ててから_focusMinTime秒と、連続奇襲のスローの間(次の奇襲で溜め・飛び込みを始めるまで)。終わったら_focusOutTime秒で普段のカメラへ戻す
 *   注目している間は、2人を画面に収める方は使わない(どちらもオンなら、こちらを優先する)
 * ・2人を画面に収める(_useTwoShot): 当ててから次の奇襲を始めるまで、次に奇襲できる悪人(FindAmbushTarget)がいれば、
 *   カメラを横(_twoShotShoulder m)へずらして引き(_twoShotDistanceAdd m)、ずらした位置から次の悪人を見る向きへ回す
 *   → 次の悪人が画面の真ん中、プレイヤーが手前の横に映る。ずらす向きは、始めた時にカメラが動く量の少ない方に決め、終わるまで変えない
 *   向きはCS_Player.SetLookAnglesで指定する(CS_PlayerAmbushEffectの「次の奇襲対象へ向ける」より優先する。視点の操作も効いたまま)
 *   次の悪人がいなくなる・連続奇襲が終わる・次の奇襲で飛び込み始めると、向きの指定をやめ、ずらし・引きを_twoShotReturnTime秒かけて戻す
 * ・時間はすべてTime.timeScaleの影響を受けない時間で数える(連続奇襲のスロー中も普通の速さで動く)
 * ・自分の画面のプレイヤー(CS_Player.isLocalPlayer)だけ。見た目の演出用なので通信はしない
 * ・カメラのずらし・距離はCS_Player.SetCameraOffsetで渡す(CS_Playerがカメラを置く時に足す)
 */
// ========================================

[RequireComponent(typeof(CS_Player))]
[RequireComponent(typeof(CS_PlayerAmbush))]
public class CS_PlayerAmbushCameraWork : MonoBehaviour
{
    [Header("飛び込みを追いかける")]
    [SerializeField] private bool _useChase = true;                         // 飛び込みの間、カメラが少し遅れて追いかけるか
    [SerializeField][Min(0.01f)] private float _chaseLagTime = 0.12f;       // 追いかける遅れ(秒。大きいほど遅れる)
    [SerializeField][Min(0f)] private float _chaseMaxLag = 1.5f;            // 遅れる距離の上限(m)
    [SerializeField] private float _chaseDistanceAdd = 0.6f;                // 飛び込みの間、カメラを引く量(m)
    [SerializeField][Min(0.01f)] private float _chaseReturnTime = 0.2f;     // 当たってから、普段の位置へ戻る時間(秒)

    [Header("当たる瞬間にプレイヤーへ寄せる")]
    [SerializeField] private bool _useHitCloseUp = true;                    // 当たる瞬間に、カメラをプレイヤーへ寄せるか
    [SerializeField][Min(0f)] private float _closeUpDistance = 1.5f;        // 寄せる量(m。カメラの距離から引く)
    [SerializeField][Min(0.01f)] private float _closeUpInTime = 0.05f;      // 寄せきるまでの時間(秒)
    [SerializeField][Min(0f)] private float _closeUpHoldTime = 0.1f;        // 寄せたまま保つ時間(秒)
    [SerializeField][Min(0.01f)] private float _closeUpOutTime = 0.35f;     // 元に戻るまでの時間(秒)
    [SerializeField][Min(0f)] private float _closeUpGrowPerChain = 0.1f;    // 連続奇襲で1体増えるごとに、強くする割合(倍)
    [SerializeField][Min(1f)] private float _closeUpMaxScale = 1.5f;        // 強くする上限(倍)
    [SerializeField][Min(0.1f)] private float _minCameraDistance = 1.2f;    // 寄せても、これより近づけない(カメラの距離。m)

    [Header("命中で一瞬ズーム")]
    [SerializeField] private bool _usePunchZoom = true;                     // 当たる瞬間に、画角を一瞬狭めて戻すか
    [SerializeField][Min(0f)] private float _punchFov = 8f;                 // 狭める量(度)
    [SerializeField][Min(0f)] private float _punchInTime = 0.03f;           // 狭めきるまでの時間(秒)
    [SerializeField][Min(0.01f)] private float _punchOutTime = 0.3f;        // 元に戻るまでの時間(秒)
    [SerializeField][Min(0f)] private float _punchGrowPerChain = 0.15f;     // 連続奇襲で1体増えるごとに、強くする割合(倍)
    [SerializeField][Min(1f)] private float _punchMaxScale = 2f;            // 強くする上限(倍)

    [Header("プレイヤーに注目させる(当ててから)")]
    [SerializeField] private bool _usePlayerFocus = true;                   // 当ててから、カメラをプレイヤーの斜め前へ回り込ませて大きく映すか
    [SerializeField][Range(0f, 180f)] private float _focusAngle = 60f;      // 回り込む位置(プレイヤーの正面から何度か。0で真正面、90で真横、180で真後ろ)
    [SerializeField][Range(-60f, 60f)] private float _focusPitch = -8f;     // カメラの上下の角度(度。負で下から見上げる)
    [SerializeField][Min(0f)] private float _focusDistance = 1.2f;          // 寄せる量(m。カメラの距離から引く)
    [SerializeField][Min(0f)] private float _focusMinTime = 0.4f;           // 当ててから、少なくとも注目し続ける時間(秒)
    [SerializeField][Min(0.01f)] private float _focusInTime = 0.12f;        // 回り込むまでの時間(秒)
    [SerializeField][Min(0.01f)] private float _focusOutTime = 0.3f;        // 普段のカメラへ戻る時間(秒)

    [Header("2人を画面に収める(次の標的)")]
    [SerializeField] private bool _useTwoShot = false;                      // 当ててから次の奇襲まで、プレイヤーと次の悪人を画面に収めるか
    [SerializeField] private float _twoShotShoulder = 1.2f;                 // カメラを横へずらす量(m。プレイヤーが画面の横に寄る)
    [SerializeField] private float _twoShotDistanceAdd = 1.5f;              // カメラを引く量(m)
    [SerializeField] private float _twoShotLookHeight = 1f;                 // 見る、次の悪人の足元からの高さ(m)
    [SerializeField] private float _twoShotPitch = 12f;                     // 次の悪人より、これだけ見下ろす(度)
    [SerializeField][Min(0f)] private float _twoShotTurnSpeed = 8f;         // 向きを変える速さ(大きいほど速い)
    [SerializeField][Min(0.01f)] private float _twoShotMoveTime = 0.15f;    // ずらし・引きを始める時間(秒)
    [SerializeField][Min(0.01f)] private float _twoShotReturnTime = 0.3f;   // ずらし・引きを戻す時間(秒)

    private CS_Player _player;
    private CS_PlayerAmbush _ambush;

    // 飛び込みを追いかける
    private Vector3 _chaseOffset;            // 注視点の遅れ(ワールド座標。水平のみ)
    private Vector3 _chaseOffsetVelocity;
    private float _chaseDistance;
    private float _chaseDistanceVelocity;
    private Vector3 _lastPosition;
    private bool _hasLastPosition;

    // 当たる瞬間にプレイヤーへ寄せる
    private float _closeUpStartTime = float.NegativeInfinity;
    private float _closeUpAmount;

    // 命中で一瞬ズーム
    private float _punchStartTime = float.NegativeInfinity;
    private float _punchAmount;

    // プレイヤーに注目させる
    private float _focusStartTime = float.NegativeInfinity;
    private bool _isFocusing;
    private float _focusSide;                // 回り込む側(1 / -1)
    private float _focusWeight;              // 注目の強さ(0〜1)
    private float _focusWeightVelocity;

    // 2人を画面に収める
    private bool _isTwoShot;
    private float _twoShotSide;              // ずらす向き(1: 右 / -1: 左)
    private Vector3 _twoShotOffset;
    private Vector3 _twoShotOffsetVelocity;
    private float _twoShotDistance;
    private float _twoShotDistanceVelocity;

    // 画角に足す量(度。CS_PlayerCameraFovが使う。負で狭める)
    public float fovOffset
    {
        get
        {
            if (!_usePunchZoom || _punchAmount <= 0f) return 0f;

            float elapsed = Time.unscaledTime - _punchStartTime;
            if (elapsed < 0f) return 0f;
            if (elapsed < _punchInTime) return -_punchAmount * (elapsed / _punchInTime);

            float t = (elapsed - _punchInTime) / _punchOutTime;
            if (t >= 1f) return 0f;
            return -_punchAmount * (1f - t) * (1f - t);
        }
    }

    private void Awake()
    {
        _player = GetComponent<CS_Player>();
        _ambush = GetComponent<CS_PlayerAmbush>();
    }

    private void OnEnable()
    {
        _ambush.onAmbushHitTiming += HandleHitTiming;
    }

    private void OnDisable()
    {
        _ambush.onAmbushHitTiming -= HandleHitTiming;

        // 普段のカメラに戻す
        _chaseOffset = Vector3.zero;
        _chaseDistance = 0f;
        _twoShotOffset = Vector3.zero;
        _twoShotDistance = 0f;
        _punchAmount = 0f;
        _closeUpAmount = 0f;
        _focusWeight = 0f;
        _isFocusing = false;
        _focusStartTime = float.NegativeInfinity;
        _player.SetCameraOrbit(0f, 0f);
        _hasLastPosition = false;
        if (_isTwoShot) _player.ClearLookAngles();
        _isTwoShot = false;
        _player.SetCameraOffset(Vector3.zero, 0f);
    }

    private void HandleHitTiming(CS_VillainHealth target)
    {
        if (!_player.isLocalPlayer) return;

        int over = Mathf.Max(0, _ambush.chainCount - 1);   // 連続奇襲の2体目以降で強くする
        if (_usePunchZoom)
        {
            _punchAmount = _punchFov * Mathf.Min(_punchMaxScale, 1f + _punchGrowPerChain * over);
            _punchStartTime = Time.unscaledTime;
        }
        if (_useHitCloseUp)
        {
            _closeUpAmount = _closeUpDistance * Mathf.Min(_closeUpMaxScale, 1f + _closeUpGrowPerChain * over);
            _closeUpStartTime = Time.unscaledTime;
        }
        if (_usePlayerFocus)
        {
            // 回り込む側を決める(続けて当てた時は、今の側のまま)
            if (!_isFocusing) _focusSide = ChooseFocusSide();
            _isFocusing = true;
            _focusStartTime = Time.unscaledTime;
        }
    }

    private void Update()
    {
        if (!_player.isLocalPlayer) return;

        float deltaTime = Time.unscaledDeltaTime;
        UpdateChase(deltaTime);
        UpdateFocus(deltaTime);
        UpdateTwoShot(deltaTime);
        // 寄せても_minCameraDistanceより近づけない
        float distance = _chaseDistance + _twoShotDistance - GetCloseUpDistance() - _focusDistance * _focusWeight;
        distance = Mathf.Max(distance, _minCameraDistance - _player.cameraDistance);
        _player.SetCameraOffset(_chaseOffset + _twoShotOffset, distance);
    }

    // ========================================
    // 当たる瞬間にプレイヤーへ寄せる
    // ========================================

    // 今寄せている量(m)。寄せる → 保つ → 戻す
    private float GetCloseUpDistance()
    {
        if (!_useHitCloseUp || _closeUpAmount <= 0f) return 0f;

        float elapsed = Time.unscaledTime - _closeUpStartTime;
        if (elapsed < 0f) return 0f;
        if (elapsed < _closeUpInTime)
        {
            float t = elapsed / _closeUpInTime;
            return _closeUpAmount * (1f - (1f - t) * (1f - t));   // 素早く寄って、最後はゆっくり
        }
        elapsed -= _closeUpInTime;
        if (elapsed < _closeUpHoldTime) return _closeUpAmount;
        elapsed -= _closeUpHoldTime;

        float u = elapsed / _closeUpOutTime;
        if (u >= 1f) return 0f;
        return _closeUpAmount * (1f - u * u * (3f - 2f * u));   // なめらかに戻す
    }

    // 寄せている途中か(飛び込みで遅れた注視点を、素早くプレイヤーへ戻すのに使う)
    private bool isClosingUp => _useHitCloseUp && _closeUpAmount > 0f && Time.unscaledTime - _closeUpStartTime < _closeUpInTime + _closeUpHoldTime;

    // ========================================
    // 飛び込みを追いかける
    // ========================================

    private void UpdateChase(float deltaTime)
    {
        Vector3 position = transform.position;
        bool isChasing = _useChase && _ambush.isLunging;

        // 飛び込んでいる間は、動いた分だけ注視点を後ろへ残す(遅れて付いていく)
        if (isChasing && _hasLastPosition)
        {
            Vector3 moved = position - _lastPosition;
            moved.y = 0f;
            _chaseOffset = Vector3.ClampMagnitude(_chaseOffset - moved, _chaseMaxLag);
        }
        _lastPosition = position;
        _hasLastPosition = true;

        // 遅れを少しずつ取り戻す(飛び込みの間は_chaseLagTime、終わったら_chaseReturnTimeで)
        // 当たる瞬間にプレイヤーへ寄せている間は、寄せる時間で戻す(プレイヤーを画面の真ん中へ)
        float time = isChasing ? _chaseLagTime : isClosingUp ? _closeUpInTime : _chaseReturnTime;
        _chaseOffset = Vector3.SmoothDamp(_chaseOffset, Vector3.zero, ref _chaseOffsetVelocity, time, Mathf.Infinity, deltaTime);
        float distance = isChasing ? _chaseDistanceAdd : 0f;
        _chaseDistance = Mathf.SmoothDamp(_chaseDistance, distance, ref _chaseDistanceVelocity, time, Mathf.Infinity, deltaTime);
    }

    // ========================================
    // プレイヤーに注目させる
    // ========================================

    private void UpdateFocus(float deltaTime)
    {
        // 当ててから_focusMinTime秒と、連続奇襲のスローの間(次の奇襲で溜め・飛び込みを始めるまで)続ける
        if (_isFocusing)
        {
            bool isNextStarted = _ambush.isWindingUp || _ambush.isLunging;
            bool isHolding = Time.unscaledTime - _focusStartTime < _focusMinTime || _ambush.isChainTime;
            if (!_usePlayerFocus || !_player.canAct || isNextStarted || !isHolding) _isFocusing = false;
        }

        float time = _isFocusing ? _focusInTime : _focusOutTime;
        _focusWeight = Mathf.SmoothDamp(_focusWeight, _isFocusing ? 1f : 0f, ref _focusWeightVelocity, time, Mathf.Infinity, deltaTime);
        if (_focusWeight < 0.001f && !_isFocusing) _focusWeight = 0f;

        // 目標の角度(プレイヤーの斜め前・低い位置から)へ、今の視点から注目の強さの分だけ回す
        float yawOffset = 0f;
        float pitchOffset = 0f;
        if (_focusWeight > 0f)
        {
            float targetYaw = GetFocusYaw(_focusSide);
            yawOffset = Mathf.DeltaAngle(_player.viewYaw, targetYaw) * _focusWeight;
            pitchOffset = (_focusPitch - _player.viewPitch) * _focusWeight;
        }
        _player.SetCameraOrbit(yawOffset, pitchOffset);
    }

    // 回り込んだ時の、カメラの左右の向き(プレイヤーの正面から_focusAngle度の位置に置き、プレイヤーの方を見る)
    private float GetFocusYaw(float side)
    {
        return transform.eulerAngles.y + 180f + side * _focusAngle;
    }

    // 回り込む側(今の視点から、回る量が少ない方)
    private float ChooseFocusSide()
    {
        float right = Mathf.Abs(Mathf.DeltaAngle(_player.viewYaw, GetFocusYaw(1f)));
        float left = Mathf.Abs(Mathf.DeltaAngle(_player.viewYaw, GetFocusYaw(-1f)));
        return right <= left ? 1f : -1f;
    }

    // ========================================
    // 2人を画面に収める
    // ========================================

    private void UpdateTwoShot(float deltaTime)
    {
        CS_VillainHealth next = FindTwoShotTarget();
        Vector3 targetOffset = Vector3.zero;
        float targetDistance = 0f;

        if (next != null)
        {
            Vector3 pivot = transform.position + Vector3.up * _player.cameraPivotHeight;
            Vector3 lookPoint = next.transform.position + Vector3.up * _twoShotLookHeight;
            Vector3 toNext = lookPoint - pivot;
            toNext.y = 0f;
            if (toNext.sqrMagnitude > 0.01f)
            {
                Vector3 right = Vector3.Cross(Vector3.up, toNext.normalized);

                // 始めた時に、ずらす向きを決める(次の悪人が今カメラの右にいれば右へ。カメラが動く量が少ない方)
                if (!_isTwoShot)
                {
                    Vector3 cameraRight = Quaternion.Euler(0f, _player.viewYaw, 0f) * Vector3.right;
                    _twoShotSide = Vector3.Dot(cameraRight, toNext) >= 0f ? 1f : -1f;
                    _isTwoShot = true;
                }

                targetOffset = right * (_twoShotSide * _twoShotShoulder);
                targetDistance = _twoShotDistanceAdd;

                // ずらした位置から、次の悪人を見る向き
                Vector3 direction = lookPoint - (pivot + targetOffset);
                float horizontal = new Vector2(direction.x, direction.z).magnitude;
                float yaw = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
                float pitch = -Mathf.Atan2(direction.y, horizontal) * Mathf.Rad2Deg + _twoShotPitch;
                _player.SetLookAngles(yaw, pitch, _twoShotTurnSpeed);
            }
        }
        else if (_isTwoShot)
        {
            _isTwoShot = false;
            _player.ClearLookAngles();
        }

        float time = _isTwoShot ? _twoShotMoveTime : _twoShotReturnTime;
        _twoShotOffset = Vector3.SmoothDamp(_twoShotOffset, targetOffset, ref _twoShotOffsetVelocity, time, Mathf.Infinity, deltaTime);
        _twoShotDistance = Mathf.SmoothDamp(_twoShotDistance, targetDistance, ref _twoShotDistanceVelocity, time, Mathf.Infinity, deltaTime);
    }

    // 2人を収める相手(当ててから次の奇襲を始めるまでの、次に奇襲できる悪人。いなければnull)
    private CS_VillainHealth FindTwoShotTarget()
    {
        if (!_useTwoShot || !_player.canAct) return null;
        if (_isFocusing) return null;                              // プレイヤーに注目している間は使わない
        if (!_ambush.isInChainWindow) return null;              // 連続奇襲が続いている間だけ
        if (_ambush.isAmbushing && !_ambush.hasStruck) return null;   // 溜め・飛び込みの間は出さない(追いかける方に任せる)
        return _ambush.FindAmbushTarget();
    }
}
