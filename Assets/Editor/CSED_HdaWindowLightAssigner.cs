#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// 地区Prefabの壁の窓の一部を、仮の光る窓マテリアルに差し替えるツール。
/// 本番の窓の光(テクスチャにエミッシブを付ける方式)ができるまでの仮のもの。
/// 仮素材は Assets/Programmer/PlaceholderAsset/Field に作る。
///
/// 使い方:
///   ・Tools/HDA/窓の仮の光を割り当てる … 仮素材が無ければ作り、約35%の窓を3種類に振り分ける
///   ・Tools/HDA/窓の仮の光を元に戻す … 差し替えを取り消して、FBXのマテリアルに戻す
///   ベイクし直した地区Prefabには、もう一度割り当てる。
/// </summary>
public static class CSED_HdaWindowLightAssigner
{
    private const string assignMenuPath = "Tools/HDA/窓の仮の光を割り当てる";
    private const string revertMenuPath = "Tools/HDA/窓の仮の光を元に戻す";

    // 仮素材の置き場所
    private const string textureFolder = "Assets/Programmer/PlaceholderAsset/Field/Texture";
    private const string materialFolder = "Assets/Programmer/PlaceholderAsset/Field/Material";
    private const string texturePath = textureFolder + "/T_Bld_Window_01_Emissive.png";
    private const int textureSize = 256;

    // 差し替える元のマテリアル(壁のFBXに入っている窓)
    private const string windowMaterialName = "M_Bld_Window_01";

    // 光らせる窓の割合と、振り分けの乱数の種(同じ種なら何回実行しても同じ配置になる)
    private const float litRate = 0.35f;
    private const int randomSeed = 11;

    // 光る窓の種類(マテリアル名、光の色と強さ、選ばれる割合)
    private static readonly (string name, Color color, float weight)[] lightTypes =
    {
        ("MT_Bld_Window_LitWarm", new Color(1.0f, 0.60f, 0.26f) * 1.6f, 0.4f),
        ("MT_Bld_Window_LitDim", new Color(1.0f, 0.72f, 0.45f) * 0.7f, 0.4f),
        ("MT_Bld_Window_LitCool", new Color(0.55f, 0.75f, 1.0f) * 1.0f, 0.2f),
    };

    [MenuItem(assignMenuPath)]
    private static void AssignWindowLights()
    {
        Material[] materials = LoadOrCreateMaterials();
        List<string> prefabPaths = CSED_HdaTopOutputBaker.GetDistrictPrefabPaths();
        int litCount = EditPrefabs(prefabPaths, (root, index) => AssignToPrefab(root, materials, index));
        Debug.Log($"[HdaWindowLightAssigner] {prefabPaths.Count} 個の地区Prefabで、{litCount} 枚の窓に仮の光を割り当てました。");
    }

    [MenuItem(revertMenuPath)]
    private static void RevertWindowLights()
    {
        List<string> prefabPaths = CSED_HdaTopOutputBaker.GetDistrictPrefabPaths();
        int revertedCount = EditPrefabs(prefabPaths, (root, index) => RevertPrefab(root));
        Debug.Log($"[HdaWindowLightAssigner] {prefabPaths.Count} 個の地区Prefabで、{revertedCount} 枚の窓を元に戻しました。");
    }

    /// <summary>
    /// 地区Prefabを順に開いて編集し、保存する。編集した窓の合計を返す。
    /// 1個ごとの再インポートを避けるため、まとめて取り込む。
    /// </summary>
    private static int EditPrefabs(List<string> prefabPaths, System.Func<GameObject, int, int> edit)
    {
        int total = 0;
        try
        {
            AssetDatabase.StartAssetEditing();
            for (int i = 0; i < prefabPaths.Count; i++)
            {
                EditorUtility.DisplayProgressBar("窓の仮の光を編集中", prefabPaths[i], (float)i / prefabPaths.Count);
                GameObject root = PrefabUtility.LoadPrefabContents(prefabPaths[i]);
                try
                {
                    total += edit(root, i);
                    PrefabUtility.SaveAsPrefabAsset(root, prefabPaths[i]);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }
        }
        finally
        {
            AssetDatabase.StopAssetEditing();
            EditorUtility.ClearProgressBar();
        }
        return total;
    }

    /// <summary>
    /// Prefab内の窓を元に戻してから、一部を光る窓に差し替える。差し替えた数を返す。
    /// </summary>
    private static int AssignToPrefab(GameObject root, Material[] materials, int prefabIndex)
    {
        System.Random random = new System.Random(randomSeed + prefabIndex);
        int litCount = 0;
        foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            int slot = FindWindowSlot(renderer);
            if (slot < 0) continue;

            RevertSlot(renderer, slot);
            if (random.NextDouble() >= litRate) continue;

            Material[] sharedMaterials = renderer.sharedMaterials;
            sharedMaterials[slot] = PickMaterial(materials, (float)random.NextDouble());
            renderer.sharedMaterials = sharedMaterials;
            PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            litCount++;
        }
        return litCount;
    }

