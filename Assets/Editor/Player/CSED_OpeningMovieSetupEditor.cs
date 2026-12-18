using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/*
 * ムービーの設定(CS_OpeningMovieSetup)のインスペクター。ムービーのカメラの視点で、シーンビューからTimelineをプレビューする
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・前にあった「Timelineに反映」(設定からTimelineを作り直す)は消した。作り直すと手で直したクリップの値が消えるため。Timelineは直接直す
 * ・ムービーのプレハブを開いていない所では「プレハブを開く」ボタンを出す(MainScene・Field.prefabの中で直すと、そちらの上書きになるため)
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
    public override void OnInspectorGUI()
    {
        CS_OpeningMovieSetup setup = (CS_OpeningMovieSetup)target;
        bool isInPrefabStage = PrefabStageUtility.GetPrefabStage(setup.gameObject) != null;

        if (!isInPrefabStage)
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
}
