/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-07 | 初回作成
 * 2026-12-11 | 駆け付けの抽選(CS_PoliceDispatchLottery)で、来させるかを決めるようにした(戦闘の駆け付けと同じ結果)
 * ================================================ */

using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// プレイヤーが悪人グループを倒した後に、プレイヤーが今いる場所(裏路地・広場など、道路でない所)の出口すべてへ、
/// 道路に沿って警察を来させるクラス(プレイヤーが出口を出る時に、警察をやり過ごす・隠れる、などをさせるため)
/// CS_PoliceAlertManagerが持ち、サーバー(またはオフライン)だけで毎フレーム呼ぶ。設定はCSO_PoliceAlertData
/// 出すきっかけ(routePatrolTrigger)が「悪人を倒した後(VillainDefeated)」の時だけ動く
/// ・きっかけ: 悪人が倒された時(CS_VillainHealth.onAnyVillainDefeated)に、その悪人のグループに、倒れていない悪人が残っていなければ
///   (グループに入っていない悪人は、その悪人を倒した時)
///   倒した悪人から決めた距離以内の、一番近いプレイヤーを、倒したプレイヤーとみなす(NPCは除く)
/// ・駆け付けの抽選(CS_PoliceDispatchLottery)に外れたグループでは出さない。戦闘が始まった時に引いた結果を使う(始まりを見つけずに倒した時は、ここで引く)
/// ・出口: プレイヤーが今いる、道路でない床の、歩いてつながっている所から、道路に出る所(CS_PoliceRoadMap.FindAreaExits)
///   プレイヤーが道路の上・空中・屋上などで、出口が見つからなければ出さない
/// ・出口ごとに、道路の向きを調べ、倒してから決めた時間(exitPatrolArriveTime)で出口の前に着くよう、道路に沿って警察を出す
///   (CS_PoliceRoadPatrolSpawner。出口の前で立ち止まって見回し、道路に沿って去る)
///   出口の近くにもう警察がいる時・見えない出す場所が無い時は、その出口には出さない
/// ・同じプレイヤーには、決めた間隔(routePatrolCooldown)をあけないと出さない
/// ・確かめる用(routePatrolDebug): 出した結果をログに出し、Sceneビューに線を引く(黄: 出した出口 / 灰: 出せなかった出口 / 赤・青: 警察の歩く道)
/// </summary>
public class CS_PoliceExitPatrol
{
    /// <summary>
    /// 悪人が倒された時の記録(倒された次のフレームで調べる。同じフレームで倒された、同じグループの悪人の判定が揃うように)
    /// </summary>
    private struct Defeat
    {
        public Vector3 position;
        public CS_VillainGroup group;
        public object lotteryKey;     // 抽選の結果を引く鍵(グループ。グループが無い悪人は、悪人自身)
    }

    private readonly CSO_PoliceAlertData _data = null;
    private readonly CS_PoliceDispatchLottery _lottery = null;
    private readonly CS_PoliceRoadPatrolSpawner _spawner = null;

    private readonly List<Defeat> _defeats = new List<Defeat>();
    private readonly List<CS_PoliceRoutePatrolGroup> _groups = new List<CS_PoliceRoutePatrolGroup>();
    private readonly Dictionary<CS_Player, float> _lastSpawnTimes = new Dictionary<CS_Player, float>();
    private readonly List<CS_PoliceRoadMap.AreaExit> _exits = new List<CS_PoliceRoadMap.AreaExit>();
    private readonly HashSet<CS_VillainGroup> _handledGroups = new HashSet<CS_VillainGroup>();

    /// <param name="lottery">駆け付けの抽選(戦闘の駆け付けと共通)</param>
    public CS_PoliceExitPatrol(CSO_PoliceAlertData data, CS_PoliceDispatchLottery lottery)
    {
        _data = data;
        _lottery = lottery;
        if (data == null) return;

        _spawner = new CS_PoliceRoadPatrolSpawner(data);
        CS_VillainHealth.onAnyVillainDefeated += HandleVillainDefeated;
    }

    /// <summary>
    /// 倒された悪人を調べ、出した警察に見回しをさせるメソッド(サーバー、またはオフラインで毎フレーム呼ぶこと)
    /// </summary>
    public void Tick()
    {
        if (_data == null) return;

        ProcessDefeats();

        // 立ち止まっている警察に、見回しをさせる(向きは毎フレーム少しずつ変える)。全員消えたまとまりは捨てる
        for (int i = _groups.Count - 1; i >= 0; i--)
        {
            if (_groups[i].isFinished) _groups.RemoveAt(i);
            else _groups[i].UpdateLook();
        }
    }

    /// <summary>
    /// イベントの登録を外し、覚えていることを捨てるメソッド(出した警察は、そのまま歩き終えて帰還する)
    /// </summary>
    public void Clear()
    {
        CS_VillainHealth.onAnyVillainDefeated -= HandleVillainDefeated;
        _defeats.Clear();
        _groups.Clear();
        _lastSpawnTimes.Clear();
        _handledGroups.Clear();
    }

    // 悪人が倒された時(サーバーのみ)。次のフレームで調べるために覚えておく
    private void HandleVillainDefeated(CS_VillainHealth villain)
    {
        if (villain == null || !IsActive()) return;

        CS_VillainCombat combat = villain.GetComponent<CS_VillainCombat>();
        CS_VillainGroup group = combat != null ? combat.group : null;
        _defeats.Add(new Defeat { position = villain.transform.position, group = group, lotteryKey = group != null ? (object)group : villain });
    }

