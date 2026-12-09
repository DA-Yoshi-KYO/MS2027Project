/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-07 | 初回作成
 * 2026-12-07 | 狙う場所を「裏路地などから道路に出る所」にし、警察が道路に沿って、その前を通り過ぎるようにした。確かめる用のログと線を追加
 * 2026-12-07 | 出口まで近い時は早く着く分を減らして出す(走っていると間に合わなかった)。遠すぎる時は近づくまで待つ(速さが変わると、ずれるため)
 * 2026-12-07 | 確かめる用に、出した警察の頭の上に目印(ピンクの玉)を付けるようにした(もともといる警察と見分けるため)
 * 2026-12-07 | 警察が、道路に出る所の前で決めた時間だけ立ち止まって見回してから、先へ歩くようにした
 * 2026-12-07 | 警察がプレイヤーより最低1秒は早く着く時だけ出すようにし(出口の目の前に急に出て、気付く間が無かった)、調べる間隔を短くした(速い時に出口を見逃さないように)
 * 2026-12-07 | 床・道路の向きを調べる処理をCS_PoliceRoadMapへ、警察を出す処理をCS_PoliceRoadPatrolSpawnerへ移した。
 *              | 出すきっかけ(routePatrolTrigger)が「行く先」の時だけ動くようにした
 * ================================================ */

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// プレイヤーの行く先(道案内の赤い点線)で、裏路地など(道路でない床)から道路に出る所に、プレイヤーが出る頃に、
/// 警察が道路に沿って通りかかるようにするクラス(プレイヤーに、SAObjectで隠れる・少し待ってから出る、などをさせるため)
/// CS_PoliceAlertManagerが持ち、毎フレーム呼ぶ。設定はCSO_PoliceAlertData(出す警察は増援と同じプレハブ・ステータス)
/// 出すきっかけ(routePatrolTrigger)が「行く先(RouteAhead)」の時だけ動く(「悪人を倒した後」はCS_PoliceExitPatrol)
/// 床・道路の向きはCS_PoliceRoadMap、警察を出す・歩かせるのはCS_PoliceRoadPatrolSpawnerで行う
/// ・行く先を知る(全マシン): 自分のプレイヤーの道案内の点線(CS_PlayerScanGuide.guideDots)のうち、プレイヤーより先の点と、
///   今の速さを調べる。サーバー(オフライン)ならそのまま使い、クライアントならサーバーへ送る(CS_PoliceRouteSync)
/// ・警察を出す(サーバー・オフラインだけ)
///   1. 行く先の、道に沿って決めた距離(routePatrolMinAhead～LookAhead)の中から、床が道路でない所から道路に変わる所(道路に出る所)を、手前から順に選ぶ
///      点線は前方30mまでなので、その先は、行き先の悪人までの歩く道(NavMesh)で補う。空中の点(床が無い)は飛ばして考える
///   2. 道路に出る所で、道路が続いている向き(道路の向き)を調べる
///   3. プレイヤーがそこに着く時刻(道に沿った距離 ÷ 今の速さ)より、決めた秒数だけ早く警察が着くよう、
///      警察の巡回の速さで歩いてちょうどその時間がかかる場所を、道路の向きの前後に探す
///      どのプレイヤーからも見えない、歩いて行ける場所だけを使う
///   4. そこに警察を出し、道路に沿って、道路に出る所の前まで歩かせる(CS_PoliceRoutePatrolGroup)
///      着いたら、決めた時間(routePatrolWaitDuration)だけ立ち止まり、見回す(来た向きの先 → 道路の向こう側 → 来た向き。路地の中は見ない)
///      その後、道路に沿って少し先まで歩き、歩き終えたら帰還する。2人目以降は、1人目の後ろに並んで立ち止まる
/// ・出さない時: 警戒状態・復活後の無敵中・「警察に見つからない」効果の間・倒れている・動けない、プレイヤーが遅い・点線と違う向きへ動いている、
///   行く先に道路に出る所が無い、道路に出る所の近くにもう警察がいる、同じプレイヤーへ出した警察がまだいる・間隔(routePatrolCooldown)をあけていない
/// ・確かめる用(routePatrolDebug): 出した時と、出さなかった理由(変わった時だけ)をログに出し、出した時はSceneビューに線を引く
///   黄: 道路に出る所(縦の線) / 赤: 出した場所 → 道路に出る所 / 青: 道路に出る所 → 歩き終える所 / 白: 調べた行く先
///   出した警察の頭の上には、ピンクの玉の目印を付ける(サーバー・オフラインの画面だけ)
/// </summary>
public class CS_PoliceRoutePatrol
{
    // 自分のプレイヤーの行く先を調べる(送る)間隔(秒)
    private const float _reportInterval = 0.5f;

