/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-11-16 | 初回作成
 * 2026-12-04 | 防犯カメラを置けるようにした
 * 2026-12-06 | 防犯カメラの視線の動き(範囲を塗りつぶす・ルート)を選べるようにした
 * 2026-12-09 | 置いてある警察・ドローンの巡回ポイントを直せるようにした(調整)
 * 2026-12-11 | 広告ドローンの次の点の表示を、広告ドローンの高さのそろえ方に合わせた(秋野翔太)
 * 2026-12-14 | 道具の整理に合わせて、表示名を変えた
 * 2026-12-14 | 悪人の予告の区域を、今の区域分けに合わせた
 * 2026-12-16 | ホログラム広告の配置を追加
 * 2026-12-16 | SAObjectの予告を、プレハブの着く高さに合わせた
 * 2026-12-17 | 「調整」の表示に、ホログラム広告を足した
 * 2026-12-17 | 広告ドローンの予告に、制御点の高さと大きさを出すようにした
 * ================================================ */

using UnityEditor;
using UnityEngine;

/// <summary>
/// 配置ツールの、Sceneビューでの表示と操作(マウスの位置の予告・クリックで置く・クリックで消す)
/// 道具が選ばれている間だけ、何も無い所のクリックを、このツールが受け取る(Unityの選択操作にならない)
/// 操作: 左クリック = 置く(消す) / Esc = 道具を外す(作業中は、取り消し・確定) / Enter = 巡回ポイントの確定
/// 置き方の種類: 1クリック(SAオブジェクト・グラップル・悪人) / 続けてクリック(広告ドローン・警察・ドローン。Enterで確定) / 2クリック(レーザー) / 壁をクリックしてから床を続けてクリック(防犯カメラ。Enterで確定)
/// 調整: 置いてある巡回ポイントを、ドラッグで動かす・「+」で足す・Ctrl+クリックで消す(CSED_PlacementRouteEdit)。ホログラム広告は、クリックして選び、ハンドルで直す(CSED_PlacementHologramEdit)
/// </summary>
[InitializeOnLoad]
public static class CSED_PlacementSceneGUI
{
    private static readonly int _controlHash = "Placement".GetHashCode();
    private const float _minUpNormal = 0.5f;            // これより傾いた面(壁など)には、SAオブジェクト・セキュリティーライトなどを置かない(法線の上向き成分)
    private const float _pickPixels = 28.0f;            // 消す時に、見えない物を選べる、マウスからの距離(ピクセル)
    private static readonly Color _okColor = new Color(0.3f, 0.9f, 1.0f);
    private static readonly Color _ngColor = new Color(1.0f, 0.3f, 0.3f);
    private static readonly Color _reachColor = new Color(1.0f, 0.8f, 0.2f);
    private static readonly Color _pathColor = new Color(0.4f, 1.0f, 0.5f);

    static CSED_PlacementSceneGUI()
    {
        SceneView.duringSceneGui += OnSceneGUI;
    }

    private static void OnSceneGUI(SceneView sceneView)
    {
        CSED_PlacementState.Tool tool = CSED_PlacementState.tool;
        if (tool == CSED_PlacementState.Tool.None) return;

        Event e = Event.current;
        int controlId = GUIUtility.GetControlID(_controlHash, FocusType.Passive);
        if (e.type == EventType.Layout) HandleUtility.AddDefaultControl(controlId);

        DrawHud(tool);
        // 悪人・警察・ドローンの分布(足りている所・過疎の所)を、色で重ねる
        if (tool == CSED_PlacementState.Tool.Villain) CSED_PlacementOverlay.Draw(CSED_PlacementOverlay.Kind.Villain);
        else if (tool == CSED_PlacementState.Tool.Police) CSED_PlacementOverlay.Draw(CSED_PlacementOverlay.Kind.Police);
        else if (tool == CSED_PlacementState.Tool.Drone) CSED_PlacementOverlay.Draw(CSED_PlacementOverlay.Kind.Drone);
        if (HandleKeys(e)) return;

        DrawWorking();

        bool clicked = e.type == EventType.MouseDown && e.button == 0 && !e.alt && HandleUtility.nearestControl == controlId;
        if (tool == CSED_PlacementState.Tool.Delete)
        {
            HandleDelete(e, clicked);
        }
        else if (tool == CSED_PlacementState.Tool.EditRoute)
        {
            CSED_PlacementRouteEdit.Handle(e, controlId, clicked);
        }
        else if (tool == CSED_PlacementState.Tool.Laser && CSED_PlacementState.activeLaser != null)
        {
            HandleLaserRotation(e, clicked);
        }
        else if (CSED_PlacementBuilder.TryRaycast(e.mousePosition, out RaycastHit hit))
        {
            bool placeable = CanPlace(tool, hit);
            DrawPreview(tool, hit, placeable);
            if (clicked && placeable) Place(tool, hit, sceneView);
        }

        if (clicked) e.Use();
        if (e.type == EventType.MouseMove) sceneView.Repaint();
    }

    // ---- キー ----

