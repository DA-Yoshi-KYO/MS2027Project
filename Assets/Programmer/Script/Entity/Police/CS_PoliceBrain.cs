/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-09-24 | 初回作成
 * 2026-11-01 | 攻撃のチャージ中も止まらず標的を追い、攻撃判定を出した後の硬直の間だけ止まるように変更
 * 2026-11-01 | 標的に一定距離以内に近づいたら、周りの割り当て位置ではなく、標的を直接目指すように変更
 * 2026-11-01 | 追跡中は、移動の向きではなく標的の方を向き続けるように変更(切り返されても視界から外れにくくする)
 * 2026-11-01 | 標的が直接目指す距離以内にいる間は、毎フレーム目的地を更新するように変更
 * 2026-11-01 | 巡回時の視界に入ったプレイヤーも、警戒UIの黄色い目の対象にするように変更
 * 2026-11-06 | 見つけた瞬間にスコアへ知らせる(減点する)のをやめ、追跡している間、毎フレームCS_PoliceAlertManagerへ知らせるようにした(時間で減点する)
 * 2026-11-09 | 追跡している・探している・怪しんでいるプレイヤーを、警戒状態の判定用に公開した
 * 2026-11-29 | 追跡中の標的が警察の行けない場所にいる時は、距離を保って遠距離攻撃をするようにした
 * ================================================ */

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 警察1人の行動を判断するクラス
/// 一定間隔で状況を判断し、CS_PoliceMove(移動)とCS_PoliceAttack(攻撃)に指示を出す
/// 判断の優先順位: 標的が見えている(追跡・攻撃) > 駆け付け > 探索 > 巡回・待機(所属先が決める)
/// </summary>
[RequireComponent(typeof(CS_PoliceMove))]
[RequireComponent(typeof(CS_PoliceVision))]
[RequireComponent(typeof(CS_PoliceAttack))]
public class CS_PoliceBrain : MonoBehaviour, IStunnable
{
    private CS_PoliceMove _move = null;
    private CS_PoliceVision _vision = null;
    private CS_PoliceAttack _attack = null;

    // 標的を追いかける時に狙う位置を決めるクラス(出現した時に、ステータスの追いかけ方で作る)
    private CS_PoliceChaseAim _chaser = null;

    // 所属先(巡回するグループ)
    private IPoliceGroup _group = null;

    // 現在の行動状態
    private CSE_PoliceMoveState _state = CSE_PoliceMoveState.Patrol;

    // 追跡中の標的(追跡していなければnull)
    private Transform _currentTarget = null;

    // 標的を最後に見た位置(見失った時に探しに行く場所)
    private Vector3 _lastSeenPosition = Vector3.zero;

    // 追跡している標的のプレイヤー(標的がプレイヤーでなければnull。追跡している間、スコアの減点のために知らせる)
    private CS_PlayerHealth _chasedPlayer = null;

    // 駆け付けの指示を受けているか
    private bool _hasRushRequest = false;

    // 駆け付ける現場の目印(同じ事件へ向かう警察は同じ目印を持ち、現場の周りの別々の位置へ割り当てられる)と、現場の位置
    private object _rushKey = null;
    private Vector3 _rushCenter = Vector3.zero;

    // 探している・怪しんでいる・駆け付けているプレイヤー(警戒UI・警戒状態の判定に使う。分からなければnull。探索中は、直前の相手を残す)
    private CS_PlayerHealth _signalPlayer = null;

    // 駆け付けの元になった信号を出したプレイヤー(警戒UIが「自分への信号か」を判定するのに使う。分からなければnull)
    private CS_PlayerHealth _rushSource = null;

    // 警戒UIへ知らせる状態の元になる、駆け付け・探索中の相手のプレイヤー番号(いなければ-1)
    private int _signalPlayerNumber = -1;

    // 警戒UIへ状態を知らせるクラス(付いていなければ知らせない)
    private CS_PoliceDetectionSource _detection = null;

    // 怪しんで近づいているプレイヤーと、最後に見た位置(巡回時の視界の中にいる間は更新する)
    private Transform _suspect = null;
    private Vector3 _lastSuspectPosition = Vector3.zero;

    // 探索する場所の目印と位置(探索中の警察が、同じ場所の周りの別々の位置へ割り当てられる)
    private object _searchKey = null;
    private Vector3 _searchCenter = Vector3.zero;

    // 待機中に歩き回っているか・歩き回る中心・今の行き先(無ければ立ち止まっている)
    private bool _isWandering = false;
    private Vector3 _wanderCenter = Vector3.zero;
    private Vector3 _wanderTarget = Vector3.zero;
    private bool _hasWanderTarget = false;

