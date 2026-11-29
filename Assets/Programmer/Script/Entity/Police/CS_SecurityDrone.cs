/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-10-21 | 初回作成
 * 2026-11-09 | 警戒状態の判定用に、今気にしているプレイヤーを公開した(TryGetAlertSubject)
 * ================================================ */

using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 巡回ドローン(警察陣営の防犯装置)のクラス
/// ・足が遅い。空中に浮いているので、3Dの巡回ポイントを順に回る(立体的に巡回できる)
///   プレイヤーを見ている時間が一定の長さたまると、制圧モードに入り、プレイヤーを攻撃する(テーザーで動けなくして、即死攻撃を溜める)
///   制圧モードの動きは、CS_SecurityDroneSuppressionが行う
/// ・警察と同じ視界(視野角・距離・高さ)を持つ。プレイヤーを見つけたら、警察陣営を警戒状態にする
///   見つけている間は、目が青と赤で点滅する。見失ったあとも、しばらく(設定の時間)ついてくる
/// ・背中から攻撃されると、一定時間動かなくなる(スタン)。目も消える。パリーの反撃(IStunnable)でもスタンする
///   空中にいても殴れるよう、ドローンの下から地面までの「当たり判定の柱」を持つ(攻撃の判定にだけ当たり、物理的にはぶつからない)
/// ・巡回範囲(任意のコライダー)を指定すると、その中から出ない(「2Fだけ」「裏道だけ」などの条件に使う)
/// 判断と移動はサーバー(またはオフライン)だけで行い、位置はNetworkTransformで、状態はNetworkVariableで全員へ同期する
/// 出現とデータの受け渡しはCS_SecurityDroneSpawnerが行う
/// </summary>
[RequireComponent(typeof(CS_PoliceVision))]
public class CS_SecurityDrone : NetworkBehaviour, IDamageable, IStunnable
{
    // 出現している巡回ドローン(警戒状態の判定に使う)
    private static readonly List<CS_SecurityDrone> _activeDrones = new List<CS_SecurityDrone>();

    // 状態(書き込みはサーバーのみ。見た目を全員で合わせるために同期する)
    private readonly NetworkVariable<CSE_SecurityDroneState> _state = new NetworkVariable<CSE_SecurityDroneState>();

    // サーバー(またはオフライン)が判断に使う状態
    private CSE_SecurityDroneState _currentState = CSE_SecurityDroneState.Patrol;

    private CS_PoliceVision _vision = null;
    private CSO_SecurityDroneData _data = null;

    // 速度(m/秒)
    private float _patrolSpeed = 0.0f;
    private float _chaseSpeed = 0.0f;

    // 巡回ポイントと、今向かっているポイント・巡回範囲(無ければnull)
    private Transform[] _patrolPoints = new Transform[0];
    private int _patrolIndex = 0;
    private Collider _patrolArea = null;

    // 追っているプレイヤーと、最後に見た位置・追い続ける残り時間
    private Transform _target = null;
    private Vector3 _lastSeenPosition = Vector3.zero;
    private float _chaseTimer = 0.0f;

    // スタンの残り時間・次に判断するまでの残り時間・障害物で進めない(避け続けている)時間
    private float _stunTimer = 0.0f;
    private float _thinkTimer = 0.0f;
    private float _blockedTimer = 0.0f;

    // 障害物を避ける時に、先に試す側(1: 右 / -1: 左。避けられた側を覚えて、左右に迷わないようにする)
    private float _detourSide = 1.0f;

    // 避けると決めた向きと、その向きで進み続ける残り時間(障害物のそばで、避ける向きが細かく入れ替わらないようにする)
    private Vector3 _detourDirection = Vector3.forward;
    private float _detourHold = 0.0f;

    // 避けると決めた向きで、最低限進み続ける時間(秒)
    private const float _detourHoldTime = 0.5f;

    // 障害物を避ける時に、まっすぐな向きから外す角度(度。小さい角度から順に試す)と、上へ避ける角度(度)
    private static readonly float[] _detourYawAngles = { 30.0f, 60.0f, 90.0f, 120.0f };
    private const float _detourPitchAngle = 45.0f;