    /// <summary>
    /// Esc(取り消し・確定・道具を外す)と Enter(確定)を受け取るメソッド
    /// </summary>
    /// <returns>この回の処理を終えるか</returns>
    private static bool HandleKeys(Event e)
    {
        if (e.type != EventType.KeyDown) return false;

        if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
        {
            FinishPath();
            e.Use();
            return false;
        }

        if (e.keyCode != KeyCode.Escape) return false;

        if (CSED_PlacementState.hasPendingStart)
        {
            CSED_PlacementState.hasPendingStart = false;
        }
        else if (CSED_PlacementState.activeLaser != null)
        {
            // 棒の向きを決めている途中のEscは、標準の向き(往復する向きに直角)に戻して終える
            CSED_PlacementBuilder.SetLaserBeamDirection(CSED_PlacementState.activeLaser, CSED_PlacementState.laserTravel, CSED_PlacementBuilder.GetDefaultBeamDirection(CSED_PlacementState.laserTravel));
            CSED_PlacementState.activeLaser = null;
        }
        else if (CSED_PlacementState.activeFollower != null || CSED_PlacementState.activeSquad != null || CSED_PlacementState.activeDrone != null || CSED_PlacementState.activeLight != null || CSED_PlacementState.activeCamera != null)
        {
            FinishPath();
        }
        else
        {
            CSED_PlacementState.tool = CSED_PlacementState.Tool.None;
            EditorWindow.focusedWindow?.Repaint();
        }
        SceneView.RepaintAll();
        e.Use();
        return true;
    }

    /// <summary>
    /// 巡回ポイントを足すのを終える(確定する)メソッド(広告ドローン・警察のグループ・巡回ドローン・セキュリティーライト・防犯カメラ)
    /// </summary>
    public static void FinishPath()
    {
        if (CSED_PlacementState.activeFollower != null)
        {
            if (CSED_PlacementBuilder.CountMovingPoints(CSED_PlacementState.activeFollower) < 2) Debug.LogWarning("CSED_PlacementSceneGUI: 広告ドローンの制御点が1つだけです(2つ以上ないと動きません)");
        }
        else if (CSED_PlacementState.activeSquad != null)
        {
            if (CSED_PlacementBuilder.CountPoints(CSED_PlacementState.activeSquad.transform) < 3) Debug.LogWarning("CSED_PlacementSceneGUI: 警察の巡回ポイントが3つ未満です(3つ以上を、周回するルートにしてください)");
        }
        else if (CSED_PlacementState.activeDrone != null)
        {
            if (CSED_PlacementBuilder.CountPoints(CSED_PlacementState.activeDrone.transform) < 3) Debug.LogWarning("CSED_PlacementSceneGUI: ドローンの巡回ポイントが3つ未満です(3つ以上を、周回するルートにしてください)");
        }
        else if (CSED_PlacementState.activeLight != null)
        {
            if (CSED_PlacementBuilder.CountPoints(CSED_PlacementState.activeLight.transform.Find(CS_SecurityLight.routeRootName)) < 2) Debug.LogWarning("CSED_PlacementSceneGUI: ライトの経路の点が1つだけです(2つ以上ないと、その場から動きません)");
        }
        else if (CSED_PlacementState.activeCamera != null)
        {
            if (CSED_PlacementBuilder.CountPoints(CSED_PlacementState.activeCamera.transform.Find(CS_SecurityCamera.routeRootName)) == 1) Debug.LogWarning("CSED_PlacementSceneGUI: カメラの視線の点が1つだけです(2つ以上で、ルートとして使います。1つだけなら、正面の先を左右に往復します)");
        }

        CSED_PlacementState.activeFollower = null;
        CSED_PlacementState.activeSquad = null;
        CSED_PlacementState.activeDrone = null;
        CSED_PlacementState.activeLight = null;
        CSED_PlacementState.activeCamera = null;
        CSED_PlacementState.activeLaser = null;
        SceneView.RepaintAll();
    }

    // ---- 置く ----

    private static bool CanPlace(CSED_PlacementState.Tool tool, RaycastHit hit)
    {
        switch (tool)
        {
            case CSED_PlacementState.Tool.SaObject:
            case CSED_PlacementState.Tool.Villain:
            case CSED_PlacementState.Tool.Laser:
            case CSED_PlacementState.Tool.Light:
                return hit.normal.y >= _minUpNormal;
            case CSED_PlacementState.Tool.Camera:
                // 1回目は壁(傾きが小さい面)、続く視線の点は、視線を動かせる範囲の中の床
                if (CSED_PlacementState.activeCamera == null) return Mathf.Abs(hit.normal.y) < _minUpNormal;
                return hit.normal.y >= _minUpNormal && CSED_PlacementBuilder.IsInCameraRange(CSED_PlacementState.activeCamera, hit.point);
            default:
                return true;
        }
    }

