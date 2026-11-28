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
/// Play開始時とビルド時に、建物の部品を地区×マテリアルごとに1つのメッシュへ結合する。
/// 部品が約5.4万個に分かれていると、レイトレ用のデータの組み直しと描画の命令が重いため。
///
/// ・シーンやPrefabのファイルは書き換えない(読み込んだシーンにだけ適用される)
/// ・地区は、子に「Colliders」を持つオブジェクト(CSED_HdaTopOutputBaker が作る地区Prefab)
/// ・結合した部品は Renderer を無効にする。当たり判定は変えない
/// </summary>
public class CSED_BuildingMeshCombiner : IProcessSceneWithReport
{
    // 結合する部品のメッシュ名の先頭
    private const string meshPrefix = "Bld_";

    // 同じ地区・同じマテリアルで結合する部品のまとまり
    private class CombineGroup
    {
        public MeshRenderer template;    // 影などの設定を写す元
        public readonly List<CombineInstance> instances = new List<CombineInstance>();
    }

    public int callbackOrder => 0;

    public void OnProcessScene(Scene scene, BuildReport report)
    {
        double startTime = EditorApplication.timeSinceStartup;
        var groups = new Dictionary<(Transform district, Material material), CombineGroup>();
        var readableMeshes = new Dictionary<Mesh, Mesh>();
        var sources = new List<MeshRenderer>();

        foreach (GameObject rootObject in scene.GetRootGameObjects())
        {
            // Awake前に呼ばれるので、非アクティブも含めて取り、有効かどうかは自分で調べる
            foreach (MeshRenderer renderer in rootObject.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (TryAddPart(renderer, groups, readableMeshes)) sources.Add(renderer);
            }
        }

        if (sources.Count > 0)
        {
            foreach (var pair in groups)
            {
                CreateCombinedRenderer(pair.Key.district, pair.Key.material, pair.Value);
            }
            foreach (MeshRenderer source in sources)
            {
                source.enabled = false;
            }
            double seconds = EditorApplication.timeSinceStartup - startTime;
            Debug.Log($"[BuildingMeshCombiner] {scene.name}: 建物の部品 {sources.Count} 個を {groups.Count} 個に結合しました({seconds:F1}秒)。");
        }

        // 読み取り用に作った部品のコピーは、結合が終わったら消す
        foreach (Mesh copy in readableMeshes.Values)
        {
            Object.DestroyImmediate(copy);
        }
    }

    /// <summary>
    /// 結合の対象なら、地区とマテリアルのまとまりに追加して true を返す。
    /// </summary>
    private static bool TryAddPart(MeshRenderer renderer, Dictionary<(Transform district, Material material), CombineGroup> groups, Dictionary<Mesh, Mesh> readableMeshes)
    {
        if (!renderer.enabled || !IsActive(renderer.transform)) return false;

        MeshFilter meshFilter = renderer.GetComponent<MeshFilter>();
        if (meshFilter == null || meshFilter.sharedMesh == null || !meshFilter.sharedMesh.name.StartsWith(meshPrefix)) return false;

        Transform district = FindDistrict(renderer.transform);
        if (district == null) return false;

        Mesh mesh = GetReadableMesh(meshFilter.sharedMesh, readableMeshes);
        Matrix4x4 toDistrict = district.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
        Material[] materials = renderer.sharedMaterials;
        for (int i = 0; i < mesh.subMeshCount && i < materials.Length; i++)
        {
            if (materials[i] == null) continue;

            var key = (district, materials[i]);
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
    private static Transform FindDistrict(Transform part)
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
    /// まとまりを1つのメッシュに結合して、地区の子に Renderer を作る。
    /// </summary>
    private static void CreateCombinedRenderer(Transform district, Material material, CombineGroup group)
    {
        Mesh mesh = new Mesh { name = $"{district.name}_{material.name}", indexFormat = IndexFormat.UInt32 };
        mesh.CombineMeshes(group.instances.ToArray(), true, true);

        GameObject combined = new GameObject($"Combined_{material.name}") { layer = group.template.gameObject.layer };
        combined.transform.SetParent(district, false);
        combined.AddComponent<MeshFilter>().sharedMesh = mesh;

        MeshRenderer renderer = combined.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = group.template.shadowCastingMode;
        renderer.receiveShadows = group.template.receiveShadows;
        renderer.lightProbeUsage = group.template.lightProbeUsage;
        renderer.reflectionProbeUsage = group.template.reflectionProbeUsage;
        renderer.renderingLayerMask = group.template.renderingLayerMask;
        renderer.rayTracingMode = RayTracingMode.Static;    // 動かないので、レイトレ用のデータを作り直さない
    }
}
#endif