    // プレイヤーを見ている時間の合計(秒。制圧モードに入る条件。巡回に戻る・スタンされる・制圧モードを終えると、0に戻す)
    private float _detectedTime = 0.0f;

    // 制圧モード(プレイヤーを攻撃する動き)を管理するクラス(付いていなければ、攻撃しない)
    private CS_SecurityDroneSuppression _suppression = null;

    // 初期化済みか(Settingが呼ばれた=サーバー、またはオフラインだけがtrue)
    private bool _isInitialized = false;

    [Header("＝＝＝ 動き ＝＝＝")]
    [SerializeField, Min(0.01f)]
    [Tooltip("状況を判断する間隔(秒)")]
    private float _thinkInterval = 0.2f;

    [SerializeField, Min(0f)]
    [Tooltip("巡回ポイントに、この距離まで近づいたら着いたとみなす(m)")]
    private float _arriveDistance = 0.3f;

    [SerializeField, Min(0f)]
    [Tooltip("追う時に、プレイヤーにこの水平距離まで近づいたら止まる(m。攻撃はしないので、触れるほどは近づかない)")]
    private float _stopDistance = 1.5f;

    [SerializeField, Min(0f)]
    [Tooltip("追う時に、プレイヤーの位置からどれだけ上を飛ぶか(m)")]
    private float _hoverHeight = 2.0f;

    [SerializeField, Min(0f)]
    [Tooltip("向きを変える速さ(度/秒)")]
    private float _turnSpeed = 180.0f;

    [SerializeField, Min(0.05f)]
    [Tooltip("壁などにぶつかるかを調べる、体の半径(m)")]
    private float _bodyRadius = 0.4f;

    [SerializeField, Min(0.1f)]
    [Tooltip("進む向きにこの距離まで障害物が近づいたら、少しルートから外れて避け始める(m)")]
    private float _avoidDistance = 1.5f;

    [SerializeField, Min(0.1f)]
    [Tooltip("巡回中に、避けられない・避け続けたまま、この時間が経ったら、次の巡回ポイントへ向かう(秒)")]
    private float _blockedSkipTime = 6.0f;

    [Header("＝＝＝ 当たり判定の柱 ＝＝＝")]
    [SerializeField, Min(0.05f)]
    [Tooltip("当たり判定の柱の半径(m)。プレイヤーの攻撃の判定が、この柱に触れれば当たる")]
    private float _hitColumnRadius = 0.5f;

    [SerializeField, Min(0.1f)]
    [Tooltip("当たり判定の柱の最大の長さ(m)。ドローンの下の地面がこれより遠い時は、この長さまで")]
    private float _hitColumnMaxLength = 8.0f;

    [Header("＝＝＝ 見た目 ＝＝＝")]
    [SerializeField]
    [Tooltip("目(顔)の色を変えるクラス")]
    private CS_SecurityBlink _faceBlink = null;

    [SerializeField]
    [Tooltip("目(顔)の見た目。スタン中は消す")]
    private Renderer _faceRenderer = null;

    [Header("＝＝＝ SE ＝＝＝")]
    [SerializeField]
    [Tooltip("巡回中の音(PatrolDronePatrol)を、巡回・追跡している間ループで鳴らすか。音量・3Dの設定はSEのデータベースのものを使う")]
    private bool _loopPatrolSe = true;

    [SerializeField]
    [Tooltip("追跡に変わった時のSE(PatrolDroneChase)を鳴らすか。追跡に変わる時は警戒状態のSEが鳴るため、保留で既定オフ")]
    private bool _playChaseSe = false;

    [SerializeField, Min(0.0f)]
    [Tooltip("巡回中の音を、鳴らし始める・止めるのにかける時間(秒)")]
    private float _patrolSeFadeTime = 0.5f;

    // 巡回中の音を鳴らすAudioSource(子オブジェクトに作る。ドローンと一緒に動く)
    private AudioSource _patrolSource = null;
    private float _patrolSeBaseVolume = 1.0f;   // データベースの音量
    private float _patrolSeFade = 0.0f;         // 今の大きさの割合(0〜1)

    // ドローンの下から地面までの、攻撃の判定に当たる柱(起動時に作る。ドローンの高さに合わせて、長さを変える)
    private CapsuleCollider _hitColumn = null;

