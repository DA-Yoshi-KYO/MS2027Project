using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

/*
 * ムービーの設定(CS_OpeningMovieSetup)のインスペクター。「Timelineに反映」で、設定からTimelineを作り直す
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・反映できるのは、ムービーのプレハブを開いている時だけ(MainScene・Field.prefabの中で直すと、そちらの上書きになるため)
 *   それ以外の所では「プレハブを開く」ボタンを出す
 * ・反映で作り直すのは、名前が「[自動]」で始まるトラックだけ。手で足したトラック(画面演出など)は残す
 *   作り直す時、消したクリップの目印の参照(PlayableDirectorの参照の表)も消す
 * ・キャラ: Actors/名前(動かす親) の下に Model(モデルのプレハブ)を置く。モデルが設定と違えば入れ替える
 * ・動き: キャラごとに「[自動] 名前 移動」(移動トラック)と「[自動] 名前 モーション」(Animationトラック)を作る
 * ・カット: 「[自動] カメラ」(移動トラック。割り当て先はムービーのカメラ)と、揺れがあれば「[自動] カメラの揺れ」(画面演出トラック)を作る
 * ・ムービーの長さ: 一番遅く終わる動き・カットに合わせ、Activationトラック(カメラを出す)のクリップを0秒からその長さにする
 * ・Timelineのファイル(.playable)も書き換えて保存する。プレハブはいつも通り保存する
 * ・「カメラの視点で見る」: オンの間、シーンビューを毎フレーム、ムービーのカメラの位置・向き・画角に合わせる(Timelineの時間を動かすと、その絵が見える)
 *   オフにすると、オンにする前の視点に戻す。カメラが無くなったら(プレハブを閉じたら)自動でオフ。画面効果・黒い帯はシーンビューには出ない
 *   ムービーはゲーム中に流す時だけオンにする作りでオフになっており、オフだとTimelineがプレビューできない。そのため見ている間だけムービー(とオフの親)をオンにする
 *   オフにした時・保存する時・プレハブを閉じる時・Play・コンパイルの前には、元のオフに戻す(オンにした時にできた上書きも消す)
 * ・「プレハブを開く」は、シーンに置かれた物から開く時、街を背景に出したまま開く(CSED_OpeningStageEditor.OpenInContext)
 */
// ========================================

[CustomEditor(typeof(CS_OpeningMovieSetup))]
public class CSED_OpeningMovieSetupEditor : Editor
{
    private const string autoPrefix = "[自動] ";

    // 揺れの強さ1の時の値(手持ちくらい)
    private const float shakePosition = 0.05f;
    private const float shakeRotation = 0.8f;
    private const float shakeFrequency = 8f;

    public override void OnInspectorGUI()
    {
        CS_OpeningMovieSetup setup = (CS_OpeningMovieSetup)target;
        bool isInPrefabStage = PrefabStageUtility.GetPrefabStage(setup.gameObject) != null;

        if (isInPrefabStage)
        {
            if (GUILayout.Button("Timelineに反映", GUILayout.Height(28f)))
            {
                Apply(setup);
                EditorSceneManager.MarkSceneDirty(setup.gameObject.scene);
            }
            EditorGUILayout.HelpBox("値を変えたら「Timelineに反映」を押し、プレハブを保存してください。目印(Marks・Cameras)はシーンビューでドラッグして直せます。", MessageType.None);
        }
        else
        {
            EditorGUILayout.HelpBox("ムービーのプレハブを開いて編集してください(ここで直すと、置いた先の上書きになります)。", MessageType.Info);
            GameObject source = PrefabUtility.GetCorrespondingObjectFromSource(setup.gameObject);
            Object prefab = source != null ? source : (EditorUtility.IsPersistent(setup) ? setup.gameObject : null);
            using (new EditorGUI.DisabledScope(prefab == null))
            {
                if (GUILayout.Button("プレハブを開く")) CSED_OpeningStageEditor.OpenInContext(setup.gameObject, prefab as GameObject);
            }
        }

        DrawCameraView(setup);

        EditorGUILayout.Space();
        DrawDefaultInspector();
    }

    // ========================================
    // カメラの視点で見る
    // ========================================

    private static Camera s_followCamera;
    private static SceneView s_followView;
    private static Vector3 s_savedPivot;
    private static Quaternion s_savedRotation;
    private static float s_savedSize;
    private static float s_savedFieldOfView;

    // 見ている間だけオンにした物(ムービーと、オフの親)。元に戻す時に使う
    private class ActivatedObject
    {
        public GameObject gameObject;
        public bool hadOverride;
    }
    private static readonly List<ActivatedObject> s_activated = new List<ActivatedObject>();

