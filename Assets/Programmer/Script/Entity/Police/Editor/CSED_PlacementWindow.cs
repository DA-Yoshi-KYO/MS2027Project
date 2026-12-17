/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-11-16 | 初回作成
 * 2026-12-04 | 防犯カメラを置けるようにした
 * 2026-12-06 | 防犯カメラの視線の動き(範囲を塗りつぶす・ルート)を選べるようにした
 * 2026-12-09 | 「調整」の道具を足した。「プレハブへ反映」の反映先を、Field.prefab にした
 * 2026-12-11 | 動くSAポイントで広告ドローンを選んだ時の説明を足した(秋野翔太)
 * 2026-12-14 | 道具の並びを「オブジェクト」「エンティティ」に整理し、表示名を変えた。ハイドポイントだけ・信号機を削除した
 * 2026-12-14 | 悪人の区域の表示・選択を、今の区域分けに合わせた
 * 2026-12-16 | ホログラム広告の配置を追加
 * 2026-12-17 | 「調整」で、選んだホログラム広告の設定を出すようにした
 * 2026-12-17 | ホログラム広告の動きを再生するチェックボックスを足した
 * 2026-12-17 | 広告ドローンの設定欄に、ホログラム広告の設定を足した
 * ================================================ */

using UnityEditor;
using UnityEngine;

/// <summary>
/// 配置ツールのウィンドウ。置く物(道具)を選び、置く物ごとの設定を変える
/// Sceneビューをクリックして、SAオブジェクト・グラップル・広告ドローン・ホログラム広告・悪人・警察・巡回ドローン・防犯レーザー・セキュリティーライト・防犯カメラを置く(CSED_PlacementSceneGUI)
/// 置いてある警察・ドローンの巡回ポイントは、「調整」で、動かす・足す・消す(CSED_PlacementRouteEdit)
/// 開き方: Tools/配置/配置ツールを開く
/// </summary>
public class CSED_PlacementWindow : EditorWindow
{
    // 道具の並び(表示名と道具)。オブジェクトと、エンティティに分ける
    private static readonly (string label, CSED_PlacementState.Tool tool)[] _objectTools =
    {
        ("SAオブジェクト", CSED_PlacementState.Tool.SaObject),
        ("グラップル", CSED_PlacementState.Tool.Grapple),
        ("広告ドローン", CSED_PlacementState.Tool.Moving),
        ("ホログラム広告", CSED_PlacementState.Tool.Hologram),
    };

    private static readonly (string label, CSED_PlacementState.Tool tool)[] _entityTools =
    {
        ("悪人", CSED_PlacementState.Tool.Villain),
        ("警察", CSED_PlacementState.Tool.Police),
        ("巡回ドローン", CSED_PlacementState.Tool.Drone),
        ("防犯レーザー", CSED_PlacementState.Tool.Laser),
        ("セキュリティーライト", CSED_PlacementState.Tool.Light),
        ("防犯カメラ", CSED_PlacementState.Tool.Camera),
    };

    private Vector2 _scroll;

    [MenuItem("Tools/配置/配置ツールを開く")]
    private static void Open()
    {
        GetWindow<CSED_PlacementWindow>("配置ツール");
    }

    private void OnEnable()
    {
        SceneView.duringSceneGui += OnSceneRepaint;
    }

    private void OnDisable()
    {
        SceneView.duringSceneGui -= OnSceneRepaint;
        CSED_PlacementState.tool = CSED_PlacementState.Tool.None;
        CSED_PlacementState.ClearWorking();
    }

    // Sceneビューの操作(Escで道具を外した時など)に、このウィンドウの表示を合わせる
    private void OnSceneRepaint(SceneView sceneView)
    {
        if (Event.current.type == EventType.KeyDown) Repaint();
    }

    // 「調整」の道具で、選んでいるルートの表示を、Hierarchyなどでの選び直しに合わせる
    private void OnSelectionChange()
    {
        Repaint();
    }

