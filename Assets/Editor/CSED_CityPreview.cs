#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// 編集中だけ、建物の部品(約9万個)の代わりに「編集用の街」(部品を結合した見た目だけの物)を出す。
/// 部品を出しておくと、シーンビューとプレハブモードが重いため。
///
/// ・部品(CS_BuildingPartsRoot を付けた物)は、非アクティブのまま保存する。Play開始時とビルド時は CSED_BuildingPartsActivator がオンにする
/// ・編集用の街は保存しない一時的な物で、選べない。当たり判定も無い
/// ・結合したメッシュはPCごとに作る(CSED_CityPreviewCache、Library に保存)。メニュー「Tools/建物/編集用の街を作り直す」
/// ・部品を直接触りたい時は、メニュー「Tools/建物/ゲーム用の部品を表示する」。保存する時は、自動で非アクティブに戻してから保存する
/// </summary>
[InitializeOnLoad]
public static class CSED_CityPreview
{
    private const string menuRebuild = "Tools/建物/編集用の街を作り直す";
    private const string menuShowParts = "Tools/建物/ゲーム用の部品を表示する";
    private const string previewPrefix = "CityPreview_";
    private const string showPartsKey = "CSED_CityPreview.showParts";

    // ゲーム用の部品を表示している間は、編集用の街を出さない(Unityを閉じるまで覚えておく)
    private static bool showParts
    {
        get => SessionState.GetBool(showPartsKey, false);
        set => SessionState.SetBool(showPartsKey, value);
    }

    static CSED_CityPreview()
    {
        EditorSceneManager.sceneOpened += (scene, mode) => RefreshScene(scene);

        // 保存しない物はシーンを閉じても消えず、次に開いたシーンに重なって見えるので、閉じる前に消す
        EditorSceneManager.sceneClosing += (scene, removing) => RemovePreviews(scene);
        PrefabStage.prefabStageOpened += stage => RefreshScene(stage.scene);
        EditorSceneManager.sceneSaving += (scene, path) => HidePartsBeforeSave(scene);
        PrefabStage.prefabSaving += root => HidePartsBeforeSave(root.scene);
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;

        // Unityの起動・スクリプトの読み込み直しの後に出し直す(残っている古い物は消す。メッシュは使い回す)
        EditorApplication.update += RefreshOnFirstUpdate;
    }

    private static void RefreshOnFirstUpdate()
    {
        EditorApplication.update -= RefreshOnFirstUpdate;
        RefreshAll();
    }

    // ----------------------------------------
    // メニュー
    // ----------------------------------------

    [MenuItem(menuRebuild)]
    private static void Rebuild()
    {
        List<CS_BuildingPartsRoot> roots = FindPartsRoots();
        if (roots.Count == 0)
        {
            Debug.LogWarning("[CityPreview] 開いているシーン・プレハブに、建物の部品(CS_BuildingPartsRoot)がありません。MainScene か Field のプレハブを開いてから押してください。");
            return;
        }

        double startTime = EditorApplication.timeSinceStartup;
        int partCount = 0;
        var done = new HashSet<string>();
        try
        {
            for (int i = 0; i < roots.Count; i++)
            {
                string key = GetKey(roots[i]);
                if (!done.Add(key)) continue;   // 同じ地区を2回作らない
                EditorUtility.DisplayProgressBar("編集用の街を作り直す", roots[i].name, (float)i / roots.Count);
                partCount += BuildData(roots[i], key);
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        RefreshAll();
        double seconds = EditorApplication.timeSinceStartup - startTime;
        Debug.Log($"[CityPreview] 編集用の街を作り直しました({done.Count}か所、部品 {partCount} 個、{seconds:F1}秒)。");
    }

    [MenuItem(menuShowParts)]
    private static void ToggleShowParts()
    {
        showParts = !showParts;
        foreach (CS_BuildingPartsRoot root in FindPartsRoots())
        {
            if (showParts) root.gameObject.SetActive(true);
            else HideParts(root);
        }
        RefreshAll();
    }

    [MenuItem(menuShowParts, true)]
    private static bool ToggleShowPartsValidate()
    {
        Menu.SetChecked(menuShowParts, showParts);
        return !EditorApplication.isPlayingOrWillChangePlaymode;
    }

    // ----------------------------------------
    // 編集用の街を出す・消す
    // ----------------------------------------

    /// <summary>
    /// 開いているすべてのシーンとプレハブの、編集用の街を作り直す。
    /// </summary>
    private static void RefreshAll()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;

        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            RefreshScene(SceneManager.GetSceneAt(i));
        }
        PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
        if (stage != null) RefreshScene(stage.scene);
    }

