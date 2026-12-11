/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-10-22 | 初回作成
 * 2026-12-04 | 照らしたプレイヤーがメインストリートにいる限り、追いかけるようにした(仕様書「プレイヤーがライトに照らされた時の処理」)
 * 2026-12-04 | ライトの大きさに応じて、モデルの大きさと追跡の速さが変わるようにした
 * 2026-12-04 | 照らしている様子の表示をCS_SecurityLightBeamに任せ、点灯の状態などを公開した
 * 2026-12-04 | 大きいライトほど、モデルが高く飛ぶようにした
 * 2026-12-04 | 追跡の同期と光の表示を、防犯カメラと共通にした
 * 2026-12-11 | 光の表示に、光が真下を向くことを知らせるようにした(光の形を作り直さないため)
 * 2026-12-11 | ソロで、置いた場所が今のエリアでない時は、消すようにした(警察のグループと同じ)
 * ================================================ */

using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// ストリートライト(警察陣営の防犯装置)のクラス。プランナーが指定した場所に置いて使う
/// ・円形のライトが、メインストリートを、指定した向きに指定した距離(0〜50m)だけ往復して照らす(距離0なら、その場に留まる)
/// ・ライトは、ライトの位置から上へ「照らす高さ」の範囲の中で、一番高い床を照らす(二階の床などが範囲に入れば、そこを照らす)
///   床が変わる場所を動けば、その時の一番高い床に円が乗る。照らされるのは、その床の上にいるプレイヤー
///   屋根がある場所では、屋根が一番高い床になるので、屋根の下にいるプレイヤーは照らされない(屋根の上にいれば照らされる)
/// ・プレイヤーが照らされると、警察陣営を警戒状態にし、ライトが赤と青で点滅する(その後は元の色に戻る)
/// ・照らしたプレイヤーがメインストリートにいる限り、追いかける(CS_SecurityLightChase)。裏路地やSAで見失ったら、元の動きへ戻る
/// ・ライトが大きいほど、モデルが大きくなって高く飛び、追跡は遅くなる
/// ・点灯・消灯を繰り返す設定にできる(消えている間は、照らされない。タイミングよく通り抜けるギミックに使う。追跡中は点いたまま)
/// 普段の位置と点灯は同期された時刻から計算するので、全員の画面で同じ動きになる(NetworkObjectは不要)
/// 追跡の開始・終了は、サーバーが決めて全員へ知らせる(CS_SecurityChaseSync)
/// ・ソロでは、置いた場所が今のエリアの時だけ出す(CS_SoloAreaActivation)
/// 照らされたかの判定と点滅は各マシンで行い、警戒状態にするのはサーバー(またはオフライン)だけで行う
/// </summary>
public class CS_SecurityLight : MonoBehaviour, ISecurityChaser, ISecurityBeamSource
{
    // 当たりを集める際に使い回すバッファ
    private readonly Collider[] _overlapBuffer = new Collider[16];

    // プレイヤーごとの、次に照らされ得る時刻(点滅している間は、照らされ直さない)
    private readonly Dictionary<CS_PlayerHealth, float> _nextHitTimes = new Dictionary<CS_PlayerHealth, float>();

    // 追跡の処理と、追跡をやめて元の動きへ戻っている最中か
    private CS_SecurityLightChase _chase = null;
    private bool _isReturning = false;

    // 追跡をやめた直後の、照らさないプレイヤーと、その期限
    private CS_PlayerHealth _ignoredPlayer = null;
    private float _ignoreUntil = 0.0f;

    // 追跡の開始・終了を知らせる時の、このライトの番号
    private int _syncId = 0;

    // ソロで、今のエリアでない時に消す処理
    private CS_SoloAreaActivation _areaActivation = null;

    // 追跡中か
    public bool isChasing => _chase != null && _chase.isChasing;

    // 今、地面を照らしているか(追跡中は、点いたまま)
    public bool isShining => isChasing || IsLit(GetTime());

    // 光の表示(CS_SecurityBeam)に渡す、円の直径(m)・円の中心(床の円盤の位置)・光が出る所(ドローンの下のレンズ)
    public float beamDiameter => _diameter;
    public Vector3 beamFloorCenter => transform.position + Vector3.up * (_disc != null ? _disc.localPosition.y : _discHeightOffset);
    public Vector3 beamLensPosition => _model != null
        ? _model.position + Vector3.down * (_lensDrop * _model.lossyScale.y)
        : transform.position + Vector3.up * _lightHeight;
    public float beamLensRadius => _model != null ? _lensRadius * _model.lossyScale.y : _lensRadius;
    public bool isBeamVertical => true;

