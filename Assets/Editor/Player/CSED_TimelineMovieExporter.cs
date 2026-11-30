using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;
using UnityEngine.Timeline;
using Object = UnityEngine.Object;

/*
 * CreateOpeningシーンのTimeline(オープニング・必殺技)を、ゲームで流せるムービーのプレハブに書き出すエディタのツール
 * Tools/Player/タイムラインのムービーを書き出す(全部)。プレイヤー調整のウィンドウからも1つずつ書き出せる
 *
 * 制作者：　秋野翔太
 */

// ========================================
/*
 * メモ
 * ・ムービーはCreateOpeningシーン(_scenePath)で作る(デザイナーさんの作業場所)。シーンのPlayableDirectorごとに1つのムービーになる
 *   書き出し先: Assets/Programmer/Prefab/Cinematic/PF_<Timeline名>.prefab。一番上にPlayableDirectorとCS_TimelineMovieを付ける
 *   同じ場所に上書きするので、プレハブを参照している所(Player.prefab・キャラクターのデータ)は切れない。シーンを直したら書き出し直す
 * ・プレハブに入れる物
 *   Timelineのトラックで動かしている物(トラックの割り当て先)の、シーンの一番上の親ごと
 *   どのトラックにも割り当てられていない物(必殺技の部屋の壁のCubeなど)は、一番近いムービーに入れる(位置の近さで決める)
 *   シーンの共通の物(Field・空・ライトの設定など。_sharedRoots)は入れない(ゲームのシーンにも同じ物があるため)
 *   位置はシーンのまま(Fieldと同じ座標)。オープニングはゲームの街の中でそのまま撮る
 * ・入れた物は見た目だけにする(_keptTypes以外の部品を外す)。ゲームのスクリプト・ネットワーク・当たり判定・NavMeshなどは外す
 *   カメラは、トラックで動かしているカメラだけを残す(プレイヤーの子のカメラなどは外す)。AudioListenerは外す(ゲームのカメラと重なるため)
 * ・トラックの割り当ては、複製した物へ付け替える
 */
// ========================================

public static class CSED_TimelineMovieExporter
{
    private const string _scenePath = "Assets/Programmer/Scene/Opening/CreateOpening.unity";
    private const string _outputFolder = "Assets/Programmer/Prefab/Cinematic";

    // ムービーに入れないシーンの共通の物(ゲームのシーンにもある)
    private static readonly string[] _sharedRoots = { "Field", "EnvironmentVolume", "ProbeVolumePerSceneData", "StaticLightingSky", "Sky" };

    // 残す部品(見た目に使う物)
    private static readonly Type[] _keptTypes =
    {
        typeof(Transform), typeof(RectTransform), typeof(Animator),
        typeof(MeshFilter), typeof(MeshRenderer), typeof(SkinnedMeshRenderer), typeof(LineRenderer), typeof(TrailRenderer),
        typeof(ParticleSystem), typeof(ParticleSystemRenderer),
        typeof(Light), typeof(HDAdditionalLightData),
        typeof(Camera), typeof(HDAdditionalCameraData),
    };

    [MenuItem("Tools/Player/タイムラインのムービーを書き出す")]
    private static void ExportAllMenu()
    {
        List<GameObject> exported = ExportAll();
        Debug.Log($"[CSED_TimelineMovieExporter] {exported.Count}個のムービーを書き出しました: {string.Join(", ", exported.Select(p => p.name))}");
    }

    // CreateOpeningシーンの全部のTimelineを書き出す
    public static List<GameObject> ExportAll()
    {
        return WithScene(scene => FindDirectors(scene).Select(d => ExportDirector(scene, d)).Where(p => p != null).ToList()) ?? new List<GameObject>();
    }

    // 指定したTimelineを使っているシーンのムービーを書き出す(無ければnull)
    public static GameObject Export(TimelineAsset timeline)
    {
        if (timeline == null) return null;

        return WithScene(scene =>
        {
            PlayableDirector director = FindDirectors(scene).FirstOrDefault(d => d.playableAsset == timeline);
            if (director == null)
            {
                Debug.LogWarning($"[CSED_TimelineMovieExporter] {_scenePath} に {timeline.name} を流すPlayableDirectorがありません");
                return null;
            }
            return ExportDirector(scene, director);
        });
    }