    /// <summary>
    /// シーンの編集用の街を消して、非アクティブの部品の代わりに出し直す。
    /// </summary>
    private static void RefreshScene(Scene scene)
    {
        if (!scene.IsValid() || !scene.isLoaded || EditorApplication.isPlayingOrWillChangePlaymode) return;

        RemovePreviews(scene);

        double startTime = EditorApplication.timeSinceStartup;
        int createdCount = 0;
        var missing = new List<string>();
        foreach (CS_BuildingPartsRoot root in FindPartsRoots(scene))
        {
            if (root.gameObject.activeSelf) continue;   // 部品が出ているなら要らない

            CSED_CityPreviewCache.Area area = CSED_CityPreviewCache.Load(GetKey(root));
            if (area == null)
            {
                missing.Add(root.name);
                continue;
            }
            CreatePreview(root, area, scene);
            createdCount++;
        }

        if (createdCount > 0)
        {
            double seconds = EditorApplication.timeSinceStartup - startTime;
            Debug.Log($"[CityPreview] {scene.name}: 編集用の街を {createdCount} か所に出しました({seconds:F1}秒)。");
        }
        if (missing.Count > 0)
        {
            Debug.LogWarning($"[CityPreview] {string.Join("、", missing)} の編集用の街がまだありません。メニュー「{menuRebuild}」を押してください(このPCで1回だけ。建物が変わった時も押し直す)。");
        }
    }

    /// <summary>
    /// 部品の代わりに、結合したメッシュを描く物を出す(保存しない・選べない)。
    /// </summary>
    private static void CreatePreview(CS_BuildingPartsRoot root, CSED_CityPreviewCache.Area area, Scene scene)
    {
        string sourcePath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root.gameObject);
        if (!string.IsNullOrEmpty(sourcePath) && area.sourceHash != AssetDatabase.GetAssetDependencyHash(sourcePath).ToString())
        {
            Debug.LogWarning($"[CityPreview] {root.name} の建物が、編集用の街を作った後に変わっています。メニュー「{menuRebuild}」を押すと反映されます。");
        }

        var preview = new GameObject(previewPrefix + root.name) { hideFlags = HideFlags.DontSave | HideFlags.NotEditable };
        SceneManager.MoveGameObjectToScene(preview, scene);
        preview.transform.SetPositionAndRotation(root.transform.position, root.transform.rotation);
        preview.transform.localScale = root.transform.lossyScale;

        foreach (CSED_CityPreviewCache.Part entry in area.parts)
        {
            if (entry.mesh == null) continue;

            var child = new GameObject(entry.mesh.name) { hideFlags = HideFlags.DontSave | HideFlags.NotEditable, layer = entry.layer };
            child.transform.SetParent(preview.transform, false);
            child.AddComponent<MeshFilter>().sharedMesh = entry.mesh;

            MeshRenderer renderer = child.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = entry.material;
            renderer.shadowCastingMode = entry.shadowCastingMode;
            renderer.receiveShadows = entry.receiveShadows;
            renderer.lightProbeUsage = entry.lightProbeUsage;
            renderer.reflectionProbeUsage = entry.reflectionProbeUsage;
            renderer.renderingLayerMask = entry.renderingLayerMask;
            renderer.rayTracingMode = RayTracingMode.Static;
        }