    // 次の行き先を選ぶまでの立ち止まる残り時間・今の行き先へ歩き始めてからの時間
    private float _wanderPauseTimer = 0.0f;
    private float _wanderWalkTimer = 0.0f;

    // 歩き回る行き先が、今の位置から歩いて行けるかを調べる際に使い回す経路
    private NavMeshPath _wanderPath = null;

    // 歩き回る行き先を探す回数
    private const int _wanderPickAttempts = 5;

    // 歩き回る時の、今の位置から行き先までの最小の距離(少しは歩くようにする)
    private const float _wanderMinStep = 1.5f;

    // 今加わっている「中心の周りの別々の位置を割り当てる円」と、その目印・種類(加わっていなければnull)
    private CS_PoliceSlotRing _ring = null;
    private object _ringKey = null;
    private int _ringKind = 0;

    // 円の種類(追跡: 標的の周り / 集合: 駆け付け・探索の現場の周り。同じ目印で別の円を分ける)
    private const int _chaseRingKind = 0;
    private const int _gatherRingKind = 1;

    // 割り当てられた位置の近くの歩ける場所(NavMesh)を探す距離
    private const float _slotSampleDistance = 2.5f;

    // 探索を続ける残り時間
    private float _searchTimer = 0.0f;

    // 次に判断するまでの残り時間
    private float _thinkTimer = 0.0f;

    // スタンされている残り時間(0以下ならスタンしていない)
    private float _stunTimer = 0.0f;

    // 異常事態(詰まり・巡回ルートに戻れない)をグループに報告済みか
    private bool _hasReportedAbnormal = false;

    // 初期化処理を行わずに行動するのを防ぐためのフラグ
    private bool _isInitialized = false;

    [Header("＝＝＝ 判断 ＝＝＝")]
    [SerializeField, Min(0.01f)]
    [Tooltip("状況を判断する間隔(秒)")]
    private float _thinkInterval = 0.2f;

    [SerializeField, Min(0f)]
    [Tooltip("見失った場所・駆け付けた現場を探す時間(秒)")]
    private float _searchDuration = 3.0f;

    [Header("＝＝＝ 周りを囲む位置 ＝＝＝")]
    [SerializeField, Min(0f)]
    [Tooltip("標的を追う時に、この距離(m)以内まで近づいたら、周りの割り当て位置ではなく、標的を直接目指す。これより遠い間は、割り当て位置を目指す(全員が一点に集まらないようにするため)")]
    private float _directChaseDistance = 5.0f;

    [SerializeField, Min(0f)]
    [Tooltip("割り当てられた位置にこの距離まで近づいたら、着いたとみなす(位置は警察ごとに別々なので、小さくてよい)")]
    private float _arriveDistance = 1.0f;

    [SerializeField, Min(0.5f)]
    [Tooltip("駆け付けた現場・探す場所の周りを囲む半径(m)。警察の視野距離より遠くにならないよう、視野距離×下の割合を上限にする")]
    private float _gatherRadius = 3.5f;

    [SerializeField, Range(0.1f, 1.0f)]
    [Tooltip("現場を囲む半径の上限を決める、視野距離に対する割合(現場の中心にいるプレイヤーが、視界に入るようにするため)")]
    private float _gatherViewRatio = 0.7f;

    [SerializeField, Range(0.1f, 1.0f)]
    [Tooltip("標的を追う時に囲む半径を決める、攻撃の射程に対する割合(射程の内側に収まるようにする)")]
    private float _chaseRadiusRatio = 0.9f;

    [Header("＝＝＝ 遠距離攻撃の立ち回り ＝＝＝")]
    [SerializeField]
    private CS_PoliceRangedStance _rangedStance = new CS_PoliceRangedStance();

    [Header("＝＝＝ 待機中の歩き回り ＝＝＝")]
    [SerializeField, Min(0.5f)]
    [Tooltip("待機中(標的を見失って探し終えたあと)に、探していた場所を中心として歩き回る範囲の半径(m)")]
    private float _wanderRadius = 4.0f;

    [SerializeField, Min(0f)]
    [Tooltip("行き先に着いてから、次の行き先を選ぶまでに立ち止まる時間の最小(秒)")]
    private float _wanderPauseMin = 1.0f;

    [SerializeField, Min(0f)]
    [Tooltip("行き先に着いてから、次の行き先を選ぶまでに立ち止まる時間の最大(秒)")]
    private float _wanderPauseMax = 3.0f;

    [SerializeField, Min(1f)]
    [Tooltip("1つの行き先へ歩き始めてから、この時間が経っても着かない(詰まった・遠回りしている)時は、行き先を選び直す(秒)")]
    private float _wanderMaxWalkTime = 8.0f;