    private static void Place(CSED_PlacementState.Tool tool, RaycastHit hit, SceneView sceneView)
    {
        switch (tool)
        {
            case CSED_PlacementState.Tool.SaObject:
                CSED_PlacementBuilder.PlaceSaObject(hit.point);
                break;
            case CSED_PlacementState.Tool.Grapple:
                CSED_PlacementBuilder.PlaceGrapple(hit.point, sceneView.camera.transform.position);
                break;
            case CSED_PlacementState.Tool.Moving:
                if (CSED_PlacementState.activeFollower == null) CSED_PlacementState.activeFollower = CSED_PlacementBuilder.BeginMoving(hit.point);
                else CSED_PlacementBuilder.AddMovingPoint(CSED_PlacementState.activeFollower, hit.point);
                break;
            case CSED_PlacementState.Tool.Hologram:
                CSED_PlacementBuilder.PlaceHologram(hit.point, hit.normal, sceneView.camera.transform.position);
                break;
            case CSED_PlacementState.Tool.Villain:
                // 置いた後は、既存の巡回エディタへ引き継ぐ(続けてクリックして、巡回ポイントを足す)
                CSED_PlacementBuilder.PlaceVillain(hit.point);
                CSED_PlacementState.tool = CSED_PlacementState.Tool.None;
                EditorWindow.focusedWindow?.Repaint();
                break;
            case CSED_PlacementState.Tool.Police:
                if (CSED_PlacementState.activeSquad == null) CSED_PlacementState.activeSquad = CSED_PlacementBuilder.BeginSquad(hit.point);
                else CSED_PlacementBuilder.AddSquadPoint(CSED_PlacementState.activeSquad, hit.point);
                break;
            case CSED_PlacementState.Tool.Drone:
                if (CSED_PlacementState.activeDrone == null) CSED_PlacementState.activeDrone = CSED_PlacementBuilder.BeginDrone(hit.point);
                else CSED_PlacementBuilder.AddDronePoint(CSED_PlacementState.activeDrone, hit.point);
                break;
            case CSED_PlacementState.Tool.Laser:
                PlaceLine(hit.point);
                break;
            case CSED_PlacementState.Tool.Light:
                if (CSED_PlacementState.activeLight == null) CSED_PlacementState.activeLight = CSED_PlacementBuilder.BeginLight(hit.point);
                else CSED_PlacementBuilder.AddLightPoint(CSED_PlacementState.activeLight, hit.point);
                break;
            case CSED_PlacementState.Tool.Camera:
                if (CSED_PlacementState.activeCamera != null)
                {
                    CSED_PlacementBuilder.AddCameraPoint(CSED_PlacementState.activeCamera, hit.point);
                    break;
                }

                // 範囲を塗りつぶす動きは、置いたら終わり(続けて視線の点を足すのは、ルートの動きの時だけ)
                CS_SecurityCamera placed = CSED_PlacementBuilder.BeginCamera(hit.point, hit.normal);
                if (CSED_PlacementState.cameraMode == CS_SecurityCamera.GazeMode.Path) CSED_PlacementState.activeCamera = placed;
                break;
        }
        sceneView.Repaint();
    }

    // 置いた直後の、レーザーの棒の向きを、マウスの位置で決める(クリックで確定。Shiftを押している間は、15度刻み)
    // 回す軸は、Y(縦軸: 水平に回す)・Z(往復する向きの軸: 棒を立てる)のキー、またはウィンドウで切り替える
    private static void HandleLaserRotation(Event e, bool clicked)
    {
        GameObject laser = CSED_PlacementState.activeLaser;
        Vector3 center = laser.transform.position;
        Vector3 travel = CSED_PlacementState.laserTravel;
        Vector3 defaultBeam = CSED_PlacementBuilder.GetDefaultBeamDirection(travel);

        if (e.type == EventType.KeyDown && (e.keyCode == KeyCode.Y || e.keyCode == KeyCode.Z))
        {
            CSED_PlacementState.laserAxis = e.keyCode == KeyCode.Y ? CSED_PlacementState.LaserAxis.Vertical : CSED_PlacementState.LaserAxis.Travel;
            CSED_PlacementBuilder.SetLaserBeamDirection(laser, travel, defaultBeam);   // 軸を変えたら、いったん標準の向きから
            EditorWindow.focusedWindow?.Repaint();
            e.Use();
            return;
        }

        bool turn = e.type == EventType.MouseMove || e.type == EventType.MouseDrag || e.type == EventType.MouseDown;
        if (turn && CSED_PlacementState.laserAxis == CSED_PlacementState.LaserAxis.Vertical)
        {
            if (CSED_PlacementBuilder.TryRaycast(e.mousePosition, out RaycastHit hit))
            {
                Vector3 beam = Vector3.ProjectOnPlane(hit.point - center, Vector3.up);
                if (beam.sqrMagnitude >= 0.25f)
                {
                    beam.Normalize();
                    if (e.shift)
                    {
                        float snapped = Mathf.Round(Vector3.SignedAngle(defaultBeam, beam, Vector3.up) / 15.0f) * 15.0f;
                        beam = Quaternion.AngleAxis(snapped, Vector3.up) * defaultBeam;
                    }
                    CSED_PlacementBuilder.SetLaserBeamDirection(laser, travel, beam);
                }
            }
        }
        else if (turn)
        {
            // 往復する向きに直角な、レーザーの中心を通る面と、マウスの光線が交わる点の方向へ、棒を向ける(空中でもよい)
            Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            Plane plane = new Plane(travel, center);
            if (plane.Raycast(ray, out float distance))
            {
                Vector3 offset = ray.GetPoint(distance) - center;
                if (offset.sqrMagnitude >= 0.04f)
                {
                    float degrees = Mathf.Atan2(Vector3.Dot(offset, Vector3.up), Vector3.Dot(offset, defaultBeam)) * Mathf.Rad2Deg;
                    if (e.shift) degrees = Mathf.Round(degrees / 15.0f) * 15.0f;
                    CSED_PlacementBuilder.SetLaserRoll(laser, travel, degrees);
                }
            }
        }

        if (e.type == EventType.Repaint) DrawLaserRotation(laser, defaultBeam);
        if (clicked)
        {
            CSED_PlacementState.activeLaser = null;
            SceneView.RepaintAll();
        }
        if (e.type == EventType.MouseMove) SceneView.RepaintAll();
    }

