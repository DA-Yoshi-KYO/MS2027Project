using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;
using UnityEngine.UIElements;

/*
 * 巡回エディタのSceneビューのツールバー(Overlay)
 * スポーン位置(CS_VillainSpawnPoint)を選んでいる間だけ、Sceneビューに自動で出る
 *
 * 制作者：　中出峻輔
 */

// ========================================
/*
 * メモ
 * ・ボタン
 *   巡回を置く / 巡回ポイントを置く / 実行役を置く / 見張りを置く: 押している間だけ、Sceneビューのクリックで置く(もう一度押す・Escで外す)
 *   今巡回ポイントを足している悪人を、ルートの色付きで表示する(悪人・ポイント・線をクリックすると切り替わる)
 *   犯罪実行役を選んでいる時は、その実行役を表示する
 *   ▶ 再生 / ■ 停止: プレイせずにSceneビューで悪人を動かす(CSED_VillainPatrolPreview)
 *   真上から見る: Sceneビューを真上からの2D表示にする(もう一度押すと元の視点。CSED_VillainPatrolTopView)
 *   合わせ直す: 真上から見ている時に、路地裏・ルート・実行役が全部入るよう合わせ直す
 *   エリア分けを表示: エリア分け(CS_CrimeAreaLayout)の扇形の表示をオン・オフする(エリア分けが無いシーンでは出さない)
 *   警察の巡回を表示: 警察の巡回路と、近すぎる悪人の表示をオン・オフする。オンの間は、一番近い警察の巡回までの距離を出す
 *   調べ直す: 警察の巡回路を求め直す(巡回ポイントを動かした時) / 一覧: 警察の巡回に近いスポーン位置をConsoleに出す
 * ・パターン(アセット): 使っているパターン、同じパターンを使っているスポーン位置の数
 *   複製: 今のパターンを写した新しいアセットにする(このスポーン位置だけ変えたい時)
 * ・表示は IMGUIContainer で描く。状態が変わったら CSED_VillainPatrolEditorState.onChanged で描き直す
 */
// ========================================

[Overlay(typeof(SceneView), "VillainPatrolOverlay", "巡回", defaultDisplay = true)]
public class CSED_VillainPatrolOverlay : Overlay, ITransientOverlay
{
    private static readonly List<CSED_VillainPatrolOverlay> _overlays = new List<CSED_VillainPatrolOverlay>();

    private IMGUIContainer _container;

    // スポーン位置を選んでいる間だけ出す
    public bool visible => CSED_VillainPatrolEditorState.GetSpawnPoint() != null;

    public override void OnCreated()
    {
        _overlays.Add(this);
        CSED_VillainPatrolEditorState.onChanged += Repaint;
    }

    public override void OnWillBeDestroyed()
    {
        _overlays.Remove(this);
        CSED_VillainPatrolEditorState.onChanged -= Repaint;
    }

    public override VisualElement CreatePanelContent()
    {
        _container = new IMGUIContainer(OnGUI);
        _container.style.minWidth = 260f;
        return _container;
    }

    public static void RepaintAll()
    {
        foreach (CSED_VillainPatrolOverlay overlay in _overlays)
        {
            overlay.Repaint();
        }
    }

    private void Repaint()
    {
        _container?.MarkDirtyRepaint();
    }

    private void OnGUI()
    {
        CS_VillainSpawnPoint spawnPoint = CSED_VillainPatrolEditorState.GetSpawnPoint();
        if (spawnPoint == null) return;

        CS_VillainPatrolRoute route = spawnPoint.GetComponent<CS_VillainPatrolRoute>();
        CSO_VillainPatrolPattern pattern = route != null ? route.pattern : null;

        DrawPattern(spawnPoint, route, pattern);
        DrawTools();
        DrawTopView(containerWindow as SceneView);
        DrawAreaToggle();
        DrawPoliceRoutes(spawnPoint);
        DrawCurrentRoute(pattern);
        DrawPlayback(pattern);
    }

    // 使っているパターンと、同じパターンを使っているスポーン位置の数・複製
    private static void DrawPattern(CS_VillainSpawnPoint spawnPoint, CS_VillainPatrolRoute route, CSO_VillainPatrolPattern pattern)
    {
        if (pattern == null)
        {
            EditorGUILayout.LabelField("「巡回を置く」「実行役を置く」「見張りを置く」で作ります", EditorStyles.miniLabel);
            return;
        }

        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.LabelField(pattern.name, EditorStyles.miniBoldLabel);
        if (GUILayout.Button("複製", EditorStyles.miniButton, GUILayout.Width(40f)))
        {
            Undo.RecordObject(route, "巡回パターンを複製");
            route.pattern = CSED_VillainPatrolEditorState.CreatePatternAsset(spawnPoint.name, pattern);
            CSED_VillainPatrolEditorState.MarkDirty(route);
            CSED_VillainPatrolEditorState.NotifyChanged();
            GUIUtility.ExitGUI();
        }
        EditorGUILayout.EndHorizontal();

        int usage = CSED_VillainPatrolEditorState.CountUsage(pattern);
        if (usage > 1) EditorGUILayout.HelpBox($"このパターンを {usage} か所のスポーン位置で使っています。変更は全部に反映されます", MessageType.Info);
    }

    private static void DrawTools()
    {
        EditorGUILayout.BeginHorizontal();
        DrawToolButton("巡回を置く", CSED_VillainPatrolEditorState.Tool.PlaceVillain);
        DrawToolButton("巡回ポイントを置く", CSED_VillainPatrolEditorState.Tool.PlacePoint);
        EditorGUILayout.EndHorizontal();
        EditorGUILayout.BeginHorizontal();
        DrawToolButton("実行役を置く", CSED_VillainPatrolEditorState.Tool.PlaceExecutor);
        DrawToolButton("見張りを置く", CSED_VillainPatrolEditorState.Tool.PlaceGuard);
        EditorGUILayout.EndHorizontal();
    }

