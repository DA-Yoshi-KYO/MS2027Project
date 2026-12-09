/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-07 | 初回作成(行く先の巡回から、道路の出口へ警察を出す処理を移した。出口の巡回でも使う)
 * 2026-12-07 | 見回す時に、出口の中(路地裏)の方は見ないようにした(道路の先 → 道路の向こう側 → 来た方)
 * ================================================ */

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 道路の出口(裏路地などから道路に出る所)へ、道路に沿って警察を歩いて来させるクラス(サーバー、またはオフラインで使う)
/// ・出す場所: 道路の向きの前後で、出口まで巡回の速さで歩いてちょうど決めた時間がかかる、どのプレイヤーからも見えない所
/// ・警察は、出口の前で決めた時間(routePatrolWaitDuration)だけ立ち止まって見回し(道路の先 → 道路の向こう側 → 来た方。出口の中(路地裏)の方は見ない)、
///   その後、道路に沿って少し先(routePatrolPassDistance)まで歩いて、帰還する(CS_PoliceRoutePatrolGroup)
/// ・2人目以降は、前の警察の後ろに並べて出し、立ち止まる場所も、1人目の後ろに並べる
/// 設定はCSO_PoliceAlertData(出す警察は増援と同じプレハブ・ステータス)
/// </summary>
public class CS_PoliceRoadPatrolSpawner
{
    // 出す場所までの距離を、縮めて試す倍率(曲がった道では、歩く距離が、まっすぐの距離より長くなるため)
    private static readonly float[] _distanceScales = { 1.0f, 0.85f, 0.7f, 0.55f };

    // 2人目以降を、前の警察の後ろに並べる間隔(m)
    private const float _followSpacing = 2.0f;

    // 帰還するまでの時間の上限に足す余裕(秒)
    private const float _lifetimeMargin = 10.0f;

    // 歩ける場所(NavMesh)を探す距離(m): 出す場所・立ち止まる場所の近く / 歩き続ける先の点
    private const float _sampleDistance = 2.0f;
    private const float _passSampleDistance = 3.0f;

    // 確かめる用の線を出しておく時間(秒)
    private const float _debugLineDuration = 15.0f;

    // 確かめる用の目印の、足元からの高さ・大きさ(m)・色
    private const float _debugMarkerHeight = 2.6f;
    private const float _debugMarkerSize = 0.5f;
    private static readonly Color _debugMarkerColor = new Color(1.0f, 0.2f, 0.8f);

    private readonly CSO_PoliceAlertData _data = null;
    private readonly NavMeshPath _path = new NavMeshPath();
    private readonly NavMeshPath _passPath = new NavMeshPath();

    /// <summary>
    /// 出す警察が歩く速さ(m/秒。巡回の速さ)
    /// </summary>
    public float patrolSpeed => _data.playerBaseStats.moveSpeed * _data.reinforceStatus.patrolSpeedMultiplier;

    public CS_PoliceRoadPatrolSpawner(CSO_PoliceAlertData data)
    {
        _data = data;
    }

    /// <summary>
    /// 道路の上の点の近く(routePatrolPoliceNearby以内)に、もう警察がいるかを判定するメソッド
    /// </summary>
    public bool IsPoliceNear(Vector3 position)
    {
        float limit = _data.routePatrolPoliceNearby * _data.routePatrolPoliceNearby;
        foreach (CS_PoliceBrain brain in CS_PoliceBrain.activeBrains)
        {
            if (brain != null && (brain.transform.position - position).sqrMagnitude < limit) return true;
        }
        return false;
    }

