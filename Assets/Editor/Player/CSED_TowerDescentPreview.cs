using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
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
 * ・「カメラを動かす」をオンにすると、シーンビューは自由に動かせるままにして、その時間の降下カメラの位置・見る所にハンドルを出す
 *   ドラッグすると、Player.prefabのCS_PlayerTowerDescentCameraの_cameraOffset・_lookOffsetを書き換える(SerializedObjectで書くのでCtrl+Zで戻せる)
 *   カメラは着地点の高さ + Ground Clearanceより下へは行かないので、そこより下へ動かしたカメラは、ハンドルの位置と映る位置がずれる
 * ・進む方は、ゲームと同じくCS_PlayerTowerDescentFlight.GetTravelDirection(飛び始めから着地点への水平の向き。途中で変わらない)
 * ・固定カメラ(降下ポイントのfixedCamera。子の「DescentCamera」)がある時は、カメラ視点をその固定カメラからの絵にする
 *   通り過ぎる時は、ゲームと同じ計算(CS_PlayerTowerDescentCamera.FindPassRate。軌道を細かく区切って一番近づく時)で求める。その後の揺れも同じ関数(GetShake)で出す
 *   「カメラを動かす」の時は、固定カメラの映る範囲の枠だけ出す(固定カメラはいつもの移動・回転ツールで動かす)
 *   「固定カメラを作る」で、今のプレビューのカメラの位置・向きに「DescentCamera」を子として作る(Undoで消せる)
 * ・再生は「ループ」で最後から始めに戻って繰り返す。速さは0.5x・1x・2xから選ぶ(どちらもUnityを再起動するまで覚えておく)
 * ・複製はHideAndDontSave(Hierarchyに出ず、シーン・Prefabに保存されない)
 * ・モーションはAnimatorのFallingの状態のSpeed・Cycle Offsetに合わせる(今はSpeed 0で、Cycle Offsetのポーズで止まる)
 * ・モーションはAnimationModeで姿勢を写すだけ(Animatorは動かさない)。オフにするとAnimationModeを止める
 */
// ========================================

[InitializeOnLoad]
public static class CSED_TowerDescentPreview
{
    private const string _playerPrefabPath = "Assets/Programmer/Prefab/Entity/Player/Player.prefab";
    private const string _fallingClipName = "Falling";
    private const float _frustumLength = 1.5f;      // 「カメラを動かす」で出す、映る範囲の枠の長さ(m)
    private const float _fixedFrustumLength = 4f;   // 固定カメラの映る範囲の枠の長さ(m)

    private static CS_TowerDescentSAPoint _point;   // プレビューしている降下用SAポイント
    private static bool _isPreviewing;
    private static float _timeRate;                  // 飛んだ時間の割合(0〜1)
    private static bool _isPlaying;                  // 再生ボタンで時間を進めているか
    private static bool _isEditingCamera;            // 「カメラを動かす」: シーンビューを自由にして、カメラの位置・見る所のハンドルを出しているか
    private static bool _isLooping;                  // 最後まで行ったら始めに戻って繰り返すか(プレビューを閉じても覚えておく)
    private static float _playSpeed = 1f;            // 再生の速さ(倍。プレビューを閉じても覚えておく)
    private static readonly float[] _playSpeeds = { 0.5f, 1f, 2f };
    private static double _lastTime;

    private static GameObject _model;                // プレビュー用のモデルの複製
    private static AnimationClip _fallingClip;
    private static AnimatorState _fallingState;      // AnimatorのFallingの状態(SpeedとCycle Offsetをゲームと同じに使う。Speed 0ならポーズで止まる)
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
        GUILayout.BeginArea(new Rect(10f, sceneView.position.height - 238f, 300f, 208f), "降下のプレビュー", GUI.skin.window);

