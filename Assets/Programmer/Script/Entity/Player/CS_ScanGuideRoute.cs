using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/*
 * 道案内(CS_PlayerScanGuide)の経路を計算して、点線の点の位置を並べるクラス
 * 歩いて行ける時は歩く道、行けない時は最初に飛ぶSAポイントまでの道にする
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・歩く道はNavMesh.CalculatePath。最後まで届かない(PathComplete以外)時に、SAポイント経由を探す(CS_ScanGuideSAGraph)
 * ・SAポイント経由は、乗れる場所まで歩く道 + 立つ位置まで空中をまっすぐ。着地した後の道は、着地してから計算し直す
 * ・どちらも見つからない時は、歩いて近づける所までの道を出す
 * ・点は、道の終わりから数えて等間隔に置く(自分が進んでも、同じ道なら点の位置が動かないように)
 * ・NavMeshの曲がり角の間は高さが分からないので、点ごとに下へレイを飛ばして、地面や階段の高さに合わせる
 */
// ========================================

public class CS_ScanGuideRoute
{
    private const float _startSampleDistance = 3f;     // 足元・相手の位置からNavMeshを探す距離(m)
    private const float _dropSampleDistance = 20f;     // NavMeshの無い所にいて、SAでも行けない時に、近くのNavMeshを探す距離(m)
    private const float _groundSearchDistance = 200f;  // 空中にいる時に、足元の地面を探す距離(m)
    private const float _groundProbeUp = 1.2f;         // 点の高さを合わせる時に、前の高さからこれだけ上から調べる(m)
    private const float _groundProbeLength = 3f;       // 点の高さを合わせるレイの長さ(m)
    private const float _startMargin = 1f;             // 自分にこれより近い点は出さない(m)

    private readonly CS_ScanGuideNavRegions _regions;
    private readonly CS_ScanGuideSAGraph _graph;
    private readonly NavMeshPath _path = new NavMeshPath();   // ※ このクラスはAwake以降で作ること
    private readonly Vector3[] _corners = new Vector3[256];
    private readonly List<Vector3> _line = new List<Vector3>();   // 道の折れ線(地面の高さ)
    private int _airStartIndex;                                   // この番号の点から先は空中をまっすぐ(無ければ-1)

    // SAポイント経由の探索結果の使い回し(TryFindFirstLegCached)
    private const float _legReuseDistance = 4f;         // NavMeshの外にいる時、自分がこれ以上動いたら探し直す(m)
    private const float _legTargetReuseDistance = 8f;   // 行き先(悪人)がこれ以上動いたら探し直す(m)
    private const float _legCacheTime = 3f;       // これ以上たったら探し直す(秒)
    private bool _hasLegCache;
    private bool _legFound;
    private int _legStartRegion;
    private int _legTargetRegion;
    private Vector3 _legFrom;
    private Vector3 _legTarget;
    private Vector3 _legEntry;
    private Vector3 _legStand;
    private float _legTime;

    public CS_ScanGuideRoute(CS_ScanGuideNavRegions regions, CS_ScanGuideSAGraph graph)
    {
        _regions = regions;
        _graph = graph;
    }

    // feetからtargetへの点線の点を、dotsに入れる(道が無ければ空)
    public void Build(Vector3 feet, Vector3 target, float spacing, float forwardLength, float height, List<Vector3> dots)
    {
        dots.Clear();
        if (!BuildLine(feet, target)) return;

        PlaceDots(spacing, forwardLength, height, dots);
    }

    // feetからtargetへ、空中をまっすぐ進む点線の点を、dotsに入れる(タワーの屋上で、降下のSAのボタンへ案内する時。最後の点がtargetになる)
    public void BuildStraight(Vector3 feet, Vector3 target, float spacing, float forwardLength, float height, List<Vector3> dots)
    {
        dots.Clear();
        _line.Clear();
        _line.Add(feet);
        _line.Add(target - Vector3.up * height);
        _airStartIndex = 0;   // 全部空中(地面の高さに合わせない)

        PlaceDots(spacing, forwardLength, height, dots);
    }

    private bool BuildLine(Vector3 feet, Vector3 target)
    {
        _line.Clear();
        _airStartIndex = -1;

        // 空中にいる時は、真下の地面から道を引く
        if (Physics.Raycast(feet + Vector3.up * 0.3f, Vector3.down, out RaycastHit ground, _groundSearchDistance,
            CS_PoliceLayers.obstacleLayers, QueryTriggerInteraction.Ignore))
        {
            feet = ground.point;
        }

        bool hasStart = NavMesh.SamplePosition(feet, out NavMeshHit start, _startSampleDistance, NavMesh.AllAreas);
        bool hasEnd = NavMesh.SamplePosition(target, out NavMeshHit end, _startSampleDistance, NavMesh.AllAreas);
        bool hasWalk = hasStart && hasEnd && NavMesh.CalculatePath(start.position, end.position, NavMesh.AllAreas, _path);
        if (hasWalk && _path.status == NavMeshPathStatus.PathComplete)
        {
            AddCorners();
            return _line.Count > 1;
        }

        int startRegion = hasStart ? _regions.Find(start.position, 0.5f) : -1;
        int targetRegion = hasEnd ? _regions.Find(end.position, 0.5f) : -1;
        Vector3 from = hasStart ? start.position : feet;
        if (TryFindFirstLegCached(from, startRegion, target, targetRegion, out Vector3 entry, out Vector3 stand))
        {
            AddSALeg(from, entry, stand);
            return true;
        }

        // SAでも行けない時は、歩いて近づける所まで(NavMeshの無い高所などにいる時は、近くのNavMeshから)
        if (!hasEnd) return false;
        if (!hasStart && !NavMesh.SamplePosition(feet, out start, _dropSampleDistance, NavMesh.AllAreas)) return false;
        if (!NavMesh.CalculatePath(start.position, end.position, NavMesh.AllAreas, _path)) return false;

        AddCorners();
        return _line.Count > 1;
    }