    private bool IsActive()
    {
        return _data.hasRoutePatrol && _data.routePatrolTrigger == CSO_PoliceAlertData.RoutePatrolTrigger.VillainDefeated
            && _data.exitPatrolCountPerExit > 0 && !CS_PoliceSquad.IsNetworkClientOnly();
    }

    // 倒された悪人のグループが全滅していれば、倒したプレイヤーの今いる場所の出口へ、警察を出す
    private void ProcessDefeats()
    {
        if (_defeats.Count == 0) return;

        _handledGroups.Clear();
        foreach (Defeat defeat in _defeats)
        {
            if (defeat.group != null)
            {
                if (defeat.group.isAlive || !_handledGroups.Add(defeat.group)) continue;   // まだ残っている・同じグループは1回だけ
            }

            // 抽選に外れたグループでは出さない(戦闘の駆け付けと同じ結果。このグループの結果は、もう使わない)
            bool isWon = _lottery == null || _lottery.GetOrDraw(defeat.lotteryKey, defeat.position);
            _lottery?.Forget(defeat.lotteryKey);
            if (!isWon)
            {
                Log("悪人グループを倒したが、駆け付けの抽選に外れたので出さない");
                continue;
            }

            CS_Player player = FindDefeatingPlayer(defeat.position);
            if (player == null)
            {
                Log($"悪人グループを倒したが、近く({_data.exitPatrolPlayerDistance}m以内)にプレイヤーがいない");
                continue;
            }

            SpawnAtExits(player);
        }
        _defeats.Clear();
    }

    // 倒した悪人から決めた距離以内の、一番近いプレイヤー(NPC・倒れているプレイヤーは除く)
    private CS_Player FindDefeatingPlayer(Vector3 position)
    {
        CS_Player nearest = null;
        float nearestSqr = _data.exitPatrolPlayerDistance * _data.exitPatrolPlayerDistance;
        foreach (CS_Player player in CS_Player.activePlayers)
        {
            if (player == null || player.isNpc || !player.TryGetComponent(out CS_PlayerHealth health) || health.isDead) continue;

            float sqr = (player.transform.position - position).sqrMagnitude;
            if (sqr > nearestSqr) continue;

            nearestSqr = sqr;
            nearest = player;
        }
        return nearest;
    }

    // プレイヤーが今いる場所の出口すべて(近い順に、上限まで)へ、警察を出す
    private void SpawnAtExits(CS_Player player)
    {
        if (_lastSpawnTimes.TryGetValue(player, out float lastTime) && Time.time - lastTime < _data.routePatrolCooldown)
        {
            Log($"{player.name}: 次を出すまでの間隔(routePatrolCooldown = {_data.routePatrolCooldown}秒)を待っている");
            return;
        }

        CS_PoliceRoadMap.FindAreaExits(player.transform.position, _data.exitPatrolSearchRadius, _data.routePatrolRoadNames, _exits);
        if (_exits.Count == 0)
        {
            Log($"{player.name}: 今いる場所から道路への出口が無い(道路の上・空中・屋上にいる、または{_data.exitPatrolSearchRadius}m以内に出口が無い)");
            return;
        }

        int spawned = 0;
        int nearPolice = 0;
        int noRoad = 0;
        int noSpawn = 0;
        for (int i = 0; i < _exits.Count; i++)
        {
            CS_PoliceRoadMap.AreaExit exit = _exits[i];
            if (i >= _data.exitPatrolMaxExits || !TrySpawnAtExit(exit, ref nearPolice, ref noRoad, ref noSpawn))
            {
                if (_data.routePatrolDebug) CS_PoliceRoadPatrolSpawner.DrawSkippedExit(exit.position);
                continue;
            }
            spawned++;
        }

        if (spawned > 0) _lastSpawnTimes[player] = Time.time;
        Log($"{player.name}: 悪人グループを倒したので、出口{_exits.Count}個のうち{spawned}個へ警察を出しました"
            + $"(着くまで{_data.exitPatrolArriveTime}秒・着いたら{_data.routePatrolWaitDuration}秒立ち止まる)"
            + $"。出さなかった出口: 近くに警察がいる・エリアの外{nearPolice} / 道路の向きが分からない{noRoad} / 見えない出す場所が無い{noSpawn}"
            + (_exits.Count > _data.exitPatrolMaxExits ? $" / 上限({_data.exitPatrolMaxExits}個)より遠い{_exits.Count - _data.exitPatrolMaxExits}" : ""));
    }

    // 出口1つへ、警察を出す(出せなかった理由を数える)
    private bool TrySpawnAtExit(CS_PoliceRoadMap.AreaExit exit, ref int nearPolice, ref int noRoad, ref int noSpawn)
    {
        if (!CS_SoloAreaProgression.IsActiveAt(exit.position) || _spawner.IsPoliceNear(exit.position))
        {
            nearPolice++;
            return false;
        }
        if (!CS_PoliceRoadMap.TryFindRoadAxis(exit.position, exit.outward, _data.routePatrolRoadNames, out Vector3 axis))
        {
            noRoad++;
            return false;
        }
        if (!_spawner.TrySpawnAlongRoad(exit.position, axis, exit.outward, _data.exitPatrolArriveTime, _data.exitPatrolCountPerExit,
            out CS_PoliceRoutePatrolGroup group, out Vector3 spawn, out Vector3 passEnd))
        {
            noSpawn++;
            return false;
        }

        _groups.Add(group);
        if (_data.routePatrolDebug) CS_PoliceRoadPatrolSpawner.DrawPlan(exit.position, spawn, passEnd);
        return true;
    }

    // 確かめる用のログ
    private void Log(string message)
    {
        if (_data.routePatrolDebug) Debug.Log($"[出口の巡回] {message}");
    }
}
