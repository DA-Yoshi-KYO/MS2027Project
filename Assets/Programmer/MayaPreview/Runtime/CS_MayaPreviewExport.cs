using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

/*
+=====================================
 File   : CS_MayaPreviewExport
 Summary: Export from the preview player straight into the Unity project.
          <project>/Assets/Designer, one sub folder per export type (Character, Background ...):
            Mesh/<type>/<name>.fbx                hierarchy + meshes (FBX, Maya convention)
            Texture/<type>/*                      texture files of the Maya materials (copied)
            Material/<type>/MT_*.mat              made by the Unity editor when it gets focus
            Prefab/<type>/<name>.prefab           (CSE_MayaPreviewExportImporter)
            Json/<type>/<name>.mpx.json           materials (shader + every value), offsets, list,
                                                  type and the Maya scene (.mb) it came from
          - The types are read from Programmer/MayaPreview/Runtime/MayaPreviewExportTypes.json
            (folder, prefab yes/no, materials yes/no), so they change without a new build.
          - When Maya opens a scene that was exported before, its last export is restored
            (material settings, offsets, list, type and name) and Export asks to overwrite it.
          - Material names always start with "MT_" ("Skin" -> "MT_Skin").
          - Maya meshes are already frozen (world space vertices); the Unity side offset
            moved in the preview is kept as the object's transform.
          - Maya meshes, outlines and joints are written in Maya's own axes (MayaTurn), like Maya's
            FBX export: in Unity the model faces +Z, and animations exported from Maya fit it.
          - Scene objects keep their Unity transforms; skinned meshes are baked (static).
          - Load() reads an export back: Maya material settings and offsets are restored,
            so shader work can continue from that export.
 History: 2026/10/11 New
          2026/10/11 FBX, written into the project (Assets/Designer), MT_ material names
          2026/11/09 Export types, folders per type, prefab, restore / overwrite per Maya scene
          2026/11/18 Outlines made in the preview are exported as a child "<name>_Outline"
          2026/11/22 Textures: every picked file is copied into the project, two exports never share a
                     file name by accident, and Load uses the copy when the original file is not there
          2026/11/22 Maya meshes (centimetres) are written in metres: they came out 100 times too big.
                     Manifest version 4: node positions of Maya meshes in metres
          2026/11/29 Maya data turned to Maya's FBX axes: the model faced backwards in Unity (-Z) until
                     an animation played. The outline of a skinned mesh is skinned too (it did not move).
                     Manifest version 5: Maya node transforms in those axes
          2026/12/09 Mask layers (other shaders on the colours of a mask): a child "<name>_Mask<n>" per
                     layer number with the parts that have it; base maps cut to their colour are written
                     as png (texture.masked)
          2026/12/10 The HM map of hair (_HairHMMap) is a data map (no sRGB, no compression)
          2026/12/10 Colour variations: one more material "<material>_<name>" per variation, base map
                     recoloured (variantOf). Written after the FBX (not used by it); the shown variation is
                     taken off while exporting, so the material itself is written as it is
          2026/12/12 A material with mask layers is written whole (its picture, no cut; Uncut): the layers draw
                     over it. Put on another mesh without the layers it had a hole where the layers were
          2026/12/15 Outlines of meshes with blend shapes have them too, with the weights now: the outline of
                     a mesh without a skin kept the expression of the export (no blend shapes), the outline of a
                     skinned mesh had weight 0. In Unity CS_MayaPreviewBlendFollow copies the mesh's weights to
                     its outline and mask layers (CSE_MayaPreviewExportImporter puts it on the prefab)
          2026/12/16 The directions in the materials (_FaceFront, _FaceRight, _EyeGaze: object space) are turned
                     like the mesh (MayaTurn): the face's SDF map took the light for the one from the other
                     side (front <-> back, left <-> right), the eyes looked backwards. Manifest version 6
          2026/12/16 _ChinPoint (the chin's tip, CS_MayaPreviewMeshData) is a point of the mesh: written in node space
                     like the mesh's points, its length (w) in metres.
                     (DirectionsVersion): the importer turns them for version 5 exports (exes before this)
                     Model names (fbx / prefab / json) keep the "_" of the Maya name: "Grp_Mesh_Test_SDF"
                     came out "GrpMeshTestSDF". Material names stay UpperCamel (the existing MT_ assets)
=====================================+
*/

[Serializable]
public class CS_MayaPreviewExportType
{
    public string id;            // folder name ("Character")
    public string label;         // shown in the panel
    public bool prefab = true;   // make Prefab/<id>/<name>.prefab
    public bool materials = true;// make materials + copy textures
    public string fbxFolder;     // "" = Mesh/<id>
}

[Serializable]
public class CS_MayaPreviewExportTypeList
{
    public CS_MayaPreviewExportNaming naming;
    public CS_MayaPreviewExportType[] types;
}

// File name rules. {type} = type id ("Character"), {name} = the object name in UpperCamel.
[Serializable]
public class CS_MayaPreviewExportNaming
{
    public string material = "MT_{type}_{name}";
    public string fbx = "{name}";
    public string prefab = "{name}";
}

// A name changed in the preview Inspector (Maya objects keep their Maya path).
[Serializable]
public class CS_MayaPreviewExportRename
{
    public string path;          // Maya transform / group path
    public string name;
}

[Serializable]
public class CS_MayaPreviewExportManifest
{
    public int version = 3;
    public string name;
    public string type;          // export type id ("Character"); "" for old exports
    public string scene;         // Maya scene (.mb) the export came from
    public string exportedAt;
    public string units = "FBX: centimetres, Y up (Maya). Transforms below: Unity metres";
    public string fbx;           // "Mesh/<type>/<name>.fbx", relative to Assets/Designer
    public string materialFolder;// "Material/<type>" ("" = old "Material")
    public string prefab;        // "Prefab/<type>/<name>.prefab" ("" = no prefab)
    public bool buildMaterials = true;
    public bool rig;             // the FBX has a skeleton + skin (the importer sets Rig: Generic)
    public CS_MayaPreviewExportNode[] nodes;
    public CS_MayaPreviewExportMaterial[] materials;
    public CS_MayaPreviewExportEntry[] entries;
    public CS_MayaPreviewExportRename[] renames;
}

[Serializable]
public class CS_MayaPreviewExportNode
{
    public string name;
    public int parent = -1;
    public Vector3 position;
    public Quaternion rotation = Quaternion.identity;
    public Vector3 scale = Vector3.one;
    public string mesh;          // mesh name in the FBX ("" = empty object)
    public int[] materials;      // indices into manifest.materials, one per submesh
    public string mayaPath;      // Maya shape path for Maya meshes ("" for scene objects)
}

[Serializable]
public class CS_MayaPreviewExportMaterial
{
    public string name;          // name in the preview (Maya material name for Maya materials)
    public string asset;         // material asset / FBX material name ("MT_...")
    public string shader;
    public bool maya;
    public string mayaSettings;  // preview settings (shader + changed values) for Load()
    public int renderQueue;
    public string[] keywords;
    public CS_MayaPreviewExportFloat[] floats;
    public CS_MayaPreviewExportFloat[] ints;
    public CS_MayaPreviewExportColor[] colors;
    public CS_MayaPreviewExportVector[] vectors;
    public CS_MayaPreviewExportTexture[] textures;
    public float outlineWidth;   // outline (SHG_Outline) part: line width in world metres; 0 = not an outline
    public string variantOf;     // colour variation of this material (preview name); not in the FBX, "" = a material of the FBX
}

[Serializable] public class CS_MayaPreviewExportFloat { public string prop; public float value; }
[Serializable] public class CS_MayaPreviewExportColor { public string prop; public Color value; }
[Serializable] public class CS_MayaPreviewExportVector { public string prop; public Vector4 value; }

[Serializable]
public class CS_MayaPreviewExportTexture
{
    public string prop;
    public string file;          // "Texture/xxx.png" relative to the export folder ("" = use textureName)
    public string textureName;   // texture asset name (looked up in the project when not copied)
    public string source;        // original file path
    public bool normal;
    public bool linear;
    public Vector2 scale = Vector2.one;
    public Vector2 offset;
    public bool masked;          // base map cut to a colour of a mask (written from the preview, not a picked file)
}

[Serializable]
public class CS_MayaPreviewExportEntry
{
    public string label;
    public string mayaGroup;     // Maya group path ("|Chibi_GRP|Chibi_Hat")
    public string mayaMesh;      // Maya shape path of a single Maya mesh
    public string scenePath;     // scene object path ("Chara_Test/Chara")
}


// =========================================================
// Export / load
// =========================================================

