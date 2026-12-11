using System;
using System.Collections.Generic;
using UnityEngine;

/*
+=====================================
 File   : CS_MayaPreviewBlendShapes
 Summary: Blend shapes from Maya (blendShape deformers before the skin: the face rig).
          - MESH_DATA_V2 with "blendShapes": the mesh comes at weight 0 (no expression), and every target
            with the offsets of the vertices it moves (positions and normals, Maya space, computed by Maya)
            and its current weight. In-betweens are frames of the same target.
          - BLEND_WEIGHTS (face controllers moved, playback): only the weights; the mesh follows here.
          - Deformed on the CPU like CS_MayaPreviewSkin: a skinned mesh is blended before the skin (the skin
            asks Blend()), any other mesh is blended here. The live object keeps its MeshRenderer.
          - Export: AddTo() puts them on the export mesh as Unity blend shapes (frame weight 100 = the
            target), so the FBX gets BlendShape / BlendShapeChannel / Shape and the imported model has them
            in its SkinnedMeshRenderer. WeightsPercent: the weights now (the FBX's DeformPercent).
 History: 2026/12/10 New
=====================================+
*/
public class CS_MayaPreviewBlendShapes : MonoBehaviour
{
    // =========================================================
    // Messages (JsonUtility)
    // =========================================================

    [Serializable]
    public class ShapeData
    {
        public string name;
        public float weight;            // Maya weight now (1 = the target) x envelope
        public FrameData[] frames;      // the target and its in-betweens
    }

    [Serializable]
    public class FrameData
    {
        public float weight;            // Maya weight of this frame (1 = the target, 0.5 = an in-between)
        public int[] indices;           // the vertices it moves or turns
        public float[] positions;       // 3 per index: position offset, Maya space
        public float[] normals;         // 3 per index: normal offset, Maya space (empty = none)
    }

    [Serializable]
    public class WeightsData
    {
        public string type;
        public string name;             // the mesh (Maya shape path)
        public float[] weights;         // same order as the shapes
    }

    private class Frame
    {
        public float weight;
        public int[] indices;
        public Vector3[] positions;
        public Vector3[] normals;       // null = none
    }

    private class Shape
    {
        public string name;
        public Frame[] frames;          // weight ascending
        public float[] frameWeights;
    }

    private static readonly List<CS_MayaPreviewBlendShapes> s_all = new List<CS_MayaPreviewBlendShapes>();

    // =========================================================
    // State
    // =========================================================

    private string _mayaName;
    private Shape[] _shapes;
    private float[] _weights;
    private int _vertexCount;
    private bool _skinned;
    private Mesh _mesh;
    private Vector3[] _basePositions, _baseNormals;     // Maya space, weight 0
    private Vector3[] _positions, _normals;             // blended (work arrays)
    private Vector3[] _unityVertices, _unityNormals;
    private bool _tangents;
    private bool _dirty;

    public int ShapeCount => _shapes != null ? _shapes.Length : 0;

    // =========================================================
    // From the runtime server
    // =========================================================

    // MESH_DATA_V2. skinned: the skin deforms the mesh and asks Blend(); otherwise the mesh is blended here.
    // Call it before CS_MayaPreviewSkin.Apply.
    public static CS_MayaPreviewBlendShapes Apply(GameObject target, Mesh mesh, string mayaName, float[] positions,
                                                  float[] normals, ShapeData[] shapes, bool skinned)
    {
        var component = target.GetComponent<CS_MayaPreviewBlendShapes>();
        int count = positions != null ? positions.Length / 3 : 0;
        if (shapes == null || shapes.Length == 0 || count == 0)
        {
            if (component != null)
            {
                component.Clear();          // Destroy is late: the skin must not find shapes this frame
                Destroy(component);
            }
            return null;
        }
        if (component == null) component = target.AddComponent<CS_MayaPreviewBlendShapes>();
        component.Set(mesh, mayaName, positions, normals, shapes, count, skinned);
        if (component.ShapeCount == 0) return null;
        if (!skinned) component.Deform();
        return component;
    }