        if (_point.descentPath == null)
        {
            GUILayout.Label("DescentPath(軌道)が設定されていません");
        }
        else
        {
            DrawFixedCameraRow(sceneView);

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

                // ループ・速さ
                GUILayout.BeginHorizontal();
                _isLooping = GUILayout.Toggle(_isLooping, "ループ", GUILayout.Width(60f));
                foreach (float speed in _playSpeeds)
                {
                    bool selected = Mathf.Approximately(_playSpeed, speed);
                    if (GUILayout.Toggle(selected, $"{speed:0.#}x", EditorStyles.miniButton, GUILayout.Width(40f)) && !selected) _playSpeed = speed;
                }
                GUILayout.EndHorizontal();

                bool editing = GUILayout.Toggle(_isEditingCamera, "カメラを動かす(ハンドルで位置・見る所を変える)");
                if (editing != _isEditingCamera) SetEditingCamera(sceneView, editing);

                GUILayout.Label(_isPreviewing ? GetStatusText() : "オンにすると、降下カメラから見た絵になります");
            }
        }

        GUILayout.EndArea();
        Handles.EndGUI();

        if (_isPreviewing) UpdatePreview(sceneView);
        else DrawFixedCameraFrustum();
    }

    // 固定カメラの行: 無ければ「固定カメラを作る」、あれば「選ぶ」
    private static void DrawFixedCameraRow(SceneView sceneView)
    {
        Transform fixedCamera = _point.fixedCamera;
        GUILayout.BeginHorizontal();
        if (fixedCamera == null)
        {
            GUILayout.Label("カメラ: 付いて落ちる");
            if (GUILayout.Button("固定カメラを作る", GUILayout.Width(110f))) CreateFixedCamera(sceneView);
        }
        else
        {
            GUILayout.Label($"カメラ: 固定({fixedCamera.name})");
            if (GUILayout.Button("選ぶ", GUILayout.Width(50f))) Selection.activeGameObject = fixedCamera.gameObject;
        }
        GUILayout.EndHorizontal();
    }

    // 今のプレビューのカメラ(カメラ視点でなければシーンビューのカメラ)の位置・向きに、固定カメラを子として作る
    private static void CreateFixedCamera(SceneView sceneView)
    {
        Transform cameraTransform = sceneView.camera != null ? sceneView.camera.transform : null;
        Vector3 position = cameraTransform != null ? cameraTransform.position : _point.transform.position;
        Quaternion rotation = cameraTransform != null ? cameraTransform.rotation : _point.transform.rotation;

        GameObject cameraObject = new GameObject(CS_TowerDescentSAPoint.fixedCameraName);
        StageUtility.PlaceGameObjectInCurrentStage(cameraObject);   // Prefabモードなら、その中に作る
        Undo.RegisterCreatedObjectUndo(cameraObject, "固定カメラを作る");
        Undo.SetTransformParent(cameraObject.transform, _point.transform, "固定カメラを作る");
        cameraObject.transform.SetPositionAndRotation(position, rotation);

        SerializedObject serialized = new SerializedObject(_point);
        serialized.FindProperty("_fixedCamera").objectReferenceValue = cameraObject.transform;
        serialized.ApplyModifiedProperties();
    }

    // 固定カメラの映る範囲の枠(置いた向きのまま)
    private static void DrawFixedCameraFrustum()
    {
        Transform fixedCamera = _point.fixedCamera;
        if (fixedCamera == null || !TryGetPlayerParts(out _, out CS_PlayerTowerDescentCamera camera)) return;

        DrawFrustum(fixedCamera.position, fixedCamera.rotation, camera.fieldOfView, _fixedFrustumLength);
        Handles.Label(fixedCamera.position, " 固定カメラ");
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
        string state;
        if (_point.fixedCamera != null)
        {
            float sincePass = GetSincePass(flight, camera, _timeRate);
            state = sincePass < 0f ? "" : sincePass >= camera.fixedReturnDelay ? "(戻り始める)" : "(通り過ぎた・揺れ)";
        }
        else
        {
            state = TryGetWidePose(flight, camera, foot, GetTravelDirection(flight, _timeRate), out _, out _) ? "(引きの絵)" : "(後ろの斜め上から付いて落ちる)";
        }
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

    // 「カメラを動かす」の切り替え。オンでシーンビューを元の位置へ戻して自由にし、オフで今の位置を覚えてからカメラ視点へ戻す
    private static void SetEditingCamera(SceneView sceneView, bool editing)
    {
        _isEditingCamera = editing;
        if (editing) RestoreView();
        else SaveView(sceneView);
    }

    private static void StopPreview()
    {
        EditorApplication.update -= OnEditorUpdate;
        _isPlaying = false;
        bool wasEditing = _isEditingCamera;
        _isEditingCamera = false;

        if (_model != null) Object.DestroyImmediate(_model);
        _model = null;
        if (AnimationMode.InAnimationMode()) AnimationMode.StopAnimationMode();

        if (_isPreviewing && !wasEditing) RestoreView();
        _isPreviewing = false;
    }

    private static void OnEditorUpdate()
    {
        if (!_isPreviewing || !_isPlaying) return;
        if (!TryGetPlayerParts(out CS_PlayerTowerDescentFlight flight, out _)) return;

        double now = EditorApplication.timeSinceStartup;
        float next = _timeRate + (float)(now - _lastTime) * _playSpeed / Mathf.Max(0.01f, flight.duration);
        _lastTime = now;
        if (next < 1f) _timeRate = next;
        else if (_isLooping) _timeRate = next % 1f;   // 最後まで行ったら始めに戻る
        else
        {
            _timeRate = 1f;
            _isPlaying = false;
        }
        SceneView.RepaintAll();
    }

    private static void UpdatePreview(SceneView sceneView)
    {
        if (_point == null || _point.descentPath == null) return;
        if (!TryGetPlayerParts(out CS_PlayerTowerDescentFlight flight, out CS_PlayerTowerDescentCamera camera)) return;

        Vector3 foot = GetFoot(flight, _timeRate);
        Vector3 direction = GetTravelDirection(flight, _timeRate);

        PlaceModel(foot, direction);

        Transform fixedCamera = _point.fixedCamera;
        if (_isEditingCamera)
        {
            if (fixedCamera != null) DrawFixedCameraFrustum();
            else DrawCameraHandles(camera, foot, direction);
            return;
        }

        Vector3 cameraPosition;
        Quaternion cameraRotation;
        float fieldOfView = camera.fieldOfView;
        if (fixedCamera != null)
        {
            camera.TryGetFixedPose(fixedCamera, foot, direction, GetSincePass(flight, camera, _timeRate), out cameraPosition, out cameraRotation);
        }
        else if (TryGetWidePose(flight, camera, foot, direction, out cameraPosition, out cameraRotation))
        {
            fieldOfView = camera.wideFieldOfView;
        }
        else if (!camera.TryGetPose(foot, direction, _point.standPosition.y, out cameraPosition, out cameraRotation))
        {
            return;
        }

        sceneView.orthographic = false;
        SceneView.CameraSettings settings = sceneView.cameraSettings;
        settings.fieldOfView = fieldOfView;
        sceneView.cameraSettings = settings;

        // シーンビューのカメラは「注視点(pivot)からcameraDistanceだけ後ろ」にあるので、カメラの位置から前へずらした所を注視点にする
        sceneView.LookAtDirect(cameraPosition, cameraRotation, 1f);
        sceneView.LookAtDirect(cameraPosition + cameraRotation * Vector3.forward * sceneView.cameraDistance, cameraRotation, 1f);
    }

    // 引きの絵: ギロが引きの絵のカメラの前を通り過ぎるまでは、そのカメラから見た絵にする(ゲームと同じ計算。GetWideCameraPosition・FindWidePassRate)
    private static bool TryGetWidePose(CS_PlayerTowerDescentFlight flight, CS_PlayerTowerDescentCamera camera, Vector3 foot, Vector3 direction, out Vector3 position, out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;
        if (!camera.useWideShot) return false;

        Vector3 widePosition = camera.GetWideCameraPosition(GetFoot(flight, 0f), rate => GetFoot(flight, rate), direction);
        if (_timeRate >= camera.FindWidePassRate(rate => GetFoot(flight, rate), widePosition, direction)) return false;

        position = widePosition;
        rotation = camera.GetWideRotation(widePosition, foot, direction, Quaternion.identity);
        return true;
    }

    // 飛んだ時間の割合から、足元の位置(飛び始めは軌道の始まりとして計算する)
    private static Vector3 GetFoot(CS_PlayerTowerDescentFlight flight, float timeRate)
    {
        SplineContainer path = _point.descentPath;
        Vector3 start = path.EvaluatePosition(0f);
        return CS_PlayerTowerDescentFlight.EvaluateFootPosition(path, _point.standPosition, start, flight.EvaluateProgress(timeRate), flight.startBlend);
    }

    // 進む方(水平)。ゲームと同じく、飛び始め(軌道の始まり)から着地点への向きで、途中で変わらない
    private static Vector3 GetTravelDirection(CS_PlayerTowerDescentFlight flight, float timeRate)
    {
        Vector3 start = _point.descentPath.EvaluatePosition(0f);
        return CS_PlayerTowerDescentFlight.GetTravelDirection(start, _point.standPosition, _point.transform.forward);
    }

    // 固定カメラ: timeRateの時の、通り過ぎてからの時間(秒。負なら通り過ぎていない)。ゲームと同じ計算(FindPassRate)で求める
    private static float GetSincePass(CS_PlayerTowerDescentFlight flight, CS_PlayerTowerDescentCamera camera, float timeRate)
    {
        Transform fixedCamera = _point.fixedCamera;
        if (fixedCamera == null) return -1f;

        float passRate = camera.FindPassRate(rate => GetFoot(flight, rate), fixedCamera.position, GetTravelDirection(flight, 0f));
        return timeRate >= passRate ? (timeRate - passRate) * flight.duration : -1f;
    }

    // ========================================
    // カメラを動かす(ハンドル)
    // ========================================

    // 降下カメラの位置・見る所にハンドルを出し、動かしたらPlayer.prefabの値を書き換える
    private static void DrawCameraHandles(CS_PlayerTowerDescentCamera camera, Vector3 foot, Vector3 direction)
    {
        Quaternion frame = CS_PlayerTowerDescentCamera.GetFrame(direction);
        Vector3 cameraPosition = foot + frame * camera.cameraOffset;
        Vector3 lookPosition = foot + frame * camera.lookOffset;

        // 映る範囲の枠(実際の位置・向き。地面より下へは行かないので、ハンドルとずれることがある)
        if (camera.TryGetPose(foot, direction, _point.standPosition.y, out Vector3 posePosition, out Quaternion poseRotation))
        {
            DrawFrustum(posePosition, poseRotation, camera.fieldOfView, _frustumLength);
        }

        Handles.color = Color.yellow;
        Handles.DrawDottedLine(cameraPosition, lookPosition, 4f);
        Handles.SphereHandleCap(0, lookPosition, Quaternion.identity, HandleUtility.GetHandleSize(lookPosition) * 0.15f, EventType.Repaint);
        Handles.Label(cameraPosition, " カメラ");
        Handles.Label(lookPosition, " 見る所");

        EditorGUI.BeginChangeCheck();
        Vector3 newCamera = Handles.PositionHandle(cameraPosition, frame);
        Vector3 newLook = Handles.PositionHandle(lookPosition, frame);
        if (!EditorGUI.EndChangeCheck()) return;

        Quaternion inverse = Quaternion.Inverse(frame);
        SerializedObject serialized = new SerializedObject(camera);
        serialized.FindProperty("_cameraOffset").vector3Value = inverse * (newCamera - foot);
        serialized.FindProperty("_lookOffset").vector3Value = inverse * (newLook - foot);
        serialized.ApplyModifiedProperties();
    }

    // 映る範囲の枠(四角すい)を描く
    private static void DrawFrustum(Vector3 position, Quaternion rotation, float fieldOfView, float length)
    {
        float aspect = SceneView.lastActiveSceneView != null && SceneView.lastActiveSceneView.camera != null ? SceneView.lastActiveSceneView.camera.aspect : 16f / 9f;
        float halfHeight = Mathf.Tan(fieldOfView * 0.5f * Mathf.Deg2Rad) * length;
        float halfWidth = halfHeight * aspect;

        Vector3 center = position + rotation * Vector3.forward * length;
        Vector3 right = rotation * Vector3.right * halfWidth;
        Vector3 up = rotation * Vector3.up * halfHeight;
        Vector3[] corners = { center + up - right, center + up + right, center - up + right, center - up - right };

        Handles.color = Color.cyan;
        for (int i = 0; i < corners.Length; i++)
        {
            Handles.DrawLine(position, corners[i]);
            Handles.DrawLine(corners[i], corners[(i + 1) % corners.Length]);
        }
        // 画面の上の辺を太くする(どちらが上か分かるように)
        Handles.DrawLine(corners[0], corners[1], 3f);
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
        _fallingState = FindState(source.runtimeAnimatorController as AnimatorController, _fallingClipName);

        _model = Object.Instantiate(source.gameObject);
        _model.name = "TowerDescentPreviewModel";
        foreach (Transform child in _model.GetComponentsInChildren<Transform>(true)) child.gameObject.hideFlags = HideFlags.HideAndDontSave;
        // 今開いている所(Prefabモードならその中)に置く。シーンに置くと、Prefabモードのシーンビューには映らない(保存はされない)
        StageUtility.PlaceGameObjectInCurrentStage(_model);

        if (_fallingClip != null && !AnimationMode.InAnimationMode()) AnimationMode.StartAnimationMode();
    }

    private static void PlaceModel(Vector3 foot, Vector3 direction)
    {
        if (_model == null) return;

        // モーションの姿勢を写してから、位置・向きを決める(モーションがルートを動かしても、置く位置は変わらない)
        if (_fallingClip != null && AnimationMode.InAnimationMode())
        {
            // ゲームと同じく、Fallingの状態のCycle Offsetから始めてSpeed倍で進める(Speed 0ならCycle Offsetのポーズで止まる)
            float length = Mathf.Max(0.01f, _fallingClip.length);
            float speed = _fallingState != null ? _fallingState.speed : 1f;
            float offset = _fallingState != null ? _fallingState.cycleOffset : 0f;
            float time = Mathf.Repeat(offset * length + _timeRate * GetFlightDuration() * speed, length);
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

    private static AnimatorState FindState(AnimatorController controller, string stateName)
    {
        if (controller == null) return null;

        foreach (AnimatorControllerLayer layer in controller.layers)
        {
            foreach (ChildAnimatorState child in layer.stateMachine.states)
            {
                if (child.state != null && child.state.name == stateName) return child.state;
            }
        }
        return null;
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
