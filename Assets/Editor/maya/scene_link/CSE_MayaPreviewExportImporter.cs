using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

/*
+=====================================
 File   : CSE_MayaPreviewExportImporter
 Summary: Finishes a Maya preview export inside the project by itself (no menu).
          MS2027.exe writes into Assets/Designer, one folder per type (Character ...):
          Mesh/<type>/<name>.fbx, Texture/<type>/*, Json/<type>/<name>.mpx.json.
          When the editor imports the .mpx.json:
          - Texture/<type>/* get their import settings (normal map / linear data),
          - Material/<type>/MT_*.mat are made or updated (shader + every value + textures),
          - the FBX gets those materials (material remap in its import settings),
          - Prefab/<type>/<name>.prefab is made once (a variant of the FBX: later exports
            update it through the FBX, changes made to the prefab are kept).
          Types without materials / prefab (Motion) only get the FBX.
          Old exports (<Folder>/MayaPreview/Exports, no type) still work.
          Right click a .mpx.json > Maya Preview > Rebuild From Export runs it again.
 History: 2026/10/11 New
          2026/10/11 FBX + Designer folders, automatic (no Import menu, no prefab)
          2026/11/09 Folders per export type, prefab
          2026/11/18 Outline materials (SHG_Outline, from the preview's outlines): width converted
                     to the imported model's scale, no shadow casting
          2026/11/18 A single top object is the model root (no extra file-name object above it)
          2026/11/22 SDF / height maps uncompressed; textures found by name with or without extension
          2026/11/29 A material remap set by hand to a material of another folder is kept on re-export
          2026/12/10 Colour variations (variantOf) are made as materials too, but not remapped (not in the FBX)
          2026/12/15 Outlines and mask layers with blend shapes ("<mesh>_Outline", "<mesh>_Mask<n>") get
                     CS_MayaPreviewBlendFollow on the prefab: they follow the mesh's expressions
          2026/12/16 Exports of version 5 (exes before 12/16): the material directions (_FaceFront, _FaceRight,
                     _EyeGaze) turned here like the mesh; written unturned, the face came out red (lit from behind).
                     The exe 2026_1216_09 already turns them but still writes version 5: a material is turned only
                     when its front (_FaceFront, else _EyeGaze) looks to -Z (the live preview's front)
          2026/12/16 Skinned meshes drawn in the mesh's space: a skinned renderer is drawn in its root bone's
                     space, and Maya's root joint is turned (Jnt_Root: 90 degrees). The toon shaders read the
                     face's front / right / up and the eyes in object space (measured on the mesh): in the
                     exported model they turned with the joint (chin's underside lit, face shadow wrong).
                     A "MeshFrame" under the root bone, where the mesh was at bind time, becomes the root bone:
                     the mesh's space again, still moving with the root joint.
                     Tools > Maya Preview > Fix Skinned Prefabs does it for prefabs exported before
          2026/12/20 A material labelled MayaPreviewKeep (tuned in Unity) is not overwritten by an export
=====================================+
*/
public class CSE_MayaPreviewExportImporter : AssetPostprocessor
{
    private static readonly HashSet<string> s_pending = new HashSet<string>();
    // A material with this asset label is not overwritten by exports (see BuildMaterial).
    public const string KeepLabel = "MayaPreviewKeep";
    private static bool IsKept(Material material) => material != null && Array.IndexOf(AssetDatabase.GetLabels(material), KeepLabel) >= 0;


    // =========================================================
    // Automatic build when an export lands in Assets
    // =========================================================

    private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
    {
        foreach (string path in imported) Check(path);
        foreach (string path in moved) Check(path);
    }

    private static void Check(string path)
    {
        if (!path.EndsWith(CS_MayaPreviewExport.ManifestExtension, StringComparison.OrdinalIgnoreCase)) return;
        if (s_pending.Add(path) && s_pending.Count == 1) EditorApplication.delayCall += Flush;
    }

    private static void Flush()
    {
        var paths = new List<string>(s_pending);
        s_pending.Clear();
        foreach (string path in paths)
        {
            try { Build(path); }
            catch (Exception exception) { Debug.LogException(exception); }
        }
    }