    // 今の状態(全クライアントで分かる。ネットワークに出現していない時は、判断に使っている状態)
    public CSE_SecurityDroneState state => IsSpawned ? _state.Value : _currentState;

    // 出現している巡回ドローン
    public static IReadOnlyList<CS_SecurityDrone> activeDrones => _activeDrones;

    // 制圧モードのクラスが使う: ドローンのデータ・追跡速度
    public CSO_SecurityDroneData data => _data;
    public float chaseSpeed => _chaseSpeed;

    private void Awake()
    {
        _vision = GetComponent<CS_PoliceVision>();
        _suppression = GetComponent<CS_SecurityDroneSuppression>();
        CreateHitColumn();
    }

    public override void OnNetworkSpawn()
    {
        _state.OnValueChanged += OnStateChanged;
        ApplyVisual(_state.Value);
    }

    public override void OnNetworkDespawn()
    {
        _state.OnValueChanged -= OnStateChanged;
    }

    /// <summary>
    /// 出現した時のデータと巡回の設定を渡すメソッド(サーバー、またはオフラインで呼ぶこと)
    /// </summary>
    /// <param name="data">巡回ドローンのデータ</param>
    /// <param name="playerBaseStats">速度の基準にするプレイヤーのステータス</param>
    /// <param name="patrolPoints">巡回ポイント(3D。順に回る)</param>
    /// <param name="patrolArea">巡回範囲(動ける範囲。無ければnull)</param>
    public void Setting(CSO_SecurityDroneData data, CSO_PlayerStats playerBaseStats, Transform[] patrolPoints, Collider patrolArea)
    {
        _data = data;
        _patrolSpeed = playerBaseStats.moveSpeed * data.patrolSpeedMultiplier;
        _chaseSpeed = playerBaseStats.moveSpeed * data.chaseSpeedMultiplier;
        _patrolPoints = patrolPoints;
        _patrolArea = patrolArea;
        _patrolIndex = FindNearestPatrolPoint();

        _vision.Setting(data.viewAngle, data.viewDistance, data.viewHeight);
        _thinkTimer = Random.Range(0.0f, _thinkInterval);
        _isInitialized = true;
    }

    private void OnEnable()
    {
        if (!_activeDrones.Contains(this)) _activeDrones.Add(this);
    }

    private void OnDisable()
    {
        _activeDrones.Remove(this);
    }

    /// <summary>
    /// 警戒状態の判定に使う、ドローンが今気にしているプレイヤーを取得するメソッド(サーバー、またはオフラインだけ正しい)
    /// 見ている間・攻撃している間は「見つけている(発見中)」、見失ったあと追っている間は「見つけていない(捜索中)」
    /// </summary>
    /// <param name="player">気にしているプレイヤー</param>
    /// <param name="isFound">見つけている(発見中)ならtrue、見失ったあとの追跡(捜索中)ならfalse</param>
    /// <returns>気にしているプレイヤーがいればtrue(巡回中・スタン中・攻撃後の隙などはfalse)</returns>
    public bool TryGetAlertSubject(out CS_PlayerHealth player, out bool isFound)
    {
        player = null;
        isFound = false;
        if (!_isInitialized || _target == null) return false;

        switch (_currentState)
        {
            case CSE_SecurityDroneState.Detected:
            case CSE_SecurityDroneState.TaserCharge:
            case CSE_SecurityDroneState.TaserAim:
            case CSE_SecurityDroneState.KillApproach:
            case CSE_SecurityDroneState.KillCharge:
                isFound = true;
                break;
            case CSE_SecurityDroneState.Chase:
                break;
            default:
                return false;
        }

        return _target.TryGetComponent(out player);
    }

    // 巡回中の音(巡回・追跡の間)は、全員のPCで、同期された状態(state)を見て鳴らす(Updateは判断するマシンでしか進まないので、ここで行う)
    private void LateUpdate()
    {
        UpdatePatrolLoopSe();
    }