    // スタンしているか(サーバー、またはオフラインでだけ正しい。見た目はCS_PoliceStunEffectが、全員へ同期して出す)
    public bool isStunned => _stunTimer > 0.0f;

    // 行動している警察の一覧(警戒状態の管理が、プレイヤーの付近にいる警察を探すのに使う。サーバー、またはオフラインだけ)
    private static readonly List<CS_PoliceBrain> _activeBrains = new List<CS_PoliceBrain>();

    // 行動している警察の一覧
    public static IReadOnlyList<CS_PoliceBrain> activeBrains => _activeBrains;

    // 判断・移動をしているか(初期化済みで、消える演出などで止められていない)
    public bool isActing => enabled && _isInitialized;

    // 現在の行動状態
    public CSE_PoliceMoveState state => _state;

    // 今、実際に見つけて追跡しているプレイヤー(追跡していない・標的がプレイヤーでなければnull。警戒状態の「発見中」の判定に使う)
    public CS_PlayerHealth chasedPlayer => _state == CSE_PoliceMoveState.Chase ? _chasedPlayer : null;

    // 遠距離攻撃で向かっている撃つ位置(無ければnull。他の警察が同じ位置を選ばないようにするのに使う)
    public Vector3? rangedSpot => _state == CSE_PoliceMoveState.Chase ? _rangedStance.spot : null;

    // 今、探している・怪しんで近づいている・駆け付けているプレイヤー(いなければnull。警戒状態の「捜索中」の判定に使う)
    public CS_PlayerHealth searchedPlayer => IsSearching(_state) ? (_signalPlayer != null ? _signalPlayer : GetCalledPlayer()) : null;

    // 警戒状態の間だけ出る増援の警察か(警戒状態を支えない。増援が追う→警戒状態が続く→増援が追う、の繰り返しを防ぐため)
    public bool isReinforcement => _group is CS_PoliceInformantGroup informantGroup && informantGroup.followsAlert;

    // 追跡・駆け付け・探索・攻撃のどれもしていない(巡回・待機している)か
    public bool isIdle => (_state == CSE_PoliceMoveState.Patrol || _state == CSE_PoliceMoveState.Wait)
        && !_hasRushRequest && !_attack.isCharging && !_attack.isRecovering;

    private void Awake()
    {
        _move = GetComponent<CS_PoliceMove>();
        _vision = GetComponent<CS_PoliceVision>();
        _attack = GetComponent<CS_PoliceAttack>();
        _detection = GetComponent<CS_PoliceDetectionSource>();
        _wanderPath = new NavMeshPath();

        // 判断と移動はサーバーだけで行う。クライアントでは位置をNetworkTransformの同期に任せる
        if (CS_PoliceSquad.IsNetworkClientOnly())
        {
            GetComponent<NavMeshAgent>().enabled = false;
            enabled = false;
        }
    }

    /// <summary>
    /// 警察の行動に関する初期化メソッド
    /// </summary>
    /// <param name="group">所属先</param>
    /// <param name="speedTable">警察の移動状態に応じた速度を格納した辞書</param>
    /// <param name="status">警察のステータス</param>
    public void Setting(IPoliceGroup group, Dictionary<CSE_PoliceMoveState, float> speedTable, CSO_PoliceStatus status)
    {
        _group = group;
        _move.Setting(speedTable);
        _vision.Setting(status.viewAngle, status.viewDistance, status.viewHeight, status.suspicionViewAngle, status.suspicionViewDistance);
        _attack.Setting(status.attackPower, status.rangedAttackPower);
        _chaser = new CS_PoliceChaseAim(status);

        _state = CSE_PoliceMoveState.Patrol;
        _isInitialized = true;
        if (!_activeBrains.Contains(this)) _activeBrains.Add(this);

        // 全員が同じフレームで判断・経路計算をしないよう、最初の判断のタイミングをずらす
        _thinkTimer = Random.Range(0.0f, _thinkInterval);
    }

    /// <summary>
    /// 事件の現場へ駆け付けるよう指示するメソッド
    /// </summary>
    /// <param name="point">事件の現場(同じ事件へ向かう警察には、同じインスタンスを渡す)</param>
    public void RequestRush(CS_PoliceGatherPoint point)
    {
        _rushKey = point;
        _rushCenter = point.position;
        _rushSource = point.source;
        _hasRushRequest = true;
    }