    private static void DrawCameraView(CS_OpeningMovieSetup setup)
    {
        bool isOn = s_followCamera != null && s_followCamera == setup.movieCamera;
        using (new EditorGUI.DisabledScope(setup.movieCamera == null))
        {
            bool turnOn = GUILayout.Toggle(isOn, isOn ? "カメラの視点で見る(オン)" : "カメラの視点で見る", "Button", GUILayout.Height(24f));
            if (turnOn && !isOn) StartFollow(setup);
            if (!turnOn && isOn) StopFollow();
        }
        if (isOn) EditorGUILayout.HelpBox("シーンビューがムービーのカメラの視点になります。Timelineの時間を動かすと、その時間の絵が見えます(画面効果・黒い帯は出ません)。見ている間はムービーをオンにしていますが、オフにした時・保存する時は元のオフに戻します。", MessageType.None);
    }

    private static void StartFollow(CS_OpeningMovieSetup setup)
    {
        StopFollow();
        SceneView view = SceneView.lastActiveSceneView;
        if (view == null) return;

        s_followCamera = setup.movieCamera;
        s_followView = view;
        s_savedPivot = view.pivot;
        s_savedRotation = view.rotation;
        s_savedSize = view.size;
        s_savedFieldOfView = view.cameraSettings.fieldOfView;

        // ムービーはゲーム中に流す時だけオンにする作りでオフになっている。オフのままだとTimelineがプレビューできないので、見ている間だけオンにする
        Activate(setup.transform);
        Selection.activeGameObject = setup.gameObject;

        EditorApplication.update += Follow;
        PrefabStage.prefabSaving += OnSaving;
        PrefabStage.prefabSaved += OnSaved;
        PrefabStage.prefabStageClosing += OnStageClosing;
        EditorSceneManager.sceneSaving += OnSceneSaving;
        EditorSceneManager.sceneSaved += OnSceneSaved;
        AssemblyReloadEvents.beforeAssemblyReload += StopFollow;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
    }

    private static void StopFollow()
    {
        EditorApplication.update -= Follow;
        PrefabStage.prefabSaving -= OnSaving;
        PrefabStage.prefabSaved -= OnSaved;
        PrefabStage.prefabStageClosing -= OnStageClosing;
        EditorSceneManager.sceneSaving -= OnSceneSaving;
        EditorSceneManager.sceneSaved -= OnSceneSaved;
        AssemblyReloadEvents.beforeAssemblyReload -= StopFollow;
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;

        Restore(true);
        s_activated.Clear();

        if (s_followView != null)
        {
            SceneView.CameraSettings settings = s_followView.cameraSettings;
            settings.fieldOfView = s_savedFieldOfView;
            s_followView.cameraSettings = settings;
            s_followView.LookAt(s_savedPivot, s_savedRotation, s_savedSize, s_followView.orthographic, true);
        }
        s_followCamera = null;
        s_followView = null;
    }

    // 自分と親のうち、オフの物をオンにして覚えておく
    private static void Activate(Transform target)
    {
        s_activated.Clear();
        for (Transform t = target; t != null; t = t.parent)
        {
            if (t.gameObject.activeSelf) continue;
            s_activated.Add(new ActivatedObject { gameObject = t.gameObject, hadOverride = HasActiveOverride(t.gameObject) });
            t.gameObject.SetActive(true);
        }
    }

    // オンにした物をオフに戻す。最後に戻す時は、オンにした時にできた上書きも消す(元から上書きがあった物は残す)
    private static void Restore(bool removeOverride)
    {
        foreach (ActivatedObject activated in s_activated)
        {
            if (activated.gameObject == null) continue;
            activated.gameObject.SetActive(false);
            if (!removeOverride || activated.hadOverride || !PrefabUtility.IsPartOfPrefabInstance(activated.gameObject)) continue;

            SerializedProperty property = new SerializedObject(activated.gameObject).FindProperty("m_IsActive");
            if (property.prefabOverride) PrefabUtility.RevertPropertyOverride(property, InteractionMode.AutomatedAction);
        }
    }

    private static void Reactivate()
    {
        foreach (ActivatedObject activated in s_activated)
        {
            if (activated.gameObject != null) activated.gameObject.SetActive(true);
        }
    }

    private static bool HasActiveOverride(GameObject gameObject)
    {
        if (!PrefabUtility.IsPartOfPrefabInstance(gameObject)) return false;
        return new SerializedObject(gameObject).FindProperty("m_IsActive").prefabOverride;
    }

