using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;

/*
 * 巡回エディタのSceneビューの表示と操作
 * スポーン位置を選んでいる間、巡回パターンのルート・ポイント・悪人を描き、置く・動かす・選ぶ操作を受け付ける
 *
 * 制作者：　中出峻輔
 */

// ========================================
/*
 * メモ
 * ・表示(スポーン位置を選んでいる間だけ)
 *   ルートの線: NavMeshで実際に通る道をルートの色で描く。通れない区間は赤い直線
 *   ポイント: 番号付きの丸(選んでいるポイントは塗りつぶし)。やることがあれば番号の横に書く
 *   悪人: ポイント1に丸と向きの線、隊列で付いてくる人は小さな丸。プレビュー再生中は今の位置に描く
 *   選んでいない悪人のルートは薄く描く
 *   位置の基準が「路地裏」の時は、路地裏の枠と 縦0・縦1・横1 の目印を描く(Inspectorの数値の向きが分かるように)
 *   警察の巡回路(青)と、巡回路に近すぎる悪人(赤い丸と点線)を描く(CSED_VillainPoliceRoutes。ツールバーでオン・オフ)
 *   犯罪実行役: 黄色のひし形と向きの線、「実行役N 犯罪モーション」。運ぶ時は車の位置(四角・「車」)と点線で結ぶ
 *   見張る(巡回しない悪人)の実行役は、紫のひし形で「見張りN」
 *   プレビュー再生中は、運ぶ実行役が貨物と車を往復する(CSED_VillainPatrolPreview.EvaluateExecutor)
 * ・操作
 *   道具(巡回を置く / 巡回ポイントを置く / 実行役を置く / 見張りを置く)が押されている時だけ、Sceneビューのクリックで置く
 *   (押されていない時は普段どおりのUnityの操作)
 *     巡回を置く: クリックした地面(NavMeshの上)に巡回する悪人のルートを作る。置いた所がポイント1。置いたら「巡回ポイントを置く」に切り替わる
 *     巡回ポイントを置く: 選んでいる悪人のルートの最後にポイントを足す(悪人がいなければ巡回を置く)
 *     実行役を置く: クリックした地面に犯罪実行役を置く(スポーン位置の向きを向く。車の位置は前に5m)
 *     見張りを置く: クリックした地面に見張り(巡回しない悪人。犯罪モーションが「見張る」の実行役)を置く(スポーン位置の向きを向く)
 *     Escで道具を外す
 *   ポイント・悪人・線をクリックすると、その悪人(とポイント)を選ぶ。ポイントはドラッグで動かせる(地面の上を動く)
 *   実行役・車の位置もクリックで選び、ドラッグで動かせる(向き・犯罪モーションはInspectorで変える)
 *   変更はUndo(Ctrl+Z)できる
 * ・保存: シーン・プレハブを保存した時に、使っている巡回パターンのアセットも保存する
 */
// ========================================

[InitializeOnLoad]
public static class CSED_VillainPatrolSceneGUI
{
    private const float _pointRadius = 0.35f;
    private const float _villainRadius = 0.5f;
    private const float _followerRadius = 0.35f;
    private const float _lineWidth = 4f;
    private const float _lineHeight = 0.05f;           // 線を地面から浮かせる高さ(m。地面に埋もれないように)
    private const float _groundSampleRadius = 2f;      // クリックした地面の近くでNavMeshを探す半径(m)
    private const float _unselectedAlpha = 0.35f;      // 選んでいない悪人のルートの濃さ
    private static readonly int _placeControlHash = "VillainPatrolPlace".GetHashCode();
    private static readonly int _pointControlHash = "VillainPatrolPoint".GetHashCode();
    private static readonly int _lineControlHash = "VillainPatrolLine".GetHashCode();
    private static readonly int _executorControlHash = "VillainPatrolExecutor".GetHashCode();
    private static readonly int _carControlHash = "VillainPatrolCar".GetHashCode();
    private static readonly Color _executorColor = new Color(1f, 0.78f, 0.1f);   // 犯罪実行役の色
    private static readonly Color _guardColor = new Color(0.75f, 0.55f, 1f);     // 見張り(巡回しない悪人)の色
    private static readonly Color _alleyColor = new Color(0.35f, 0.85f, 1f, 0.9f);   // 路地裏の枠の色
    private const float _executorRadius = 0.55f;
    private const float _carRadius = 0.45f;
    private const float _unselectedExecutorAlpha = 0.6f;   // 選んでいない実行役の濃さ
    private const float _defaultCarryDistance = 5f;        // 実行役を置いた時の、車の位置までの距離(m。実行役の前)

