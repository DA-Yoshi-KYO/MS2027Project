using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/*
+=====================================
 File   : CSE_MayaPreviewHumanoidFix
 Summary: Humanoid rigs of the Maya preview exports (Assets/Designer/Mesh/...): Unity's automatic
          bone mapping sometimes puts hair / skirt / cloth joints into humanoid slots (Giro: Jaw ->
          Jnt_C_Hair2), which makes the mouth animation move the hair. After such a model is
          imported as Humanoid, those slots are emptied and the model is imported again:
            - any slot mapped to a joint whose name says hair / skirt / cloth / ribbon / tail /
              acc / weapon / cape / breast / bust
            - Jaw: only kept on a joint whose name says jaw / chin
            - LeftEye / RightEye: only kept on a joint whose name says eye
          Mappings set by hand in "Configure..." that pass these rules are left as they are.
          - The T-pose kept with the avatar (humanDescription.skeleton) is made again from the model
            when the joints of the model have moved (a re-export with other joint axes: Unity says
            "Avatar Rig Configuration mis-match" and the animation comes out broken). Only then:
            a pose set by hand (Enforce T-Pose) on the same joints is kept.
            Animations that copy this avatar (Copy From Other Avatar) take the new one.
          - Tools > Maya Preview > Refresh Humanoid Avatars runs it on every Humanoid model under
            Assets/Designer without re-importing (also -executeMethod CSE_MayaPreviewHumanoidFix.FixAll).
 History: 2026/11/27 New
          2026/11/29 T-pose made again from the model after a re-export; copies of the avatar follow
=====================================+
*/
public class CSE_MayaPreviewHumanoidFix : AssetPostprocessor
{
    private const string Root = "Assets/Designer/";
    private const float MovedJoint = 0.001f;   // metres: a joint further than this from its T-pose has moved

    private static readonly string[] NotBody =
        { "hair", "skirt", "cloth", "ribbon", "tail", "acc", "weapon", "cape", "breast", "bust" };

    private static readonly HashSet<string> Pending = new HashSet<string>();

    private void OnPostprocessModel(GameObject model)
    {
        if (!assetPath.StartsWith(Root, StringComparison.OrdinalIgnoreCase)) return;
        var importer = assetImporter as ModelImporter;
        if (importer == null || importer.animationType != ModelImporterAnimationType.Human) return;
        // The automatic mapping is stored in the importer once this import finishes: fix it right after.
        string path = assetPath;
        if (Pending.Add(path)) EditorApplication.delayCall += () => Fix(path);
    }

    [MenuItem("Tools/Maya Preview/Refresh Humanoid Avatars")]
    public static void FixAll()
    {
        foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { Root.TrimEnd('/') }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (AssetImporter.GetAtPath(path) is ModelImporter importer && importer.animationType == ModelImporterAnimationType.Human
                && importer.avatarSetup == ModelImporterAvatarSetup.CreateFromThisModel)
                Fix(path);
        }
    }

    public static void Fix(string path)
    {
        Pending.Remove(path);
        var importer = AssetImporter.GetAtPath(path) as ModelImporter;
        if (importer == null || importer.animationType != ModelImporterAnimationType.Human) return;
        HumanDescription description = importer.humanDescription;
        if (description.human == null || description.human.Length == 0) return;

        var kept = new List<HumanBone>();
        var removed = new List<string>();
        foreach (HumanBone bone in description.human)
        {
            if (Wrong(bone)) removed.Add(bone.humanName + " (" + bone.boneName + ")");
            else kept.Add(bone);
        }
        bool posed = importer.avatarSetup == ModelImporterAvatarSetup.CreateFromThisModel && MatchModel(path, ref description);
        if (removed.Count == 0 && !posed) return;

        if (removed.Count > 0) description.human = kept.ToArray();
        importer.humanDescription = description;
        importer.SaveAndReimport();
        if (removed.Count > 0)
            Debug.Log("Maya Preview Import : Humanoid の割り当てを外しました " + path + "\n  " + string.Join("\n  ", removed));
        if (posed)
        {
            List<string> copies = UpdateCopies(path);
            Debug.Log("Maya Preview Import : Humanoid の T ポーズをモデルに合わせました " + path +
                      (copies.Count > 0 ? "\n  この Avatar をコピーしているアニメーションも更新: " + string.Join(", ", copies) : ""));
        }
    }

    private static bool Wrong(HumanBone bone)
    {
        string joint = (bone.boneName ?? "").ToLowerInvariant();
        foreach (string word in NotBody)
            if (joint.Contains(word)) return true;
        if (bone.humanName == "Jaw") return !(joint.Contains("jaw") || joint.Contains("chin"));
        if (bone.humanName == "LeftEye" || bone.humanName == "RightEye") return !joint.Contains("eye");
        return false;
    }

    // description.skeleton (the T-pose the avatar is made from) taken again from the model, when a joint
    // of the model is no longer where the T-pose has it. true = changed.
    private static bool MatchModel(string path, ref HumanDescription description)
    {
        SkeletonBone[] skeleton = description.skeleton;
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (skeleton == null || skeleton.Length == 0 || model == null) return false;
        var byName = new Dictionary<string, Transform>();
        foreach (Transform t in model.GetComponentsInChildren<Transform>(true))
            if (!byName.ContainsKey(t.name)) byName[t.name] = t;

        // The first entry is the model root ("GrpMesh(Clone)").
        Transform Of(int i) => byName.TryGetValue(skeleton[i].name ?? "", out Transform t) ? t : i == 0 ? model.transform : null;

        bool moved = false;
        for (int i = 0; i < skeleton.Length && !moved; i++)
        {
            Transform t = Of(i);
            moved = t != null && Vector3.Distance(skeleton[i].position, t.localPosition) > MovedJoint;
        }
        if (!moved) return false;

        for (int i = 0; i < skeleton.Length; i++)
        {
            Transform t = Of(i);
            if (t == null) continue;
            SkeletonBone bone = skeleton[i];
            bone.position = t.localPosition;
            bone.rotation = t.localRotation;
            bone.scale = t.localScale;
            skeleton[i] = bone;
        }
        description.skeleton = skeleton;
        return true;
    }

    // Animations set to "Copy From Other Avatar" with this model's avatar keep their own copy of it:
    // given the avatar again, they copy the new T-pose. Returns their paths.
    private static List<string> UpdateCopies(string path)
    {
        var updated = new List<string>();
        var avatar = AssetDatabase.LoadAssetAtPath<Avatar>(path);
        if (avatar == null) return updated;
        foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { Root.TrimEnd('/') }))
        {
            string other = AssetDatabase.GUIDToAssetPath(guid);
            if (other == path || !(AssetImporter.GetAtPath(other) is ModelImporter clip)) continue;
            if (clip.animationType != ModelImporterAnimationType.Human || clip.avatarSetup != ModelImporterAvatarSetup.CopyFromOther
                || clip.sourceAvatar != avatar) continue;
            clip.sourceAvatar = avatar;
            clip.SaveAndReimport();
            updated.Add(other);
        }
        return updated;
    }
}
