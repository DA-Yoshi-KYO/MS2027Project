#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HoudiniEngineUnity;
using UnityEditor;
using UnityEngine;

/// <summary>
/// HDAのTOP出力(「〇〇_OUTPUTS」配下の HEU_GeoSync)をまとめてベイクし、エリアごとにPrefab化するツール。
/// HDAルートの Bake ボタンは TOP の結果を対象にしないため、
/// 「Nothing to bake as no geometry available!」になる問題の回避用。
///
/// 出力先(エリア名は、ベイク前に出す名前入力ウィンドウで決める):
///   Assets/Designer/Prefab/Background/エリア名/エリア名.prefab           ← エリアPrefab
///   Assets/Designer/Prefab/Background/エリア名/エリア名Elements/地区.prefab ← 地区Prefab(全地区をここに集める)
///
/// Houdini Engine の Bake() は保存先が固定(HoudiniEngineAssetCache/Baked)なので、
/// ベイク後にアセットを地区フォルダへ移動する(GUIDは変わらないので参照は壊れない)。
/// 地区Prefabには当たり判定も付ける。部品ごとの MeshCollider は重いので、
/// 壁と段差は隣り合うものをまとめた BoxCollider にする(子の「Colliders」の下に作る)。
/// それ以外のメッシュには MeshCollider(Convex なし)を付ける。
///
/// 使い方:
///   1. Hierarchy で「〇〇_OUTPUTS」(または HEU_GeoSync を子に持つ親)を選ぶ
///   2. メニュー Tools/HDA/TOP出力をベイクしてPrefab化 を実行(Hierarchy の右クリックメニューからも実行できる)
///   3. 出てきたウィンドウで保存先(既存のエリアか、新しく作る名前)を決めて「ベイク」を押す
///   ・ベイクし直さずに当たり判定だけ作り直すときは、Tools/HDA/地区Prefabの当たり判定を作り直す を実行
/// </summary>
public static class CSED_HdaTopOutputBaker
{
    private const string menuPath = "Tools/HDA/TOP出力をベイクしてPrefab化";

    // Hierarchy の右クリックメニューに出す項目
    private const string contextMenuPath = "GameObject/TOP出力をベイクしてPrefab化";

    // 出力先の基準フォルダ
    public const string baseFolder = "Assets/Designer/Prefab/Background";

    // エリアのフォルダの下に作る、地区Prefabの置き場所の名前の後ろ(エリア名 + これ)
    public const string districtFolderSuffix = "Elements";

    // 以前の地区Prefabの置き場所の名前。作り直すときに中身を片付ける
    private const string legacyDistrictFolderName = "Area_01";

    private const string rebuildMenuPath = "Tools/HDA/地区Prefabの当たり判定を作り直す";

    // まとめた BoxCollider を置く子オブジェクトの名前
    public const string colliderRootName = "Colliders";

    // 面のずれと隙間がこの距離(m)以内なら、1つの箱にまとめる
    private const float mergeTolerance = 0.1f;

    // 箱の向き(Y回転)をそろえる刻み(度)。これより傾いた部品は箱にしない
    private const float yawStep = 0.5f;

    // 箱にまとめるメッシュ名の先頭(直方体に近い形のものだけ)
    private static readonly string[] boxMeshPrefixes = { "Bld_Wall", "Bld_Ledge", "Bld_Corner_Ledge" };

    [MenuItem(menuPath, true)]
    private static bool ValidateBake()
    {
        return Selection.activeGameObject != null;
    }

    [MenuItem(contextMenuPath, true)]
    private static bool ValidateBakeFromContext()
    {
        GameObject root = Selection.activeGameObject;
        return root != null && root.GetComponentInChildren<HEU_GeoSync>(true) != null;
    }

    [MenuItem(menuPath)]
    [MenuItem(contextMenuPath, false, 0)]
    private static void BakeSelectedOutputs()
    {
        GameObject root = Selection.activeGameObject;
        if (root == null) return;

        // 選択した親の下にある HEU_GeoSync を全部集める(非アクティブも含む)
        HEU_GeoSync[] syncs = root.GetComponentsInChildren<HEU_GeoSync>(true);
        if (syncs.Length == 0)
        {
            Debug.LogWarning($"[HdaTopOutputBaker] {root.name} の下に HEU_GeoSync が見つかりません。「〇〇_OUTPUTS」を選んでください。");
            return;
        }

        // 同じ親(エリア)ごとにまとめ、保存先の名前をウィンドウで決めてからベイクする
        CSED_HdaBakeAreaNameWindow.Open(GroupByArea(syncs, root));
    }

