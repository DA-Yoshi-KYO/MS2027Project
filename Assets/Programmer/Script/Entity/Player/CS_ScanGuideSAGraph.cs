using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/*
 * SAポイントのつながりを持ち、歩いて行けない相手へ向かう時に「最初にどのSAポイントへ飛ぶか」を探すクラス
 * 道案内(CS_PlayerScanGuide)が使う
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・SAポイントごとに、次を前もって調べておく(数が多いので、Prepareを呼ぶたびに少しずつ)
 *   ・乗れる場所: SAできる範囲の箱の中の、NavMesh上の点のうち、立つ位置の方が壁などに遮られず見える所。歩いて行ける範囲(地域)ごとに1つ
 *   ・着地する場所: 信号機・ハイドポイントは立つ位置。グラップルは放した後に落ちるので、放した時の速度から見積もる
 * ・SAの飛べる条件(CS_PlayerHide)と全く同じではない(画面に映っているかは見ない。見えている割合は少ない点で調べる)
 * ・立つ位置が動いたSAポイント(動くSAポイント)は、調べ直す
 * ・経路は、飛ぶSAポイントを点にしたダイクストラ法。歩く距離は直線距離から見積もる
 * ・下の定数のうち、近すぎるSAポイントの距離・落下の重力の倍率・飛ぶ速さは、CS_PlayerHide・CS_Playerの初期値に合わせている
 */
// ========================================

public class CS_ScanGuideSAGraph
{
    // 乗れる場所1つ分
    public struct Entry
    {
        public Vector3 position;        // 足元の位置
        public int region;              // 歩いて行ける地域
        public Vector3 landing;         // ここから飛んだ時に着地する位置
        public int landingRegion;       // 着地する地域(NavMeshの上でなければ-1)
    }

    private class PointData
    {
        public CS_SAPoint point;
        public Vector3 stand;
        public float reachRadius;       // SAできる範囲の箱を包む球の、立つ位置からの半径
        public readonly List<Entry> entries = new List<Entry>();

        // 経路探索の作業用
        public float cost;
        public bool isVisited;
        public Vector3 landing;
        public int landingRegion;
        public PointData first;         // 最初に飛ぶSAポイント
        public Vector3 firstEntry;      // そのSAポイントへ飛ぶ場所
    }

    private const int _sampleCount = 5;                 // 箱の横と奥行きに、点を何個ずつ並べて調べるか
    private const int _heightSampleCount = 3;           // 箱の高さ方向の点の数
    private const float _minimumSADistance = 2f;        // これより近いSAポイントへは飛ばない(m)
    private const float _eyeHeight = 1.6f;              // 見えるかを調べる目の高さ(足元から、m)
    private const float _targetHeight = 1f;             // 隠れる箱が無いSAポイントの、見る点の高さ(立つ位置から、m)
    private const float _walkDetour = 1.3f;             // 直線距離から歩く距離を見積もる倍率
    private const float _landingSampleDistance = 1.5f;  // 着地した位置からNavMeshを探す距離(m)
    private const float _movedDistance = 0.5f;          // 立つ位置がこれ以上動いたら調べ直す(m)
    private const float _defaultFlySpeed = 25f;         // SAの飛ぶ速さ(m/秒)
    private const float _fallGravityMultiplier = 2f;    // 落下中の重力の倍率
    private const float _simulationStep = 0.05f;        // 着地を見積もる時の時間の刻み(秒)
    private const float _simulationTime = 6f;           // 着地を見積もる最長の時間(秒)

    private readonly CS_ScanGuideNavRegions _regions;
    private readonly Dictionary<CS_SAPoint, PointData> _data = new Dictionary<CS_SAPoint, PointData>();
    private readonly List<PointData> _searchList = new List<PointData>();
    private int _cursor;

    public CS_ScanGuideSAGraph(CS_ScanGuideNavRegions regions)
    {
        _regions = regions;
    }

    // まだ調べていない(または動いた)SAポイントを、budget個まで調べる
    public void Prepare(int budget)
    {
        IReadOnlyList<CS_SAPoint> points = CS_SAPoint.activePoints;
        int checkCount = Mathf.Min(points.Count, budget * 32);   // 調べ済みの物を見る数も、1回分を限る
        for (int i = 0; i < checkCount && budget > 0; i++)
        {
            _cursor = (_cursor + 1) % points.Count;
            CS_SAPoint point = points[_cursor];
            if (point == null || !point.hasSAReachBox) continue;
            if (_data.TryGetValue(point, out PointData data) && (data.stand - point.standPosition).sqrMagnitude < _movedDistance * _movedDistance) continue;

            _data[point] = CreateData(point);
            budget--;
        }
    }