    // モデルが元の大きさの時の、モデルの中心から下のレンズまでの長さと、レンズの半径(m)
    private const float _lensDrop = 0.31f;
    private const float _lensRadius = 0.15f;

    // 置かれた時の位置と向き(往復の基準)
    private Vector3 _originPosition = Vector3.zero;
    private Quaternion _originRotation = Quaternion.identity;

    // 1秒あたりに進む距離(m)
    private float _speed = 0.0f;

    // 複数経路で動く時の、経路の点(ワールド座標。最初に1度だけ求める)と、各点までの道のり(m)・全体の長さ(m)
    private Vector3[] _routeWorld = null;
    private float[] _routeDistances = null;
    private float _routeLength = 0.0f;

    // 経路の点を入れておく、子オブジェクトの名前(この子の、さらに子が、順に通る点になる)
    public const string routeRootName = "RoutePoints";

    // 今、ライトが照らしている床の高さ(ワールドのY)
    private float _floorY = 0.0f;

    // 床を探す時の、ライトの位置より下を調べる距離(m。ライトを地面にぴったり置いても、床を見つけられるようにする)
    private const float _floorSearchDepth = 1.0f;

    // 床に重ならないよう、ライトの円盤を床から浮かせる高さ(m)
    private const float _discHeightOffset = 0.05f;

    // 照らされるプレイヤーの足元が、一番高い床から、この距離(m)より下にいない・体の高さ(m)より上にいないこと
    private const float _floorTolerance = 0.5f;
    private const float _litBodyHeight = 2.5f;

    [Header("＝＝＝ データ ＝＝＝")]
    [SerializeField]
    [Tooltip("ストリートライトのデータ(速度の倍率・点滅の時間)")]
    private CSO_SecurityLightData _data = null;

    [SerializeField]
    [Tooltip("速度の基準にするプレイヤーのステータス(moveSpeedを基準速度にする)")]
    private CSO_PlayerStats _playerBaseStats = null;

    [Header("＝＝＝ 動き(置く場所ごとに設定) ＝＝＝")]
    [SerializeField]
    [Tooltip("動く向き(このオブジェクトの向き基準。X: 右 / Y: 上 / Z: 前)。左右・縦・斜めなど")]
    private Vector3 _moveDirection = Vector3.forward;

    [SerializeField, Range(0f, 500f)]
    [Tooltip("動く距離(m。置いた場所から、この距離まで往復する。0ならその場に留まる)")]
    private float _moveDistance = 5.0f;

    [SerializeField]
    [Tooltip("複数の点を通る経路で動く時に、最後の点から最初の点へ戻って周回するか(オフなら、最後の点で折り返して往復する)。経路の点は、子の「RoutePoints」の、さらに子に並べる(2つ以上あれば、上の「動く向き・距離」は使わない)")]
    private bool _loopRoute = false;

    [SerializeField]
    [Tooltip("照らしたプレイヤーを、メインストリートにいる限り追いかけるか")]
    private bool _canChase = true;

    [Header("＝＝＝ ライトの大きさ(置く場所ごとに設定) ＝＝＝")]
    [SerializeField, Min(0.5f)]
    [Tooltip("ライトの大きさ(照らす円の直径。m。ライトごとに変えられる)")]
    private float _diameter = 10.0f;

    [SerializeField, Min(0.5f)]
    [Tooltip("ライトが照らす高さ(m。ライトの位置から上へ、この高さの範囲の中で、一番高い床を照らす。範囲の外の床(二階など)は照らさない)")]
    private float _lightHeight = 3.0f;

    [Header("＝＝＝ 点灯・消灯(置く場所ごとに設定) ＝＝＝")]
    [SerializeField, Min(0f)]
    [Tooltip("点灯している時間(秒)")]
    private float _onDuration = 2.0f;

    [SerializeField, Min(0f)]
    [Tooltip("消灯している時間(秒。0なら、ずっと点灯したまま。0より大きいと、点灯と消灯を繰り返す)")]
    private float _offDuration = 0.0f;

