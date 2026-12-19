#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 編集用の街(CSED_CityPreview)の結合したメッシュを、PCごとのファイルに保存・読み込みする。
///
/// ・保存先は Library/CityPreviewCache(Git に入らない。Library を消したら作り直す)
/// ・Unity のアセットにすると、テキストで約1.7GBになり読み込みが遅いため、GPUに送る形のまま書く
/// ・頂点は法線・接線を8bitに縮める(見た目だけの物なので。GPUのメモリを約4割減らす)
/// ・読み込んだメッシュは保存しない一時的な物。スクリプトの読み込み直しやPlayの後も残るので、名前で探して使い回す
/// </summary>
public static class CSED_CityPreviewCache
{
    private const string cacheFolder = "Library/CityPreviewCache";
    private const string meshPrefix = "CityPreview_";
    private const int fileVersion = 4;

    // GPUに送る頂点1つ分(28バイト)
    [StructLayout(LayoutKind.Sequential)]
    private struct PackedVertex
    {
        public Vector3 position;
        public uint normal;     // SNorm8 x4
        public uint tangent;    // SNorm8 x4
        public Vector2 uv;
    }

    private static readonly VertexAttributeDescriptor[] vertexLayout =
    {
        new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
        new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.SNorm8, 4),
        new VertexAttributeDescriptor(VertexAttribute.Tangent, VertexAttributeFormat.SNorm8, 4),
        new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2),
    };

    private const MeshUpdateFlags updateFlags = MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontNotifyMeshUsers;

    // 結合したメッシュ1つ分と、その描き方
    public class Part
    {
        public Mesh mesh;
        public string buildingKey;  // どの建物か(CSED_BuildingSplitter.GetBuildingKey)
        public Material material;
        public int layer;
        public ShadowCastingMode shadowCastingMode;
        public bool receiveShadows;
        public LightProbeUsage lightProbeUsage;
        public ReflectionProbeUsage reflectionProbeUsage;
        public uint renderingLayerMask;
    }

    // 地区1か所ぶん
    public class Area
    {
        public string sourceHash;   // 作った時の建物のPrefabの状態(変わったら作り直しを案内する)
        public readonly List<Part> parts = new List<Part>();
    }

    // ファイルの先頭に書く、メッシュ1つ分の情報
    private class Header
    {
        public string meshName;
        public Bounds bounds;
        public int vertexCount;
        public int[] indexCounts;
    }

    // 読み込み済みの地区(キーは CSED_CityPreview が決める)
    private static readonly Dictionary<string, Area> _loaded = new Dictionary<string, Area>();

    /// <summary>
    /// 地区を結合したメッシュをファイルに保存し、読み込み済みの物を入れ替える(渡したメッシュは消す)。
    /// </summary>
    public static void Save(string key, Area area)
    {
        DestroyMeshes(key);

        Directory.CreateDirectory(cacheFolder);
        var headers = new List<Header>();
        using (var writer = new BinaryWriter(File.Create(GetPath(key))))
        {
            // 先に描き方と大きさをまとめて書き、後ろに頂点を書く(使い回す時は先頭だけ読めばよい)
            writer.Write(fileVersion);
            writer.Write(area.sourceHash ?? "");
            writer.Write(area.parts.Count);
            for (int i = 0; i < area.parts.Count; i++)
            {
                Mesh mesh = area.parts[i].mesh;
                var header = new Header { meshName = $"{meshPrefix}{key}_{i}", bounds = mesh.bounds, vertexCount = mesh.vertexCount, indexCounts = new int[mesh.subMeshCount] };
                for (int s = 0; s < mesh.subMeshCount; s++) header.indexCounts[s] = (int)mesh.GetIndexCount(s);
                WriteHeader(writer, area.parts[i], header);
                headers.Add(header);
            }
            foreach (Part part in area.parts)
            {
                WriteMeshData(writer, part.mesh);
            }
        }

        // 結合に使ったメッシュは消し、ファイルから読み直す(GPUに送る形にそろえるため)
        foreach (Part part in area.parts)
        {
            Object.DestroyImmediate(part.mesh);
        }
        Load(key);
    }

    /// <summary>
    /// 地区を返す。まだ読み込んでいなければ、残っているメッシュを探すか、ファイルから読む。ファイルが無ければ null。
    /// </summary>
    public static Area Load(string key)
    {
        if (_loaded.TryGetValue(key, out Area loaded)) return loaded;

        string path = GetPath(key);
        if (!File.Exists(path)) return null;

        var area = new Area();
        using (var reader = new BinaryReader(File.OpenRead(path)))
        {
            if (reader.ReadInt32() != fileVersion) return null;   // 古い形式は作り直してもらう

            area.sourceHash = reader.ReadString();
            int count = reader.ReadInt32();
            var headers = new List<Header>();
            for (int i = 0; i < count; i++)
            {
                area.parts.Add(ReadHeader(reader, out Header header));
                headers.Add(header);
            }

            // スクリプトの読み込み直し・Playの後は、メッシュがまだ残っているので使い回す
            Dictionary<string, Mesh> remaining = FindRemainingMeshes(key);
            bool reuse = remaining.Count == count;
            for (int i = 0; i < count; i++)
            {
                if (reuse && remaining.TryGetValue(headers[i].meshName, out Mesh mesh))
                {
                    area.parts[i].mesh = mesh;
                    continue;
                }
                if (reuse)
                {
                    // 一部だけ残っている時は、全部読み直す
                    DestroyMeshes(key);
                    return Load(key);
                }
                area.parts[i].mesh = ReadMeshData(reader, headers[i]);
            }
            if (!reuse)
            {
                foreach (Mesh mesh in remaining.Values) Object.DestroyImmediate(mesh);
            }
        }
        _loaded[key] = area;
        return area;
    }

    private static string GetPath(string key) => $"{cacheFolder}/{key}.bin";

    /// <summary>
    /// 地区の読み込んだメッシュを消す(スクリプトの読み込み直しで行方が分からなくなった物も含む)。
    /// </summary>
    private static void DestroyMeshes(string key)
    {
        _loaded.Remove(key);
        foreach (Mesh mesh in FindRemainingMeshes(key).Values)
        {
            Object.DestroyImmediate(mesh);
        }
    }

    private static Dictionary<string, Mesh> FindRemainingMeshes(string key)
    {
        string prefix = $"{meshPrefix}{key}_";
        var result = new Dictionary<string, Mesh>();
        foreach (Mesh mesh in Resources.FindObjectsOfTypeAll<Mesh>())
        {
            if (mesh.name.StartsWith(prefix) && (mesh.hideFlags & HideFlags.DontSave) != 0) result[mesh.name] = mesh;
        }
        return result;
    }

    // ----------------------------------------
    // 書く
    // ----------------------------------------

    private static void WriteHeader(BinaryWriter writer, Part part, Header header)
    {
        writer.Write(GlobalObjectId.GetGlobalObjectIdSlow(part.material).ToString());
        writer.Write(part.buildingKey ?? "");
        writer.Write(part.layer);
        writer.Write((int)part.shadowCastingMode);
        writer.Write(part.receiveShadows);
        writer.Write((int)part.lightProbeUsage);
        writer.Write((int)part.reflectionProbeUsage);
        writer.Write(part.renderingLayerMask);

        writer.Write(header.meshName);
        WriteVector3(writer, header.bounds.center);
        WriteVector3(writer, header.bounds.size);
        writer.Write(header.vertexCount);
        writer.Write(header.indexCounts.Length);
        foreach (int indexCount in header.indexCounts) writer.Write(indexCount);
    }

    private static void WriteMeshData(BinaryWriter writer, Mesh mesh)
    {
        Vector3[] positions = mesh.vertices;
        Vector3[] normals = mesh.normals;
        Vector4[] tangents = mesh.tangents;
        Vector2[] uvs = mesh.uv;
        var vertices = new NativeArray<PackedVertex>(positions.Length, Allocator.Persistent);
        try
        {
            for (int i = 0; i < positions.Length; i++)
            {
                vertices[i] = new PackedVertex
                {
                    position = positions[i],
                    normal = i < normals.Length ? PackSNorm8(normals[i]) : 0,
                    tangent = i < tangents.Length ? PackSNorm8(tangents[i]) : 0,
                    uv = i < uvs.Length ? uvs[i] : Vector2.zero,
                };
            }
            WriteBytes(writer, vertices);
        }
        finally
        {
            vertices.Dispose();
        }
        for (int s = 0; s < mesh.subMeshCount; s++)
        {
            using (var indices = new NativeArray<int>(mesh.GetIndices(s), Allocator.Persistent))
            {
                WriteBytes(writer, indices);
            }
        }
    }

    private static uint PackSNorm8(Vector4 value)
    {
        uint Pack(float v) => (uint)(sbyte)Mathf.RoundToInt(Mathf.Clamp(v, -1f, 1f) * 127f) & 0xFF;
        return Pack(value.x) | (Pack(value.y) << 8) | (Pack(value.z) << 16) | (Pack(value.w) << 24);
    }

    private static void WriteBytes<T>(BinaryWriter writer, NativeArray<T> array) where T : struct
    {
        writer.Write(array.Reinterpret<byte>(UnsafeUtility.SizeOf<T>()).AsReadOnlySpan());
    }

    private static void WriteVector3(BinaryWriter writer, Vector3 value)
    {
        writer.Write(value.x);
        writer.Write(value.y);
        writer.Write(value.z);
    }

    // ----------------------------------------
    // 読む
    // ----------------------------------------

    private static Part ReadHeader(BinaryReader reader, out Header header)
    {
        var part = new Part();
        GlobalObjectId.TryParse(reader.ReadString(), out GlobalObjectId materialId);
        part.material = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(materialId) as Material;
        part.buildingKey = reader.ReadString();
        part.layer = reader.ReadInt32();
        part.shadowCastingMode = (ShadowCastingMode)reader.ReadInt32();
        part.receiveShadows = reader.ReadBoolean();
        part.lightProbeUsage = (LightProbeUsage)reader.ReadInt32();
        part.reflectionProbeUsage = (ReflectionProbeUsage)reader.ReadInt32();
        part.renderingLayerMask = reader.ReadUInt32();

        header = new Header { meshName = reader.ReadString() };
        Vector3 center = ReadVector3(reader);
        header.bounds = new Bounds(center, ReadVector3(reader));
        header.vertexCount = reader.ReadInt32();
        header.indexCounts = new int[reader.ReadInt32()];
        for (int s = 0; s < header.indexCounts.Length; s++) header.indexCounts[s] = reader.ReadInt32();
        return part;
    }

    private static Mesh ReadMeshData(BinaryReader reader, Header header)
    {
        var mesh = new Mesh { name = header.meshName, hideFlags = HideFlags.HideAndDontSave };

        mesh.SetVertexBufferParams(header.vertexCount, vertexLayout);
        using (NativeArray<PackedVertex> vertices = ReadBytes<PackedVertex>(reader, header.vertexCount))
        {
            mesh.SetVertexBufferData(vertices, 0, 0, header.vertexCount, 0, updateFlags);
        }

        int totalIndices = 0;
        foreach (int indexCount in header.indexCounts) totalIndices += indexCount;
        mesh.SetIndexBufferParams(totalIndices, IndexFormat.UInt32);
        using (NativeArray<int> indices = ReadBytes<int>(reader, totalIndices))
        {
            mesh.SetIndexBufferData(indices, 0, 0, totalIndices, updateFlags);
        }

        mesh.subMeshCount = header.indexCounts.Length;
        int start = 0;
        for (int s = 0; s < header.indexCounts.Length; s++)
        {
            mesh.SetSubMesh(s, new SubMeshDescriptor(start, header.indexCounts[s]) { bounds = header.bounds, vertexCount = header.vertexCount }, updateFlags);
            start += header.indexCounts[s];
        }
        mesh.bounds = header.bounds;
        mesh.UploadMeshData(true);  // CPU側のデータは要らないので捨てる(メモリを減らす)
        return mesh;
    }

    /// <summary>
    /// WriteBytes で書いた配列を読む。使い終わったら Dispose する。
    /// </summary>
    private static NativeArray<T> ReadBytes<T>(BinaryReader reader, int length) where T : struct
    {
        var array = new NativeArray<T>(length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        System.Span<byte> bytes = array.Reinterpret<byte>(UnsafeUtility.SizeOf<T>()).AsSpan();
        while (bytes.Length > 0)
        {
            int read = reader.Read(bytes);
            if (read <= 0) throw new EndOfStreamException("編集用の街のファイルが途中で切れています。作り直してください。");
            bytes = bytes.Slice(read);
        }
        return array;
    }

    private static Vector3 ReadVector3(BinaryReader reader) => new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
}
#endif
