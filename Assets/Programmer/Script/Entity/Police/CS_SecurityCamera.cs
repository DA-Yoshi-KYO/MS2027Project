/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-04 | 初回作成
 * 2026-12-04 | 床のすき間を通った時に、視線がカメラの高さへ飛んで、がくがくするのを直した
 * 2026-12-06 | 視線を、動かせる範囲を塗りつぶすように動かす動きを追加した(標準にした。今までの動きはルートとして残す)
 * 2026-12-11 | 光の表示に、光が斜めを向くことを知らせるようにした
 * 2026-12-11 | ソロで、置いた場所が今のエリアでない時は、消すようにした(警察のグループと同じ)
 * ================================================ */

using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 防犯カメラ(警察陣営の防犯装置)のクラス。壁に貼り付けて置き、Z軸(青い矢印)を壁の外側へ向けて使う
/// ・視線(地面の円)を動かして監視する。カメラ自体は動かず、首だけを視線へ向ける
///   動き方は2つ: 範囲を塗りつぶす(視線を動かせる範囲の中を、横に往復しながら手前から奥へ、奥から手前へ動く) /
///   ルート(指定した点、または向きと距離で動く)
/// ・視線を動かせる範囲には限界がある(カメラからの水平の距離と、正面からの角度)
/// ・円の中にいて、レンズから見えるプレイヤーがいると、警察陣営を警戒状態にし、赤と青で点滅する(その後は青に戻る)
/// ・見つけたプレイヤーが、視線を動かせる範囲にいる限り、円の中心に捉え続ける。範囲の外へ出る・物の陰に隠れる・
///   倒れる・警察に見つからない効果が出ると、追うのをやめて、元の動きへ戻る
/// 普段の視線の位置は同期された時刻から計算し、追跡の開始・終了はサーバーが決めて全員へ知らせる(NetworkObjectは不要)
/// ソロでは、置いた場所が今のエリアの時だけ出す(CS_SoloAreaActivation)
/// </summary>
public class CS_SecurityCamera : MonoBehaviour, ISecurityChaser, ISecurityBeamSource
{
    /// <summary>
    /// 視線の動き方
    /// </summary>
    public enum GazeMode
    {
        Area,   // 動かせる範囲を塗りつぶすように動く
        Path,   // 指定したルート(または、向きと距離)で動く
    }

    // 視線のルートの点を入れておく、子オブジェクトの名前(この子の、さらに子が、順に通る点になる)
    public const string routeRootName = "RoutePoints";

    // 床を調べる距離(m。カメラの高さから下へ)と、光の跡を床から浮かせる高さ(m)
    private const float _floorSearchDepth = 40.0f;
    private const float _floorOffset = 0.05f;

    // 見つかるプレイヤーの足元が、視線の床から、この距離(m)より下にいない・体の高さ(m)より上にいないこと
    private const float _floorTolerance = 0.5f;
    private const float _bodyHeight = 2.5f;

    // 当たりを集める際に使い回すバッファ
    private readonly Collider[] _overlapBuffer = new Collider[16];

    // プレイヤーごとの、次に知らせ直す時刻
    private readonly Dictionary<CS_PlayerHealth, float> _nextHitTimes = new Dictionary<CS_PlayerHealth, float>();

    // 追いかけているプレイヤーと、物の陰に入っている時間
    private CS_PlayerHealth _target = null;
    private float _hiddenTime = 0.0f;
    private bool _isReturning = false;

    // 視線(地面の円の中心)の位置
    private Vector3 _gazePoint = Vector3.zero;

    // ルートの点(ワールド座標。最初に1度だけ求める)と、各点までの道のり(m)
    private Vector3[] _route = null;
    private float[] _routeDistances = null;

    // ルートが、最後から最初へ戻って周回するか(falseなら、端で折り返して往復する)
    private bool _isRouteLoop = false;

    private int _syncId = 0;

    // 追跡中か
    public bool isChasing { get; private set; }

    public bool isShining => true;
    public float beamDiameter => _diameter;
    public Vector3 beamFloorCenter => _gazePoint + Vector3.up * _floorOffset;
    public Vector3 beamLensPosition => _lens != null ? _lens.position : transform.position;
    public float beamLensRadius => _lensRadius;
    public bool isBeamVertical => false;