    private void OnGUI()
    {
        _scroll = EditorGUILayout.BeginScrollView(_scroll);

        EditorGUILayout.LabelField("置く物を選んで、Sceneビューをクリックします", EditorStyles.boldLabel);
        EditorGUILayout.LabelField("オブジェクト", EditorStyles.miniBoldLabel);
        DrawToolGrid(_objectTools);
        EditorGUILayout.LabelField("エンティティ", EditorStyles.miniBoldLabel);
        DrawToolGrid(_entityTools);

        using (new EditorGUILayout.HorizontalScope())
        {
            bool isEdit = CSED_PlacementState.tool == CSED_PlacementState.Tool.EditRoute;
            if (GUILayout.Toggle(isEdit, new GUIContent("調整", "置いてある警察・ドローンの巡回ポイントと、ホログラム広告を直す"), "Button") != isEdit) SelectTool(isEdit ? CSED_PlacementState.Tool.None : CSED_PlacementState.Tool.EditRoute);
            bool isDelete = CSED_PlacementState.tool == CSED_PlacementState.Tool.Delete;
            if (GUILayout.Toggle(isDelete, "削除", "Button") != isDelete) SelectTool(isDelete ? CSED_PlacementState.Tool.None : CSED_PlacementState.Tool.Delete);
            using (new EditorGUI.DisabledScope(CSED_PlacementState.tool == CSED_PlacementState.Tool.None))
            {
                if (GUILayout.Button("道具を外す(ESC)")) SelectTool(CSED_PlacementState.Tool.None);
            }
        }

        EditorGUILayout.Space();
        DrawSettings();

        EditorGUILayout.Space();
        DrawApply();
        EditorGUILayout.EndScrollView();
    }

    private void DrawToolGrid((string label, CSED_PlacementState.Tool tool)[] tools)
    {
        string[] labels = new string[tools.Length];
        int current = -1;
        for (int i = 0; i < tools.Length; i++)
        {
            labels[i] = tools[i].label;
            if (tools[i].tool == CSED_PlacementState.tool) current = i;
        }

        int selected = GUILayout.SelectionGrid(current, labels, 2);
        if (selected != current && selected >= 0) SelectTool(tools[selected].tool);
    }

    private static void SelectTool(CSED_PlacementState.Tool tool)
    {
        CSED_PlacementState.tool = tool;
        CSED_PlacementState.ClearWorking();
        SceneView.RepaintAll();
    }

