using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;

/*
 * 巡回エディタで、警察の巡回路を表示し、悪人の配置が警察の巡回に近すぎないかを調べる
 * (警察は悪人も標的にするので、巡回路の近くに悪人を置くと、通りかかった警察に倒されてしまう)
 *
 * 制作者：　中出峻輔
 */

// ========================================
/*
 * メモ
 * ・警察の巡回路: CS_PoliceSquad の子オブジェクト(出現位置は除く)を順に回り、最後から最初へ戻る道
 *   道はNavMeshで実際に通る道(警察は巡回中に路地裏(NavMeshのAlleyエリア)を通らないので、それを除いて求める)
 * ・比べる警察は、スポーン位置と同じ遊び方のもの(CS_GameModeSwitcherのソロ用 / マルチ用の中)。どちらでもなければ全部
 * ・近いかどうか: 悪人(実行役・見張り・巡回のポイント、パターンが無ければスポーン位置)から巡回路までの、水平の距離
 *   警察の視界の距離(メンバーのステータスの viewDistance の一番長いもの) + margin より近ければ「近い」
 *   高さが heightLimit より違う所(屋上と道路など)は見えないものとして除く
 * ・巡回路は一度求めたら覚えておき、Hierarchyが変わった時・プレハブを開き直した時・「調べ直す」を押した時に求め直す
 *   (巡回ポイントを動かしただけでは求め直さないので、「調べ直す」を押す)
 * ・表示のオン・オフはEditorPrefsで覚える
 */
// ========================================

[InitializeOnLoad]
public static class CSED_VillainPoliceRoutes
{
    public const float margin = 2f;               // 警察の視界の距離に足す余裕(m)
    private const float _heightLimit = 4f;        // これより高さが違う所は見えないものとする(m)
    private const float _defaultViewDistance = 10f;   // ステータスが読めない時の視界の距離(m)
    private const string _alleyAreaName = "Alley";    // 警察が巡回中に通らないNavMeshのエリア(CS_PoliceMove)
    private const string _showKey = "CSED_VillainPoliceRoutes.Show";
    private static readonly Color _routeColor = new Color(0.25f, 0.55f, 1f, 0.85f);
    private static readonly Color _warnColor = new Color(1f, 0.3f, 0.25f, 1f);

    // 警察の巡回路1本分
    public class Route
    {
        public CS_PoliceSquad squad;
        public Vector3[] path;        // 通る道(最後は最初へ戻る)
        public float viewDistance;    // メンバーの視界の距離の一番長いもの
        public float dangerDistance => viewDistance + margin;
    }

    // 悪人1人分の、一番近い巡回路
    public struct Nearest
    {
        public bool found;
        public Route route;
        public Vector3 from;      // 悪人の位置
        public Vector3 point;     // 巡回路の上の一番近い点
        public float distance;    // 水平の距離(m)
        public bool isDanger => found && distance < route.dangerDistance;
    }

    private static readonly List<Route> _routes = new List<Route>();
    private static bool _isDirty = true;

    public static bool show
    {
        get => EditorPrefs.GetBool(_showKey, true);
        set
        {
            EditorPrefs.SetBool(_showKey, value);
            SceneView.RepaintAll();
        }
    }

    static CSED_VillainPoliceRoutes()
    {
        EditorApplication.hierarchyChanged += MarkDirty;
        PrefabStage.prefabStageOpened += _ => MarkDirty();
        PrefabStage.prefabStageClosing += _ => MarkDirty();
        EditorSceneManager.sceneOpened += (_, _) => MarkDirty();
    }

    public static void MarkDirty()
    {
        _isDirty = true;
    }

    // 今のシーン(プレハブ編集中はプレハブ)の、警察の巡回路の全部
    public static IReadOnlyList<Route> GetRoutes()
    {
        if (!_isDirty) return _routes;

        _isDirty = false;
        _routes.Clear();
        int areaMask = NavMesh.AllAreas;
        int alley = NavMesh.GetAreaFromName(_alleyAreaName);
        if (alley >= 0) areaMask &= ~(1 << alley);

        foreach (CS_PoliceSquad squad in StageUtility.GetCurrentStageHandle().FindComponentsOfType<CS_PoliceSquad>())
        {
            List<Transform> points = squad.GetRouteDrawPoints();
            if (points.Count == 0) continue;
            _routes.Add(new Route { squad = squad, path = CalculateLoop(points, areaMask), viewDistance = GetViewDistance(squad) });
        }
        return _routes;
    }