    [Header("＝＝＝ 参照 ＝＝＝")]
    [SerializeField]
    [Tooltip("ライトの見た目(床を照らす円。大きさをライトの大きさに合わせ、照らす床の高さに置く)")]
    private Transform _disc = null;

    [SerializeField]
    [Tooltip("モデル(ライトの大きさに合わせて、大きさと高さを変える)")]
    private Transform _model = null;

    [SerializeField]
    [Tooltip("ライトの色を変えるクラス")]
    private CS_SecurityBlink _blink = null;

    [Header("＝＝＝ SE ＝＝＝")]
    [SerializeField]
    [Tooltip("照らした時のSE(StreetLightDetected)を鳴らすか。警戒状態のSEと同時に鳴るため、保留で既定オフ")]
    private bool _playDetectedSe = false;

    private void Awake()
    {
        _originPosition = transform.position;
        _originRotation = transform.rotation;

        float baseSpeed = _playerBaseStats != null ? _playerBaseStats.moveSpeed : 0.0f;
        float multiplier = _data != null ? _data.speedMultiplier : 0.0f;
        _speed = baseSpeed * multiplier;

        BuildRoute();
        ApplyDiscShape();
        ApplyModelSize();

        _syncId = CS_SecurityChaseSync.GetId(_originPosition);
        if (_data != null) _chase = new CS_SecurityLightChase(_data, _diameter);
    }

    private void Start()
    {
        // 床の当たり判定がそろってから、置いた場所の床を覚える
        _chase?.RememberHome(_originPosition);

        // ソロ: 置いた場所が今のエリアの時だけ出す(エリアが変わるたびに切り替える)
        _areaActivation = new CS_SoloAreaActivation(gameObject, _originPosition);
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
        _chase?.End();
        _isReturning = false;
        CS_SecurityChaseSync.Unregister(_syncId, this);
    }

    /// <summary>
    /// 子の「RoutePoints」の、さらに子(経路の点)から、経路を作るメソッド(点が2つ未満なら、経路は使わず、従来の「向きと距離」で動く)
    /// ライト自身が動いても、点の位置がずれないよう、ワールド座標で1度だけ控える
    /// </summary>
    private void BuildRoute()
    {
        _routeWorld = null;
        _routeDistances = null;
        _routeLength = 0.0f;

        Vector3[] points = GetRoutePoints();
        if (points.Length < 2) return;

        // 周回する時は、最後の点から最初の点へ戻る分も、道のりに足す
        int count = _loopRoute ? points.Length + 1 : points.Length;
        _routeWorld = new Vector3[count];
        _routeDistances = new float[count];
        for (int i = 0; i < count; i++)
        {
            _routeWorld[i] = points[i % points.Length];
            if (i > 0) _routeDistances[i] = _routeDistances[i - 1] + Vector3.Distance(_routeWorld[i - 1], _routeWorld[i]);
        }
        _routeLength = _routeDistances[count - 1];
    }

    /// <summary>
    /// 今の、経路の点の位置(ワールド座標)を、順に集めるメソッド(経路が無ければ、空)
    /// </summary>
    private Vector3[] GetRoutePoints()
    {
        Transform root = transform.Find(routeRootName);
        if (root == null) return new Vector3[0];

        Vector3[] points = new Vector3[root.childCount];
        for (int i = 0; i < points.Length; i++) points[i] = root.GetChild(i).position;
        return points;
    }

    private void OnValidate()
    {
        ApplyDiscShape();
        ApplyModelSize();
    }

    private void Update()
    {
        CS_SecurityChaseSync.EnsureHandler();

        double time = GetTime();
        UpdateMovement(time);
        UpdateFloorHeight();
    }

    /// <summary>
    /// ライトを動かすメソッド(追跡中はプレイヤーへ、見失ったら元の動きの位置へ戻り、それ以外は時刻で決まる位置)
    /// </summary>
    private void UpdateMovement(double time)
    {
        if (isChasing)
        {
            // 見失ったかは、サーバー(またはオフライン)だけが決めて、全員へ知らせる
            if (!CS_PoliceSquad.IsNetworkClientOnly() && _chase.IsLost(Time.deltaTime)) StopChase();
            else transform.position = _chase.Follow(transform.position, Time.deltaTime);
            return;
        }

        Vector3 patrolPosition = GetPosition(time);
        if (_isReturning)
        {
            transform.position = Vector3.MoveTowards(transform.position, patrolPosition, _chase.speed * Time.deltaTime);
            _isReturning = (transform.position - patrolPosition).sqrMagnitude > 0.01f;
            return;
        }
        transform.position = patrolPosition;
    }