    private void DrawSettings()
    {
        switch (CSED_PlacementState.tool)
        {
            case CSED_PlacementState.Tool.SaObject:
                EditorGUILayout.HelpBox("クリックした面の上に、柱 + 頭の箱(SAオブジェクト)と、その頭の上へ飛ぶハイドポイントを、セットで置きます。壁(傾いた面)には置けません(赤く表示)", MessageType.Info);
                DrawSaObjectSettings();
                break;
            case CSED_PlacementState.Tool.Grapple:
                EditorGUILayout.HelpBox("クリックした場所に、グラップルの的を置きます。引っ張られる位置は、的の手前(Sceneビューのカメラ側)に向けて置きます", MessageType.Info);
                DrawGrappleSettings();
                break;
            case CSED_PlacementState.Tool.Moving:
                EditorGUILayout.HelpBox("最初のクリックで、広告ドローンを作り、クリックするたびに、制御点を足します。Enter または Esc で確定します(制御点は2つ以上必要)", MessageType.Info);
                DrawMovingSettings();
                break;
            case CSED_PlacementState.Tool.Hologram:
                EditorGUILayout.HelpBox("床・屋上をクリックすると、カメラの方を向けて立てます。壁をクリックすると、壁に沿わせて置きます。画像と表示モードは、置く前に下で選びます", MessageType.Info);
                CSED_PlacementHologramPreview.DrawToggle();
                CSED_PlacementHologramSettings.Draw();
                break;
            case CSED_PlacementState.Tool.Villain:
                EditorGUILayout.HelpBox("クリックした地面に、悪人の出現点を置きます。置く先の区域(生活・エネルギー・インフラ)は、置いた位置から自動で決まります。置くと、巡回パターンと最初のポイントができ、巡回エディタ(出現点を選ぶと出るツールバー)に引き継ぎます。続けてクリックすると、巡回ポイントが足せます", MessageType.Info);
                DrawVillainSettings();
                break;
            case CSED_PlacementState.Tool.Police:
                EditorGUILayout.HelpBox("最初のクリックで警察のグループを作り、クリックするたびに、巡回ポイントを足します(周回するルート)。Enter または Esc で確定します(3つ以上)。ステータスは、今あるグループから写します", MessageType.Info);
                DrawPoliceSettings();
                break;
            case CSED_PlacementState.Tool.Drone:
                EditorGUILayout.HelpBox("最初のクリックで巡回ドローンを作り、クリックするたびに、巡回ポイントを足します(周回するルート)。Enter または Esc で確定します(3つ以上)。ポイントは、クリックした面から、設定の高さだけ上に置きます", MessageType.Info);
                CSED_PlacementState.droneHeight = Mathf.Max(0.0f, EditorGUILayout.FloatField(new GUIContent("ポイントの高さ(m)", "クリックした面から何m上に、巡回ポイントを置くか(屋上の上空は4m)"), CSED_PlacementState.droneHeight));
                DrawOverlaySettings(CSED_PlacementOverlay.Kind.Drone);
                break;
            case CSED_PlacementState.Tool.Laser:
                EditorGUILayout.HelpBox("始点をクリックし、終点をクリックします。始点を中心に、終点まで往復します。置いた後は、マウスを動かして棒の向きを決め、もう1回クリックして確定します(Shift: 15度刻み / Escで、標準の向き(往復する向きに直角)に戻す)。始点だけをクリックした段階の Esc は、始点の取り消しです", MessageType.Info);
                CSED_PlacementState.laserAxis = (CSED_PlacementState.LaserAxis)EditorGUILayout.Popup(new GUIContent("置いた後に回す軸", "縦軸: 棒を水平に回す。往復する向きの軸: 棒を立てたり斜めにしたりする(置いた後に、Y・Zキーでも切り替えられる)"), (int)CSED_PlacementState.laserAxis, new[] { "縦軸(水平に回す)", "往復する向きの軸(棒を立てる)" });
                CSED_PlacementState.laserBeamAuto = EditorGUILayout.Toggle(new GUIContent("長さを自動", "通路の左右の壁までの幅(一番狭い所)に合わせる。壁が無ければ、下の長さ"), CSED_PlacementState.laserBeamAuto);
                CSED_PlacementState.laserBeamLength = Mathf.Max(0.1f, EditorGUILayout.FloatField("長さ(m)", CSED_PlacementState.laserBeamLength));
                CSED_PlacementState.laserThickness = Mathf.Max(0.02f, EditorGUILayout.FloatField(new GUIContent("太さ(m)", "棒の太さ(断面は正方形。当たり判定も、この太さ)。次に置くレーザーから反映される(標準は0.3m)"), CSED_PlacementState.laserThickness));
                break;
            case CSED_PlacementState.Tool.Light:
                EditorGUILayout.HelpBox("最初のクリックでライトを作り、クリックするたびに、経路の点を足します(2つ以上)。Enter または Esc で確定します。ライトは、点を順につないだ線の上を動いて、床を円で照らします(曲がり角も通れます)", MessageType.Info);
                CSED_PlacementState.lightLoop = EditorGUILayout.Toggle(new GUIContent("最後から最初へ戻って周回", "オフなら、最後の点で折り返して往復する。オンなら、最後の点から最初の点へ戻って周回する"), CSED_PlacementState.lightLoop);
                CSED_PlacementState.lightDiameterAuto = EditorGUILayout.Toggle(new GUIContent("直径を自動", "全区間の道幅の一番狭い所から1mを引いた値(8〜20m)。測れなければ、下の直径"), CSED_PlacementState.lightDiameterAuto);
                CSED_PlacementState.lightDiameter = Mathf.Max(1.0f, EditorGUILayout.FloatField("直径(m)", CSED_PlacementState.lightDiameter));
                break;
            case CSED_PlacementState.Tool.Camera:
                EditorGUILayout.HelpBox(CSED_PlacementState.cameraMode == CS_SecurityCamera.GazeMode.Area
                    ? "取り付ける壁をクリックして置きます(青い矢印が壁の外側)。視線は、動かせる範囲(扇形)の中を、横に往復しながら、手前から奥へ・奥から手前へ動いて、範囲を塗りつぶします。置く前に、扇形と視線の経路が表示されます"
                    : "取り付ける壁をクリックして置きます(青い矢印が壁の外側)。続けて床をクリックすると、視線が通るルートの点を足します(2つ以上。範囲の外は赤く表示されて置けません)。Enter または Esc で確定します。点を足さなければ、正面の先を左右に往復します", MessageType.Info);
                DrawCameraSettings();
                break;
            case CSED_PlacementState.Tool.EditRoute:
                EditorGUILayout.HelpBox("置いてある警察のグループ(青)・巡回ドローン(紫)の巡回ポイントを直します。点をドラッグで動かし、選んだルートの線の途中の「+」(緑)をクリックすると点が増えます(そのままドラッグで位置を決める)。Ctrl+クリックで、点を消します(2つ以下には減らせません)。点をクリックすると、そのルートが選ばれます(Hierarchyで選んでもよい)。Ctrl+Zで戻せます。ホログラム広告は、板をクリックして選ぶと、移動(矢印)・向き(輪)・大きさ(右上の四角)と、下の設定で直せます", MessageType.Info);
                DrawRouteEditSettings();
                break;
            case CSED_PlacementState.Tool.Delete:
                EditorGUILayout.HelpBox("置いた物をクリックすると消します(Ctrl+Zで戻せます)。SAオブジェクトを消すと、同じ根元のハイドポイントも、ハイドポイントを消すと、同じ根元のSAオブジェクトも、一緒に消えます。警察のグループ・ドローン・悪人の出現点は、見えないので、マウスの近くの物(赤く光る)を消します", MessageType.Info);
                break;
            default:
                EditorGUILayout.HelpBox("上の道具を選ぶと、Sceneビューのクリックで置けます。Field.prefab のインスタンス(MainScene)の上に置くと、シーンの上書きとして残ります。「プレハブへ反映」で Field.prefab に入れてください。置いてある警察・ドローンの巡回ポイントや、ホログラム広告を直す時は、「調整」を選びます", MessageType.None);
                break;
        }
        DrawParentPaths();
    }