public static class CS_MayaPreviewExport
{
    public const string ManifestFolder = "MayaPreview/Exports";   // old exports (before types)
    public const string ManifestExtension = ".mpx.json";
    public const string MeshFolder = "Mesh";
    public const string MaterialFolder = "Material";
    public const string TextureFolder = "Texture";
    public const string PrefabFolder = "Prefab";
    public const string JsonFolder = "Json";
    public const string MaterialPrefix = "MT_";
    public const string ProjectFile = "MayaPreviewProject.txt";   // written next to the player by the build
    public const string TypesFile = "Programmer/MayaPreview/Runtime/MayaPreviewExportTypes.json";   // in Assets
    private const string LivePrefix = "MayaLive_";
    public const float MayaUnitsToMetres = 0.01f;   // Maya sends centimetres, whatever the scene's unit is
    private const int MetresVersion = 4;            // manifests from this version: Maya node positions in metres
    public const int TurnedVersion = 5;             // manifests from this version: Maya node transforms turned (MayaTurn)
    public const int DirectionsVersion = 6;         // manifests from this version: the material directions turned too
    // The preview shows Maya data as Maya (x, y, z) -> Unity (x, y, -z), but Maya's own FBX export comes into
    // Unity as (-x, y, z): the same model turned 180 degrees about Y. Maya data is turned by this on export, so
    // the FBX holds Maya's own coordinates and the model faces +Z in Unity like any FBX from Maya.
    // A half turn is its own inverse (Load turns it back the same way).
    private static readonly Quaternion MayaTurn = new Quaternion(0f, 1f, 0f, 0f);
    // Live Maya mesh space (preview, centimetres) -> node space (Maya axes, metres).
    private static readonly Matrix4x4 MayaToNode = Matrix4x4.Rotate(MayaTurn) * Matrix4x4.Scale(Vector3.one * MayaUnitsToMetres);
    private static Vector3 Turned(Vector3 v) => MayaTurn * v;

    // Directions in a material that are in the mesh's own space (set by the preview for the live mesh): the
    // written mesh is turned (MayaTurn), so these turn with it. w is kept (_EyeGaze: 1 = measured).
    private static readonly string[] MeshDirections = { "_FaceFront", "_FaceRight", "_EyeGaze" };
    public static bool IsMeshDirection(string prop) => Array.IndexOf(MeshDirections, prop) >= 0;
    public static Vector4 TurnedDirection(Vector4 v)
    {
        Vector3 turned = Turned(new Vector3(v.x, v.y, v.z));
        return new Vector4(turned.x, turned.y, turned.z, v.w);
    }
    private static Quaternion Turned(Quaternion q) => MayaTurn * q * Quaternion.Inverse(MayaTurn);

    // A point of the live mesh in a material (_ChinPoint: xyz, and a length of the mesh in w): into node space like
    // the mesh's points.
    private static Vector4 NodePoint(Vector4 v)
    {
        Vector3 p = MayaToNode.MultiplyPoint3x4(new Vector3(v.x, v.y, v.z));
        return new Vector4(p.x, p.y, p.z, v.w * MayaUnitsToMetres);
    }
    private const string ModelRootName = "Maya_Model_Root";

    // One row of the export list.
    public class Item
    {
        public string label;
        public string mayaGroup;   // Maya group path
        public GameObject target;  // Maya mesh or scene object
        public CS_MayaPreviewKind kind;

        public bool Same(Item other) =>
            other != null && (mayaGroup != null ? mayaGroup == other.mayaGroup : other.mayaGroup == null && target == other.target);
    }

    public struct Saved
    {
        public string file;        // manifest path
        public string name;
        public string type;        // "" for old exports
        public string scene;       // Maya scene it came from ("" = unknown)
        public DateTime time;
    }


    // =========================================================
    // Paths
    // =========================================================

    // The Unity project's Assets folder, in this order:
    //   1. the folder chosen in the Export panel (PlayerPrefs)
    //   2. MayaPreviewProject.txt written next to the player by the build
    //   3. a Unity project above the exe's folder (the exe was built into the project)
    private const string ProjectPrefsKey = "MayaPreview.ProjectAssets";
    private static string s_projectAssets;
    private static float s_projectCheckTime = -100f;

    public static string ProjectAssets()
    {
        if (Application.isEditor) return Normalize(Application.dataPath);
        // Checked at most every 2 s (the panel asks every frame).
        if (Time.unscaledTime - s_projectCheckTime < 2f) return s_projectAssets;
        s_projectCheckTime = Time.unscaledTime;
        s_projectAssets = FindProjectAssets();
        return s_projectAssets;
    }

    private static string FindProjectAssets()
    {
        try
        {
            string chosen = PlayerPrefs.GetString(ProjectPrefsKey, "");
            if (IsAssetsFolder(chosen)) return Normalize(chosen);

            string file = Path.Combine(Application.streamingAssetsPath, ProjectFile);
            if (File.Exists(file))
            {
                string path = File.ReadAllText(file).Trim();
                if (IsAssetsFolder(path)) return Normalize(path);
            }

            for (DirectoryInfo dir = new DirectoryInfo(Application.dataPath).Parent; dir != null; dir = dir.Parent)
            {
                string assets = Path.Combine(dir.FullName, "Assets");
                if (IsAssetsFolder(assets)) return Normalize(assets);
            }
        }
        catch (Exception exception) { Debug.LogWarning("Maya Preview Export : " + exception.Message); }
        return null;
    }

    // <project>/Assets of a Unity project (ProjectSettings next to it).
    private static bool IsAssetsFolder(string assets)
    {
        if (string.IsNullOrEmpty(assets) || !Directory.Exists(assets)) return false;
        string project = Path.GetDirectoryName(Normalize(assets));
        return project != null && Directory.Exists(Path.Combine(project, "ProjectSettings"));
    }

    // Export panel: the user points at the project (the project folder or its Assets folder).
    public static bool SetProjectFolder(string path)
    {
        path = Normalize((path ?? "").Trim().Trim('"'));
        if (string.IsNullOrEmpty(path)) return false;
        string assets = IsAssetsFolder(path) ? path : Normalize(Path.Combine(path, "Assets"));
        if (!IsAssetsFolder(assets)) return false;
        PlayerPrefs.SetString(ProjectPrefsKey, assets);
        PlayerPrefs.Save();
        s_projectCheckTime = -100f;
        return true;
    }

    // <project>/Assets/Designer
    public static string ProjectFolder()
    {
        string assets = ProjectAssets();
        return assets != null ? assets + "/Designer" : null;
    }

    public static string Normalize(string path) => (path ?? "").Trim().Replace('\\', '/').TrimEnd('/');


    // =========================================================
    // Export types (MayaPreviewExportTypes.json)
    // =========================================================

    private static CS_MayaPreviewExportType[] s_types;
    private static DateTime s_typesTime;

    private static CS_MayaPreviewExportType[] DefaultTypes() => new[]
    {
        new CS_MayaPreviewExportType { id = "Character",  label = "キャラクター", prefab = true,  materials = true,  fbxFolder = "" },
        new CS_MayaPreviewExportType { id = "Background", label = "背景",        prefab = true,  materials = true,  fbxFolder = "" },
        new CS_MayaPreviewExportType { id = "Effect",     label = "エフェクト",      prefab = true,  materials = true,  fbxFolder = "" },
        new CS_MayaPreviewExportType { id = "Motion",     label = "モーション",      prefab = false, materials = false, fbxFolder = "Motion" },
    };

    // Read again when the file changes (no rebuild needed).
    public static CS_MayaPreviewExportType[] Types()
    {
        string assets = ProjectAssets();
        string file = assets != null ? assets + "/" + TypesFile : null;
        try
        {
            if (file != null && File.Exists(file))
            {
                DateTime time = File.GetLastWriteTimeUtc(file);
                if (s_types != null && time == s_typesTime) return s_types;
                var list = JsonUtility.FromJson<CS_MayaPreviewExportTypeList>(File.ReadAllText(file));
                var valid = new List<CS_MayaPreviewExportType>();
                if (list?.types != null)
                    foreach (CS_MayaPreviewExportType t in list.types)
                        if (t != null && !string.IsNullOrWhiteSpace(t.id))
                        {
                            t.id = SafeName(t.id);
                            if (string.IsNullOrWhiteSpace(t.label)) t.label = t.id;
                            valid.Add(t);
                        }
                if (valid.Count > 0)
                {
                    s_naming = list.naming ?? new CS_MayaPreviewExportNaming();
                    s_types = valid.ToArray();
                    s_typesTime = time;
                    return s_types;
                }
            }
        }
        catch (Exception exception) { Debug.LogWarning("Maya Preview Export : " + file + "\n" + exception.Message); }
        if (s_types == null || s_typesTime != default) { s_types = DefaultTypes(); s_naming = new CS_MayaPreviewExportNaming(); s_typesTime = default; }
        return s_types;
    }

    private static CS_MayaPreviewExportNaming s_naming = new CS_MayaPreviewExportNaming();

    public static CS_MayaPreviewExportNaming Naming
    {
        get { Types(); return s_naming; }
    }

    // "chara_test" -> "CharaTest", "outline" -> "Outline" (project rule: UpperCamel)
    // keepUnderscore: "Grp_Mesh_Test" stays "Grp_Mesh_Test" (model names keep the Maya name's "_")
    public static string UpperCamel(string name, bool keepUnderscore = false)
    {
        char[] separators = keepUnderscore ? new[] { '-', ' ', '.', '|', ':' } : new[] { '_', '-', ' ', '.', '|', ':' };
        var result = new StringBuilder();
        foreach (string part in (name ?? "").Split(separators, StringSplitOptions.RemoveEmptyEntries))
            result.Append(char.ToUpperInvariant(part[0])).Append(part, 1, part.Length - 1);
        return result.Length > 0 ? SafeName(result.ToString()) : "Export";
    }