    /// <summary>
    /// 照らしたプレイヤーが追跡できる場所にいれば、追跡を始めるメソッド(サーバー、またはオフラインで呼ぶ)
    /// </summary>
    private void TryStartChase(CS_PlayerHealth player)
    {
        if (!_canChase || isChasing || !_chase.CanChase(player)) return;

        ApplyChase(player, true);
        CS_SecurityChaseSync.Send(_syncId, player, true);
    }

    private void StopChase()
    {
        CS_PlayerHealth player = _chase.player;
        ApplyChase(player, false);
        CS_SecurityChaseSync.Send(_syncId, player, false);
    }

    /// <summary>
    /// 追跡の開始・終了を反映するメソッド(クライアントは、サーバーからの知らせで呼ぶ)
    /// </summary>
    /// <param name="player">追いかける(追いかけていた)プレイヤー</param>
    /// <param name="isStart">追跡を始めるならtrue、やめるならfalse</param>
    public void ApplyChase(CS_PlayerHealth player, bool isStart)
    {
        if (_chase == null) return;

        if (isStart)
        {
            if (player == null) return;
            _chase.Begin(player, _playerBaseStats != null ? _playerBaseStats.dashSpeed : 0.0f);
            _isReturning = false;
            return;
        }

        // 追跡していないのに終了の知らせが来た時は、戻る動きにしない(速さが分からず、戻れなくなるため)
        _isReturning = _chase.isChasing;
        _chase.End();
        _ignoredPlayer = player;
        _ignoreUntil = Time.time + _data.ignoreDurationAfterLost;
    }

    private void FixedUpdate()
    {
        if (_data == null || (!isChasing && !IsLit(GetTime()))) return;
        if (CS_GameStartGate.isHeld) return;   // ゲームが始まるまで(オープニングの間)は、プレイヤーを見つけない

        // ライトの円の上(床の探索範囲)にいるプレイヤーを集める
        float radius = _diameter * 0.5f;
        float bottom = transform.position.y - _floorSearchDepth - _floorTolerance;
        float top = transform.position.y + _lightHeight + _litBodyHeight;
        Vector3 center = new Vector3(transform.position.x, (bottom + top) * 0.5f, transform.position.z);
        Vector3 halfExtents = new Vector3(radius, (top - bottom) * 0.5f, radius);
        int count = Physics.OverlapBoxNonAlloc(center, halfExtents, _overlapBuffer, Quaternion.identity,
            CS_PoliceLayers.entityLayers, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++)
        {
            CS_PlayerHealth player = _overlapBuffer[i].GetComponentInParent<CS_PlayerHealth>();
            // 「警察に見つからない」効果の間のプレイヤーは、照らされない(減点・警戒状態・点滅もしない)
            if (player == null || player.isDead || CS_PoliceVision.IsHiddenFromPolice(player) || !IsInsideCircle(player.transform.position, radius)) continue;
            if (player == _ignoredPlayer && Time.time < _ignoreUntil) continue;
            if (!IsStandingOnLitFloor(_overlapBuffer[i].bounds.min.y, player.transform.position)) continue;

            // 照らされている間は、毎回、照らされている時間として知らせる(スコアの減点。点滅の間隔とは関係なく数える)
            if (!CS_PoliceSquad.IsNetworkClientOnly())
            {
                CS_PoliceAlertManager.ReportExposure(player);
                if (!CS_PoliceVision.IsRespawnInvincible(player)) TryStartChase(player);
            }
            if (!CanHit(player)) continue;

            OnLit(player);
        }
    }

    /// <summary>
    /// プレイヤーが、ライトに照らされる床の上にいるかを判定するメソッド
    /// プレイヤーの真上から真下へ(ライトの位置から上へ「照らす高さ」の範囲を)調べ、最初に当たった面(=一番高い床)に足元が乗っていれば照らされる
    /// 屋根などがあれば、その屋根が一番高い床になるので、屋根の下にいるプレイヤーは照らされない(屋根の上にいれば照らされる)
    /// </summary>
    /// <param name="feetY">プレイヤーの足元の高さ(ワールドのY)</param>
    /// <param name="position">プレイヤーの位置</param>
    /// <returns>照らされるならtrue</returns>
    private bool IsStandingOnLitFloor(float feetY, Vector3 position)
    {
        float baseY = transform.position.y;
        Vector3 origin = new Vector3(position.x, baseY + _lightHeight, position.z);
        bool isHit = Physics.Raycast(origin, Vector3.down, out RaycastHit hit, _lightHeight + _floorSearchDepth,
            CS_PoliceLayers.obstacleLayers, QueryTriggerInteraction.Ignore);
        float floorY = isHit ? hit.point.y : baseY;

        return feetY >= floorY - _floorTolerance && feetY <= floorY + _litBodyHeight;
    }