    private static CS_VillainSpawnPoint _lastSpawnPoint;

    static CSED_VillainPatrolSceneGUI()
    {
        SceneView.duringSceneGui += OnSceneGUI;
        Selection.selectionChanged += HandleSelectionChanged;
        EditorApplication.update += UpdatePlayback;
        Undo.undoRedoPerformed += CSED_VillainPatrolEditorState.NotifyChanged;
        EditorSceneManager.sceneSaved += _ => SavePatterns();
        PrefabStage.prefabSaved += _ => SavePatterns();
    }

    // スポーン位置の選択が変わったら、選択・道具・再生を外す
    private static void HandleSelectionChanged()
    {
        CS_VillainSpawnPoint spawnPoint = CSED_VillainPatrolEditorState.GetSpawnPoint();
        if (spawnPoint == _lastSpawnPoint) return;

        _lastSpawnPoint = spawnPoint;
        CSED_VillainPatrolEditorState.Reset();

        // 真上から見ている時は、新しいスポーン位置に合わせ直す(スポーン位置以外を選んだら元の視点に戻す)
        if (CSED_VillainPatrolTopView.isActive)
        {
            if (spawnPoint != null) EditorApplication.delayCall += CSED_VillainPatrolTopView.Frame;
            else CSED_VillainPatrolTopView.Exit();
        }
    }

    // 再生中はSceneビューを描き直し続ける
    private static void UpdatePlayback()
    {
        if (!CSED_VillainPatrolEditorState.isPlaying) return;

        SceneView.RepaintAll();
        CSED_VillainPatrolOverlay.RepaintAll();
    }

    // シーン・プレハブの保存と一緒に、使っている巡回パターンのアセットを保存する
    private static void SavePatterns()
    {
        foreach (CS_VillainPatrolRoute route in Resources.FindObjectsOfTypeAll<CS_VillainPatrolRoute>())
        {
            if (route.pattern != null) AssetDatabase.SaveAssetIfDirty(route.pattern);
        }
    }

    private static void OnSceneGUI(SceneView sceneView)
    {
        CS_VillainSpawnPoint spawnPoint = CSED_VillainPatrolEditorState.GetSpawnPoint();
        if (spawnPoint == null) return;

        Event e = Event.current;
        if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape && CSED_VillainPatrolEditorState.tool != CSED_VillainPatrolEditorState.Tool.None)
        {
            CSED_VillainPatrolEditorState.tool = CSED_VillainPatrolEditorState.Tool.None;
            e.Use();
            return;
        }

        CS_VillainPatrolRoute route = spawnPoint.GetComponent<CS_VillainPatrolRoute>();
        CSO_VillainPatrolPattern pattern = route != null ? route.pattern : null;

        // 道具が押されている時は、何も無い所のクリックをこちらで受け取る(Unityの選択操作にしない)
        int placeControl = GUIUtility.GetControlID(_placeControlHash, FocusType.Passive);
        if (CSED_VillainPatrolEditorState.tool != CSED_VillainPatrolEditorState.Tool.None && e.type == EventType.Layout)
        {
            HandleUtility.AddDefaultControl(placeControl);
        }

        DrawAlley(spawnPoint);
        CSED_VillainPoliceRoutes.Draw(spawnPoint);

        if (pattern != null)
        {
            DrawAndHandleRoutes(route, pattern);
            DrawAndHandleExecutors(route, pattern);
        }