    // 行く先として使う点の間隔(m)
    private const float _pointSpacing = 2.0f;

    // 同じプレイヤーについて、警察を出せるかを調べる間隔(秒。経路の計算が多いので、毎回は調べない)
    private const float _planInterval = 0.5f;

    // 受け取った行く先が、この時間(秒)より古ければ使わない
    private const float _routeLifetime = 1.5f;

    // 点線の向きと、プレイヤーの動く向きが、この値(内積)より揃っていなければ出さない
    private const float _minFollowDot = 0.5f;

    // 点線の向きを調べる、プレイヤーからの距離(m)
    private const float _headingDistance = 4.0f;

    // 道路に出る所を探す刻み(m)と、1回に調べる、道路に出る所の数
    private const float _roadStep = 1.5f;
    private const int _maxRoadChecks = 3;

    // 警察が道路に出る所に着くまでの時間の最小(秒。出す場所が見えないかは別に調べるので、短めでよい)
    // プレイヤーが出口に着くまでの時間がこれより短い時は出さない。早く着く秒数(routePatrolArriveEarly)を引くとこれより短くなる時は、
    // 早く着く分を減らして、この時間で着くようにする(出口まで近くても、出口を出る時には警察が通りかかるように)
    private const float _minLeadTime = 1.0f;

    // 警察が、プレイヤーより最低これだけ(秒)早く、道路に出る所の前に着くこと(プレイヤーが、警察に気付いて止まる・隠れる間)
    // 出口まで近くて、これより早く着けない時は出さない(出口の目の前で急に出会うだけになるため)
    private const float _minArriveEarly = 1.0f;

    // 警察が道路に出る所に着くまでの時間の最大(秒)。これより先の出口は、近づくまで待ってから出す(先が長いほど、プレイヤーの速さが変わってずれるため)
    private const float _maxLeadTime = 5.0f;

    // 歩ける場所(NavMesh)を探す距離(m): 道路に出る所の近く / 悪人の足元
    private const float _sampleDistance = 2.0f;
    private const float _targetSampleDistance = 5.0f;


    /// <summary>
    /// プレイヤー1人の、行く先と、出した警察
    /// </summary>
    private class PlayerRoute
    {
        public readonly List<Vector3> points = new List<Vector3>();
        public Vector3 velocity = Vector3.zero;
        public float receivedTime = 0.0f;
        public bool isUpdated = false;
        public float lastSpawnTime = float.NegativeInfinity;
        public float nextPlanTime = 0.0f;
        public CS_PoliceRoutePatrolGroup group = null;
        public string lastReason = null;   // 前に出した、出さなかった理由のログ(同じ理由を続けて出さない)
    }

    private readonly CSO_PoliceAlertData _data = null;

    // 自分のプレイヤーの、前に調べた位置と時刻(速さを求める)
    private readonly Dictionary<CS_Player, (Vector3 position, float time)> _lastPositions = new Dictionary<CS_Player, (Vector3, float)>();

    // プレイヤーごとの行く先(サーバー・オフライン)
    private readonly Dictionary<CS_Player, PlayerRoute> _routes = new Dictionary<CS_Player, PlayerRoute>();