    // BLEND_WEIGHTS: the mesh with this name takes the new weights.
    public static void ApplyWeights(WeightsData data)
    {
        if (data == null || data.weights == null || string.IsNullOrEmpty(data.name)) return;
        foreach (CS_MayaPreviewBlendShapes blend in s_all)
        {
            if (blend == null || blend._mayaName != data.name || blend._weights == null) continue;
            bool changed = false;
            int count = Mathf.Min(blend._weights.Length, data.weights.Length);
            for (int i = 0; i < count; i++)
            {
                if (blend._weights[i] == data.weights[i]) continue;
                blend._weights[i] = data.weights[i];
                changed = true;
            }
            if (changed) blend.MarkDirty();
        }
    }

    private void Clear()
    {
        _shapes = null;
        _weights = null;
        _vertexCount = 0;
    }

    private void Set(Mesh mesh, string mayaName, float[] positions, float[] normals, ShapeData[] shapes, int count, bool skinned)
    {
        _mesh = mesh;
        _mayaName = mayaName;
        _skinned = skinned;
        _vertexCount = count;
        _basePositions = new Vector3[count];
        for (int i = 0; i < count; i++) _basePositions[i] = new Vector3(positions[i * 3], positions[i * 3 + 1], positions[i * 3 + 2]);
        _baseNormals = null;
        if (normals != null && normals.Length == positions.Length)
        {
            _baseNormals = new Vector3[count];
            for (int i = 0; i < count; i++) _baseNormals[i] = new Vector3(normals[i * 3], normals[i * 3 + 1], normals[i * 3 + 2]);
        }
        _tangents = mesh != null && mesh.uv != null && mesh.uv.Length == count;

        var list = new List<Shape>(shapes.Length);
        var weights = new List<float>(shapes.Length);
        var names = new HashSet<string>();
        foreach (ShapeData data in shapes)
        {
            Shape shape = Read(data, count);
            if (shape == null) continue;
            // Unity needs unique names on one mesh
            string baseName = string.IsNullOrEmpty(shape.name) ? "Shape" : shape.name;
            string name = baseName;
            for (int n = 2; !names.Add(name); n++) name = baseName + "_" + n;
            shape.name = name;
            list.Add(shape);
            weights.Add(data.weight);
        }
        _shapes = list.ToArray();
        _weights = weights.ToArray();
    }

    private static Shape Read(ShapeData data, int vertexCount)
    {
        if (data == null || data.frames == null) return null;
        var frames = new List<Frame>(data.frames.Length);
        foreach (FrameData f in data.frames)
        {
            if (f == null || f.indices == null || f.positions == null || f.positions.Length != f.indices.Length * 3) continue;
            if (f.weight <= 0f) continue;
            bool withNormals = f.normals != null && f.normals.Length == f.positions.Length;
            var frame = new Frame
            {
                weight = f.weight,
                indices = f.indices,
                positions = new Vector3[f.indices.Length],
                normals = withNormals ? new Vector3[f.indices.Length] : null,
            };
            bool valid = true;
            for (int k = 0; k < f.indices.Length; k++)
            {
                if ((uint)f.indices[k] >= (uint)vertexCount) { valid = false; break; }
                frame.positions[k] = new Vector3(f.positions[k * 3], f.positions[k * 3 + 1], f.positions[k * 3 + 2]);
                if (withNormals) frame.normals[k] = new Vector3(f.normals[k * 3], f.normals[k * 3 + 1], f.normals[k * 3 + 2]);
            }
            if (valid) frames.Add(frame);
        }
        if (frames.Count == 0) return null;
        frames.Sort((a, b) => a.weight.CompareTo(b.weight));
        for (int i = frames.Count - 1; i > 0; i--)
            if (frames[i].weight <= frames[i - 1].weight) frames.RemoveAt(i);     // Unity needs ascending weights
        var shape = new Shape { name = data.name, frames = frames.ToArray(), frameWeights = new float[frames.Count] };
        for (int i = 0; i < frames.Count; i++) shape.frameWeights[i] = frames[i].weight;
        return shape;
    }

    // =========================================================
    // Blending
    // =========================================================