    /// <summary>
    /// 時刻から、ライトの位置を求めるメソッド
    /// 経路(2つ以上の点)があれば、点を順につないだ線の上を、往復(または周回)する
    /// 無ければ、置いた場所から指定した向きへ、指定した距離まで往復する
    /// </summary>
    private Vector3 GetPosition(double time)
    {
        if (_routeWorld != null && _routeLength > 0.0f) return GetRoutePosition(time);

        Vector3 direction = _originRotation * _moveDirection.normalized;
        float offset = Mathf.PingPong((float)(time * _speed), _moveDistance);
        return _originPosition + direction * offset;
    }

    /// <summary>
    /// 時刻から、経路の上の位置を求めるメソッド(周回なら、最後から最初へ戻る。往復なら、端で折り返す)
    /// </summary>
    private Vector3 GetRoutePosition(double time)
    {
        float travelled = (float)(time * _speed);
        float distance = _loopRoute ? Mathf.Repeat(travelled, _routeLength) : Mathf.PingPong(travelled, _routeLength);

        // distanceを含む区間を探して、その中を補間する
        for (int i = 1; i < _routeWorld.Length; i++)
        {
            if (distance > _routeDistances[i] && i < _routeWorld.Length - 1) continue;

            float segment = _routeDistances[i] - _routeDistances[i - 1];
            float t = segment > 0.0f ? Mathf.Clamp01((distance - _routeDistances[i - 1]) / segment) : 0.0f;
            return Vector3.Lerp(_routeWorld[i - 1], _routeWorld[i], t);
        }
        return _routeWorld[_routeWorld.Length - 1];
    }

    /// <summary>
    /// 照らす床の高さを求め、ライトの見た目をその床の上に置くメソッド
    /// ライトの位置から上へ「照らす高さ」(と、足元の少し下)の範囲を、上から下へ調べ、最初に当たった面(=一番高い床)を照らす
    /// 何も当たらなければ、ライトの位置の高さを照らす
    /// </summary>
    private void UpdateFloorHeight()
    {
        Vector3 origin = transform.position + Vector3.up * _lightHeight;
        bool isHit = Physics.Raycast(origin, Vector3.down, out RaycastHit hit, _lightHeight + _floorSearchDepth,
            CS_PoliceLayers.obstacleLayers, QueryTriggerInteraction.Ignore);
        _floorY = isHit ? hit.point.y : transform.position.y;

        if (_disc == null) return;

        Vector3 discPosition = _disc.position;
        discPosition.y = _floorY + _discHeightOffset;
        _disc.position = discPosition;
    }

    /// <summary>
    /// 時刻から、点灯しているかを求めるメソッド(消灯の時間が0なら、常に点灯)
    /// </summary>
    private bool IsLit(double time)
    {
        float cycle = _onDuration + _offDuration;
        if (_offDuration <= 0.0f || cycle <= 0.0f) return true;

        return time % cycle < _onDuration;
    }

    /// <summary>
    /// 往復と点灯の基準にする時刻を取得するメソッド(ネットワーク接続中は、全員で揃った時刻)
    /// </summary>
    private static double GetTime()
    {
        NetworkManager manager = NetworkManager.Singleton;
        return manager != null && manager.IsListening ? manager.ServerTime.Time : Time.timeAsDouble;
    }

    /// <summary>
    /// 位置が、ライトの円の中(水平方向の距離が半径以内)かを判定するメソッド
    /// </summary>
    private bool IsInsideCircle(Vector3 position, float radius)
    {
        Vector3 offset = position - transform.position;
        offset.y = 0.0f;
        return offset.sqrMagnitude <= radius * radius;
    }

