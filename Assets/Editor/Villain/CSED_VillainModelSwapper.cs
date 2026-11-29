using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/*
 * 悪人(通常)の見た目を、デザイナーのモデル(Chara_VillanTest)とモーション(Anm_Villan_*)に差し替えるエディタ拡張
 * Tools/Villain/本番モデルに差し替える から実行する(何度実行しても同じ結果になる)
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・やること
 *   1. マテリアルの生成(Assets/Programmer/Material/Villain)
 *      デザイナーのキャラ用マテリアル(MT_Character_MLamClothes)を複製し、服とドームのテクスチャを設定する
 *      FBXのマテリアル名(M_villain_texture_costume / M_villain_texture_dome)へ差し替える(リマップ)
 *      作り直さない(Inspectorで変えた値は、実行し直しても戻さない)
 *   2. Animator Controller(VillainTempAnimator)のモーションを差し替える(作り直さない)
 *      パラメータとStateの構成は変えない(CS_VillainAnimatorParamsの約束事のまま)
 *        Locomotion : Idle(0,0) / Walk(前・左右) / Walkを逆再生(後ろ)
 *        Charge・Attack : Attack(再生位置はCS_VillainVisualがAttackTimeで決める)
 *        Hit : Damage / Death : Dying
 *      犯罪のState(Crime_*)は仮のモーションのまま(専用のモーションが無い。骨が違うので、今は動かない)
 *   3. Villain.prefabのModelをChara_VillanTestに差し替え、CS_VillainVisualのAnimatorを設定する
 *      Villain_Soloは Villain.prefab のVariantなので、一緒に変わる。VillainBossは変えない
 * ・Anm_Villan_FightingIdleは、今のControllerに使う場所が無いので組み込まない
 * ・攻撃の溜め・攻撃判定の時間(windupTime・strikeTime)は変えない
 *   (モーションが変わったので、動きを見て必要ならCS_VillainVisualで調整する)
 */
// ========================================

public static class CSED_VillainModelSwapper
{
    private const string _modelPath = "Assets/Designer/Mesh/Character/Chara_VillanTest.fbx";
    private const string _motionFolder = "Assets/Designer/Motion/Villan/";
    private const string _costumeTexturePath = "Assets/Designer/Texture/Character/Villan/villain_texture_costume_4096.png";
    private const string _domeTexturePath = "Assets/Designer/Texture/Character/Villan/villain_texture_dome_2048.png";

    private const string _sourceMaterialPath = "Assets/Designer/Material/Character/MT_Character_MLamClothes.mat";
    private const string _materialFolder = "Assets/Programmer/Material/Villain";
    private const string _costumeMaterialName = "M_villain_texture_costume";   // FBXの中のマテリアル名と同じにする
    private const string _domeMaterialName = "M_villain_texture_dome";

    private const string _controllerPath = "Assets/Programmer/PlaceholderAsset/Generated/Villain/VillainTempAnimator.controller";
    private const string _prefabPath = "Assets/Programmer/Prefab/Entity/Villain/Villain.prefab";
    private const string _modelName = "Model";

    private const string _baseMapProperty = "_BaseMap";

    [MenuItem("Tools/Villain/本番モデルに差し替える")]
    public static void Swap()
    {
        EnsureFolder(_materialFolder);

        Material costume = EnsureMaterial(_costumeMaterialName, _costumeTexturePath);
        Material dome = EnsureMaterial(_domeMaterialName, _domeTexturePath);
        if (costume == null || dome == null) return;

        if (!RemapMaterials(costume, dome)) return;
        if (!UpdateController()) return;
        if (!ReplaceModel()) return;

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("悪人のモデルとモーションを差し替えました(Villain.prefab / Villain_Solo.prefab)");
    }

    // ---- マテリアル ----

    private static Material EnsureMaterial(string materialName, string texturePath)
    {
        string path = _materialFolder + "/" + materialName + ".mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null) return material;   // あるなら作り直さない

        if (!AssetDatabase.CopyAsset(_sourceMaterialPath, path))
        {
            Debug.LogError("マテリアルを複製できませんでした: " + _sourceMaterialPath);
            return null;
        }

        material = AssetDatabase.LoadAssetAtPath<Material>(path);
        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
        if (material == null || texture == null)
        {
            Debug.LogError("マテリアルかテクスチャが見つかりません: " + path + " / " + texturePath);
            return null;
        }

        material.SetTexture(_baseMapProperty, texture);
        EditorUtility.SetDirty(material);
        return material;
    }