    /// <summary>
    /// Prefab内の差し替えた窓をすべて元に戻す。戻した数を返す。
    /// </summary>
    private static int RevertPrefab(GameObject root)
    {
        int revertedCount = 0;
        foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            int slot = FindWindowSlot(renderer);
            if (slot >= 0 && RevertSlot(renderer, slot)) revertedCount++;
        }
        return revertedCount;
    }

    /// <summary>
    /// FBXの状態で窓のマテリアルが入っている番号を返す。窓が無ければ -1。
    /// </summary>
    private static int FindWindowSlot(MeshRenderer renderer)
    {
        MeshRenderer source = PrefabUtility.GetCorrespondingObjectFromSource(renderer);
        if (source == null) return -1;

        Material[] sourceMaterials = source.sharedMaterials;
        for (int i = 0; i < sourceMaterials.Length; i++)
        {
            if (sourceMaterials[i] != null && sourceMaterials[i].name == windowMaterialName) return i;
        }
        return -1;
    }

    /// <summary>
    /// マテリアルの差し替えがあれば取り消す。取り消したら true。
    /// </summary>
    private static bool RevertSlot(MeshRenderer renderer, int slot)
    {
        SerializedObject serialized = new SerializedObject(renderer);
        SerializedProperty element = serialized.FindProperty($"m_Materials.Array.data[{slot}]");
        if (element == null || !element.prefabOverride) return false;

        PrefabUtility.RevertPropertyOverride(element, InteractionMode.AutomatedAction);
        return true;
    }

    /// <summary>
    /// 0〜1の値から、割合に応じて光る窓の種類を選ぶ。
    /// </summary>
    private static Material PickMaterial(Material[] materials, float value)
    {
        float sum = 0f;
        for (int i = 0; i < lightTypes.Length; i++)
        {
            sum += lightTypes[i].weight;
            if (value < sum) return materials[i];
        }
        return materials[materials.Length - 1];
    }

    /// <summary>
    /// 光る窓のマテリアルを読み込む。無いものは作る。
    /// </summary>
    private static Material[] LoadOrCreateMaterials()
    {
        Texture2D texture = LoadOrCreateTexture();
        Directory.CreateDirectory(materialFolder);
        AssetDatabase.Refresh();

        Material[] materials = new Material[lightTypes.Length];
        for (int i = 0; i < lightTypes.Length; i++)
        {
            string path = $"{materialFolder}/{lightTypes[i].name}.mat";
            materials[i] = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (materials[i] != null) continue;

            // 光だけを出すマテリアル(地の色は黒、模様はエミッシブのテクスチャ)
            materials[i] = new Material(Shader.Find("HDRP/Unlit"));
            materials[i].SetColor("_UnlitColor", Color.black);
            materials[i].SetColor("_EmissiveColor", lightTypes[i].color);
            materials[i].SetTexture("_EmissiveColorMap", texture);
            HDMaterial.ValidateMaterial(materials[i]);
            AssetDatabase.CreateAsset(materials[i], path);
        }
        AssetDatabase.SaveAssets();
        return materials;
    }

    /// <summary>
    /// 仮のエミッシブのテクスチャを読み込む。無ければ作る。
    /// 窓のUVは縦が 0.13〜0.87、横は 0.5 を境に左右2枚。上ほど明るく、途中に桟の影を入れる。
    /// </summary>
    private static Texture2D LoadOrCreateTexture()
    {
        Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
        if (existing != null) return existing;

        Texture2D texture = new Texture2D(textureSize, textureSize, TextureFormat.RGB24, false);
        for (int y = 0; y < textureSize; y++)
        {
            for (int x = 0; x < textureSize; x++)
            {
                float height = Mathf.InverseLerp(0.13f, 0.87f, (y + 0.5f) / textureSize);
                float brightness = Mathf.Lerp(0.55f, 1.0f, height);
                if (Mathf.Abs(height - 0.62f) < 0.012f) brightness *= 0.55f;
                if (x < textureSize / 2) brightness *= 0.88f;
                texture.SetPixel(x, y, new Color(brightness, brightness, brightness));
            }
        }

        Directory.CreateDirectory(textureFolder);
        File.WriteAllBytes(texturePath, texture.EncodeToPNG());
        Object.DestroyImmediate(texture);
        AssetDatabase.Refresh();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
    }
}
#endif