    /// <summary>
    /// IStunnable実装。パリーの反撃などで、指定した時間の間、移動と攻撃(チャージ中も含む)を止める(サーバー、またはオフラインで呼ばれる)
    /// スタンしている間は判断もしない。終わったら、止まる前の状態から再開する
    /// すでにスタンしている時は、残り時間が長い方にする
    /// </summary>
    /// <param name="duration">動かなくなる時間(秒)</param>
    public void Stun(float duration)
    {
        if (!_isInitialized || !enabled || duration <= 0.0f || CS_PoliceSquad.IsNetworkClientOnly()) return;

        _stunTimer = Mathf.Max(_stunTimer, duration);
        _attack.CancelAttack();
        _move.SetStopped(true);
        CS_NetworkSoundPlayer.instance?.PlaySeForEveryone(CSE_SeId.PoliceParriedStun, transform.position);
    }

    /// <summary>
    /// 判断・移動・攻撃をすべて止めるメソッド(消える演出の間に動かないようにする)
    /// </summary>
    public void StopActing()
    {
        _move.SetStopped(true);
        _attack.enabled = false;
        enabled = false;

        // 消える演出の間は、警戒UIにも出さない
        if (_detection != null) _detection.SetState(CS_PoliceDetectionSource.noPlayer, CS_PoliceDetectionSource.noPlayer);
    }

    private void Update()
    {
        if (!_isInitialized) return;

        // スタンしている間は、その場で止まったまま、何もしない
        if (_stunTimer > 0.0f)
        {
            UpdateStun();
            return;
        }

        // ゲームが始まるまで(オープニングの間)は、その場で止まったまま何もしない(始まると下のSetStoppedで動き出す)
        if (CS_GameStartGate.isHeld)
        {
            _move.SetStopped(true);
            return;
        }

        // 追跡している間は、毎フレーム、追跡されている時間として知らせる(スコアの減点)
        if (_state == CSE_PoliceMoveState.Chase && _chasedPlayer != null) CS_PoliceAlertManager.ReportExposure(_chasedPlayer);

        // 攻撃のチャージ中は、止まらずに標的を追いかけ続ける(攻撃判定は、溜め終わった時の標的の方向へ出る)
        // 攻撃判定を出した後の硬直の間だけ、その場で止まる(判断は続け、硬直が終わったらその時の目的地へ移動を再開する)
        _move.SetStopped(_attack.isRecovering);

        // 標的を追っている間は、移動の向きではなく標的の方を向き続ける(巡回ドローンと同じ。切り返されても、標的が視界から外れにくい)
        bool isFacingTarget = _state == CSE_PoliceMoveState.Chase && _currentTarget != null && !_attack.isRecovering;
        _move.SetFacingTarget(isFacingTarget);
        if (isFacingTarget) _move.TurnTowards(_currentTarget.position);

        // 標的が直接目指す距離以内にいる間は、判断の間隔を待たずに毎フレーム目的地を更新する
        // (切り返された時に、古い目的地へ向かい続けて、標的の方を向いたまま後ろ向きに走らないようにする)
        // (遠距離攻撃で距離を保っている間は、近づかない)
        if (isFacingTarget && !_rangedStance.isActive && IsWithinDirectChase(_currentTarget)) _move.SetDestination(_currentTarget.position, CSE_PoliceMoveState.Chase);

        // 毎フレームではなく一定間隔で判断する(視界判定や経路計算の負荷を抑えるため)
        _thinkTimer -= Time.deltaTime;
        if (_thinkTimer > 0.0f) return;
        _thinkTimer = _thinkInterval;

        Think();
        PublishDetection();
        CheckAbnormal();
    }

    /// <summary>
    /// 今の状態を、警戒UI(自分に気付いている警察の表示)へ知らせるメソッド
    /// ・追跡中: 標的を「追跡中」、また「駆け付け・探索中の相手」としても知らせる
    /// ・駆け付け中: 信号を出したプレイヤーを「駆け付け・探索中の相手」として知らせる
    /// ・怪しんで近づき中(巡回時の視界に入った): 怪しんでいるプレイヤーを「駆け付け・探索中の相手」として知らせる(黄色い目の表示になる)
    /// ・探索中: 直前の相手(追跡していた標的・駆け付けた信号の主)を残す
    /// ・巡回・待機中: どちらも無し
    /// 標的がプレイヤーでない(悪人・ホログラムなど)場合や、信号の主が分からない場合は、相手なし(-1)
    /// </summary>
    private void PublishDetection()
    {
        if (_detection == null) return;

        int foundNumber = CS_PoliceDetectionSource.noPlayer;
        switch (_state)
        {
            case CSE_PoliceMoveState.Chase:
                foundNumber = GetPlayerNumber(_currentTarget);
                _signalPlayerNumber = foundNumber;
                _signalPlayer = _chasedPlayer;
                break;
            case CSE_PoliceMoveState.Rush:
                _signalPlayerNumber = GetPlayerNumber(_rushSource);
                _signalPlayer = _rushSource;
                break;
            case CSE_PoliceMoveState.Suspect:
                _signalPlayerNumber = GetPlayerNumber(_suspect);
                _signalPlayer = _suspect != null ? _suspect.GetComponentInParent<CS_PlayerHealth>() : null;
                break;
            case CSE_PoliceMoveState.Search:
                break;
            default:
                _signalPlayerNumber = CS_PoliceDetectionSource.noPlayer;
                _signalPlayer = null;
                break;
        }

        _detection.SetState(foundNumber, _signalPlayerNumber);
    }