    /// <summary>
    /// 選んでいる道具が置く先の親を、Hierarchyのオブジェクトで選ぶメソッド(ドラッグ・または「◎」から選ぶ)
    /// 親がまだ無い時は、欄が空になり、置く時に、下に出す標準のパスで作る
    /// </summary>
    private static void DrawParentPaths()
    {
        CSED_PlacementState.GroupKind[] kinds = GetParentKinds(CSED_PlacementState.tool);
        if (kinds.Length == 0) return;

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("置く先の親(Hierarchyから選ぶ)", EditorStyles.boldLabel);
        foreach (CSED_PlacementState.GroupKind kind in kinds)
        {
            string path = CSED_PlacementState.GetParentPath(kind);
            Transform existing = CSED_PlacementBuilder.FindGroup(kind);
            GameObject current = existing != null ? existing.gameObject : null;

            EditorGUILayout.BeginHorizontal();
            Object picked = EditorGUILayout.ObjectField(new GUIContent(GetParentKindLabel(kind), "Hierarchyのオブジェクトを、ここへドラッグ(または「◎」から選ぶ)すると、そのオブジェクトの下に置く。親がまだ無い時は、置く時に、下のパスで作る"), current, typeof(GameObject), true);
            if (picked != null && picked != current) UseHierarchyObject(kind, picked as GameObject);
            using (new EditorGUI.DisabledScope(path == CSED_PlacementState.GetDefaultParentPath(kind)))
            {
                if (GUILayout.Button(new GUIContent("標準", "標準の親に戻す: " + CSED_PlacementState.GetDefaultParentPath(kind)), GUILayout.Width(44.0f))) CSED_PlacementState.SetParentPath(kind, string.Empty);
            }
            EditorGUILayout.EndHorizontal();

            // 今のパス(親がまだ無ければ、置く時に作る旨も)
            EditorGUILayout.LabelField(existing != null ? path : path + "  (まだ無い。置く時に作る)", EditorStyles.miniLabel);
        }

        if (CSED_PlacementState.tool == CSED_PlacementState.Tool.Villain) EditorGUILayout.HelpBox("悪人は、置いた場所の区域(自動。手動にもできる)に合う欄の親に置きます", MessageType.None);
    }

    /// <summary>
    /// Hierarchyで選んだオブジェクトを、種類の親にするメソッド(プロジェクトのアセットは、シーンの物ではないので使えない)
    /// </summary>
    private static void UseHierarchyObject(CSED_PlacementState.GroupKind kind, GameObject picked)
    {
        if (picked == null) return;

        if (EditorUtility.IsPersistent(picked))
        {
            Debug.LogWarning("CSED_PlacementWindow: 親には、Hierarchy(シーン・開いているプレハブ)のオブジェクトを選んでください(Projectのアセットは使えません)");
            return;
        }
        CSED_PlacementState.SetParentPath(kind, CSED_PlacementBuilder.GetHierarchyPath(picked.transform));
    }

    private static CSED_PlacementState.GroupKind[] GetParentKinds(CSED_PlacementState.Tool tool)
    {
        switch (tool)
        {
            case CSED_PlacementState.Tool.SaObject: return new[] { CSED_PlacementState.GroupKind.SaObject, CSED_PlacementState.GroupKind.HidePoint };
            case CSED_PlacementState.Tool.Grapple:
            case CSED_PlacementState.Tool.Moving: return new[] { CSED_PlacementState.GroupKind.Action };
            case CSED_PlacementState.Tool.Hologram: return new[] { CSED_PlacementState.GroupKind.Hologram };
            case CSED_PlacementState.Tool.Villain: return new[] { CSED_PlacementState.GroupKind.VillainDowntown, CSED_PlacementState.GroupKind.VillainEnergy, CSED_PlacementState.GroupKind.VillainInfrastructure };
            case CSED_PlacementState.Tool.Police: return new[] { CSED_PlacementState.GroupKind.Police };
            case CSED_PlacementState.Tool.Drone: return new[] { CSED_PlacementState.GroupKind.Drone };
            case CSED_PlacementState.Tool.Laser: return new[] { CSED_PlacementState.GroupKind.Laser };
            case CSED_PlacementState.Tool.Light: return new[] { CSED_PlacementState.GroupKind.Light };
            case CSED_PlacementState.Tool.Camera: return new[] { CSED_PlacementState.GroupKind.Camera };
            default: return new CSED_PlacementState.GroupKind[0];
        }
    }