    // 棒の向きの予告(棒の両端を結ぶ線と、標準の向きからの角度)を描く
    private static void DrawLaserRotation(GameObject laser, Vector3 defaultBeam)
    {
        CS_SecurityLaser script = laser.GetComponent<CS_SecurityLaser>();
        float length = script != null ? new SerializedObject(script).FindProperty("_beamLength").floatValue : 6.0f;
        Vector3 center = laser.transform.position;
        Vector3 beam = laser.transform.right.normalized;
        bool roll = CSED_PlacementState.laserAxis == CSED_PlacementState.LaserAxis.Travel;

        Handles.color = _okColor;
        Handles.DrawLine(center - beam * (length * 0.5f), center + beam * (length * 0.5f), 5.0f);
        Handles.DrawWireDisc(center, roll ? CSED_PlacementState.laserTravel : Vector3.up, 0.6f);
        Handles.color = _pathColor;
        Handles.DrawDottedLine(center, center + CSED_PlacementState.laserTravel * 4.0f, 3.0f);
        float angle = roll ? Vector3.SignedAngle(defaultBeam, beam, CSED_PlacementState.laserTravel) : Vector3.SignedAngle(defaultBeam, beam, Vector3.up);
        string axisName = roll ? "往復する向きの軸(棒を立てる)" : "縦軸(水平に回す)";
        Handles.Label(center + Vector3.up * 1.5f, $"回す軸: {axisName} / 標準から {angle:F0}度\n(クリックで確定 / Y: 縦軸 / Z: 往復する向きの軸 / Shift: 15度刻み / Esc: 標準に戻す)");
    }

    // レーザー: 1回目のクリックで始点、2回目のクリックで終点を決めて置き、続けて、棒の向きを決める(3回目のクリックで確定)
    private static void PlaceLine(Vector3 point)
    {
        if (!CSED_PlacementState.hasPendingStart)
        {
            CSED_PlacementState.pendingStart = point;
            CSED_PlacementState.hasPendingStart = true;
            return;
        }

        Vector3 start = CSED_PlacementState.pendingStart;
        CSED_PlacementState.hasPendingStart = false;
        GameObject laser = CSED_PlacementBuilder.PlaceLaser(start, point);
        if (laser == null) return;

        CSED_PlacementState.activeLaser = laser;
        CSED_PlacementState.laserTravel = Vector3.ProjectOnPlane(point - start, Vector3.up).normalized;
    }

    // ---- 消す ----

    // 消す対象は、マウスを動かした時・クリックした時だけ探す(毎回の描き直しで探すと、重い)
    private static Transform _deleteTarget;

    private static readonly Color _policeMarkColor = new Color(0.35f, 0.6f, 1.0f);
    private static readonly Color _villainMarkColor = new Color(1.0f, 0.6f, 0.15f);
    private static readonly Color _droneMarkColor = new Color(0.8f, 0.5f, 1.0f);

    // 消すツールの間、見えない物(警察のグループ・悪人の出現点・巡回ドローン)を、建物の向こうでも見えるように、色分けして描く
    // 警察=青 / 悪人=橙 / ドローン=紫。点の大きさは、画面の上で、遠くても小さくなりすぎないようにする
    private static void DrawInvisibleMarkers()
    {
        UnityEngine.Rendering.CompareFunction previousZTest = Handles.zTest;
        Handles.zTest = UnityEngine.Rendering.CompareFunction.Always;
        foreach (Transform unit in CSED_PlacementBuilder.GetInvisibleUnits())
        {
            if (unit == null) continue;

            if (unit.GetComponent<CS_VillainSpawnPoint>() != null)
            {
                Handles.color = _villainMarkColor;
                float radius = GetMarkRadius(unit.position, 1.2f);
                Handles.DrawLine(unit.position, unit.position + Vector3.down * 6.2f, 2.0f);
                Handles.DrawSolidDisc(unit.position, Vector3.up, radius);
                Handles.DrawWireDisc(unit.position + Vector3.down * 6.2f, Vector3.up, radius * 1.5f);
                continue;
            }

            Handles.color = unit.GetComponent<CS_PoliceSquad>() != null ? _policeMarkColor : _droneMarkColor;
            int count = unit.childCount;
            for (int i = 0; i < count; i++)
            {
                Vector3 point = unit.GetChild(i).position;
                Handles.DrawSolidDisc(point, Vector3.up, GetMarkRadius(point, 0.9f));
                if (count > 1) Handles.DrawAAPolyLine(3.0f, point, unit.GetChild((i + 1) % count).position);
            }
        }
        Handles.zTest = previousZTest;
    }

    // 点の半径(m)。近くでは最低限の大きさ、遠くでは、画面上で一定の大きさになるようにする
    private static float GetMarkRadius(Vector3 position, float minimum)
    {
        return Mathf.Clamp(HandleUtility.GetHandleSize(position) * 0.07f, minimum, 8.0f);
    }