    private static bool RemapMaterials(Material costume, Material dome)
    {
        ModelImporter importer = AssetImporter.GetAtPath(_modelPath) as ModelImporter;
        if (importer == null)
        {
            Debug.LogError("モデルが見つかりません: " + _modelPath);
            return false;
        }

        importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), _costumeMaterialName), costume);
        importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), _domeMaterialName), dome);
        importer.SaveAndReimport();
        return true;
    }

    // ---- Animator Controller ----

    private static bool UpdateController()
    {
        AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(_controllerPath);
        if (controller == null)
        {
            Debug.LogError("Animator Controllerが見つかりません: " + _controllerPath);
            return false;
        }

        AnimationClip idle = LoadClip("Idle");
        AnimationClip walk = LoadClip("Walk");
        AnimationClip attack = LoadClip("Attack");
        AnimationClip damage = LoadClip("Damage");
        AnimationClip dying = LoadClip("Dying");
        if (idle == null || walk == null || attack == null || damage == null || dying == null) return false;

        AnimatorStateMachine machine = controller.layers[0].stateMachine;

        AnimatorState locomotion = FindState(machine, "Locomotion");
        if (locomotion != null && locomotion.motion is BlendTree tree)
        {
            tree.children = new[]
            {
                CreateChild(idle, new Vector2(0f, 0f), 1f),
                CreateChild(walk, new Vector2(0f, 1f), 1f),
                CreateChild(walk, new Vector2(0f, -1f), -1f),   // 後ろは歩きを逆再生する
                CreateChild(walk, new Vector2(-1f, 0f), 1f),
                CreateChild(walk, new Vector2(1f, 0f), 1f),
            };
            EditorUtility.SetDirty(tree);
        }

        SetMotion(machine, "Charge", attack);
        SetMotion(machine, "Attack", attack);
        SetMotion(machine, "Hit", damage);
        SetMotion(machine, "Death", dying);

        EditorUtility.SetDirty(controller);
        return true;
    }

    private static ChildMotion CreateChild(AnimationClip clip, Vector2 position, float timeScale)
    {
        return new ChildMotion
        {
            motion = clip,
            position = position,
            threshold = 0f,
            timeScale = timeScale,
            directBlendParameter = "",
        };
    }

    private static void SetMotion(AnimatorStateMachine machine, string stateName, Motion motion)
    {
        AnimatorState state = FindState(machine, stateName);
        if (state == null)
        {
            Debug.LogWarning("Stateが見つかりません(飛ばします): " + stateName);
            return;
        }
        state.motion = motion;
    }

    private static AnimatorState FindState(AnimatorStateMachine machine, string stateName)
    {
        foreach (ChildAnimatorState child in machine.states)
        {
            if (child.state.name == stateName) return child.state;
        }
        return null;
    }

    private static AnimationClip LoadClip(string motionName)
    {
        string path = _motionFolder + "Anm_Villan_" + motionName + ".fbx";
        foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
        {
            if (asset is AnimationClip clip && !clip.name.StartsWith("__preview__")) return clip;
        }

        Debug.LogError("モーションが見つかりません: " + path);
        return null;
    }

    // ---- Prefab ----

    private static bool ReplaceModel()
    {
        GameObject modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(_modelPath);
        AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(_controllerPath);
        if (modelAsset == null || controller == null)
        {
            Debug.LogError("モデルかControllerが見つかりません");
            return false;
        }

        GameObject root = PrefabUtility.LoadPrefabContents(_prefabPath);
        try
        {
            Transform old = root.transform.Find(_modelName);
            if (old != null) Object.DestroyImmediate(old.gameObject);

            GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(modelAsset, root.transform);
            model.name = _modelName;
            model.transform.localPosition = new Vector3(0f, -1f, 0f);   // カプセル(高さ2)の足元に合わせる
            model.transform.localRotation = Quaternion.identity;

            Animator animator = model.GetComponent<Animator>();
            if (animator == null) animator = model.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;

            CS_VillainVisual visual = root.GetComponent<CS_VillainVisual>();
            if (visual != null)
            {
                SerializedObject serialized = new SerializedObject(visual);
                serialized.FindProperty("_animator").objectReferenceValue = animator;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }

            PrefabUtility.SaveAsPrefabAsset(root, _prefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
        return true;
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
    }
}
