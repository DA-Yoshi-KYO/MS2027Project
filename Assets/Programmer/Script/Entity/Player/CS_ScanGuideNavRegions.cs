using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/*
 * NavMeshを「歩いてつながっている範囲(地域)」に分けて、位置がどの地域かを返すクラス
 * 道案内(CS_PlayerScanGuide)が、SAポイント経由の経路を探す時に使う
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・NavMesh.CalculateTriangulationの三角形を、頂点を共有するもの同士でまとめる
 *   タイルの境目では頂点の位置がそろわないことがあるため、片側にしか三角形がない辺のうち、同じ線の上で重なる辺同士もまとめる
 * ・経路の計算(NavMesh.CalculatePath)を何度も呼ばずに「歩いて行き来できるか」を調べるためのもの
 *   実際に出す道は、必ずNavMesh.CalculatePathで計算する
 * ・作るのは最初の1回だけ(再生中にNavMeshは作り直さない前提)
 *   三角形が多い(MainSceneで約2万)と数秒かかるため、BeginBuildの後、Stepを毎フレーム呼んで少しずつ作る(1フレームで使う時間を限る)
 *   出来上がる(isReady)までは、Findは-1を返す
 */
// ========================================

public class CS_ScanGuideNavRegions
{
    private const float _weldSize = 0.05f;          // この大きさの升目に入る頂点は、同じ頂点とみなす(m)
    private const float _edgeCellSize = 2f;         // 境目の辺をまとめる時の升目の大きさ(m)
    private const float _triangleCellSize = 4f;     // 位置から三角形を探す時の升目の大きさ(m)
    private const float _lineTolerance = 0.15f;     // 同じ線の上とみなす横のずれ(m)
    private const float _heightTolerance = 0.5f;    // 同じ高さとみなすずれ(m)
    private const float _minOverlap = 0.05f;        // 辺が重なっているとみなす長さ(m)

    // 升目・頂点の番号を辞書のキーにする時の比べ方(Vector2Int・Vector3Intの元のハッシュは、まわりの升目どうしで重なりやすく、辞書がとても遅くなるため)
    private sealed class CellComparer : IEqualityComparer<Vector2Int>
    {
        public bool Equals(Vector2Int a, Vector2Int b) => a.x == b.x && a.y == b.y;
        public int GetHashCode(Vector2Int cell) => unchecked(cell.x * 73856093 ^ cell.y * 19349663);
    }

    private sealed class PointComparer : IEqualityComparer<Vector3Int>
    {
        public bool Equals(Vector3Int a, Vector3Int b) => a.x == b.x && a.y == b.y && a.z == b.z;
        public int GetHashCode(Vector3Int point) => unchecked(point.x * 73856093 ^ point.y * 19349663 ^ point.z * 83492791);
    }

    private static readonly CellComparer s_cellComparer = new CellComparer();
    private static readonly PointComparer s_pointComparer = new PointComparer();

    private Vector3[] _vertices;
    private int[] _indices;
    private int[] _parents;     // 三角形ごとの、まとめ先(Union-Find)
    private readonly Dictionary<Vector2Int, List<int>> _triangleCells = new Dictionary<Vector2Int, List<int>>(s_cellComparer);
    private IEnumerator _building;  // 作っている途中の処理(作っていなければnull)
    private bool _isReady;

    private const int _itemsPerCheck = 256;   // この数を処理するごとに、使った時間を確かめる

    public bool isReady => _isReady;    // 出来上がったか
    public bool isEmpty => !_isReady || _parents.Length == 0;

    // 今のNavMeshから作り始める(続きはStepで進める)
    public void BeginBuild()
    {
        _isReady = false;
        _building = BuildRoutine();
    }

    // 作るのをbudgetSeconds秒ぶんだけ進める。出来上がっていればtrue
    public bool Step(float budgetSeconds)
    {
        if (_isReady || _building == null) return _isReady;

        float endTime = Time.realtimeSinceStartup + budgetSeconds;
        while (Time.realtimeSinceStartup < endTime)
        {
            if (_building.MoveNext()) continue;

            _building = null;
            _isReady = true;
            break;
        }
        return _isReady;
    }

    // 1回で全部作る(確認用。ゲーム中はBeginBuildとStepを使う)
    public void Build()
    {
        BeginBuild();
        while (!Step(1f)) { }
    }

    private IEnumerator BuildRoutine()
    {
        NavMeshTriangulation triangulation = NavMesh.CalculateTriangulation();
        _vertices = triangulation.vertices;
        _indices = triangulation.indices;
        _parents = new int[_indices.Length / 3];
        for (int i = 0; i < _parents.Length; i++) _parents[i] = i;

        _triangleCells.Clear();
        yield return null;

        IEnumerator merge = MergeSharedEdges();
        while (merge.MoveNext()) yield return null;

        IEnumerator register = RegisterTriangleCells();
        while (register.MoveNext()) yield return null;
    }