    private static void DrawTopView(SceneView sceneView)
    {
        EditorGUILayout.BeginHorizontal();
        bool isActive = CSED_VillainPatrolTopView.isActive;
        if (GUILayout.Toggle(isActive, "真上から見る", EditorStyles.miniButton) != isActive)
        {
            CSED_VillainPatrolTopView.Toggle(sceneView != null ? sceneView : SceneView.lastActiveSceneView);
        }
        using (new EditorGUI.DisabledScope(!isActive))
        {
            if (GUILayout.Button("合わせ直す", EditorStyles.miniButton, GUILayout.Width(70f))) CSED_VillainPatrolTopView.Frame();
        }
        EditorGUILayout.EndHorizontal();
    }

    // 警察の巡回路の表示と、一番近い警察の巡回までの距離
    private static void DrawPoliceRoutes(CS_VillainSpawnPoint spawnPoint)
    {
        EditorGUILayout.BeginHorizontal();
        bool show = CSED_VillainPoliceRoutes.show;
        if (GUILayout.Toggle(show, "警察の巡回を表示", EditorStyles.miniButton) != show) CSED_VillainPoliceRoutes.show = !show;
        if (GUILayout.Button("調べ直す", EditorStyles.miniButton, GUILayout.Width(56f)))
        {
            CSED_VillainPoliceRoutes.MarkDirty();
            CSED_VillainPatrolEditorState.NotifyChanged();
        }
        if (GUILayout.Button("一覧", EditorStyles.miniButton, GUILayout.Width(36f))) CSED_VillainPoliceRoutes.Report();
        EditorGUILayout.EndHorizontal();

        if (!CSED_VillainPoliceRoutes.show) return;

        CSED_VillainPoliceRoutes.Nearest nearest = CSED_VillainPoliceRoutes.GetNearest(spawnPoint);
        if (!nearest.found)
        {
            EditorGUILayout.LabelField("近くに警察の巡回はありません", EditorStyles.miniLabel);
            return;
        }

        string text = $"警察の巡回まで {nearest.distance:0.0}m(視界 {nearest.route.viewDistance:0}m)";
        if (nearest.isDanger) EditorGUILayout.HelpBox(text + "\n近すぎます。通りかかった警察に倒されます", MessageType.Warning);
        else EditorGUILayout.LabelField(text, EditorStyles.miniLabel);
    }

    // エリア分けの表示のオン・オフ(エリア分けがある時だけ)
    private static void DrawAreaToggle()
    {
        if (CS_CrimeAreaLayout.FindForEditor() == null) return;

        bool show = CS_CrimeAreaLayout.showInEditor;
        if (GUILayout.Toggle(show, "エリア分けを表示", EditorStyles.miniButton) != show)
        {
            CS_CrimeAreaLayout.showInEditor = !show;
        }
    }

    private static void DrawToolButton(string label, CSED_VillainPatrolEditorState.Tool tool)
    {
        bool isOn = CSED_VillainPatrolEditorState.tool == tool;
        bool pressed = GUILayout.Toggle(isOn, label, EditorStyles.miniButton);
        if (pressed == isOn) return;

        CSED_VillainPatrolEditorState.tool = pressed ? tool : CSED_VillainPatrolEditorState.Tool.None;
    }

    // 今ポイントを足している悪人(ルートの色付き)
    private static void DrawCurrentRoute(CSO_VillainPatrolPattern pattern)
    {
        int executor = CSED_VillainPatrolEditorState.selectedExecutor;
        if (pattern != null && executor >= 0 && executor < pattern.executors.Count)
        {
            EditorGUILayout.LabelField($"{CSED_VillainPatrolLabels.GetExecutorName(executor, pattern.executors[executor].motion)} を選択中", EditorStyles.miniBoldLabel);
            return;
        }

        int index = CSED_VillainPatrolEditorState.selectedRoute;
        bool hasRoute = pattern != null && index >= 0 && index < pattern.routes.Count;

        Rect rect = EditorGUILayout.GetControlRect();
        if (!hasRoute)
        {
            EditorGUI.LabelField(rect, "悪人なし", EditorStyles.miniLabel);
            return;
        }

        Rect swatch = new Rect(rect.x, rect.y + 3f, 12f, rect.height - 6f);
        EditorGUI.DrawRect(swatch, pattern.routes[index].color);
        rect.xMin += 18f;
        EditorGUI.LabelField(rect, $"{CSED_VillainPatrolLabels.GetRouteName(index)} に追加", EditorStyles.miniBoldLabel);
    }

    private static void DrawPlayback(CSO_VillainPatrolPattern pattern)
    {
        EditorGUILayout.BeginHorizontal();
        using (new EditorGUI.DisabledScope(pattern == null || pattern.slotCount == 0))
        {
            bool isPlaying = CSED_VillainPatrolEditorState.isPlaying;
            if (GUILayout.Button(isPlaying ? "■ 停止" : "▶ 再生", EditorStyles.miniButton, GUILayout.Width(70f)))
            {
                CSED_VillainPatrolEditorState.SetPlaying(!isPlaying);
            }
        }
        EditorGUILayout.LabelField($"{CSED_VillainPatrolEditorState.playTime:0.0}秒", EditorStyles.miniLabel);
        EditorGUILayout.EndHorizontal();

        if (CSED_VillainPatrolEditorState.tool != CSED_VillainPatrolEditorState.Tool.None)
        {
            EditorGUILayout.LabelField("Sceneビューをクリックして置く(Escで外す)", EditorStyles.miniLabel);
        }
    }
}