    private readonly List<CS_Player> _removeBuffer = new List<CS_Player>();
    private readonly List<Vector3> _sendBuffer = new List<Vector3>();
    private readonly List<Vector3> _extendedRoute = new List<Vector3>();
    private readonly NavMeshPath _path = new NavMeshPath();
    private readonly CS_PoliceRoadPatrolSpawner _spawner = null;
    private float _reportTimer = 0.0f;

    public CS_PoliceRoutePatrol(CSO_PoliceAlertData data)
    {
        _data = data;
        if (data != null) _spawner = new CS_PoliceRoadPatrolSpawner(data);
    }

    /// <summary>
    /// 行く先を調べ、警察を出すメソッド(全マシンで毎フレーム呼ぶこと。警察を出すのはサーバー・オフラインだけ)
    /// </summary>
    public void Tick(float deltaTime)
    {
        if (_data == null || !_data.hasRoutePatrol || _data.routePatrolTrigger != CSO_PoliceAlertData.RoutePatrolTrigger.RouteAhead) return;

        CS_PoliceRouteSync.EnsureHandler();

        _reportTimer -= deltaTime;
        if (_reportTimer <= 0.0f)
        {
            _reportTimer = _reportInterval;
            ReportLocalPlayers();
        }

        if (CS_PoliceSquad.IsNetworkClientOnly()) return;

        PlanAll();

        // 立ち止まっている警察に、見回しをさせる(向きは毎フレーム少しずつ変える)
        foreach (PlayerRoute route in _routes.Values) route.group?.UpdateLook();
    }

    /// <summary>
    /// プレイヤーの行く先を受け取るメソッド(サーバー・オフライン)
    /// </summary>
    /// <param name="player">プレイヤー</param>
    /// <param name="velocity">プレイヤーの今の速度(水平)</param>
    /// <param name="points">プレイヤーの今の位置から、行く先へ順に並べた点</param>
    public void SetPlayerRoute(CS_Player player, Vector3 velocity, List<Vector3> points)
    {
        if (player == null) return;

        if (!_routes.TryGetValue(player, out PlayerRoute route))
        {
            route = new PlayerRoute();
            _routes.Add(player, route);
        }

        route.points.Clear();
        route.points.AddRange(points);
        route.velocity = velocity;
        route.receivedTime = Time.time;
        route.isUpdated = true;
    }

    /// <summary>
    /// 覚えていることを捨てるメソッド(出した警察は、そのまま歩き終えて帰還する)
    /// </summary>
    public void Clear()
    {
        _lastPositions.Clear();
        _routes.Clear();
    }

    // ＝＝＝ 行く先を知る(全マシン) ＝＝＝

    // 自分のプレイヤーの、道案内の点線のうちプレイヤーより先の点と、今の速度を、警察を出す所へ渡す
    private void ReportLocalPlayers()
    {
        RemoveGonePlayers(_lastPositions.Keys);
        foreach (CS_Player player in _removeBuffer) _lastPositions.Remove(player);

        foreach (CS_Player player in CS_Player.activePlayers)
        {
            if (player == null || !player.isLocalPlayer || !player.TryGetComponent(out CS_PlayerScanGuide guide)) continue;

            Vector3 velocity = MeasureVelocity(player);
            CollectPointsAhead(player.transform.position, guide.guideDots, _sendBuffer);
            if (_sendBuffer.Count < 2) continue;

            if (CS_PoliceSquad.IsNetworkClientOnly()) CS_PoliceRouteSync.Send(player, velocity, _sendBuffer);
            else SetPlayerRoute(player, velocity, _sendBuffer);
        }
    }

    // 前に調べた時からの位置の変化で、水平の速度を求める
    private Vector3 MeasureVelocity(CS_Player player)
    {
        Vector3 position = player.transform.position;
        Vector3 velocity = Vector3.zero;
        if (_lastPositions.TryGetValue(player, out (Vector3 position, float time) last) && Time.time > last.time)
        {
            velocity = (position - last.position) / (Time.time - last.time);
            velocity.y = 0.0f;
        }

        _lastPositions[player] = (position, Time.time);
        return velocity;
    }