    // positionに一番近いNavMesh上の点の、地域の番号(maxDistance以内にNavMeshが無ければ-1)
    public int Find(Vector3 position, float maxDistance)
    {
        if (isEmpty) return -1;
        if (!NavMesh.SamplePosition(position, out NavMeshHit hit, maxDistance, NavMesh.AllAreas)) return -1;

        int best = -1;
        float bestScore = float.MaxValue;
        Vector2Int center = ToCell(hit.position, _triangleCellSize);
        for (int x = -1; x <= 1; x++)
        {
            for (int z = -1; z <= 1; z++)
            {
                if (!_triangleCells.TryGetValue(center + new Vector2Int(x, z), out List<int> triangles)) continue;

                FindNearestTriangle(hit.position, triangles, ref best, ref bestScore);
            }
        }
        return best < 0 ? -1 : Root(best);
    }

    private void FindNearestTriangle(Vector3 position, List<int> triangles, ref int best, ref float bestScore)
    {
        foreach (int triangle in triangles)
        {
            float score = (ClosestPoint(triangle, position) - position).sqrMagnitude;
            if (score >= bestScore) continue;

            best = triangle;
            bestScore = score;
        }
    }

    // 頂点を2つ共有する三角形をまとめ、片側にしかない辺は、重なる辺を探してまとめる
    private IEnumerator MergeSharedEdges()
    {
        Dictionary<Vector3Int, int> welded = new Dictionary<Vector3Int, int>(s_pointComparer);
        Dictionary<long, int> edgeOwners = new Dictionary<long, int>();     // 辺 → 最初に使った三角形
        Dictionary<long, int> edgeUses = new Dictionary<long, int>();       // 辺 → 使っている三角形の数
        Dictionary<long, Vector2Int> edgeVertices = new Dictionary<long, Vector2Int>();

        for (int triangle = 0; triangle < _parents.Length; triangle++)
        {
            if (triangle % _itemsPerCheck == 0) yield return null;

            for (int side = 0; side < 3; side++)
            {
                int a = _indices[triangle * 3 + side];
                int b = _indices[triangle * 3 + (side + 1) % 3];
                int weldedA = Weld(welded, a);
                int weldedB = Weld(welded, b);
                if (weldedA == weldedB) continue;

                long key = ((long)Mathf.Min(weldedA, weldedB) << 32) | (uint)Mathf.Max(weldedA, weldedB);
                if (edgeOwners.TryGetValue(key, out int owner))
                {
                    Union(owner, triangle);
                    edgeUses[key]++;
                    continue;
                }

                edgeOwners.Add(key, triangle);
                edgeUses.Add(key, 1);
                edgeVertices.Add(key, new Vector2Int(a, b));
            }
        }

        IEnumerator overlap = MergeOverlappingEdges(edgeOwners, edgeUses, edgeVertices);
        while (overlap.MoveNext()) yield return null;
    }

    private IEnumerator MergeOverlappingEdges(Dictionary<long, int> owners, Dictionary<long, int> uses, Dictionary<long, Vector2Int> edges)
    {
        Dictionary<Vector2Int, List<long>> cells = new Dictionary<Vector2Int, List<long>>(s_cellComparer);
        HashSet<Vector2Int> edgeCells = new HashSet<Vector2Int>(s_cellComparer);
        int count = 0;
        foreach (KeyValuePair<long, int> pair in uses)
        {
            if (++count % _itemsPerCheck == 0) yield return null;
            if (pair.Value != 1) continue;

            // 辺が通る升目だけに登録する(長い斜めの辺を、囲む四角の升目全部に入れると、とても遅くなるため)
            Vector2Int edge = edges[pair.Key];
            CollectCellsAlong(_vertices[edge.x], _vertices[edge.y], edgeCells);
            foreach (Vector2Int cell in edgeCells)
            {
                MergeWithCell(cells, cell, pair.Key, owners, edges);
            }
        }
    }

    // aからbへの線の上に、升目の半分の間隔で点を置き、点が入る升目を集める(重なる辺どうしは同じ線の上なので、同じ升目に入る)
    private static void CollectCellsAlong(Vector3 a, Vector3 b, HashSet<Vector2Int> result)
    {
        result.Clear();
        float length = new Vector2(b.x - a.x, b.z - a.z).magnitude;
        int steps = Mathf.Max(1, Mathf.CeilToInt(length / (_edgeCellSize * 0.5f)));
        for (int i = 0; i <= steps; i++)
        {
            result.Add(ToCell(Vector3.Lerp(a, b, i / (float)steps), _edgeCellSize));
        }
    }

    // 升目の中の辺と重なっていれば、三角形をまとめてから、升目に登録する
    private void MergeWithCell(Dictionary<Vector2Int, List<long>> cells, Vector2Int cell, long key, Dictionary<long, int> owners, Dictionary<long, Vector2Int> edges)
    {
        if (!cells.TryGetValue(cell, out List<long> list))
        {
            list = new List<long>();
            cells.Add(cell, list);
        }

        foreach (long other in list)
        {
            if (Root(owners[key]) == Root(owners[other])) continue;
            if (IsOverlapping(edges[key], edges[other])) Union(owners[key], owners[other]);
        }
        list.Add(key);
    }