    private static void HandleDelete(Event e, bool clicked)
    {
        if (e.type == EventType.Repaint) DrawInvisibleMarkers();

        if (e.type == EventType.MouseMove || e.type == EventType.MouseDrag || e.type == EventType.MouseDown)
        {
            GameObject picked = HandleUtility.PickGameObject(e.mousePosition, false);
            _deleteTarget = CSED_PlacementBuilder.FindPlacedRoot(picked);

            // 見えない物(警察のグループ・巡回ドローン・悪人の出現点)は、位置の近さで探す
            if (_deleteTarget == null) _deleteTarget = CSED_PlacementBuilder.FindNearestInvisible(e.mousePosition, _pickPixels, out _);
        }

        Transform root = _deleteTarget;
        if (root == null) return;

        if (e.type == EventType.Repaint)
        {
            UnityEngine.Rendering.CompareFunction previous = Handles.zTest;
            Handles.zTest = UnityEngine.Rendering.CompareFunction.Always;
            Handles.color = _ngColor;
            Bounds bounds = GetBounds(root);
            Handles.DrawWireCube(bounds.center, bounds.size);
            Handles.SphereHandleCap(0, root.position, Quaternion.identity, 1.2f, EventType.Repaint);
            foreach (Transform child in root)
            {
                if (child.GetComponent<Renderer>() == null && child.childCount == 0) Handles.SphereHandleCap(0, child.position, Quaternion.identity, 0.8f, EventType.Repaint);
            }
            Handles.zTest = previous;
        }
        if (clicked)
        {
            CSED_PlacementBuilder.Delete(root);
            _deleteTarget = null;
        }
    }

