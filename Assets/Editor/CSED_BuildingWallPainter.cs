#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// ベイク後のビルの壁のマテリアルを、ビルごとに変える処理。画面の操作は CSED_BuildingWallOverlay。
///
/// ・変えた直後は、シーンの見た目だけが変わる(シーンにもPrefabにも書き込まない)
/// ・Save で、ビルのPrefabにまとめて書き込み、どのビルをどう変えたかを表(CSO_BuildingWallTable)に残す
/// ・ベイクの最後に ApplySaved が呼ばれ、同じ名前のビルに前の色を付け直す
/// ・窓のマテリアルは変えない
/// </summary>
[InitializeOnLoad]
public static class CSED_BuildingWallPainter
{
    private const string tablePath = CSED_HdaTopOutputBaker.baseFolder + "/DB_BuildingWallTable.asset";

    // FBXの状態で、壁に使われているマテリアルの名前に入っている文字(M_Bld_Module_01、MTV_Bld_Module_01 など)
    private const string wallMaterialKeyword = "Bld_Module";

    private static CSED_BuildingWallPending pending => CSED_BuildingWallPending.instance;

    static CSED_BuildingWallPainter()
    {
        Undo.undoRedoPerformed += () => RefreshScenes(true);
        EditorSceneManager.sceneOpened += (scene, mode) => RefreshScene(scene, true);

        // 見た目だけの変更がシーンのファイルに入らないように、保存の間だけ元に戻す
        EditorSceneManager.sceneSaving += (scene, path) => HideBeforeSave(scene);
        EditorSceneManager.sceneSaved += scene => RefreshScene(scene, true);
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        EditorApplication.wantsToQuit += ConfirmQuit;
    }

    // ----------------------------------------
    // ビルを探す
    // ----------------------------------------

