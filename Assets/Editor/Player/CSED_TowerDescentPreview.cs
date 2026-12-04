using UnityEditor;
using UnityEngine;
using UnityEngine.Splines;

/*
 * タワーからの降下を、Playしないで「カメラの視点」から確かめるエディタ拡張
 * 降下用SAポイント(CS_TowerDescentSAPoint)か、その子(DescentPathなど)を選ぶと、シーンビューの左下にプレビューの窓が出る
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・使い方はClaudeDocs/タワー降下の調整の仕方.md
 * ・「カメラ視点」をオンにすると
 *   1. Player.prefabのモデル(Animatorの付いた子)の複製を、進み具合(時間の割合)の位置・向きに出し、落下のモーション(AnimatorのFallingの状態)の姿勢にする
 *   2. シーンビューのカメラを、その時の降下カメラの位置・向き・画角にする
 *   オフにする・選ぶのをやめる・Playを始めると、複製を消して、シーンビューのカメラを元に戻す
 * ・軌道の上の位置はCS_PlayerTowerDescentFlight.EvaluateFootPosition、カメラはCS_PlayerTowerDescentCamera.TryGetPoseを使う
 *   (ゲームと同じ計算。値はPlayer.prefabに付いているものを毎回読むので、Inspectorで変えるとすぐ反映される)
 *   飛び始めの位置は軌道の始まりとして計算する(ゲームでは屋上のどこから飛んだかで、始めの少しだけ変わる)
 * ・複製はHideAndDontSave(Hierarchyに出ず、シーン・Prefabに保存されない)
 * ・モーションはAnimationModeで姿勢を写すだけ(Animatorは動かさない)。オフにするとAnimationModeを止める
 */
// ========================================

[InitializeOnLoad]
public static class CSED_TowerDescentPreview
{
    private const string _playerPrefabPath = "Assets/Programmer/Prefab/Entity/Player/Player.prefab";
    private const string _fallingClipName = "Falling";
    private const float _directionStep = 0.01f;     // 進む方を求める時に前後を見る、軌道の進み具合の幅

    private static CS_TowerDescentSAPoint _point;   // プレビューしている降下用SAポイント
    private static bool _isPreviewing;
    private static float _timeRate;                  // 飛んだ時間の割合(0〜1)
    private static bool _isPlaying;                  // 再生ボタンで時間を進めているか
    private static double _lastTime;

    private static GameObject _model;                // プレビュー用のモデルの複製
    private static AnimationClip _fallingClip;
    private static Vector3 _modelOffset;             // プレイヤーの位置(体の中心)から見たモデルの位置
    private static Quaternion _modelRotation = Quaternion.identity;   // プレイヤーから見たモデルの向き
    private static float _footOffset;                // プレイヤーの位置から足元までの高さ

    // 元のシーンビューのカメラ
    private static bool _hasSavedView;
    private static Vector3 _savedPivot;
    private static Quaternion _savedRotation;
    private static float _savedSize;
    private static bool _savedOrthographic;
    private static float _savedFieldOfView;

    static CSED_TowerDescentPreview()
    {
        SceneView.duringSceneGui += OnSceneGUI;
        Selection.selectionChanged += OnSelectionChanged;
        EditorApplication.playModeStateChanged += _ => StopPreview();
        AssemblyReloadEvents.beforeAssemblyReload += StopPreview;
    }

    private static void OnSelectionChanged()
    {
        CS_TowerDescentSAPoint selected = FindSelectedPoint();
        if (selected == _point) return;

        StopPreview();
        _point = selected;
    }

    private static CS_TowerDescentSAPoint FindSelectedPoint()
    {
        GameObject selected = Selection.activeGameObject;
        return selected != null ? selected.GetComponentInParent<CS_TowerDescentSAPoint>(true) : null;
    }

    // ========================================
    // シーンビューの窓
    // ========================================

    private static void OnSceneGUI(SceneView sceneView)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (_point == null) _point = FindSelectedPoint();
        if (_point == null) return;

        Handles.BeginGUI();
        GUILayout.BeginArea(new Rect(10f, sceneView.position.height - 150f, 300f, 120f), "降下のプレビュー", GUI.skin.window);

