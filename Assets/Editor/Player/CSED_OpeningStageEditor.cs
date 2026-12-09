using UnityEditor;
using UnityEngine;
using UnityEditor.SceneManagement;

/*
 * ソロのオープニングの置き場所(CS_OpeningStage)を直しやすくする、インスペクター
 * オープニングの流れ(①〜⑦)の順に場面を並べ、場面ごとに、置いた物を選ぶ・見る、カメラをシーンビューの視点に合わせるボタンを出す
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・OpeningStage(Field.prefab > Field_Solo1 > OpeningStage)を選ぶと出る
 * ・映像の場面(①③⑤⑥⑦)は、OpeningStageの子に置いた映像(PF_Opening〜のプレハブ)を見る
 *   「今の視点に合わせる」は、PF_の本体(プレハブのファイル)の中の一番上のCameraを書き換える(Field.prefab側の上書きにしない)
 *   「開く」でPF_の本体を開く。MainSceneで選んでいる時は、街を背景に出したまま開く(In Context)
 *   本素材(CreateOpeningシーンから書き出したもの)に差し替えた後は、CreateOpeningシーンのTimelineで直すこと(書き出し直すと上書きされるため)
 * ・待つ場面(②④)は、OpeningStageの子(2_SAWait・4_AmbushWait)に置いた物を見る
 * ・映像の子は普段は非アクティブ(ゲーム画面に出さないため)。中を見たい時は、一時的にアクティブにしてよい(保存前に戻す)
 * ・カメラの合わせ方: シーンビューを映したい絵にしてから「今の視点に合わせる」を押す。「カメラから見る」で、シーンビューをそのカメラの視点にする
 * ・参照の欄(いつものインスペクター)は、一番下の「参照」を開くと出る(普段は触らなくてよい)
 * ・MainSceneの中で動かした時は、一番上の「OpeningStage.prefab に保存」で、動かした分をOpeningStage.prefabだけに書き込む
 *   動かした所の数は、Field全体の上書きを調べるので重い。選んだ時と「数え直す」を押した時だけ数える(保存は押した時に調べ直す)
 *   (Field.prefabは重いので開かずに済むように。Field.prefab・MainSceneには書き込まない)
 */
// ========================================

[CustomEditor(typeof(CS_OpeningStage))]
public class CSED_OpeningStageEditor : Editor
{
    private const float _labelWidth = 90f;

    private static bool s_showReferences;

    // 動かした所の数(毎回数えると重いので、覚えておく)
    private static CS_OpeningStage s_countedStage;
    private static int s_changeCount;

    private void OnEnable()
    {
        s_countedStage = null;  // 選び直したら数え直す
    }

    public override void OnInspectorGUI()
    {
        CS_OpeningStage stage = (CS_OpeningStage)target;

        DrawSaveToStagePrefab(stage);

        EditorGUILayout.HelpBox("オープニングの流れの順に並んでいます。番号はオブジェクト名(2_SAWait など)・シーンビューのラベルと同じです", MessageType.None);

        DrawMovieStep("① 映像①", stage.movie1);

        BeginStep("② SA待ち");
        DrawObjectRow("立つ所", stage.saWaitPoint);
        DrawCameraRow("カメラ", stage.saWaitCamera);
        DrawObjectRow("飛ぶ先", stage.saPoint != null ? stage.saPoint.transform : null);
        EndStep();

        DrawMovieStep("③ 映像②", stage.movie2);

        BeginStep("④ 奇襲待ち");
        DrawObjectRow("立つ所", stage.ambushWaitPoint);
        DrawCameraRow("カメラ", stage.ambushWaitCamera);
        DrawObjectRow("悪人", stage.villain != null ? stage.villain.transform : null);
        EndStep();

        DrawMovieStep("⑤ 奇襲ムービー", stage.ambushMovie);
        DrawMovieStep("⑥ 映像③", stage.movie3);
        DrawMovieStep("⑦ 鎌", stage.slashMovie);

        BeginStep("共通");
        DrawObjectRow("防犯カメラ", stage.transform.Find("Common/SecurityCameras"));
        CS_UILetterboxView letterbox = stage.GetComponentInChildren<CS_UILetterboxView>(true);
        DrawObjectRow("黒い帯", letterbox != null ? letterbox.transform : null);
        EndStep();

        EditorGUILayout.Space();
        s_showReferences = EditorGUILayout.Foldout(s_showReferences, "参照(普段は触らなくてよい)", true);
        if (s_showReferences) DrawDefaultInspector();
    }

