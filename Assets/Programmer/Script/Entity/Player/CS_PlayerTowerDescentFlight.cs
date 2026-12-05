using System;
using UnityEngine;
using UnityEngine.Splines;

/*
 * ソロで、タワーの屋上から攻略エリアへ降下する時に、降下用SAポイントの軌道(スプライン)に沿ってプレイヤーを飛ばすクラス(プレイヤーに付ける)
 * 仕様はConfluence「ゲームループ」の「スタート時の演出(ソロ)」。Issue #647
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・流れ(自分のプレイヤー(isLocalPlayer)の手元だけ)
 *   1. 降下用SAポイント(CS_TowerDescentSAPoint)へのSAが始まったら(CS_PlayerHide.onFlyBegin)、ふつうのSA(まっすぐ引っ張る)をやめて、こちらで降ろす
 *      降下用SAポイントに軌道(descentPath)が無い時は、今までどおりふつうのSAで降りる
 *   2. 助走(立つ): 屋上の走り出す位置(CS_TowerDescentSAPoint.runStartPosition。空なら屋上の中央)に立たせ、崖(軌道の始まり)の方を向かせる。_standTime秒そのまま
 *   3. 助走(走る): 崖(軌道の始まり)へ向かって走る。_runAccelerateTime秒で_runSpeed(m/秒)まで速くなる
 *      走るモーションは、CS_PlayerVisualが動いた量から自動で出す(このクラスはAnimatorを触らない)
 *   4. 崖に着いたら、軌道に沿って飛ぶ(onFlightStarted)
 *   5. 軌道に沿って_duration秒で、着地点(StandPoint)まで運ぶ。進み方は_progressCurve(横: 時間の割合、縦: 軌道の進み具合。どちらも0〜1)
 *   6. 着いたら、着地点に足元を合わせて止め、操作できる状態に戻す。制限時間はCS_TowerDescentControllerの着地の判定から始まる
 * ・軌道(SplineContainer)はプランナーがシーンビューで点を動かして決める。軌道は「足元」が通る線
 *   屋上のどこから飛んでも、始めの_startBlend(軌道の進み具合の割合)の間に、プレイヤーの位置から軌道へなめらかに寄せる
 *   軌道の終わりが着地点からずれていても、終わりの_startBlendの間に着地点へ寄せる(必ず着地点に着く)
 * ・助走の間・飛んでいる間(isDescending。タワーへ運ぶCS_PlayerTowerCarryと同じ)
 *   操作できない(CS_Player.SetCarried)・視点も回せない(CS_Player.SetLookLocked)・無敵(CS_PlayerHealth.SetInvincible)・警察に見つからない(CS_PlayerCharacterがisDescendingを見る)
 *   Rigidbodyはキネマティックにして、MovePositionで動かす。補間(Interpolate)をオンにして、画面のフレームの間でがくがくしないようにする(着いたら元に戻す)。体は進む方(travelDirection)へ向ける
 * ・進む方(travelDirection)は、飛び始めに「飛び始めた所から着地点への水平の向き」に決め、飛んでいる間は変えない
 *   (その時の速度の向きにすると、ほぼ真下に落ちる所で水平の向きが大きくぶれ、体やカメラが急に回るため)
 * ・モーション: 飛んでいる間は落下のモーション(Falling Idle)。CS_PlayerVisualがisFlyingを見て、AnimatorのFallingをオンにする
 *   AnimatorのFallingの状態はSpeed 0で、Cycle Offsetのポーズで止まる(動かすとがくがくして見えたため)
 * ・カメラの演出はCS_PlayerTowerDescentCamera(このクラスのイベントを見て切り替える。このクラスはカメラを知らない)
 * ・位置は自分の手元で動かし、NetworkTransform(Owner)が他の人へ伝える(ソロなので他の人はいないが、作りは移動と同じ)
 */
// ========================================

[RequireComponent(typeof(CS_Player))]
[RequireComponent(typeof(Rigidbody))]
public class CS_PlayerTowerDescentFlight : MonoBehaviour
{
    [Header("助走")]
    [SerializeField][Min(0f)] private float _standTime = 1f;                                  // 走り出す位置に立ってから、走り出すまで(秒)
    [SerializeField][Min(0.1f)] private float _runSpeed = 14f;                                // 崖へ走る速さ(m/秒)
    [SerializeField][Min(0f)] private float _runAccelerateTime = 0.4f;                        // 走る速さになるまでの時間(秒)