    [Header("＝＝＝ データ ＝＝＝")]
    [SerializeField]
    private CSO_SecurityCameraData _data = null;

    [Header("＝＝＝ 視線の動き(置く場所ごとに設定) ＝＝＝")]
    [SerializeField]
    [Tooltip("範囲を塗りつぶす: 視線を動かせる範囲の中を、横に往復しながら、手前から奥へ・奥から手前へ動いて塗りつぶす(下の「視線を動かせる範囲」と大きさ・速さで決まる)\nルート: 下の「ルート」の設定で動く")]
    private GazeMode _gazeMode = GazeMode.Area;

    [SerializeField, Min(0.1f)]
    [Tooltip("視線が動く速さ(m/秒)")]
    private float _gazeSpeed = 3.0f;

    [SerializeField, Min(0.5f)]
    [Tooltip("視線の大きさ(地面の円の直径。m)")]
    private float _diameter = 7.0f;

    [Header("＝＝＝ ルート(動き方が「ルート」の時だけ) ＝＝＝")]
    [SerializeField, Min(0f)]
    [Tooltip("視線が往復する中心の、カメラから正面への水平の距離(m)")]
    private float _gazeForward = 8.0f;

    [SerializeField]
    [Tooltip("視線が動く向き(このオブジェクトの向き基準の水平。X: 右 / Z: 正面)")]
    private Vector3 _moveDirection = Vector3.right;

    [SerializeField, Min(0f)]
    [Tooltip("視線が動く距離(m。中心を真ん中にして往復する。0なら動かない)")]
    private float _moveDistance = 8.0f;

    [SerializeField]
    [Tooltip("複数の点を通るルートで動く時に、最後の点から最初の点へ戻って周回するか(オフなら往復)。ルートの点は、子の「RoutePoints」の、さらに子に並べる(2つ以上あれば、上の「動く向き・距離」は使わない)")]
    private bool _loopRoute = false;

    [Header("＝＝＝ 視線を動かせる範囲 ＝＝＝")]
    [SerializeField, Min(1f)]
    [Tooltip("カメラからの水平の距離の限界(m)")]
    private float _rangeRadius = 18.0f;

    [SerializeField, Range(10f, 360f)]
    [Tooltip("カメラの正面を中心にした、左右の角度の限界(度)")]
    private float _rangeAngle = 160.0f;

    [Header("＝＝＝ 参照 ＝＝＝")]
    [SerializeField]
    [Tooltip("視線の方へ向ける、カメラの首")]
    private Transform _head = null;

    [SerializeField]
    [Tooltip("光が出る所(レンズの先)")]
    private Transform _lens = null;

    [SerializeField, Min(0f)]
    [Tooltip("レンズの半径(m)")]
    private float _lensRadius = 0.06f;

    [SerializeField]
    private CS_SecurityBlink _blink = null;

    // ソロで、今のエリアでない時に消す処理
    private CS_SoloAreaActivation _areaActivation = null;

    private void Awake()
    {
        BuildRoute();
        _syncId = CS_SecurityChaseSync.GetId(transform.position);
        _gazePoint = GetPatrolPoint(GetTime(), GetHomeFloorY());
    }

    private void Start()
    {
        // ソロ: 置いた場所が今のエリアの時だけ出す(エリアが変わるたびに切り替える)
        _areaActivation = new CS_SoloAreaActivation(gameObject, transform.position);
    }

    private void OnDestroy()
    {
        _areaActivation?.Release();
    }

    private void OnEnable()
    {
        CS_SecurityChaseSync.Register(_syncId, this);
    }

    private void OnDisable()
    {
        EndChase();
        _isReturning = false;
        CS_SecurityChaseSync.Unregister(_syncId, this);
    }

    private void Update()
    {
        CS_SecurityChaseSync.EnsureHandler();
        UpdateGaze();
        if (_head != null && (_gazePoint - _head.position).sqrMagnitude > 0.01f) _head.rotation = Quaternion.LookRotation(_gazePoint - _head.position);
    }

