/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-09 | 初回作成
 * 2026-12-17 | 「調整」で、ホログラム広告も選んで直せるようにした
 * ================================================ */

using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 配置ツールの「調整」道具。すでに置いてある、警察のグループ・巡回ドローンの巡回ポイントを、Sceneビューで直す
/// 操作: 点をドラッグ = 動かす / 選んだルートの線の途中の「+」をクリック = 点を足す(そのままドラッグで位置を決める) / Ctrl+クリック = 点を消す
/// 点をクリックすると、そのルートが選ばれる(Inspectorにも出る)。選んだルートの向き(矢印)・順番も表示する
/// ドローンの点は、動かしても、元の地面からの高さを保つ
/// </summary>
public static class CSED_PlacementRouteEdit
{
    private const float _pickPixels = 16.0f;            // 点・「+」を選べる、マウスからの距離(ピクセル)
    private const float _minUpNormal = 0.5f;            // これより傾いた面(壁など)へは、点を動かさない(法線の上向き成分)
    private const int _minPoints = 2;                   // これ以下には、点を減らさない(巡回が成り立たなくなる)
    private const float _searchDownDistance = 200.0f;   // ドローンの点の、真下の地面を探す距離(m)

    private static readonly Color _policeColor = new Color(0.35f, 0.6f, 1.0f);
    private static readonly Color _droneColor = new Color(0.8f, 0.5f, 1.0f);
    private static readonly Color _hoverColor = new Color(1.0f, 0.95f, 0.2f);
    private static readonly Color _insertColor = new Color(0.4f, 1.0f, 0.5f);
    private static readonly Color _deleteColor = new Color(1.0f, 0.3f, 0.3f);

    // マウスが指している物(マウスを動かした時・クリックした時だけ探す。毎回の描き直しで探すと、重い)
    private static Transform _hoverPoint;
    private static Transform _hoverInsertUnit;
    private static int _hoverInsertIndex = -1;
    private static Vector3 _hoverInsertPosition;

    // ドラッグ中の点
    private static Transform _dragPoint;
    private static float _dragHeight;

    // =====================================================================
    // ルートの調べ方
    // =====================================================================

    /// <summary>
    /// 巡回ルートの根(警察のグループ・巡回ドローン)かを判定するメソッド
    /// </summary>
    public static bool IsRoute(Transform unit)
    {
        return unit.GetComponent<CS_PoliceSquad>() != null || unit.GetComponent<CS_SecurityDroneSpawner>() != null;
    }

    private static bool IsPolice(Transform unit)
    {
        return unit.GetComponent<CS_PoliceSquad>() != null;
    }

    /// <summary>
    /// ルートの巡回ポイントを、巡回する順に返すメソッド(警察の出現位置の子オブジェクトは含まない)
    /// </summary>
    public static List<Transform> GetPoints(Transform unit)
    {
        CS_PoliceSquad squad = unit.GetComponent<CS_PoliceSquad>();
        if (squad != null) return squad.GetRouteDrawPoints();
        return new List<Transform>(CS_PoliceSquad.CollectChildPoints(unit, null));
    }

    /// <summary>
    /// 今選んでいるルート(選んだ物か、その親)を返すメソッド(無ければnull)
    /// </summary>
    public static Transform GetSelectedRoute()
    {
        for (Transform t = Selection.activeTransform; t != null; t = t.parent)
        {
            if (IsRoute(t)) return t;
        }
        return null;
    }

    private static List<Transform> GetRoutes()
    {
        List<Transform> routes = new List<Transform>();
        foreach (Transform unit in CSED_PlacementBuilder.GetInvisibleUnits())
        {
            if (unit != null && IsRoute(unit)) routes.Add(unit);
        }
        return routes;
    }

    // =====================================================================
    // Sceneビューでの操作
    // =====================================================================

    /// <summary>
    /// 「調整」道具の、描画とマウス操作を行うメソッド(Sceneビューの描き直し・マウスの操作のたびに呼ぶ)
    /// </summary>
    /// <param name="clicked">この回が、左クリックの押した瞬間か</param>
    public static void Handle(Event e, int controlId, bool clicked)
    {
        Transform selected = GetSelectedRoute();
        if (_dragPoint != null && GUIUtility.hotControl != controlId) _dragPoint = null;

        if (e.type == EventType.Repaint) Draw(selected);
        CSED_PlacementHologramEdit.Handle();

        if (e.type == EventType.MouseMove || clicked) FindHover(e.mousePosition, selected);

        if (clicked) HandleClick(e, controlId);
        else if (_dragPoint != null && e.type == EventType.MouseDrag && e.button == 0) Drag(e);
        else if (_dragPoint != null && e.type == EventType.MouseUp && e.button == 0) EndDrag();
    }