        if (CSED_VillainPatrolEditorState.tool != CSED_VillainPatrolEditorState.Tool.None
            && e.type == EventType.MouseDown && e.button == 0 && !e.alt
            && HandleUtility.nearestControl == placeControl)
        {
            if (TryGetGround(e.mousePosition, out Vector3 ground)) Place(spawnPoint, ground);
            e.Use();
        }
    }

    // ---- 置く ----

    private static void Place(CS_VillainSpawnPoint spawnPoint, Vector3 ground)
    {
        CS_VillainPatrolRoute route = CSED_VillainPatrolEditorState.EnsurePattern(spawnPoint);
        CSO_VillainPatrolPattern pattern = route.pattern;
        Vector3 local = route.ToLocal(ground);

        // 犯罪実行役・見張りを置く(スポーン位置の向きを向き、車の位置はその前)
        CSED_VillainPatrolEditorState.Tool tool = CSED_VillainPatrolEditorState.tool;
        if (tool == CSED_VillainPatrolEditorState.Tool.PlaceExecutor || tool == CSED_VillainPatrolEditorState.Tool.PlaceGuard)
        {
            bool isGuard = tool == CSED_VillainPatrolEditorState.Tool.PlaceGuard;
            Undo.RecordObject(pattern, isGuard ? "見張りを置く" : "犯罪実行役を置く");
            pattern.executors.Add(new CSO_VillainPatrolPattern.Executor(local, local + Vector3.forward * _defaultCarryDistance,
                isGuard ? CSE_VillainCrimeMotion.Guard : CSE_VillainCrimeMotion.Auto));
            CSED_VillainPatrolEditorState.MarkPatternDirty(route);
            CSED_VillainPatrolEditorState.SelectExecutor(pattern.executors.Count - 1);
            return;
        }

        bool hasSelectedRoute = CSED_VillainPatrolEditorState.selectedRoute >= 0 && CSED_VillainPatrolEditorState.selectedRoute < pattern.routes.Count;
        if (CSED_VillainPatrolEditorState.tool == CSED_VillainPatrolEditorState.Tool.PlacePoint && hasSelectedRoute)
        {
            Undo.RecordObject(pattern, "巡回のポイントを置く");
            List<CSO_VillainPatrolPattern.Point> points = pattern.routes[CSED_VillainPatrolEditorState.selectedRoute].points;
            points.Add(new CSO_VillainPatrolPattern.Point(local));
            CSED_VillainPatrolEditorState.MarkPatternDirty(route);
            CSED_VillainPatrolEditorState.Select(CSED_VillainPatrolEditorState.selectedRoute, points.Count - 1);
            return;
        }

        // 巡回を置く(巡回ポイントを置く時に悪人がいなければ、ここも巡回を置く)。置いた所がポイント1
        Undo.RecordObject(pattern, "巡回の悪人を置く");
        Color color = CSO_VillainPatrolPattern.palette[pattern.routes.Count % CSO_VillainPatrolPattern.palette.Length];
        pattern.routes.Add(new CSO_VillainPatrolPattern.Route(color, local));
        CSED_VillainPatrolEditorState.MarkPatternDirty(route);
        CSED_VillainPatrolEditorState.Select(pattern.routes.Count - 1, 0);
        CSED_VillainPatrolEditorState.tool = CSED_VillainPatrolEditorState.Tool.PlacePoint;
    }

    // マウスの下の地面(NavMeshの上に合わせる)。地面が無ければスポーン位置の高さの水平面
    private static bool TryGetGround(Vector2 mousePosition, out Vector3 ground)
    {
        if (!HandleUtility.PlaceObject(mousePosition, out ground, out _))
        {
            Ray ray = HandleUtility.GUIPointToWorldRay(mousePosition);
            Plane plane = new Plane(Vector3.up, CSED_VillainPatrolEditorState.GetSpawnPoint().transform.position);
            if (!plane.Raycast(ray, out float distance)) return false;
            ground = ray.GetPoint(distance);
        }

        if (NavMesh.SamplePosition(ground, out NavMeshHit hit, _groundSampleRadius, NavMesh.AllAreas)) ground = hit.position;
        return true;
    }

    // ---- 描く・選ぶ・動かす ----

    private static void DrawAndHandleRoutes(CS_VillainPatrolRoute route, CSO_VillainPatrolPattern pattern)
    {
        // 選んでいる悪人を最後に描く(上に重ねる)
        int selected = CSED_VillainPatrolEditorState.selectedRoute;
        for (int i = 0; i < pattern.routes.Count; i++)
        {
            if (i != selected) DrawAndHandleRoute(route, pattern, i);
        }
        if (selected >= 0 && selected < pattern.routes.Count) DrawAndHandleRoute(route, pattern, selected);
    }

    private static void DrawAndHandleRoute(CS_VillainPatrolRoute owner, CSO_VillainPatrolPattern pattern, int routeIndex)
    {
        CSO_VillainPatrolPattern.Route route = pattern.routes[routeIndex];
        if (route.points.Count == 0) return;

        bool isSelected = routeIndex == CSED_VillainPatrolEditorState.selectedRoute;
        Color color = route.color;
        color.a = isSelected ? 1f : _unselectedAlpha;
        Vector3[] points = CSED_VillainPatrolPreview.GetPointPositions(owner, route);

        HandleLines(owner, route, routeIndex, points, color);
        for (int i = 0; i < points.Length; i++)
        {
            HandlePoint(owner, pattern, routeIndex, i, points[i], color, isSelected);
        }
        DrawVillain(owner, route, color);
    }

    // ルートの線(NavMeshで通る道。通れない区間は赤)。線をクリックすると、その悪人を選ぶ
    private static void HandleLines(CS_VillainPatrolRoute owner, CSO_VillainPatrolPattern.Route route, int routeIndex, Vector3[] points, Color color)
    {
        if (points.Length < 2) return;

        Event e = Event.current;
        int control = GUIUtility.GetControlID(_lineControlHash, FocusType.Passive);
        List<Vector3> all = new List<Vector3>();

        int count = route.loopMode == CSE_VillainPatrolLoopMode.Loop && points.Length > 2 ? points.Length : points.Length - 1;
        for (int i = 0; i < count; i++)
        {
            CSED_VillainPatrolPreview.Leg leg = CSED_VillainPatrolPreview.CalculateLeg(points[i], points[(i + 1) % points.Length]);
            Vector3[] corners = Lift(leg.corners);
            all.AddRange(corners);

            if (e.type != EventType.Repaint) continue;
            Color lineColor = leg.isBlocked ? new Color(1f, 0.15f, 0.15f, color.a) : color;
            Handles.color = lineColor;
            if (leg.isBlocked) Handles.DrawDottedLine(corners[0], corners[corners.Length - 1], 4f);
            Handles.DrawAAPolyLine(_lineWidth, corners);
        }

        if (e.type == EventType.Layout) HandleUtility.AddControl(control, HandleUtility.DistanceToPolyLine(all.ToArray()));
        if (e.type == EventType.MouseDown && e.button == 0 && !e.alt && HandleUtility.nearestControl == control)
        {
            CSED_VillainPatrolEditorState.Select(routeIndex, -1);
            e.Use();
        }
    }

    // ポイント(番号付きの丸)。クリックで選び、ドラッグで地面の上を動かす
    private static void HandlePoint(CS_VillainPatrolRoute owner, CSO_VillainPatrolPattern pattern, int routeIndex, int pointIndex, Vector3 position, Color color, bool isRouteSelected)
    {
        Event e = Event.current;
        int control = GUIUtility.GetControlID(_pointControlHash, FocusType.Passive);
        float size = HandleUtility.GetHandleSize(position) * 0.1f;
        float radius = Mathf.Max(_pointRadius, size);

        switch (e.GetTypeForControl(control))
        {
            case EventType.Layout:
                HandleUtility.AddControl(control, HandleUtility.DistanceToCircle(position, radius));
                break;

            case EventType.MouseDown:
                if (e.button != 0 || e.alt || HandleUtility.nearestControl != control) break;
                GUIUtility.hotControl = control;
                Undo.RecordObject(pattern, "巡回のポイントを動かす");
                CSED_VillainPatrolEditorState.Select(routeIndex, pointIndex);
                e.Use();
                break;

            case EventType.MouseDrag:
                if (GUIUtility.hotControl != control) break;
                if (TryGetGround(e.mousePosition, out Vector3 ground))
                {
                    pattern.routes[routeIndex].points[pointIndex].localPosition = owner.ToLocal(ground);
                    CSED_VillainPatrolEditorState.MarkPatternDirty(owner);
                }
                e.Use();
                break;

            case EventType.MouseUp:
                if (GUIUtility.hotControl != control) break;
                GUIUtility.hotControl = 0;
                CSED_VillainPatrolEditorState.NotifyChanged();
                e.Use();
                break;

            case EventType.Repaint:
                bool isSelected = isRouteSelected && pointIndex == CSED_VillainPatrolEditorState.selectedPoint;
                Vector3 lifted = position + Vector3.up * _lineHeight;
                Handles.color = isSelected ? color : new Color(0.12f, 0.12f, 0.12f, color.a);
                Handles.DrawSolidDisc(lifted, Vector3.up, radius);
                Handles.color = color;
                Handles.DrawWireDisc(lifted, Vector3.up, radius, pointIndex == 0 ? 3f : 2f);
                Handles.Label(lifted, GetPointLabel(pattern.routes[routeIndex].points[pointIndex], pointIndex), GetLabelStyle(color));
                break;
        }
    }

    // ---- 路地裏 ----

    // 位置の基準が「路地裏」の時、路地裏の枠と、縦・横の向きの目印を描く
    private static void DrawAlley(CS_VillainSpawnPoint spawnPoint)
    {
        if (Event.current.type != EventType.Repaint) return;
        if (CSED_VillainPatrolEditorState.positionBasis != CSED_VillainPatrolEditorState.PositionBasis.Alley) return;
        if (!CSED_VillainPatrolAlley.TryGet(spawnPoint, out CSED_VillainPatrolAlley alley)) return;

        Vector3 up = Vector3.up * _lineHeight;
        Vector3 corner0 = alley.origin + up;
        Vector3 cornerLength = corner0 + alley.length;
        Vector3 cornerWidth = corner0 + alley.width;
        Vector3 cornerFar = cornerLength + alley.width;

        Handles.color = _alleyColor;
        Handles.DrawAAPolyLine(2f, corner0, cornerLength, cornerFar, cornerWidth, corner0);
        Handles.DrawDottedLine(corner0 + alley.width * 0.5f, cornerLength + alley.width * 0.5f, 4f);   // 縦の中心線

        GUIStyle style = GetLabelStyle(_alleyColor);
        Handles.Label(corner0, "縦0・横0", style);
        Handles.Label(cornerLength, "縦1", style);
        Handles.Label(cornerWidth, "横1", style);
    }

    // ---- 犯罪実行役 ----

    private static void DrawAndHandleExecutors(CS_VillainPatrolRoute owner, CSO_VillainPatrolPattern pattern)
    {
        for (int i = 0; i < pattern.executors.Count; i++)
        {
            DrawAndHandleExecutor(owner, pattern, i);
        }
    }

    // 実行役(ひし形)と、運ぶ時の車の位置(四角)。再生中は今の位置に体を描く
    private static void DrawAndHandleExecutor(CS_VillainPatrolRoute owner, CSO_VillainPatrolPattern pattern, int executorIndex)
    {
        bool isSelected = executorIndex == CSED_VillainPatrolEditorState.selectedExecutor;
        CSE_VillainCrimeMotion setting = pattern.executors[executorIndex].motion;
        Color color = setting == CSE_VillainCrimeMotion.Guard ? _guardColor : _executorColor;
        color.a = isSelected ? 1f : _unselectedExecutorAlpha;

        CSE_VillainCrimeMotion motion = owner.GetExecutorMotion(executorIndex);
        string motionName = setting == CSE_VillainCrimeMotion.Auto
            ? $"{CSED_VillainPatrolLabels.GetCrimeMotionName(setting)}({CSED_VillainPatrolLabels.GetCrimeMotionName(motion)})"
            : CSED_VillainPatrolLabels.GetCrimeMotionName(motion);
        Vector3 position = owner.GetExecutorPosition(executorIndex);

        if (motion == CSE_VillainCrimeMotion.Carry)
        {
            Vector3 car = owner.GetExecutorCarryPosition(executorIndex);
            if (Event.current.type == EventType.Repaint)
            {
                Handles.color = color;
                Handles.DrawDottedLine(position + Vector3.up * _lineHeight, car + Vector3.up * _lineHeight, 4f);
            }
            HandleExecutorHandle(owner, pattern, executorIndex, true, car, _carRadius, color, isSelected, "車");
        }
        HandleExecutorHandle(owner, pattern, executorIndex, false, position, _executorRadius, color, isSelected,
            $"{CSED_VillainPatrolLabels.GetExecutorName(executorIndex, setting)} {motionName}");

        if (Event.current.type != EventType.Repaint) return;

        if (CSED_VillainPatrolEditorState.isPlaying)
        {
            CSED_VillainPatrolPreview.Pose pose = CSED_VillainPatrolPreview.EvaluateExecutor(owner, executorIndex, CSED_VillainPatrolEditorState.playTime);
            DrawBody(pose.position, pose.yaw, _villainRadius, color, true);
            if (!string.IsNullOrEmpty(pose.label)) Handles.Label(pose.position + Vector3.up * 1.2f, pose.label, GetLabelStyle(color));
            return;
        }

        // 止まっている時は、向きの線を描く
        Vector3 lifted = position + Vector3.up * (_lineHeight * 2f);
        Vector3 forward = owner.GetExecutorRotation(executorIndex) * Vector3.forward;
        Handles.color = new Color(1f, 1f, 1f, color.a);
        Handles.DrawAAPolyLine(3f, lifted, lifted + forward * _executorRadius * 2.2f);
    }

    // 実行役・車の位置の印。クリックで選び、ドラッグで地面の上を動かす
    private static void HandleExecutorHandle(CS_VillainPatrolRoute owner, CSO_VillainPatrolPattern pattern, int executorIndex, bool isCar,
        Vector3 position, float baseRadius, Color color, bool isSelected, string label)
    {
        Event e = Event.current;
        int control = GUIUtility.GetControlID(isCar ? _carControlHash : _executorControlHash, FocusType.Passive);
        float radius = Mathf.Max(baseRadius, HandleUtility.GetHandleSize(position) * 0.1f);

        switch (e.GetTypeForControl(control))
        {
            case EventType.Layout:
                HandleUtility.AddControl(control, HandleUtility.DistanceToCircle(position, radius));
                break;

            case EventType.MouseDown:
                if (e.button != 0 || e.alt || HandleUtility.nearestControl != control) break;
                GUIUtility.hotControl = control;
                Undo.RecordObject(pattern, isCar ? "車の位置を動かす" : "犯罪実行役を動かす");
                CSED_VillainPatrolEditorState.SelectExecutor(executorIndex);
                e.Use();
                break;

            case EventType.MouseDrag:
                if (GUIUtility.hotControl != control) break;
                if (TryGetGround(e.mousePosition, out Vector3 ground))
                {
                    CSO_VillainPatrolPattern.Executor executor = pattern.executors[executorIndex];
                    if (isCar) executor.carryLocalPosition = owner.ToLocal(ground);
                    else executor.localPosition = owner.ToLocal(ground);
                    CSED_VillainPatrolEditorState.MarkPatternDirty(owner);
                }
                e.Use();
                break;

            case EventType.MouseUp:
                if (GUIUtility.hotControl != control) break;
                GUIUtility.hotControl = 0;
                CSED_VillainPatrolEditorState.NotifyChanged();
                e.Use();
                break;

            case EventType.Repaint:
                Vector3 lifted = position + Vector3.up * _lineHeight;
                Vector3[] shape = GetMarkerShape(lifted, radius, isCar);
                Handles.color = isSelected ? color : new Color(0.12f, 0.12f, 0.12f, color.a);
                Handles.DrawAAConvexPolygon(shape);
                Handles.color = color;
                Handles.DrawAAPolyLine(isSelected ? 3f : 2f, shape[0], shape[1], shape[2], shape[3], shape[0]);
                Handles.Label(lifted, label, GetLabelStyle(color));
                break;
        }
    }

    // 実行役はひし形、車の位置は四角
    private static Vector3[] GetMarkerShape(Vector3 center, float radius, bool isSquare)
    {
        Vector3[] shape = new Vector3[4];
        for (int i = 0; i < 4; i++)
        {
            float angle = (isSquare ? 45f : 0f) + 90f * i;
            shape[i] = center + Quaternion.Euler(0f, angle, 0f) * Vector3.forward * radius;
        }
        return shape;
    }

    // 悪人(ポイント1、再生中は今の位置)と、隊列で付いてくる人
    private static void DrawVillain(CS_VillainPatrolRoute owner, CSO_VillainPatrolPattern.Route route, Color color)
    {
        if (Event.current.type != EventType.Repaint) return;

        // 止まっている時は、湧いた時の並び(ポイント1に最初の向きで。付いてくる人はルートを逆にたどった所)を描く
        bool isPlaying = CSED_VillainPatrolEditorState.isPlaying;
        CSED_VillainPatrolPreview.Pose pose = CSED_VillainPatrolPreview.Evaluate(owner, route, isPlaying ? CSED_VillainPatrolEditorState.playTime : 0f);
        if (!isPlaying)
        {
            pose.position = owner.GetPointWorldPosition(route, 0);
            pose.yaw = owner.GetStartRotation(route).eulerAngles.y;
        }

        DrawBody(pose.position, pose.yaw, _villainRadius, color, true);
        if (CSED_VillainPatrolEditorState.isPlaying && !string.IsNullOrEmpty(pose.label))
        {
            Handles.Label(pose.position + Vector3.up * 1.2f, pose.label, GetLabelStyle(color));
        }

        for (int i = 0; i < route.formation.followerCount; i++)
        {
            Vector3 follower = CSED_VillainPatrolPreview.GetFollowerPosition(route, pose, i, out float followerYaw);
            DrawBody(follower, followerYaw, _followerRadius, color, false);
        }
    }

    private static void DrawBody(Vector3 position, float yaw, float radius, Color color, bool isLeader)
    {
        Vector3 lifted = position + Vector3.up * (_lineHeight * 2f);
        Vector3 forward = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;

        Handles.color = new Color(color.r, color.g, color.b, color.a * (isLeader ? 0.85f : 0.5f));
        Handles.DrawSolidDisc(lifted, Vector3.up, radius);
        Handles.color = new Color(1f, 1f, 1f, color.a);
        Handles.DrawAAPolyLine(3f, lifted, lifted + forward * radius * 1.8f);
    }

    // 番号と、やることの短い説明(例: 「2 見回し・停止」)
    private static string GetPointLabel(CSO_VillainPatrolPattern.Point point, int pointIndex)
    {
        string label = pointIndex == 0 ? "1 スタート" : (pointIndex + 1).ToString();
        if (point.actions.Count == 0) return label;

        List<string> names = new List<string>();
        foreach (CSO_VillainPatrolPattern.Action action in point.actions)
        {
            names.Add(CSED_VillainPatrolLabels.GetActionName(action.type));
        }
        return label + " " + string.Join("・", names);
    }

    private static GUIStyle GetLabelStyle(Color color)
    {
        GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
        style.normal.textColor = new Color(color.r, color.g, color.b, Mathf.Max(0.6f, color.a));
        style.contentOffset = new Vector2(12f, -8f);
        return style;
    }

    private static Vector3[] Lift(Vector3[] corners)
    {
        Vector3[] lifted = new Vector3[corners.Length];
        for (int i = 0; i < corners.Length; i++)
        {
            lifted[i] = corners[i] + Vector3.up * _lineHeight;
        }
        return lifted;
    }
}