    // startから、targetRegionへ向かう時に最初に飛ぶSAポイントを探す(entryは飛ぶ場所、standは飛ぶ先)
    public bool TryFindFirstLeg(Vector3 start, int startRegion, Vector3 target, int targetRegion, out Vector3 entry, out Vector3 stand)
    {
        entry = start;
        stand = start;
        if (targetRegion < 0) return false;

        InitializeSearch(start, startRegion);

        PointData best = null;
        float bestTotal = float.MaxValue;
        while (true)
        {
            PointData current = PopNearest();
            if (current == null || current.cost >= bestTotal) break;

            if (current.landingRegion == targetRegion)
            {
                float total = current.cost + Vector3.Distance(current.landing, target) * _walkDetour;
                if (total < bestTotal)
                {
                    best = current;
                    bestTotal = total;
                }
            }
            Expand(current);
        }

        if (best == null) return false;

        entry = best.firstEntry;
        stand = best.first.point.standPosition;
        return true;
    }

    // 今の位置・今いる地域から飛べるSAポイントを、探し始めの点にする
    private void InitializeSearch(Vector3 start, int startRegion)
    {
        _searchList.Clear();
        foreach (CS_SAPoint point in CS_SAPoint.activePoints)
        {
            if (point == null || !_data.TryGetValue(point, out PointData data)) continue;

            data.cost = float.MaxValue;
            data.isVisited = false;
            _searchList.Add(data);

            // すでにSAできる範囲の箱の中にいる(NavMeshの外にいても飛べる)
            if (IsUsableFrom(data, start) && IsVisible(data.point, start))
            {
                Entry here = CreateEntry(data.point, start, startRegion);
                Relax(data, Vector3.Distance(start, data.stand), here, data, start);
            }

            if (startRegion < 0) continue;

            foreach (Entry candidate in data.entries)
            {
                if (candidate.region != startRegion) continue;

                float cost = Vector3.Distance(start, candidate.position) * _walkDetour + Vector3.Distance(candidate.position, data.stand);
                Relax(data, cost, candidate, data, candidate.position);
            }
        }
    }

    private PointData PopNearest()
    {
        PointData nearest = null;
        foreach (PointData data in _searchList)
        {
            if (data.isVisited || data.cost >= float.MaxValue) continue;
            if (nearest == null || data.cost < nearest.cost) nearest = data;
        }
        if (nearest != null) nearest.isVisited = true;
        return nearest;
    }

    // fromで着地した所から、次に飛べるSAポイントを広げる
    private void Expand(PointData from)
    {
        foreach (PointData to in _searchList)
        {
            if (to.isVisited || to == from || to.cost <= from.cost) continue;

            // 着地した所が、そのままSAできる範囲の箱の中
            float direct = (from.landing - to.stand).magnitude;
            if (direct <= to.reachRadius && IsUsableFrom(to, from.landing))
            {
                if (from.cost + direct >= to.cost) continue;

                Entry here = CreateEntry(to.point, from.landing, from.landingRegion);
                Relax(to, from.cost + direct, here, from.first, from.firstEntry);
                continue;
            }

            if (from.landingRegion < 0) continue;

            foreach (Entry candidate in to.entries)
            {
                if (candidate.region != from.landingRegion) continue;

                float cost = from.cost + Vector3.Distance(from.landing, candidate.position) * _walkDetour
                    + Vector3.Distance(candidate.position, to.stand);
                Relax(to, cost, candidate, from.first, from.firstEntry);
            }
        }
    }

    private static void Relax(PointData data, float cost, Entry entry, PointData first, Vector3 firstEntry)
    {
        if (cost >= data.cost) return;

        data.cost = cost;
        data.landing = entry.landing;
        data.landingRegion = entry.landingRegion;
        data.first = first;
        data.firstEntry = firstEntry;
    }

    // positionに足元がある時、このSAポイントへ飛べる位置か(箱の中で、近すぎない)
    private static bool IsUsableFrom(PointData data, Vector3 feet)
    {
        if ((data.stand - feet).sqrMagnitude < _minimumSADistance * _minimumSADistance) return false;

        return data.point.IsInSAReachBox(feet) || data.point.IsInSAReachBox(feet + Vector3.up * 0.2f);
    }

    private PointData CreateData(CS_SAPoint point)
    {
        PointData data = new PointData { point = point, stand = point.standPosition };
        Transform box = point.reachBox;
        Vector3 scale = box.lossyScale;
        data.reachRadius = Vector3.Distance(data.stand, box.position) + scale.magnitude * 0.5f;

        // 箱の中のNavMesh上の点を、立つ位置に近い順に調べ、地域ごとに最初に見えた点を乗れる場所にする
        List<Vector3> candidates = CollectCandidates(data, box, Mathf.Abs(scale.y));
        candidates.Sort((a, b) => (a - data.stand).sqrMagnitude.CompareTo((b - data.stand).sqrMagnitude));
        foreach (Vector3 candidate in candidates)
        {
            int region = _regions.Find(candidate, 0.5f);
            if (region < 0 || HasRegion(data, region) || !IsVisible(point, candidate)) continue;

            data.entries.Add(CreateEntry(point, candidate, region));
        }
        return data;
    }

