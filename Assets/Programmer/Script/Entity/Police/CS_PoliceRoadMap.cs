/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-07 | 初回作成(行く先の巡回から、床・道路の向きを調べる処理を移し、今いる場所の出口を探す処理を追加)
 * ================================================ */

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 床が道路かどうか・道路の向き・今いる場所(道路でない所)から道路への出口を調べるクラス
/// 道路かどうかは、床の当たり判定の名前で決める(名前の一覧は設定から渡す)
/// </summary>
public static class CS_PoliceRoadMap
{
    /// <summary>
    /// 床の種類
    /// </summary>
    public enum FloorKind
    {
        None,    // 床が無い(空中)
        Road,    // 道路
        Other,   // 道路でない床(裏路地・広場・屋上など)
    }

    /// <summary>
    /// 今いる場所から道路への出口
    /// </summary>
    public struct AreaExit
    {
        public Vector3 position;   // 出口の、道路側の点(NavMesh上)
        public Vector3 outward;    // 今いる場所から道路へ出る向き(水平。長さ1)
    }

    // 床を調べる光線の、調べる点からの高さと深さ(m)
    private const float _floorRayStart = 3.0f;
    private const float _floorRayDepth = 6.0f;

    // 道路の向きを調べる時に試す向きの数(180度を分ける)と、道路が続いているかを調べる長さ・刻み(m)
    private const int _axisDirections = 12;
    private const float _axisProbeLength = 24.0f;
    private const float _axisProbeStep = 2.0f;

    // 道路の向きとみなすのに、前後合わせて最低限続いている長さ(m)
    private const float _minRoadLength = 10.0f;

    // 出口を探す時の、マス目の大きさ(m)・調べるマスの数の上限・隣のマスへ進める高さの差(m)
    private const float _cellSize = 2.0f;
    private const int _maxCells = 1500;
    private const float _maxStepHeight = 1.0f;

    // 歩ける場所(NavMesh)を探す距離(m): 調べ始める場所 / マス目の点
    private const float _originSampleDistance = 3.0f;
    private const float _cellSampleDistance = 1.0f;

    // マス目の点と、歩ける場所の点が、水平にこれ以上ずれていたら、歩ける場所の端とみなす(m)
    private const float _cellSnapDistance = 0.3f;

    // この距離(m)より近い出口の点は、同じ出口にまとめる
    private const float _exitMergeDistance = 6.0f;