    /// <summary>
    /// 巡回・追跡している間だけ、巡回中の音をループで鳴らすメソッド(鳴らし始め・止める時は、_patrolSeFadeTime秒かけてなめらかに変える)
    /// サウンドマネージャーがまだ無い時は、次のフレームでもう一度試す
    /// </summary>
    private void UpdatePatrolLoopSe()
    {
        if (!_loopPatrolSe) return;

        if (_patrolSource == null)
        {
            CS_SoundManager manager = CS_SoundManager.instance;
            if (manager == null) return;

            GameObject sourceObject = new GameObject("PatrolLoopSe");
            sourceObject.transform.SetParent(transform, false);
            AudioSource source = sourceObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            if (!manager.TrySetupLoopSe(CSE_SeId.PatrolDronePatrol, source))
            {
                Destroy(sourceObject);
                _loopPatrolSe = false;   // データベースに無い・音が無い時は、試し続けない
                return;
            }

            _patrolSource = source;
            _patrolSeBaseVolume = source.volume;
            _patrolSeFade = 0.0f;
            source.volume = 0.0f;
            // 複数のドローンの音が揃って聞こえないよう、始める位置をずらす
            if (source.clip != null && source.clip.length > 0.0f) source.time = Random.Range(0.0f, source.clip.length * 0.99f);
        }

        // 巡回中・見つけている間・追跡中は鳴らし続ける(スタン中などは止める)
        CSE_SecurityDroneState current = state;
        bool shouldPlay = current == CSE_SecurityDroneState.Patrol || current == CSE_SecurityDroneState.Detected || current == CSE_SecurityDroneState.Chase;
        float step = _patrolSeFadeTime > 0.0f ? Time.deltaTime / _patrolSeFadeTime : 1.0f;
        _patrolSeFade = Mathf.MoveTowards(_patrolSeFade, shouldPlay ? 1.0f : 0.0f, step);
        _patrolSource.volume = _patrolSeBaseVolume * _patrolSeFade;

        if (_patrolSeFade > 0.0f && !_patrolSource.isPlaying) _patrolSource.Play();
        else if (_patrolSeFade <= 0.0f && _patrolSource.isPlaying) _patrolSource.Pause();
    }

    private void Update()
    {
        if (!_isInitialized) return;

        if (_currentState == CSE_SecurityDroneState.Stunned)
        {
            UpdateStun();
            return;
        }

        // 制圧モード中は、制圧モードのクラスが動かす(終わったら、追跡に戻る)
        if (_suppression != null && _suppression.isActive)
        {
            UpdateSuppression();
            return;
        }

        // プレイヤーを見ている間は、毎フレーム、見られている時間として知らせる(スコアの減点)
        if (_currentState == CSE_SecurityDroneState.Detected && _target != null) ReportExposure(_target);

        // 見つけたかの判断は、一定間隔で行う(視界判定の負荷を抑えるため)
        _thinkTimer -= Time.deltaTime;
        if (_thinkTimer <= 0.0f)
        {
            _thinkTimer = _thinkInterval;
            Think();
        }

        UpdateMovement();
        UpdateHitColumn();
    }

    /// <summary>
    /// IDamageable実装。攻撃者が分からないダメージでは、何も起きない(ダメージでは壊れない)
    /// </summary>
    public void TakeDamage(float damage)
    {
    }

    /// <summary>
    /// IDamageable実装(攻撃者付き)。攻撃者が背中側にいれば、スタンする
    /// </summary>
    public void TakeDamage(float damage, GameObject attacker)
    {
        if (!_isInitialized || attacker == null) return;
        if (!IsBehind(attacker.transform.position)) return;

        Stun(_data.stunDuration);
    }

    /// <summary>
    /// IStunnable実装。パリーの反撃などで、指定した時間の間、動かなくする
    /// </summary>
    /// <param name="duration">動かなくなる時間(秒)</param>
    public void Stun(float duration)
    {
        if (!_isInitialized) return;

        _stunTimer = duration;
        _target = null;
        _detectedTime = 0.0f;
        if (_suppression != null) _suppression.Cancel();
        SetState(CSE_SecurityDroneState.Stunned);
    }