    // 保存する間だけオフに戻して、オンのまま保存されないようにする
    private static void OnSaving(GameObject root) => Restore(true);
    private static void OnSaved(GameObject root) => Reactivate();
    private static void OnSceneSaving(UnityEngine.SceneManagement.Scene scene, string path) => Restore(true);
    private static void OnSceneSaved(UnityEngine.SceneManagement.Scene scene) => Reactivate();
    private static void OnStageClosing(PrefabStage stage) => StopFollow();

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingEditMode) StopFollow();
    }

    // シーンビューの視点を、カメラの位置・向き・画角に合わせる
    private static void Follow()
    {
        if (s_followCamera == null || s_followView == null)
        {
            StopFollow();
            return;
        }

        const float distance = 5f;
        Transform t = s_followCamera.transform;
        SceneView.CameraSettings settings = s_followView.cameraSettings;
        settings.fieldOfView = s_followCamera.fieldOfView;
        s_followView.cameraSettings = settings;

        // シーンビューは、カメラを注視点から size / sin(画角/2) 離して置く
        float size = distance * Mathf.Sin(s_followCamera.fieldOfView * 0.5f * Mathf.Deg2Rad);
        s_followView.LookAt(t.position + t.forward * distance, t.rotation, size, false, true);
        s_followView.Repaint();
    }

    // 設定からTimelineを作り直す
    public static void Apply(CS_OpeningMovieSetup setup)
    {
        PlayableDirector director = setup.GetComponent<PlayableDirector>();
        TimelineAsset timeline = director != null ? director.playableAsset as TimelineAsset : null;
        if (timeline == null)
        {
            Debug.LogError("CS_OpeningMovieSetup: PlayableDirectorかTimelineがありません", setup);
            return;
        }

        RemoveAutoTracks(director, timeline);
        Dictionary<string, Transform> actorRoots = BuildActors(setup);
        BuildMoves(setup, director, timeline, actorRoots);
        BuildCuts(setup, director, timeline);
        FitLength(setup, timeline);

        EditorUtility.SetDirty(timeline);
        EditorUtility.SetDirty(director);
        AssetDatabase.SaveAssetIfDirty(timeline);
    }

    private static void RemoveAutoTracks(PlayableDirector director, TimelineAsset timeline)
    {
        foreach (TrackAsset track in timeline.GetOutputTracks().Where(t => t.name.StartsWith(autoPrefix)).ToList())
        {
            foreach (TimelineClip clip in track.GetClips()) ClearReferences(director, clip.asset);
            timeline.DeleteTrack(track);
        }
    }

    public static void ClearReferences(PlayableDirector director, Object clipAsset)
    {
        if (!(clipAsset is CS_CinematicMoveClip)) return;

        SerializedObject so = new SerializedObject(clipAsset);
        foreach (string name in new[] { "_from.exposedName", "_to.exposedName", "_followTarget.exposedName" })
        {
            string id = so.FindProperty(name).stringValue;
            if (!string.IsNullOrEmpty(id)) director.ClearReferenceValue(id);
        }
    }

    // Actors/名前/Model を、設定のモデルに合わせる
    private static Dictionary<string, Transform> BuildActors(CS_OpeningMovieSetup setup)
    {
        Transform actorsRoot = FindOrCreate(setup.transform, "Actors");
        Dictionary<string, Transform> roots = new Dictionary<string, Transform>();

        foreach (CS_OpeningMovieSetup.Actor actor in setup.actors)
        {
            if (string.IsNullOrEmpty(actor.name) || roots.ContainsKey(actor.name)) continue;

            Transform root = FindOrCreate(actorsRoot, actor.name);
            roots.Add(actor.name, root);

            Transform model = root.Find("Model");
            GameObject current = model != null ? PrefabUtility.GetCorrespondingObjectFromSource(model.gameObject) : null;
            if (actor.modelPrefab != null && current != actor.modelPrefab)
            {
                if (model != null) Object.DestroyImmediate(model.gameObject);
                model = ((GameObject)PrefabUtility.InstantiatePrefab(actor.modelPrefab, root)).transform;
                model.name = "Model";
                model.localPosition = Vector3.zero;
                model.localRotation = Quaternion.identity;
            }
            if (model != null && model.GetComponentInChildren<Animator>() == null) model.gameObject.AddComponent<Animator>();
        }
        return roots;
    }

    private static void BuildMoves(CS_OpeningMovieSetup setup, PlayableDirector director, TimelineAsset timeline, Dictionary<string, Transform> actorRoots)
    {
        foreach (IGrouping<string, CS_OpeningMovieSetup.Move> group in setup.moves.GroupBy(m => m.actorName))
        {
            if (!actorRoots.TryGetValue(group.Key, out Transform root))
            {
                Debug.LogWarning($"CS_OpeningMovieSetup: 登場するキャラに「{group.Key}」がいません", setup);
                continue;
            }

            CS_CinematicMoveTrack moveTrack = timeline.CreateTrack<CS_CinematicMoveTrack>(null, $"{autoPrefix}{group.Key} 移動");
            director.SetGenericBinding(moveTrack, root);

            AnimationTrack animTrack = null;
            Animator animator = root.GetComponentInChildren<Animator>();
            if (animator != null && group.Any(m => m.animation != null))
            {
                animTrack = timeline.CreateTrack<AnimationTrack>(null, $"{autoPrefix}{group.Key} モーション");
                animTrack.trackOffset = TrackOffset.ApplySceneOffsets;
                director.SetGenericBinding(animTrack, animator);
            }

            foreach (CS_OpeningMovieSetup.Move move in group)
            {
                AddMoveClip(director, moveTrack, move.start, move.duration, move.from, move.to, move.curve, true, 0f, move.from != null ? move.from.name : "目印なし");
                if (animTrack != null && move.animation != null) AddAnimClip(animTrack, move.animation, move.start, move.duration);
            }
        }
    }

    private static void BuildCuts(CS_OpeningMovieSetup setup, PlayableDirector director, TimelineAsset timeline)
    {
        if (setup.movieCamera == null || setup.cuts.Count == 0) return;

        CS_CinematicMoveTrack cameraTrack = timeline.CreateTrack<CS_CinematicMoveTrack>(null, autoPrefix + "カメラ");
        director.SetGenericBinding(cameraTrack, setup.movieCamera.transform);

        CS_CinematicEffectTrack shakeTrack = null;
        foreach (CS_OpeningMovieSetup.Cut cut in setup.cuts)
        {
            AddMoveClip(director, cameraTrack, cut.start, cut.duration, cut.cameraMark, cut.cameraMarkEnd, AnimationCurve.EaseInOut(0f, 0f, 1f, 1f), false, cut.fieldOfView, cut.label);
            if (cut.shake <= 0f) continue;

            if (shakeTrack == null)
            {
                shakeTrack = timeline.CreateTrack<CS_CinematicEffectTrack>(null, autoPrefix + "カメラの揺れ");
                director.SetGenericBinding(shakeTrack, setup.movieCamera);
            }
            TimelineClip clip = shakeTrack.CreateClip<CS_CinematicShakeClip>();
            clip.start = cut.start;
            clip.duration = cut.duration;
            clip.displayName = cut.label + " 揺れ";

            SerializedObject so = new SerializedObject(clip.asset);
            so.FindProperty("_positionAmplitude").floatValue = shakePosition * cut.shake;
            so.FindProperty("_rotationAmplitude").floatValue = shakeRotation * cut.shake;
            so.FindProperty("_frequency").floatValue = shakeFrequency;
            so.FindProperty("_strengthCurve").animationCurveValue = AnimationCurve.Constant(0f, 1f, 1f);
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    // カメラを出すActivationトラックを、0秒から一番遅く終わる所までにする
    private static void FitLength(CS_OpeningMovieSetup setup, TimelineAsset timeline)
    {
        float end = 0f;
        foreach (CS_OpeningMovieSetup.Move move in setup.moves) end = Mathf.Max(end, move.start + move.duration);
        foreach (CS_OpeningMovieSetup.Cut cut in setup.cuts) end = Mathf.Max(end, cut.start + cut.duration);
        if (end <= 0f) return;

        foreach (ActivationTrack activation in timeline.GetOutputTracks().OfType<ActivationTrack>())
        {
            foreach (TimelineClip clip in activation.GetClips())
            {
                clip.start = 0d;
                clip.duration = end;
            }
        }
    }

    private static void AddMoveClip(PlayableDirector director, CS_CinematicMoveTrack track, float start, float duration, Transform from, Transform to, AnimationCurve curve, bool faceMove, float fieldOfView, string label)
    {
        TimelineClip clip = track.CreateClip<CS_CinematicMoveClip>();
        clip.start = start;
        clip.duration = duration;
        clip.displayName = label;

        SerializedObject so = new SerializedObject(clip.asset);
        SetReference(director, so.FindProperty("_from.exposedName"), from);
        SetReference(director, so.FindProperty("_to.exposedName"), to);
        so.FindProperty("_moveCurve").animationCurveValue = curve ?? AnimationCurve.Linear(0f, 0f, 1f, 1f);
        so.FindProperty("_faceMoveDirection").boolValue = faceMove;
        so.FindProperty("_fieldOfView").floatValue = fieldOfView;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void SetReference(PlayableDirector director, SerializedProperty nameProperty, Transform value)
    {
        if (value == null) return;
        string id = GUID.Generate().ToString();
        nameProperty.stringValue = id;
        director.SetReferenceValue(id, value);
    }

    private static void AddAnimClip(AnimationTrack track, AnimationClip animation, float start, float duration)
    {
        TimelineClip clip = track.CreateClip(animation);
        clip.start = start;
        clip.duration = duration;
        ((AnimationPlayableAsset)clip.asset).loop = AnimationPlayableAsset.LoopMode.On;
    }

    private static Transform FindOrCreate(Transform parent, string name)
    {
        Transform child = parent.Find(name);
        if (child != null) return child;

        child = new GameObject(name).transform;
        child.SetParent(parent, false);
        return child;
    }
}