    /// <summary>
    /// 開いているシーンに置かれた、ベイク後のビルをすべて返す。
    /// </summary>
    public static List<GameObject> GetBuildings()
    {
        var buildings = new List<GameObject>();
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            buildings.AddRange(GetBuildings(SceneManager.GetSceneAt(i)));
        }
        return buildings;
    }

    private static List<GameObject> GetBuildings(Scene scene)
    {
        var buildings = new List<GameObject>();
        if (!scene.isLoaded) return buildings;

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            // エリアPrefab(Area01など)は、シーンの一番上に置かれている
            if (!IsAreaRoot(root)) continue;
            foreach (Transform child in root.transform)
            {
                if (GetBuildingPath(child.gameObject) != null) buildings.Add(child.gameObject);
            }
        }
        return buildings;
    }

    /// <summary>
    /// 部品が属するビルを返す。ビルの部品でなければ null。
    /// </summary>
    public static GameObject FindBuilding(GameObject part)
    {
        for (Transform current = part != null ? part.transform : null; current != null; current = current.parent)
        {
            if (current.parent != null && IsAreaRoot(current.parent.gameObject) && GetBuildingPath(current.gameObject) != null)
            {
                return current.gameObject;
            }
        }
        return null;
    }

    /// <summary>
    /// シーンに置かれた、エリアPrefabの一番上のオブジェクトかを返す。
    /// </summary>
    private static bool IsAreaRoot(GameObject target)
    {
        if (!PrefabUtility.IsOutermostPrefabInstanceRoot(target)) return false;

        string path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(target);
        return GetFolderDepth(path) == 2;   // 基準フォルダ/エリア名/エリア名.prefab
    }

    /// <summary>
    /// ビルのPrefabのパスを返す。ビルの一番上のオブジェクトでなければ null。
    /// </summary>
    private static string GetBuildingPath(GameObject target)
    {
        GameObject source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(target);
        if (source == null || source.transform.parent != null) return null;

        string path = AssetDatabase.GetAssetPath(source);
        return GetFolderDepth(path) == 3 ? path : null; // 基準フォルダ/エリア名/エリア名Elements/ビル.prefab
    }

    /// <summary>
    /// ベイク先の基準フォルダから見た深さを返す。外にあるものは 0。
    /// </summary>
    private static int GetFolderDepth(string path)
    {
        string prefix = CSED_HdaTopOutputBaker.baseFolder + "/";
        if (string.IsNullOrEmpty(path) || !path.StartsWith(prefix)) return 0;
        return path.Substring(prefix.Length).Split('/').Length;
    }

    /// <summary>
    /// 表に残すためのビルの名前(エリア名/Prefab名)を返す。
    /// ベイクし直すと同名を避けて「 1」などが付くことがあるので、それは取り除く。
    /// </summary>
    private static string GetKey(string prefabPath)
    {
        string areaName = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(prefabPath)));
        string buildingName = Regex.Replace(Path.GetFileNameWithoutExtension(prefabPath), @" \d+$", "");
        return areaName + "/" + buildingName;
    }

    // ----------------------------------------
    // 変える(まだ保存しない)
    // ----------------------------------------

    /// <summary>
    /// 見本に登録したマテリアルを返す(ファイルが消されたものは除く)。
    /// </summary>
    public static List<Material> LoadMaterials()
    {
        CSO_BuildingWallTable table = AssetDatabase.LoadAssetAtPath<CSO_BuildingWallTable>(tablePath);
        return table != null ? table.materials.Where(m => m != null).ToList() : new List<Material>();
    }

    /// <summary>
    /// マテリアルを見本に登録する。登録済みのものは飛ばす。ファイルは動かさない。
    /// </summary>
    public static void AddMaterials(IEnumerable<Material> materials)
    {
        CSO_BuildingWallTable table = LoadOrCreateTable();
        table.materials.RemoveAll(m => m == null);
        foreach (Material material in materials)
        {
            // シーンの中にしか無いマテリアルは、Prefabに保存できないので登録しない
            if (EditorUtility.IsPersistent(material) && !table.materials.Contains(material)) table.materials.Add(material);
        }
        SaveTable(table);
    }

    /// <summary>
    /// マテリアルを見本から外す。ファイルと、ビルに付けた色は変えない。
    /// </summary>
    public static void RemoveMaterial(Material material)
    {
        CSO_BuildingWallTable table = LoadOrCreateTable();
        table.materials.Remove(material);
        SaveTable(table);
    }

    private static void SaveTable(CSO_BuildingWallTable table)
    {
        EditorUtility.SetDirty(table);
        AssetDatabase.SaveAssetIfDirty(table);
    }

    /// <summary>
    /// ビルの壁の見た目を変える。material が null なら、FBXの壁に戻す。
    /// </summary>
    public static void Paint(IEnumerable<GameObject> buildings, Material material)
    {
        Undo.RecordObject(pending, "ビルの壁を変える");
        foreach (GameObject building in buildings)
        {
            pending.Set(GetBuildingPath(building), material);
            ShowWalls(building, true);
        }
    }

    /// <summary>
    /// ビルごとにランダムなマテリアルを割り当てる。
    /// </summary>
    public static void PaintRandom(List<GameObject> buildings, List<Material> materials)
    {
        Undo.RecordObject(pending, "ビルの壁をランダムに変える");
        try
        {
            for (int i = 0; i < buildings.Count; i++)
            {
                EditorUtility.DisplayProgressBar("ビルの壁をランダムに変えています", buildings[i].name, (float)i / buildings.Count);
                pending.Set(GetBuildingPath(buildings[i]), materials[Random.Range(0, materials.Count)]);
                ShowWalls(buildings[i], true);
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
    }

    private static void RefreshScenes(bool showPending)
    {
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            RefreshScene(SceneManager.GetSceneAt(i), showPending);
        }
    }

    private static void RefreshScene(Scene scene, bool showPending)
    {
        if (EditorApplication.isPlaying) return;
        if (pending.count == 0 && !shownAny) return;   // 一度も変えていなければ、何もしない

        foreach (GameObject building in GetBuildings(scene))
        {
            ShowWalls(building, showPending);
        }
    }

    /// <summary>
    /// シーンを保存する前に、見た目をPrefabの状態に戻す。
    /// ビルを消すなどエリアの中身を変えると、Unityが見た目の変更まで上書きとして記録するので、それも消す。
    /// </summary>
    private static void HideBeforeSave(Scene scene)
    {
        RefreshScene(scene, false);
        if (!shownAny) return;

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (!IsAreaRoot(root)) continue;

            PropertyModification[] modifications = PrefabUtility.GetPropertyModifications(root);
            PropertyModification[] kept = modifications.Where(m => !(m.target is MeshRenderer && m.propertyPath.StartsWith("m_Materials"))).ToArray();
            if (kept.Length != modifications.Length) PrefabUtility.SetPropertyModifications(root, kept);
        }
    }

    // 見た目を変えたビルがあるか(Ctrl+Z で変更が0件になった時に、見た目を戻すため)
    private static bool shownAny
    {
        get => SessionState.GetBool("CSED_BuildingWallPainter.shownAny", false);
        set => SessionState.SetBool("CSED_BuildingWallPainter.shownAny", value);
    }

    /// <summary>
    /// シーンのビルの壁を、未保存の変更(showPending が true で、変更がある時)か、Prefabの状態にする。
    /// </summary>
    private static void ShowWalls(GameObject building, bool showPending)
    {
        Material material = null;
        bool hasChange = showPending && pending.TryGet(GetBuildingPath(building), out material);
        if (hasChange) shownAny = true;

        foreach (MeshRenderer renderer in building.GetComponentsInChildren<MeshRenderer>(true))
        {
            MeshRenderer saved = PrefabUtility.GetCorrespondingObjectFromSource(renderer);
            if (saved == null) continue;

            Material[] materials = saved.sharedMaterials;
            if (hasChange) SetWallSlots(renderer, materials, material);
            // 変更ありの印が付くと、Unityがシーンの上書きとして部品を1つずつ記録し、部品が多いと何分も固まる。
            // 見た目だけの変更なので、元から印が無ければ消しておく
            bool wasDirty = EditorUtility.IsDirty(renderer);
            renderer.sharedMaterials = materials;
            if (!wasDirty) EditorUtility.ClearDirty(renderer);
        }
    }

    /// <summary>
    /// 壁の番号だけを書き換える。material が null なら、FBXのマテリアルにする。書き換えたら true。
    /// </summary>
    private static bool SetWallSlots(MeshRenderer renderer, Material[] materials, Material material)
    {
        MeshRenderer original = PrefabUtility.GetCorrespondingObjectFromOriginalSource(renderer);
        if (original == null) return false;

        bool changed = false;
        Material[] originals = original.sharedMaterials;
        for (int i = 0; i < originals.Length && i < materials.Length; i++)
        {
            if (originals[i] == null || !originals[i].name.Contains(wallMaterialKeyword)) continue;

            Material next = material != null ? material : originals[i];
            if (materials[i] == next) continue;
            materials[i] = next;
            changed = true;
        }
        return changed;
    }

    // ----------------------------------------
    // 保存する
    // ----------------------------------------

    /// <summary>
    /// 未保存の変更を、ビルのPrefabと表に書き込む。
    /// </summary>
    public static void Save()
    {
        double startTime = EditorApplication.timeSinceStartup;
        CSO_BuildingWallTable table = LoadOrCreateTable();
        List<string> prefabPaths = pending.GetPrefabPaths();
        int savedCount = 0;
        try
        {
            // 1個ごとの再インポートを避けるため、まとめて取り込む
            AssetDatabase.StartAssetEditing();
            for (int i = 0; i < prefabPaths.Count; i++)
            {
                string path = prefabPaths[i];
                EditorUtility.DisplayProgressBar("ビルのPrefabに保存中", Path.GetFileName(path), (float)i / prefabPaths.Count);
                pending.TryGet(path, out Material material);

                // 変えた後にベイクし直して、Prefabが無くなった場合は捨てる
                if (File.Exists(path))
                {
                    WriteToPrefab(path, material);
                    table.Set(GetKey(path), material);
                    savedCount++;
                }
                pending.Remove(path);
            }
        }
        finally
        {
            EditorUtility.SetDirty(table);
            AssetDatabase.StopAssetEditing();
            AssetDatabase.SaveAssets();
            EditorUtility.ClearProgressBar();
        }
        Undo.ClearUndo(pending);    // 保存した後に Ctrl+Z で「未保存」へ戻らないようにする
        RefreshScenes(true);
        Debug.Log($"[BuildingWallPainter] {savedCount} 棟のPrefabに保存しました({EditorApplication.timeSinceStartup - startTime:F1}秒)。");
    }

    /// <summary>
    /// 未保存の変更を捨てて、見た目をPrefabの状態に戻す。
    /// </summary>
    public static void Discard()
    {
        Undo.RecordObject(pending, "ビルの壁の変更を取り消す");
        pending.Clear();
        RefreshScenes(true);
    }

    /// <summary>
    /// ベイクし直したビルのPrefabに、表に残っている色を付け直す。ベイクツールから呼ぶ。
    /// </summary>
    public static void ApplySaved(string prefabPath)
    {
        CSO_BuildingWallTable table = AssetDatabase.LoadAssetAtPath<CSO_BuildingWallTable>(tablePath);
        Material material = table != null ? table.Find(GetKey(prefabPath)) : null;
        if (material != null) WriteToPrefab(prefabPath, material);
    }

    private static void WriteToPrefab(string prefabPath, Material material)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                Material[] materials = renderer.sharedMaterials;
                if (!SetWallSlots(renderer, materials, material)) continue;

                renderer.sharedMaterials = materials;
                PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            }
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static CSO_BuildingWallTable LoadOrCreateTable()
    {
        CSO_BuildingWallTable table = AssetDatabase.LoadAssetAtPath<CSO_BuildingWallTable>(tablePath);
        if (table != null) return table;

        table = ScriptableObject.CreateInstance<CSO_BuildingWallTable>();
        AssetDatabase.CreateAsset(table, tablePath);
        return table;
    }

    // ----------------------------------------
    // Play・終了の時
    // ----------------------------------------

    private static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingEditMode) RefreshScenes(false);
        if (state == PlayModeStateChange.EnteredEditMode) RefreshScenes(true);
    }

    private static bool ConfirmQuit()
    {
        if (pending.count == 0 || Application.isBatchMode) return true;

        int answer = EditorUtility.DisplayDialogComplex("ビルの壁",
            $"保存していないビルの壁の変更が {pending.count} 棟あります。", "保存して終了", "キャンセル", "保存せずに終了");
        if (answer == 0) Save();
        return answer != 1;
    }
}
#endif