    /// <summary>
    /// 名前を決めたエリアをまとめてベイクする。名前入力ウィンドウから呼ぶ。
    /// </summary>
    /// <param name="areas">保存先のエリア名と、そのエリアの HEU_GeoSync</param>
    public static void BakeAreas(List<KeyValuePair<string, List<HEU_GeoSync>>> areas)
    {
        int bakedCount = 0;
        int syncCount = 0;
        Object originalSelection = Selection.activeObject;
        try
        {
            foreach (KeyValuePair<string, List<HEU_GeoSync>> area in areas)
            {
                syncCount += area.Value.Count;
                bakedCount += BakeArea(area.Key, area.Value);
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            Selection.activeObject = originalSelection;
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"[HdaTopOutputBaker] {bakedCount}/{syncCount} 個の地区をベイクしました({baseFolder})。");
    }

    /// <summary>
    /// 出力先にある、エリアのフォルダ名の一覧を返す。
    /// </summary>
    public static List<string> GetAreaFolderNames()
    {
        return AssetDatabase.GetSubFolders(baseFolder).Select(Path.GetFileName).ToList();
    }

    /// <summary>
    /// エリア名がフォルダ名として使えるかを返す。
    /// </summary>
    public static bool IsValidAreaName(string areaName)
    {
        if (string.IsNullOrWhiteSpace(areaName)) return false;
        if (areaName != areaName.Trim() || areaName.EndsWith(".")) return false;
        return areaName.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
    }

    /// <summary>
    /// HEU_GeoSync を、親オブジェクトの名前(エリア名)ごとに分ける。親がいなければ選択中のオブジェクト名を使う。
    /// </summary>
    private static Dictionary<string, List<HEU_GeoSync>> GroupByArea(HEU_GeoSync[] syncs, GameObject root)
    {
        Dictionary<string, List<HEU_GeoSync>> areas = new Dictionary<string, List<HEU_GeoSync>>();
        foreach (HEU_GeoSync sync in syncs)
        {
            Transform parent = sync.transform.parent;
            string areaName = parent != null ? parent.name : root.name;
            if (!areas.ContainsKey(areaName)) areas[areaName] = new List<HEU_GeoSync>();
            areas[areaName].Add(sync);
        }
        return areas;
    }

    /// <summary>
    /// 1エリア分をベイクし、エリアPrefabを作る。ベイクできた地区の数を返す。
    /// </summary>
    private static int BakeArea(string areaName, List<HEU_GeoSync> syncs)
    {
        string areaFolder = baseFolder + "/" + areaName;
        string districtFolder = areaFolder + "/" + areaName + districtFolderSuffix;
        string legacyFolder = areaFolder + "/" + legacyDistrictFolderName;
        EnsureFolder(districtFolder);

        // 前回のベイクで作ったアセット(エリアPrefabを保存してから削除する)。以前の置き場所の分も含める
        List<string> oldAssetPaths = GetFilePaths(districtFolder);
        if (AssetDatabase.IsValidFolder(legacyFolder)) oldAssetPaths.AddRange(GetFilePaths(legacyFolder));

        List<GameObject> districtPrefabs = new List<GameObject>();
        for (int i = 0; i < syncs.Count; i++)
        {
            if (EditorUtility.DisplayCancelableProgressBar(
                    "HDA ベイク中", $"{areaName}: {syncs[i].name} ({i + 1}/{syncs.Count})", (float)i / syncs.Count))
            {
                break;
            }

            // 同期中(読み込み中)のものは Bake() が何もしないのでスキップする
            if (syncs[i]._syncing)
            {
                Debug.LogWarning($"[HdaTopOutputBaker] {syncs[i].name} は読み込み中のためスキップしました。");
                continue;
            }

            Selection.activeObject = null;
            syncs[i].Bake();

            GameObject prefab = MoveBakedAssets(Selection.activeObject as GameObject, districtFolder);
            if (prefab != null)
            {
                string prefabPath = AssetDatabase.GetAssetPath(prefab);
                BuildColliders(prefabPath);
                CSED_BuildingWallPainter.ApplySaved(prefabPath);    // 前に決めた壁の色を付け直す
                districtPrefabs.Add(AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath));
            }
            else
            {
                Debug.LogWarning($"[HdaTopOutputBaker] {syncs[i].name} はPrefabを作れませんでした。");
            }
        }

        if (districtPrefabs.Count == 0) return 0;

        // エリアPrefabを保存してから、前回のアセットを消す(失敗したときに前回分を残すため)
        SaveAreaPrefab(areaName, areaFolder, districtPrefabs);
        foreach (string oldPath in oldAssetPaths)
        {
            AssetDatabase.DeleteAsset(oldPath);
        }

        // 以前の置き場所が空になったら、フォルダごと消す
        if (AssetDatabase.IsValidFolder(legacyFolder) && AssetDatabase.FindAssets("", new[] { legacyFolder }).Length == 0)
        {
            AssetDatabase.DeleteAsset(legacyFolder);
        }

        return districtPrefabs.Count;
    }