    private static string GetParentKindLabel(CSED_PlacementState.GroupKind kind)
    {
        switch (kind)
        {
            case CSED_PlacementState.GroupKind.SaObject: return "SAオブジェクト";
            case CSED_PlacementState.GroupKind.HidePoint: return "ハイドポイント";
            case CSED_PlacementState.GroupKind.Action: return "アクション";
            case CSED_PlacementState.GroupKind.VillainDowntown: return "悪人 生活区域";
            case CSED_PlacementState.GroupKind.VillainEnergy: return "悪人 エネルギー区域";
            case CSED_PlacementState.GroupKind.VillainInfrastructure: return "悪人 インフラ区域";
            case CSED_PlacementState.GroupKind.Police: return "警察";
            case CSED_PlacementState.GroupKind.Drone: return "ドローン";
            case CSED_PlacementState.GroupKind.Laser: return "レーザー";
            case CSED_PlacementState.GroupKind.Light: return "セキュリティーライト";
            case CSED_PlacementState.GroupKind.Hologram: return "ホログラム広告";
            default: return "カメラ";
        }
    }

    private static void DrawSaObjectSettings()
    {
        CSED_PlacementState.autoPoleHeight = EditorGUILayout.Toggle(new GUIContent("柱の高さを自動", "地上(高さ3m未満)は8m、屋上は4m"), CSED_PlacementState.autoPoleHeight);
        using (new EditorGUI.DisabledScope(CSED_PlacementState.autoPoleHeight))
        {
            CSED_PlacementState.manualPoleHeight = Mathf.Max(0.5f, EditorGUILayout.FloatField("柱の高さ(m)", CSED_PlacementState.manualPoleHeight));
        }
        CSED_PlacementState.reachDown = Mathf.Max(0.0f, EditorGUILayout.FloatField(new GUIContent("SAできる範囲を下へ(m)", "SAできる範囲の箱の下端を、置いた根元より何m下にするか。屋上のSAオブジェクトに、下の道から飛んで来させたい時は大きくする(飛べる距離は22mまで)"), CSED_PlacementState.reachDown));
        CSED_PlacementState.keepLight = EditorGUILayout.Toggle(new GUIContent("ポイントライトを点ける", "ハイドポイントの目印の青い光"), CSED_PlacementState.keepLight);
    }

    private static void DrawGrappleSettings()
    {
        CSED_PlacementState.pullSpeed = Mathf.Max(0.1f, EditorGUILayout.FloatField(new GUIContent("PullSpeed(m/秒)", "引っ張られる速さ"), CSED_PlacementState.pullSpeed));
        CSED_PlacementState.releaseDistanceRate = EditorGUILayout.Slider(new GUIContent("ReleaseDistanceRate", "飛び始めの距離のこの割合まで引っ張られるか、着いたら放す(1にすると着いた時に放す)"), CSED_PlacementState.releaseDistanceRate, 0.05f, 1.0f);
        CSED_PlacementState.releaseDrag = Mathf.Max(0.0f, EditorGUILayout.FloatField(new GUIContent("ReleaseDrag", "放した後の水平の勢いの減速率(0なら減速せず着地まで)"), CSED_PlacementState.releaseDrag));
        CSED_PlacementState.grappleFaceCamera = EditorGUILayout.Toggle(new GUIContent("カメラ側から飛ぶ向きに置く", "的の手前(引っ張られる位置のある側)を、Sceneビューのカメラ側に向ける"), CSED_PlacementState.grappleFaceCamera);

        // 選んでいるグラップルへ、今の値を入れる
        GameObject selected = Selection.activeGameObject;
        CS_GrappleSAPoint point = selected != null ? selected.GetComponentInParent<CS_GrappleSAPoint>() : null;
        using (new EditorGUI.DisabledScope(point == null))
        {
            if (GUILayout.Button("選んでいるグラップルへ、この値を入れる"))
            {
                Undo.RecordObject(point, "グラップルの値を変える");
                CSED_PlacementBuilder.ApplyGrappleValues(point.gameObject);
            }
        }
    }