    // =========================================================
    // Menu
    // =========================================================

    [MenuItem("Assets/Maya Preview/Rebuild From Export", true)]
    private static bool RebuildValidate()
    {
        string path = AssetDatabase.GetAssetPath(Selection.activeObject);
        return !string.IsNullOrEmpty(path) && path.EndsWith(CS_MayaPreviewExport.ManifestExtension, StringComparison.OrdinalIgnoreCase);
    }

    [MenuItem("Assets/Maya Preview/Rebuild From Export")]
    private static void Rebuild() => Build(AssetDatabase.GetAssetPath(Selection.activeObject));


    // =========================================================
    // Build
    // =========================================================

    // Assets/Designer/Json/<type>/<name>.mpx.json -> Assets/Designer
    // <Folder>/MayaPreview/Exports/<name>.mpx.json -> <Folder> (old exports)
    private static string RootOf(string manifestPath, CS_MayaPreviewExportManifest manifest)
    {
        string folder = Path.GetDirectoryName(manifestPath).Replace('\\', '/');
        if (manifest.version >= 3)
        {
            int json = folder.LastIndexOf("/" + CS_MayaPreviewExport.JsonFolder + "/", StringComparison.OrdinalIgnoreCase);
            if (json > 0) return folder.Substring(0, json);
        }
        string suffix = "/" + CS_MayaPreviewExport.ManifestFolder;
        if (folder.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return folder.Substring(0, folder.Length - suffix.Length);
        return Path.GetDirectoryName(folder).Replace('\\', '/');
    }

    public static void Build(string manifestPath)
    {
        CS_MayaPreviewExportManifest manifest;
        try { manifest = JsonUtility.FromJson<CS_MayaPreviewExportManifest>(File.ReadAllText(manifestPath)); }
        catch (Exception exception)
        {
            Debug.LogWarning("Maya Preview Import : could not read " + manifestPath + "\n" + exception.Message);
            return;
        }
        if (manifest == null || string.IsNullOrEmpty(manifest.fbx)) return;   // old export format (no FBX)

        string root = RootOf(manifestPath, manifest);
        string fbxPath = root + "/" + manifest.fbx;
        bool typed = manifest.version >= 3;
        bool buildMaterials = !typed || manifest.buildMaterials;
        string materialFolder = root + "/" + (typed && !string.IsNullOrEmpty(manifest.materialFolder) ? manifest.materialFolder : CS_MayaPreviewExport.MaterialFolder);
        if (buildMaterials) EnsureFolder(materialFolder);

        // Textures: import settings first (normal maps / linear data).
        if (buildMaterials && manifest.materials != null)
        {
            foreach (CS_MayaPreviewExportMaterial material in manifest.materials)
            {
                if (material?.textures == null) continue;
                foreach (CS_MayaPreviewExportTexture texture in material.textures)
                    if (!string.IsNullOrEmpty(texture.file))
                        SetupTexture(root + "/" + texture.file, texture.normal, texture.linear, CS_MayaPreviewExport.IsDataMap(texture.prop),
                            texture.prop == CS_MayaPreviewClothSeams.MapProp);
            }
        }

        // Version 5: the mesh is turned (MayaTurn); the directions in its materials are not (exes before 12/16)
        // or are (2026_1216_09): see NeedsTurn.
        bool turnDirections = manifest.version >= CS_MayaPreviewExport.TurnedVersion && manifest.version < CS_MayaPreviewExport.DirectionsVersion;
        var materials = new List<Material>();
        if (buildMaterials && manifest.materials != null)
            foreach (CS_MayaPreviewExportMaterial data in manifest.materials)
                materials.Add(data != null ? BuildMaterial(root, materialFolder, data, turnDirections) : null);
        AssetDatabase.SaveAssets();

        // One object at the top (Chara_Test_UNLIT): it becomes the model root itself, no extra
        // "<file name>" object above it. Several at the top: they stay under that root.
        int top = 0;
        if (manifest.nodes != null) foreach (CS_MayaPreviewExportNode node in manifest.nodes) if (node != null && node.parent < 0) top++;
        RemapModel(fbxPath, manifest.materials, materials, buildMaterials, top != 1, manifest.rig || HasSkeleton(fbxPath));
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
        if (model != null && buildMaterials) SetupOutlines(model, manifest.materials, materials);
        UnityEngine.Object ping = model;
        bool prefab = typed && !string.IsNullOrEmpty(manifest.prefab);
        if (model != null && prefab) ping = MakePrefab(model, root + "/" + manifest.prefab) ?? ping;
        if (prefab && buildMaterials)
        {
            SetupEyes(root + "/" + manifest.prefab);
            SetupShade(root + "/" + manifest.prefab);
        }
        if (prefab) SetupSkinFrames(root + "/" + manifest.prefab);
        if (prefab) SetupBlendFollow(root + "/" + manifest.prefab);
        Debug.Log("Maya Preview Import : " + fbxPath +
                  (buildMaterials ? "  (" + materials.Count + " materials in " + materialFolder + ")" : "") +
                  (prefab ? "  prefab " + root + "/" + manifest.prefab : ""), ping);
        if (ping != null) EditorGUIUtility.PingObject(ping);
    }

    // Made once as a variant of the FBX model: re-exports update it through the FBX,
    // and what was added to the prefab in Unity is kept.
    private static UnityEngine.Object MakePrefab(GameObject model, string prefabPath)
    {
        var existing = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (existing != null) return existing;
        EnsureFolder(Path.GetDirectoryName(prefabPath).Replace('\\', '/'));
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
        try
        {
            instance.name = Path.GetFileNameWithoutExtension(prefabPath);
            return PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
        }
        catch (Exception exception)
        {
            Debug.LogWarning("Maya Preview Import : could not make the prefab " + prefabPath + "\n" + exception.Message);
            return null;
        }
        finally { UnityEngine.Object.DestroyImmediate(instance); }
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    // Exports made before the manifest had "rig": look for skeleton joints in the FBX itself.
    private static bool HasSkeleton(string fbxPath)
    {
        try
        {
            byte[] bytes = File.ReadAllBytes(fbxPath);
            byte[] key = System.Text.Encoding.ASCII.GetBytes("LimbNode");
            for (int i = 0; i + key.Length <= bytes.Length; i++)
            {
                int k = 0;
                while (k < key.Length && bytes[i + k] == key[k]) k++;
                if (k == key.Length) return true;
            }
        }
        catch (Exception) { /* unreadable: treat as static */ }
        return false;
    }

    // The FBX uses the MT_ materials (same names as its own materials).
    private static void RemapModel(string fbxPath, CS_MayaPreviewExportMaterial[] data, List<Material> materials, bool staticModel, bool preserveHierarchy, bool rig)
    {
        var importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
        if (importer == null)
        {
            Debug.LogWarning("Maya Preview Import : FBX not found (" + fbxPath + ")");
            return;
        }
        bool changed = false;
        if (importer.importCameras) { importer.importCameras = false; changed = true; }
        if (importer.importLights) { importer.importLights = false; changed = true; }
        // Motion (no materials): the animation settings are left to the user.
        if (staticModel && importer.importAnimation) { importer.importAnimation = false; changed = true; }
        // A skinned model (skeleton exported from Maya): Generic rig, so animations can drive it.
        // Otherwise a static model: no rig.
        if (rig && importer.animationType == ModelImporterAnimationType.None) { importer.animationType = ModelImporterAnimationType.Generic; changed = true; }
        if (staticModel && !rig && importer.animationType != ModelImporterAnimationType.None) { importer.animationType = ModelImporterAnimationType.None; changed = true; }
        if (importer.preserveHierarchy != preserveHierarchy) { importer.preserveHierarchy = preserveHierarchy; changed = true; }
        if (importer.materialImportMode == ModelImporterMaterialImportMode.None)
        {
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            changed = true;
        }

        Dictionary<AssetImporter.SourceAssetIdentifier, UnityEngine.Object> map = importer.GetExternalObjectMap();
        var kept = new List<string>();
        for (int i = 0; i < materials.Count && data != null && i < data.Length; i++)
        {
            if (materials[i] == null || data[i] == null || string.IsNullOrEmpty(data[i].asset)) continue;
            if (!string.IsNullOrEmpty(data[i].variantOf)) continue;   // colour variation: not a material of the FBX
            var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), data[i].asset);
            if (map.TryGetValue(id, out UnityEngine.Object current) && current == materials[i]) continue;
            // Set by hand to a material of another folder (Material/Test ...): kept. Clear it to use the export's again.
            if (current is Material && FolderOf(current) != FolderOf(materials[i]))
            {
                kept.Add(data[i].asset + " -> " + AssetDatabase.GetAssetPath(current));
                continue;
            }
            importer.AddRemap(id, materials[i]);
            changed = true;
        }
        if (kept.Count > 0)
            Debug.Log("Maya Preview Import : 手で変えたマテリアルの割り当てはそのままにしました " + fbxPath + "\n  " + string.Join("\n  ", kept));
        // CS_ToonEyeReflection measures the eyes in a build too
        if (!importer.isReadable && materials.Exists(m => m != null && m.shader != null && m.shader.name == CS_ToonEyeReflection.EyeShader))
        {
            importer.isReadable = true;
            changed = true;
        }
        if (changed) importer.SaveAndReimport();
    }