    // スポーン位置と同じ遊び方の警察の巡回路
    public static List<Route> GetRoutesFor(CS_VillainSpawnPoint spawnPoint)
    {
        List<Route> result = new List<Route>();
        GameObject modeRoot = FindModeRoot(spawnPoint.transform);
        foreach (Route route in GetRoutes())
        {
            if (route.squad == null) continue;
            if (modeRoot != null && !route.squad.transform.IsChildOf(modeRoot.transform)) continue;
            result.Add(route);
        }
        return result;
    }

    // スポーン位置の悪人の位置(実行役・見張り・巡回のポイント。パターンが無ければスポーン位置)
    public static List<Vector3> GetVillainPositions(CS_VillainSpawnPoint spawnPoint)
    {
        List<Vector3> positions = new List<Vector3>();
        CS_VillainPatrolRoute patrol = spawnPoint.GetComponent<CS_VillainPatrolRoute>();
        CSO_VillainPatrolPattern pattern = patrol != null ? patrol.pattern : null;
        if (pattern == null)
        {
            positions.Add(spawnPoint.transform.position);
            return positions;
        }

        for (int i = 0; i < pattern.executors.Count; i++) positions.Add(patrol.GetExecutorPosition(i));
        foreach (CSO_VillainPatrolPattern.Route route in pattern.routes)
        {
            for (int i = 0; i < route.points.Count; i++) positions.Add(patrol.GetPointWorldPosition(route, i));
        }
        if (positions.Count == 0) positions.Add(spawnPoint.transform.position);
        return positions;
    }

    // スポーン位置の悪人のうち、巡回路に一番近い人
    public static Nearest GetNearest(CS_VillainSpawnPoint spawnPoint)
    {
        List<Route> routes = GetRoutesFor(spawnPoint);
        Nearest best = default;
        foreach (Vector3 position in GetVillainPositions(spawnPoint))
        {
            Nearest nearest = GetNearest(position, routes);
            if (!nearest.found) continue;
            // 危ない度合い(視界の距離に対してどれだけ近いか)で比べる
            if (!best.found || nearest.distance - nearest.route.dangerDistance < best.distance - best.route.dangerDistance) best = nearest;
        }
        return best;
    }

    public static Nearest GetNearest(Vector3 position, List<Route> routes)
    {
        Nearest best = default;
        foreach (Route route in routes)
        {
            for (int i = 1; i < route.path.Length; i++)
            {
                Vector3 point = ClosestPointFlat(route.path[i - 1], route.path[i], position);
                if (Mathf.Abs(point.y - position.y) > _heightLimit) continue;

                float distance = FlatDistance(point, position);
                if (best.found && distance >= best.distance) continue;
                best = new Nearest { found = true, route = route, from = position, point = point, distance = distance };
            }
        }
        return best;
    }

    // ---- 表示 ----

    // 巡回路と、近すぎる悪人から巡回路への線を描く(巡回エディタのSceneビューから呼ぶ)
    public static void Draw(CS_VillainSpawnPoint spawnPoint)
    {
        if (!show || Event.current.type != EventType.Repaint) return;

        List<Route> routes = GetRoutesFor(spawnPoint);
        Handles.color = _routeColor;
        foreach (Route route in routes)
        {
            if (route.path.Length >= 2) Handles.DrawAAPolyLine(4f, route.path);
        }

        foreach (Vector3 position in GetVillainPositions(spawnPoint))
        {
            Nearest nearest = GetNearest(position, routes);
            if (!nearest.isDanger) continue;

            Handles.color = _warnColor;
            Handles.DrawWireDisc(position + Vector3.up * 0.1f, Vector3.up, 0.8f, 3f);
            Handles.DrawDottedLine(position + Vector3.up * 0.1f, nearest.point + Vector3.up * 0.1f, 4f);
            GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
            style.normal.textColor = _warnColor;
            Handles.Label(nearest.point + Vector3.up * 1.5f, $"警察の巡回まで {nearest.distance:0.0}m(視界 {nearest.route.viewDistance:0}m)", style);
        }
    }

    // ---- 一覧 ----