    // 点線の上でプレイヤーに一番近い所から先の点を、_pointSpacing以上の間隔で集める(最初の点は、その一番近い所)
    private static void CollectPointsAhead(Vector3 reference, IReadOnlyList<Vector3> dots, List<Vector3> result)
    {
        result.Clear();
        if (dots == null || dots.Count < 2) return;

        int nearestSegment = 0;
        float nearestT = 0.0f;
        float nearestSqr = float.MaxValue;
        for (int i = 0; i < dots.Count - 1; i++)
        {
            Vector3 ab = dots[i + 1] - dots[i];
            float lengthSqr = ab.sqrMagnitude;
            if (lengthSqr <= Mathf.Epsilon) continue;

            float t = Mathf.Clamp01(Vector3.Dot(reference - dots[i], ab) / lengthSqr);
            float sqr = (dots[i] + ab * t - reference).sqrMagnitude;
            if (sqr < nearestSqr)
            {
                nearestSqr = sqr;
                nearestSegment = i;
                nearestT = t;
            }
        }

        Vector3 last = Vector3.Lerp(dots[nearestSegment], dots[nearestSegment + 1], nearestT);
        result.Add(last);
        for (int i = nearestSegment + 1; i < dots.Count && result.Count < CS_PoliceRouteSync.maxPoints; i++)
        {
            if (i < dots.Count - 1 && Vector3.Distance(dots[i], last) < _pointSpacing) continue;

            result.Add(dots[i]);
            last = dots[i];
        }
    }

    // ＝＝＝ 警察を出す(サーバー・オフライン) ＝＝＝

    // 新しく行く先を受け取ったプレイヤーについて、警察を出せるかを調べる
    private void PlanAll()
    {
        RemoveGonePlayers(_routes.Keys);
        foreach (CS_Player player in _removeBuffer) _routes.Remove(player);

        foreach (KeyValuePair<CS_Player, PlayerRoute> pair in _routes)
        {
            PlayerRoute route = pair.Value;
            if (!route.isUpdated) continue;

            route.isUpdated = false;
            if (route.group != null && route.group.isFinished) route.group = null;
            if (route.group != null)
            {
                LogReason(pair.Key, route, "前に出した警察がまだ歩いている");
                continue;
            }
            if (Time.time - route.lastSpawnTime < _data.routePatrolCooldown)
            {
                LogReason(pair.Key, route, $"次を出すまでの間隔(routePatrolCooldown = {_data.routePatrolCooldown}秒)を待っている");
                continue;
            }
            if (Time.time - route.receivedTime > _routeLifetime || Time.time < route.nextPlanTime) continue;

            route.nextPlanTime = Time.time + _planInterval;
            TryPlan(pair.Key, route);
        }
    }

    private void RemoveGonePlayers(IEnumerable<CS_Player> players)
    {
        _removeBuffer.Clear();
        foreach (CS_Player player in players)
        {
            if (player == null) _removeBuffer.Add(player);
        }
    }

