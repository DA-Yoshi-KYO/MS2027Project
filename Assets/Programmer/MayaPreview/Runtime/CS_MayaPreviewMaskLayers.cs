using System.Collections.Generic;
using UnityEngine;

/*
+=====================================
 File   : CS_MayaPreviewMaskLayers
 Summary: Draws the mask layers of a Maya mesh (CS_MayaPreviewMaterialLibrary.Mask: one material,
          other shaders on the colours of a mask, e.g. skin + fishnet tights).
          A child "MaskLayers" of the mesh holds one renderer per layer number ("Mask1", "Mask2" ...),
          all sharing the mesh: renderer n draws layer n on every part (submesh) whose material has
          one, and nothing on the other parts (GapMaterial). The base map of every layer (and of the
          material itself) is cut to its own colour of the mask, so each pixel is drawn exactly once.
          - Made by Tick when a material of the mesh gets mask layers, removed when none is left.
          - Follows the mesh (Maya edits and skinning rewrite the same Mesh; a new Mesh is picked up),
            the source's show / hide, shadows and property block.
          - Marked internal: never picked, listed in the Hierarchy or exported as an object.
            The export writes the layers itself (CS_MayaPreviewExport.WriteMaskLayers).
 History: 2026/12/09 New
=====================================+
*/
[DisallowMultipleComponent]
public class CS_MayaPreviewMaskLayers : MonoBehaviour
{
    public const string HolderName = "MaskLayers";
    private const float TickInterval = 0.25f;

    private static float s_nextTick;
    private static readonly List<Material> s_sources = new List<Material>();
    private static readonly List<Material> s_found = new List<Material>();

    private MeshRenderer _source;
    private MeshFilter _sourceFilter;
    private readonly List<MeshRenderer> _renderers = new List<MeshRenderer>();
    private readonly List<MeshFilter> _filters = new List<MeshFilter>();
    private readonly List<Material[]> _drawn = new List<Material[]>();         // per layer number: materials set on its renderer
    private readonly List<List<Material>> _parts = new List<List<Material>>(); // per part: its layer materials (null = hidden)
    private MaterialPropertyBlock _block;


    // =========================================================
    // Find / make
    // =========================================================

    // The mask layers drawn on target (a direct child made by Tick), or null.
    public static CS_MayaPreviewMaskLayers Of(GameObject target)
    {
        if (target == null) return null;
        foreach (Transform child in target.transform)
            if (child.TryGetComponent(out CS_MayaPreviewMaskLayers layers)) return layers;
        return null;
    }

    // A few times a second (CS_MayaPreviewInspector.Update): every Maya mesh with a masked material gets its layers.
    public static void Tick()
    {
        if (Time.unscaledTime < s_nextTick) return;
        s_nextTick = Time.unscaledTime + TickInterval;
        CS_MayaPreviewMaterialLibrary library = CS_MayaPreviewMaterialLibrary.Current;
        if (library == null) return;
        foreach (GameObject target in CS_MayaPreviewExport.LiveObjects())
        {
            if (Of(target) != null) continue;
            if (!target.TryGetComponent(out MeshRenderer renderer) || !target.TryGetComponent(out MeshFilter filter)) continue;
            if (HasLayers(library, renderer)) Create(target, renderer, filter);
        }
    }

    private static bool HasLayers(CS_MayaPreviewMaterialLibrary library, Renderer renderer)
    {
        renderer.GetSharedMaterials(s_sources);
        foreach (Material material in s_sources)
        {
            s_found.Clear();
            library.AddLayerMaterials(material, s_found);
            if (s_found.Count > 0) return true;
        }
        return false;
    }

    private static void Create(GameObject target, MeshRenderer renderer, MeshFilter filter)
    {
        var holder = new GameObject(HolderName);
        holder.layer = target.layer;
        holder.AddComponent<CS_MayaPreviewInternal>();
        holder.transform.SetParent(target.transform, false);
        var layers = holder.AddComponent<CS_MayaPreviewMaskLayers>();
        layers._source = renderer;
        layers._sourceFilter = filter;
        layers.Sync();
    }