    private static void DrawMovingSettings()
    {
        CSED_PlacementState.movingMode = (CSE_PathFollowMode)EditorGUILayout.EnumPopup(new GUIContent("動き方(Mode)", "Once: 一方向 / Loop: 周回 / PingPong: 往復"), CSED_PlacementState.movingMode);
        CSED_PlacementState.movingSpeed = Mathf.Max(0.1f, EditorGUILayout.FloatField(new GUIContent("次の点までの速さ(m/秒)", "新しい制御点に入れる値"), CSED_PlacementState.movingSpeed));
        CSED_PlacementState.movingWait = Mathf.Max(0.0f, EditorGUILayout.FloatField(new GUIContent("待ち時間(秒)", "新しい制御点に入れる値"), CSED_PlacementState.movingWait));
        CSED_PlacementState.movingHeight = EditorGUILayout.FloatField(new GUIContent("制御点の高さ(m)", "クリックした面から何m上に制御点を置くか"), CSED_PlacementState.movingHeight);
        EditorGUILayout.HelpBox("広告ドローン: 2つ目からの点は、最初の点と同じ高さになります。飛び乗れるのはプレイヤーから70m以内なので、高さは地面から15〜30m(速さは8〜12m/秒)がおすすめです。ドローンの下の SAReachBox(幅50m・高さ60m)の中にいる時に飛び乗れます", MessageType.Info);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("ドローンの広告(ホログラム広告の道具と同じ設定)", EditorStyles.boldLabel);
        CSED_PlacementHologramPreview.DrawToggle();
        CSED_PlacementHologramSettings.DrawContent("選ばないと、プレハブの設定のまま置きます");
        EditorGUILayout.Space();

        CS_PathFollower active = CSED_PlacementState.activeFollower;
        if (active != null)
        {
            EditorGUILayout.LabelField($"制御点を足している: {active.name}(制御点 {CSED_PlacementBuilder.CountMovingPoints(active)}個)");
            if (GUILayout.Button("確定する(Enter)")) CSED_PlacementSceneGUI.FinishPath();
        }
    }

    private static void DrawVillainSettings()
    {
        CSED_PlacementState.villainAreaAuto = EditorGUILayout.Toggle(new GUIContent("区域を自動", "置いた位置が入る区域(ゲームと同じ扇形分け)の親に置く"), CSED_PlacementState.villainAreaAuto);
        using (new EditorGUI.DisabledScope(CSED_PlacementState.villainAreaAuto))
        {
            CSED_PlacementState.villainArea = EditorGUILayout.Popup("置く先の区域", CSED_PlacementState.villainArea - 1, CSED_PlacementVillainArea.GetChoiceNames()) + 1;
        }
        CSED_PlacementState.villainHeight = Mathf.Max(0.0f, EditorGUILayout.FloatField(new GUIContent("出現点の高さ(m)", "出現点を、地面から何m浮かせて置くか(犯罪完遂ゲージを見えるように。今の出現点は、ほとんどが6.4m)。巡回ポイントは、そこから地面へ下りた位置に作られる"), CSED_PlacementState.villainHeight));

        DrawOverlaySettings(CSED_PlacementOverlay.Kind.Villain);
    }

    /// <summary>
    /// 種類ごとの、分布の表示(Sceneビュー)の設定と、区画ごとの一覧を出すメソッド
    /// </summary>
    private static void DrawOverlaySettings(CSED_PlacementOverlay.Kind kind)
    {
        string kindName = CSED_PlacementOverlay.GetKindName(kind);
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("分布の表示(Sceneビュー)", EditorStyles.boldLabel);
        bool enabled = EditorGUILayout.Toggle(new GUIContent("分布を色で表示", $"地面を、最寄りの{kindName}のルートまでの距離で、緑(足りている)〜赤(過疎)に塗る。ルートの線・空いている場所(白い輪)も出す"), CSED_PlacementState.GetOverlayEnabled(kind));
        CSED_PlacementState.SetOverlayEnabled(kind, enabled);
        using (new EditorGUI.DisabledScope(!enabled))
        {
            CSED_PlacementState.SetCoverRadius(kind, EditorGUILayout.Slider(new GUIContent("足りている半径(m)", $"{kindName}のルートからこの距離以内の地面を、緑にする(この1.6倍より遠い所は、赤)"), CSED_PlacementState.GetCoverRadius(kind), 10.0f, 300.0f));
            if (kind == CSED_PlacementOverlay.Kind.Villain)
            {
                CSED_PlacementState.villainUseRoutes = EditorGUILayout.Toggle(new GUIContent("巡回ルートで測る", "影響範囲を、悪人グループの巡回ルート(巡回パターンのルートの線。パターンが無ければ往復の線)からの距離で測る。オフなら、出現点からの半径"), CSED_PlacementState.villainUseRoutes);
            }
            CSED_PlacementState.villainOverlayBorders = EditorGUILayout.Toggle(new GUIContent("区画の境界線と個数", "区画分けの図の線と、区画ごとの個数・密度を出す"), CSED_PlacementState.villainOverlayBorders);
            DrawStats(kind);
        }
    }