    // プレイヤーの行く先で道路に出る所を選び、出る頃に警察が道路に沿って通りかかるように出す
    private void TryPlan(CS_Player player, PlayerRoute route)
    {
        string blockReason = GetTargetBlockReason(player);
        if (blockReason != null)
        {
            LogReason(player, route, blockReason);
            return;
        }

        Vector3 velocity = route.velocity;
        velocity.y = 0.0f;
        float playerSpeed = velocity.magnitude;
        if (playerSpeed < Mathf.Max(_data.routePatrolMinPlayerSpeed, 0.1f))
        {
            LogReason(player, route, "止まっている・遅い(着く時刻が読めない)");
            return;
        }

        // 点線と違う向きへ動いている時は、着く時刻が読めない
        if (!TryGetPointAt(route.points, _headingDistance, out _, out Vector3 heading) || Vector3.Dot(velocity / playerSpeed, heading) < _minFollowDot)
        {
            LogReason(player, route, "点線と違う向きへ動いている");
            return;
        }

        if (_spawner.patrolSpeed <= 0.1f) return;

        BuildExtendedRoute(player, route.points, _extendedRoute);

        // 受け取ってから経った時間の分、プレイヤーは先へ進んでいる
        float elapsed = Time.time - route.receivedTime;
        string reason = $"行く先({_data.routePatrolMinAhead}～{_data.routePatrolLookAhead}m先)に、道路でない所から道路に出る所が無い";
        CS_PoliceRoadMap.FloorKind previous = CS_PoliceRoadMap.FloorKind.None;
        int checks = 0;
        for (float along = _roadStep; along <= _data.routePatrolLookAhead && checks < _maxRoadChecks; along += _roadStep)
        {
            if (!TryGetPointAt(_extendedRoute, along, out Vector3 point, out Vector3 direction)) break;

            CS_PoliceRoadMap.FloorKind kind = CS_PoliceRoadMap.GetFloorKind(point, _data.routePatrolRoadNames, out Vector3 floorPoint);
            if (kind == CS_PoliceRoadMap.FloorKind.None) continue;   // 空中の点は飛ばす(SAで飛び越える所など)

            bool isEntry = kind == CS_PoliceRoadMap.FloorKind.Road && previous == CS_PoliceRoadMap.FloorKind.Other;
            previous = kind;
            if (!isEntry || along < _data.routePatrolMinAhead) continue;

            checks++;
            if (!NavMesh.SamplePosition(floorPoint, out NavMeshHit entryHit, _sampleDistance, NavMesh.AllAreas)) continue;

            Vector3 entry = entryHit.position;
            if (!CS_SoloAreaProgression.IsActiveAt(entry))
            {
                reason = "道路に出る所が、今のエリアの外";
                continue;
            }
            if (_spawner.IsPoliceNear(entry))
            {
                reason = "道路に出る所の近くに、もう警察がいる";
                continue;
            }

            // プレイヤーが出口に着くまでの時間と、警察が出口に着くまでの時間
            float arriveTime = along / playerSpeed - elapsed;
            float earliest = _minLeadTime + Mathf.Min(_minArriveEarly, _data.routePatrolArriveEarly);
            if (arriveTime < earliest)
            {
                reason = $"道路に出る所まで近すぎる({along:F0}m・約{arriveTime:F1}秒後。警察が先に着いて気付く間を作れない)";
                continue;
            }

            float leadTime = Mathf.Max(arriveTime - _data.routePatrolArriveEarly, _minLeadTime);
            if (leadTime > _maxLeadTime)
            {
                // 一番手前の出口がまだ遠い。近づいてから出す(先の出口は選ばない)
                reason = $"道路に出る所がまだ遠い(着くまで{_maxLeadTime}秒より先)。近づくまで待つ";
                break;
            }

            if (!CS_PoliceRoadMap.TryFindRoadAxis(entry, direction, _data.routePatrolRoadNames, out Vector3 axis))
            {
                reason = "道路に出る所で、道路の向きが分からない(道路が短い)";
                continue;
            }

            if (_spawner.TrySpawnAlongRoad(entry, axis, direction, leadTime, _data.routePatrolCount, out CS_PoliceRoutePatrolGroup group, out Vector3 spawn, out Vector3 exit))
            {
                route.group = group;
                route.lastSpawnTime = Time.time;
                route.lastReason = null;
                if (_data.routePatrolDebug)
                {
                    Debug.Log($"[行く先の巡回] {player.name}: 約{arriveTime:F1}秒後に道路に出る所({along:F0}m先・速さ{playerSpeed:F1}m/秒)へ、警察を出しました"
                        + $"(警察が着くまで{leadTime:F1}秒・出した場所から{Vector3.Distance(spawn, entry):F0}m。着いたら{_data.routePatrolWaitDuration}秒立ち止まる)");
                    for (int i = 0; i < _extendedRoute.Count - 1; i++) CS_PoliceRoadPatrolSpawner.DrawLine(_extendedRoute[i], _extendedRoute[i + 1], Color.white);
                    CS_PoliceRoadPatrolSpawner.DrawPlan(entry, spawn, exit);
                }
                return;
            }
            reason = "道路に沿って、ちょうどの時間で歩いて来られる、誰からも見えない場所が無い";
        }

        LogReason(player, route, reason);
    }