    // 書き出したムービーのプレハブ(まだ書き出していなければnull)
    public static GameObject FindExported(TimelineAsset timeline)
    {
        return timeline != null ? AssetDatabase.LoadAssetAtPath<GameObject>(GetPrefabPath(timeline)) : null;
    }

    // ムービーのプレハブが流すTimeline
    public static TimelineAsset GetTimeline(GameObject moviePrefab)
    {
        PlayableDirector director = moviePrefab != null ? moviePrefab.GetComponent<PlayableDirector>() : null;
        return director != null ? director.playableAsset as TimelineAsset : null;
    }

    private static string GetPrefabPath(TimelineAsset timeline) => $"{_outputFolder}/PF_{timeline.name}.prefab";

    // CreateOpeningシーンを足して開き、終わったら閉じる(元から開いていれば閉じない)
    private static T WithScene<T>(Func<Scene, T> action) where T : class
    {
        Scene scene = SceneManager.GetSceneByPath(_scenePath);
        bool wasOpen = scene.IsValid() && scene.isLoaded;
        if (!wasOpen)
        {
            if (!File.Exists(_scenePath))
            {
                Debug.LogError($"[CSED_TimelineMovieExporter] {_scenePath} がありません");
                return null;
            }
            scene = EditorSceneManager.OpenScene(_scenePath, OpenSceneMode.Additive);
        }

        try
        {
            return action(scene);
        }
        finally
        {
            if (!wasOpen) EditorSceneManager.CloseScene(scene, true);
        }
    }