    public static string ApplyRule(string rule, CS_MayaPreviewExportType type, string name, bool keepUnderscore = false)
    {
        if (string.IsNullOrWhiteSpace(rule)) rule = "{name}";
        if (!keepUnderscore)
            return SafeName(rule.Replace("{type}", type != null ? type.id : "").Replace("{name}", UpperCamel(name)).Replace("__", "_").Trim('_'));
        // The rule is tidied before the name goes in (an empty {type} leaves "__" / a "_" at an end),
        // so the name's own "_" stay as they are.
        string tidy = rule.Replace("{type}", type != null ? type.id : "").Replace("__", "_").Trim('_');
        return SafeName(tidy.Replace("{name}", UpperCamel(name, true)));
    }

    // Export name (fbx / prefab / json) of the first object in the list: the "_" of the Maya name are kept.
    public static string ExportName(CS_MayaPreviewExportType type, string objectName) => ApplyRule(Naming.fbx, type, objectName, true);
    public static string PrefabName(CS_MayaPreviewExportType type, string objectName) => ApplyRule(Naming.prefab, type, objectName, true);

    // "Skin" / "MT_Skin" / "MT_Character_Skin" -> "MT_Character_Skin" (rule: MT_{type}_{name})
    public static string MaterialAssetName(string name, CS_MayaPreviewExportType type)
    {
        name = (name ?? "").Replace(" (Instance)", "").Trim();
        if (name.StartsWith(MaterialPrefix, StringComparison.OrdinalIgnoreCase)) name = name.Substring(MaterialPrefix.Length);
        if (type != null && name.StartsWith(type.id + "_", StringComparison.OrdinalIgnoreCase)) name = name.Substring(type.id.Length + 1);
        return ApplyRule(Naming.material, type, name);
    }


    // =========================================================
    // Names changed in the Inspector
    // =========================================================

    private static readonly Dictionary<string, string> s_renames = new Dictionary<string, string>();

    // Maya transform / group path -> shown name (the Maya name unless renamed)
    public static string NameOf(string path) =>
        path != null && s_renames.TryGetValue(path, out string name) ? name : LastSegment(path ?? "");

    public static void Rename(string path, string name)
    {
        if (string.IsNullOrEmpty(path)) return;
        name = (name ?? "").Trim();
        if (name.Length == 0 || name == LastSegment(path)) s_renames.Remove(path);
        else s_renames[path] = name;
    }

    private static CS_MayaPreviewExportRename[] RenameList()
    {
        var list = new List<CS_MayaPreviewExportRename>();
        foreach (KeyValuePair<string, string> pair in s_renames) list.Add(new CS_MayaPreviewExportRename { path = pair.Key, name = pair.Value });
        return list.ToArray();
    }

    public static CS_MayaPreviewExportType FindType(string id)
    {
        foreach (CS_MayaPreviewExportType t in Types())
            if (string.Equals(t.id, id, StringComparison.OrdinalIgnoreCase)) return t;
        return null;
    }

    public static string FbxFile(CS_MayaPreviewExportType type, string name) =>
        (string.IsNullOrWhiteSpace(type.fbxFolder) ? MeshFolder + "/" + type.id : Normalize(type.fbxFolder).Trim('/')) + "/" + SafeName(name) + ".fbx";

    public static string ManifestPath(string root, string type, string name) =>
        Normalize(root) + "/" + JsonFolder + "/" + SafeName(type) + "/" + SafeName(name) + ManifestExtension;


    // =========================================================
    // Maya scene (sent by Maya in SESSION): restore its last export
    // =========================================================

    public static string Scene { get; private set; } = "";
    public static string PendingRestore { get; private set; }   // manifest to restore once the meshes are in
    public static float SceneTime { get; private set; }

    // saved: Maya saved the scene (Save As): same objects, only the path changed.
    public static void SetScene(string scene, bool saved)
    {
        scene = Normalize(scene);
        if (string.Equals(scene, Scene, StringComparison.OrdinalIgnoreCase)) return;
        Scene = scene;
        if (saved) return;
        SceneTime = Time.unscaledTime;
        s_renames.Clear();   // another scene: its renames come back with its export
        string root = ProjectFolder();
        PendingRestore = root != null && scene.Length > 0 && FindByScene(FindExports(root), scene, out Saved previous) ? previous.file : null;
    }

    public static void ClearPendingRestore() => PendingRestore = null;

    public static bool SameScene(string a, string b) =>
        !string.IsNullOrEmpty(a) && string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    // The newest export made from this scene.
    public static bool FindByScene(List<Saved> exports, string scene, out Saved found)
    {
        foreach (Saved saved in exports)   // newest first
            if (SameScene(saved.scene, scene)) { found = saved; return true; }
        found = default;
        return false;
    }

    private static readonly Dictionary<string, (DateTime time, string type, string scene)> s_infoCache =
        new Dictionary<string, (DateTime, string, string)>(StringComparer.OrdinalIgnoreCase);

    // Assets/Designer/Json/<type>/*.mpx.json (and old MayaPreview/Exports), newest first.
    public static List<Saved> FindExports(string root)
    {
        var result = new List<Saved>();
        if (string.IsNullOrEmpty(root)) return result;
        foreach (string folder in new[] { Normalize(root) + "/" + JsonFolder, Normalize(root) + "/" + ManifestFolder })
        {
            try
            {
                if (!Directory.Exists(folder)) continue;
                foreach (string file in Directory.GetFiles(folder, "*" + ManifestExtension, SearchOption.AllDirectories))
                {
                    string name = Path.GetFileName(file);
                    var saved = new Saved
                    {
                        file = file.Replace('\\', '/'),
                        name = name.Substring(0, name.Length - ManifestExtension.Length),
                        type = "",
                        scene = "",
                        time = File.GetLastWriteTime(file)
                    };
                    // The panel scans every 2 s: read each manifest again only when it changed.
                    if (!s_infoCache.TryGetValue(saved.file, out (DateTime time, string type, string scene) info) || info.time != saved.time)
                    {
                        CS_MayaPreviewExportManifest manifest = ReadManifest(saved.file);
                        info = (saved.time, manifest?.type ?? "", manifest?.scene ?? "");
                        s_infoCache[saved.file] = info;
                    }
                    saved.type = info.type;
                    saved.scene = info.scene;
                    result.Add(saved);
                }
            }
            catch (Exception exception) { Debug.LogWarning("Maya Preview Export : " + exception.Message); }
        }
        result.Sort((a, b) => b.time.CompareTo(a.time));
        return result;
    }

    public static CS_MayaPreviewExportManifest ReadManifest(string file)
    {
        try { return JsonUtility.FromJson<CS_MayaPreviewExportManifest>(File.ReadAllText(file)); }
        catch (Exception) { return null; }
    }

