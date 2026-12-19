#if UNITY_EDITOR
using System.Collections.Generic;
using Unity.Collections;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Play開始時とビルド時に、建物の部品を建物×マテリアルごとに1つのメッシュへ結合する。
/// 部品が約5.4万個に分かれていると、レイトレ用のデータの組み直しと描画の命令が重いため。
///
/// ・シーンやPrefabのファイルは書き換えない(読み込んだシーンにだけ適用される)
/// ・地区は、子に「Colliders」を持つオブジェクト(CSED_HdaTopOutputBaker が作る地区Prefab)
/// ・建物は CSED_BuildingSplitter が見分ける。カメラの前に来た建物を、丸ごと透過させるため(CS_PlayerCameraOcclusion)
/// ・結合した部品は、描画用のコンポーネントを消す(約4万個残っていると、それだけで重いため)。当たり判定は変えない
/// ・結合の処理(Combine)は、編集中の街(CSED_CityPreview)も使う
/// </summary>
public class CSED_BuildingMeshCombiner : IProcessSceneWithReport
{
    // 結合する部品のメッシュ名の先頭
    public const string meshPrefix = "Bld_";

    // 同じ建物・同じマテリアルで結合する部品のまとまり
    private class CombineGroup
    {
        public MeshRenderer template;    // 影などの設定を写す元
        public readonly List<CombineInstance> instances = new List<CombineInstance>();
    }

    // 結合したメッシュ1つ分(建物×マテリアル)
    public class CombinedMesh
    {
        public Transform district;      // 部品が属する地区
        public int building;            // 部品が属する建物(地区の中の番号。CSED_BuildingSplitter)
        public Material material;
        public MeshRenderer template;   // 影などの設定を写す元
        public Mesh mesh;               // 結合したメッシュ(呼んだ側が使い終わったら消す・保存する)
    }

    // ゲーム用の部品をオンにする処理(CSED_BuildingPartsActivator、-10)の後に動く
    public int callbackOrder => 0;

    public void OnProcessScene(Scene scene, BuildReport report)
    {
        double startTime = EditorApplication.timeSinceStartup;
        var renderers = new List<MeshRenderer>();
        foreach (GameObject rootObject in scene.GetRootGameObjects())
        {
            // Awake前に呼ばれるので、非アクティブも含めて取り、有効かどうかは自分で調べる
            renderers.AddRange(rootObject.GetComponentsInChildren<MeshRenderer>(true));
        }

        List<CombinedMesh> combined = Combine(renderers, true, null, out List<MeshRenderer> sources);
        if (sources.Count == 0) return;

        RemoveSources(sources);

        // 建物ごとのオブジェクトを作り、結合したメッシュをその下に置く
        var buildings = new Dictionary<Transform, List<Transform>>();
        foreach (CombinedMesh part in combined)
        {
            if (!buildings.TryGetValue(part.district, out List<Transform> districtBuildings))
            {
                districtBuildings = new CSED_BuildingSplitter(part.district).MoveColliders();
                buildings.Add(part.district, districtBuildings);
            }
            CreateCombinedRenderer(part, districtBuildings[part.building]);
        }
        double seconds = EditorApplication.timeSinceStartup - startTime;
        Debug.Log($"[BuildingMeshCombiner] {scene.name}: 建物の部品 {sources.Count} 個を {combined.Count} 個に結合しました({seconds:F1}秒)。");
    }

    /// <summary>
    /// 建物の部品を、建物×マテリアルごとに1つのメッシュへ結合して返す(シーンには何も作らない)。
    /// requireActive: 非アクティブの部品を除くか。space: 結合したメッシュの座標の基準(null なら地区ごと)。
    /// sources には結合した部品が入る。
    /// </summary>
    public static List<CombinedMesh> Combine(IEnumerable<MeshRenderer> renderers, bool requireActive, Transform space, out List<MeshRenderer> sources)
    {
        var groups = new Dictionary<(Transform district, int building, Material material), CombineGroup>();
        var splitters = new Dictionary<Transform, CSED_BuildingSplitter>();
        var readableMeshes = new Dictionary<Mesh, Mesh>();
        sources = new List<MeshRenderer>();

        foreach (MeshRenderer renderer in renderers)
        {
            if (TryAddPart(renderer, requireActive, space, groups, splitters, readableMeshes)) sources.Add(renderer);
        }

        var result = new List<CombinedMesh>();
        foreach (var pair in groups)
        {
            Mesh mesh = new Mesh { name = $"{pair.Key.district.name}_{pair.Key.building}_{pair.Key.material.name}", indexFormat = IndexFormat.UInt32 };
            mesh.CombineMeshes(pair.Value.instances.ToArray(), true, true);
            result.Add(new CombinedMesh { district = pair.Key.district, building = pair.Key.building, material = pair.Key.material, template = pair.Value.template, mesh = mesh });
        }

        // 読み取り用に作った部品のコピーは、結合が終わったら消す
        foreach (Mesh copy in readableMeshes.Values)
        {
            Object.DestroyImmediate(copy);
        }
        return result;
    }