    private static Bounds GetBounds(Transform root)
    {
        Bounds bounds = new Bounds(root.position, Vector3.one * 2.0f);
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>())
        {
            bounds.Encapsulate(renderer.bounds);
        }
        return bounds;
    }

    // ---- 表示 ----

    private static void DrawHud(CSED_PlacementState.Tool tool)
    {
        string name;
        switch (tool)
        {
            case CSED_PlacementState.Tool.SaObject: name = "SAオブジェクト"; break;
            case CSED_PlacementState.Tool.Grapple: name = "グラップル"; break;
            case CSED_PlacementState.Tool.Moving: name = CSED_PlacementState.activeFollower != null ? "広告ドローン(制御点を足している。Enter / Escで確定)" : "広告ドローン(最初の点をクリック)"; break;
            case CSED_PlacementState.Tool.Hologram: name = "ホログラム広告(床・屋上・壁をクリック)"; break;
            case CSED_PlacementState.Tool.Villain: name = "悪人(置いた後は巡回エディタで、巡回ポイントを足す)"; break;
            case CSED_PlacementState.Tool.Police: name = CSED_PlacementState.activeSquad != null ? "警察(巡回ポイントを足している。Enter / Escで確定)" : "警察(最初の巡回ポイントをクリック)"; break;
            case CSED_PlacementState.Tool.Drone: name = CSED_PlacementState.activeDrone != null ? "ドローン(巡回ポイントを足している。Enter / Escで確定)" : "ドローン(最初の巡回ポイントをクリック)"; break;
            case CSED_PlacementState.Tool.Laser: name = CSED_PlacementState.activeLaser != null ? "レーザー(棒の向きを決める。クリックで確定 / Y・Zで回す軸を切り替え / Escで標準の向きに戻す)" : (CSED_PlacementState.hasPendingStart ? "レーザー(終点をクリック。Escで取り消し)" : "レーザー(始点をクリック)"); break;
            case CSED_PlacementState.Tool.Light: name = CSED_PlacementState.activeLight != null ? "セキュリティーライト(経路の点を足している。Enter / Escで確定)" : "セキュリティーライト(最初の経路の点をクリック)"; break;
            case CSED_PlacementState.Tool.Camera: name = CSED_PlacementState.activeCamera != null ? "カメラ(床をクリックして視線の点を足す。Enter / Escで確定)" : "カメラ(取り付ける壁をクリック)"; break;
            case CSED_PlacementState.Tool.EditRoute: name = "調整(点をドラッグ=動かす / 選んだルートの「+」をクリック=点を足す / Ctrl+クリック=点を消す。青=警察 / 紫=ドローン。広告はクリックで選ぶ)"; break;
            default: name = "削除(置いた物をクリック。青=警察 / 橙=悪人 / 紫=ドローン)"; break;
        }

        Handles.BeginGUI();
        GUI.Label(new Rect(12.0f, 8.0f, 900.0f, 22.0f), $"配置: {name}  /  左クリック: {(tool == CSED_PlacementState.Tool.Delete ? "削除" : (tool == CSED_PlacementState.Tool.EditRoute ? "直す" : "置く"))}  /  Esc: 取り消し・道具を外す", EditorStyles.boldLabel);
        Handles.EndGUI();
    }

    private static void DrawPreview(CSED_PlacementState.Tool tool, RaycastHit hit, bool placeable)
    {
        if (Event.current.type != EventType.Repaint) return;

        Handles.color = placeable ? _okColor : _ngColor;
        Handles.DrawWireDisc(hit.point, hit.normal, 0.7f);
        if (!placeable) return;

        switch (tool)
        {
            case CSED_PlacementState.Tool.SaObject:
                DrawSaObjectPreview(hit.point);
                break;
            case CSED_PlacementState.Tool.Grapple:
                Handles.DrawWireDisc(hit.point, Vector3.up, 0.4f);
                Handles.DrawWireDisc(hit.point, Vector3.right, 0.4f);
                Handles.DrawWireDisc(hit.point, Vector3.forward, 0.4f);
                break;
            case CSED_PlacementState.Tool.Moving:
                DrawMovingPreview(hit.point);
                break;
            case CSED_PlacementState.Tool.Hologram:
                DrawHologramPreview(hit);
                break;
            case CSED_PlacementState.Tool.Villain:
                DrawVillainPreview(hit.point);
                break;
            case CSED_PlacementState.Tool.Police:
                if (CSED_PlacementState.activeSquad != null) DrawNextSegment(CSED_PlacementState.activeSquad.transform, hit.point, true);
                DrawNearestLabel(CSED_PlacementOverlay.Kind.Police, hit.point);
                break;
            case CSED_PlacementState.Tool.Drone:
                if (CSED_PlacementState.activeDrone != null) DrawNextSegment(CSED_PlacementState.activeDrone.transform, hit.point + Vector3.up * CSED_PlacementState.droneHeight, true);
                else Handles.DrawDottedLine(hit.point, hit.point + Vector3.up * CSED_PlacementState.droneHeight, 4.0f);
                DrawNearestLabel(CSED_PlacementOverlay.Kind.Drone, hit.point);
                break;
            case CSED_PlacementState.Tool.Laser:
                if (CSED_PlacementState.hasPendingStart) DrawLaserPreview(CSED_PlacementState.pendingStart, hit.point);
                break;
            case CSED_PlacementState.Tool.Light:
                DrawLightPreview(hit.point);
                break;
            case CSED_PlacementState.Tool.Camera:
                DrawCameraPreview(hit);
                break;
        }
    }

    // 置く前の予告に、一番近い同じ種類の物の影響範囲(ルート)までの距離を出す
    private static void DrawNearestLabel(CSED_PlacementOverlay.Kind kind, Vector3 point)
    {
        float nearest = CSED_PlacementOverlay.GetNearestDistance(kind, point);
        string text = nearest < 0.0f ? "-" : $"{nearest:F0}m";
        Handles.Label(point + Vector3.up * 2.0f, $"最寄りの{CSED_PlacementOverlay.GetKindName(kind)}のルートまで {text}");
    }

    private static void DrawSaObjectPreview(Vector3 basePosition)
    {
        float height = CSED_PlacementBuilder.GetStandHeight(basePosition);
        Handles.DrawWireCube(basePosition + Vector3.up * (height * 0.5f), new Vector3(2.0f, height, 2.0f));
        DrawReachPreview(basePosition, basePosition + Vector3.up * height, basePosition.y - CSED_PlacementState.reachDown);
    }

    // ホログラム広告の板の予告を描く
    private static void DrawHologramPreview(RaycastHit hit)
    {
        CSED_PlacementBuilder.GetHologramPose(hit.point, hit.normal, SceneView.currentDrawingSceneView.camera.transform.position, out Vector3 position, out Quaternion rotation);
        float half = CSED_PlacementState.hologramSize * 0.5f;
        Vector3 x = rotation * Vector3.right * half;
        Vector3 y = Vector3.up * half;
        Handles.DrawAAPolyLine(3.0f, position - x - y, position + x - y, position + x + y, position - x + y, position - x - y);
        Handles.DrawLine(position, position + rotation * Vector3.forward);
    }

    // 広告ドローンの予告(制御点の高さの線と、そこに置かれるドローンの大きさの枠)を描く
    private static void DrawMovingPreview(Vector3 ground)
    {
        CS_PathFollower follower = CSED_PlacementState.activeFollower;
        Vector3 position = CSED_PlacementBuilder.GetMovingPointPosition(follower, ground);
        if (follower != null) DrawNextSegment(follower.transform.Find("PathPoints"), position, false);

        Handles.color = _pathColor;
        Handles.DrawDottedLine(ground, position, 4.0f);
        if (TryGetAdDroneBounds(out Bounds bounds)) Handles.DrawWireCube(position + bounds.center, bounds.size);
        Handles.Label(position, $"制御点の高さ {position.y - ground.y:0.#}m");
    }

    // 広告ドローンのプレハブの見た目の範囲(根からの相対位置)を返す
    private static bool TryGetAdDroneBounds(out Bounds bounds)
    {
        bounds = new Bounds();
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(CSED_PlacementBuilder.adDronePrefabPath);
        if (prefab == null) return false;

        bool found = false;
        Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
        foreach (MeshFilter filter in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null) continue;

            Bounds mesh = filter.sharedMesh.bounds;
            Matrix4x4 matrix = toRoot * filter.transform.localToWorldMatrix;
            for (int i = 0; i < 8; i++)
            {
                Vector3 sign = new Vector3((i & 1) == 0 ? -1.0f : 1.0f, (i & 2) == 0 ? -1.0f : 1.0f, (i & 4) == 0 ? -1.0f : 1.0f);
                Vector3 corner = matrix.MultiplyPoint3x4(mesh.center + Vector3.Scale(mesh.extents, sign));
                if (found) bounds.Encapsulate(corner);
                else bounds = new Bounds(corner, Vector3.zero);
                found = true;
            }
        }
        return found;
    }

    // SAできる範囲(足元の箱)の予告を描く
    private static void DrawReachPreview(Vector3 root, Vector3 stand, float feetLowY)
    {
        CSED_PlacementBuilder.GetReachBox(root, stand, feetLowY, out Vector3 center, out Vector3 size);
        Handles.color = _reachColor;
        Handles.DrawWireCube(center, size);
    }

    // 悪人の出現点の予告(地面から浮かせる高さの線と、置かれる区域)を描く
    private static void DrawVillainPreview(Vector3 ground)
    {
        Vector3 top = ground + Vector3.up * CSED_PlacementState.villainHeight;
        Handles.DrawDottedLine(ground, top, 4.0f);
        Handles.DrawWireDisc(top, Vector3.up, 1.5f);
        int area = CSED_PlacementState.villainAreaAuto ? CSED_PlacementVillainArea.GetArea(ground) : CSED_PlacementState.villainArea;
        if (area == 0) area = CSED_PlacementState.villainArea;
        float nearest = CSED_PlacementOverlay.GetNearestDistance(CSED_PlacementOverlay.Kind.Villain, ground);
        string nearestText = nearest < 0.0f ? "-" : $"{nearest:F0}m";
        Handles.Label(top + Vector3.up * 1.0f, $"{CSED_PlacementVillainArea.GetName(area)}\n最寄りの悪人まで {nearestText}");
    }

    // 巡回ポイントの親の、最後のポイントから、次に置く点までの線(周回する物は、最初の点へ戻る線も)を描く
    private static void DrawNextSegment(Transform pointsParent, Vector3 next, bool closeLoop)
    {
        if (pointsParent == null || pointsParent.childCount == 0) return;

        Handles.color = _pathColor;
        Transform last = pointsParent.GetChild(pointsParent.childCount - 1);
        Handles.DrawDottedLine(last.position, next, 4.0f);
        if (closeLoop && pointsParent.childCount > 1) Handles.DrawDottedLine(next, pointsParent.GetChild(0).position, 2.0f);
    }

    // レーザーの予告(始点と終点に、棒を描く)
    private static void DrawLaserPreview(Vector3 start, Vector3 end)
    {
        Vector3 delta = Vector3.ProjectOnPlane(end - start, Vector3.up);
        if (delta.magnitude < 0.5f) return;

        Vector3 direction = delta.normalized;
        float distance = Mathf.Min(delta.magnitude, 50.0f);
        float length = CSED_PlacementBuilder.GetLaserLength(start, end);
        Vector3 side = Vector3.Cross(Vector3.up, direction) * (length * 0.5f);
        Vector3 from = start + Vector3.up;
        Vector3 to = start + direction * distance + Vector3.up;
        Handles.color = _okColor;
        Handles.DrawLine(from - side, from + side, 4.0f);
        Handles.DrawLine(to - side, to + side, 4.0f);
        Handles.DrawDottedLine(from, to, 4.0f);
        Handles.Label(to + Vector3.up, $"往復 {distance:F0}m / 長さ {length:F1}m");
    }

    // ライトの予告(次に置く点に、円を描く。足している途中なら、最後の点からの線と、道幅から測る直径も)
    private static void DrawLightPreview(Vector3 next)
    {
        Handles.color = _okColor;
        CS_SecurityLight light = CSED_PlacementState.activeLight;
        Transform routeRoot = light != null ? light.transform.Find(CS_SecurityLight.routeRootName) : null;
        float diameter = Mathf.Max(1.0f, CSED_PlacementState.lightDiameter);
        if (routeRoot != null && routeRoot.childCount > 0)
        {
            Vector3 last = routeRoot.GetChild(routeRoot.childCount - 1).position;
            DrawNextSegment(routeRoot, next + Vector3.up * 0.25f, CSED_PlacementState.lightLoop);
            if (CSED_PlacementState.lightDiameterAuto) diameter = CSED_PlacementBuilder.GetLightDiameter(last, next);
            Handles.Label(next + Vector3.up, $"直径 {diameter:F0}m / 区間 {Vector3.Distance(last, next):F0}m");
        }
        Handles.DrawWireDisc(next + Vector3.up * 0.25f, Vector3.up, diameter * 0.5f);
    }

    // カメラの予告。置く前は、取り付ける位置と、視線を動かせる範囲(扇形)と、左右に往復する視線。置いた後は、次に足す視線の点
    private static void DrawCameraPreview(RaycastHit hit)
    {
        Handles.color = _okColor;
        float radius = CSED_PlacementState.cameraDiameter * 0.5f;
        CS_SecurityCamera camera = CSED_PlacementState.activeCamera;
        if (camera != null)
        {
            DrawNextSegment(camera.transform.Find(CS_SecurityCamera.routeRootName), hit.point, CSED_PlacementState.cameraLoop);
            Handles.color = _okColor;
            Handles.DrawWireDisc(hit.point, Vector3.up, radius);
            return;
        }

        CSED_PlacementBuilder.GetCameraPose(hit.point, hit.normal, out Vector3 position, out Quaternion rotation);
        Vector3 forward = rotation * Vector3.forward;
        Handles.DrawWireCube(position + forward * 0.25f, Vector3.one * 0.5f);
        Handles.DrawLine(position, position + forward * 2.0f, 4.0f);

        // 床の高さで、範囲と視線を描く(床が無ければ、取り付ける高さ)
        bool hasFloor = CSED_PlacementBuilder.GetPhysicsScene().Raycast(position + forward * 0.5f, Vector3.down, out RaycastHit floor, 60.0f, ~0, QueryTriggerInteraction.Ignore);
        Vector3 origin = new Vector3(position.x, hasFloor ? floor.point.y + 0.1f : position.y, position.z);
        float angle = CSED_PlacementState.cameraRangeAngle;
        Vector3 from = Quaternion.AngleAxis(-angle * 0.5f, Vector3.up) * forward;
        Handles.color = _reachColor;
        Handles.DrawWireArc(origin, Vector3.up, from, angle, CSED_PlacementState.cameraRangeRadius);
        Handles.DrawLine(origin, origin + from * CSED_PlacementState.cameraRangeRadius);
        Handles.DrawLine(origin, origin + Quaternion.AngleAxis(angle * 0.5f, Vector3.up) * forward * CSED_PlacementState.cameraRangeRadius);

        string heightText = hasFloor ? $"床から {position.y - floor.point.y:F1}m" : "下に床がありません";
        if (CSED_PlacementState.cameraMode == CS_SecurityCamera.GazeMode.Area)
        {
            DrawScanPreview(origin, forward, radius);
            Handles.Label(position + Vector3.up, heightText);
            return;
        }

        Vector3 center = origin + forward * CSED_PlacementState.cameraGazeForward;
        Vector3 half = rotation * Vector3.right * (CSED_PlacementState.cameraMoveDistance * 0.5f);
        Handles.color = _pathColor;
        Handles.DrawDottedLine(center - half, center + half, 4.0f);
        Handles.DrawWireDisc(center - half, Vector3.up, radius);
        Handles.DrawWireDisc(center + half, Vector3.up, radius);
        Handles.Label(position + Vector3.up, heightText);
    }

    // 範囲を塗りつぶす視線の経路(横に往復しながら、手前から奥へ、奥から手前へ戻る線)の予告を描く
    private static void DrawScanPreview(Vector3 origin, Vector3 forward, float circleRadius)
    {
        System.Collections.Generic.List<Vector3> path = CS_SecurityCameraScan.Build(origin, forward, CSED_PlacementState.cameraRangeRadius, CSED_PlacementState.cameraRangeAngle, CSED_PlacementState.cameraDiameter);
        if (path.Count < 2) return;

        float length = 0.0f;
        Handles.color = _pathColor;
        for (int i = 1; i < path.Count; i++)
        {
            Handles.DrawLine(path[i - 1], path[i], 2.0f);
            length += Vector3.Distance(path[i - 1], path[i]);
        }
        Handles.DrawWireDisc(path[0], Vector3.up, circleRadius);
        float speed = Mathf.Max(0.1f, CSED_PlacementState.cameraGazeSpeed);
        Handles.Label(path[0] + Vector3.up * 0.5f, $"塗りつぶす経路 {length:F0}m / 1周 {length / speed:F0}秒");
    }

    // 作業中の物(確定していない巡回ポイント・1回目のクリック)を描く
    private static void DrawWorking()
    {
        if (Event.current.type != EventType.Repaint) return;

        Handles.color = _pathColor;
        if (CSED_PlacementState.activeFollower != null)
        {
            CS_PathFollower follower = CSED_PlacementState.activeFollower;
            if (CSED_PlacementBuilder.CountMovingPoints(follower) >= 2)
            {
                follower.RefreshForEditor();
                var curve = follower.GetCurvePoints(12);
                for (int i = 1; i < curve.Count; i++) Handles.DrawLine(curve[i - 1], curve[i], 3.0f);
            }
            foreach (CS_PathFollowerPoint point in follower.GetPoints()) Handles.SphereHandleCap(0, point.transform.position, Quaternion.identity, 0.5f, EventType.Repaint);
        }
        DrawPointLoop(CSED_PlacementState.activeSquad != null ? CSED_PlacementState.activeSquad.transform : null);
        DrawPointLoop(CSED_PlacementState.activeDrone != null ? CSED_PlacementState.activeDrone.transform : null);
        if (CSED_PlacementState.activeLight != null) DrawRoute(CSED_PlacementState.activeLight.transform.Find(CS_SecurityLight.routeRootName), CSED_PlacementState.lightLoop);
        if (CSED_PlacementState.activeCamera != null) DrawRoute(CSED_PlacementState.activeCamera.transform.Find(CS_SecurityCamera.routeRootName), CSED_PlacementState.cameraLoop);

        if (CSED_PlacementState.hasPendingStart) Handles.SphereHandleCap(0, CSED_PlacementState.pendingStart, Quaternion.identity, 0.6f, EventType.Repaint);
    }

    // ライト・カメラの経路を描く(点を順につなぎ、周回する設定なら、最初へ戻る線も)
    private static void DrawRoute(Transform routeRoot, bool loop)
    {
        if (routeRoot == null) return;

        for (int i = 0; i < routeRoot.childCount; i++)
        {
            Handles.SphereHandleCap(0, routeRoot.GetChild(i).position, Quaternion.identity, 0.5f, EventType.Repaint);
            if (i > 0) Handles.DrawLine(routeRoot.GetChild(i - 1).position, routeRoot.GetChild(i).position, 3.0f);
        }
        if (loop && routeRoot.childCount > 2) Handles.DrawLine(routeRoot.GetChild(routeRoot.childCount - 1).position, routeRoot.GetChild(0).position, 3.0f);
    }

    // 子の巡回ポイントを、順につないで、最初へ戻る線を描く
    private static void DrawPointLoop(Transform parent)
    {
        if (parent == null) return;

        for (int i = 0; i < parent.childCount; i++)
        {
            Handles.SphereHandleCap(0, parent.GetChild(i).position, Quaternion.identity, 0.5f, EventType.Repaint);
            if (parent.childCount > 1) Handles.DrawLine(parent.GetChild(i).position, parent.GetChild((i + 1) % parent.childCount).position, 3.0f);
        }
    }
}