    /// <summary>
    /// 内通フォンで呼ばれて、標的の現在地へ向かっている(駆け付け中の)時の、標的のプレイヤーを取得するメソッド(そうでなければnull)
    /// </summary>
    private CS_PlayerHealth GetCalledPlayer()
    {
        return _state == CSE_PoliceMoveState.Rush && _group is CS_PoliceInformantGroup informantGroup && !informantGroup.followsAlert
            ? informantGroup.targetPlayer : null;
    }

    /// <summary>
    /// 探している・怪しんで近づいている・駆け付けている状態か(追跡は含まない)を判定するメソッド
    /// </summary>
    private static bool IsSearching(CSE_PoliceMoveState state)
    {
        return state == CSE_PoliceMoveState.Search || state == CSE_PoliceMoveState.Suspect || state == CSE_PoliceMoveState.Rush;
    }

    /// <summary>
    /// 標的のプレイヤー番号を取得するメソッド
    /// </summary>
    /// <param name="target">標的(プレイヤーのオブジェクトか、その一部)</param>
    /// <returns>プレイヤー番号(プレイヤーでなければ-1)</returns>
    private static int GetPlayerNumber(Component target)
    {
        if (target == null) return CS_PoliceDetectionSource.noPlayer;

        CS_Player player = target.GetComponentInParent<CS_Player>();
        return player != null ? player.playerNumber : CS_PoliceDetectionSource.noPlayer;
    }

    /// <summary>
    /// スタンの残り時間を進めるメソッド(終わったら、移動を再開し、すぐ判断し直す)
    /// </summary>
    private void UpdateStun()
    {
        _stunTimer -= Time.deltaTime;
        if (_stunTimer > 0.0f) return;

        _stunTimer = 0.0f;
        _move.SetStopped(false);
        _thinkTimer = 0.0f;
    }

    /// <summary>
    /// 状況を判断し、優先順位の高い行動を1つ選んで実行するメソッド
    /// </summary>
    private void Think()
    {
        // 1. 標的が見えていれば、他の指示に関係なく追跡・攻撃する
        Transform target = FindTarget();
        if (target != null)
        {
            Chase(target);
            return;
        }

        // 追っていた標的を見失った場合は、最後に見た場所を探しに行く
        if (_currentTarget != null)
        {
            Transform lostTarget = _currentTarget;
            _currentTarget = null;
            StartSearch(lostTarget, _lastSeenPosition);
        }

        // 2. 駆け付けの指示があれば現場へ向かう
        if (_hasRushRequest)
        {
            Rush();
            return;
        }

        // 3. 巡回時の視界(判定の大きい視界)にプレイヤーがいれば、怪しんで近づく(見つけたことにはならない。近づいて発見視界に入れば、追跡になる)
        Transform suspect = _vision.FindSuspect();
        if (suspect != null)
        {
            Approach(suspect);
            return;
        }

        // 怪しいプレイヤーを見失った場合は、最後に見た場所を探す
        if (_state == CSE_PoliceMoveState.Suspect) StartSearch(_suspect, _lastSuspectPosition);

        // 4. 探索中なら探索を続ける
        if (_state == CSE_PoliceMoveState.Search)
        {
            UpdateSearch();
            return;
        }

        // 5. どれでもなければ、所属先に合わせて巡回・待機する
        MoveIdle();
    }

    /// <summary>
    /// 自分の視界と仲間の情報から、追うべき標的を探すメソッド
    /// </summary>
    /// <returns>追うべき標的(いなければnull)</returns>
    private Transform FindTarget()
    {
        Transform ownTarget = _vision.FindTarget(_currentTarget, out int ownPriority);
        if (ownTarget != null)
        {
            _group.ReportTarget(ownTarget, ownPriority);
            ReportAlert(ownTarget);
        }

        // 自分には見えていなくても、仲間が見つけた標的の方が優先度が高ければそちらを追う
        Transform sharedTarget = _group.GetSharedTarget(out int sharedPriority);
        if (sharedTarget != null && sharedPriority > ownPriority) return sharedTarget;

        return ownTarget != null ? ownTarget : sharedTarget;
    }