    // 隣のマス(上下左右と斜め)
    private static readonly Vector2Int[] _neighbors =
    {
        new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1),
        new Vector2Int(1, 1), new Vector2Int(1, -1), new Vector2Int(-1, 1), new Vector2Int(-1, -1),
    };

    // 出口を探す時に使い回すもの
    private static readonly Queue<(Vector2Int cell, Vector3 position)> _queue = new Queue<(Vector2Int, Vector3)>();
    private static readonly HashSet<Vector2Int> _visited = new HashSet<Vector2Int>();
    private static readonly List<AreaExit> _candidates = new List<AreaExit>();
    private static readonly List<List<AreaExit>> _clusters = new List<List<AreaExit>>();

    /// <summary>
    /// 点の下の床の種類と、床の上の点を調べるメソッド
    /// </summary>
    /// <param name="point">調べる点</param>
    /// <param name="roadNames">道路とみなす床の当たり判定の名前(前方一致)</param>
    /// <param name="floorPoint">床の上の点(床が無ければ、調べた点)</param>
    public static FloorKind GetFloorKind(Vector3 point, string[] roadNames, out Vector3 floorPoint)
    {
        floorPoint = point;
        if (!Physics.Raycast(point + Vector3.up * _floorRayStart, Vector3.down, out RaycastHit floor, _floorRayStart + _floorRayDepth,
            CS_PoliceLayers.obstacleLayers, QueryTriggerInteraction.Ignore)) return FloorKind.None;

        floorPoint = floor.point;
        return IsRoadName(floor.collider.name, roadNames) ? FloorKind.Road : FloorKind.Other;
    }

    /// <summary>
    /// 道路の上の点で、道路が続いている向き(長さ1。前後どちらかは決めない)を調べるメソッド
    /// 前後に道路が長く続く向きほど、また、指定した向きを横切る向きほど選ばれやすい
    /// </summary>
    /// <param name="entry">道路の上の点</param>
    /// <param name="crossDirection">横切ってほしい向き(道路に出る向きなど。水平)</param>
    /// <param name="roadNames">道路とみなす床の当たり判定の名前</param>
    /// <param name="axis">道路の向き</param>
    /// <returns>道路が十分に続いていればtrue</returns>
    public static bool TryFindRoadAxis(Vector3 entry, Vector3 crossDirection, string[] roadNames, out Vector3 axis)
    {
        axis = Vector3.zero;
        float bestScore = 0.0f;
        for (int i = 0; i < _axisDirections; i++)
        {
            Vector3 direction = Quaternion.Euler(0.0f, 180.0f * i / _axisDirections, 0.0f) * Vector3.forward;
            float length = GetRoadExtent(entry, direction, roadNames) + GetRoadExtent(entry, -direction, roadNames);
            if (length < _minRoadLength) continue;

            float across = 1.0f - Mathf.Abs(Vector3.Dot(direction, crossDirection));
            float score = length * (0.6f + 0.4f * across);
            if (score <= bestScore) continue;

            bestScore = score;
            axis = direction;
        }
        return bestScore > 0.0f;
    }

    /// <summary>
    /// 今いる場所(道路でない床の、歩いてつながっている所)から、道路への出口を、近い順に探すメソッド
    /// 歩ける場所(NavMesh)をマス目に区切って、道路でない床の上だけを広げていき、隣が道路になる所を出口とする
    /// 近い出口の点は、1つの出口にまとめる。今いる場所が道路の上・空中なら、出口は無い
    /// </summary>
    /// <param name="origin">今いる場所</param>
    /// <param name="radius">探す範囲(水平の距離。m)</param>
    /// <param name="roadNames">道路とみなす床の当たり判定の名前</param>
    /// <param name="results">見つけた出口(近い順)</param>
    public static void FindAreaExits(Vector3 origin, float radius, string[] roadNames, List<AreaExit> results)
    {
        results.Clear();
        if (!NavMesh.SamplePosition(origin, out NavMeshHit startHit, _originSampleDistance, NavMesh.AllAreas)) return;

        Vector3 start = startHit.position;
        if (GetFloorKind(start, roadNames, out _) != FloorKind.Other) return;

        CollectExitCandidates(start, radius, roadNames);
        MergeCandidates(results);
        results.Sort((a, b) => (a.position - start).sqrMagnitude.CompareTo((b.position - start).sqrMagnitude));
    }

    // 今いる場所をマス目ごとに広げ、隣のマスが道路になる所を、出口の候補として集める
    private static void CollectExitCandidates(Vector3 start, float radius, string[] roadNames)
    {
        _queue.Clear();
        _visited.Clear();
        _candidates.Clear();
        _queue.Enqueue((Vector2Int.zero, start));
        _visited.Add(Vector2Int.zero);

        int count = 0;
        while (_queue.Count > 0 && count < _maxCells)
        {
            (Vector2Int cell, Vector3 position) = _queue.Dequeue();
            count++;

            foreach (Vector2Int offset in _neighbors)
            {
                Vector2Int next = cell + offset;
                if (_visited.Contains(next)) continue;

                Vector3 target = start + new Vector3(next.x, 0.0f, next.y) * _cellSize;
                target.y = position.y;
                Vector3 flat = target - start;
                flat.y = 0.0f;
                if (flat.magnitude > radius) continue;
                if (!TryStep(position, target, out Vector3 nextPosition)) continue;

                _visited.Add(next);
                FloorKind kind = GetFloorKind(nextPosition, roadNames, out _);
                if (kind == FloorKind.Road)
                {
                    Vector3 outward = new Vector3(offset.x, 0.0f, offset.y).normalized;
                    _candidates.Add(new AreaExit { position = nextPosition, outward = outward });
                }
                else if (kind == FloorKind.Other)
                {
                    _queue.Enqueue((next, nextPosition));
                }
            }
        }
    }

    // 隣のマスへ、歩いてまっすぐ進めるか(壁・歩ける場所の端・大きな段差が無いか)
    private static bool TryStep(Vector3 from, Vector3 target, out Vector3 position)
    {
        position = target;
        if (NavMesh.Raycast(from, target, out _, NavMesh.AllAreas)) return false;
        if (!NavMesh.SamplePosition(target, out NavMeshHit hit, _cellSampleDistance, NavMesh.AllAreas)) return false;

        Vector3 shift = hit.position - target;
        if (Mathf.Abs(shift.y) > _maxStepHeight) return false;
        shift.y = 0.0f;
        if (shift.magnitude > _cellSnapDistance) return false;

        position = new Vector3(target.x, hit.position.y, target.z);
        return true;
    }

    // 近い出口の候補を、1つの出口にまとめる(場所は、まとめた候補の真ん中に一番近い候補、向きは平均)
    private static void MergeCandidates(List<AreaExit> results)
    {
        _clusters.Clear();
        foreach (AreaExit candidate in _candidates)
        {
            List<AreaExit> owner = null;
            foreach (List<AreaExit> cluster in _clusters)
            {
                foreach (AreaExit member in cluster)
                {
                    if ((member.position - candidate.position).sqrMagnitude > _exitMergeDistance * _exitMergeDistance) continue;

                    owner = cluster;
                    break;
                }
                if (owner != null) break;
            }

            if (owner == null) _clusters.Add(owner = new List<AreaExit>());
            owner.Add(candidate);
        }

        foreach (List<AreaExit> cluster in _clusters)
        {
            Vector3 center = Vector3.zero;
            Vector3 outward = Vector3.zero;
            foreach (AreaExit member in cluster)
            {
                center += member.position;
                outward += member.outward;
            }
            center /= cluster.Count;

            AreaExit nearest = cluster[0];
            foreach (AreaExit member in cluster)
            {
                if ((member.position - center).sqrMagnitude < (nearest.position - center).sqrMagnitude) nearest = member;
            }

            outward.y = 0.0f;
            results.Add(new AreaExit
            {
                position = nearest.position,
                outward = outward.sqrMagnitude > 0.0001f ? outward.normalized : nearest.outward,
            });
        }
    }

    // 決めた向きへ、歩けて、床が道路のまま続く長さ(m。_axisProbeLengthまで)
    private static float GetRoadExtent(Vector3 origin, Vector3 direction, string[] roadNames)
    {
        for (float distance = _axisProbeStep; distance <= _axisProbeLength; distance += _axisProbeStep)
        {
            Vector3 point = origin + direction * distance;
            if (NavMesh.Raycast(origin, point, out _, NavMesh.AllAreas) || GetFloorKind(point, roadNames, out _) != FloorKind.Road) return distance - _axisProbeStep;
        }
        return _axisProbeLength;
    }

    private static bool IsRoadName(string floorName, string[] roadNames)
    {
        foreach (string roadName in roadNames)
        {
            if (!string.IsNullOrEmpty(roadName) && floorName.StartsWith(roadName, System.StringComparison.Ordinal)) return true;
        }
        return false;
    }
}