    /// <summary>
    /// 結合の対象の部品か(有効・Bld_ のメッシュ・地区の中)を返す。
    /// </summary>
    public static bool IsPart(MeshRenderer renderer, bool requireActive)
    {
        if (!renderer.enabled) return false;
        if (requireActive && !IsActive(renderer.transform)) return false;

        MeshFilter meshFilter = renderer.GetComponent<MeshFilter>();
        if (meshFilter == null || meshFilter.sharedMesh == null || !meshFilter.sharedMesh.name.StartsWith(meshPrefix)) return false;
        return FindDistrict(renderer.transform) != null;
    }

    /// <summary>
    /// 結合の対象なら、建物とマテリアルのまとまりに追加して true を返す。
    /// </summary>
    private static bool TryAddPart(MeshRenderer renderer, bool requireActive, Transform space, Dictionary<(Transform district, int building, Material material), CombineGroup> groups, Dictionary<Transform, CSED_BuildingSplitter> splitters, Dictionary<Mesh, Mesh> readableMeshes)
    {
        if (!renderer.enabled) return false;
        if (requireActive && !IsActive(renderer.transform)) return false;

        MeshFilter meshFilter = renderer.GetComponent<MeshFilter>();
        if (meshFilter == null || meshFilter.sharedMesh == null || !meshFilter.sharedMesh.name.StartsWith(meshPrefix)) return false;

        Transform district = FindDistrict(renderer.transform);
        if (district == null) return false;

        if (!splitters.TryGetValue(district, out CSED_BuildingSplitter splitter))
        {
            splitter = new CSED_BuildingSplitter(district);
            splitters.Add(district, splitter);
        }
        int building = splitter.FindBuilding(renderer.transform.TransformPoint(meshFilter.sharedMesh.bounds.center));

        Mesh mesh = GetReadableMesh(meshFilter.sharedMesh, readableMeshes);
        Transform basis = space != null ? space : district;
        Matrix4x4 toDistrict = basis.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
        Material[] materials = renderer.sharedMaterials;
        for (int i = 0; i < mesh.subMeshCount && i < materials.Length; i++)
        {
            if (materials[i] == null) continue;

            var key = (district, building, materials[i]);
            if (!groups.TryGetValue(key, out CombineGroup group))
            {
                group = new CombineGroup { template = renderer };
                groups.Add(key, group);
            }
            group.instances.Add(new CombineInstance { mesh = mesh, subMeshIndex = i, transform = toDistrict });
        }
        return true;
    }

    /// <summary>
    /// 結合が終わった部品を消す。1個ずつ消すと遅いので、部品しか入っていない親は、親ごとまとめて消す。
    /// ほかのコンポーネントや子がある部品は、描画用のコンポーネントだけを消す。
    /// (Play用の軽い地区 CSED_CityAreaLite でも使う)
    /// </summary>
    public static void RemoveSources(List<MeshRenderer> sources)
    {
        // オブジェクトごと消せるもの(Transform・MeshFilter・MeshRendererだけで、子がない部品)
        var removable = new HashSet<Transform>();
        foreach (MeshRenderer source in sources)
        {
            Transform part = source.transform;
            if (part.childCount == 0 && part.GetComponents<Component>().Length == 3)
            {
                removable.Add(part);
                continue;
            }
            MeshFilter meshFilter = source.GetComponent<MeshFilter>();
            Object.DestroyImmediate(source);
            Object.DestroyImmediate(meshFilter);
        }

        // 子がすべて消せて、自分もTransformだけなら、親も消せるものに加える
        var checkTargets = new HashSet<Transform>(removable);
        while (checkTargets.Count > 0)
        {
            var parents = new HashSet<Transform>();
            foreach (Transform target in checkTargets)
            {
                if (target.parent != null) parents.Add(target.parent);
            }
            parents.RemoveWhere(parent => removable.Contains(parent) || !ContainsOnly(parent, removable));
            removable.UnionWith(parents);
            checkTargets = parents;
        }

        // 一番上のものだけを消せば、中の部品も一緒に消える
        var roots = new List<GameObject>();
        foreach (Transform target in removable)
        {
            if (!removable.Contains(target.parent)) roots.Add(target.gameObject);
        }
        foreach (GameObject root in roots)
        {
            Object.DestroyImmediate(root);
        }
    }