    /// <summary>
    /// 標的を追跡し、攻撃範囲内なら攻撃のチャージを始めるメソッド
    /// </summary>
    /// <param name="target">追跡する標的</param>
    private void Chase(Transform target)
    {
        // 追う標的が変わった時に、標的のプレイヤーを覚える(追跡している間、毎フレーム知らせるため。プレイヤーでなければnull)
        if (target != _currentTarget) _chasedPlayer = target.GetComponentInParent<CS_PlayerHealth>();

        // 追跡に入った瞬間(発見した時)のSE。追跡の間は毎フレーム呼ばれるので、前の状態が追跡でない時だけ鳴らす
        if (_state != CSE_PoliceMoveState.Chase)
        {
            CS_NetworkSoundPlayer.instance?.PlaySeForEveryone(CSE_SeId.PoliceSpotted, transform.position);
            _rangedStance.Reset();
        }

        _state = CSE_PoliceMoveState.Chase;
        _currentTarget = target;
        _lastSeenPosition = target.position;

        // 標的を見つけた時点で、駆け付けの指示は済んだものとする
        _hasRushRequest = false;
        _isWandering = false;

        // 標的のプレイヤーが、SAポイントの上など警察の行けない場所にいる間は、距離を保って遠距離攻撃をする
        if (_chasedPlayer != null && _rangedStance.UpdateStance(transform.position, target, _attack.attackRange))
        {
            ChaseAtRange(target);
            return;
        }

        // 全員が標的の一点に押し合わないよう、標的を囲む位置(攻撃の射程の内側)を目指す
        // 囲む中心は追いかけ方で決まる(追尾: 標的の位置 / 先回り: 標的の動く先)
        // ただし、標的に一定距離以内まで近づいたら、割り当て位置ではなく標的を直接目指す(標的が動いても、まっすぐ追う)
        float chaseRadius = _attack.attackRange * _chaseRadiusRatio;
        Vector3 aim = _chaser.GetAimPosition(target, transform.position, _move.GetStateSpeed(CSE_PoliceMoveState.Chase));
        Vector3 destination = IsWithinDirectChase(target) ? target.position : GetSlotDestination(target, _chaseRingKind, aim, chaseRadius);
        _move.SetDestination(destination, CSE_PoliceMoveState.Chase);
        _attack.TryStartCharge(target);
    }

    /// <summary>
    /// 行けない場所にいる標的から距離を保ち、撃てる位置にいれば遠距離攻撃のチャージを始めるメソッド
    /// </summary>
    /// <param name="target">追跡する標的</param>
    private void ChaseAtRange(Transform target)
    {
        // 標的の周りを囲む位置の割り当てからは外れる(行ける仲間が、その位置を使えるようにする)
        LeaveRing();

        // 距離を取ると普段の視界から外れることがあるので、目で追い続ける
        _vision.KeepTracking(target);

        _move.SetDestination(_rangedStance.GetDestination(this, _attack, out bool canShoot), CSE_PoliceMoveState.Chase);
        if (canShoot) _attack.TryStartRangedCharge(target);
    }

    /// <summary>
    /// 標的が、直接目指す距離以内にいるかを判定するメソッド(高さの差は無視し、水平方向の距離で判定する)
    /// </summary>
    /// <param name="target">追っている標的</param>
    /// <returns>直接目指す距離以内ならtrue</returns>
    private bool IsWithinDirectChase(Transform target)
    {
        Vector3 offset = target.position - transform.position;
        offset.y = 0.0f;
        return offset.sqrMagnitude <= _directChaseDistance * _directChaseDistance;
    }

    /// <summary>
    /// 自分の目で見つけた標的がプレイヤーなら、警戒状態の管理へ知らせるメソッド(警戒状態になる・解除までの時間が数え直される)
    /// </summary>
    /// <param name="target">自分の視界に映っている標的</param>
    private void ReportAlert(Transform target)
    {
        CS_PlayerHealth player = target.GetComponentInParent<CS_PlayerHealth>();
        if (player != null) CS_PoliceAlertManager.Report(player, target.position, transform.position);
    }

