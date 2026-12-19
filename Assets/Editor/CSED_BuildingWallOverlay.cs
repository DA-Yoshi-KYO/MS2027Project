#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using HoudiniEngineUnity;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEditor.Search;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// ビルの壁を変えるための、Sceneビューの隅の表示。ベイク後のエリアPrefabが置かれたシーンでだけ出る。
///
/// ・ビルをクリック、Shift+クリック、ドラッグで選び、マテリアルの見本を押すと壁が変わる
/// ・ビルを選ばずに見本を押すと枠が付き、次にクリックやドラッグしたビルの壁が変わる
/// ・「+」かドラッグでマテリアルを見本に登録し、「×」で外す(マテリアルのファイルは変えない)
/// ・「クリックでビルを選ぶ」を外すと、Unityの普段の選び方に戻る
/// </summary>
// 右下は「Cameras」の表示と重なるので、最初は左側に出す
[Overlay(typeof(SceneView), "building-wall-panel", "ビルの壁", true,
    defaultDockZone = DockZone.LeftColumn, defaultDockPosition = DockPosition.Bottom, defaultLayout = Layout.Panel)]
public class CSED_BuildingWallOverlay : Overlay, ITransientOverlay
{
    private const float panelWidth = 220f;
    private const float thumbnailSize = 64f;
    private const float deleteButtonSize = 16f;
    private const float frameWidth = 3f;
    private const int columnCount = 3;

    // これより短い動きは、ドラッグではなくクリックとみなす(ピクセル)
    private const float clickDistance = 5f;

    private static readonly int controlHint = "CSED_BuildingWallOverlay".GetHashCode();

    private static bool hasBuildings;
    private static List<Material> materials = new List<Material>();
    private static Vector2 dragStart;

    // 先に見本を押して、これからビルに付けるマテリアル。無ければ null
    private static Material heldMaterial;

    private static bool pickEnabled
    {
        get => SessionState.GetBool("CSED_BuildingWallOverlay.pick", true);
        set => SessionState.SetBool("CSED_BuildingWallOverlay.pick", value);
    }

    public bool visible => hasBuildings;

    [InitializeOnLoadMethod]
    private static void Initialize()
    {
        SceneView.duringSceneGui += OnSceneGui;
        EditorApplication.hierarchyChanged += Refresh;
        EditorApplication.projectChanged += Refresh;
        EditorApplication.update += RefreshOnFirstUpdate;
    }

    private static void RefreshOnFirstUpdate()
    {
        EditorApplication.update -= RefreshOnFirstUpdate;
        Refresh();
    }

    private static void Refresh()
    {
        hasBuildings = !EditorApplication.isPlayingOrWillChangePlaymode && CSED_BuildingWallPainter.GetBuildings().Count > 0;
        materials = hasBuildings ? CSED_BuildingWallPainter.LoadMaterials() : new List<Material>();
    }

    // ----------------------------------------
    // 隅の表示
    // ----------------------------------------

    public override VisualElement CreatePanelContent()
    {
        var container = new IMGUIContainer(DrawPanel);
        container.style.width = panelWidth;
        return container;
    }

    private static void DrawPanel()
    {
        ReceiveDrag();
        List<GameObject> selected = GetSelectedBuildings();
        pickEnabled = EditorGUILayout.ToggleLeft("クリックでビルを選ぶ", pickEnabled);
        DrawHdaToggle();

        EditorGUILayout.LabelField(GetGuide(selected), EditorStyles.boldLabel);
        DrawMaterialButtons(selected);

        EditorGUILayout.Space();
        DrawRandomButton();
        DrawSaveButtons();
    }

    private static string GetGuide(List<GameObject> selected)
    {
        if (heldMaterial != null) return "色を付けるビルをクリック";
        if (selected.Count == 0) return "ビルか見本をクリック";
        return "選択中: " + (selected.Count == 1 ? selected[0].name : $"{selected.Count} 棟");
    }

    /// <summary>
    /// ベイク前のHDAの出力は、ベイク後のビルと同じ場所に重なるので、隠せるようにする。
    /// </summary>
    private static void DrawHdaToggle()
    {
        HEU_GeoSync[] syncs = Object.FindObjectsByType<HEU_GeoSync>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        if (syncs.Length == 0) return;

        bool hidden = SceneVisibilityManager.instance.IsHidden(syncs[0].gameObject);
        bool next = EditorGUILayout.ToggleLeft("HDAの出力を隠す", hidden);
        if (next == hidden) return;

        GameObject[] targets = syncs.Select(sync => sync.gameObject).ToArray();
        if (next) SceneVisibilityManager.instance.Hide(targets, true);
        else SceneVisibilityManager.instance.Show(targets, true);
    }