    private static void HandleClick(Event e, int controlId)
    {
        if (_hoverPoint != null)
        {
            if (e.control || e.command)
            {
                RemovePoint(_hoverPoint);
                _hoverPoint = null;
                return;
            }

            Selection.activeGameObject = _hoverPoint.parent.gameObject;
            BeginDrag(_hoverPoint, controlId);
        }
        else if (_hoverInsertUnit != null)
        {
            Transform inserted = InsertPoint(_hoverInsertUnit, _hoverInsertIndex, _hoverInsertPosition);
            if (inserted != null) BeginDrag(inserted, controlId);
            _hoverInsertUnit = null;
        }
        else
        {
            // 巡回ポイントが無い所は、ホログラム広告を選ぶ
            CSED_PlacementHologramEdit.Pick(e.mousePosition);
        }
    }

    // マウスの一番近くの、点・「+」を探す(点を優先する)
    private static void FindHover(Vector2 mousePosition, Transform selected)
    {
        _hoverPoint = null;
        _hoverInsertUnit = null;
        _hoverInsertIndex = -1;
        Camera camera = Camera.current;
        if (camera == null) return;

        float best = _pickPixels;
        foreach (Transform unit in GetRoutes())
        {
            foreach (Transform point in GetPoints(unit))
            {
                float distance = GetScreenDistance(camera, point.position, mousePosition);
                if (distance >= best) continue;

                best = distance;
                _hoverPoint = point;
            }
        }
        if (_hoverPoint != null || selected == null) return;

        List<Transform> points = GetPoints(selected);
        for (int i = 0; i < points.Count; i++)
        {
            if (!HasSegment(points.Count, i)) continue;

            Vector3 middle = (points[i].position + points[(i + 1) % points.Count].position) * 0.5f;
            float distance = GetScreenDistance(camera, middle, mousePosition);
            if (distance >= best) continue;

            best = distance;
            _hoverInsertUnit = selected;
            _hoverInsertIndex = points[i].GetSiblingIndex() + 1;
            _hoverInsertPosition = middle;
        }
    }

    // カメラの後ろにある点は、選べない物として、とても遠い値を返す
    private static float GetScreenDistance(Camera camera, Vector3 world, Vector2 mousePosition)
    {
        if (camera.WorldToViewportPoint(world).z < 0.0f) return float.MaxValue;
        return Vector2.Distance(HandleUtility.WorldToGUIPoint(world), mousePosition);
    }

    // 点が2つのルートは、往復の1本の線になるので、「+」は1つだけにする
    private static bool HasSegment(int count, int index)
    {
        return count >= 2 && !(count == 2 && index == 1);
    }

    // =====================================================================
    // 点を動かす
    // =====================================================================

    private static void BeginDrag(Transform point, int controlId)
    {
        _dragPoint = point;
        CSED_PlacementState.RememberEdited(point.parent);
        GUIUtility.hotControl = controlId;
        Undo.RecordObject(point, "巡回ポイントを動かす");
        _dragHeight = IsPolice(point.parent) ? 0.0f : MeasureHeightAboveGround(point.position);
    }

    private static void Drag(Event e)
    {
        e.Use();
        if (!CSED_PlacementBuilder.TryRaycast(e.mousePosition, out RaycastHit hit) || hit.normal.y < _minUpNormal) return;

        Vector3 position = hit.point + Vector3.up * _dragHeight;
        if (IsPolice(_dragPoint.parent)) position = CSED_PlacementBuilder.SnapToWalkable(position);
        _dragPoint.position = position;
        SceneView.RepaintAll();
    }

    private static void EndDrag()
    {
        Event.current.Use();
        GUIUtility.hotControl = 0;
        Undo.SetCurrentGroupName("巡回ポイントを動かす");
        _dragPoint = null;
    }