    [MenuItem("Tools/Villain/警察の巡回に近いスポーン位置を調べる")]
    public static void Report()
    {
        MarkDirty();
        List<(CS_VillainSpawnPoint point, Nearest nearest)> danger = new List<(CS_VillainSpawnPoint, Nearest)>();
        int total = 0;
        foreach (CS_VillainSpawnPoint point in StageUtility.GetCurrentStageHandle().FindComponentsOfType<CS_VillainSpawnPoint>())
        {
            if (!point.gameObject.activeInHierarchy) continue;
            total++;
            Nearest nearest = GetNearest(point);
            if (nearest.isDanger) danger.Add((point, nearest));
        }

        danger.Sort((a, b) => a.nearest.distance.CompareTo(b.nearest.distance));
        Debug.Log($"警察の巡回に近いスポーン位置: {danger.Count}か所 / {total}か所(警察の視界 + {margin}m より近い。ログをクリックするとスポーン位置を選べます)");
        foreach ((CS_VillainSpawnPoint point, Nearest nearest) in danger)
        {
            CS_CrimeArea area = point.crimeArea;
            string areaName = area != null ? area.areaName : "エリアなし";
            Debug.LogWarning($"  {areaName} {point.name}: 警察({nearest.route.squad.name})の巡回まで {nearest.distance:0.0}m(視界 {nearest.route.viewDistance:0}m)", point);
        }
    }

    // ---- 計算 ----

    private static Vector3[] CalculateLoop(List<Transform> points, int areaMask)
    {
        List<Vector3> path = new List<Vector3>();
        NavMeshPath navPath = new NavMeshPath();
        for (int i = 0; i < points.Count; i++)
        {
            Vector3 from = points[i].position;
            Vector3 to = points[(i + 1) % points.Count].position;
            bool found = points.Count > 1 && NavMesh.CalculatePath(Snap(from), Snap(to), areaMask, navPath) && navPath.status == NavMeshPathStatus.PathComplete;
            Vector3[] corners = found ? navPath.corners : new[] { from, to };
            for (int c = path.Count == 0 ? 0 : 1; c < corners.Length; c++) path.Add(corners[c]);
        }
        return path.ToArray();
    }

    private static Vector3 Snap(Vector3 position)
    {
        return NavMesh.SamplePosition(position, out NavMeshHit hit, 3f, NavMesh.AllAreas) ? hit.position : position;
    }

    // 警察のメンバーのステータスの、視界の距離の一番長いもの
    private static float GetViewDistance(CS_PoliceSquad squad)
    {
        float result = 0f;
        SerializedProperty statuses = new SerializedObject(squad).FindProperty("_memberStatuses");
        if (statuses != null && statuses.isArray)
        {
            for (int i = 0; i < statuses.arraySize; i++)
            {
                if (statuses.GetArrayElementAtIndex(i).objectReferenceValue is CSO_PoliceStatus status) result = Mathf.Max(result, status.viewDistance);
            }
        }
        return result > 0f ? result : _defaultViewDistance;
    }

    // スポーン位置が入っている遊び方のまとまり(CS_GameModeSwitcherのソロ用 / マルチ用)。どちらでもなければnull
    private static GameObject FindModeRoot(Transform target)
    {
        foreach (CS_GameModeSwitcher switcher in StageUtility.GetCurrentStageHandle().FindComponentsOfType<CS_GameModeSwitcher>())
        {
            SerializedObject serialized = new SerializedObject(switcher);
            if (serialized.FindProperty("_soloObjects").objectReferenceValue is GameObject solo && target.IsChildOf(solo.transform)) return solo;

            SerializedProperty multi = serialized.FindProperty("_multiOnlyObjects");
            for (int i = 0; multi != null && i < multi.arraySize; i++)
            {
                if (multi.GetArrayElementAtIndex(i).objectReferenceValue is GameObject root && target.IsChildOf(root.transform)) return root;
            }
        }
        return null;
    }

    private static Vector3 ClosestPointFlat(Vector3 a, Vector3 b, Vector3 p)
    {
        Vector3 ab = b - a;
        Vector2 ab2 = new Vector2(ab.x, ab.z);
        float t = ab2.sqrMagnitude > 0f ? Mathf.Clamp01(Vector2.Dot(new Vector2(p.x - a.x, p.z - a.z), ab2) / ab2.sqrMagnitude) : 0f;
        return a + ab * t;
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        return new Vector2(a.x - b.x, a.z - b.z).magnitude;
    }
}