    // ========================================
    // OpeningStage.prefab に保存
    // ========================================

    // MainSceneの中で動かした分を、OpeningStage.prefab だけに書き込むボタン(Field.prefab・MainSceneには書き込まない)
    private static void DrawSaveToStagePrefab(CS_OpeningStage stage)
    {
        // シーンに置かれたOpeningStageの時だけ出す(プレハブを開いている時は、いつもの保存でよい)
        if (EditorUtility.IsPersistent(stage) || UnityEditor.SceneManagement.PrefabStageUtility.GetPrefabStage(stage.gameObject) != null) return;
        if (!PrefabUtility.IsAnyPrefabInstanceRoot(stage.gameObject)) return;

        string path = GetStagePrefabPath(stage);
        if (string.IsNullOrEmpty(path)) return;

        // Field全体の上書きを調べるので重い。選んだ時と「数え直す」の時だけ数える
        if (s_countedStage != stage)
        {
            s_countedStage = stage;
            s_changeCount = CountChanges(stage.transform);
        }

        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(s_changeCount > 0 ? $"このシーンで動かした所: {s_changeCount}件(まだ OpeningStage.prefab に入っていません)" : "このシーンで動かした所はありません", EditorStyles.miniLabel);
                if (GUILayout.Button("数え直す", GUILayout.Width(70f))) s_changeCount = CountChanges(stage.transform);
            }
            if (GUILayout.Button("OpeningStage.prefab に保存", GUILayout.Height(28f)))
            {
                SaveToStagePrefab(stage.transform, path);
                s_changeCount = CountChanges(stage.transform);
            }
        }
    }

    private static string GetStagePrefabPath(CS_OpeningStage stage)
    {
        GameObject source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(stage.gameObject);
        return source != null ? AssetDatabase.GetAssetPath(source) : null;
    }

    // 一覧はField全体の上書きが出てくるので、OpeningStageの中の物だけに絞る
    private static System.Collections.Generic.List<PrefabOverride> GetStageChanges(Transform stage)
    {
        GameObject root = stage.gameObject;
        var changes = new System.Collections.Generic.List<PrefabOverride>();
        foreach (var change in PrefabUtility.GetObjectOverrides(root))
        {
            if (IsInStage(change.instanceObject, stage) && !IsAutoDriven(change.instanceObject)) changes.Add(change);
        }
        foreach (var change in PrefabUtility.GetAddedGameObjects(root))
        {
            if (IsInStage(change.instanceGameObject, stage)) changes.Add(change);
        }
        foreach (var change in PrefabUtility.GetAddedComponents(root))
        {
            if (IsInStage(change.instanceComponent, stage)) changes.Add(change);
        }
        foreach (var change in PrefabUtility.GetRemovedComponents(root))
        {
            if (IsInStage(change.containingInstanceGameObject, stage)) changes.Add(change);
        }
        foreach (var change in PrefabUtility.GetRemovedGameObjects(root))
        {
            if (IsInStage(change.parentOfRemovedGameObjectInInstance, stage)) changes.Add(change);
        }
        return changes;
    }

    private static bool IsInStage(Object obj, Transform stage)
    {
        Transform transform = obj is Component component ? component.transform : (obj as GameObject)?.transform;
        return transform != null && transform.IsChildOf(stage);
    }

    // 画面に重ねるCanvasの大きさは、Unityが画面に合わせて自動で書き換えるので数えない
    private static bool IsAutoDriven(Object obj)
    {
        return obj is RectTransform rect && rect.TryGetComponent(out Canvas canvas) && canvas.isRootCanvas;
    }

    private static int CountChanges(Transform stage)
    {
        return GetStageChanges(stage).Count;
    }

    private static void SaveToStagePrefab(Transform stage, string path)
    {
        foreach (PrefabOverride change in GetStageChanges(stage)) change.Apply(path, InteractionMode.UserAction);
        AssetDatabase.SaveAssets();
    }

    // ========================================
    // 場面の枠
    // ========================================

    private static void BeginStep(string title)
    {
        EditorGUILayout.Space(2f);
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
    }

    private static void EndStep()
    {
        EditorGUILayout.EndVertical();
    }

    // ========================================
    // 映像の場面
    // ========================================

    // シーンに置かれた物から開く時は、街(シーン)を背景に出したまま開く。それ以外はいつも通り開く
    public static void OpenInContext(GameObject instance, GameObject prefab)
    {
        bool isSceneInstance = instance != null && !EditorUtility.IsPersistent(instance) && PrefabStageUtility.GetPrefabStage(instance) == null && PrefabUtility.IsPartOfPrefabInstance(instance);
        if (isSceneInstance) PrefabStageUtility.OpenPrefab(AssetDatabase.GetAssetPath(prefab), instance, PrefabStage.Mode.InContext);
        else AssetDatabase.OpenAsset(prefab);
    }

    private static void DrawMovieStep(string title, CS_TimelineMovie movie)
    {
        BeginStep(title);

        // PF_の本体(プレハブのファイル)
        GameObject moviePrefab = movie != null ? PrefabUtility.GetCorrespondingObjectFromOriginalSource(movie.gameObject) : null;
        if (movie == null)
        {
            EditorGUILayout.LabelField("映像が入っていません(飛ばして次へ進みます)", EditorStyles.miniLabel);
            EndStep();
            return;
        }

        DrawObjectRow("置いた物", movie.transform);
        Camera camera = movie.GetComponentInChildren<Camera>(true);
        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUILayout.LabelField("カメラ", GUILayout.Width(_labelWidth));
            using (new EditorGUI.DisabledScope(camera == null))
            {
                if (GUILayout.Button("カメラから見る")) LookFrom(camera.transform.position, camera.transform.rotation);
            }
            using (new EditorGUI.DisabledScope(camera == null || moviePrefab == null))
            {
                if (GUILayout.Button("今の視点に合わせる")) SetMovieCamera(moviePrefab);
            }
        }
        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUILayout.LabelField("プレハブ", GUILayout.Width(_labelWidth));
            using (new EditorGUI.DisabledScope(moviePrefab == null))
            {
                if (GUILayout.Button(moviePrefab != null ? $"開く({moviePrefab.name})" : "開く(プレハブではありません)")) OpenInContext(movie.gameObject, moviePrefab);
            }
        }

        EndStep();
    }

    // 映像のプレハブの中のカメラを、シーンビューの視点に合わせて保存する
    private static void SetMovieCamera(GameObject moviePrefab)
    {
        SceneView view = SceneView.lastActiveSceneView;
        if (view == null) return;

        string path = AssetDatabase.GetAssetPath(moviePrefab);
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            Camera camera = root.GetComponentInChildren<Camera>(true);
            camera.transform.SetPositionAndRotation(view.camera.transform.position, view.camera.transform.rotation);
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // ========================================
    // 待つ場面
    // ========================================

    // 選ぶ・シーンビューで見るのボタン
    private static void DrawObjectRow(string label, Transform target)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUILayout.LabelField(label, GUILayout.Width(_labelWidth));
            using (new EditorGUI.DisabledScope(target == null))
            {
                if (GUILayout.Button("選ぶ")) Selection.activeTransform = target;
                if (GUILayout.Button("シーンビューで見る"))
                {
                    Selection.activeTransform = target;
                    SceneView.lastActiveSceneView?.FrameSelected();
                }
            }
        }
    }

    // 待つ間のカメラ(シーンに置いたTransform)
    private static void DrawCameraRow(string label, Transform camera)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUILayout.LabelField(label, GUILayout.Width(_labelWidth));
            using (new EditorGUI.DisabledScope(camera == null))
            {
                if (GUILayout.Button("カメラから見る")) LookFrom(camera.position, camera.rotation);
                if (GUILayout.Button("今の視点に合わせる"))
                {
                    SceneView view = SceneView.lastActiveSceneView;
                    if (view == null) return;

                    Undo.RecordObject(camera, "待つ間のカメラを合わせる");
                    camera.SetPositionAndRotation(view.camera.transform.position, view.camera.transform.rotation);
                }
            }
        }
    }

    // ========================================
    // 共通
    // ========================================

    // シーンビューを、指定した位置・向きから見た絵にする
    private static void LookFrom(Vector3 position, Quaternion rotation)
    {
        SceneView view = SceneView.lastActiveSceneView;
        if (view == null) return;

        view.AlignViewToObject(CreateTemporaryTransform(position, rotation));
    }

    private static Transform CreateTemporaryTransform(Vector3 position, Quaternion rotation)
    {
        GameObject temporary = new GameObject("OpeningCameraPreview") { hideFlags = HideFlags.HideAndDontSave };
        temporary.transform.SetPositionAndRotation(position, rotation);
        EditorApplication.delayCall += () => DestroyImmediate(temporary);
        return temporary.transform;
    }
}