    private void OnEnable() { if (!s_all.Contains(this)) s_all.Add(this); }
    private void OnDisable() { s_all.Remove(this); }

    private void MarkDirty()
    {
        if (_skinned && TryGetComponent(out CS_MayaPreviewSkin skin)) skin.MarkDirty();
        else _dirty = true;
    }

    private void LateUpdate()
    {
        if (_dirty) Deform();
    }

    // The offsets of the shapes at their weights, added to positions / normals (Maya space, the same
    // vertices as the mesh). Normals are not normalized. false = nothing to add (the inputs are used).
    public bool Blend(Vector3[] positions, Vector3[] normals, ref Vector3[] blendedPositions, ref Vector3[] blendedNormals)
    {
        if (_shapes == null || positions == null || positions.Length != _vertexCount) return false;
        bool any = false;
        for (int s = 0; s < _shapes.Length && !any; s++) any = Mathf.Abs(_weights[s]) > 1e-6f;
        if (!any) return false;

        if (blendedPositions == null || blendedPositions.Length != positions.Length) blendedPositions = new Vector3[positions.Length];
        Array.Copy(positions, blendedPositions, positions.Length);
        bool withNormals = normals != null && normals.Length == positions.Length;
        if (withNormals)
        {
            if (blendedNormals == null || blendedNormals.Length != normals.Length) blendedNormals = new Vector3[normals.Length];
            Array.Copy(normals, blendedNormals, normals.Length);
        }
        for (int s = 0; s < _shapes.Length; s++)
        {
            float weight = _weights[s];
            if (Mathf.Abs(weight) <= 1e-6f) continue;
            Shape shape = _shapes[s];
            Mix(shape.frameWeights, weight, out int a, out float fa, out int b, out float fb);
            Add(shape.frames[a], fa, blendedPositions, withNormals ? blendedNormals : null);
            if (b >= 0) Add(shape.frames[b], fb, blendedPositions, withNormals ? blendedNormals : null);
        }
        return true;
    }

    private static void Add(Frame frame, float factor, Vector3[] positions, Vector3[] normals)
    {
        if (factor == 0f) return;
        int[] indices = frame.indices;
        for (int k = 0; k < indices.Length; k++) positions[indices[k]] += frame.positions[k] * factor;
        if (normals == null || frame.normals == null) return;
        for (int k = 0; k < indices.Length; k++) normals[indices[k]] += frame.normals[k] * factor;
    }

    // The offset at weight w = fa x frame a + fb x frame b (b = -1: none). Linear between frames, from 0 to the
    // first frame, the last two frames extended beyond the last one (as Unity's blend shape frames, and as
    // frame_mix in mesh_payload.py).
    private static void Mix(float[] frameWeights, float weight, out int a, out float fa, out int b, out float fb)
    {
        b = -1;
        fb = 0f;
        int last = frameWeights.Length - 1;
        if (weight <= frameWeights[0] || last == 0)
        {
            a = 0;
            fa = weight / frameWeights[0];
            return;
        }
        int n = 1;
        while (n < last && weight > frameWeights[n]) n++;
        float t = (weight - frameWeights[n - 1]) / (frameWeights[n] - frameWeights[n - 1]);
        a = n - 1;
        fa = 1f - t;
        b = n;
        fb = t;
    }

    // A mesh without a skin: blended here.
    private void Deform()
    {
        _dirty = false;
        if (_skinned || _mesh == null || _basePositions == null || _mesh.vertexCount != _vertexCount) return;
        Vector3[] positions = _basePositions, normals = _baseNormals;
        if (Blend(_basePositions, _baseNormals, ref _positions, ref _normals))
        {
            positions = _positions;
            normals = _baseNormals != null ? _normals : null;
        }
        if (_unityVertices == null || _unityVertices.Length != _vertexCount) _unityVertices = new Vector3[_vertexCount];
        // Maya (X Y Z) -> Unity (X Y -Z), same as the mesh sync.
        for (int i = 0; i < _vertexCount; i++) _unityVertices[i] = new Vector3(positions[i].x, positions[i].y, -positions[i].z);
        _mesh.SetVertices(_unityVertices);
        if (normals != null)
        {
            if (_unityNormals == null || _unityNormals.Length != _vertexCount) _unityNormals = new Vector3[_vertexCount];
            for (int i = 0; i < _vertexCount; i++)
            {
                Vector3 n = normals[i].normalized;
                _unityNormals[i] = new Vector3(n.x, n.y, -n.z);
            }
            _mesh.SetNormals(_unityNormals);
        }
        else _mesh.RecalculateNormals();
        if (_tangents) _mesh.RecalculateTangents();
        _mesh.RecalculateBounds();
        CS_MayaPreviewSelection.NotifyMeshChanged(_mesh);
        CS_MayaPreviewOutline.NotifyMeshChanged(_mesh);
        CS_MayaPreviewFrameCache.MarkDirty();
    }