    private void FixedUpdate()
    {
        if (_data == null) return;
        if (CS_GameStartGate.isHeld) return;   // ゲームが始まるまで(オープニングの間)は、プレイヤーを見つけない

        float radius = _diameter * 0.5f;
        Vector3 center = _gazePoint + Vector3.up * ((_bodyHeight - _floorTolerance) * 0.5f);
        Vector3 halfExtents = new Vector3(radius, (_bodyHeight + _floorTolerance) * 0.5f, radius);
        int count = Physics.OverlapBoxNonAlloc(center, halfExtents, _overlapBuffer, Quaternion.identity,
            CS_PoliceLayers.entityLayers, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++)
        {
            CS_PlayerHealth player = _overlapBuffer[i].GetComponentInParent<CS_PlayerHealth>();
            if (player == null || !CanSee(player, _overlapBuffer[i], radius)) continue;

            OnSpotted(player);
        }
    }

    // 追跡中はプレイヤーを中心に捉え、追うのをやめたら元の位置へ戻り、それ以外は時刻で決まる位置へ視線を動かす
    private void UpdateGaze()
    {
        if (isChasing)
        {
            // 見失ったかは、サーバー(またはオフライン)だけが決めて、全員へ知らせる
            if (!CS_PoliceSquad.IsNetworkClientOnly() && IsLost(Time.deltaTime)) StopChase();
            else if (_target != null) _gazePoint = OnFloor(_target.transform.position, _target.transform.position.y + 0.5f, _target.transform.position.y);
            return;
        }

        Vector3 patrol = GetPatrolPoint(GetTime(), _gazePoint.y);
        if (_isReturning)
        {
            _gazePoint = Vector3.MoveTowards(_gazePoint, patrol, _data.returnSpeed * Time.deltaTime);
            _isReturning = (_gazePoint - patrol).sqrMagnitude > 0.01f;
            return;
        }
        _gazePoint = patrol;
    }

    // 円の中の床の上にいて、レンズから見えるかを判定する(「警察に見つからない」効果の間は見えない)
    private bool CanSee(CS_PlayerHealth player, Collider body, float radius)
    {
        if (player.isDead || CS_PoliceVision.IsHiddenFromPolice(player)) return false;

        Vector3 offset = player.transform.position - _gazePoint;
        offset.y = 0.0f;
        float feet = body.bounds.min.y;
        if (offset.sqrMagnitude > radius * radius || feet < _gazePoint.y - _floorTolerance || feet > _gazePoint.y + _bodyHeight) return false;

        return IsInRange(player.transform.position) && IsSightClear(body.bounds.center);
    }

    private bool IsSightClear(Vector3 point)
    {
        return !Physics.Linecast(beamLensPosition, point, CS_PoliceLayers.obstacleLayers, QueryTriggerInteraction.Ignore);
    }

    // プレイヤーを見つけた時の処理(点滅は各マシンで、警戒状態にすることと追跡の開始はサーバーだけ)
    private void OnSpotted(CS_PlayerHealth player)
    {
        bool isNewHit = !_nextHitTimes.TryGetValue(player, out float nextTime) || Time.time >= nextTime;
        if (isNewHit)
        {
            _nextHitTimes[player] = Time.time + _data.flashDuration;
            if (_blink != null) _blink.StartFlash(_data.flashDuration);
        }

        if (CS_PoliceSquad.IsNetworkClientOnly()) return;

        if (isNewHit) CS_PoliceAlertManager.ReportTouch(player, player.transform.position, transform.position);
        if (!isChasing && !CS_PoliceVision.IsRespawnInvincible(player))
        {
            ApplyChase(player, true);
            CS_SecurityChaseSync.Send(_syncId, player, true);
        }
    }

    // 追いかけているプレイヤーを見失ったか(サーバー、またはオフラインで呼ぶ)
    private bool IsLost(float deltaTime)
    {
        if (_target == null || _target.isDead) return true;
        if (CS_PoliceVision.IsRespawnInvincible(_target) || CS_PoliceVision.IsHiddenFromPolice(_target)) return true;
        if (!IsInRange(_target.transform.position)) return true;

        Collider body = _target.GetComponent<Collider>();
        bool isClear = IsSightClear(body != null ? body.bounds.center : _target.transform.position);
        _hiddenTime = isClear ? 0.0f : _hiddenTime + deltaTime;
        return _hiddenTime > _data.loseDelay;
    }