    // 行く先の巡回を出してよいプレイヤーか(出せない時は、理由を返す)
    private static string GetTargetBlockReason(CS_Player player)
    {
        if (player == null || !player.TryGetComponent(out CS_PlayerHealth health) || health.isDead) return "倒れている";
        if (!player.canAct) return "動けない";
        if (CS_PoliceVision.IsRespawnInvincible(health) || CS_PoliceVision.IsHiddenFromPolice(health)) return "復活後の無敵中・警察に見つからない効果の間";
        if (CS_PoliceAlertManager.IsAlert(health)) return "警戒状態";
        return null;
    }

    // 行く先の点に、足りない分(routePatrolLookAheadまで)を、行き先の悪人までの歩く道で足す
    private void BuildExtendedRoute(CS_Player player, List<Vector3> points, List<Vector3> result)
    {
        result.Clear();
        result.AddRange(points);

        float length = GetLength(result);
        if (length >= _data.routePatrolLookAhead) return;

        CS_VillainHealth target = CS_PlayerScan.FindNearestVillain(player.transform.position);
        if (target == null) return;

        Vector3 last = result[result.Count - 1];
        if (!NavMesh.SamplePosition(last, out NavMeshHit from, _targetSampleDistance, NavMesh.AllAreas)) return;
        if (!NavMesh.SamplePosition(target.transform.position, out NavMeshHit to, _targetSampleDistance, NavMesh.AllAreas)) return;
        if (!NavMesh.CalculatePath(from.position, to.position, NavMesh.AllAreas, _path) || _path.status == NavMeshPathStatus.PathInvalid) return;

        Vector3[] corners = _path.corners;
        for (int i = 1; i < corners.Length && length < _data.routePatrolLookAhead; i++)
        {
            length += Vector3.Distance(result[result.Count - 1], corners[i]);
            result.Add(corners[i]);
        }
    }

    // 確かめる用: 出さなかった理由を、変わった時だけログに出す
    private void LogReason(CS_Player player, PlayerRoute route, string reason)
    {
        if (!_data.routePatrolDebug || route.lastReason == reason) return;

        route.lastReason = reason;
        Debug.Log($"[行く先の巡回] {(player != null ? player.name : "?")}: 出さない … {reason}");
    }

    // 点を順に結んだ線の上で、最初の点から線に沿ってalong(m)の位置と、そこでの線の向き(水平)を求める
    private static bool TryGetPointAt(List<Vector3> line, float along, out Vector3 point, out Vector3 direction)
    {
        point = Vector3.zero;
        direction = Vector3.forward;
        float walked = 0.0f;
        for (int i = 0; i < line.Count - 1; i++)
        {
            Vector3 segment = line[i + 1] - line[i];
            float length = segment.magnitude;
            if (length <= Mathf.Epsilon) continue;

            if (walked + length >= along)
            {
                point = line[i] + segment * ((along - walked) / length);
                segment.y = 0.0f;
                if (segment.sqrMagnitude < 0.0001f) return false;   // 真上・真下へ向かう所(飛び上がる所など)は使わない

                direction = segment.normalized;
                return true;
            }
            walked += length;
        }
        return false;
    }

    private static float GetLength(IReadOnlyList<Vector3> line)
    {
        float length = 0.0f;
        for (int i = 0; i < line.Count - 1; i++) length += Vector3.Distance(line[i], line[i + 1]);
        return length;
    }
}