    // 点の真下の地面から、点までの高さ(m)を測る(地面が無ければ、ドローンの設定の高さ)
    private static float MeasureHeightAboveGround(Vector3 position)
    {
        bool hit = CSED_PlacementBuilder.GetPhysicsScene().Raycast(position, Vector3.down, out RaycastHit ground, _searchDownDistance, ~0, QueryTriggerInteraction.Ignore);
        return hit ? position.y - ground.point.y : CSED_PlacementState.droneHeight;
    }

    // =====================================================================
    // 点を足す・消す
    // =====================================================================

    /// <summary>
    /// ルートの、指定した順番の位置に、巡回ポイントを1つ足すメソッド
    /// </summary>
    /// <param name="siblingIndex">足す位置(子オブジェクトの順番)</param>
    /// <returns>足した点(足せなければnull)</returns>
    public static Transform InsertPoint(Transform unit, int siblingIndex, Vector3 position)
    {
        GameObject point = new GameObject(NextPointName(unit));
        point.transform.SetParent(unit, false);
        point.transform.position = position;
        point.transform.SetSiblingIndex(Mathf.Clamp(siblingIndex, 0, unit.childCount - 1));
        Undo.RegisterCreatedObjectUndo(point, "巡回ポイントを足す");
        CSED_PlacementState.RememberCreated(point);
        CSED_PlacementState.RememberEdited(unit);
        EditorUtility.SetDirty(unit);
        return point.transform;
    }

    // 今ある点の名前の、一番大きい番号の次を使って、重ならない名前にする(並べ替えても、他の点の名前は変えない)
    private static string NextPointName(Transform unit)
    {
        string baseName = IsPolice(unit) ? "RoadPatrolPoint_" : "PatrolPoint_";
        int max = -1;
        foreach (Transform point in GetPoints(unit))
        {
            if (point.name.StartsWith(baseName) && int.TryParse(point.name.Substring(baseName.Length), out int number)) max = Mathf.Max(max, number);
        }
        return IsPolice(unit) ? $"{baseName}{max + 1:000}" : $"{baseName}{max + 1}";
    }

    /// <summary>
    /// 巡回ポイントを1つ消すメソッド(2つ以下には減らさない。プレハブの中の点は、インスタンスの「削除の上書き」になる)
    /// </summary>
    public static bool RemovePoint(Transform point)
    {
        Transform unit = point.parent;
        if (GetPoints(unit).Count <= _minPoints)
        {
            Debug.LogWarning($"CSED_PlacementRouteEdit: {unit.name} の巡回ポイントは{_minPoints}つしかないため、これ以上減らせません(ルートごと消すなら「消す」を使ってください)");
            return false;
        }
        CSED_PlacementState.RememberEdited(unit);
        Undo.DestroyObjectImmediate(point.gameObject);
        Undo.SetCurrentGroupName("巡回ポイントを消す");
        return true;
    }

    // プレハブのひな形にある物か(インスタンスの上では、消せない・順番を変えられない)
    private static bool IsFromPrefabSource(GameObject target)
    {
        return PrefabUtility.IsPartOfPrefabInstance(target) && !PrefabUtility.IsAddedGameObjectOverride(target);
    }

    // 向きを逆にする操作が、できるか。プレハブのインスタンスの上では、ひな形の点の順番の変更は保存されないため、しない
    // (点を足す・消す・動かすのは、インスタンスの上でも、上書きとして保存される)
    private static bool CanChangeOrder(Transform unit)
    {
        foreach (Transform point in GetPoints(unit))
        {
            if (!IsFromPrefabSource(point.gameObject)) continue;

            Object source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(point.gameObject);
            string assetName = source != null ? System.IO.Path.GetFileName(AssetDatabase.GetAssetPath(source)) : "プレハブ";
            Debug.LogWarning($"CSED_PlacementRouteEdit: {unit.name} の点は {assetName} の中にあるため、ここでは向きを逆にできません(順番の変更が保存されません)。{assetName} を開いて、プレハブの編集画面で行ってください");
            return false;
        }
        return true;
    }

    // =====================================================================
    // ルート全体の操作(ウィンドウのボタンから)
    // =====================================================================

    /// <summary>
    /// ルートの向き(巡回する順番)を逆にするメソッド
    /// </summary>
    public static bool ReverseRoute(Transform unit)
    {
        if (!CanChangeOrder(unit)) return false;

        List<Transform> points = GetPoints(unit);
        Undo.RegisterFullObjectHierarchyUndo(unit.gameObject, "巡回の向きを逆にする");
        for (int i = points.Count - 1; i >= 0; i--) points[i].SetAsLastSibling();
        EditorUtility.SetDirty(unit);
        return true;
    }