    // =========================================================
    // Follow the source
    // =========================================================

    private void LateUpdate()
    {
        if (_source == null || _sourceFilter == null)
        {
            Destroy(gameObject);
            return;
        }
        Sync();
    }

    private void Sync()
    {
        CS_MayaPreviewMaterialLibrary library = CS_MayaPreviewMaterialLibrary.Current;
        Mesh mesh = _sourceFilter.sharedMesh;
        _source.GetSharedMaterials(s_sources);
        int parts = library != null && mesh != null ? Mathf.Min(mesh.subMeshCount, s_sources.Count) : 0;

        // Layer n of every part
        int depth = 0;
        while (_parts.Count < parts) _parts.Add(new List<Material>());
        for (int i = 0; i < parts; i++)
        {
            _parts[i].Clear();
            library.AddLayerMaterials(s_sources[i], _parts[i]);
            depth = Mathf.Max(depth, _parts[i].Count);
        }
        if (depth == 0)
        {
            Destroy(gameObject);
            return;
        }
        while (_renderers.Count < depth) AddRenderer();
        while (_renderers.Count > depth) RemoveLastRenderer();

        Material gap = library.GapMaterial;
        gameObject.layer = _source.gameObject.layer;
        bool shown = _source.enabled && _source.gameObject.activeInHierarchy;
        bool block = _source.HasPropertyBlock();
        if (block)
        {
            if (_block == null) _block = new MaterialPropertyBlock();
            _source.GetPropertyBlock(_block);
        }

        for (int n = 0; n < depth; n++)
        {
            // Parts after the last one with this layer are left out of the array (not drawn at all).
            int count = 0;
            for (int i = 0; i < parts; i++) if (Pick(n, i) != null) count = i + 1;
            SetMaterials(n, count, gap);

            MeshRenderer renderer = _renderers[n];
            if (_filters[n].sharedMesh != mesh) _filters[n].sharedMesh = mesh;
            renderer.gameObject.layer = _source.gameObject.layer;
            renderer.enabled = shown && count > 0;
            renderer.shadowCastingMode = _source.shadowCastingMode;
            renderer.receiveShadows = _source.receiveShadows;
            renderer.renderingLayerMask = _source.renderingLayerMask;
            renderer.lightProbeUsage = _source.lightProbeUsage;
            renderer.reflectionProbeUsage = _source.reflectionProbeUsage;
            renderer.motionVectorGenerationMode = _source.motionVectorGenerationMode;
            if (block) renderer.SetPropertyBlock(_block);
            else if (renderer.HasPropertyBlock()) renderer.SetPropertyBlock(null);
        }
    }

    private Material Pick(int n, int part) => n < _parts[part].Count ? _parts[part][n] : null;

    // Sets the materials of renderer n only when they changed (no new array every frame).
    private void SetMaterials(int n, int count, Material gap)
    {
        Material[] current = _drawn[n];
        bool same = current != null && current.Length == count;
        for (int i = 0; same && i < count; i++) same = current[i] == (Pick(n, i) ?? gap);
        if (same) return;
        current = new Material[count];
        for (int i = 0; i < count; i++) current[i] = Pick(n, i) ?? gap;
        _drawn[n] = current;
        _renderers[n].sharedMaterials = current;
    }

    private void AddRenderer()
    {
        var child = new GameObject("Mask" + (_renderers.Count + 1));
        child.layer = gameObject.layer;
        child.transform.SetParent(transform, false);
        _filters.Add(child.AddComponent<MeshFilter>());
        _renderers.Add(child.AddComponent<MeshRenderer>());
        _drawn.Add(null);
    }

    private void RemoveLastRenderer()
    {
        int last = _renderers.Count - 1;
        if (_renderers[last] != null) Destroy(_renderers[last].gameObject);
        _renderers.RemoveAt(last);
        _filters.RemoveAt(last);
        _drawn.RemoveAt(last);
    }
}