    private static string FolderOf(UnityEngine.Object asset) => Path.GetDirectoryName(AssetDatabase.GetAssetPath(asset)).Replace('\\', '/');

    // Outline parts: the preview sends the line width in world metres; the shader pushes the hull
    // out in object space, so it is divided by the scale of the renderer that uses it. The outline
    // casts no shadow (a dark ring under the character otherwise).
    private static void SetupOutlines(GameObject model, CS_MayaPreviewExportMaterial[] data, List<Material> materials)
    {
        if (data == null) return;
        var widths = new Dictionary<Material, float>();
        for (int i = 0; i < materials.Count && i < data.Length; i++)
            if (materials[i] != null && data[i] != null && data[i].outlineWidth > 0f) widths[materials[i]] = data[i].outlineWidth;
        if (widths.Count == 0) return;
        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
        {
            Vector3 s = renderer.transform.lossyScale;
            float scale = Mathf.Max(1e-6f, Mathf.Max(Mathf.Abs(s.x), Mathf.Max(Mathf.Abs(s.y), Mathf.Abs(s.z))));
            foreach (Material material in renderer.sharedMaterials)
            {
                if (material == null || !widths.TryGetValue(material, out float width)) continue;
                if (IsKept(material)) continue;     // labelled MayaPreviewKeep: its outline width is kept too
                if (material.HasProperty("_OutlineWidth")) material.SetFloat("_OutlineWidth", width / scale);
                material.SetShaderPassEnabled("ShadowCaster", false);
                EditorUtility.SetDirty(material);
            }
        }
        AssetDatabase.SaveAssets();
    }