    /// <summary>
    /// 警察のルートの、すべての点を、近くの歩ける場所(NavMesh)へ合わせるメソッド
    /// </summary>
    /// <returns>動かした点の数</returns>
    public static int SnapRouteToWalkable(Transform unit)
    {
        int count = 0;
        foreach (Transform point in GetPoints(unit))
        {
            Vector3 snapped = CSED_PlacementBuilder.SnapToWalkable(point.position, true);
            if ((snapped - point.position).sqrMagnitude < 0.0001f) continue;

            CSED_PlacementState.RememberEdited(unit);
            Undo.RecordObject(point, "巡回ポイントを歩ける場所へ");
            point.position = snapped;
            count++;
        }
        return count;
    }

    /// <summary>
    /// ドローンのルートの、すべての点を、真下の地面から指定の高さにそろえるメソッド(真下に地面が無い点は、動かさない)
    /// </summary>
    /// <returns>動かした点の数</returns>
    public static int SetRouteHeight(Transform unit, float height)
    {
        int count = 0;
        foreach (Transform point in GetPoints(unit))
        {
            if (!CSED_PlacementBuilder.GetPhysicsScene().Raycast(point.position, Vector3.down, out RaycastHit ground, _searchDownDistance, ~0, QueryTriggerInteraction.Ignore)) continue;

            CSED_PlacementState.RememberEdited(unit);
            Undo.RecordObject(point, "ドローンの高さをそろえる");
            point.position = new Vector3(point.position.x, ground.point.y + height, point.position.z);
            count++;
        }
        return count;
    }

    // =====================================================================
    // プレハブへ反映(動かした点・消した点)
    // =====================================================================

    /// <summary>
    /// 「調整」で直したルートの、動かした点(位置の上書き)・消した点(削除の上書き)を、指定したプレハブへ反映する(Apply)メソッド
    /// 足した点は、置いた物の一覧(CSED_PlacementState.GetCreated)で反映する
    /// </summary>
    /// <param name="prefabPath">反映先のプレハブ(ルートが入っているプレハブ)</param>
    /// <param name="failed">反映できなかった数</param>
    /// <returns>反映した数</returns>
    public static int ApplyEditedRoutes(string prefabPath, out int failed)
    {
        int applied = 0;
        failed = 0;
        foreach (Transform route in CSED_PlacementState.GetEdited())
        {
            CS_HologramSymbol hologram = route.GetComponent<CS_HologramSymbol>();
            if (hologram != null)
            {
                CSED_PlacementHologramEdit.ApplyToPrefab(hologram, prefabPath, ref applied, ref failed);
                continue;
            }

            GameObject root = PrefabUtility.GetOutermostPrefabInstanceRoot(route.gameObject);
            if (root == null) continue;

            foreach (ObjectOverride objectOverride in PrefabUtility.GetObjectOverrides(root, false))
            {
                if (!(objectOverride.instanceObject is Transform point) || point.parent != route) continue;

                TryApply(() => objectOverride.Apply(prefabPath, InteractionMode.UserAction), point.name, ref applied, ref failed);
            }

            Transform sourceRoute = PrefabUtility.GetCorrespondingObjectFromSource(route.gameObject)?.transform;
            foreach (RemovedGameObject removed in PrefabUtility.GetRemovedGameObjects(root))
            {
                if (sourceRoute == null || removed.assetGameObject.transform.parent != sourceRoute) continue;

                TryApply(() => removed.Apply(prefabPath, InteractionMode.UserAction), removed.assetGameObject.name, ref applied, ref failed);
            }
        }
        return applied;
    }

    private static void TryApply(System.Action apply, string label, ref int applied, ref int failed)
    {
        try
        {
            apply();
            applied++;
        }
        catch (System.Exception exception)
        {
            Debug.LogWarning($"CSED_PlacementRouteEdit: {label} を反映できませんでした({exception.Message})");
            failed++;
        }
    }

    // =====================================================================
    // 描画
    // =====================================================================