    // =========================================================
    // Export
    // =========================================================

    // The weights now, as Unity blend shape weights (100 = the target), in the order of AddTo.
    public float[] WeightsPercent
    {
        get
        {
            if (_weights == null) return null;
            var result = new float[_weights.Length];
            for (int i = 0; i < result.Length; i++) result[i] = _weights[i] * 100f;
            return result;
        }
    }

    public static float[] WeightsPercentOf(GameObject o) =>
        o != null && o.TryGetComponent(out CS_MayaPreviewBlendShapes blend) && blend.ShapeCount > 0 ? blend.WeightsPercent : null;

    // Puts the shapes on a mesh with the same vertices as the live mesh (Unity space, same units).
    public void AddTo(Mesh mesh)
    {
        if (mesh == null || _shapes == null || mesh.vertexCount != _vertexCount) return;
        mesh.ClearBlendShapes();
        var deltaVertices = new Vector3[_vertexCount];
        var deltaNormals = new Vector3[_vertexCount];
        foreach (Shape shape in _shapes)
        {
            foreach (Frame frame in shape.frames)
            {
                Array.Clear(deltaVertices, 0, deltaVertices.Length);
                Array.Clear(deltaNormals, 0, deltaNormals.Length);
                for (int k = 0; k < frame.indices.Length; k++)
                {
                    Vector3 d = frame.positions[k];
                    deltaVertices[frame.indices[k]] = new Vector3(d.x, d.y, -d.z);
                    if (frame.normals == null) continue;
                    Vector3 n = frame.normals[k];
                    deltaNormals[frame.indices[k]] = new Vector3(n.x, n.y, -n.z);
                }
                try
                {
                    mesh.AddBlendShapeFrame(shape.name, frame.weight * 100f, deltaVertices,
                                            frame.normals != null ? deltaNormals : null, null);
                }
                catch (ArgumentException exception)
                {
                    Debug.LogWarning("Maya Preview : ブレンドシェイプを追加できません " + shape.name + ": " + exception.Message);
                    break;
                }
            }
        }
    }

    // A mesh without a skin: a copy of the live mesh at weight 0 with the shapes. Caller destroys it.
    // null = this mesh has no blend shapes (or is skinned: CS_MayaPreviewSkin.BindMesh adds them).
    public static Mesh BaseMeshOf(GameObject o, Mesh live)
    {
        if (o == null || live == null || !o.TryGetComponent(out CS_MayaPreviewBlendShapes blend)) return null;
        if (blend._skinned || blend.ShapeCount == 0 || live.vertexCount != blend._vertexCount) return null;
        Mesh copy = Instantiate(live);
        copy.name = live.name;
        var vertices = new Vector3[blend._vertexCount];
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 p = blend._basePositions[i];
            vertices[i] = new Vector3(p.x, p.y, -p.z);
        }
        copy.SetVertices(vertices);
        if (blend._baseNormals != null)
        {
            var normals = new Vector3[blend._vertexCount];
            for (int i = 0; i < normals.Length; i++)
            {
                Vector3 n = blend._baseNormals[i].normalized;
                normals[i] = new Vector3(n.x, n.y, -n.z);
            }
            copy.SetNormals(normals);
        }
        copy.RecalculateBounds();
        blend.AddTo(copy);
        return copy;
    }
}