    /// <summary>
    /// 見ているプレイヤーを、見られている時間として警察側の管理へ知らせるメソッド(スコアの減点に使う)
    /// </summary>
    private static void ReportExposure(Transform player)
    {
        if (player.TryGetComponent(out CS_PlayerHealth health)) CS_PoliceAlertManager.ReportExposure(health);
    }

    /// <summary>
    /// 視界を調べ、プレイヤーを見つけた・見失った時の状態の移り変わりを決めるメソッド
    /// </summary>
    private void Think()
    {
        Transform seen = FindPlayer();
        if (seen != null)
        {
            OnSeen(seen);
            return;
        }

        if (_currentState == CSE_SecurityDroneState.Detected) SetState(CSE_SecurityDroneState.Chase);
        if (_currentState != CSE_SecurityDroneState.Chase) return;

        // 見失ったあとも、設定の時間はついてくる
        _chaseTimer -= _thinkInterval;
        if (_chaseTimer <= 0.0f) EndChase();
    }

    /// <summary>
    /// 視界に映っているプレイヤーを探すメソッド(悪人・ホログラムは対象にしない)
    /// </summary>
    /// <returns>見えているプレイヤー(いなければnull)</returns>
    private Transform FindPlayer()
    {
        Transform found = _vision.FindTarget(_target, out int priority);
        if (found == null || found.GetComponent<CS_PlayerHealth>() == null) return null;

        return found;
    }

    /// <summary>
    /// プレイヤーを見つけた時の処理(追う対象を決め、警察陣営を警戒状態にする)
    /// </summary>
    private void OnSeen(Transform player)
    {
        _target = player;
        _lastSeenPosition = player.position;
        _chaseTimer = _data.chaseDuration;
        SetState(CSE_SecurityDroneState.Detected);

        CS_PoliceAlertManager.Report(player.GetComponent<CS_PlayerHealth>(), player.position, transform.position);

        // 見ている時間がたまったら、制圧モードに入る(プレイヤーを攻撃する)
        _detectedTime += _thinkInterval;
        if (_suppression != null && _detectedTime >= _data.modeTransitionTime) _suppression.Begin(player);
    }

    /// <summary>
    /// 制圧モードを進めるメソッド(毎フレーム。制圧モードが終わったら、プレイヤーを見失った状態で、追跡に戻る)
    /// </summary>
    private void UpdateSuppression()
    {
        _suppression.Tick(Time.deltaTime);
        UpdateHitColumn();
        if (_suppression.isActive) return;

        _detectedTime = 0.0f;
        _chaseTimer = _data.chaseDuration;
        SetState(CSE_SecurityDroneState.Chase);
    }

    /// <summary>
    /// 追うのをやめて、巡回に戻るメソッド(一番近い巡回ポイントへ向かう)
    /// </summary>
    private void EndChase()
    {
        _target = null;
        _detectedTime = 0.0f;
        _patrolIndex = FindNearestPatrolPoint();
        SetState(CSE_SecurityDroneState.Patrol);
    }

    /// <summary>
    /// スタンの残り時間を進め、終わったら巡回に戻るメソッド
    /// </summary>
    private void UpdateStun()
    {
        _stunTimer -= Time.deltaTime;
        if (_stunTimer > 0.0f) return;

        EndChase();
    }

    /// <summary>
    /// 攻撃の判定に当たる、ドローンの下から地面までの柱を作るメソッド
    /// 柱は、他の物との物理的なぶつかりを全部無視する(プレイヤーが柱にぶつかって進めなくならないようにする)
    /// 攻撃の判定(Physics.Overlap系)は、ぶつかりの設定に関係なく当たる
    /// </summary>
    private void CreateHitColumn()
    {
        GameObject column = new GameObject("HitColumn");
        column.layer = gameObject.layer;
        column.transform.SetParent(transform, false);

        _hitColumn = column.AddComponent<CapsuleCollider>();
        _hitColumn.direction = 1;
        _hitColumn.radius = _hitColumnRadius;
        _hitColumn.height = _hitColumnRadius * 2.0f;
        _hitColumn.excludeLayers = ~0;
    }

