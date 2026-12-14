#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 街の地区(Field_Common の Area01〜03)を、地区ごとのシーン(CityArea01 など)に分ける。1回だけ使う道具。
///
/// ・地区のシーンには、地区のプレハブをそのまま置く(Field_Common で付けていた上書き・コンポーネントも写す)
/// ・Field_Common の地区があった場所には、置く場所(CS_CityAreaSlot)を置く。Play時に地区のシーンを読み込んで子に付ける
/// ・地区のシーンを Build Settings に足す
/// ・メニュー「Tools/建物/地区をシーンに分ける」
/// </summary>
public static class CSED_CityAreaSplitter
{
    private const string _fieldCommonPath = "Assets/Programmer/Prefab/Field/FieldElement/Field_Common.prefab";
    public const string sceneFolder = "Assets/Programmer/Scene/InGame/CityArea";
    public const string scenePrefix = "City";

    [MenuItem("Tools/建物/地区をシーンに分ける")]
    private static void Split()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;

        GameObject contents = PrefabUtility.LoadPrefabContents(_fieldCommonPath);
        var scenePaths = new List<string>();
        try
        {
            var areas = new List<GameObject>();
            foreach (CS_BuildingPartsRoot root in contents.GetComponentsInChildren<CS_BuildingPartsRoot>(true))
            {
                if (PrefabUtility.IsAnyPrefabInstanceRoot(root.gameObject)) areas.Add(root.gameObject);
            }
            if (areas.Count == 0)
            {
                Debug.LogWarning("[CityAreaSplitter] Field_Common に地区(CS_BuildingPartsRoot)がありません。もう分けてあります。");
                return;
            }

            Directory.CreateDirectory(sceneFolder);
            foreach (GameObject area in areas)
            {
                if (!CanMove(area)) return;
            }
            foreach (GameObject area in areas)
            {
                scenePaths.Add(MoveToScene(area));
            }
            PrefabUtility.SaveAsPrefabAsset(contents, _fieldCommonPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }

        AddToBuildSettings(scenePaths);
        AssetDatabase.SaveAssets();
        Debug.Log($"[CityAreaSplitter] 地区を {scenePaths.Count} 個のシーンに分けました: {string.Join("、", scenePaths)}");
    }

    /// <summary>
    /// 写せない上書き(消したコンポーネント・足した/消したオブジェクト)があれば false。
    /// </summary>
    private static bool CanMove(GameObject area)
    {
        int removedComponents = PrefabUtility.GetRemovedComponents(area).Count;
        int addedObjects = PrefabUtility.GetAddedGameObjects(area).Count;
        int removedObjects = PrefabUtility.GetRemovedGameObjects(area).Count;
        if (removedComponents + addedObjects + removedObjects == 0) return true;

        Debug.LogError($"[CityAreaSplitter] {area.name} に、写せない上書きがあります(消したコンポーネント {removedComponents}、足したオブジェクト {addedObjects}、消したオブジェクト {removedObjects})。何も変えていません。");
        return false;
    }

    /// <summary>
    /// 地区を新しいシーンに置き直し、元の場所を置く場所(CS_CityAreaSlot)に替える。シーンのパスを返す。
    /// </summary>
    private static string MoveToScene(GameObject area)
    {
        string areaName = area.name;
        string sceneName = scenePrefix + areaName;
        string scenePath = $"{sceneFolder}/{sceneName}.unity";
        GameObject source = PrefabUtility.GetCorrespondingObjectFromSource(area);

        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        var copy = (GameObject)PrefabUtility.InstantiatePrefab(source, scene);
        PrefabUtility.SetPropertyModifications(copy, PrefabUtility.GetPropertyModifications(area));
        CopyAddedComponents(area, copy);

        // 置く場所の子になるので、地区の一番上は原点に置く(置く場所が元の位置を持つ)
        copy.name = areaName;
        copy.transform.localPosition = Vector3.zero;
        copy.transform.localRotation = Quaternion.identity;
        copy.transform.localScale = Vector3.one;

        EditorSceneManager.SaveScene(scene, scenePath);
        EditorSceneManager.CloseScene(scene, true);

        var slotObject = new GameObject(areaName);
        Transform slotTransform = slotObject.transform;
        slotTransform.SetParent(area.transform.parent, false);
        slotTransform.SetSiblingIndex(area.transform.GetSiblingIndex());
        slotTransform.localPosition = area.transform.localPosition;
        slotTransform.localRotation = area.transform.localRotation;
        slotTransform.localScale = area.transform.localScale;
        slotObject.layer = area.layer;

        var slot = new SerializedObject(slotObject.AddComponent<CS_CityAreaSlot>());
        slot.FindProperty("_sceneName").stringValue = sceneName;
        slot.FindProperty("_areaName").stringValue = Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(source));
        slot.ApplyModifiedPropertiesWithoutUndo();

        Object.DestroyImmediate(area);
        return scenePath;
    }

    /// <summary>
    /// 元の地区で足していたコンポーネントを、新しい地区の同じ場所に足して、値を写す。
    /// </summary>
    private static void CopyAddedComponents(GameObject from, GameObject to)
    {
        foreach (var added in PrefabUtility.GetAddedComponents(from))
        {
            Component original = added.instanceComponent;
            string path = GetRelativePath(from.transform, original.transform);
            Transform target = path.Length == 0 ? to.transform : to.transform.Find(path);
            if (target == null)
            {
                Debug.LogError($"[CityAreaSplitter] {from.name}/{path} が見つからないので、{original.GetType().Name} を写せませんでした。");
                continue;
            }
            Component component = target.gameObject.AddComponent(original.GetType());
            EditorUtility.CopySerialized(original, component);
        }
    }

    private static string GetRelativePath(Transform top, Transform target)
    {
        string path = "";
        for (Transform current = target; current != null && current != top; current = current.parent)
        {
            path = path.Length == 0 ? current.name : current.name + "/" + path;
        }
        return path;
    }

    private static void AddToBuildSettings(List<string> scenePaths)
    {
        var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        foreach (string path in scenePaths)
        {
            if (scenes.Exists(scene => scene.path == path)) continue;
            scenes.Add(new EditorBuildSettingsScene(path, true));
        }
        EditorBuildSettings.scenes = scenes.ToArray();
    }
}
#endif