    /// <summary>
    /// 道路の向きの前後から、出口へ歩いてちょうどleadTime秒で着く、見えない場所を探して、警察を出すメソッド
    /// </summary>
    /// <param name="entry">出口の、道路側の点</param>
    /// <param name="axis">出口での道路の向き(前後どちらでもよい)</param>
    /// <param name="outward">出口の中から道路へ出る向き(見回す時に、この向き(道路の向こう側)を経由して振り向き、出口の中の方は見ない)</param>
    /// <param name="leadTime">警察が出口の前に着くまでの時間(秒)</param>
    /// <param name="count">出す人数</param>
    /// <param name="group">出した警察のまとまり</param>
    /// <param name="spawn">1人目を出した場所</param>
    /// <param name="passEnd">立ち止まり終えた後に歩いて行く先</param>
    /// <returns>出せたらtrue</returns>
    public bool TrySpawnAlongRoad(Vector3 entry, Vector3 axis, Vector3 outward, float leadTime, int count,
        out CS_PoliceRoutePatrolGroup group, out Vector3 spawn, out Vector3 passEnd)
    {
        group = null;
        spawn = entry;
        passEnd = entry;
        float speed = patrolSpeed;
        if (speed <= 0.1f || count <= 0) return false;

        float sideSign = Random.value < 0.5f ? 1.0f : -1.0f;
        float distance = speed * leadTime;
        for (int s = 0; s < 2; s++, sideSign = -sideSign)
        {
            Vector3 toSpawn = axis * sideSign;
            foreach (float scale in _distanceScales)
            {
                if (!TryAcceptSpawn(entry, entry + toSpawn * (distance * scale), leadTime, speed, out spawn, out bool isTooShort))
                {
                    if (isTooShort) break;   // 縮めるほど短くなるので、この向きはあきらめる
                    continue;
                }
                if (!TryFindPassEnd(entry, -toSpawn, out passEnd)) break;

                group = Spawn(spawn, entry, passEnd, toSpawn, outward, leadTime, count);
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 確かめる用: 出口・警察を出した場所・歩いて行く先を、Sceneビューに線で出すメソッド
    /// 黄の縦線: 出口 / 赤: 出した場所 → 出口 / 青: 出口 → 歩いて行く先
    /// </summary>
    public static void DrawPlan(Vector3 entry, Vector3 spawn, Vector3 passEnd)
    {
        Debug.DrawLine(entry, entry + Vector3.up * 6.0f, Color.yellow, _debugLineDuration);
        Debug.DrawLine(spawn + Vector3.up * 0.5f, entry + Vector3.up * 0.5f, Color.red, _debugLineDuration);
        Debug.DrawLine(spawn, spawn + Vector3.up * 3.0f, Color.red, _debugLineDuration);
        Debug.DrawLine(entry + Vector3.up * 0.5f, passEnd + Vector3.up * 0.5f, Color.cyan, _debugLineDuration);
    }

    /// <summary>
    /// 確かめる用: 警察を出せなかった出口を、Sceneビューに灰色の縦線で出すメソッド
    /// </summary>
    public static void DrawSkippedExit(Vector3 entry)
    {
        Debug.DrawLine(entry, entry + Vector3.up * 6.0f, Color.gray, _debugLineDuration);
    }

    /// <summary>
    /// 確かめる用: 線をSceneビューに出すメソッド
    /// </summary>
    public static void DrawLine(Vector3 from, Vector3 to, Color color)
    {
        Debug.DrawLine(from, to, color, _debugLineDuration);
    }

    // 出す場所の候補が使えるかを調べる(歩ける・出口まで歩いて行ける・歩く時間が合う・今のエリアの中・誰からも見えない)
    private bool TryAcceptSpawn(Vector3 entry, Vector3 candidate, float leadTime, float speed, out Vector3 spawn, out bool isTooShort)
    {
        spawn = candidate;
        isTooShort = false;
        if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, _sampleDistance, NavMesh.AllAreas)) return false;
        if (!NavMesh.CalculatePath(hit.position, entry, NavMesh.AllAreas, _path) || _path.status != NavMeshPathStatus.PathComplete) return false;

        float walkTime = GetLength(_path.corners) / speed;
        float tolerance = _data.routePatrolTimingTolerance;
        if (walkTime < leadTime - tolerance)
        {
            isTooShort = true;
            return false;
        }
        if (walkTime > leadTime + tolerance) return false;

        spawn = hit.position;
        if (!CS_SoloAreaProgression.IsActiveAt(spawn)) return false;
        return !CS_PoliceSpawnUtility.IsSeenByAnyPlayer(spawn);
    }

    // 出口から、決めた向きへroutePatrolPassDistanceだけ先の、歩いて行ける点を探す
    private bool TryFindPassEnd(Vector3 entry, Vector3 direction, out Vector3 passEnd)
    {
        passEnd = entry;
        float passDistance = _data.routePatrolPassDistance;
        if (passDistance <= 0.0f) return true;

        if (!NavMesh.SamplePosition(entry + direction * passDistance, out NavMeshHit hit, _passSampleDistance, NavMesh.AllAreas)) return false;
        if (!NavMesh.CalculatePath(entry, hit.position, NavMesh.AllAreas, _passPath) || _passPath.status != NavMeshPathStatus.PathComplete) return false;

        // 大回りしないと行けない点は使わない(出口の前を横切らずに、引き返して見えるため)
        if (GetLength(_passPath.corners) > passDistance * 2.0f) return false;

        passEnd = hit.position;
        return true;
    }

    // 警察を出して、出口の前で立ち止まらせ、見回した後、先の点まで歩かせる
    private CS_PoliceRoutePatrolGroup Spawn(Vector3 spawn, Vector3 entry, Vector3 passEnd, Vector3 toSpawn, Vector3 outward, float leadTime, int count)
    {
        List<Vector3> waitPoints = new List<Vector3> { entry };
        for (int i = 1; i < count; i++)
        {
            Vector3 candidate = entry + toSpawn * (_followSpacing * i);
            waitPoints.Add(NavMesh.SamplePosition(candidate, out NavMeshHit waitHit, _sampleDistance, NavMesh.AllAreas) ? waitHit.position : waitPoints[i - 1]);
        }

        // 見回す向き: 来た向きの先(道路の先) → 道路の向こう側(出口と反対) → 来た向き(道路の後ろ)
        // 出口の中(路地裏)の方は見ない。道路の先から後ろへ振り向く時も、道路の向こう側を経由して回るので、出口の中の方を通らない
        // 道路の向こう側は、道路の向きに直角な向きのうち、出口から道路へ出る向きの側(出口が道路に斜めにつながっていても、真横を向く)
        Vector3 perpendicular = Vector3.Cross(Vector3.up, toSpawn).normalized;
        Vector3 across = Vector3.Dot(perpendicular, outward) >= 0.0f ? perpendicular : -perpendicular;
        Vector3[] lookDirections = { -toSpawn, across, toSpawn };

        List<Vector3> walkRoute = new List<Vector3>();
        if ((passEnd - entry).sqrMagnitude > 0.01f) walkRoute.Add(passEnd);

        float waitDuration = _data.routePatrolWaitDuration;
        float lifetime = leadTime + waitDuration + _data.routePatrolPassDistance / patrolSpeed + _lifetimeMargin;
        CS_PoliceRoutePatrolGroup group = new CS_PoliceRoutePatrolGroup(waitPoints, waitDuration, lookDirections, walkRoute, lifetime);

        Vector3[] corners = _path.corners;
        Vector3 forward = (corners.Length >= 2 ? corners[1] : entry) - spawn;
        forward.y = 0.0f;
        if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
        forward.Normalize();
        Quaternion rotation = Quaternion.LookRotation(forward);

        Dictionary<CSE_PoliceMoveState, float> speedTable = CS_PoliceSpawnUtility.CreateSpeedTable(_data.playerBaseStats, _data.reinforceStatus);
        Vector3 position = spawn;
        for (int i = 0; i < count; i++)
        {
            if (i > 0)
            {
                // 前の警察の後ろ(出口から離れる向き)に並べる。並べられなければ、そこまでにする
                if (!NavMesh.SamplePosition(position - forward * _followSpacing, out NavMeshHit hit, _sampleDistance, NavMesh.AllAreas)) break;
                if (CS_PoliceSpawnUtility.IsSeenByAnyPlayer(hit.position)) break;
                position = hit.position;
            }

            CS_PoliceBrain police = CS_PoliceSpawnUtility.Spawn(_data.reinforcePolice, position, rotation);
            police.Setting(group, speedTable, _data.reinforceStatus);
            group.AddMember(police);
            if (_data.routePatrolDebug) AttachDebugMarker(police.transform);
        }

        return group;
    }

    // 確かめる用: 出した警察の頭の上に、目印の玉を付ける(当たり判定は消す。警察と一緒に消える)
    private static void AttachDebugMarker(Transform police)
    {
        GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        marker.name = "RoutePatrolDebugMarker";
        Object.Destroy(marker.GetComponent<Collider>());
        marker.transform.SetParent(police, false);
        marker.transform.localPosition = Vector3.up * _debugMarkerHeight;
        marker.transform.localScale = Vector3.one * _debugMarkerSize;

        Material material = marker.GetComponent<Renderer>().material;
        material.color = _debugMarkerColor;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", _debugMarkerColor);
        if (material.HasProperty("_EmissiveColor"))
        {
            material.EnableKeyword("_EMISSIVE_COLOR_MAP");
            material.SetColor("_EmissiveColor", _debugMarkerColor * 4.0f);
        }
    }

    private static float GetLength(Vector3[] line)
    {
        float length = 0.0f;
        for (int i = 0; i < line.Length - 1; i++) length += Vector3.Distance(line[i], line[i + 1]);
        return length;
    }
}