    private static void DrawMaterialButtons(List<GameObject> selected)
    {
        // 最後の1つは「+」
        for (int i = 0; i <= materials.Count; i += columnCount)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                for (int j = i; j < i + columnCount && j <= materials.Count; j++)
                {
                    if (j < materials.Count) DrawMaterialButton(materials[j], selected);
                    else DrawAddButton();
                }
            }
        }
        using (new EditorGUI.DisabledScope(selected.Count == 0))
        {
            if (GUILayout.Button("元の壁に戻す")) CSED_BuildingWallPainter.Paint(selected, null);
        }
    }

    private static void DrawMaterialButton(Material material, List<GameObject> selected)
    {
        if (material == null) return;

        using (new EditorGUILayout.VerticalScope(GUILayout.Width(thumbnailSize)))
        {
            Rect rect = GUILayoutUtility.GetRect(thumbnailSize, thumbnailSize, GUILayout.Width(thumbnailSize), GUILayout.Height(thumbnailSize));
            Rect deleteRect = new Rect(rect.xMax - deleteButtonSize, rect.y, deleteButtonSize, deleteButtonSize);

            // 「×」は見本の上に重なるので、見本のボタンより先にクリックを受け取る
            Event current = Event.current;
            if (current.type == EventType.MouseDown && current.button == 0 && deleteRect.Contains(current.mousePosition))
            {
                current.Use();
                EditorApplication.delayCall += () => RemoveFromList(material);
            }

            // 見本の画像は後から出来上がるので、できるまでは小さいアイコンを出す
            Texture preview = AssetPreview.GetAssetPreview(material);
            if (preview == null) preview = AssetPreview.GetMiniThumbnail(material);
            if (GUI.Button(rect, new GUIContent(preview, material.name))) PressMaterial(material, selected);

            if (heldMaterial == material) DrawFrame(rect);
            GUI.Label(deleteRect, new GUIContent("×", "見本から外す(ファイルは消えません)"), EditorStyles.miniButton);
            GUILayout.Label(new GUIContent(material.name, material.name), EditorStyles.miniLabel, GUILayout.Width(thumbnailSize));
        }
    }

    /// <summary>
    /// ビルを選んでいれば、すぐ色を付ける。選んでいなければ、次にクリックしたビルに付ける。
    /// </summary>
    private static void PressMaterial(Material material, List<GameObject> selected)
    {
        if (heldMaterial == material)
        {
            heldMaterial = null;
            return;
        }
        if (selected.Count > 0)
        {
            heldMaterial = null;
            CSED_BuildingWallPainter.Paint(selected, material);
            return;
        }
        heldMaterial = material;
        pickEnabled = true;
    }

    private static void DrawFrame(Rect rect)
    {
        Color color = new Color(1f, 0.7f, 0f);
        EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, frameWidth), color);
        EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - frameWidth, rect.width, frameWidth), color);
        EditorGUI.DrawRect(new Rect(rect.x, rect.y, frameWidth, rect.height), color);
        EditorGUI.DrawRect(new Rect(rect.xMax - frameWidth, rect.y, frameWidth, rect.height), color);
    }

    private static void DrawAddButton()
    {
        GUIContent content = new GUIContent("+", "マテリアルを見本に登録する(ここへドラッグしても登録できます)");
        if (!GUILayout.Button(content, GUILayout.Width(thumbnailSize), GUILayout.Height(thumbnailSize))) return;

        // ShowObjectPicker ではマテリアルが一覧に出なかったため、アセットの検索(adb)を指定して開く
        SearchContext context = SearchService.CreateContext("adb", "t:Material ");
        SearchService.ShowPicker(context, (item, canceled) =>
        {
            if (!canceled && item?.ToObject() is Material material) AddToList(new[] { material });
        }, title: "マテリアル");
    }

    /// <summary>
    /// Projectウィンドウからドラッグしたマテリアルを、見本に登録する。
    /// </summary>
    private static void ReceiveDrag()
    {
        Event current = Event.current;
        if (current.type != EventType.DragUpdated && current.type != EventType.DragPerform) return;

        List<Material> dragged = DragAndDrop.objectReferences.OfType<Material>().ToList();
        if (dragged.Count == 0) return;

        DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
        if (current.type == EventType.DragPerform)
        {
            DragAndDrop.AcceptDrag();
            AddToList(dragged);
        }
        current.Use();
    }

    private static void AddToList(IEnumerable<Material> added)
    {
        CSED_BuildingWallPainter.AddMaterials(added);
        Refresh();
        SceneView.RepaintAll();
    }

    /// <summary>
    /// 見本から外す。ファイルと、ビルに付けた色は変えない。
    /// </summary>
    private static void RemoveFromList(Material material)
    {
        if (material == null) return;

        if (heldMaterial == material) heldMaterial = null;
        CSED_BuildingWallPainter.RemoveMaterial(material);
        Refresh();
        SceneView.RepaintAll();
    }

    private static void DrawRandomButton()
    {
        using (new EditorGUI.DisabledScope(materials.Count == 0))
        {
            if (!GUILayout.Button("全部のビルをランダムにする")) return;
        }

        List<GameObject> buildings = CSED_BuildingWallPainter.GetBuildings();
        bool accepted = EditorUtility.DisplayDialog("ビルの壁",
            $"このシーンのビル {buildings.Count} 棟すべての色が上書きされます。よいですか?", "はい", "いいえ");
        if (accepted) CSED_BuildingWallPainter.PaintRandom(buildings, materials);
    }

    private static void DrawSaveButtons()
    {
        int count = CSED_BuildingWallPending.instance.count;
        using (new EditorGUI.DisabledScope(count == 0))
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button($"保存(未保存 {count} 棟)")) CSED_BuildingWallPainter.Save();
            if (GUILayout.Button("取り消す", GUILayout.Width(60f)) &&
                EditorUtility.DisplayDialog("ビルの壁", $"未保存の {count} 棟の変更を捨てます。よいですか?", "はい", "いいえ"))
            {
                CSED_BuildingWallPainter.Discard();
            }
        }
    }

    private static List<GameObject> GetSelectedBuildings()
    {
        return Selection.gameObjects.Select(CSED_BuildingWallPainter.FindBuilding).Where(b => b != null).Distinct().ToList();
    }

    // ----------------------------------------
    // クリックとドラッグで選ぶ
    // ----------------------------------------

    private static void OnSceneGui(SceneView sceneView)
    {
        if (!hasBuildings || !pickEnabled) return;

        Event current = Event.current;
        int id = GUIUtility.GetControlID(controlHint, FocusType.Passive);
        bool isDragging = GUIUtility.hotControl == id;
        switch (current.GetTypeForControl(id))
        {
            case EventType.Layout:
                // 移動の矢印などに触れていない時だけ、クリックを受け取る
                if (!Tools.viewToolActive) HandleUtility.AddDefaultControl(id);
                break;
            case EventType.MouseDown:
                if (current.button != 0 || current.alt || Tools.viewToolActive || HandleUtility.nearestControl != id) break;
                GUIUtility.hotControl = id;
                dragStart = current.mousePosition;
                current.Use();
                break;
            case EventType.MouseDrag:
                if (!isDragging) break;
                sceneView.Repaint();
                current.Use();
                break;
            case EventType.MouseUp:
                if (!isDragging) break;
                GUIUtility.hotControl = 0;
                Select(current.mousePosition, current.shift);
                current.Use();
                break;
            case EventType.Repaint:
                if (isDragging) DrawDragRect(current.mousePosition);
                break;
        }
    }

    private static void Select(Vector2 mousePosition, bool add)
    {
        List<GameObject> picked;
        if (Vector2.Distance(dragStart, mousePosition) < clickDistance)
        {
            GameObject part = HandleUtility.PickGameObject(mousePosition, false);
            GameObject building = CSED_BuildingWallPainter.FindBuilding(part);

            // ビル以外を押した時は、普段と同じものを選ぶ
            GameObject target = building != null ? building : HandleUtility.PickGameObject(mousePosition, true);
            picked = new List<GameObject>();
            if (target != null) picked.Add(target);
        }
        else
        {
            GameObject[] parts = HandleUtility.PickRectObjects(GetDragRect(mousePosition), false);
            picked = parts.Select(CSED_BuildingWallPainter.FindBuilding).Where(b => b != null).Distinct().ToList();
        }

        // 先に見本を押している時は、選ばずに色を付ける
        if (heldMaterial != null)
        {
            List<GameObject> buildings = picked.Where(p => CSED_BuildingWallPainter.FindBuilding(p) == p).ToList();
            if (buildings.Count > 0) CSED_BuildingWallPainter.Paint(buildings, heldMaterial);
            return;
        }

        if (!add)
        {
            Selection.objects = picked.ToArray();
            return;
        }

        // Shift を押しながら選択中のビルを1つ押した時は、選択から外す
        List<Object> selection = Selection.objects.ToList();
        bool isRemoving = picked.Count == 1 && selection.Contains(picked[0]);
        if (isRemoving) selection.Remove(picked[0]);
        else selection.AddRange(picked.Where(p => !selection.Contains(p)));
        Selection.objects = selection.ToArray();
    }

    private static Rect GetDragRect(Vector2 mousePosition)
    {
        Vector2 min = Vector2.Min(dragStart, mousePosition);
        return new Rect(min, Vector2.Max(dragStart, mousePosition) - min);
    }

    private static void DrawDragRect(Vector2 mousePosition)
    {
        Handles.BeginGUI();
        EditorGUI.DrawRect(GetDragRect(mousePosition), new Color(0.3f, 0.6f, 1f, 0.2f));
        Handles.EndGUI();
    }
}
#endif