        if (_point.descentPath == null)
        {
            GUILayout.Label("DescentPath(軌道)が設定されていません");
        }
        else
        {
            bool previewing = GUILayout.Toggle(_isPreviewing, "カメラ視点");
            if (previewing != _isPreviewing)
            {
                if (previewing) StartPreview(sceneView);
                else StopPreview();
            }

            using (new EditorGUI.DisabledScope(!_isPreviewing))
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(_isPlaying ? "■" : "▶", GUILayout.Width(28f))) TogglePlay();
                float rate = GUILayout.HorizontalSlider(_timeRate, 0f, 1f);
                if (!Mathf.Approximately(rate, _timeRate))
                {
                    _timeRate = rate;
                    _isPlaying = false;
                }
                GUILayout.Label(_timeRate.ToString("0.00"), GUILayout.Width(34f));
                GUILayout.EndHorizontal();
                GUILayout.Label(_isPreviewing ? GetStatusText() : "オンにすると、降下カメラから見た絵になります");
            }
        }

        GUILayout.EndArea();
        Handles.EndGUI();

        if (_isPreviewing) UpdatePreview(sceneView);
    }

    private static void TogglePlay()
    {
        _isPlaying = !_isPlaying;
        if (_isPlaying && _timeRate >= 1f) _timeRate = 0f;
        _lastTime = EditorApplication.timeSinceStartup;
    }

    private static string GetStatusText()
    {
        if (!TryGetPlayerParts(out CS_PlayerTowerDescentFlight flight, out CS_PlayerTowerDescentCamera camera)) return "";

        Vector3 foot = GetFoot(flight, _timeRate);
        float height = foot.y - _point.standPosition.y;
        string state = height <= camera.returnHeight ? "(ここからいつものカメラへ戻る)" : "";
        return $"{_timeRate * flight.duration:0.00}秒 / 地面から{height:0.0}m {state}";
    }

    // ========================================
    // プレビュー
    // ========================================

    private static void StartPreview(SceneView sceneView)
    {
        if (!TryGetPlayerParts(out _, out _)) return;

        SaveView(sceneView);
        CreateModel();
        _isPreviewing = true;
        _timeRate = 0f;
        _isPlaying = false;
        EditorApplication.update += OnEditorUpdate;
    }

    private static void StopPreview()
    {
        EditorApplication.update -= OnEditorUpdate;
        _isPlaying = false;

        if (_model != null) Object.DestroyImmediate(_model);
        _model = null;
        if (AnimationMode.InAnimationMode()) AnimationMode.StopAnimationMode();

        if (_isPreviewing) RestoreView();
        _isPreviewing = false;
    }

    private static void OnEditorUpdate()
    {
        if (!_isPreviewing || !_isPlaying) return;
        if (!TryGetPlayerParts(out CS_PlayerTowerDescentFlight flight, out _)) return;

        double now = EditorApplication.timeSinceStartup;
        _timeRate = Mathf.Clamp01(_timeRate + (float)(now - _lastTime) / Mathf.Max(0.01f, flight.duration));
        _lastTime = now;
        if (_timeRate >= 1f) _isPlaying = false;
        SceneView.RepaintAll();
    }

    private static void UpdatePreview(SceneView sceneView)
    {
        if (_point == null || _point.descentPath == null) return;
        if (!TryGetPlayerParts(out CS_PlayerTowerDescentFlight flight, out CS_PlayerTowerDescentCamera camera)) return;

        Vector3 foot = GetFoot(flight, _timeRate);
        Vector3 direction = GetTravelDirection(flight, _timeRate);

        PlaceModel(foot, direction);

        if (!camera.TryGetPose(foot, direction, _point.standPosition.y, out Vector3 cameraPosition, out Quaternion cameraRotation)) return;

        sceneView.orthographic = false;
        SceneView.CameraSettings settings = sceneView.cameraSettings;
        settings.fieldOfView = camera.fieldOfView;
        sceneView.cameraSettings = settings;

        // シーンビューのカメラは「注視点(pivot)からcameraDistanceだけ後ろ」にあるので、カメラの位置から前へずらした所を注視点にする
        sceneView.LookAtDirect(cameraPosition, cameraRotation, 1f);
        sceneView.LookAtDirect(cameraPosition + cameraRotation * Vector3.forward * sceneView.cameraDistance, cameraRotation, 1f);
    }

    // 飛んだ時間の割合から、足元の位置(飛び始めは軌道の始まりとして計算する)
    private static Vector3 GetFoot(CS_PlayerTowerDescentFlight flight, float timeRate)
    {
        SplineContainer path = _point.descentPath;
        Vector3 start = path.EvaluatePosition(0f);
        return CS_PlayerTowerDescentFlight.EvaluateFootPosition(path, _point.standPosition, start, flight.EvaluateProgress(timeRate), flight.startBlend);
    }

    // 進む方(水平)。止まっている所では着地点の方
    private static Vector3 GetTravelDirection(CS_PlayerTowerDescentFlight flight, float timeRate)
    {
        SplineContainer path = _point.descentPath;
        Vector3 start = path.EvaluatePosition(0f);
        float t = flight.EvaluateProgress(timeRate);
        Vector3 before = CS_PlayerTowerDescentFlight.EvaluateFootPosition(path, _point.standPosition, start, Mathf.Clamp01(t - _directionStep), flight.startBlend);
        Vector3 after = CS_PlayerTowerDescentFlight.EvaluateFootPosition(path, _point.standPosition, start, Mathf.Clamp01(t + _directionStep), flight.startBlend);

        Vector3 horizontal = Vector3.ProjectOnPlane(after - before, Vector3.up);
        if (horizontal.sqrMagnitude < 0.0001f) horizontal = Vector3.ProjectOnPlane(_point.standPosition - start, Vector3.up);
        return horizontal.sqrMagnitude > 0.0001f ? horizontal.normalized : Vector3.forward;
    }

    // ========================================
    // モデル
    // ========================================

    private static void CreateModel()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(_playerPrefabPath);
        Animator source = prefab != null ? prefab.GetComponentInChildren<Animator>(true) : null;
        if (source == null) return;

        _footOffset = GetFootOffset(prefab);
        _modelOffset = prefab.transform.InverseTransformPoint(source.transform.position);
        _modelRotation = Quaternion.Inverse(prefab.transform.rotation) * source.transform.rotation;
        _fallingClip = FindClip(source.runtimeAnimatorController, _fallingClipName);

        _model = Object.Instantiate(source.gameObject);
        _model.name = "TowerDescentPreviewModel";
        foreach (Transform child in _model.GetComponentsInChildren<Transform>(true)) child.gameObject.hideFlags = HideFlags.HideAndDontSave;

        if (_fallingClip != null && !AnimationMode.InAnimationMode()) AnimationMode.StartAnimationMode();
    }

    private static void PlaceModel(Vector3 foot, Vector3 direction)
    {
        if (_model == null) return;

        // モーションの姿勢を写してから、位置・向きを決める(モーションがルートを動かしても、置く位置は変わらない)
        if (_fallingClip != null && AnimationMode.InAnimationMode())
        {
            float time = _timeRate * GetFlightDuration() % Mathf.Max(0.01f, _fallingClip.length);
            AnimationMode.BeginSampling();
            AnimationMode.SampleAnimationClip(_model, _fallingClip, time);
            AnimationMode.EndSampling();
        }

        Quaternion rotation = Quaternion.LookRotation(direction, Vector3.up);
        Vector3 playerPosition = foot + Vector3.up * _footOffset;
        _model.transform.SetPositionAndRotation(playerPosition + rotation * _modelOffset, rotation * _modelRotation);
    }

    private static float GetFlightDuration()
    {
        return TryGetPlayerParts(out CS_PlayerTowerDescentFlight flight, out _) ? flight.duration : 1f;
    }

    private static AnimationClip FindClip(RuntimeAnimatorController controller, string clipName)
    {
        if (controller == null) return null;

        foreach (AnimationClip clip in controller.animationClips)
        {
            if (clip != null && clip.name == clipName) return clip;
        }
        return null;
    }

    // プレイヤーの位置(体の中心)から足元までの高さ(Prefabのままでは当たり判定の大きさが取れないので、Capsuleの形から求める)
    private static float GetFootOffset(GameObject prefab)
    {
        if (prefab.TryGetComponent(out CapsuleCollider capsule)) return capsule.height * 0.5f - capsule.center.y;
        return 0f;
    }

    private static bool TryGetPlayerParts(out CS_PlayerTowerDescentFlight flight, out CS_PlayerTowerDescentCamera camera)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(_playerPrefabPath);
        flight = prefab != null ? prefab.GetComponent<CS_PlayerTowerDescentFlight>() : null;
        camera = prefab != null ? prefab.GetComponent<CS_PlayerTowerDescentCamera>() : null;
        return flight != null && camera != null;
    }

    // ========================================
    // シーンビューのカメラを保存・元に戻す
    // ========================================

    private static void SaveView(SceneView sceneView)
    {
        _savedPivot = sceneView.pivot;
        _savedRotation = sceneView.rotation;
        _savedSize = sceneView.size;
        _savedOrthographic = sceneView.orthographic;
        _savedFieldOfView = sceneView.cameraSettings.fieldOfView;
        _hasSavedView = true;
    }

    private static void RestoreView()
    {
        SceneView sceneView = SceneView.lastActiveSceneView;
        if (!_hasSavedView || sceneView == null) return;

        SceneView.CameraSettings settings = sceneView.cameraSettings;
        settings.fieldOfView = _savedFieldOfView;
        sceneView.cameraSettings = settings;
        sceneView.orthographic = _savedOrthographic;
        sceneView.LookAtDirect(_savedPivot, _savedRotation, _savedSize);
        _hasSavedView = false;
        sceneView.Repaint();
    }
}