    /// <summary>
    /// 当たり判定の柱を、ドローンの位置から真下の地面までの長さに合わせるメソッド
    /// </summary>
    private void UpdateHitColumn()
    {
        float length = _hitColumnMaxLength;
        if (Physics.Raycast(transform.position, Vector3.down, out RaycastHit hit, _hitColumnMaxLength,
            CS_PoliceLayers.obstacleLayers, QueryTriggerInteraction.Ignore))
        {
            length = hit.distance;
        }

        // ドローンの体(中心)から地面まで。カプセルの高さは、両端の半球を含むので、半径の2倍以上にする
        _hitColumn.height = Mathf.Max(length, _hitColumnRadius * 2.0f);
        _hitColumn.center = new Vector3(0.0f, -_hitColumn.height * 0.5f, 0.0f);
    }

    /// <summary>
    /// 制圧モードのクラスが使う: 目的地へ、1フレーム分進むメソッド(壁を避ける・巡回範囲から出ない)
    /// </summary>
    public void SteerTo(Vector3 destination, float speed)
    {
        MoveToward(destination, speed);
    }

    /// <summary>
    /// 制圧モードのクラスが使う: 指定した位置の方へ、水平方向に少しずつ向きを変えるメソッド
    /// </summary>
    public void FaceToward(Vector3 position)
    {
        TurnToward(position - transform.position);
    }

    /// <summary>
    /// 制圧モードのクラスが使う: 状態(見た目)を変えるメソッド
    /// </summary>
    public void ChangeState(CSE_SecurityDroneState newState)
    {
        SetState(newState);
    }

    /// <summary>
    /// 制圧モードのクラスが使う: 追う相手を変えるメソッド(テーザーが当たったプレイヤーへ変える)
    /// </summary>
    public void SetTarget(Transform target)
    {
        _target = target;
    }

    /// <summary>
    /// 状態に応じた目的地へ、移動するメソッド
    /// </summary>
    private void UpdateMovement()
    {
        bool isChasing = _currentState == CSE_SecurityDroneState.Detected || _currentState == CSE_SecurityDroneState.Chase;
        if (!isChasing && _patrolPoints.Length == 0) return;

        Vector3 destination = isChasing ? GetChaseDestination() : _patrolPoints[_patrolIndex].position;
        MoveToward(destination, isChasing ? _chaseSpeed : _patrolSpeed);

        if (!isChasing) CheckArrivedAtPatrolPoint(destination);
    }

    /// <summary>
    /// 追う時の目的地を求めるメソッド(プレイヤーの少し上。水平方向に近づきすぎたら、その場で止まる)
    /// </summary>
    public Vector3 GetChaseDestination()
    {
        Vector3 targetPosition = _target != null ? _target.position : _lastSeenPosition;
        Vector3 destination = targetPosition + Vector3.up * _hoverHeight;

        Vector3 flat = destination - transform.position;
        flat.y = 0.0f;
        if (flat.magnitude < _stopDistance)
        {
            destination.x = transform.position.x;
            destination.z = transform.position.z;
        }
        return destination;
    }

    /// <summary>
    /// 目的地へ向かって、1フレーム分だけ進むメソッド(巡回範囲の外へは出ない)
    /// 進む向きに障害物があれば、少しルートから外れて、通れる向きへ進む(避けられなければ、その場で止まる)
    /// </summary>
    private void MoveToward(Vector3 destination, float speed)
    {
        Vector3 delta = destination - transform.position;
        float stepLength = Mathf.Min(delta.magnitude, speed * Time.deltaTime);
        if (stepLength < 0.0001f) return;

        if (!TryChooseDirection(delta.normalized, out Vector3 direction, out bool isDetouring))
        {
            _blockedTimer += Time.deltaTime;
            return;
        }

        // 避けている間も、時間を数える(避け続けても抜けられない時に、巡回ポイントを飛ばすため)
        _blockedTimer = isDetouring ? _blockedTimer + Time.deltaTime : 0.0f;

        TurnToward(direction);
        Vector3 next = transform.position + direction * stepLength;
        transform.position = _patrolArea != null ? _patrolArea.ClosestPoint(next) : next;
    }