    // 区域ごとの、個数・密度・過疎を、一覧にする
    private static void DrawStats(CSED_PlacementOverlay.Kind kind)
    {
        CSED_PlacementOverlay.SectorStats[] stats = CSED_PlacementOverlay.GetStats(kind);
                string unit = kind == CSED_PlacementOverlay.Kind.Villain ? "個" : (kind == CSED_PlacementOverlay.Kind.Police ? "グループ" : "機");
        EditorGUILayout.LabelField($"{CSED_PlacementOverlay.GetKindName(kind)} {CSED_PlacementOverlay.GetCount(kind)}{unit}", EditorStyles.miniBoldLabel);
        for (int s = 1; s <= 3; s++)
        {
            string line = $"{CSED_PlacementVillainArea.GetName(s)}: {stats[s].count}{unit} / 1万㎡あたり {stats[s].density:F1}{(stats[s].sparse ? "  ← 過疎" : "")}{(stats[s].mismatch > 0 ? $"  / 親の区域が違う {stats[s].mismatch}個" : "")}";
            EditorGUILayout.LabelField(line, stats[s].sparse ? EditorStyles.boldLabel : EditorStyles.label);
        }
    }

    // 「調整」: 選んでいるルートの情報と、ルート全体への操作(向きを逆にする・歩ける場所へ合わせる・高さをそろえる)
    private static void DrawRouteEditSettings()
    {
        CSED_PlacementHologramPreview.DrawToggle();
        CS_HologramSymbol hologram = CSED_PlacementHologramEdit.GetSelected();
        if (hologram != null)
        {
            CSED_PlacementHologramSettings.DrawSelected(hologram);
            return;
        }

        CSED_PlacementState.policeSnapNavMesh = EditorGUILayout.Toggle(new GUIContent("警察の点を歩ける場所へ", "警察の点を動かす時に、近く(3m以内)の、NavMeshの上へ合わせる"), CSED_PlacementState.policeSnapNavMesh);
        CSED_PlacementState.droneHeight = Mathf.Max(0.0f, EditorGUILayout.FloatField(new GUIContent("ドローンの高さ(m)", "下のボタンで、選んだドローンの全ての点を、真下の地面からこの高さにそろえる(点を動かす時は、元の高さを保つ)"), CSED_PlacementState.droneHeight));

        Transform route = CSED_PlacementRouteEdit.GetSelectedRoute();
        if (route == null)
        {
            EditorGUILayout.LabelField("ルートを選んでいません(Sceneビューで点をクリック)");
            return;
        }

        bool isPolice = route.GetComponent<CS_PoliceSquad>() != null;
        EditorGUILayout.LabelField($"選んでいるルート: {route.name}({(isPolice ? "警察" : "ドローン")}・点 {CSED_PlacementRouteEdit.GetPoints(route).Count}個)", EditorStyles.boldLabel);
        if (GUILayout.Button("巡回の向きを逆にする"))
        {
            CSED_PlacementRouteEdit.ReverseRoute(route);
            SceneView.RepaintAll();
        }

        if (isPolice)
        {
            if (GUILayout.Button("すべての点を歩ける場所(NavMesh)へ合わせる"))
            {
                Debug.Log($"CSED_PlacementWindow: {route.name} の点を {CSED_PlacementRouteEdit.SnapRouteToWalkable(route)}個、動かしました");
                SceneView.RepaintAll();
            }
        }
        else if (GUILayout.Button($"すべての点の高さを {CSED_PlacementState.droneHeight:0.#}m にそろえる"))
        {
            Debug.Log($"CSED_PlacementWindow: {route.name} の点を {CSED_PlacementRouteEdit.SetRouteHeight(route, CSED_PlacementState.droneHeight)}個、動かしました");
            SceneView.RepaintAll();
        }
    }

    private static void DrawPoliceSettings()
    {
        CSED_PlacementState.policeMembers = EditorGUILayout.IntSlider(new GUIContent("グループの人数", "離れて巡回する人数(1〜3人)"), CSED_PlacementState.policeMembers, 1, 3);
        CSED_PlacementState.policeSnapNavMesh = EditorGUILayout.Toggle(new GUIContent("巡回ポイントを歩ける場所へ", "クリックした点の近く(3m以内)の、NavMeshの上へ合わせる"), CSED_PlacementState.policeSnapNavMesh);
        DrawOverlaySettings(CSED_PlacementOverlay.Kind.Police);

        CS_PoliceSquad active = CSED_PlacementState.activeSquad;
        if (active != null)
        {
            EditorGUILayout.LabelField($"巡回ポイントを足している: {active.name}(ポイント {CSED_PlacementBuilder.CountPoints(active.transform)}個)");
            if (GUILayout.Button("確定する(Enter)")) CSED_PlacementSceneGUI.FinishPath();
        }
    }