    [Header("飛ぶ")]
    [SerializeField][Min(0.1f)] private float _duration = 3f;                                  // 屋上から着地点まで飛ぶ時間(秒)
    [SerializeField] private AnimationCurve _progressCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);   // 進み方(横: 時間の割合、縦: 軌道の進み具合。0〜1)
    [SerializeField][Range(0.01f, 0.5f)] private float _startBlend = 0.2f;                    // 始め・終わりで、プレイヤーの位置・着地点へ寄せる区間(軌道の進み具合の割合)

    private CS_Player _player;
    private CS_PlayerHide _hide;
    private CS_PlayerHealth _health;
    private Rigidbody _rigidbody;
    private Collider _collider;

    // 降下の段階
    private enum Phase
    {
        None,       // 降下していない
        Standing,   // 助走: 走り出す位置に立っている
        Running,    // 助走: 崖へ走っている
        Flying,     // 軌道に沿って飛んでいる
    }

    private CS_TowerDescentSAPoint _point;
    private SplineContainer _path;
    private Phase _phase = Phase.None;
    private float _elapsed;          // 今の段階になってからの時間(秒)
    private Vector3 _runStartFoot;   // 走り出す位置(足元)
    private Vector3 _runDirection = Vector3.forward;   // 走る方(水平。走り出す位置から崖への向き)
    private Vector3 _startFoot;      // 飛び始めの足元の位置
    private Vector3 _arrivePosition; // 着く位置(プレイヤーの位置。足元が着地点に来る所)
    private float _footOffset;       // プレイヤーの位置から足元までの高さ
    private bool _wasKinematic;
    private RigidbodyInterpolation _originalInterpolation;   // 飛ぶ前のRigidbodyの補間(飛んでいる間だけ補間する)
    private Vector3 _velocity;       // 今の速度(m/秒)
    private Vector3 _travelDirection = Vector3.forward;   // 進む方(水平。飛び始めに決めて、飛んでいる間は変えない)

    public bool isFlying => _phase == Phase.Flying;                    // 降下の軌道に沿って飛んでいる間か
    public bool isRunningUp => _phase == Phase.Standing || _phase == Phase.Running;   // 助走(立つ・走る)の間か
    public bool isRunning => _phase == Phase.Running;                  // 助走で走っている間か
    public bool isDescending => _phase != Phase.None;                  // 助走から着地までの間か(操作できない・警察に見つからない・着地を判定しない)
    public Vector3 runStartFoot => _runStartFoot;                      // 走り出す位置(足元。助走のカメラの基準)
    public Vector3 runDirection => _runDirection;                      // 走る方(水平。助走のカメラの向きの基準)
    public float progress => isFlying ? Mathf.Clamp01(_elapsed / _duration) : 0f;   // 飛んだ時間の割合(0〜1)
    public Vector3 velocity => isFlying ? _velocity : Vector3.zero;   // 今の速度(m/秒)
    public Vector3 travelDirection => _travelDirection;                // 進む方(水平。飛び始めに決まる。カメラの向きの基準)
    public Vector3 landingPosition => _point != null ? _point.standPosition : transform.position;   // 着地点(足元の位置)
    public float footOffset => _footOffset;                           // プレイヤーの位置から足元までの高さ(飛び始めに測る。カメラが足元の高さを求めるのに使う)
    public float duration => _duration;                               // 飛ぶ時間(秒。エディタのプレビューも使う)

    public event Action<CS_TowerDescentSAPoint> onRunUpStarted;       // 助走を始めた時(走り出す位置に立った時)
    public event Action<CS_TowerDescentSAPoint> onFlightStarted;      // 飛び始めた時(崖に着いた時)
    public event Action<CS_TowerDescentSAPoint> onFlightFinished;     // 着地点に着いた時(途中でやめた時も)

    private void Awake()
    {
        _player = GetComponent<CS_Player>();
        _hide = GetComponent<CS_PlayerHide>();
        _health = GetComponent<CS_PlayerHealth>();
        _rigidbody = GetComponent<Rigidbody>();
        _collider = GetComponent<Collider>();
    }

    private void OnEnable()
    {
        if (_hide != null) _hide.onFlyBegin += HandleFlyBegin;
    }

    private void OnDisable()
    {
        if (_hide != null) _hide.onFlyBegin -= HandleFlyBegin;
        if (isDescending) Finish(false);
    }

    private void FixedUpdate()
    {
        switch (_phase)
        {
            case Phase.Standing:
                UpdateStanding();
                break;
            case Phase.Running:
                UpdateRunning();
                break;
            case Phase.Flying:
                UpdateFlying();
                break;
        }
    }

    // 助走(立つ): 走り出す位置で、崖の方を向いて立ったまま待つ
    private void UpdateStanding()
    {
        _elapsed += Time.fixedDeltaTime;
        if (_elapsed < _standTime) return;

        _phase = Phase.Running;
        _elapsed = 0f;
    }

    // 助走(走る): 崖(軌道の始まり)へ走り、着いたら飛ぶ
    private void UpdateRunning()
    {
        _elapsed += Time.fixedDeltaTime;
        float speed = _runAccelerateTime > 0f ? _runSpeed * Mathf.Clamp01(_elapsed / _runAccelerateTime) : _runSpeed;

        Vector3 foot = _rigidbody.position + Vector3.down * _footOffset;
        Vector3 cliff = _path.EvaluatePosition(0f);
        Vector3 next = Vector3.MoveTowards(foot, cliff, speed * Time.fixedDeltaTime);
        _rigidbody.MovePosition(next + Vector3.up * _footOffset);
        _rigidbody.MoveRotation(Quaternion.LookRotation(_runDirection, Vector3.up));

        if ((next - cliff).sqrMagnitude < 0.0001f) BeginFlight(next);
    }

    // 軌道に沿って飛ぶ
    private void UpdateFlying()
    {
        _elapsed += Time.fixedDeltaTime;
        float timeRate = Mathf.Clamp01(_elapsed / _duration);
        Vector3 next = EvaluateFootPosition(_path, _point.standPosition, _startFoot, EvaluateProgress(timeRate), _startBlend) + Vector3.up * _footOffset;

        Vector3 previous = _rigidbody.position;
        _velocity = (next - previous) / Time.fixedDeltaTime;
        _rigidbody.MovePosition(next);
        _rigidbody.MoveRotation(Quaternion.LookRotation(_travelDirection, Vector3.up));

        if (timeRate >= 1f) Finish(true);
    }

    // ふつうのSAが始まった時: 降下用SAポイント(軌道あり)なら、ふつうのSAをやめて、助走してから軌道に沿って飛ぶ
    private void HandleFlyBegin(CS_SAPoint point)
    {
        if (isDescending || !_player.isLocalPlayer) return;
        if (point is not CS_TowerDescentSAPoint descentPoint || descentPoint.descentPath == null) return;

        _hide.ExitHide();
        Begin(descentPoint);
    }

    // 助走を始める: 走り出す位置に立たせ、崖の方を向かせる
    private void Begin(CS_TowerDescentSAPoint point)
    {
        _point = point;
        _path = point.descentPath;
        _footOffset = _collider != null ? _rigidbody.position.y - _collider.bounds.min.y : 0f;
        _arrivePosition = point.standPosition + Vector3.up * _footOffset;

        _runStartFoot = point.runStartPosition;
        _runDirection = GetTravelDirection(_runStartFoot, _path.EvaluatePosition(0f), transform.forward);
        _elapsed = 0f;
        _velocity = Vector3.zero;

        _player.SetCarried(true);
        _player.SetLookLocked(true);
        if (_health != null) _health.SetInvincible(this, true);
        _rigidbody.linearVelocity = Vector3.zero;
        _wasKinematic = _rigidbody.isKinematic;
        _rigidbody.isKinematic = true;
        _originalInterpolation = _rigidbody.interpolation;
        _rigidbody.interpolation = RigidbodyInterpolation.Interpolate;   // FixedUpdateで動かすので、画面のフレームの間を補間してがくがくしないようにする

        // 走り出す位置へすぐ移す(補間でそこまで滑って見えないように、Transformも合わせる)
        Quaternion facing = Quaternion.LookRotation(_runDirection, Vector3.up);
        Vector3 position = _runStartFoot + Vector3.up * _footOffset;
        _rigidbody.position = position;
        _rigidbody.rotation = facing;
        transform.SetPositionAndRotation(position, facing);

        _phase = _standTime > 0f ? Phase.Standing : Phase.Running;
        onRunUpStarted?.Invoke(point);
    }

    // 崖に着いた: 軌道に沿って飛び始める
    private void BeginFlight(Vector3 foot)
    {
        _startFoot = foot;
        _travelDirection = GetTravelDirection(_startFoot, _point.standPosition, _runDirection);
        _elapsed = 0f;
        _velocity = Vector3.zero;
        _phase = Phase.Flying;

        onFlightStarted?.Invoke(_point);
    }

    // 飛ぶのを終える。arrivedなら着地点に合わせる
    private void Finish(bool arrived)
    {
        CS_TowerDescentSAPoint point = _point;
        _phase = Phase.None;
        _point = null;
        _path = null;

        if (arrived) _rigidbody.position = _arrivePosition;
        _rigidbody.isKinematic = _wasKinematic;
        _rigidbody.interpolation = _originalInterpolation;
        if (!_rigidbody.isKinematic) _rigidbody.linearVelocity = Vector3.zero;
        if (_health != null) _health.SetInvincible(this, false);
        _player.SetCarried(false);
        _player.SetLookLocked(false);
        _velocity = Vector3.zero;

        onFlightFinished?.Invoke(point);
    }

    // 今の降下で、飛んだ時間の割合(0〜1)の時の足元の位置(飛んでいない時は今の足元)
    public Vector3 EvaluateFoot(float timeRate)
    {
        if (!isFlying) return _rigidbody.position + Vector3.down * _footOffset;
        return EvaluateFootPosition(_path, _point.standPosition, _startFoot, EvaluateProgress(timeRate), _startBlend);
    }

    // 飛んだ時間の割合(0〜1)から、軌道の進み具合(0〜1)を求める(エディタのプレビューも使う)
    public float EvaluateProgress(float timeRate)
    {
        return Mathf.Clamp01(_progressCurve.Evaluate(Mathf.Clamp01(timeRate)));
    }

    public float startBlend => _startBlend;

    // 軌道の進み具合tの時の、足元の位置(ゲームとエディタのプレビューで同じ計算を使う)
    // 始めの_startBlendの間は飛び始めの足元(startFoot)から軌道へ寄せ、終わりの_startBlendの間は着地点(standPosition)へ寄せる
    public static Vector3 EvaluateFootPosition(SplineContainer path, Vector3 standPosition, Vector3 startFoot, float t, float startBlend)
    {
        Vector3 pathStart = path.EvaluatePosition(0f);
        Vector3 pathEnd = path.EvaluatePosition(1f);
        float startWeight = 1f - Mathf.SmoothStep(0f, 1f, t / startBlend);
        float endWeight = Mathf.SmoothStep(0f, 1f, (t - (1f - startBlend)) / startBlend);
        Vector3 onPath = path.EvaluatePosition(t);
        return onPath + (startFoot - pathStart) * startWeight + (standPosition - pathEnd) * endWeight;
    }

    // 進む方(水平): 飛び始めた所から着地点への向き。真上・真下で向きが決まらない時はfallback(ゲームとエディタのプレビューで同じ計算を使う)
    public static Vector3 GetTravelDirection(Vector3 startFoot, Vector3 standPosition, Vector3 fallback)
    {
        Vector3 horizontal = Vector3.ProjectOnPlane(standPosition - startFoot, Vector3.up);
        if (horizontal.sqrMagnitude > 0.0001f) return horizontal.normalized;

        fallback = Vector3.ProjectOnPlane(fallback, Vector3.up);
        return fallback.sqrMagnitude > 0.0001f ? fallback.normalized : Vector3.forward;
    }
}