    /// <summary>
    /// 実際に進む向きを決めるメソッド(障害物が無ければ本来の向き。あれば避ける向き。避けると決めた向きは、しばらく保つ)
    /// </summary>
    /// <param name="desired">本来進みたい向き</param>
    /// <param name="direction">実際に進む向き</param>
    /// <param name="isDetouring">障害物を避けているか</param>
    /// <returns>進める向きが見つかればtrue(避けられなければfalse)</returns>
    private bool TryChooseDirection(Vector3 desired, out Vector3 direction, out bool isDetouring)
    {
        direction = desired;
        isDetouring = false;

        // 避けると決めた向きが、まだ通れるなら、しばらくその向きで進む
        if (_detourHold > 0.0f && !IsBlocked(_detourDirection))
        {
            _detourHold -= Time.deltaTime;
            direction = _detourDirection;
            isDetouring = true;
            return true;
        }

        _detourHold = 0.0f;
        if (!IsBlocked(desired)) return true;

        isDetouring = true;
        if (!TryFindDetour(desired, out direction)) return false;

        _detourDirection = direction;
        _detourHold = _detourHoldTime;
        return true;
    }

    /// <summary>
    /// 進む向きに、障害物(壁など)があるかを判定するメソッド(避け始める距離の先まで調べる)
    /// </summary>
    private bool IsBlocked(Vector3 direction)
    {
        return Physics.SphereCast(transform.position, _bodyRadius, direction, out RaycastHit hit,
            _avoidDistance, CS_PoliceLayers.obstacleLayers, QueryTriggerInteraction.Ignore);
    }

    /// <summary>
    /// 障害物を避けて進める向きを探すメソッド
    /// まっすぐな向きに近い順に、左右(先に試すのは、前回避けられた側)・上へ角度をずらして試す
    /// </summary>
    /// <param name="direction">本来進みたい向き</param>
    /// <param name="detour">避けて進める向き</param>
    /// <returns>通れる向きが見つかればtrue</returns>
    private bool TryFindDetour(Vector3 direction, out Vector3 detour)
    {
        foreach (float angle in _detourYawAngles)
        {
            for (int i = 0; i < 2; i++)
            {
                float side = i == 0 ? _detourSide : -_detourSide;
                detour = Quaternion.AngleAxis(angle * side, Vector3.up) * direction;
                if (IsBlocked(detour)) continue;

                _detourSide = side;
                return true;
            }

            // 最初の角度では、横の次に上へ避けられるかも試す(空中なので、上を越えられる)
            if (angle > _detourYawAngles[0]) continue;

            detour = Vector3.RotateTowards(direction, Vector3.up, _detourPitchAngle * Mathf.Deg2Rad, 0.0f);
            if (!IsBlocked(detour)) return true;
        }

        detour = direction;
        return false;
    }