    /// <summary>
    /// 巡回時の視界にいるプレイヤーへ、怪しんで近づくメソッド
    /// プレイヤーの周りの自分の位置(視野距離の範囲内)を目指すので、近づけば発見視界に入って、追跡になる
    /// </summary>
    /// <param name="suspect">怪しいプレイヤー</param>
    private void Approach(Transform suspect)
    {
        _state = CSE_PoliceMoveState.Suspect;
        _suspect = suspect;
        _lastSuspectPosition = suspect.position;
        _isWandering = false;

        _move.SetDestination(GetGatherDestination(suspect, suspect.position), CSE_PoliceMoveState.Suspect);
    }

    /// <summary>
    /// 事件の現場へ向かい、着いたら現場を探索するメソッド
    /// </summary>
    private void Rush()
    {
        _state = CSE_PoliceMoveState.Rush;
        _isWandering = false;

        // 現場の一点ではなく、現場の周りの自分の位置を目指す(着いても、全員が中心に押し合わない)
        _move.SetDestination(GetGatherDestination(_rushKey, _rushCenter), CSE_PoliceMoveState.Rush);

        if (!_move.IsNearDestination(_arriveDistance)) return;

        _hasRushRequest = false;
        StartSearch(_rushKey, _rushCenter);
    }

    /// <summary>
    /// 指定した場所の探索を始めるメソッド
    /// </summary>
    /// <param name="key">探索する場所の目印(同じ場所を探す警察は同じ目印を持ち、場所の周りの別々の位置へ割り当てられる)</param>
    /// <param name="center">探索する場所</param>
    private void StartSearch(object key, Vector3 center)
    {
        _state = CSE_PoliceMoveState.Search;
        _isWandering = false;
        _searchTimer = _searchDuration;
        _searchKey = key;
        _searchCenter = center;
        _move.SetDestination(GetGatherDestination(_searchKey, _searchCenter), CSE_PoliceMoveState.Search);
    }

    /// <summary>
    /// 探索場所に着いてから一定時間経ったら、巡回・待機に戻るメソッド
    /// </summary>
    private void UpdateSearch()
    {
        // 割り当てられた位置が変わることがあるので、毎回求め直す(変わらなければ経路の再計算はされない)
        _move.SetDestination(GetGatherDestination(_searchKey, _searchCenter), CSE_PoliceMoveState.Search);

        if (!_move.IsNearDestination(_arriveDistance)) return;

        _searchTimer -= _thinkInterval;
        if (_searchTimer > 0.0f) return;

        MoveIdle();
    }

    /// <summary>
    /// 所属先に合わせて巡回・待機するメソッド(巡回するグループなら巡回ルート、増援なら探していた場所の付近を歩き回る)
    /// </summary>
    private void MoveIdle()
    {
        _state = _group.MoveIdle(this, _move);

        // 巡回に戻る時は、現場・標的の周りの割り当てから外れる(待機の時は、割り当てられた位置のまま残る)
        if (_state == CSE_PoliceMoveState.Patrol)
        {
            LeaveRing();
            _isWandering = false;
            return;
        }

        if (_state == CSE_PoliceMoveState.Wait) UpdateWander();
    }

    /// <summary>
    /// 待機中に、探していた場所の付近を少し歩き回るメソッド
    /// 行き先に着いたら少し立ち止まり、また付近の別の行き先へ歩く(立ち止まったままにならないようにする)
    /// </summary>
    private void UpdateWander()
    {
        // 待機に入った最初に、歩き回る中心を決める(探していた場所。無ければ今の位置)
        if (!_isWandering)
        {
            _isWandering = true;
            _wanderCenter = _searchKey != null ? _searchCenter : transform.position;
            _hasWanderTarget = false;
            _wanderPauseTimer = 0.0f;
        }

        // 行き先へ歩いている間
        if (_hasWanderTarget)
        {
            _wanderWalkTimer += _thinkInterval;
            _move.SetDestination(_wanderTarget, CSE_PoliceMoveState.Wait);

            // 着いたか、なかなか着けない時は、少し立ち止まって次の行き先を選ぶ
            if (!_move.IsNearDestination(_arriveDistance) && _wanderWalkTimer < _wanderMaxWalkTime) return;

            _hasWanderTarget = false;
            _wanderPauseTimer = Random.Range(_wanderPauseMin, Mathf.Max(_wanderPauseMin, _wanderPauseMax));
            return;
        }

        // 立ち止まっている間
        _wanderPauseTimer -= _thinkInterval;
        if (_wanderPauseTimer > 0.0f) return;

        // 次の行き先を選んで歩き出す(選べなければ、もう少し立ち止まってからやり直す)
        if (!TryPickWanderPoint(out Vector3 point))
        {
            _wanderPauseTimer = _wanderPauseMin;
            return;
        }

        _wanderTarget = point;
        _hasWanderTarget = true;
        _wanderWalkTimer = 0.0f;
        _move.SetDestination(point, CSE_PoliceMoveState.Wait);
    }