    /// <summary>
    /// ベイクせずに、出力先にある地区Prefabすべての当たり判定だけを作り直す。
    /// </summary>
    [MenuItem(rebuildMenuPath)]
    private static void RebuildDistrictColliders()
    {
        List<string> prefabPaths = GetDistrictPrefabPaths();
        int boxCount = 0;
        try
        {
            for (int i = 0; i < prefabPaths.Count; i++)
            {
                EditorUtility.DisplayProgressBar("当たり判定を作り直し中", prefabPaths[i], (float)i / prefabPaths.Count);
                boxCount += BuildColliders(prefabPaths[i]);
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }

        Debug.Log($"[HdaTopOutputBaker] {prefabPaths.Count} 個の地区Prefabの当たり判定を作り直しました(BoxCollider {boxCount} 個)。");
    }

    /// <summary>
    /// 出力先の基準フォルダにある、地区Prefabのパスを返す。
    /// 地区Prefabは「基準フォルダ/エリア名/地区フォルダ/地区.prefab」にあるので、この深さのPrefabだけを集める
    /// (エリアPrefabや、基準フォルダ直下のPrefabは除く)。
    /// </summary>
    public static List<string> GetDistrictPrefabPaths()
    {
        List<string> paths = new List<string>();
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { baseFolder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            string relativePath = path.Substring(baseFolder.Length + 1);
            if (relativePath.Split('/').Length == 3) paths.Add(path);
        }
        return paths;
    }

    /// <summary>
    /// 地区Prefabの当たり判定を作り直して保存し、作った BoxCollider の数を返す。
    /// 壁と段差は、面がそろって隣り合うものを1つの BoxCollider にまとめる。
    /// それ以外のメッシュには MeshCollider(Convex なし)を付ける。何回呼んでも重複しない。
    /// </summary>
    public static int BuildColliders(string prefabPath)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            // 前回まとめた箱は消してから作り直す
            Transform oldColliders = root.transform.Find(colliderRootName);
            if (oldColliders != null) Object.DestroyImmediate(oldColliders.gameObject);

            // 箱にする部品の範囲を、向きと種類(壁・段差)ごとに集める
            var groups = new Dictionary<(float yaw, bool isLedge), List<Bounds>>();
            foreach (MeshFilter meshFilter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (meshFilter.sharedMesh == null) continue;

                if (CanMergeAsBox(meshFilter, root.transform))
                {
                    AddPartBounds(groups, meshFilter, root.transform);

                    // 部品ごとの MeshCollider は、まとめた箱に置き換える
                    MeshCollider partCollider = meshFilter.GetComponent<MeshCollider>();
                    if (partCollider != null) Object.DestroyImmediate(partCollider);
                }
                else
                {
                    AddMeshCollider(meshFilter);
                }
            }

            int boxCount = CreateBoxColliders(root.transform, groups);
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            return boxCount;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    /// <summary>
    /// 箱にまとめてよい部品かを返す。対象は、傾いていない壁と段差だけ。
    /// 手で別の種類のコライダーを付けた部品は、そのまま残す。
    /// </summary>
    private static bool CanMergeAsBox(MeshFilter meshFilter, Transform root)
    {
        if (!meshFilter.gameObject.activeInHierarchy) return false;
        if (!boxMeshPrefixes.Any(prefix => meshFilter.sharedMesh.name.StartsWith(prefix))) return false;

        Collider collider = meshFilter.GetComponent<Collider>();
        if (collider != null && !(collider is MeshCollider)) return false;

        Quaternion rotation = Quaternion.Inverse(root.rotation) * meshFilter.transform.rotation;
        return Vector3.Angle(rotation * Vector3.up, Vector3.up) <= yawStep;
    }

    /// <summary>
    /// コライダーが無ければ、MeshCollider を付ける。
    /// </summary>
    private static void AddMeshCollider(MeshFilter meshFilter)
    {
        if (meshFilter.GetComponent<Collider>() != null) return;

        MeshCollider meshCollider = meshFilter.gameObject.AddComponent<MeshCollider>();
        meshCollider.sharedMesh = meshFilter.sharedMesh;
    }

    /// <summary>
    /// 部品のメッシュを囲む範囲を、箱の向き(Y回転)に合わせた座標で求めて追加する。
    /// </summary>
    private static void AddPartBounds(Dictionary<(float yaw, bool isLedge), List<Bounds>> groups, MeshFilter meshFilter, Transform root)
    {
        Transform part = meshFilter.transform;

        // 90度違いの向きは同じ軸の箱で表せるので、0〜90度にそろえる
        float yaw = (Quaternion.Inverse(root.rotation) * part.rotation).eulerAngles.y;
        yaw = Mathf.Repeat(Mathf.Round(yaw / yawStep) * yawStep, 90f);
        Quaternion toGroup = Quaternion.Inverse(Quaternion.Euler(0f, yaw, 0f));

        // メッシュの範囲の8つの角を、箱の座標へ移して囲み直す
        Bounds meshBounds = meshFilter.sharedMesh.bounds;
        Bounds partBounds = new Bounds();
        for (int i = 0; i < 8; i++)
        {
            Vector3 cornerRate = new Vector3(i & 1, (i >> 1) & 1, (i >> 2) & 1);
            Vector3 corner = meshBounds.min + Vector3.Scale(meshBounds.size, cornerRate);
            Vector3 point = toGroup * root.InverseTransformPoint(part.TransformPoint(corner));
            if (i == 0) partBounds = new Bounds(point, Vector3.zero);
            else partBounds.Encapsulate(point);
        }

        var key = (yaw, meshFilter.sharedMesh.name.Contains("Ledge"));
        if (!groups.ContainsKey(key)) groups[key] = new List<Bounds>();
        groups[key].Add(partBounds);
    }

    /// <summary>
    /// 集めた範囲をまとめて、向きごとの子オブジェクトに BoxCollider を作る。作った数を返す。
    /// </summary>
    private static int CreateBoxColliders(Transform root, Dictionary<(float yaw, bool isLedge), List<Bounds>> groups)
    {
        if (groups.Count == 0) return 0;

        Transform colliderRoot = CreateChild(root, colliderRootName, 0f);
        Dictionary<float, Transform> holders = new Dictionary<float, Transform>();
        int boxCount = 0;
        foreach (var group in groups)
        {
            float yaw = group.Key.yaw;
            if (!holders.ContainsKey(yaw)) holders[yaw] = CreateChild(colliderRoot, $"Yaw_{yaw}", yaw);

            foreach (Bounds bounds in MergeBounds(group.Value))
            {
                BoxCollider box = holders[yaw].gameObject.AddComponent<BoxCollider>();
                box.center = bounds.center;
                box.size = bounds.size;
                boxCount++;
            }
        }
        return boxCount;
    }

    /// <summary>
    /// 親と同じレイヤーの子オブジェクトを、指定のY回転で作る。
    /// </summary>
    private static Transform CreateChild(Transform parent, string name, float yaw)
    {
        GameObject child = new GameObject(name) { layer = parent.gameObject.layer };
        child.transform.SetParent(parent, false);
        child.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        return child.transform;
    }

    /// <summary>
    /// 3方向のまとめを、数が減らなくなるまで繰り返す。
    /// </summary>
    private static List<Bounds> MergeBounds(List<Bounds> source)
    {
        List<Bounds> merged = source;
        int previousCount;
        do
        {
            previousCount = merged.Count;
            merged = MergeAlongAxis(merged, 0);
            merged = MergeAlongAxis(merged, 2);
            merged = MergeAlongAxis(merged, 1);
        }
        while (merged.Count < previousCount);
        return merged;
    }

    /// <summary>
    /// axis(0 = X、1 = Y、2 = Z)の方向に隣り合う範囲をつなげる。
    /// 残り2方向の端が、つなぎ始めの範囲と許容距離以内でそろっているものだけをつなげる。
    /// </summary>
    private static List<Bounds> MergeAlongAxis(List<Bounds> source, int axis)
    {
        List<Bounds> merged = new List<Bounds>();
        List<Bounds> seeds = new List<Bounds>();    // つなぎ始めの範囲(少しずつずれて太らないように比べる基準)
        foreach (Bounds bounds in source.OrderBy(b => b.min[axis]))
        {
            int index = merged.Count - 1;
            while (index >= 0 && !(IsAligned(bounds, seeds[index], axis) && bounds.min[axis] <= merged[index].max[axis] + mergeTolerance))
            {
                index--;
            }

            if (index < 0)
            {
                merged.Add(bounds);
                seeds.Add(bounds);
                continue;
            }

            Bounds target = merged[index];
            target.Encapsulate(bounds);
            merged[index] = target;
        }
        return merged;
    }

    /// <summary>
    /// axis 以外の2方向の端が、許容距離以内でそろっているかを返す。
    /// </summary>
    private static bool IsAligned(Bounds a, Bounds b, int axis)
    {
        for (int offset = 1; offset <= 2; offset++)
        {
            int other = (axis + offset) % 3;
            if (Mathf.Abs(a.min[other] - b.min[other]) > mergeTolerance) return false;
            if (Mathf.Abs(a.max[other] - b.max[other]) > mergeTolerance) return false;
        }
        return true;
    }

    /// <summary>
    /// フォルダ内のファイル(フォルダは除く)のパスを返す。
    /// </summary>
    private static List<string> GetFilePaths(string folder)
    {
        List<string> paths = new List<string>();
        foreach (string guid in AssetDatabase.FindAssets("", new[] { folder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!AssetDatabase.IsValidFolder(path)) paths.Add(path);
        }
        return paths;
    }

    /// <summary>
    /// 地区Prefabを1つの親にまとめて、エリアPrefabとして保存する。
    /// </summary>
    private static void SaveAreaPrefab(string areaName, string areaFolder, List<GameObject> districtPrefabs)
    {
        GameObject areaRoot = new GameObject(areaName);
        try
        {
            foreach (GameObject prefab in districtPrefabs)
            {
                GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                instance.transform.SetParent(areaRoot.transform, false);
            }

            // 同じパスに上書きする(GUIDが変わらないので、シーンに置いたエリアPrefabが自動で更新される)
            string areaPrefabPath = areaFolder + "/" + areaName + ".prefab";
            PrefabUtility.SaveAsPrefabAsset(areaRoot, areaPrefabPath);
        }
        finally
        {
            Object.DestroyImmediate(areaRoot);
        }
    }

    /// <summary>
    /// ベイク結果のフォルダ内のアセットを、すべて地区フォルダへ移し、移動後のPrefabを返す。
    /// 空になったベイク結果のフォルダは削除する。
    /// </summary>
    private static GameObject MoveBakedAssets(GameObject bakedPrefab, string districtFolder)
    {
        if (bakedPrefab == null) return null;

        string prefabPath = AssetDatabase.GetAssetPath(bakedPrefab);
        if (string.IsNullOrEmpty(prefabPath)) return null;

        string bakedFolder = Path.GetDirectoryName(prefabPath).Replace('\\', '/');
        GameObject movedPrefab = null;

        foreach (string guid in AssetDatabase.FindAssets("", new[] { bakedFolder }))
        {
            string assetPath = AssetDatabase.GUIDToAssetPath(guid);
            if (AssetDatabase.IsValidFolder(assetPath)) continue;

            string destPath = AssetDatabase.GenerateUniqueAssetPath(districtFolder + "/" + Path.GetFileName(assetPath));
            string error = AssetDatabase.MoveAsset(assetPath, destPath);
            if (!string.IsNullOrEmpty(error))
            {
                Debug.LogWarning($"[HdaTopOutputBaker] 移動に失敗しました({assetPath}): {error}");
                continue;
            }

            if (assetPath == prefabPath) movedPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(destPath);
        }

        // 中身が空になったベイク結果のフォルダだけ削除する
        if (AssetDatabase.FindAssets("", new[] { bakedFolder }).Length == 0)
        {
            AssetDatabase.DeleteAsset(bakedFolder);
        }

        return movedPrefab;
    }

    /// <summary>
    /// 「Assets/A/B」のような階層を、無ければ順に作る。
    /// </summary>
    private static void EnsureFolder(string folderPath)
    {
        if (AssetDatabase.IsValidFolder(folderPath)) return;

        string parent = Path.GetDirectoryName(folderPath).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(folderPath));
    }
}
#endif