    private void StopChase()
    {
        CS_PlayerHealth player = _target;
        ApplyChase(player, false);
        CS_SecurityChaseSync.Send(_syncId, player, false);
    }

    public void ApplyChase(CS_PlayerHealth player, bool isStart)
    {
        if (isStart)
        {
            if (player == null) return;
            _target = player;
            _hiddenTime = 0.0f;
            _isReturning = false;
            isChasing = true;
            return;
        }

        _isReturning = isChasing;
        EndChase();
    }

    private void EndChase()
    {
        _target = null;
        isChasing = false;
    }

    // 位置が、視線を動かせる範囲(カメラからの水平の距離と角度)の中かを判定する
    private bool IsInRange(Vector3 position)
    {
        Vector3 offset = position - transform.position;
        offset.y = 0.0f;
        return offset.sqrMagnitude <= _rangeRadius * _rangeRadius && Vector3.Angle(GetFlatForward(), offset) <= _rangeAngle * 0.5f;
    }

    // 位置を、視線を動かせる範囲の中に収める
    private Vector3 ClampToRange(Vector3 position)
    {
        Vector3 offset = position - transform.position;
        offset.y = 0.0f;
        Vector3 forward = GetFlatForward();
        float angle = Mathf.Clamp(Vector3.SignedAngle(forward, offset, Vector3.up), -_rangeAngle * 0.5f, _rangeAngle * 0.5f);
        Vector3 clamped = Quaternion.AngleAxis(angle, Vector3.up) * forward * Mathf.Min(offset.magnitude, _rangeRadius);
        return new Vector3(transform.position.x + clamped.x, position.y, transform.position.z + clamped.z);
    }

    private Vector3 GetFlatForward()
    {
        Vector3 forward = transform.forward;
        forward.y = 0.0f;
        return forward.sqrMagnitude > 0.0001f ? forward.normalized : Vector3.forward;
    }

    // 指定の高さから下を調べて、床の上の位置にする(床が見つからなければ、fallbackYの高さにする)
    private static Vector3 OnFloor(Vector3 position, float fromY, float fallbackY)
    {
        Vector3 origin = new Vector3(position.x, fromY, position.z);
        bool isHit = Physics.Raycast(origin, Vector3.down, out RaycastHit hit, _floorSearchDepth,
            CS_PoliceLayers.obstacleLayers, QueryTriggerInteraction.Ignore);
        return isHit ? hit.point : new Vector3(position.x, fallbackY, position.z);
    }

    // カメラの少し前の床の高さ(まだ視線の位置が無い時の、床の高さに使う)
    private float GetHomeFloorY()
    {
        return OnFloor(transform.position + GetFlatForward() * 0.5f, transform.position.y, transform.position.y).y;
    }

    // 時刻から、普段の視線の位置を求める(範囲の中に収めて、床の上にする)
    // 床の当たり判定のすき間などで床が見つからない時は、fallbackY(直前の床の高さ)を保つ
    private Vector3 GetPatrolPoint(double time, float fallbackY)
    {
        Vector3 point;
        if (_route != null)
        {
            point = GetRoutePoint((float)(time * _gazeSpeed));
        }
        else
        {
            Vector3 direction = transform.rotation * _moveDirection;
            direction.y = 0.0f;
            float offset = _moveDistance > 0.0f ? Mathf.PingPong((float)(time * _gazeSpeed), _moveDistance) - _moveDistance * 0.5f : 0.0f;
            point = transform.position + GetFlatForward() * _gazeForward + direction.normalized * offset;
        }
        return OnFloor(ClampToRange(point), transform.position.y, fallbackY);
    }

    // ルートの上の位置を求める(周回なら最後から最初へ戻り、往復なら端で折り返す)
    private Vector3 GetRoutePoint(float travelled)
    {
        float length = _routeDistances[_routeDistances.Length - 1];
        float distance = _isRouteLoop ? Mathf.Repeat(travelled, length) : Mathf.PingPong(travelled, length);

        for (int i = 1; i < _route.Length; i++)
        {
            if (distance > _routeDistances[i] && i < _route.Length - 1) continue;

            float segment = _routeDistances[i] - _routeDistances[i - 1];
            float t = segment > 0.0f ? Mathf.Clamp01((distance - _routeDistances[i - 1]) / segment) : 0.0f;
            return Vector3.Lerp(_route[i - 1], _route[i], t);
        }
        return _route[_route.Length - 1];
    }