    /// <summary>
    /// Transformだけのオブジェクトで、子がすべて targets に入っているかを返す。
    /// </summary>
    private static bool ContainsOnly(Transform parent, HashSet<Transform> targets)
    {
        if (parent.GetComponents<Component>().Length != 1) return false;

        foreach (Transform child in parent)
        {
            if (!targets.Contains(child)) return false;
        }
        return true;
    }

    /// <summary>
    /// 自分と親がすべてアクティブかを返す。
    /// </summary>
    private static bool IsActive(Transform target)
    {
        for (Transform current = target; current != null; current = current.parent)
        {
            if (!current.gameObject.activeSelf) return false;
        }
        return true;
    }

    /// <summary>
    /// 部品が属する地区を返す。地区でなければ null。
    /// </summary>
    public static Transform FindDistrict(Transform part)
    {
        for (Transform current = part.parent; current != null; current = current.parent)
        {
            if (current.Find(CSED_HdaTopOutputBaker.colliderRootName) != null) return current;
        }
        return null;
    }

    /// <summary>
    /// 部品のメッシュは Read/Write が無効なので、Play中でも結合できる読み取り可能なコピーを返す。
    /// </summary>
    private static Mesh GetReadableMesh(Mesh source, Dictionary<Mesh, Mesh> readableMeshes)
    {
        if (readableMeshes.TryGetValue(source, out Mesh copy)) return copy;

        copy = new Mesh { name = source.name };
        using (Mesh.MeshDataArray dataArray = MeshUtility.AcquireReadOnlyMeshData(source))
        {
            Mesh.MeshData data = dataArray[0];
            using (var vectors = new NativeArray<Vector3>(data.vertexCount, Allocator.Temp))
            {
                data.GetVertices(vectors);
                copy.SetVertices(vectors);
                data.GetNormals(vectors);
                copy.SetNormals(vectors);
            }
            using (var tangents = new NativeArray<Vector4>(data.vertexCount, Allocator.Temp))
            {
                data.GetTangents(tangents);
                copy.SetTangents(tangents);
            }
            using (var uvs = new NativeArray<Vector2>(data.vertexCount, Allocator.Temp))
            {
                data.GetUVs(0, uvs);
                copy.SetUVs(0, uvs);
            }
            copy.subMeshCount = data.subMeshCount;
            for (int i = 0; i < data.subMeshCount; i++)
            {
                using (var indices = new NativeArray<int>(data.GetSubMesh(i).indexCount, Allocator.Temp))
                {
                    data.GetIndices(indices, i);
                    copy.SetIndices(indices, MeshTopology.Triangles, i);
                }
            }
        }
        readableMeshes.Add(source, copy);
        return copy;
    }

    /// <summary>
    /// 結合したメッシュを描く Renderer を、建物のオブジェクトの子に作る。
    /// </summary>
    private static void CreateCombinedRenderer(CombinedMesh part, Transform building)
    {
        GameObject combined = new GameObject($"Combined_{part.material.name}") { layer = part.template.gameObject.layer };
        combined.transform.SetParent(building, false);    // 建物の原点は地区と同じ
        combined.AddComponent<MeshFilter>().sharedMesh = part.mesh;
        CopyRendererSettings(part.template, combined.AddComponent<MeshRenderer>(), part.material);
    }

    /// <summary>
    /// 部品の Renderer の設定(影・プローブなど)を、結合したメッシュの Renderer に写す。
    /// </summary>
    private static void CopyRendererSettings(MeshRenderer template, MeshRenderer renderer, Material material)
    {
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = template.shadowCastingMode;
        renderer.receiveShadows = template.receiveShadows;
        renderer.lightProbeUsage = template.lightProbeUsage;
        renderer.reflectionProbeUsage = template.reflectionProbeUsage;
        renderer.renderingLayerMask = template.renderingLayerMask;
        renderer.rayTracingMode = RayTracingMode.Static;    // 動かないので、レイトレ用のデータを作り直さない
    }
}
#endif