    // SAポイント経由の探索(CS_ScanGuideSAGraph.TryFindFirstLeg)は、SAポイントが多いと1回で数十msかかる
    // 経路は0.5秒ごとに引き直すので、自分のいる地域・行き先の地域が同じで、行き先があまり動いていない間は、前の結果を使い回す(_legCacheTime秒までは)
    // 自分が同じ地域の中を動いても、最初に飛ぶSAポイントはまず変わらないので、走っていても使い回す
    // (自分がNavMeshの外(地域なし)にいる時だけは、位置で選び方が変わるので、_legReuseDistance以上動いたら探し直す)
    private bool TryFindFirstLegCached(Vector3 from, int startRegion, Vector3 target, int targetRegion, out Vector3 entry, out Vector3 stand)
    {
        bool fromMoved = startRegion < 0 && (from - _legFrom).sqrMagnitude >= _legReuseDistance * _legReuseDistance;
        bool canReuse = _hasLegCache
            && startRegion == _legStartRegion && targetRegion == _legTargetRegion
            && !fromMoved
            && (target - _legTarget).sqrMagnitude < _legTargetReuseDistance * _legTargetReuseDistance
            && Time.unscaledTime - _legTime < _legCacheTime;
        if (!canReuse)
        {
            _legFound = _graph.TryFindFirstLeg(from, startRegion, target, targetRegion, out _legEntry, out _legStand);
            _hasLegCache = true;
            _legStartRegion = startRegion;
            _legTargetRegion = targetRegion;
            _legFrom = from;
            _legTarget = target;
            _legTime = Time.unscaledTime;
        }

        entry = _legEntry;
        stand = _legStand;
        return _legFound;
    }

    // 乗れる場所まで歩き、そこからSAポイントの立つ位置まで空中をまっすぐ
    private void AddSALeg(Vector3 from, Vector3 entry, Vector3 stand)
    {
        if ((entry - from).sqrMagnitude > 0.25f && NavMesh.CalculatePath(from, entry, NavMesh.AllAreas, _path)
            && _path.status == NavMeshPathStatus.PathComplete)
        {
            AddCorners();
        }

        if (_line.Count == 0) _line.Add(from);
        if ((_line[_line.Count - 1] - entry).sqrMagnitude > 0.01f) _line.Add(entry);

        _airStartIndex = _line.Count - 1;
        _line.Add(stand);
    }

    private void AddCorners()
    {
        int count = _path.GetCornersNonAlloc(_corners);
        for (int i = 0; i < count; i++)
        {
            _line.Add(_corners[i]);
        }
    }

    // 道の終わりから数えて等間隔の位置に、手前からforwardLengthぶんの点を置く
    private void PlaceDots(float spacing, float forwardLength, float height, List<Vector3> dots)
    {
        float total = 0f;
        for (int i = 1; i < _line.Count; i++)
        {
            total += Vector3.Distance(_line[i - 1], _line[i]);
        }

        float next = total % spacing;
        while (next < _startMargin) next += spacing;

        float end = Mathf.Min(total, forwardLength);
        float walked = 0f;
        for (int i = 1; i < _line.Count && next <= end; i++)
        {
            Vector3 a = _line[i - 1];
            Vector3 b = _line[i];
            float length = Vector3.Distance(a, b);
            bool isAir = _airStartIndex >= 0 && i > _airStartIndex;
            float groundY = a.y;
            while (next <= end && next <= walked + length)
            {
                Vector3 position = Vector3.Lerp(a, b, length > 0f ? (next - walked) / length : 0f);
                if (!isAir) position.y = groundY = FindGroundY(position, groundY);

                dots.Add(position + Vector3.up * height);
                next += spacing;
            }
            walked += length;
        }
    }

    // positionの真下の地面の高さ(前の点の高さの近くに地面が無ければ、道の折れ線の高さのまま)
    private static float FindGroundY(Vector3 position, float previousY)
    {
        Vector3 origin = new Vector3(position.x, Mathf.Max(previousY, position.y) + _groundProbeUp, position.z);
        if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, _groundProbeLength,
            CS_PoliceLayers.obstacleLayers, QueryTriggerInteraction.Ignore)) return position.y;

        return hit.point.y;
    }
}