    /// <summary>
    /// 進む向きへ、水平方向に少しずつ向きを変えるメソッド
    /// </summary>
    private void TurnToward(Vector3 direction)
    {
        direction.y = 0.0f;
        if (direction.sqrMagnitude < 0.0001f) return;

        Quaternion look = Quaternion.LookRotation(direction);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, look, _turnSpeed * Time.deltaTime);
    }

    /// <summary>
    /// 巡回ポイントに着いた(または、進めないまま時間が経った)ら、次のポイントへ向かうメソッド
    /// </summary>
    private void CheckArrivedAtPatrolPoint(Vector3 destination)
    {
        bool isArrived = (destination - transform.position).magnitude <= _arriveDistance;
        if (!isArrived && _blockedTimer < _blockedSkipTime) return;

        _blockedTimer = 0.0f;
        _patrolIndex = (_patrolIndex + 1) % _patrolPoints.Length;
    }

    /// <summary>
    /// 攻撃者の位置が、ドローンの背中側(設定の角度の範囲)かを判定するメソッド
    /// </summary>
    private bool IsBehind(Vector3 attackerPosition)
    {
        Vector3 toAttacker = attackerPosition - transform.position;
        toAttacker.y = 0.0f;
        if (toAttacker.sqrMagnitude < 0.0001f) return true;

        Vector3 back = -transform.forward;
        back.y = 0.0f;
        return Vector3.Angle(back, toAttacker) <= _data.backAngle * 0.5f;
    }

    /// <summary>
    /// 今いる位置から一番近い巡回ポイントの番号を求めるメソッド
    /// </summary>
    private int FindNearestPatrolPoint()
    {
        int nearest = 0;
        float nearestSqr = float.MaxValue;
        for (int i = 0; i < _patrolPoints.Length; i++)
        {
            float sqr = (_patrolPoints[i].position - transform.position).sqrMagnitude;
            if (sqr >= nearestSqr) continue;

            nearest = i;
            nearestSqr = sqr;
        }
        return nearest;
    }

    /// <summary>
    /// 状態を変えるメソッド(ネットワーク接続中はサーバーが全員へ同期する。サーバー、またはオフラインで呼ぶ)
    /// </summary>
    private bool _hasStateSeBaseline;               // 状態のSEの前の状態を覚えたか
    private CSE_SecurityDroneState _stateSeLast;    // 状態のSEの前の状態

    private void SetState(CSE_SecurityDroneState newState)
    {
        if (_currentState == newState) return;

        _currentState = newState;
        if (IsSpawned && IsServer) _state.Value = newState;
        ApplyVisual(newState);
    }

    // 状態が変わった時のSE(巡回・見つけた・追跡)。状態は全員に同期され、サーバーとクライアントの両方から呼ばれるので、
    // 前の状態を覚えて1回だけ、各PCが自分で鳴らす(最初の状態では鳴らさない)
    private void PlayStateSe(CSE_SecurityDroneState current)
    {
        bool hasPrevious = _hasStateSeBaseline;
        bool isChanged = _stateSeLast != current;
        _stateSeLast = current;
        _hasStateSeBaseline = true;

        if (!hasPrevious || !isChanged) return;

        switch (current)
        {
            case CSE_SecurityDroneState.Patrol: if (!_loopPatrolSe) CS_SoundManager.instance?.PlaySe(CSE_SeId.PatrolDronePatrol, transform.position); break;   // ループで鳴らす時は、ここでは鳴らさない
            case CSE_SecurityDroneState.Detected: CS_SoundManager.instance?.PlaySe(CSE_SeId.PatrolDroneSpotted, transform.position); break;
            case CSE_SecurityDroneState.Chase: if (_playChaseSe) CS_SoundManager.instance?.PlaySe(CSE_SeId.PatrolDroneChase, transform.position); break;
        }
    }

    // 状態が変わった時(クライアント)
    private void OnStateChanged(CSE_SecurityDroneState previous, CSE_SecurityDroneState current)
    {
        ApplyVisual(current);
    }

    /// <summary>
    /// 状態に合わせて、目の見た目を変えるメソッド(見つけている間は点滅、スタン中は消える)
    /// </summary>
    private void ApplyVisual(CSE_SecurityDroneState current)
    {
        PlayStateSe(current);

        if (_faceRenderer != null) _faceRenderer.enabled = current != CSE_SecurityDroneState.Stunned;
        if (_faceBlink == null) return;

        // 見つけている間と、制圧モードで攻撃している間(攻撃後の隙は除く)は、目が点滅する
        bool isFlashing = current != CSE_SecurityDroneState.Patrol && current != CSE_SecurityDroneState.Chase
            && current != CSE_SecurityDroneState.Stunned && current != CSE_SecurityDroneState.Recovery;
        if (isFlashing && !_faceBlink.isFlashing) _faceBlink.StartFlash(float.MaxValue);
        else if (!isFlashing) _faceBlink.StopFlash();
    }

    private void OnDrawGizmosSelected()
    {
        // 視野(距離と角度)をSceneビューに表示する
        float distance = _data != null ? _data.viewDistance : 5.0f;
        float halfAngle = (_data != null ? _data.viewAngle : 120.0f) * 0.5f;

        Gizmos.color = new Color(1.0f, 0.8f, 0.2f, 0.9f);
        Gizmos.DrawWireSphere(transform.position, distance);
        Vector3 left = Quaternion.Euler(0.0f, -halfAngle, 0.0f) * transform.forward * distance;
        Vector3 right = Quaternion.Euler(0.0f, halfAngle, 0.0f) * transform.forward * distance;
        Gizmos.DrawLine(transform.position, transform.position + left);
        Gizmos.DrawLine(transform.position, transform.position + right);
    }
}