    private static void DrawCameraSettings()
    {
        CSED_PlacementState.cameraMode = (CS_SecurityCamera.GazeMode)EditorGUILayout.Popup(new GUIContent("視線の動き", "範囲を塗りつぶす: 動かせる範囲の中を、横に往復しながら塗りつぶすように動く\nルート: 指定した点(または、正面の先の左右)を通って動く"), (int)CSED_PlacementState.cameraMode, new[] { "範囲を塗りつぶす", "ルート" });
        bool isArea = CSED_PlacementState.cameraMode == CS_SecurityCamera.GazeMode.Area;

        CSED_PlacementState.cameraHeightAuto = EditorGUILayout.Toggle(new GUIContent("高さを揃える", "オンなら、下の床から「取り付ける高さ」の位置に付ける(その高さに壁が無ければ、クリックした高さ)。オフなら、クリックした高さ"), CSED_PlacementState.cameraHeightAuto);
        using (new EditorGUI.DisabledScope(!CSED_PlacementState.cameraHeightAuto))
        {
            CSED_PlacementState.cameraHeight = Mathf.Max(0.5f, EditorGUILayout.FloatField("取り付ける高さ(m)", CSED_PlacementState.cameraHeight));
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("視線(次に置くカメラから反映。置いた後は、Inspectorで変える)", EditorStyles.boldLabel);
        CSED_PlacementState.cameraDiameter = Mathf.Max(0.5f, EditorGUILayout.FloatField(new GUIContent("大きさ(直径 m)", "視線の円の直径(セキュリティーライトの半分くらい)"), CSED_PlacementState.cameraDiameter));
        CSED_PlacementState.cameraGazeSpeed = Mathf.Max(0.1f, EditorGUILayout.FloatField("動く速さ(m/秒)", CSED_PlacementState.cameraGazeSpeed));
        CSED_PlacementState.cameraRangeRadius = Mathf.Max(1.0f, EditorGUILayout.FloatField(new GUIContent(isArea ? "範囲の距離(m)" : "動かせる距離(m)", "壁からの水平の距離の限界。この中にいるプレイヤーを追い続ける" + (isArea ? "。視線は、この範囲の中を塗りつぶすように動く" : "")), CSED_PlacementState.cameraRangeRadius));
        CSED_PlacementState.cameraRangeAngle = EditorGUILayout.Slider(new GUIContent(isArea ? "範囲の角度(度)" : "動かせる角度(度)", "正面を中心にした、左右の角度の限界" + (isArea ? "。視線は、この範囲の中を塗りつぶすように動く" : "")), CSED_PlacementState.cameraRangeAngle, 10.0f, 360.0f);

        if (!isArea) DrawCameraRouteSettings();
    }

    // 視線の動きが「ルート」の時の設定と、ルートの点を足している間の表示
    private static void DrawCameraRouteSettings()
    {
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("ルートの点を足さない時(左右に往復)", EditorStyles.boldLabel);
        CSED_PlacementState.cameraGazeForward = Mathf.Max(0.0f, EditorGUILayout.FloatField(new GUIContent("中心までの距離(m)", "壁から、往復の中心までの水平の距離"), CSED_PlacementState.cameraGazeForward));
        CSED_PlacementState.cameraMoveDistance = Mathf.Max(0.0f, EditorGUILayout.FloatField(new GUIContent("往復する距離(m)", "0なら動かない"), CSED_PlacementState.cameraMoveDistance));

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("ルートの点を足す時", EditorStyles.boldLabel);
        CSED_PlacementState.cameraLoop = EditorGUILayout.Toggle(new GUIContent("最後から最初へ戻って周回", "オフなら、最後の点で折り返して往復する。オンなら、最後の点から最初の点へ戻って周回する"), CSED_PlacementState.cameraLoop);

        CS_SecurityCamera active = CSED_PlacementState.activeCamera;
        if (active != null)
        {
            EditorGUILayout.LabelField($"視線の点を足している: {active.name}(点 {CSED_PlacementBuilder.CountPoints(active.transform.Find(CS_SecurityCamera.routeRootName))}個)");
            if (GUILayout.Button("確定する(Enter)")) CSED_PlacementSceneGUI.FinishPath();
        }
    }

    private void DrawApply()
    {
        EditorGUILayout.LabelField("プレハブへ反映", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("MainScene(Field.prefab のインスタンス)の上に置いた物は、シーンの上書きです。Field.prefab に入れると、他のシーンでも使えます(このツールで置いた物だけが対象。「調整」で足した点も含む)", MessageType.None);
        if (GUILayout.Button("置いた物を Field.prefab へ反映する"))
        {
            CSED_PlacementBuilder.ApplyCreatedToPrefab(out string message);
            Debug.Log($"CSED_PlacementWindow: {message}");
            ShowNotification(new GUIContent(message));
        }
    }
}