    // 2つの辺が、同じ線の上で(同じ高さで)重なっているか
    private bool IsOverlapping(Vector2Int first, Vector2Int second)
    {
        Vector3 start = _vertices[first.x];
        Vector3 direction = _vertices[first.y] - start;
        Vector3 flat = new Vector3(direction.x, 0f, direction.z);
        float length = flat.magnitude;
        if (length < _minOverlap) return false;

        flat /= length;
        float from = float.MaxValue;
        float to = float.MinValue;
        for (int i = 0; i < 2; i++)
        {
            Vector3 point = _vertices[i == 0 ? second.x : second.y] - start;
            float along = point.x * flat.x + point.z * flat.z;
            float side = Mathf.Abs(point.x * flat.z - point.z * flat.x);
            float height = Mathf.Abs(point.y - direction.y * (along / length));
            if (side > _lineTolerance || height > _heightTolerance) return false;

            from = Mathf.Min(from, along);
            to = Mathf.Max(to, along);
        }
        return Mathf.Min(to, length) - Mathf.Max(from, 0f) > _minOverlap;
    }

    private int Weld(Dictionary<Vector3Int, int> welded, int vertex)
    {
        Vector3Int key = Vector3Int.RoundToInt(_vertices[vertex] / _weldSize);
        if (welded.TryGetValue(key, out int id)) return id;

        welded.Add(key, vertex);
        return vertex;
    }

    private IEnumerator RegisterTriangleCells()
    {
        for (int triangle = 0; triangle < _parents.Length; triangle++)
        {
            if (triangle % _itemsPerCheck == 0) yield return null;

            Vector3 a = _vertices[_indices[triangle * 3]];
            Vector3 b = _vertices[_indices[triangle * 3 + 1]];
            Vector3 c = _vertices[_indices[triangle * 3 + 2]];
            Vector2Int min = ToCell(Vector3.Min(a, Vector3.Min(b, c)), _triangleCellSize);
            Vector2Int max = ToCell(Vector3.Max(a, Vector3.Max(b, c)), _triangleCellSize);
            for (int x = min.x; x <= max.x; x++)
            {
                for (int z = min.y; z <= max.y; z++)
                {
                    Vector2Int cell = new Vector2Int(x, z);
                    if (!_triangleCells.TryGetValue(cell, out List<int> list))
                    {
                        list = new List<int>();
                        _triangleCells.Add(cell, list);
                    }
                    list.Add(triangle);
                }
            }
        }
    }

    // 三角形の中で、positionに一番近い点(真上か真下に三角形があれば、その面の上の点)
    private Vector3 ClosestPoint(int triangle, Vector3 position)
    {
        Vector3 a = _vertices[_indices[triangle * 3]];
        Vector3 b = _vertices[_indices[triangle * 3 + 1]];
        Vector3 c = _vertices[_indices[triangle * 3 + 2]];

        float denominator = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
        if (Mathf.Abs(denominator) > 0.000001f)
        {
            float u = ((b.z - c.z) * (position.x - c.x) + (c.x - b.x) * (position.z - c.z)) / denominator;
            float v = ((c.z - a.z) * (position.x - c.x) + (a.x - c.x) * (position.z - c.z)) / denominator;
            float w = 1f - u - v;
            if (u >= 0f && v >= 0f && w >= 0f) return new Vector3(position.x, u * a.y + v * b.y + w * c.y, position.z);
        }

        Vector3 onAB = ClosestOnSegment(a, b, position);
        Vector3 onBC = ClosestOnSegment(b, c, position);
        Vector3 onCA = ClosestOnSegment(c, a, position);
        Vector3 best = (onAB - position).sqrMagnitude < (onBC - position).sqrMagnitude ? onAB : onBC;
        return (onCA - position).sqrMagnitude < (best - position).sqrMagnitude ? onCA : best;
    }

    private static Vector3 ClosestOnSegment(Vector3 a, Vector3 b, Vector3 point)
    {
        Vector3 direction = b - a;
        float sqrLength = direction.sqrMagnitude;
        if (sqrLength < 0.000001f) return a;

        return a + direction * Mathf.Clamp01(Vector3.Dot(point - a, direction) / sqrLength);
    }

    private static Vector2Int ToCell(Vector3 position, float size)
    {
        return new Vector2Int(Mathf.FloorToInt(position.x / size), Mathf.FloorToInt(position.z / size));
    }

    private int Root(int triangle)
    {
        while (_parents[triangle] != triangle)
        {
            _parents[triangle] = _parents[_parents[triangle]];
            triangle = _parents[triangle];
        }
        return triangle;
    }

    private void Union(int first, int second)
    {
        int firstRoot = Root(first);
        int secondRoot = Root(second);
        if (firstRoot != secondRoot) _parents[secondRoot] = firstRoot;
    }
}