        // クリックで選べると、間違えて触ろうとするので選べなくする
        SceneVisibilityManager.instance.DisablePicking(preview, true);
    }

    /// <summary>
    /// シーンにある編集用の街を消す。
    /// </summary>
    public static void RemovePreviews(Scene scene)
    {
        if (!scene.IsValid() || !scene.isLoaded) return;

        foreach (GameObject rootObject in scene.GetRootGameObjects())
        {
            if (rootObject.name.StartsWith(previewPrefix) && (rootObject.hideFlags & HideFlags.DontSave) != 0)
            {
                Object.DestroyImmediate(rootObject);
            }
        }
    }

    /// <summary>
    /// すべての編集用の街を消す(Playの前。メッシュは残しておき、Playの後に使い回す)。
    /// </summary>
    private static void RemoveAll()
    {
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            RemovePreviews(SceneManager.GetSceneAt(i));
        }
        PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
        if (stage != null) RemovePreviews(stage.scene);
    }

    private static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        // Play中は部品を結合して使うので、編集用の街は要らない
        if (state == PlayModeStateChange.ExitingEditMode) RemoveAll();
        else if (state == PlayModeStateChange.EnteredEditMode)
        {
            RefreshAll();
        }
    }

    // ----------------------------------------
    // 保存
    // ----------------------------------------

    /// <summary>
    /// 保存の前に、表示していた部品を非アクティブに戻し、編集用の街に切り替える。
    /// </summary>
    private static void HidePartsBeforeSave(Scene scene)
    {
        List<CS_BuildingPartsRoot> roots = FindPartsRoots(scene);
        bool changed = false;
        foreach (CS_BuildingPartsRoot root in roots)
        {
            if (!root.gameObject.activeSelf) continue;
            HideParts(root);
            changed = true;
        }
        if (!changed) return;

        showParts = false;
        // 保存の途中でオブジェクトを増やさないよう、保存が終わってから出す
        EditorApplication.delayCall += RefreshAll;
    }

    /// <summary>
    /// 部品を非アクティブにする。元のPrefabで非アクティブなら、上書きを消して元に揃える(上書きを残さない)。
    /// </summary>
    private static void HideParts(CS_BuildingPartsRoot root)
    {
        GameObject target = root.gameObject;
        GameObject source = PrefabUtility.GetCorrespondingObjectFromSource(target);
        if (source != null && !source.activeSelf && PrefabUtility.IsPartOfPrefabInstance(target))
        {
            var serialized = new SerializedObject(target);
            PrefabUtility.RevertPropertyOverride(serialized.FindProperty("m_IsActive"), InteractionMode.AutomatedAction);
        }
        if (target.activeSelf) target.SetActive(false);
    }

    // ----------------------------------------
    // 結合したメッシュを作る
    // ----------------------------------------

    /// <summary>
    /// 部品を結合して、このPC用のファイルに保存する。結合した部品の数を返す。
    /// </summary>
    private static int BuildData(CS_BuildingPartsRoot root, string key)
    {
        // 部品の中で非アクティブな物は除く(部品の一番上は非アクティブで保存しているので、そこは見ない)
        var renderers = new List<MeshRenderer>();
        foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (IsActiveBelow(renderer.transform, root.transform)) renderers.Add(renderer);
        }
        List<CSED_BuildingMeshCombiner.CombinedMesh> combined = CSED_BuildingMeshCombiner.Combine(renderers, false, root.transform, out List<MeshRenderer> sources);

        var area = new CSED_CityPreviewCache.Area();
        string sourcePath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root.gameObject);
        area.sourceHash = string.IsNullOrEmpty(sourcePath) ? "" : AssetDatabase.GetAssetDependencyHash(sourcePath).ToString();
        foreach (CSED_BuildingMeshCombiner.CombinedMesh part in combined)
        {
            area.parts.Add(new CSED_CityPreviewCache.Part
            {
                mesh = part.mesh,
                material = part.material,
                layer = part.template.gameObject.layer,
                shadowCastingMode = part.template.shadowCastingMode,
                receiveShadows = part.template.receiveShadows,
                lightProbeUsage = part.template.lightProbeUsage,
                reflectionProbeUsage = part.template.reflectionProbeUsage,
                renderingLayerMask = part.template.renderingLayerMask,
            });
        }
        CSED_CityPreviewCache.Save(key, area);
        return sources.Count;
    }

    // ----------------------------------------
    // 探す
    // ----------------------------------------

    private static List<CS_BuildingPartsRoot> FindPartsRoots()
    {
        var result = new List<CS_BuildingPartsRoot>();
        PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
        if (stage != null) result.AddRange(FindPartsRoots(stage.scene));
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            result.AddRange(FindPartsRoots(SceneManager.GetSceneAt(i)));
        }
        return result;
    }

    private static List<CS_BuildingPartsRoot> FindPartsRoots(Scene scene)
    {
        var result = new List<CS_BuildingPartsRoot>();
        if (!scene.IsValid() || !scene.isLoaded) return result;

        foreach (GameObject rootObject in scene.GetRootGameObjects())
        {
            result.AddRange(rootObject.GetComponentsInChildren<CS_BuildingPartsRoot>(true));
        }
        return result;
    }

    /// <summary>
    /// 部品ごとのファイル名。元のPrefab(Area01など)で分ける。
    /// </summary>
    private static string GetKey(CS_BuildingPartsRoot root)
    {
        string sourcePath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root.gameObject);
        return string.IsNullOrEmpty(sourcePath) ? root.name : Path.GetFileNameWithoutExtension(sourcePath);
    }

    /// <summary>
    /// target から top の手前まで(top は含まない)がすべてアクティブかを返す。
    /// </summary>
    private static bool IsActiveBelow(Transform target, Transform top)
    {
        for (Transform current = target; current != null && current != top; current = current.parent)
        {
            if (!current.gameObject.activeSelf) return false;
        }
        return true;
    }
}
#endif