    // The pupils mirror what the eyes look at: the script that takes that picture, on the prefab's eye renderers.
    private static void SetupEyes(string prefabPath)
    {
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (asset == null) return;
        bool missing = false;
        foreach (Renderer renderer in asset.GetComponentsInChildren<Renderer>(true))
            missing |= CS_ToonEyeReflection.HasEye(renderer) && !renderer.TryGetComponent(out CS_ToonEyeReflection _);
        if (!missing) return;
        GameObject contents = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            foreach (Renderer renderer in contents.GetComponentsInChildren<Renderer>(true))
                if (CS_ToonEyeReflection.HasEye(renderer) && !renderer.TryGetComponent(out CS_ToonEyeReflection _))
                    renderer.gameObject.AddComponent<CS_ToonEyeReflection>();
            PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(contents); }
    }

    // In the shade of something the whole character darkens: the script that gives the shader the character's box.
    private static void SetupShade(string prefabPath)
    {
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (asset == null || asset.TryGetComponent(out CS_ToonShade _)) return;
        bool toon = false;
        foreach (Renderer renderer in asset.GetComponentsInChildren<Renderer>(true))
            foreach (Material material in renderer.sharedMaterials)
                toon |= material != null && material.shader != null && material.shader.name.Contains("SHG_NTE_");
        if (!toon) return;
        GameObject contents = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            contents.AddComponent<CS_ToonShade>();
            PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(contents); }
    }

    // =========================================================
    // Skinned meshes in the mesh's space
    // =========================================================

    public const string SkinFrameName = "MeshFrame";

    // Prefabs exported before: fixed once per editor session, after the first load outside play mode.
    private const string FixedKey = "MayaPreview.SkinFramesFixed";

    [InitializeOnLoadMethod]
    private static void FixOnLoad()
    {
        if (SessionState.GetBool(FixedKey, false)) return;
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || SessionState.GetBool(FixedKey, false)) return;
            SessionState.SetBool(FixedKey, true);
            FixSkinnedPrefabs();
        };
    }

    [MenuItem("Tools/Maya Preview/Fix Skinned Prefabs")]
    private static void FixSkinnedPrefabs()
    {
        int prefabs = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:TextAsset"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!path.EndsWith(CS_MayaPreviewExport.ManifestExtension, StringComparison.OrdinalIgnoreCase)) continue;
            CS_MayaPreviewExportManifest manifest;
            try { manifest = JsonUtility.FromJson<CS_MayaPreviewExportManifest>(File.ReadAllText(path)); }
            catch (Exception) { continue; }
            if (manifest == null || manifest.version < 3 || string.IsNullOrEmpty(manifest.prefab)) continue;
            if (SetupSkinFrames(RootOf(path, manifest) + "/" + manifest.prefab)) prefabs++;
        }
        Debug.Log("Maya Preview Import : Fix Skinned Prefabs  " + prefabs + " prefabs changed");
    }

    // Each skinned renderer whose root bone is not where its mesh was at bind time gets a frame under that bone.
    private static bool SetupSkinFrames(string prefabPath)
    {
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (asset == null) return false;
        bool missing = false;
        foreach (SkinnedMeshRenderer renderer in asset.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            missing |= NeedsFrame(renderer, out _);
        if (!missing) return false;
        GameObject contents = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            var report = new List<string>();
            foreach (SkinnedMeshRenderer renderer in contents.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!NeedsFrame(renderer, out Matrix4x4 bind)) continue;
                Transform bone = renderer.rootBone;
                Transform frame = FrameUnder(bone, bind);
                renderer.localBounds = Moved(renderer.localBounds, bind.inverse);
                renderer.rootBone = frame;
                report.Add(renderer.name + " (" + bone.name + " " + bind.rotation.eulerAngles.ToString("F0") + ")");
            }
            PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
            Debug.Log("Maya Preview Import : " + prefabPath + "  drawn in the mesh's space: " + string.Join(", ", report));
            return true;
        }
        finally { PrefabUtility.UnloadPrefabContents(contents); }
    }

    // bind = the mesh's space in the root bone's space at bind time (Unity's bindpose of that bone).
    private static bool NeedsFrame(SkinnedMeshRenderer renderer, out Matrix4x4 bind)
    {
        bind = Matrix4x4.identity;
        Transform root = renderer != null ? renderer.rootBone : null;
        if (root == null || root.name == SkinFrameName || renderer.sharedMesh == null) return false;
        int index = Array.IndexOf(renderer.bones, root);
        Matrix4x4[] bindposes = renderer.sharedMesh.bindposes;
        bind = index >= 0 && index < bindposes.Length ? bindposes[index] : root.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
        for (int i = 0; i < 16; i++)
            if (Mathf.Abs(bind[i] - Matrix4x4.identity[i]) > 1e-4f) return true;
        return false;
    }

    // One frame per place under a bone: the mesh, its outline and its mask layers share it.
    private static Transform FrameUnder(Transform bone, Matrix4x4 bind)
    {
        Vector3 position = bind.GetColumn(3);
        Quaternion rotation = bind.rotation;
        Vector3 scale = bind.lossyScale;
        foreach (Transform child in bone)
            if (child.name == SkinFrameName && (child.localPosition - position).sqrMagnitude < 1e-8f &&
                Quaternion.Angle(child.localRotation, rotation) < 0.01f && (child.localScale - scale).sqrMagnitude < 1e-8f)
                return child;
        Transform frame = new GameObject(SkinFrameName).transform;
        frame.SetParent(bone, false);
        frame.localPosition = position;
        frame.localRotation = rotation;
        frame.localScale = scale;
        return frame;
    }

    private static Bounds Moved(Bounds bounds, Matrix4x4 matrix)
    {
        Vector3 c = bounds.center, e = bounds.extents;
        var result = new Bounds(matrix.MultiplyPoint3x4(c), Vector3.zero);
        for (int i = 0; i < 8; i++)
            result.Encapsulate(matrix.MultiplyPoint3x4(c + new Vector3((i & 1) != 0 ? e.x : -e.x, (i & 2) != 0 ? e.y : -e.y, (i & 4) != 0 ? e.z : -e.z)));
        return result;
    }

    // The outline and the mask layers of a mesh with blend shapes are other renderers with the same blend shapes:
    // an animation only moves the mesh's weights, so the script that copies them goes on those children.
    private static void SetupBlendFollow(string prefabPath)
    {
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (asset == null) return;
        bool missing = false;
        foreach (SkinnedMeshRenderer renderer in asset.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            missing |= FollowSourceOf(renderer) != null && !renderer.TryGetComponent(out CS_MayaPreviewBlendFollow _);
        if (!missing) return;
        GameObject contents = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            foreach (SkinnedMeshRenderer renderer in contents.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                SkinnedMeshRenderer source = FollowSourceOf(renderer);
                if (source == null || renderer.TryGetComponent(out CS_MayaPreviewBlendFollow _)) continue;
                renderer.gameObject.AddComponent<CS_MayaPreviewBlendFollow>().Source = source;
            }
            PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(contents); }
    }

    // "<mesh>_Outline" / "<mesh>_Mask<n>" with blend shapes, right under "<mesh>" with blend shapes: that mesh's
    // renderer. null = not an outline / mask layer, or nothing to follow.
    private static SkinnedMeshRenderer FollowSourceOf(SkinnedMeshRenderer renderer)
    {
        if (renderer == null || renderer.sharedMesh == null || renderer.sharedMesh.blendShapeCount == 0) return null;
        Transform parent = renderer.transform.parent;
        if (parent == null || !parent.TryGetComponent(out SkinnedMeshRenderer source)) return null;
        if (source.sharedMesh == null || source.sharedMesh.blendShapeCount == 0) return null;
        string name = renderer.name;
        if (!name.StartsWith(parent.name, StringComparison.Ordinal)) return null;
        string rest = name.Substring(parent.name.Length);
        const string mask = "_Mask";
        bool outline = rest == CS_MayaPreviewOutline.Suffix;
        bool layer = rest.StartsWith(mask, StringComparison.Ordinal) && int.TryParse(rest.Substring(mask.Length), out int number) && number > 0;
        return outline || layer ? source : null;
    }

    private static void SetupTexture(string path, bool normal, bool linear, bool data, bool texels)
    {
        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null)
        {
            AssetDatabase.ImportAsset(path);    // just copied: not imported yet
            importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return;
        }
        bool changed = false;
        // Block compression draws steps into the edge of an SDF shadow.
        if (data && importer.textureCompression != TextureImporterCompression.Uncompressed)
        {
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            changed = true;
        }
        // read texel by texel (the cloth's seam map): no smaller copies
        if (texels && (importer.mipmapEnabled || importer.sRGBTexture || importer.alphaIsTransparency))
        {
            importer.mipmapEnabled = false;
            importer.sRGBTexture = false;
            importer.alphaIsTransparency = false;
            changed = true;
        }
        if (normal && importer.textureType != TextureImporterType.NormalMap) { importer.textureType = TextureImporterType.NormalMap; changed = true; }
        if (!normal && linear && importer.sRGBTexture) { importer.sRGBTexture = false; changed = true; }
        if (changed) importer.SaveAndReimport();
    }

    // A Maya model faces +Z in the written FBX and -Z in the live preview: the material's front still looking to
    // -Z = written in the preview's space (not turned yet).
    private static bool NeedsTurn(CS_MayaPreviewExportMaterial data)
    {
        foreach (string prop in new[] { "_FaceFront", "_EyeGaze" })
            foreach (var v in data.vectors)
                if (v.prop == prop) return v.value.z < 0f;
        return false;
    }

    // <Folder>/Material/MT_xxx.mat: made, or updated in place (references stay valid).
    private static Material BuildMaterial(string root, string materialFolder, CS_MayaPreviewExportMaterial data, bool turnDirections)
    {
        Shader shader = Shader.Find(data.shader);
        if (shader == null)
        {
            Debug.LogWarning("Maya Preview Import : shader \"" + data.shader + "\" not found, using HDRP/Lit (" + data.name + ")");
            shader = Shader.Find("HDRP/Lit");
        }
        string assetName = !string.IsNullOrEmpty(data.asset) ? data.asset : CS_MayaPreviewExport.MaterialAssetName(data.name);
        var material = new Material(shader) { name = assetName };
        if (data.floats != null) foreach (var v in data.floats) if (material.HasProperty(v.prop)) material.SetFloat(v.prop, v.value);
        if (data.ints != null) foreach (var v in data.ints) if (material.HasProperty(v.prop)) material.SetInteger(v.prop, Mathf.RoundToInt(v.value));
        if (data.colors != null) foreach (var v in data.colors) if (material.HasProperty(v.prop)) material.SetColor(v.prop, v.value);
        if (data.vectors != null)
            foreach (var v in data.vectors)
            {
                if (!material.HasProperty(v.prop)) continue;
                bool turn = turnDirections && data.maya && CS_MayaPreviewExport.IsMeshDirection(v.prop) && NeedsTurn(data);
                material.SetVector(v.prop, turn ? CS_MayaPreviewExport.TurnedDirection(v.value) : v.value);
            }
        if (data.textures != null)
        {
            foreach (CS_MayaPreviewExportTexture t in data.textures)
            {
                if (!material.HasProperty(t.prop)) continue;
                Texture texture = !string.IsNullOrEmpty(t.file)
                    ? AssetDatabase.LoadAssetAtPath<Texture>(root + "/" + t.file)
                    : FindProjectTexture(t.textureName);
                if (texture == null)
                {
                    Debug.LogWarning("Maya Preview Import : texture not found " + (string.IsNullOrEmpty(t.file) ? t.textureName : t.file) + " (" + assetName + ")");
                    continue;
                }
                material.SetTexture(t.prop, texture);
                material.SetTextureScale(t.prop, t.scale);
                material.SetTextureOffset(t.prop, t.offset);
            }
        }
        if (data.keywords != null) material.shaderKeywords = data.keywords;
        try { HDMaterial.ValidateMaterial(material); } catch (Exception) { /* not an HDRP shader */ }

        string path = materialFolder + "/" + CS_MayaPreviewExport.SafeName(assetName) + ".mat";
        var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        // Labelled MayaPreviewKeep (tuned in Unity; Inspector, bottom: Asset Labels): its values stay as they are (the
        // FBX is still given this material). Remove the label to let exports write it again.
        if (existing != null && IsKept(existing))
        {
            UnityEngine.Object.DestroyImmediate(material);
            Debug.Log("Maya Preview Import : ラベル " + KeepLabel + " 付きのマテリアルは上書きしませんでした " + path);
            return existing;
        }
        if (existing != null)
        {
            existing.shader = material.shader;
            existing.CopyPropertiesFromMaterial(material);
            existing.shaderKeywords = material.shaderKeywords;
            UnityEngine.Object.DestroyImmediate(material);
            EditorUtility.SetDirty(existing);
            return existing;
        }
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    private static Texture FindProjectTexture(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        name = Path.GetFileNameWithoutExtension(name);   // textures loaded by the player are named "xxx.png"
        foreach (string guid in AssetDatabase.FindAssets(name + " t:Texture"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(path) == name) return AssetDatabase.LoadAssetAtPath<Texture>(path);
        }
        return null;
    }
}