    private static void Draw(Transform selected)
    {
        UnityEngine.Rendering.CompareFunction previousZTest = Handles.zTest;
        Handles.zTest = UnityEngine.Rendering.CompareFunction.Always;

        foreach (Transform unit in GetRoutes())
        {
            DrawRoute(unit, unit == selected);
        }
        if (selected != null) DrawInsertMarkers(selected);
        DrawHover();

        Handles.zTest = previousZTest;
    }

    private static void DrawRoute(Transform unit, bool isSelected)
    {
        List<Transform> points = GetPoints(unit);
        Color color = IsPolice(unit) ? _policeColor : _droneColor;
        Handles.color = isSelected ? color : new Color(color.r, color.g, color.b, 0.55f);
        float lineWidth = isSelected ? 4.0f : 2.0f;

        for (int i = 0; i < points.Count; i++)
        {
            Vector3 point = points[i].position;
            DrawDisc(point, GetRadius(point, isSelected ? 1.0f : 0.7f));
            if (!HasSegment(points.Count, i)) continue;

            Vector3 next = points[(i + 1) % points.Count].position;
            Handles.DrawAAPolyLine(lineWidth, point, next);
            if (isSelected) DrawArrow(point, next, color);
        }

        if (isSelected) DrawIndexLabels(points);
    }

    // 巡回する向きを、線の3/4の所の、小さな矢印で示す
    private static void DrawArrow(Vector3 from, Vector3 to, Color color)
    {
        Vector3 direction = to - from;
        if (direction.sqrMagnitude < 0.01f) return;

        Vector3 position = from + direction * 0.75f;
        Handles.color = color;
        Handles.ConeHandleCap(0, position, Quaternion.LookRotation(direction), GetRadius(position, 1.2f), EventType.Repaint);
    }

    private static void DrawIndexLabels(List<Transform> points)
    {
        for (int i = 0; i < points.Count; i++)
        {
            Handles.Label(points[i].position + Vector3.up * GetRadius(points[i].position, 1.0f) * 1.5f, (i + 1).ToString(), EditorStyles.boldLabel);
        }
    }

    // 選んだルートの線の途中に、点を足せる「+」(緑)を出す
    private static void DrawInsertMarkers(Transform selected)
    {
        List<Transform> points = GetPoints(selected);
        Handles.color = _insertColor;
        for (int i = 0; i < points.Count; i++)
        {
            if (!HasSegment(points.Count, i)) continue;

            Vector3 middle = (points[i].position + points[(i + 1) % points.Count].position) * 0.5f;
            DrawDisc(middle, GetRadius(middle, 0.5f) * 0.7f);
            Handles.Label(middle, "+", EditorStyles.boldLabel);
        }
    }

    // マウスが指している点・「+」を、黄色く大きく描く(Ctrlを押している間、点は赤=消す)
    private static void DrawHover()
    {
        Event e = Event.current;
        if (_hoverPoint != null)
        {
            bool willDelete = e.control || e.command;
            Handles.color = willDelete ? _deleteColor : _hoverColor;
            DrawDisc(_hoverPoint.position, GetRadius(_hoverPoint.position, 1.0f) * 1.6f);
            Handles.Label(_hoverPoint.position + Vector3.up * GetRadius(_hoverPoint.position, 1.0f) * 3.0f, willDelete ? "クリックで消す" : "ドラッグで動かす / Ctrl+クリックで消す", EditorStyles.boldLabel);
        }
        else if (_hoverInsertUnit != null)
        {
            Handles.color = _hoverColor;
            DrawDisc(_hoverInsertPosition, GetRadius(_hoverInsertPosition, 0.5f));
            Handles.Label(_hoverInsertPosition + Vector3.up * GetRadius(_hoverInsertPosition, 0.5f) * 2.0f, "クリックで点を足す(そのままドラッグで位置を決める)", EditorStyles.boldLabel);
        }
    }

    // 画面の方を向く円(上から見る円だと、横から見た時に、見えなくなるため)
    private static void DrawDisc(Vector3 position, float radius)
    {
        Handles.DrawSolidDisc(position, Camera.current != null ? -Camera.current.transform.forward : Vector3.up, radius);
    }

    // 点の半径(m)。近くでは最低限の大きさ、遠くでは、画面上で一定の大きさになるようにする
    private static float GetRadius(Vector3 position, float minimum)
    {
        return Mathf.Clamp(HandleUtility.GetHandleSize(position) * 0.07f, minimum, 8.0f);
    }
}