    /// <summary>
    /// プレイヤーを照らせるか(前に照らしてから、点滅の時間が経っているか)を判定し、次の時刻を更新するメソッド
    /// </summary>
    private bool CanHit(CS_PlayerHealth player)
    {
        if (_nextHitTimes.TryGetValue(player, out float nextTime) && Time.time < nextTime) return false;

        _nextHitTimes[player] = Time.time + _data.flashDuration;
        return true;
    }

    /// <summary>
    /// プレイヤーが照らされた時の処理(点滅は各マシンで、警戒状態にするのはサーバーだけ)
    /// </summary>
    private void OnLit(CS_PlayerHealth player)
    {
        if (_blink != null) _blink.StartFlash(_data.flashDuration);
        if (_playDetectedSe) CS_SoundManager.instance?.PlaySe(CSE_SeId.StreetLightDetected, transform.position);

        if (CS_PoliceSquad.IsNetworkClientOnly()) return;

        CS_PoliceAlertManager.ReportTouch(player, player.transform.position, transform.position);
    }

    /// <summary>
    /// ライトの見た目を、ライトの大きさ(直径)に合わせるメソッド(薄い円盤)
    /// </summary>
    private void ApplyDiscShape()
    {
        if (_disc == null) return;

        _disc.localPosition = Vector3.up * _discHeightOffset;
        _disc.localRotation = Quaternion.identity;
        _disc.localScale = new Vector3(_diameter, 0.01f, _diameter);
    }

    // モデルの元の大きさでの、中心から下の端までの長さ(m)
    private const float _modelBottomOffset = 0.33f;

    /// <summary>
    /// モデルの大きさを、ライトの直径に比例させ、飛ぶ高さを合わせるメソッド(高さは、モデルの下の端で決める)
    /// </summary>
    private void ApplyModelSize()
    {
        if (_model == null || _data == null) return;

        float scale = _diameter / _data.modelBaseDiameter;
        _model.localScale = Vector3.one * scale;
        _model.localPosition = Vector3.up * (_data.GetModelBottomHeight(_diameter) + _modelBottomOffset * scale);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1.0f, 0.9f, 0.3f, 0.9f);

        // 経路があれば、点を順につないだ線と、各点のライトを表示する(再生中は、控えた点)
        Vector3[] route = Application.isPlaying && _routeWorld != null ? _routeWorld : GetRoutePoints();
        if (route.Length >= 2)
        {
            for (int i = 0; i < route.Length; i++)
            {
                if (i > 0) Gizmos.DrawLine(route[i - 1], route[i]);
                DrawCylinder(route[i], _diameter * 0.5f, _lightHeight);
            }
            if (_loopRoute && !(Application.isPlaying && _routeWorld != null)) Gizmos.DrawLine(route[route.Length - 1], route[0]);
            return;
        }

        // 動く範囲(両端のライトと、その間の線)をSceneビューに表示する
        Vector3 origin = Application.isPlaying ? _originPosition : transform.position;
        Quaternion rotation = Application.isPlaying ? _originRotation : transform.rotation;
        Vector3 end = origin + rotation * _moveDirection.normalized * _moveDistance;

        Gizmos.color = new Color(1.0f, 0.9f, 0.3f, 0.9f);
        Gizmos.DrawLine(origin, end);
        DrawCylinder(origin, _diameter * 0.5f, _lightHeight);
        DrawCylinder(end, _diameter * 0.5f, _lightHeight);
    }

    /// <summary>
    /// 照らす範囲(円柱)をGizmosで描くメソッド
    /// </summary>
    private static void DrawCylinder(Vector3 bottom, float radius, float height)
    {
        Vector3 top = bottom + Vector3.up * height;
        Gizmos.DrawWireSphere(bottom, 0.1f);
        DrawCircle(bottom, radius);
        DrawCircle(top, radius);
        foreach (Vector3 direction in new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.back })
        {
            Gizmos.DrawLine(bottom + direction * radius, top + direction * radius);
        }
    }

    /// <summary>
    /// 水平な円をGizmosで描くメソッド
    /// </summary>
    private static void DrawCircle(Vector3 center, float radius)
    {
        const int segments = 32;
        Vector3 previous = center + Vector3.right * radius;
        for (int i = 1; i <= segments; i++)
        {
            float angle = (float)i / segments * Mathf.PI * 2.0f;
            Vector3 next = center + new Vector3(Mathf.Cos(angle), 0.0f, Mathf.Sin(angle)) * radius;
            Gizmos.DrawLine(previous, next);
            previous = next;
        }
    }
}