    // 視線のルートを作る(範囲を塗りつぶす動きなら、範囲から。ルートの動きなら、子の「RoutePoints」の、さらに子から。点が2つ未満なら使わない)
    private void BuildRoute()
    {
        _route = null;
        _routeDistances = null;
        _isRouteLoop = false;

        if (_gazeMode == GazeMode.Area)
        {
            // 範囲を塗りつぶす経路は、最後が最初に戻る閉じた形なので、周回する
            _isRouteLoop = true;
            SetRoute(CS_SecurityCameraScan.Build(transform.position, transform.forward, _rangeRadius, _rangeAngle, _diameter));
            return;
        }

        Transform root = transform.Find(routeRootName);
        if (root == null || root.childCount < 2) return;

        List<Vector3> points = new List<Vector3>();
        int count = _loopRoute ? root.childCount + 1 : root.childCount;
        for (int i = 0; i < count; i++) points.Add(root.GetChild(i % root.childCount).position);
        _isRouteLoop = _loopRoute;
        SetRoute(points);
    }

    // 点を順に結んだ線を、視線のルートにする(長さが無ければ使わない)
    private void SetRoute(List<Vector3> points)
    {
        if (points.Count < 2) return;

        float[] distances = new float[points.Count];
        for (int i = 1; i < points.Count; i++) distances[i] = distances[i - 1] + Vector3.Distance(points[i - 1], points[i]);
        if (distances[points.Count - 1] <= 0.0f) return;

        _route = points.ToArray();
        _routeDistances = distances;
    }

    private static double GetTime()
    {
        NetworkManager manager = NetworkManager.Singleton;
        return manager != null && manager.IsListening ? manager.ServerTime.Time : Time.timeAsDouble;
    }

    // 視線を動かせる範囲(扇形)と、視線の動きをSceneビューに表示する
    private void OnDrawGizmosSelected()
    {
        float floorY = GetHomeFloorY();
        Vector3 origin = new Vector3(transform.position.x, floorY + 0.1f, transform.position.z);

        Gizmos.color = new Color(0.3f, 0.7f, 1.0f, 0.9f);
        const int steps = 32;
        Vector3 previous = origin;
        for (int i = 0; i <= steps; i++)
        {
            float angle = -_rangeAngle * 0.5f + _rangeAngle * i / steps;
            Vector3 next = origin + Quaternion.AngleAxis(angle, Vector3.up) * GetFlatForward() * _rangeRadius;
            Gizmos.DrawLine(previous, next);
            previous = next;
        }
        Gizmos.DrawLine(previous, origin);

        Gizmos.color = new Color(1.0f, 0.9f, 0.3f, 0.9f);
        if (!Application.isPlaying) BuildRoute();
        if (_gazeMode == GazeMode.Area && _route != null)
        {
            DrawScanGizmo(floorY + 0.1f);
            return;
        }

        float length = _route != null ? _routeDistances[_routeDistances.Length - 1] : _moveDistance;
        for (int i = 0; i <= 8; i++)
        {
            Vector3 point = GetPatrolPoint(_gazeSpeed > 0.0f ? length * i / 8.0f / _gazeSpeed : 0.0f, floorY);
            Gizmos.DrawWireSphere(point, 0.2f);
            if (i == 0 || i == 8) Gizmos.DrawWireSphere(point, _diameter * 0.5f);
        }
    }

    // 範囲を塗りつぶす視線の経路を、床の高さで線にして表示する(最初の位置に、円も)
    private void DrawScanGizmo(float height)
    {
        Vector3 previous = new Vector3(_route[0].x, height, _route[0].z);
        Gizmos.DrawWireSphere(previous, _diameter * 0.5f);
        for (int i = 1; i < _route.Length; i++)
        {
            Vector3 next = new Vector3(_route[i].x, height, _route[i].z);
            Gizmos.DrawLine(previous, next);
            previous = next;
        }
    }
}
