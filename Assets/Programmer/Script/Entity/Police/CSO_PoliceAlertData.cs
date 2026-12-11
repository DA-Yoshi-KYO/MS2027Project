/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-10-21 | 初回作成
 * 2026-11-01 | 増援(警戒状態の間、プレイヤーの近くに出る警察)の設定を追加
 * 2026-11-06 | 増援を、見つけた警察と挟む形の位置に、遠くから出すようにした(距離を伸ばし、並べる角度の間隔を追加)
 * 2026-11-06 | 追跡・目撃・照射されている時間による減点の設定(間隔・点数)と、レーザーに当たった時の減点を追加
 * 2026-11-09 | レーザー・ライトに触れた時に発見中にする秒数と、増援を出す間隔を追加
 * 2026-11-28 | 悪人グループとプレイヤーの戦闘に駆け付ける警察の設定を追加(Issue #569)
 * 2026-12-07 | プレイヤーの行く先(道案内の点線)の道路に、ちょうど着く頃に警察を巡回させる設定を追加
 * 2026-12-07 | 行く先の巡回を「道路に出る所を、出る頃に警察が通りかかる」に変え、確かめる用のログの設定を追加
 * 2026-12-07 | 行く先の巡回の警察が、道路に出る所の前で立ち止まる時間の設定を追加
 * 2026-12-07 | 道路の出口の巡回を出すきっかけ(悪人を倒した後 / 行く先)と、悪人を倒した後に今いる場所の出口すべてへ出す設定を追加
 * 2026-12-11 | 戦闘の駆け付けと出口の巡回を、まとめて来させるかを決める抽選(区画ごとに、何回に1回来るか)の設定を追加
 * ================================================ */

using UnityEngine;

/// <summary>
/// 警戒状態(プレイヤーが警察陣営に見つかった状態)のうち、警察側の設定を管理するScriptableObject
/// 警戒状態が続く時間は、プレイヤー側のCS_PlayerAlertで設定する
/// 警戒状態になったプレイヤーの近くに出る増援の設定も持つ
/// </summary>
[CreateAssetMenu(menuName = "Police/Alert Data")]
public class CSO_PoliceAlertData : ScriptableObject
{
    [SerializeField, Min(0f)]
    [Tooltip("付近の範囲(m)。プレイヤーが見つかった場所からこの距離以内にいる警察が、その場所へ向かう")]
    private float _alertRadius = 30.0f;
    public float alertRadius => _alertRadius;

    [Header("＝＝＝ 防犯装置に触れた時 ＝＝＝")]
    [SerializeField, Min(0f)]
    [Tooltip("防犯レーザー・ストリートライトに触れた時に、警戒状態を「発見中」にしておく時間(秒)。これらは瞬間の出来事で、追いかける警察の状態が無いため。0なら、警察の状態だけで決める")]
    private float _touchAlertDuration = 2.0f;
    public float touchAlertDuration => _touchAlertDuration;

    [Header("＝＝＝ 見られている時間の減点(警察に追跡される・ドローンに見られる・ライトに照らされる) ＝＝＝")]
    [SerializeField, Min(0.1f)]
    [Tooltip("警察に追跡されている間・ドローンに見られている間・ライトに照らされている間、この秒数ごとに減点する(秒)。それらが途切れたら、数えた時間は捨てる")]
    private float _exposurePenaltyInterval = 1.0f;
    public float exposurePenaltyInterval => _exposurePenaltyInterval;

    [SerializeField, Min(0)]
    [Tooltip("上の秒数ごとに減る点数。0なら減点しない")]
    private int _exposurePenaltyPoint = 1;
    public int exposurePenaltyPoint => _exposurePenaltyPoint;

    [Header("＝＝＝ レーザーに当たった時の減点 ＝＝＝")]
    [SerializeField, Min(0)]
    [Tooltip("防犯レーザーに当たった時に減る点数(当たるたびに1回)。0なら減点しない")]
    private int _laserPenaltyPoint = 1;
    public int laserPenaltyPoint => _laserPenaltyPoint;

    [Header("＝＝＝ 増援(警戒状態の間、プレイヤーの近くに出る警察) ＝＝＝")]
    [SerializeField]
    [Tooltip("増援の警察のプレハブ(CS_PoliceBrainが付いたもの)。未設定なら、増援は出ない")]
    private CS_PoliceBrain _reinforcePolice = null;
    public CS_PoliceBrain reinforcePolice => _reinforcePolice;

    [SerializeField]
    [Tooltip("増援の警察のステータス(速度・視野・攻撃力)")]
    private CSO_PoliceStatus _reinforceStatus = null;
    public CSO_PoliceStatus reinforceStatus => _reinforceStatus;

    [SerializeField]
    [Tooltip("速度倍率の基準にするプレイヤーのステータス(moveSpeedを基準速度にする)")]
    private CSO_PlayerStats _playerBaseStats = null;
    public CSO_PlayerStats playerBaseStats => _playerBaseStats;

    [SerializeField, Min(0)]
    [Tooltip("プレイヤーが警戒状態になった時に出る、増援の人数。0なら出ない")]
    private int _reinforceCount = 2;
    public int reinforceCount => _reinforceCount;

    [SerializeField, Min(0f)]
    [Tooltip("増援が出る位置の、プレイヤーからの距離(m)。この距離の外縁に出す")]
    private float _reinforceDistance = 25.0f;
    public float reinforceDistance => _reinforceDistance;

    [SerializeField, Min(0f)]
    [Tooltip("同じプレイヤーに増援を出す間隔(秒)。警戒状態が短く切れて、見つかるたびに増援が出続けないようにする。この間は、警戒状態になっても増援を出さない")]
    private float _reinforceCooldown = 20.0f;
    public float reinforceCooldown => _reinforceCooldown;

    [SerializeField, Range(0f, 180f)]
    [Tooltip("増援を並べる角度の間隔(度)。増援は、プレイヤーから見て、見つけた警察の反対側(挟む形)に出る。複数いる時は、反対側の向きを中心に、この間隔で左右に並べる")]
    private float _reinforceSpreadAngle = 30.0f;
    public float reinforceSpreadAngle => _reinforceSpreadAngle;

    [Header("＝＝＝ 戦闘の駆け付け(悪人グループとプレイヤーの戦闘が始まったら、遠くに警察を出して向かわせる) ＝＝＝")]
    [SerializeField]
    [Tooltip("戦闘が始まったら警察を出すか(要テストの機能。オフで無効)。出す警察のプレハブ・ステータス・基準ステータスは、増援と同じものを使う")]
    private bool _useBattlePolice = true;

    [SerializeField, Min(0)]
    [Tooltip("1回の戦闘で出す警察の人数(同じ悪人グループの戦闘では、1回だけ出す)")]
    private int _battlePoliceCount = 2;
    public int battlePoliceCount => _battlePoliceCount;

    [SerializeField, Min(0f)]
    [Tooltip("戦闘が始まってから、この時間(秒)が経ったら、警察を出す(途中で戦闘が終わっても出る。0なら、すぐに出す)")]
    private float _battleSpawnDelay = 5.0f;
    public float battleSpawnDelay => _battleSpawnDelay;

    [SerializeField, Min(1f)]
    [Tooltip("戦闘の場所から、この距離(m)だけ離れた、どのプレイヤーからも見えない場所に出す(見つからなければ、1.5倍の距離まで広げて探す)")]
    private float _battleSpawnDistance = 60.0f;
    public float battleSpawnDistance => _battleSpawnDistance;

    [SerializeField, Min(5f)]
    [Tooltip("プレイヤーからこの距離(m)以内の悪人を、戦闘が始まるかの見張りの対象にする。プレイヤーの攻撃が届く距離より大きくする")]
    private float _battleWatchRadius = 40.0f;
    public float battleWatchRadius => _battleWatchRadius;

    // 戦闘の駆け付けの警察を出せるだけの設定が揃っているか
    public bool hasBattlePolice => _useBattlePolice && _battlePoliceCount > 0 && _reinforcePolice != null && _reinforceStatus != null && _playerBaseStats != null;

    /// <summary>
    /// 駆け付けの抽選の、区画ごとの設定(何回に1回来るか)
    /// </summary>
    [System.Serializable]
    public struct DispatchChance
    {
        [Tooltip("区画(Downtown: 生活区域 / Energy: エネルギー区域 / Infrastructure: インフラ区域)")]
        public CSE_CrimeAreaType area;

        [Min(0)]
        [Tooltip("何回に1回来るか(3なら、1回目1/3・2回目1/2・3回目は必ず来る。来たら、また1回目から。1なら、毎回来る。0なら、来ない)")]
        public int oneIn;
    }

    [Header("＝＝＝ 駆け付けの抽選(戦闘の駆け付けと、倒した後の出口の巡回を、まとめて来させるか決める) ＝＝＝")]
    [SerializeField]
    [Tooltip("抽選をするか(オフなら、毎回来る)。抽選は悪人グループごとに1回(戦闘が始まった時。始まりを見つけずに倒した時は、倒した時)で、戦闘の駆け付けと出口の巡回は、両方来るか、どちらも来ないかになる")]
    private bool _useDispatchLottery = true;

    [SerializeField]
    [Tooltip("区画ごとの、何回に1回来るか。外れるたびに確率が上がり、決めた回数目には必ず来る(外れた回数は、区画ごとに数える)")]
    private DispatchChance[] _dispatchChances =
    {
        new DispatchChance { area = CSE_CrimeAreaType.Downtown, oneIn = 3 },
        new DispatchChance { area = CSE_CrimeAreaType.Energy, oneIn = 3 },
        new DispatchChance { area = CSE_CrimeAreaType.Infrastructure, oneIn = 3 },
    };

    [SerializeField, Min(0)]
    [Tooltip("区画が分からない場所(区画分けが無い・上の一覧に無い区画)での、何回に1回来るか(0なら、来ない)")]
    private int _dispatchOneInDefault = 3;

    [SerializeField]
    [Tooltip("確かめる用: 抽選の結果(区画・何回目・確率・来るか)をログに出す")]
    private bool _dispatchLotteryLog = false;

    public bool useDispatchLottery => _useDispatchLottery;
    public bool dispatchLotteryLog => _dispatchLotteryLog;

    /// <summary>
    /// 区画の、何回に1回来るかを返すメソッド(区画が無い・一覧に無ければ、区画が分からない時の値。0なら、来ない)
    /// </summary>
    public int GetDispatchOneIn(CS_CrimeArea area)
    {
        if (area != null && _dispatchChances != null)
        {
            foreach (DispatchChance chance in _dispatchChances)
            {
                if (chance.area == area.areaType) return Mathf.Max(0, chance.oneIn);
            }
        }
        return Mathf.Max(0, _dispatchOneInDefault);
    }

    [Header("＝＝＝ 道路の出口の巡回(裏路地などから道路に出る所に警察が来て、少し立ち止まって見回し、道路に沿って去る) ＝＝＝")]
    [SerializeField]
    [Tooltip("道路の出口に、警察を巡回させるか(オフで無効)。出す警察のプレハブ・ステータス・基準ステータスは、増援と同じものを使う")]
    private bool _useRoutePatrol = true;

    [SerializeField]
    [Tooltip("確かめる用: 警察を出した時と、出さなかった理由(変わった時だけ)をログに出し、出した時はSceneビューに線を引く"
        + "(黄の縦線: 警察を出した出口 / 灰の縦線: 出せなかった出口 / 赤: 出した場所→出口 / 青: 歩いて行く先まで / 白: 調べた行く先(行く先の時))。出した警察の頭の上には、ピンクの玉を付ける")]
    private bool _routePatrolDebug = false;
    public bool routePatrolDebug => _routePatrolDebug;

    /// <summary>
    /// 道路の出口の巡回を出すきっかけ
    /// </summary>
    public enum RoutePatrolTrigger
    {
        VillainDefeated,   // 悪人(グループ)を倒した後に、プレイヤーが今いる場所の出口すべてへ出す(CS_PoliceExitPatrol)
        RouteAhead,        // 道案内の点線の先の出口へ、プレイヤーが出る頃に着くように出す(CS_PoliceRoutePatrol)
    }

    [SerializeField]
    [Tooltip("警察を出すきっかけ。VillainDefeated: 悪人グループを全員倒した後に、プレイヤーが今いる場所の出口すべてへ出す / RouteAhead: 道案内の点線の先の出口へ、プレイヤーが出る頃に着くように出す")]
    private RoutePatrolTrigger _routePatrolTrigger = RoutePatrolTrigger.VillainDefeated;
    public RoutePatrolTrigger routePatrolTrigger => _routePatrolTrigger;

    [SerializeField, Min(0f)]
    [Tooltip("同じプレイヤーには、この時間(秒)をあけないと、次の警察を出さない")]
    private float _routePatrolCooldown = 20.0f;
    public float routePatrolCooldown => _routePatrolCooldown;

    [SerializeField, Min(0f)]
    [Tooltip("警察が、出口の前に着いてから、立ち止まって見回す時間(秒)。見回す向きは、道路の先 → 道路の向こう側 → 来た方の順(出口の中(路地裏)の方は見ない)")]
    private float _routePatrolWaitDuration = 3.0f;
    public float routePatrolWaitDuration => _routePatrolWaitDuration;

    [SerializeField, Min(0f)]
    [Tooltip("立ち止まり終えた後、道路に沿って歩き続ける距離(m)。歩き終えたら、消える演出のあとに消える(見つけた時は、いつもの警察と同じく追う)")]
    private float _routePatrolPassDistance = 20.0f;
    public float routePatrolPassDistance => _routePatrolPassDistance;

    [SerializeField, Min(0f)]
    [Tooltip("出口のこの距離(m)以内に、もう警察がいる時は出さない")]
    private float _routePatrolPoliceNearby = 15.0f;
    public float routePatrolPoliceNearby => _routePatrolPoliceNearby;

    [SerializeField, Min(0.1f)]
    [Tooltip("警察が出口に着く時刻が、狙った時刻からこの秒数以内にずれる場所にだけ出す")]
    private float _routePatrolTimingTolerance = 1.5f;
    public float routePatrolTimingTolerance => _routePatrolTimingTolerance;

    [SerializeField]
    [Tooltip("道路とみなす床の当たり判定の名前(前方一致)。これ以外の床(裏路地・広場のBG_Areaや屋上など)から、これらの床に変わる所を「道路に出る所」とする")]
    private string[] _routePatrolRoadNames = { "BG_Road", "BG_Sidewalk", "Highway_Roaf", "Road" };
    public string[] routePatrolRoadNames => _routePatrolRoadNames;

    // 道路の出口の巡回の警察を出せるだけの設定が揃っているか
    public bool hasRoutePatrol => _useRoutePatrol && _reinforcePolice != null && _reinforceStatus != null && _playerBaseStats != null;

    [Header("＝＝＝ 道路の出口の巡回: 悪人を倒した後(きっかけがVillainDefeatedの時) ＝＝＝")]
    [SerializeField, Min(0)]
    [Tooltip("出口1つに出す警察の人数(並んで同じ道を歩く)")]
    private int _exitPatrolCountPerExit = 1;
    public int exitPatrolCountPerExit => _exitPatrolCountPerExit;

    [SerializeField, Min(1)]
    [Tooltip("警察を出す出口の数の上限(プレイヤーに近い出口から出す)")]
    private int _exitPatrolMaxExits = 6;
    public int exitPatrolMaxExits => _exitPatrolMaxExits;

    [SerializeField, Min(5f)]
    [Tooltip("プレイヤーが今いる場所(道路でない床の、歩いてつながっている所)の出口を、この距離(m。水平)以内で探す")]
    private float _exitPatrolSearchRadius = 40.0f;
    public float exitPatrolSearchRadius => _exitPatrolSearchRadius;

    [SerializeField, Min(0.5f)]
    [Tooltip("悪人グループを倒してから、警察が出口の前に着くまでの時間(秒)。警察は、この時間ちょうどで歩いて来られる、見えない場所に出る")]
    private float _exitPatrolArriveTime = 4.0f;
    public float exitPatrolArriveTime => _exitPatrolArriveTime;

    [SerializeField, Min(1f)]
    [Tooltip("倒された悪人からこの距離(m)以内にいる、一番近いプレイヤーを、倒したプレイヤーとみなす")]
    private float _exitPatrolPlayerDistance = 20.0f;
    public float exitPatrolPlayerDistance => _exitPatrolPlayerDistance;

    [Header("＝＝＝ 道路の出口の巡回: 行く先(きっかけがRouteAheadの時) ＝＝＝")]
    [SerializeField, Min(0)]
    [Tooltip("1回に出す警察の人数(並んで同じ道を歩く)")]
    private int _routePatrolCount = 2;
    public int routePatrolCount => _routePatrolCount;

    [SerializeField, Min(1f)]
    [Tooltip("プレイヤーから、道に沿ってこの距離(m)より先の、道路に出る所を選ぶ(近すぎると、警察が間に合わない)")]
    private float _routePatrolMinAhead = 15.0f;
    public float routePatrolMinAhead => _routePatrolMinAhead;

    [SerializeField, Min(5f)]
    [Tooltip("プレイヤーから、道に沿ってこの距離(m)までの、道路に出る所を選ぶ。点線は前方30mまでなので、その先は、行き先の悪人までの歩く道で補う")]
    private float _routePatrolLookAhead = 60.0f;
    public float routePatrolLookAhead => Mathf.Max(_routePatrolLookAhead, _routePatrolMinAhead);

    [SerializeField]
    [Tooltip("警察が、プレイヤーより何秒早く、道路に出る所の前に着くようにするか(大きいほど、出る前に警察が見えて、待つ・隠れる余裕ができる)")]
    private float _routePatrolArriveEarly = 1.5f;
    public float routePatrolArriveEarly => _routePatrolArriveEarly;

    [SerializeField, Min(0f)]
    [Tooltip("プレイヤーがこの速さ(m/秒。水平)より遅い時は、着く時刻が読めないので出さない")]
    private float _routePatrolMinPlayerSpeed = 2.0f;
    public float routePatrolMinPlayerSpeed => _routePatrolMinPlayerSpeed;

    [Header("＝＝＝ 巡回する警察の出現範囲(軽量化。プレイヤーから遠い警察のグループは出さない) ＝＝＝")]
    [SerializeField]
    [Tooltip("プレイヤーの近くの警察のグループだけを出すか(オフなら、すべてのグループを常に出す)")]
    private bool _useSquadRange = true;
    public bool useSquadRange => _useSquadRange;

    [SerializeField, Min(10f)]
    [Tooltip("巡回している位置が、どれかのプレイヤーからこの距離(m。水平)以内に入ったグループを出す。出ていない間も、巡回の位置は進む")]
    private float _squadSpawnDistance = 80.0f;
    public float squadSpawnDistance => _squadSpawnDistance;

    [SerializeField, Min(10f)]
    [Tooltip("グループの全員が、どのプレイヤーからもこの距離(m。水平)より離れて、追跡や駆け付けをしていなければ消す。出す距離より大きくする(境目で出たり消えたりしないように)")]
    private float _squadDespawnDistance = 100.0f;
    public float squadDespawnDistance => Mathf.Max(_squadDespawnDistance, _squadSpawnDistance);

    // 増援を出せるだけの設定(プレハブ・ステータス・基準ステータス・人数)が揃っているか
    public bool hasReinforcement => _reinforcePolice != null && _reinforceStatus != null && _playerBaseStats != null && _reinforceCount > 0;
}