    public static string SafeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) name = "Export";
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Trim().Replace(' ', '_');
    }

    // "Skin" -> "MT_Skin", "mt_Skin" -> "MT_Skin", "MT_Skin" stays.
    public static string MaterialAssetName(string name)
    {
        name = SafeName((name ?? "").Replace(" (Instance)", ""));
        if (name.StartsWith(MaterialPrefix, StringComparison.OrdinalIgnoreCase)) return MaterialPrefix + name.Substring(MaterialPrefix.Length);
        return MaterialPrefix + name;
    }


    // =========================================================
    // Maya objects
    // =========================================================

    public static Transform ModelRoot()
    {
        var root = GameObject.Find(ModelRootName);
        return root != null ? root.transform : null;
    }

    public static bool IsLive(GameObject o) => o != null && o.name.StartsWith(LivePrefix);

    // "MayaLive_|Chibi_GRP|Chibi_Head|Chibi_HeadShape" -> "|Chibi_GRP|Chibi_Head|Chibi_HeadShape"
    public static string ShapePath(GameObject o) => IsLive(o) ? o.name.Substring(LivePrefix.Length) : "";

    // Shape path -> transform path ("|Chibi_GRP|Chibi_Head")
    public static string TransformPath(string shapePath)
    {
        int bar = shapePath.LastIndexOf('|');
        return bar > 0 ? shapePath.Substring(0, bar) : shapePath;
    }

    public static string LastSegment(string path)
    {
        int bar = path.LastIndexOf('|');
        return bar >= 0 ? path.Substring(bar + 1) : path;
    }

    public static List<GameObject> LiveObjects()
    {
        var list = new List<GameObject>();
        Transform root = ModelRoot();
        if (root == null) return list;
        foreach (Transform child in root)
            if (IsLive(child.gameObject) && !CS_MayaPreviewSelection.IsDeleted(child.gameObject)) list.Add(child.gameObject);
        return list;
    }

    public static List<GameObject> LiveObjectsIn(string groupPath)
    {
        var list = new List<GameObject>();
        foreach (GameObject o in LiveObjects())
        {
            string path = TransformPath(ShapePath(o));
            if (path == groupPath || path.StartsWith(groupPath + "|")) list.Add(o);
        }
        return list;
    }

    public static string ScenePath(Transform t)
    {
        var parts = new List<string>();
        for (; t != null; t = t.parent) parts.Insert(0, t.name);
        return string.Join("/", parts);
    }


    // =========================================================
    // Export
    // =========================================================

    private class Writer
    {
        public string root;
        public string textureFolder;   // "Texture/<type>"; null = do not copy textures
        public CS_MayaPreviewExportType type;
        public readonly List<CS_MayaPreviewExportNode> nodes = new List<CS_MayaPreviewExportNode>();
        public readonly List<CS_MayaPreviewFbxNode> fbx = new List<CS_MayaPreviewFbxNode>();
        public readonly List<CS_MayaPreviewExportMaterial> materials = new List<CS_MayaPreviewExportMaterial>();
        public readonly List<Color> materialColors = new List<Color>();
        public readonly Dictionary<Material, int> materialIndex = new Dictionary<Material, int>();
        public readonly HashSet<string> materialAssets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> renamed = new List<string>();
        public readonly Dictionary<string, string> copiedTextures = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> usedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> warnings = new List<string>();
        // Skeleton joints already written (Maya DAG path -> node index / global bind matrix):
        // meshes sharing a skeleton (body, hair, clothes) share the joints.
        public readonly Dictionary<string, int> joints = new Dictionary<string, int>();
        public readonly Dictionary<string, Matrix4x4> jointGlobals = new Dictionary<string, Matrix4x4>();
        public int meshCount;
        public readonly Dictionary<string, string> claimed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // copy -> its original, of the other exports
    }

    // root: <project>/Assets/Designer. Files go to the folders of the type (see the file header).
    public static string Export(IList<Item> items, string name, string root, CS_MayaPreviewExportType type)
    {
        if (items == null || items.Count == 0) return "書き出すものがありません。Hierarchy からオブジェクトをドラッグしてください。";
        if (string.IsNullOrWhiteSpace(root)) return "Unity プロジェクトが見つかりません（MayaPreviewProject.txt）。プロジェクトから exe をビルドしてください。";
        if (type == null) return "種類（キャラクター、背景など）を選んでください。";
        name = SafeName(name);
        root = Normalize(root);
        var w = new Writer { root = root, textureFolder = type.materials ? TextureFolder + "/" + type.id : null };
        string fbxFile = FbxFile(type, name);
        w.type = type;
        int variations = 0;
        // The materials as they are: a colour variation shown in the preview is taken off while exporting.
        CS_MayaPreviewMaterialLibrary library = CS_MayaPreviewMaterialLibrary.Current;
        library?.SuspendVariations();
        try
        {
            if (type.materials) ReadClaimedTextures(w, ManifestPath(root, type.id, name));
            var entries = new List<CS_MayaPreviewExportEntry>();
            foreach (Item item in items)
            {
                if (item.mayaGroup != null)
                {
                    AddMayaGroup(w, item.mayaGroup);
                    entries.Add(new CS_MayaPreviewExportEntry { label = item.label, mayaGroup = item.mayaGroup });
                }
                else if (item.target != null && IsLive(item.target))
                {
                    AddMesh(w, item.target, -1, NameOf(TransformPath(ShapePath(item.target))), true);
                    entries.Add(new CS_MayaPreviewExportEntry { label = item.label, mayaMesh = ShapePath(item.target) });
                }
                else if (item.target != null)
                {
                    AddScene(w, item.target.transform, -1, true);
                    entries.Add(new CS_MayaPreviewExportEntry { label = item.label, scenePath = ScenePath(item.target.transform) });
                }
            }
            if (w.meshCount == 0)
                return "書き出せるメッシュがありません。" + (w.warnings.Count > 0 ? "\n" + string.Join("\n", w.warnings) : "");

            var materialNames = new List<string>();
            foreach (CS_MayaPreviewExportMaterial material in w.materials) materialNames.Add(material.asset);
            CS_MayaPreviewFbx.Write(root + "/" + fbxFile, w.fbx, materialNames, w.materialColors, "MS2027 Maya Preview");
            if (type.materials) variations = AddVariations(w);   // after the FBX: not materials of the FBX

            var manifest = new CS_MayaPreviewExportManifest
            {
                version = DirectionsVersion,
                rig = w.joints.Count > 0,
                name = name,
                type = type.id,
                scene = Scene,
                exportedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                fbx = fbxFile,
                materialFolder = type.materials ? MaterialFolder + "/" + type.id : "",
                prefab = type.prefab ? PrefabFolder + "/" + type.id + "/" + PrefabName(type, name) + ".prefab" : "",
                buildMaterials = type.materials,
                nodes = w.nodes.ToArray(),
                materials = w.materials.ToArray(),
                entries = entries.ToArray(),
                renames = RenameList()
            };
            string manifestPath = ManifestPath(root, type.id, name);
            Directory.CreateDirectory(Path.GetDirectoryName(manifestPath));
            File.WriteAllText(manifestPath, JsonUtility.ToJson(manifest, true), new UTF8Encoding(false));
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            return "書き出しに失敗しました: " + exception.Message;
        }
        finally { library?.ResumeVariations(); }

        string message = "書き出しました（" + type.label + " / " + name + "）: メッシュ " + w.meshCount +
                         (type.materials ? "、マテリアル " + w.materials.Count + (variations > 0 ? "（うちカラバリ " + variations + "）" : "") +
                                           "、テクスチャ " + w.copiedTextures.Count : "") +
                         "\n" + fbxFile;
        if (type.materials && w.renamed.Count > 0) message += "\n名前をルールに合わせました: " + string.Join(", ", w.renamed);
        if (type.materials || type.prefab)
            message += "\nUnity エディタに戻ると " + (type.materials ? MaterialFolder + "/" + type.id : "") +
                       (type.prefab ? (type.materials ? " と " : "") + PrefabFolder + "/" + type.id + "/" + PrefabName(type, name) + ".prefab" : "") +
                       " ができます。";
        if (string.IsNullOrEmpty(Scene)) message += "\nMaya のシーンが未保存なので、mb とは紐付いていません。";
        if (w.warnings.Count > 0) message += "\n" + string.Join("\n", w.warnings);
        Debug.Log("Maya Preview Export : " + message);
        return message;
    }

    private static int AddNode(Writer w, string name, int parent, Vector3 position, Quaternion rotation, Vector3 scale)
    {
        w.nodes.Add(new CS_MayaPreviewExportNode
        {
            name = name, parent = parent, position = position, rotation = rotation, scale = scale,
            mesh = "", materials = new int[0], mayaPath = ""
        });
        w.fbx.Add(new CS_MayaPreviewFbxNode { name = name, parent = parent, position = position, rotation = rotation, scale = scale });
        return w.nodes.Count - 1;
    }

    // Maya group: the group and every Maya mesh below it, with the Maya hierarchy as empty objects.
    private static void AddMayaGroup(Writer w, string groupPath)
    {
        List<GameObject> members = LiveObjectsIn(groupPath);
        var parents = new HashSet<string>();
        foreach (GameObject o in members)
        {
            string path = TransformPath(ShapePath(o));
            for (int bar = path.LastIndexOf('|'); bar > 0; bar = path.LastIndexOf('|', bar - 1))
                parents.Add(path.Substring(0, bar));
        }
        var groups = new Dictionary<string, int>();
        groups[groupPath] = AddNode(w, NameOf(groupPath), -1, Vector3.zero, Quaternion.identity, Vector3.one);

        int Group(string path)
        {
            if (groups.TryGetValue(path, out int index)) return index;
            int bar = path.LastIndexOf('|');
            int parent = bar > 0 && path.Length > groupPath.Length ? Group(path.Substring(0, bar)) : groups[groupPath];
            index = AddNode(w, NameOf(path), parent, Vector3.zero, Quaternion.identity, Vector3.one);
            groups[path] = index;
            return index;
        }

        members.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        foreach (GameObject o in members)
        {
            string path = TransformPath(ShapePath(o));
            int bar = path.LastIndexOf('|');
            // A transform that is also the parent of other members gets its own group.
            int parent = parents.Contains(path) ? Group(path)
                : path == groupPath ? groups[groupPath]
                : Group(path.Substring(0, bar));
            AddMesh(w, o, parent, NameOf(path), true);
        }
    }

    private static void AddMesh(Writer w, GameObject o, int parent, string name, bool live)
    {
        Transform t = o.transform;
        Vector3 position = live ? Turned(t.localPosition * MayaUnitsToMetres) : t.localPosition;
        Quaternion rotation = live ? Turned(t.localRotation) : t.localRotation;
        int index = AddNode(w, name, parent, position, rotation, t.localScale);
        w.nodes[index].mayaPath = live ? ShapePath(o) : "";
        WriteRenderer(w, index, o);
        WriteOutline(w, index, o);
        if (live) WriteMaskLayers(w, index, o);
    }

    // Scene object: the object (with its world transform) and the children that render something.
    private static void AddScene(Writer w, Transform t, int parent, bool top)
    {
        if (CS_MayaPreviewInternal.Is(t)) return;
        if (!HasRenderer(t) && !top) return;
        int index = top
            ? AddNode(w, t.name, parent, t.position, t.rotation, t.lossyScale)
            : AddNode(w, t.name, parent, t.localPosition, t.localRotation, t.localScale);
        WriteRenderer(w, index, t.gameObject);
        WriteOutline(w, index, t.gameObject);
        foreach (Transform child in t) AddScene(w, child, index, false);
    }

    private static bool HasRenderer(Transform t)
    {
        foreach (Renderer r in t.GetComponentsInChildren<Renderer>())
            if (CS_MayaPreviewSelection.Selectable(r)) return true;
        return false;
    }

    private static void WriteRenderer(Writer w, int index, GameObject o)
    {
        Renderer renderer = o.GetComponent<Renderer>();
        if (renderer == null || !CS_MayaPreviewSelection.Selectable(renderer)) return;
        WriteMesh(w, index, renderer, true);
    }

    // An outline made in the preview: a child "<name>_Outline" with the outline's mesh (smoothed
    // normals, transparent parts left out) and its SHG_Outline material per part.
    private static void WriteOutline(Writer w, int index, GameObject o)
    {
        CS_MayaPreviewOutline outline = CS_MayaPreviewOutline.Of(o);
        if (outline == null || outline.OutlineRenderer == null || !outline.OutlineRenderer.enabled) return;
        if (string.IsNullOrEmpty(w.nodes[index].mesh)) return;   // the object itself was not written
        Transform t = outline.transform;
        bool live = IsLive(o);
        int child = AddNode(w, w.nodes[index].name + CS_MayaPreviewOutline.Suffix, index,
                            live ? Turned(t.localPosition * MayaUnitsToMetres) : t.localPosition,
                            live ? Turned(t.localRotation) : t.localRotation, t.localScale);
        if (live && WriteSkinnedOutline(w, child, o, outline)) return;
        if (live && WriteBlendOutline(w, child, o, outline)) return;
        WriteMesh(w, child, outline.OutlineRenderer, false);
    }

    // Mask layers (CS_MayaPreviewMaskLayers): a child "<name>_Mask<n>" per layer number with the parts of the
    // mesh that have layer n, each with that layer's material. The layers' base maps are cut to their colour of
    // the mask and drawn over the mesh, whose material is written whole (Uncut), so in the game they look like
    // in the preview and the mesh's material alone has no hole.
    // A skinned Maya mesh: the bind pose, skinned to the same joints with the same weights (same vertices).
    private static void WriteMaskLayers(Writer w, int index, GameObject o)
    {
        var library = CS_MayaPreviewMaterialLibrary.Current;
        if (library == null || string.IsNullOrEmpty(w.nodes[index].mesh)) return;
        if (!o.TryGetComponent(out MeshRenderer renderer) || !o.TryGetComponent(out MeshFilter filter)) return;
        Material[] shared = renderer.sharedMaterials;
        var layers = new List<Material>[shared.Length];
        int depth = 0;
        for (int i = 0; i < shared.Length; i++)
        {
            layers[i] = new List<Material>();
            library.AddLayerMaterials(shared[i], layers[i]);
            depth = Mathf.Max(depth, layers[i].Count);
        }
        if (depth == 0) return;

        // The same shape the mesh itself was written from (WriteMesh), with its blend shapes
        CS_MayaPreviewSkin mayaSkin = o.GetComponent<CS_MayaPreviewSkin>();
        bool bind = mayaSkin != null && mayaSkin.VertexCount > 0;
        Mesh baseMesh = bind ? null : CS_MayaPreviewBlendShapes.BaseMeshOf(o, filter.sharedMesh);
        bool temporary = bind || baseMesh != null;
        Mesh shape = bind ? mayaSkin.BindMesh() : baseMesh != null ? baseMesh : filter.sharedMesh;
        float[] blendWeights = CS_MayaPreviewBlendShapes.WeightsPercentOf(o);
        try
        {
            if (shape == null || !shape.isReadable) return;
            int parts = Mathf.Min(shape.subMeshCount, shared.Length);
            var used = new List<int>();
            var materials = new List<Material>();
            for (int n = 0; n < depth; n++)
                if (PartsWithLayer(layers, parts, n, used, materials)) WriteMaskLayer(w, index, n + 1, shape, used, materials, blendWeights);
        }
        finally { if (temporary && shape != null) UnityEngine.Object.Destroy(shape); }
    }

    // The parts that have layer n (index from 0) and its material there. false = none (no layer n, or hidden).
    private static bool PartsWithLayer(List<Material>[] layers, int parts, int n, List<int> used, List<Material> materials)
    {
        used.Clear();
        materials.Clear();
        for (int i = 0; i < parts; i++)
        {
            if (n >= layers[i].Count || layers[i][n] == null) continue;
            used.Add(i);
            materials.Add(layers[i][n]);
        }
        return used.Count > 0;
    }

    // One layer number: a copy of the shape with only the parts in used.
    private static void WriteMaskLayer(Writer w, int index, int number, Mesh shape, List<int> used, List<Material> materials, float[] blendWeights)
    {
        Mesh part = UnityEngine.Object.Instantiate(shape);
        try
        {
            part.subMeshCount = used.Count;
            for (int j = 0; j < used.Count; j++) part.SetIndices(shape.GetIndices(used[j]), shape.GetTopology(used[j]), j, false);
            int child = AddNode(w, w.nodes[index].name + "_Mask" + number, index, Vector3.zero, Quaternion.identity, Vector3.one);
            CS_MayaPreviewExportNode node = w.nodes[child];
            CS_MayaPreviewFbxMesh data = CS_MayaPreviewFbxMesh.From(part, MayaToNode, node.name);
            data.SetBlendWeights(blendWeights);     // the mask follows the face's expressions
            var indices = new int[materials.Count];
            for (int j = 0; j < indices.Length; j++) indices[j] = AddMaterial(w, materials[j]);
            data.materials = indices;
            w.fbx[child].mesh = data;
            CS_MayaPreviewFbxSkin skin = w.fbx[index].skin;
            if (skin != null && data.vertices.Length == shape.vertexCount)
                w.fbx[child].skin = new CS_MayaPreviewFbxSkin { boneNodes = skin.boneNodes, bones = skin.bones, weights = skin.weights };
            node.mesh = node.name;
            node.materials = indices;
            w.meshCount++;
        }
        finally { UnityEngine.Object.Destroy(part); }
    }

    // The outline of a skinned Maya mesh: made again from the bind pose and skinned to the mesh's joints,
    // each outline vertex with the weights of the vertex it was copied from, so it follows the animation
    // (as a static mesh it stayed in the pose of the export). false = the mesh is not skinned / cannot.
    private static bool WriteSkinnedOutline(Writer w, int index, GameObject o, CS_MayaPreviewOutline outline)
    {
        int meshIndex = w.nodes[index].parent;
        CS_MayaPreviewFbxSkin meshSkin = meshIndex >= 0 ? w.fbx[meshIndex].skin : null;
        CS_MayaPreviewSkin mayaSkin = o.GetComponent<CS_MayaPreviewSkin>();
        if (meshSkin == null || mayaSkin == null || mayaSkin.VertexCount == 0) return false;
        Mesh bind = mayaSkin.BindMesh();
        if (bind == null) return false;
        Mesh hull = null;
        try
        {
            hull = outline.HullOf(bind, out int[] from);
            if (hull == null || from == null || from.Length != hull.vertexCount) return false;
            mayaSkin.Influences(out int[] bones, out float[] weights);
            var hullBones = new int[from.Length * 4];
            var hullWeights = new float[from.Length * 4];
            for (int v = 0; v < from.Length; v++)
                for (int k = 0; k < 4; k++)
                {
                    hullBones[v * 4 + k] = bones[from[v] * 4 + k];
                    hullWeights[v * 4 + k] = weights[from[v] * 4 + k];
                }

            // The bind mesh has the blend shapes (the face rig): the outline gets them with the mesh's weights now.
            WriteHull(w, index, hull, outline, CS_MayaPreviewBlendShapes.WeightsPercentOf(o));
            w.fbx[index].skin = new CS_MayaPreviewFbxSkin { boneNodes = meshSkin.boneNodes, bones = hullBones, weights = hullWeights };
            return true;
        }
        finally
        {
            UnityEngine.Object.Destroy(bind);
            if (hull != null) UnityEngine.Object.Destroy(hull);
        }
    }

    // The outline of a Maya mesh with blend shapes and no skin: made again from the shape at weight 0 with the
    // blend shapes on it, and the weights now. The live mesh is blended on the CPU, so its outline only has the
    // expression of the moment (written as it was, it stayed in that expression in the game).
    // false = the mesh has no blend shapes (or is skinned: WriteSkinnedOutline).
    private static bool WriteBlendOutline(Writer w, int index, GameObject o, CS_MayaPreviewOutline outline)
    {
        if (!o.TryGetComponent(out MeshFilter filter)) return false;
        Mesh shape = CS_MayaPreviewBlendShapes.BaseMeshOf(o, filter.sharedMesh);
        if (shape == null) return false;
        Mesh hull = null;
        try
        {
            hull = outline.HullOf(shape, out _);
            if (hull == null) return false;
            WriteHull(w, index, hull, outline, CS_MayaPreviewBlendShapes.WeightsPercentOf(o));
            return true;
        }
        finally
        {
            UnityEngine.Object.Destroy(shape);
            if (hull != null) UnityEngine.Object.Destroy(hull);
        }
    }

    // An outline hull (live mesh units) as the mesh of node index: the outline's material per part, and the
    // blend shape weights (null = 0).
    private static void WriteHull(Writer w, int index, Mesh hull, CS_MayaPreviewOutline outline, float[] blendWeights)
    {
        CS_MayaPreviewExportNode node = w.nodes[index];
        CS_MayaPreviewFbxMesh data = CS_MayaPreviewFbxMesh.From(hull, MayaToNode, node.name);
        data.SetBlendWeights(blendWeights);
        Material[] shared = outline.OutlineRenderer.sharedMaterials;
        var indices = new int[Mathf.Max(1, hull.subMeshCount)];
        for (int i = 0; i < indices.Length; i++)
            indices[i] = AddMaterial(w, shared.Length > 0 ? shared[Mathf.Min(i, shared.Length - 1)] : null);
        data.materials = indices;
        w.fbx[index].mesh = data;
        node.mesh = node.name;
        node.materials = indices;
        w.meshCount++;
    }

    private static void WriteMesh(Writer w, int index, Renderer renderer, bool warnSkinned)
    {
        GameObject o = renderer.gameObject;
        CS_MayaPreviewExportNode node = w.nodes[index];
        Mesh mesh = null;
        Mesh baked = null;
        // A Maya mesh, or the outline under it: centimetres -> metres.
        bool mayaUnits = IsLive(o) || (o.transform.parent != null && IsLive(o.transform.parent.gameObject)
                                       && o.GetComponent<CS_MayaPreviewOutline>() != null);
        Matrix4x4 toNode = mayaUnits ? MayaToNode : Matrix4x4.identity;
        CS_MayaPreviewSkin mayaSkin = warnSkinned && IsLive(o) ? o.GetComponent<CS_MayaPreviewSkin>() : null;
        if (mayaSkin != null && mayaSkin.VertexCount == 0) mayaSkin = null;
        if (renderer is SkinnedMeshRenderer skinned)
        {
            baked = new Mesh { name = skinned.sharedMesh != null ? skinned.sharedMesh.name : o.name };
            try
            {
                skinned.BakeMesh(baked, true);
                Transform t = skinned.transform;
                Matrix4x4 unscaled = Matrix4x4.TRS(t.position, t.rotation, Vector3.one);
                Matrix4x4 scaled = t.localToWorldMatrix;
                Bounds target = skinned.bounds;
                Matrix4x4 toWorld = Fit(baked, unscaled, target) <= Fit(baked, scaled, target) ? unscaled : scaled;
                toNode = t.worldToLocalMatrix * toWorld;
                mesh = baked;
                if (warnSkinned) w.warnings.Add("スキンメッシュは動かない形で書き出しました: " + o.name);
            }
            catch (Exception exception) { w.warnings.Add("形を固定できませんでした " + o.name + ": " + exception.Message); }
        }
        else if (mayaSkin != null)
        {
            // Skinned Maya mesh: the bind pose (the joints are written in the bind pose too).
            baked = mayaSkin.BindMesh();
            mesh = baked;
        }
        else
        {
            var filter = o.GetComponent<MeshFilter>();
            mesh = filter != null ? filter.sharedMesh : null;
            // A Maya mesh with blend shapes (no skin): the shape at weight 0, with the blend shapes.
            if (IsLive(o)) baked = CS_MayaPreviewBlendShapes.BaseMeshOf(o, mesh);
            if (baked != null) mesh = baked;
        }

        try
        {
            if (mesh == null) return;
            if (!mesh.isReadable) { w.warnings.Add("メッシュを読めません（モデルの Read/Write を有効に）: " + o.name); return; }
            CS_MayaPreviewFbxMesh data = CS_MayaPreviewFbxMesh.From(mesh, toNode, node.name);
            if (IsLive(o)) data.SetBlendWeights(CS_MayaPreviewBlendShapes.WeightsPercentOf(o));
            Material[] shared = renderer.sharedMaterials;
            var indices = new int[Mathf.Max(1, mesh.subMeshCount)];
            for (int i = 0; i < indices.Length; i++)
                indices[i] = AddMaterial(w, shared.Length > 0 ? shared[Mathf.Min(i, shared.Length - 1)] : null);
            data.materials = indices;
            w.fbx[index].mesh = data;
            node.mesh = node.name;
            node.materials = indices;
            w.meshCount++;
            if (mayaSkin != null && data.vertices.Length == mayaSkin.VertexCount) AddSkeleton(w, index, mayaSkin, toNode);
        }
        finally { if (baked != null) UnityEngine.Object.Destroy(baked); }
    }

    // Skinned Maya mesh: its joints as skeleton nodes (bind pose) next to the mesh, and the weights.
    // toNode: live mesh units -> node units (centimetres -> metres). Joint matrices only get their
    // translation converted (S * B * S^-1), so the joints themselves keep scale 1.
    private static void AddSkeleton(Writer w, int meshIndex, CS_MayaPreviewSkin skin, Matrix4x4 toNode)
    {
        CS_MayaPreviewExportNode meshNode = w.nodes[meshIndex];
        int meshParent = meshNode.parent;
        Matrix4x4 parentGlobal = GlobalOf(w, meshParent);
        Matrix4x4 meshGlobal = parentGlobal * Matrix4x4.TRS(meshNode.position, meshNode.rotation, meshNode.scale);
        Matrix4x4 fromNode = toNode.inverse;
        string[] joints = skin.Joints;
        var boneNodes = new int[joints.Length];
        for (int j = 0; j < joints.Length; j++) boneNodes[j] = -1;

        int Joint(int j)
        {
            if (boneNodes[j] >= 0) return boneNodes[j];
            string path = joints[j];
            if (w.joints.TryGetValue(path, out int existing)) return boneNodes[j] = existing;
            int parentJoint = skin.Parents[j];
            int parentNode = parentJoint >= 0 && parentJoint != j ? Joint(parentJoint) : meshParent;
            Matrix4x4 parentMatrix = parentJoint >= 0 && parentJoint != j ? w.jointGlobals[joints[parentJoint]] : parentGlobal;
            Matrix4x4 global = meshGlobal * toNode * skin.BindWorldUnity(j) * fromNode;
            Matrix4x4 local = parentMatrix.inverse * global;
            int bar = path.LastIndexOf('|');
            string name = bar >= 0 ? path.Substring(bar + 1) : path;
            int index = AddNode(w, name, parentNode, local.GetPosition(), local.rotation, local.lossyScale);
            w.fbx[index].joint = true;
            w.joints[path] = index;
            w.jointGlobals[path] = global;
            return boneNodes[j] = index;
        }

        for (int j = 0; j < joints.Length; j++) Joint(j);
        skin.Influences(out int[] bones, out float[] weights);
        w.fbx[meshIndex].skin = new CS_MayaPreviewFbxSkin { boneNodes = boneNodes, bones = bones, weights = weights };
    }

    private static Matrix4x4 GlobalOf(Writer w, int index)
    {
        Matrix4x4 result = Matrix4x4.identity;
        for (int i = index; i >= 0 && i < w.fbx.Count; i = w.fbx[i].parent)
        {
            CS_MayaPreviewFbxNode n = w.fbx[i];
            result = Matrix4x4.TRS(n.position, n.rotation, n.scale) * result;
            if (n.parent >= i) break;
        }
        return result;
    }

    private static float Fit(Mesh mesh, Matrix4x4 matrix, Bounds target)
    {
        Bounds local = mesh.bounds;
        Vector3 c = matrix.MultiplyPoint3x4(local.center);
        Vector3 e = matrix.MultiplyVector(local.extents);
        return (c - target.center).magnitude + Mathf.Abs(e.magnitude - target.extents.magnitude);
    }

    private static string UniqueFile(Writer w, string sub, string baseName, string extension, string source)
    {
        string file = sub + "/" + baseName + extension;
        for (int i = 2; w.usedFiles.Contains(file) || TakenByOtherExport(w, file, source); i++)
            file = sub + "/" + baseName + "_" + i + extension;
        w.usedFiles.Add(file);
        return file;
    }

    private static void ReadClaimedTextures(Writer w, string thisManifest)
    {
        foreach (Saved saved in FindExports(w.root))
        {
            if (string.Equals(Normalize(saved.file), Normalize(thisManifest), StringComparison.OrdinalIgnoreCase)) continue;
            CS_MayaPreviewExportMaterial[] materials = ReadManifest(saved.file)?.materials;
            if (materials == null) continue;
            foreach (CS_MayaPreviewExportMaterial material in materials)
            {
                if (material?.textures == null) continue;
                foreach (CS_MayaPreviewExportTexture texture in material.textures)
                    if (!string.IsNullOrEmpty(texture.file)) w.claimed[texture.file] = Normalize(texture.source);
            }
        }
    }

    // Another export's copy with the same name but another picture must not be overwritten.
    private static bool TakenByOtherExport(Writer w, string file, string source)
    {
        if (!w.claimed.TryGetValue(file, out string owner)) return false;
        if (string.Equals(owner, Normalize(source), StringComparison.OrdinalIgnoreCase)) return false;
        string target = w.root + "/" + file;
        return File.Exists(target) && (!File.Exists(source) || !SameBytes(source, target));
    }

    private static bool SameBytes(string a, string b)
    {
        if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
        byte[] x = File.ReadAllBytes(a), y = File.ReadAllBytes(b);
        for (int i = 0; i < x.Length; i++)
            if (x[i] != y[i]) return false;
        return true;
    }

    private static int AddMaterial(Writer w, Material material)
    {
        if (material == null) return -1;
        if (w.materialIndex.TryGetValue(material, out int index)) return index;

        var library = CS_MayaPreviewMaterialLibrary.Current;
        string mayaName = null;
        bool maya = library != null && library.Owns(material, out mayaName);
        Shader shader = material.shader;
        var data = new CS_MayaPreviewExportMaterial
        {
            name = maya ? mayaName : material.name.Replace(" (Instance)", ""),
            shader = shader.name,
            maya = maya,
            mayaSettings = maya ? library.Snapshot(mayaName) : "",
            renderQueue = material.renderQueue,
            keywords = material.shaderKeywords
        };

        // Asset name: always "MT_...", unique in this export.
        string asset = MaterialAssetName(data.name.Replace(CS_MayaPreviewMaterialLibrary.LayerMark, "_Mask"), w.type);
        string unique = asset;
        for (int n = 2; !w.materialAssets.Add(unique); n++) unique = asset + "_" + n;
        data.asset = unique;
        if (unique != data.name) w.renamed.Add(data.name + " -> " + unique);

        var floats = new List<CS_MayaPreviewExportFloat>();
        var ints = new List<CS_MayaPreviewExportFloat>();
        var colors = new List<CS_MayaPreviewExportColor>();
        var vectors = new List<CS_MayaPreviewExportVector>();
        var textures = new List<CS_MayaPreviewExportTexture>();
        int count = shader.GetPropertyCount();
        for (int p = 0; p < count; p++)
        {
            string prop = shader.GetPropertyName(p);
            switch (shader.GetPropertyType(p))
            {
                case ShaderPropertyType.Float:
                case ShaderPropertyType.Range:
                    float number = material.GetFloat(prop);
                    if (maya && prop == "_NoseSize") number *= MayaUnitsToMetres;   // a length of the mesh
                    floats.Add(new CS_MayaPreviewExportFloat { prop = prop, value = number });
                    break;
                case ShaderPropertyType.Int:
                    ints.Add(new CS_MayaPreviewExportFloat { prop = prop, value = material.GetInteger(prop) });
                    break;
                case ShaderPropertyType.Color:
                    colors.Add(new CS_MayaPreviewExportColor { prop = prop, value = material.GetColor(prop) });
                    break;
                case ShaderPropertyType.Vector:
                    Vector4 vector = material.GetVector(prop);
                    if (maya && IsMeshDirection(prop)) vector = TurnedDirection(vector);    // in the mesh's space
                    if (maya && prop == CS_MayaPreviewMeshData.ChinProp) vector = NodePoint(vector);    // a point of the mesh
                    vectors.Add(new CS_MayaPreviewExportVector { prop = prop, value = vector });
                    break;
                case ShaderPropertyType.Texture:
                    CS_MayaPreviewExportTexture entry = AddTexture(w, material, p, maya ? mayaName : null);
                    if (entry != null) textures.Add(entry);
                    break;
            }
        }
        if (maya && library.IsWrittenWhole(material)) Uncut(data, floats);
        data.floats = floats.ToArray();
        data.ints = ints.ToArray();
        data.colors = colors.ToArray();
        data.vectors = vectors.ToArray();
        data.textures = textures.ToArray();
        data.outlineWidth = CS_MayaPreviewOutline.WorldWidthOf(material);
        w.materials.Add(data);
        w.materialColors.Add(material.HasProperty("_BaseColor") ? material.GetColor("_BaseColor")
            : material.HasProperty("_Color") ? material.GetColor("_Color") : Color.white);
        index = w.materials.Count - 1;
        w.materialIndex[material] = index;
        return index;
    }

    // A material with mask layers is written whole, not cut by its mask (AddTexture writes its whole picture):
    // the layers ("<name>_Mask<n>", cut to their colour) draw over it. Used on another mesh without the layers,
    // it has no hole. Its picture has no see-through texel (IsWrittenWhole), so it is not cut at all: its queue
    // comes before the layers' (cut), so they are drawn last where both draw (the same depth: the later one stays).
    private static void Uncut(CS_MayaPreviewExportMaterial data, List<CS_MayaPreviewExportFloat> floats)
    {
        string prop = CS_MayaPreviewMaterialLibrary.CutEnableProperty;
        foreach (CS_MayaPreviewExportFloat number in floats)
            if (number.prop == prop) number.value = 0f;
        string keyword = CS_MayaPreviewMaterialLibrary.CutKeywordName;
        if (data.keywords != null) data.keywords = Array.FindAll(data.keywords, k => k != keyword);
        data.renderQueue = (int)RenderQueue.Geometry;
    }

    // Colour variations (CS_MayaPreviewMaterialLibrary.Variation) of the Maya materials written so far: one more
    // material "<asset>_<Name>" each, a copy of the material with its base map recoloured (and the base colour
    // baked into it, so the base colour is white). Nothing in the FBX uses them; in Unity they are swapped in.
    // Returns how many were added.
    private static int AddVariations(Writer w)
    {
        var library = CS_MayaPreviewMaterialLibrary.Current;
        if (library == null) return 0;
        var written = new List<KeyValuePair<Material, int>>(w.materialIndex);
        written.Sort((a, b) => a.Value.CompareTo(b.Value));
        int added = 0;
        foreach (KeyValuePair<Material, int> pair in written)
        {
            CS_MayaPreviewExportMaterial source = w.materials[pair.Value];
            if (!source.maya) continue;
            foreach (string variation in library.VariationNames(pair.Key))
            {
                Texture2D baked = library.BakeVariation(pair.Key, variation, out string baseProp, out string tintProp, out Color tint,
                    out string fileName, out string problem);
                if (baked == null)
                {
                    w.warnings.Add("カラバリ " + source.name + " / " + variation + " は書き出せませんでした" + (problem != null ? ": " + problem : ""));
                    continue;
                }
                try
                {
                    w.materials.Add(VariantOf(w, source, pair.Key, variation, baked, baseProp, tintProp, tint, fileName));
                    w.materialColors.Add(Color.white);
                    added++;
                }
                finally { UnityEngine.Object.Destroy(baked); }
            }
        }
        return added;
    }

    private static CS_MayaPreviewExportMaterial VariantOf(Writer w, CS_MayaPreviewExportMaterial source, Material material, string variation,
        Texture2D baked, string baseProp, string tintProp, Color tint, string fileName)
    {
        var data = JsonUtility.FromJson<CS_MayaPreviewExportMaterial>(JsonUtility.ToJson(source));
        string asset = source.asset + "_" + UpperCamel(variation);
        string unique = asset;
        for (int n = 2; !w.materialAssets.Add(unique); n++) unique = asset + "_" + n;
        data.asset = unique;
        data.name = source.name + " / " + variation;
        data.maya = false;            // Load() restores it with its material (the material's settings hold the variations)
        data.mayaSettings = "";
        data.variantOf = source.name;
        data.outlineWidth = 0f;

        if (tintProp != null && data.colors != null)
            foreach (CS_MayaPreviewExportColor c in data.colors)
                if (c.prop == tintProp) c.value = new Color(1f, 1f, 1f, tint.a);

        // Recoloured base map: the pixels are written (the source name only keeps the file the same on every export).
        var entry = new CS_MayaPreviewExportTexture
        {
            prop = baseProp, textureName = SafeName(fileName), normal = false, linear = false,
            scale = material.GetTextureScale(baseProp), offset = material.GetTextureOffset(baseProp),
            masked = true, source = "ColorVariations/" + SafeName(fileName) + ".png"
        };
        entry.file = CopyTexture(w, entry.source, baked);
        var textures = new List<CS_MayaPreviewExportTexture>();
        if (data.textures != null)
            foreach (CS_MayaPreviewExportTexture t in data.textures)
                if (t.prop != baseProp) textures.Add(t);
        textures.Add(entry);
        data.textures = textures.ToArray();
        return data;
    }

    // Texture files go to <root>/Texture/<type>; the manifest keeps that relative path, so the materials
    // do not depend on where the picture was picked from.
    //   - already in that root (an earlier copy): referenced as it is
    //   - the file is there: copied
    //   - the file is gone but its pixels are loaded: written as png
    //   - no file (textures of scene materials): found by name in the editor
    // One 2D texture of a material: copied next to the export (null = none / part of the shader).
    // mayaName: the preview's name of a Maya material (null = a scene material).
    private static CS_MayaPreviewExportTexture AddTexture(Writer w, Material material, int p, string mayaName)
    {
        Shader shader = material.shader;
        string prop = shader.GetPropertyName(p);
        if (shader.GetPropertyTextureDimension(p) != TextureDimension.Tex2D) return null;
        if ((shader.GetPropertyFlags(p) & ShaderPropertyFlags.NonModifiableTextureData) != 0) return null;    // part of the shader
        Texture texture = material.GetTexture(prop);
        if (texture == null) return null;
        var library = CS_MayaPreviewMaterialLibrary.Current;
        bool maya = mayaName != null && library != null;
        Texture2D masked = null;
        string maskedName = null;
        bool cut = maya && library.MaskedTexture(material, prop, out masked, out maskedName);
        if (maya && !cut)
        {
            // A material with mask layers that is cut in the preview only: its whole picture is written (see Uncut).
            // No picture behind the cut (white): no texture.
            texture = library.UnmaskedTexture(material, prop);
            if (texture == null) return null;
        }
        bool normal = maya ? library.IsNormalProp(mayaName, prop) : (shader.GetPropertyFlags(p) & ShaderPropertyFlags.Normal) != 0;
        bool linear = maya ? library.IsLinearProp(mayaName, prop) : normal;
        var entry = new CS_MayaPreviewExportTexture
        {
            prop = prop, textureName = texture.name, normal = normal, linear = linear,
            scale = material.GetTextureScale(prop), offset = material.GetTextureOffset(prop),
            source = prop == CS_MayaPreviewClothSeams.MapProp ? CS_MayaPreviewClothSeams.FileOf(material)
                   : maya ? library.SourcePath(mayaName, prop) : CS_MayaPreviewOutline.TexturePathOf(material, prop) ?? TextureFileOf(texture), file = ""
        };
        if (cut)
        {
            // Cut to its colour of the mask: the pixels are written (the source name only keeps the file the same on every export).
            entry.masked = true;
            entry.textureName = maskedName;
            entry.source = "MaskLayers/" + maskedName + ".png";
            texture = masked;
        }
        entry.file = CopyTexture(w, entry.source, texture);
        return entry;
    }

    private static string CopyTexture(Writer w, string source, Texture texture)
    {
        try
        {
            if (w.textureFolder == null || string.IsNullOrEmpty(source)) return "";
            source = Normalize(source);
            if (w.copiedTextures.TryGetValue(source, out string done)) return done;

            bool exists = File.Exists(source);
            string rootPrefix = w.root.TrimEnd('/') + "/";
            string file;
            if (exists && source.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            {
                file = source.Substring(rootPrefix.Length);
                w.usedFiles.Add(file);
            }
            else
            {
                var loaded = texture as Texture2D;
                if (!exists && (loaded == null || !loaded.isReadable))
                {
                    w.warnings.Add("テクスチャのファイルが見つかりません: " + source);
                    return "";
                }
                string extension = exists ? Path.GetExtension(source).ToLowerInvariant() : ".png";
                file = UniqueFile(w, w.textureFolder, SafeName(Path.GetFileNameWithoutExtension(source)), extension, source);
                string target = w.root + "/" + file;
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                if (!exists) File.WriteAllBytes(target, loaded.EncodeToPNG());
                else if (!SameFile(source, target)) File.Copy(source, target, true);
            }
            w.copiedTextures[source] = file;
            return file;
        }
        catch (Exception exception) { w.warnings.Add("テクスチャ " + (texture != null ? texture.name : source) + ": " + exception.Message); }
        return "";
    }

    // Unchanged copies are skipped (no reimport in Unity).
    private static bool SameFile(string source, string target)
    {
        if (!File.Exists(target)) return false;
        if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) return true;
        var a = new FileInfo(source);
        var b = new FileInfo(target);
        return a.Length == b.Length && a.LastWriteTimeUtc == b.LastWriteTimeUtc;
    }


    // =========================================================
    // Load (continue shader work from an export)
    // =========================================================

    // file: a .mpx.json manifest (an old export folder also works).
    public static string Load(string file, List<Item> items)
    {
        string path = Directory.Exists(file) ? Path.Combine(file, "export.mpx.json") : file;
        CS_MayaPreviewExportManifest manifest;
        try { manifest = JsonUtility.FromJson<CS_MayaPreviewExportManifest>(File.ReadAllText(path)); }
        catch (Exception exception) { return "読み込めませんでした " + path + "\n" + exception.Message; }
        if (manifest == null) return "読み込めませんでした " + path;

        int restoredMaterials = 0, movedObjects = 0;
        s_renames.Clear();
        if (manifest.renames != null)
            foreach (CS_MayaPreviewExportRename rename in manifest.renames)
                if (rename != null) Rename(rename.path, rename.name);
        var library = CS_MayaPreviewMaterialLibrary.Current;
        string exportRoot = RootOfManifest(path);
        if (library != null && manifest.materials != null)
        {
            foreach (CS_MayaPreviewExportMaterial material in manifest.materials)
            {
                if (material == null || !material.maya || string.IsNullOrEmpty(material.name)) continue;
                if (CS_MayaPreviewMaterialLibrary.IsLayerKey(material.name)) continue;   // restored with its material
                CS_MayaPreviewUndo.RecordMayaMaterial(library, material.name, "Load export", false);
                library.Restore(material.name, WithExportedTextures(material, exportRoot));
                CS_MayaPreviewUndo.Close();
                restoredMaterials++;
            }
        }

        Transform root = ModelRoot();
        if (root != null && manifest.nodes != null)
        {
            foreach (CS_MayaPreviewExportNode node in manifest.nodes)
            {
                if (node == null || string.IsNullOrEmpty(node.mayaPath)) continue;
                Transform live = root.Find(LivePrefix + node.mayaPath);
                if (live == null) continue;
                Vector3 position = manifest.version >= MetresVersion ? node.position / MayaUnitsToMetres : node.position;
                Quaternion rotation = node.rotation;
                if (manifest.version >= TurnedVersion) { position = Turned(position); rotation = Turned(rotation); }
                live.localPosition = position;
                live.localRotation = rotation;
                live.localScale = node.scale;
                movedObjects++;
            }
        }

        if (items != null && manifest.entries != null)
        {
            items.Clear();
            foreach (CS_MayaPreviewExportEntry entry in manifest.entries)
            {
                if (entry == null) continue;
                if (!string.IsNullOrEmpty(entry.mayaGroup))
                    items.Add(new Item { label = entry.label, mayaGroup = entry.mayaGroup, kind = CS_MayaPreviewKind.MayaGroup });
                else if (!string.IsNullOrEmpty(entry.mayaMesh) && root != null)
                {
                    Transform live = root.Find(LivePrefix + entry.mayaMesh);
                    if (live != null && !CS_MayaPreviewSelection.IsDeleted(live.gameObject)) items.Add(new Item { label = entry.label, target = live.gameObject, kind = CS_MayaPreviewKind.MayaMesh });
                }
                else if (!string.IsNullOrEmpty(entry.scenePath))
                {
                    GameObject found = GameObject.Find(entry.scenePath);
                    if (found != null) items.Add(new Item { label = entry.label, target = found, kind = CS_MayaPreviewIcons.KindOf(found.transform) });
                }
            }
        }
        return "マテリアル " + restoredMaterials + "、位置 " + movedObjects + " を戻しました";
    }

    // Assets/Designer/Json/<type>/<name>.mpx.json -> Assets/Designer (wherever this PC has the project).
    private static string RootOfManifest(string manifestPath)
    {
        string folder = Normalize(Path.GetDirectoryName(manifestPath));
        int json = folder.LastIndexOf("/" + JsonFolder + "/", StringComparison.OrdinalIgnoreCase);
        return json > 0 ? folder.Substring(0, json) : ProjectFolder();
    }

    // Another PC, or the original picture was moved: the copy in the project is used instead.
    private static string WithExportedTextures(CS_MayaPreviewExportMaterial material, string root)
    {
        if (material.textures == null || string.IsNullOrEmpty(root)) return material.mayaSettings;
        var copies = new Dictionary<string, string>();
        foreach (CS_MayaPreviewExportTexture texture in material.textures)
        {
            if (string.IsNullOrEmpty(texture.file)) continue;
            if (texture.prop == CS_MayaPreviewClothSeams.MapProp) continue;     // measured again, not a picture someone picked
            if (texture.masked) continue;                                       // cut again from the picture and the mask
            if (!string.IsNullOrEmpty(texture.source) && File.Exists(texture.source)) continue;
            string copy = Normalize(root) + "/" + texture.file;
            if (File.Exists(copy)) copies[texture.prop] = copy;
        }
        return copies.Count > 0 ? CS_MayaPreviewMaterialLibrary.Relocate(material.mayaSettings, copies) : material.mayaSettings;
    }


    // =========================================================
    // Texture files picked for scene materials
    // =========================================================

    private static readonly Dictionary<Texture, string> s_textureFiles = new Dictionary<Texture, string>();

    public static void RememberTextureFile(Texture texture, string file)
    {
        if (texture != null) s_textureFiles[texture] = Normalize(file);
    }

    public static string TextureFileOf(Texture texture) =>
        texture != null && s_textureFiles.TryGetValue(texture, out string file) ? file : "";

    // Maps read as numbers: no sRGB curve, no block compression.
    public static bool IsDataMap(string prop) =>
        prop == CS_MayaPreviewClothSeams.MapProp ||
        prop == "_FaceSDFMap" || prop == "_HairHeightMap" || prop == "_HairHighlightJitterMap" || prop == "_EyeHighlightMask" ||
        prop == "_HairHMMap" ||
        prop == "_ClothThreadMap" || prop == "_ClothFuzzMap" || prop == "_ClothStitchMask";
}