    /// <summary>
    /// 歩き回る範囲の中から、歩いて行ける次の行き先をランダムに選ぶメソッド
    /// </summary>
    /// <param name="point">選んだ行き先</param>
    /// <returns>選べたらtrue</returns>
    private bool TryPickWanderPoint(out Vector3 point)
    {
        point = transform.position;

        // 経路の計算は、足元のNavMesh上の位置から行う(警察の位置は、NavMeshから少し浮いているため)
        if (!NavMesh.SamplePosition(transform.position, out NavMeshHit startHit, _slotSampleDistance, NavMesh.AllAreas)) return false;

        for (int i = 0; i < _wanderPickAttempts; i++)
        {
            Vector2 offset = Random.insideUnitCircle * _wanderRadius;
            Vector3 candidate = _wanderCenter + new Vector3(offset.x, 0.0f, offset.y);
            if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, _slotSampleDistance, NavMesh.AllAreas)) continue;

            // 少しは歩くよう、今の位置に近すぎる行き先は選ばない
            Vector3 step = hit.position - startHit.position;
            step.y = 0.0f;
            if (step.sqrMagnitude < _wanderMinStep * _wanderMinStep) continue;

            // 壁の向こうなど、歩いて行けない行き先は選ばない(詰まりと判定されないようにする)
            if (!NavMesh.CalculatePath(startHit.position, hit.position, NavMesh.AllAreas, _wanderPath)) continue;
            if (_wanderPath.status != NavMeshPathStatus.PathComplete) continue;

            point = hit.position;
            return true;
        }

        return false;
    }

    /// <summary>
    /// 駆け付け・探索で目指す、現場の周りの自分の位置を求めるメソッド
    /// </summary>
    /// <param name="key">現場の目印</param>
    /// <param name="center">現場の位置</param>
    /// <returns>目指す位置</returns>
    private Vector3 GetGatherDestination(object key, Vector3 center)
    {
        // 視野距離より遠くで止まると、現場の中心にいるプレイヤーが視界に入らないので、半径を視野距離の範囲に収める
        float radius = Mathf.Max(0.8f, Mathf.Min(_gatherRadius, _vision.viewDistance * _gatherViewRatio));
        return GetSlotDestination(key, _gatherRingKind, center, radius);
    }

    /// <summary>
    /// 中心の周りの、自分に割り当てられた位置(NavMesh上)を求めるメソッド
    /// 位置が歩ける場所(NavMesh)に無い時は、中心を目指す
    /// </summary>
    /// <param name="key">中心の目印</param>
    /// <param name="kind">円の種類</param>
    /// <param name="center">中心の位置</param>
    /// <param name="radius">中心から離れる距離</param>
    /// <returns>目指す位置</returns>
    private Vector3 GetSlotDestination(object key, int kind, Vector3 center, float radius)
    {
        // 別の中心の円に加わっていたら、そちらへ移る
        if (_ring == null || _ringKey != key || _ringKind != kind)
        {
            LeaveRing();
            _ring = CS_PoliceSlotRegistry.Join(key, kind, this);
            _ringKey = key;
            _ringKind = kind;
        }

        Vector3 slotPosition = _ring.GetPosition(this, center, radius, radius);
        if (NavMesh.SamplePosition(slotPosition, out NavMeshHit hit, _slotSampleDistance, NavMesh.AllAreas)) return hit.position;

        return center;
    }

    /// <summary>
    /// 中心の周りの位置の割り当てから外れるメソッド
    /// </summary>
    private void LeaveRing()
    {
        if (_ring == null) return;

        CS_PoliceSlotRegistry.Leave(_ringKey, _ringKind, this);
        _ring = null;
        _ringKey = null;
    }

    private void OnDestroy()
    {
        _activeBrains.Remove(this);
        LeaveRing();
    }

    /// <summary>
    /// 異常事態(詰まり・巡回ルートに戻れない)を検知したら、所属先に再スポーンを依頼するメソッド
    /// </summary>
    private void CheckAbnormal()
    {
        if (_hasReportedAbnormal) return;

        // 巡回ルートにたどり着けるかは、ルートを直接目指す先頭の警察だけが判定する
        // (後ろの警察の目的地は隊列の位置なので、たどり着けなくても異常ではない)
        bool cannotReturnToRoute = _state == CSE_PoliceMoveState.Patrol && _group.IsLeader(this) && _move.isPathUnreachable;
        if (!_move.isStuck && !cannotReturnToRoute) return;

        _hasReportedAbnormal = true;
        _group.RequestRespawn(this);
    }
}