    private static List<Vector3> CollectCandidates(PointData data, Transform box, float boxHeight)
    {
        List<Vector3> candidates = new List<Vector3>();
        float sampleDistance = Mathf.Clamp(boxHeight / _heightSampleCount * 0.5f, 1f, 6f);
        int total = _sampleCount * _sampleCount * _heightSampleCount;
        for (int i = 0; i < total; i++)
        {
            Vector3 local = new Vector3(
                Offset(i % _sampleCount, _sampleCount),
                Offset(i / (_sampleCount * _sampleCount), _heightSampleCount),
                Offset(i / _sampleCount % _sampleCount, _sampleCount));
            if (!NavMesh.SamplePosition(box.TransformPoint(local), out NavMeshHit hit, sampleDistance, NavMesh.AllAreas)) continue;
            if (!IsUsableFrom(data, hit.position)) continue;

            candidates.Add(hit.position);
        }
        return candidates;
    }

    // 箱の中に並べるcount個の点の、index番目の位置(箱の中心が0、端が±0.5)
    private static float Offset(int index, int count)
    {
        return Mathf.Lerp(-0.45f, 0.45f, index / (float)(count - 1));
    }

    private static bool HasRegion(PointData data, int region)
    {
        foreach (Entry entry in data.entries)
        {
            if (entry.region == region) return true;
        }
        return false;
    }

    // feetに立った時の目の高さから、SAポイントが壁などに遮られず見えるか
    private static bool IsVisible(CS_SAPoint point, Vector3 feet)
    {
        Vector3 eye = feet + Vector3.up * _eyeHeight;
        if (!point.hasHideBox) return IsClear(eye, point.standPosition + Vector3.up * _targetHeight);

        return IsClear(eye, point.GetHideBoxPoint(Vector3.zero))
            || IsClear(eye, point.GetHideBoxPoint(new Vector3(0f, 0.4f, 0f)))
            || IsClear(eye, point.GetHideBoxPoint(new Vector3(0.4f, 0f, 0f)))
            || IsClear(eye, point.GetHideBoxPoint(new Vector3(-0.4f, 0f, 0f)));
    }

    private static bool IsClear(Vector3 from, Vector3 to)
    {
        return !Physics.Linecast(from, to, CS_PoliceLayers.obstacleLayers, QueryTriggerInteraction.Ignore);
    }

    private Entry CreateEntry(CS_SAPoint point, Vector3 position, int region)
    {
        Vector3 landing = point.releaseDistanceRate > 0f ? EstimateLanding(point, position) : point.standPosition;
        return new Entry
        {
            position = position,
            region = region,
            landing = landing,
            landingRegion = _regions.Find(landing, _landingSampleDistance),
        };
    }

    // 途中で放すSAポイント(グラップル)の着地点を、CS_PlayerHideの放し方と同じ速度から見積もる
    private static Vector3 EstimateLanding(CS_SAPoint point, Vector3 from)
    {
        Vector3 toStand = point.standPosition - from;
        Vector3 position = from + toStand * Mathf.Clamp01(point.releaseDistanceRate);
        float speed = point.pullSpeed > 0f ? point.pullSpeed : _defaultFlySpeed;
        Vector3 velocity = toStand.normalized * speed;
        float drag = point.releaseDrag;
        if (point.releaseHorizontalDistance >= 0f && drag > 0f)
        {
            Vector3 horizontal = new Vector3(toStand.x, 0f, toStand.z).normalized * (point.releaseHorizontalDistance * drag);
            velocity = new Vector3(horizontal.x, point.releaseUpSpeed, horizontal.z);
        }

        float gravity = Mathf.Abs(Physics.gravity.y);
        float decay = Mathf.Exp(-drag * _simulationStep);
        for (float time = 0f; time < _simulationTime; time += _simulationStep)
        {
            velocity.y -= gravity * (velocity.y < 0f ? _fallGravityMultiplier : 1f) * _simulationStep;
            velocity.x *= decay;
            velocity.z *= decay;
            Vector3 next = position + velocity * _simulationStep;
            if (velocity.y < 0f && Physics.Linecast(position, next, out RaycastHit hit, CS_PoliceLayers.obstacleLayers, QueryTriggerInteraction.Ignore))
            {
                if (hit.normal.y > 0.5f) return hit.point;

                // 壁に当たったら、水平の勢いが無くなる
                velocity.x = 0f;
                velocity.z = 0f;
                continue;
            }
            position = next;
        }
        return position;
    }
}