    private static List<PlayableDirector> FindDirectors(Scene scene)
    {
        return scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<PlayableDirector>(true)).Where(d => d.playableAsset is TimelineAsset).ToList();
    }

    // 1つのDirectorを書き出す
    private static GameObject ExportDirector(Scene scene, PlayableDirector source)
    {
        TimelineAsset timeline = (TimelineAsset)source.playableAsset;
        List<PlayableDirector> directors = FindDirectors(scene);
        List<GameObject> roots = CollectRoots(scene, source, directors);
        HashSet<Camera> trackCameras = new HashSet<Camera>(GetBindings(source).Select(b => b.binding).OfType<Component>().Select(c => c.GetComponent<Camera>()).Where(c => c != null));

        GameObject root = new GameObject($"PF_{timeline.name}");
        try
        {
            PlayableDirector director = root.AddComponent<PlayableDirector>();
            director.playableAsset = timeline;
            director.playOnAwake = false;
            director.extrapolationMode = DirectorWrapMode.None;
            root.AddComponent<CS_TimelineMovie>();

            // 物を複製する(シーンでの位置のまま)
            var copies = new Dictionary<GameObject, GameObject>();
            foreach (GameObject original in roots)
            {
                GameObject copy = Object.Instantiate(original, root.transform);
                copy.name = original.name;
                copy.transform.SetPositionAndRotation(original.transform.position, original.transform.rotation);
                copy.transform.localScale = original.transform.lossyScale;
                copies[original] = copy;
            }

            // トラックの割り当てを、複製した物へ付け替える
            foreach ((TrackAsset track, Object binding) in GetBindings(source))
            {
                Object mapped = MapToCopy(binding, copies);
                if (mapped != null) director.SetGenericBinding(track, mapped);
            }

            // 見た目だけにする(トラックで動かしているカメラ以外のカメラも外す)
            var keptCameras = new HashSet<Camera>(trackCameras.Select(c => MapToCopy(c, copies)).OfType<Camera>());
            foreach (GameObject copy in copies.Values) StripToVisual(copy, keptCameras);

            EnsureFolder(_outputFolder);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, GetPrefabPath(timeline));
            Debug.Log($"[CSED_TimelineMovieExporter] {timeline.name} → {GetPrefabPath(timeline)}(物 {copies.Count}個、長さ {timeline.duration:F1}秒)");
            return prefab;
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    // このDirectorのムービーに入れる、シーンの一番上の物
    // 割り当て先の一番上の親と、どのDirectorにも割り当てられていない物のうち、このDirectorの物に一番近い物
    private static List<GameObject> CollectRoots(Scene scene, PlayableDirector source, List<PlayableDirector> directors)
    {
        var bound = new Dictionary<PlayableDirector, HashSet<GameObject>>();
        foreach (PlayableDirector director in directors)
        {
            bound[director] = new HashSet<GameObject>(GetBindings(director).Select(b => GetRoot(b.binding)).Where(g => g != null));
        }

        var result = new List<GameObject>(bound[source]);
        foreach (GameObject sceneRoot in scene.GetRootGameObjects())
        {
            if (_sharedRoots.Contains(sceneRoot.name)) continue;
            if (sceneRoot.GetComponent<PlayableDirector>() != null) continue;
            if (bound.Values.Any(set => set.Contains(sceneRoot))) continue;

            PlayableDirector nearest = directors
                .Where(d => bound[d].Count > 0)
                .OrderBy(d => bound[d].Min(g => (g.transform.position - sceneRoot.transform.position).sqrMagnitude))
                .FirstOrDefault();
            if (nearest == source) result.Add(sceneRoot);
        }
        return result;
    }

    private static IEnumerable<(TrackAsset track, Object binding)> GetBindings(PlayableDirector director)
    {
        if (director.playableAsset is not TimelineAsset timeline) yield break;

        foreach (TrackAsset track in timeline.GetOutputTracks())
        {
            Object binding = director.GetGenericBinding(track);
            if (binding != null) yield return (track, binding);
        }
    }

    private static GameObject GetRoot(Object binding)
    {
        Transform t = binding is Component c ? c.transform : binding is GameObject g ? g.transform : null;
        return t != null ? t.root.gameObject : null;
    }

    // シーンの物(またはその部品)を、複製した物の同じ場所の物へ置き換える
    private static Object MapToCopy(Object original, Dictionary<GameObject, GameObject> copies)
    {
        Transform t = original is Component c ? c.transform : original is GameObject g ? g.transform : null;
        if (t == null || !copies.TryGetValue(t.root.gameObject, out GameObject rootCopy)) return null;

        string path = AnimationUtility.CalculateTransformPath(t, t.root);
        Transform mapped = string.IsNullOrEmpty(path) ? rootCopy.transform : rootCopy.transform.Find(path);
        if (mapped == null) return null;
        if (original is GameObject) return mapped.gameObject;
        return mapped.GetComponent(original.GetType());
    }

    // _keptTypes以外の部品を外す。keptCameras以外のカメラも外す
    private static void StripToVisual(GameObject target, HashSet<Camera> keptCameras)
    {
        foreach (Transform t in target.GetComponentsInChildren<Transform>(true))
        {
            Camera cam = t.GetComponent<Camera>();
            if (cam != null && !keptCameras.Contains(cam))
            {
                HDAdditionalCameraData data = t.GetComponent<HDAdditionalCameraData>();
                if (data != null) Object.DestroyImmediate(data);
                Object.DestroyImmediate(cam);
            }
        }

        // 依存のある部品(RequireComponent)があるので、外せるまで何度か回す
        for (int pass = 0; pass < 6; pass++)
        {
            bool removedAny = false;
            foreach (Component component in target.GetComponentsInChildren<Component>(true))
            {
                if (component == null || _keptTypes.Contains(component.GetType())) continue;
                if (!CanRemove(component)) continue;

                Object.DestroyImmediate(component);
                removedAny = true;
            }
            if (!removedAny) break;
        }
    }

    // 同じ物の他の部品が、この部品を必要としていなければ外せる
    private static bool CanRemove(Component component)
    {
        Type type = component.GetType();
        foreach (Component other in component.GetComponents<Component>())
        {
            if (other == null || other == component) continue;
            foreach (RequireComponent require in other.GetType().GetCustomAttributes(typeof(RequireComponent), true).Cast<RequireComponent>())
            {
                if (IsRequired(require.m_Type0, type) || IsRequired(require.m_Type1, type) || IsRequired(require.m_Type2, type)) return false;
            }
        }
        return true;
    }

    private static bool IsRequired(Type required, Type type) => required != null && required.IsAssignableFrom(type);

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;

        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}
