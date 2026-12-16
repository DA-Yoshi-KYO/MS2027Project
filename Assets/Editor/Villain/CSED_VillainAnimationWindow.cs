using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using Action = CS_VillainAnimationPreview.PreviewAction;

/*
 * 悪人のモーションを調整するウィンドウ
 * メニューの「Tools → Villain → アニメーション調整」で開く
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・検証用シーン(VillainAnimationTest)を再生しながら、動作をボタンで出して調整する
 * ・調整中の値はこのウィンドウだけが持ち、「保存」を押すまでファイルは変わらない
 *   試す時は、ファイルから読み込んだAnimator Controllerの複製(_working)へ値を入れて、シーンのモデルに使わせる
 * ・「保存」で書き込む先
 *   モーション・再生速度・切り替わりの時間 : VillainAnimator.controller
 *   攻撃の位置・吹き飛びの時間             : Villain.prefab の CS_VillainVisual
 *   消えるまでの時間                       : Villain.prefab の CS_VillainHealth
 * ・移動の速さ・攻撃の間隔などは、再生するたびにVillain.prefabとステータスのデータから読む(このウィンドウでは変えない)
 * ・Villain_SoloはVillain.prefabのVariantなので、同じ値になる。VillainBossは別のControllerなので変わらない
 */
// ========================================

public class CSED_VillainAnimationWindow : EditorWindow
{
    private const string _scenePath = "Assets/Programmer/Scene/Test/ObjectTest/VillainAnimationTest.unity";
    private const int _actionColumns = 5;

    // Stateごとの調整する値
    [Serializable]
    private class StateTuning
    {
        public string stateName;
        public AnimationClip clip;
        public float speed = 1f;
        public bool usesAttackTime;   // 再生位置をコードが決める(再生速度は効かない)
        public bool hasEnter;
        public float enterTime;       // この動作へ切り替わる時間(秒)
        public bool hasExit;
        public float exitTime;        // 移動へ戻る時の、切り替わる時間(秒)
        public bool hasExitPoint;
        public float exitPoint;       // モーションのどこまで見せて戻るか(0〜1)
    }

    // 移動(BlendTree)の1方向ごとの値
    [Serializable]
    private class MoveTuning
    {
        public Vector2 position;
        public bool isMirror;
        public AnimationClip clip;
        public float speed = 1f;
    }

    private static readonly Dictionary<string, string> _stateLabels = new Dictionary<string, string>
    {
        { CSED_VillainAnimatorSetup.idle, "待機" },
        { CSED_VillainAnimatorSetup.charge, "攻撃の溜め" },
        { CSED_VillainAnimatorSetup.attack, "攻撃" },
        { CSED_VillainAnimatorSetup.hit, "被弾" },
        { CSED_VillainAnimatorSetup.blow, "吹き飛び(奇襲)" },
        { CSED_VillainAnimatorSetup.death, "死亡" },
        { CSED_VillainAnimatorSetup.crimeKick, "犯罪: 蹴る" },
        { CSED_VillainAnimatorSetup.crimeTamper, "犯罪: いじる" },
        { CSED_VillainAnimatorSetup.crimePickUp, "犯罪: 拾う" },
        { CSED_VillainAnimatorSetup.crimePutDown, "犯罪: 置く" },
    };

    private static readonly (Action action, string label)[] _actions =
    {
        (Action.Move, "移動"), (Action.Attack, "攻撃"), (Action.Hit, "被弾"), (Action.Blow, "吹き飛び"), (Action.Dead, "死亡"),
        (Action.AmbushDefeat, "奇襲で撃退"), (Action.Kick, "蹴る"), (Action.Tamper, "いじる"), (Action.PickUp, "拾う"), (Action.PutDown, "置く"),
    };

    // ゲームと同じ速さで進む動作
    private static readonly (Action action, string label)[] _travelActions =
    {
        (Action.Patrol, "巡回"), (Action.Chase, "追跡"), (Action.SurroundLeft, "横歩き(左)"), (Action.SurroundRight, "横歩き(右)"),
        (Action.ApproachAttack, "近づいて攻撃"),
    };

    private static readonly (string label, float yaw)[] _cameraYaws = { ("正面", 180f), ("横", 90f), ("斜め", 135f), ("後ろ", 0f) };

    private static readonly (string label, Vector2 move)[] _moves =
    {
        ("待機", Vector2.zero), ("歩き", new Vector2(0f, 0.5f)), ("走り", new Vector2(0f, 1f)), ("後退", new Vector2(0f, -1f)),
        ("左", new Vector2(-1f, 0f)), ("右", new Vector2(1f, 0f)),
    };

    // 再生の開始・停止をしても、調整中の値を残す
    [SerializeField] private List<StateTuning> _states = new List<StateTuning>();
    [SerializeField] private List<MoveTuning> _moveTunings = new List<MoveTuning>();
    [SerializeField] private CS_VillainAnimationPreview.Timing _timing;
    [SerializeField] private bool _hasUnsaved;
    [SerializeField] private Vector2 _scroll;

    private CS_VillainAnimationPreview _preview;
    private AnimatorController _working;   // 試すための、ファイルに保存しない複製
    private UnityEngine.Object[] _workingAssets = Array.Empty<UnityEngine.Object>();   // 複製に含まれる物(Stateなど)全部
    private readonly List<AnimationClip> _clips = new List<AnimationClip>();
    private string[] _clipNames;

    [MenuItem("Tools/Villain/アニメーション調整")]
    private static void Open()
    {
        GetWindow<CSED_VillainAnimationWindow>("悪人アニメーション調整").minSize = new Vector2(420f, 400f);
    }

    private void OnEnable()
    {
        LoadClips();
        // 未保存の変更が無ければ、開くたびに最新のファイルの値にする
        if (!_hasUnsaved) LoadFromAssets();
    }

    private void OnDisable()
    {
        ReleaseWorking();
    }

    // 再生位置の表示を更新する
    private void Update()
    {
        if (Application.isPlaying) Repaint();
    }

    private void OnGUI()
    {
        DrawToolbar();
        _scroll = EditorGUILayout.BeginScrollView(_scroll);
        DrawPreview();
        DrawMissingStates();

        EditorGUI.BeginChangeCheck();
        DrawTiming();
        bool isTimingChanged = EditorGUI.EndChangeCheck();

        EditorGUI.BeginChangeCheck();
        DrawStates();
        DrawMoveTunings();
        bool isControllerChanged = EditorGUI.EndChangeCheck();
        EditorGUILayout.EndScrollView();

        if (isTimingChanged || isControllerChanged) _hasUnsaved = true;
        if (_preview == null) return;

        _preview.timing = _timing;
        if (isControllerChanged) ApplyToPreview();
    }

    private void DrawToolbar()
    {
        using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
        {
            GUILayout.Label(_hasUnsaved ? "未保存の変更があります" : "保存済み", EditorStyles.miniLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("保存した値に戻す", EditorStyles.toolbarButton) &&
                (!_hasUnsaved || EditorUtility.DisplayDialog("悪人アニメーション調整", "未保存の変更を捨てて、保存した値に戻しますか?", "戻す", "やめる")))
            {
                LoadFromAssets();
                ApplyToPreview();
            }
            using (new EditorGUI.DisabledScope(!_hasUnsaved))
            {
                if (GUILayout.Button("保存", EditorStyles.toolbarButton, GUILayout.Width(60f))) Save();
            }
        }
    }

    // ========================================
    // 再生
    // ========================================

    private void DrawPreview()
    {
        EditorGUILayout.LabelField("動作を見る", EditorStyles.boldLabel);
        if (!FindPreview())
        {
            EditorGUILayout.HelpBox("検証用シーンを再生すると、ここに動作のボタンが出ます", MessageType.Info);
            using (new EditorGUI.DisabledScope(Application.isPlaying))
            {
                if (GUILayout.Button("検証用シーンを開いて再生", GUILayout.Height(28f))) OpenAndPlay();
            }
            return;
        }

        EditorGUILayout.LabelField("ゲームと同じ速さで動かす", EditorStyles.miniBoldLabel);
        DrawActionButtons(_travelActions);
        EditorGUILayout.LabelField("その場で動作だけを見る", EditorStyles.miniBoldLabel);
        DrawActionButtons(_actions);

        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUILayout.PrefixLabel("移動の向き");
            foreach ((string label, Vector2 move) in _moves)
            {
                if (!GUILayout.Button(label, EditorStyles.miniButton)) continue;

                _preview.move = move;
                if (_preview.action != Action.Move) _preview.Play(Action.Move);
            }
        }
        using (new EditorGUI.DisabledScope(_preview.action != Action.Move))
        {
            Vector2 current = _preview.move;
            current.x = EditorGUILayout.Slider("左右(右が+)", current.x, -1.5f, 1.5f);
            current.y = EditorGUILayout.Slider("前後(前が+)", current.y, -1.5f, 1.5f);
            _preview.move = current;
        }

        _preview.playSpeed = EditorGUILayout.Slider(new GUIContent("再生の速さ", "確認用。保存されない"), _preview.playSpeed, 0.05f, 2f);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(_preview.isPaused ? "再開" : "一時停止")) _preview.isPaused = !_preview.isPaused;
            if (GUILayout.Button("1コマ進める")) _preview.Step();
            if (GUILayout.Button("最初から")) _preview.Play(_preview.action);
        }
        using (new EditorGUILayout.HorizontalScope())
        {
            _preview.isRepeating = EditorGUILayout.ToggleLeft("繰り返す", _preview.isRepeating, GUILayout.Width(80f));
            _preview.repeatInterval = EditorGUILayout.Slider(_preview.repeatInterval, 0.5f, 10f);
            GUILayout.Label("秒ごと", GUILayout.Width(40f));
        }
        _preview.hidesOnDespawn = EditorGUILayout.ToggleLeft("死亡の時、ゲームと同じ時間でモデルを消す", _preview.hidesOnDespawn);
        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUILayout.PrefixLabel("カメラ");
            foreach ((string label, float yaw) in _cameraYaws)
            {
                if (GUILayout.Button(label, EditorStyles.miniButton)) _preview.cameraYaw = yaw;
            }
        }
        _preview.cameraYaw = EditorGUILayout.Slider(new GUIContent("カメラの向き", "悪人の向き基準。Gameビューで右ドラッグしても回せる"), _preview.cameraYaw, 0f, 360f);
        _preview.cameraPitch = EditorGUILayout.Slider(new GUIContent("カメラの上下", "+で上から見下ろす。Gameビューで右ドラッグしても回せる"),
            _preview.cameraPitch, CS_VillainAnimationPreview.minCameraPitch, CS_VillainAnimationPreview.maxCameraPitch);
        _preview.cameraDistance = EditorGUILayout.Slider(new GUIContent("カメラの距離", "Gameビューでホイールを回しても変えられる"),
            _preview.cameraDistance, CS_VillainAnimationPreview.minCameraDistance, CS_VillainAnimationPreview.maxCameraDistance);
        EditorGUILayout.HelpBox(GetStateInfo(), MessageType.None);
    }

    private void DrawActionButtons((Action action, string label)[] actions)
    {
        EditorGUILayout.BeginHorizontal();
        for (int i = 0; i < actions.Length; i++)
        {
            if (i > 0 && i % _actionColumns == 0)
            {
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.BeginHorizontal();
            }
            GUI.backgroundColor = _preview.action == actions[i].action ? Color.cyan : Color.white;
            if (GUILayout.Button(actions[i].label, GUILayout.Height(24f))) _preview.Play(actions[i].action);
        }
        GUI.backgroundColor = Color.white;
        EditorGUILayout.EndHorizontal();
    }

    private string GetStateInfo()
    {
        Animator animator = _preview.animator;
        if (animator == null || animator.runtimeAnimatorController == null) return "-";

        AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
        string label = info.IsName(CSED_VillainAnimatorSetup.locomotion) ? "移動" : "-";
        foreach (KeyValuePair<string, string> pair in _stateLabels)
        {
            if (info.IsName(pair.Key)) label = pair.Value;
        }
        string transition = animator.IsInTransition(0) ? "(切り替わり中)" : "";
        return $"今の状態: {label}{transition}   モーションの位置: {info.normalizedTime:0.00}   動作を始めてから: {_preview.elapsed:0.00}秒";
    }

    private bool FindPreview()
    {
        if (!Application.isPlaying)
        {
            _preview = null;
            return false;
        }
        if (_preview != null) return true;

        _preview = FindFirstObjectByType<CS_VillainAnimationPreview>();
        if (_preview == null || _preview.animator == null)
        {
            _preview = null;
            return false;
        }

        ReadGameTiming();
        _preview.timing = _timing;
        _preview.pace = ReadGamePace();
        ApplyToPreview();
        return true;
    }

    private static void OpenAndPlay()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        EditorSceneManager.OpenScene(_scenePath);
        EditorApplication.isPlaying = true;
    }

    // 調整中の値を入れた複製を作り、シーンのモデルに使わせる
    private void ApplyToPreview()
    {
        if (_preview == null) return;

        // 動いている途中から続けられるよう、新しい複製に差し替えてから、古い複製を消す
        UnityEngine.Object[] oldAssets = _workingAssets;
        _workingAssets = UnityEditorInternal.InternalEditorUtility.LoadSerializedFileAndForget(CSED_VillainAnimatorSetup.controllerPath);
        _working = null;
        foreach (UnityEngine.Object asset in _workingAssets)
        {
            asset.hideFlags = HideFlags.HideAndDontSave;
            if (asset is AnimatorController controller) _working = controller;
        }
        if (_working != null)
        {
            WriteTo(_working);
            _preview.SetController(_working);
        }
        DestroyAssets(oldAssets);
    }

    private void ReleaseWorking()
    {
        if (_working == null) return;

        if (_preview != null && _preview.animator != null) _preview.animator.runtimeAnimatorController = null;
        DestroyAssets(_workingAssets);
        _workingAssets = Array.Empty<UnityEngine.Object>();
        _working = null;
    }

    private static void DestroyAssets(UnityEngine.Object[] assets)
    {
        foreach (UnityEngine.Object asset in assets)
        {
            if (asset != null) DestroyImmediate(asset);
        }
    }

    // ========================================
    // 調整
    // ========================================

    private void DrawMissingStates()
    {
        List<string> missing = new List<string>();
        foreach (string stateName in CSED_VillainAnimatorSetup.stateNames)
        {
            if (_states.Find(state => state.stateName == stateName) == null) missing.Add(_stateLabels[stateName]);
        }
        if (missing.Count == 0) return;

        EditorGUILayout.HelpBox("VillainAnimatorに無い動作: " + string.Join("、", missing), MessageType.Warning);
        bool isClicked;
        using (new EditorGUI.DisabledScope(_hasUnsaved))
        {
            isClicked = GUILayout.Button(_hasUnsaved ? "足りない動作を追加(先に保存してください)" : "足りない動作を追加");
        }
        if (!isClicked) return;

        CSED_VillainAnimatorSetup.AddMissingStates();
        LoadFromAssets();
        ApplyToPreview();
        GUIUtility.ExitGUI();
    }

    private void DrawTiming()
    {
        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField("時間の調整", EditorStyles.boldLabel);
        _timing.windupTime = EditorGUILayout.Slider(new GUIContent("攻撃: 腕を引く位置", "モーション全体を1とした位置。溜めの終わりにここで止まる"), _timing.windupTime, 0f, 1f);
        _timing.strikeTime = EditorGUILayout.Slider(new GUIContent("攻撃: 腕を伸ばす位置", "モーション全体を1とした位置。攻撃判定が出ている間はここで止まる"), _timing.strikeTime, 0f, 1f);
        _timing.strikeDuration = EditorGUILayout.Slider(new GUIContent("攻撃: 腕を伸ばす時間(秒)", "攻撃判定が出てから、腕が伸び切るまでの時間"), _timing.strikeDuration, 0f, 1f);
        _timing.blowDuration = EditorGUILayout.Slider(new GUIContent("吹き飛びの時間(秒)", "奇襲が当たってから、吹き飛びのモーションを見せる時間。過ぎると移動へ戻る(倒した時は戻らず、倒れたまま消える)"), _timing.blowDuration, 0f, 5f);
        _timing.despawnDelay = EditorGUILayout.Slider(new GUIContent("消えるまでの時間(秒)", "撃退されてから消えるまでの時間"), _timing.despawnDelay, 0f, 5f);
        EditorGUILayout.HelpBox($"溜め {_timing.chargeTime:0.##}秒・攻撃判定 {_timing.hitActiveTime:0.##}秒(ゲームの難しさに関わるので、ここでは変えられません)", MessageType.None);

        DrawDespawnWarning(CSED_VillainAnimatorSetup.death, "死亡");
        DrawDespawnWarning(CSED_VillainAnimatorSetup.blow, "吹き飛び");
    }

    // 倒れきる前に消えてしまう時に、警告を出す
    private void DrawDespawnWarning(string stateName, string label)
    {
        StateTuning state = _states.Find(other => other.stateName == stateName);
        if (state == null || state.clip == null || state.speed <= 0f) return;

        float length = state.clip.length / state.speed;
        if (_timing.despawnDelay >= length) return;

        EditorGUILayout.HelpBox($"{label}のモーションは{length:0.0}秒ですが、{_timing.despawnDelay:0.0}秒で消えます(途中で消えます)", MessageType.Warning);
    }

    private void DrawStates()
    {
        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField("動作ごとの調整", EditorStyles.boldLabel);
        foreach (StateTuning state in _states)
        {
            EditorGUILayout.LabelField(_stateLabels[state.stateName], EditorStyles.miniBoldLabel);
            using (new EditorGUI.IndentLevelScope())
            {
                DrawState(state);
            }
        }
    }

    private void DrawState(StateTuning state)
    {
        // 攻撃は、溜めの続きの位置から再生するので、必ず溜めと同じモーションにする
        StateTuning charge = state.stateName == CSED_VillainAnimatorSetup.attack
            ? _states.Find(other => other.stateName == CSED_VillainAnimatorSetup.charge)
            : null;
        if (charge != null)
        {
            state.clip = charge.clip;
            EditorGUILayout.LabelField("モーション", "攻撃の溜めと同じ");
        }
        else
        {
            state.clip = DrawClip("モーション", state.clip);
        }

        if (!state.usesAttackTime) state.speed = EditorGUILayout.Slider("再生速度", state.speed, 0.1f, 8f);
        if (state.hasEnter) state.enterTime = EditorGUILayout.Slider(new GUIContent("入る時間(秒)", "前の動作から、この動作へ切り替わる時間"), state.enterTime, 0f, 1f);
        if (state.hasExit) state.exitTime = EditorGUILayout.Slider(new GUIContent("戻る時間(秒)", "この動作から、移動へ切り替わる時間"), state.exitTime, 0f, 1f);
        if (state.hasExitPoint) state.exitPoint = EditorGUILayout.Slider(new GUIContent("戻り始める位置", "モーション全体を1とした位置。ここまで見せたら移動へ戻る"), state.exitPoint, 0f, 1f);
    }

    private void DrawMoveTunings()
    {
        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField("移動の調整", EditorStyles.boldLabel);
        foreach (MoveTuning move in _moveTunings)
        {
            // 待機を別のStateにした後の中心(0, 0)は、前への歩きと同じにするので出さない
            if (isIdleSeparated && move.position == Vector2.zero) continue;

            string mirror = move.isMirror ? "・左右反転" : "";
            EditorGUILayout.LabelField($"{GetMoveLabel(move.position)}(左右 {move.position.x:0.##}・前後 {move.position.y:0.##}{mirror})", EditorStyles.miniBoldLabel);
            using (new EditorGUI.IndentLevelScope())
            {
                move.clip = DrawClip("モーション", move.clip);
                // 逆再生はマイナスの値で持つ。スライダーは速さだけにして、右へ寄せるほど速くなるようにする
                bool isReverse = move.speed < 0f;
                float speed = EditorGUILayout.Slider("再生速度", Mathf.Abs(move.speed), 0.05f, 10f);
                isReverse = EditorGUILayout.Toggle("逆再生", isReverse);
                move.speed = isReverse ? -speed : speed;
            }
        }
    }

    private bool isIdleSeparated => _states.Exists(state => state.stateName == CSED_VillainAnimatorSetup.idle);

    private static string GetMoveLabel(Vector2 position)
    {
        if (position == Vector2.zero) return "待機";
        if (position.y < 0f) return "後退";

        string speed = position.magnitude > 0.75f ? "走り" : "歩き";
        if (position.x > 0f) return "右" + speed;
        return position.x < 0f ? "左" + speed : speed;
    }

    // FBXの中のモーションは全て同じ名前(mixamo.com)なので、ファイル名で選べるようにする
    private AnimationClip DrawClip(string label, AnimationClip clip)
    {
        int index = _clips.IndexOf(clip);
        int selected = EditorGUILayout.Popup(label, index, _clipNames);
        return selected >= 0 && selected != index ? _clips[selected] : clip;
    }

    // ========================================
    // 読み込みと保存
    // ========================================

    private void LoadClips()
    {
        _clips.Clear();
        List<string> names = new List<string>();
        foreach (string guid in AssetDatabase.FindAssets("t:AnimationClip", new[] { CSED_VillainAnimatorSetup.motionFolder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            AnimationClip clip = CSED_VillainAnimatorSetup.LoadClip(path);
            if (clip == null || _clips.Contains(clip)) continue;

            _clips.Add(clip);
            names.Add(Path.GetFileNameWithoutExtension(path).Replace("Anm_Villan_", ""));
        }
        _clipNames = names.ToArray();
    }

    private void LoadFromAssets()
    {
        _states.Clear();
        _moveTunings.Clear();
        _hasUnsaved = false;

        AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(CSED_VillainAnimatorSetup.controllerPath);
        if (controller != null)
        {
            foreach (string stateName in CSED_VillainAnimatorSetup.stateNames)
            {
                AnimatorState state = CSED_VillainAnimatorSetup.FindState(controller, stateName);
                if (state != null) _states.Add(ReadState(controller, state));
            }
            foreach (ChildMotion child in GetMoveMotions(controller))
            {
                _moveTunings.Add(new MoveTuning
                {
                    position = child.position, isMirror = child.mirror, clip = child.motion as AnimationClip, speed = child.timeScale,
                });
            }
        }

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(CSED_VillainAnimatorSetup.prefabPath);
        SerializedObject visual = new SerializedObject(prefab.GetComponent<CS_VillainVisual>());
        SerializedObject health = new SerializedObject(prefab.GetComponent<CS_VillainHealth>());
        _timing.windupTime = visual.FindProperty("_windupTime").floatValue;
        _timing.strikeTime = visual.FindProperty("_strikeTime").floatValue;
        _timing.strikeDuration = visual.FindProperty("_strikeDuration").floatValue;
        _timing.blowDuration = visual.FindProperty("_blowDuration").floatValue;
        _timing.despawnDelay = health.FindProperty("_despawnDelay").floatValue;
        ReadGameTiming();
        if (_preview != null) _preview.timing = _timing;
    }

    // 溜め・攻撃判定の時間(このウィンドウでは変えないので、いつも最新の値にする)
    private void ReadGameTiming()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(CSED_VillainAnimatorSetup.prefabPath);
        SerializedObject combat = new SerializedObject(prefab.GetComponent<CS_VillainCombat>());
        _timing.chargeTime = combat.FindProperty("_chargeTime").floatValue;
        _timing.hitActiveTime = combat.FindProperty("_hitActiveTime").floatValue;
    }

    // ゲームでの速さ(計算のしかたはCS_VillainCombatと同じ)
    private static CS_VillainAnimationPreview.GamePace ReadGamePace()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(CSED_VillainAnimatorSetup.prefabPath);
        SerializedObject combat = new SerializedObject(prefab.GetComponent<CS_VillainCombat>());
        CSO_PlayerStats playerStats = combat.FindProperty("_playerBaseStats").objectReferenceValue as CSO_PlayerStats;
        CSO_VillainStats villainStats = new SerializedObject(prefab.GetComponent<CS_VillainStats>()).FindProperty("_baseStats").objectReferenceValue as CSO_VillainStats;
        if (playerStats == null || villainStats == null)
        {
            Debug.LogError("CSED_VillainAnimationWindow: Villain.prefabにステータスのデータが設定されていないため、移動の速さを読めません");
            return default;
        }

        float chaseSpeed = playerStats.moveSpeed * villainStats.moveSpeedMultiplier;
        return new CS_VillainAnimationPreview.GamePace
        {
            referenceSpeed = playerStats.moveSpeed,
            patrolSpeed = playerStats.moveSpeed * villainStats.patrolSpeedMultiplier,
            chaseSpeed = chaseSpeed,
            surroundSpeed = chaseSpeed * combat.FindProperty("_surroundSpeedMultiplier").floatValue,
            acceleration = prefab.GetComponent<NavMeshAgent>().acceleration,
            attackStartDistance = combat.FindProperty("_attackStartDistance").floatValue,
            attackInterval = combat.FindProperty("_attackInterval").floatValue,
            watchDistance = combat.FindProperty("_watchDistance").floatValue,
        };
    }

    private static StateTuning ReadState(AnimatorController controller, AnimatorState state)
    {
        StateTuning tuning = new StateTuning
        {
            stateName = state.name, clip = state.motion as AnimationClip, speed = state.speed, usesAttackTime = state.timeParameterActive,
        };

        AnimatorStateTransition enter = CSED_VillainAnimatorSetup.FindEnterTransition(controller, state);
        tuning.hasEnter = enter != null;
        if (enter != null) tuning.enterTime = enter.duration;

        AnimatorStateTransition exit = state.transitions.Length > 0 ? state.transitions[0] : null;
        tuning.hasExit = exit != null;
        if (exit == null) return tuning;

        tuning.exitTime = exit.duration;
        tuning.hasExitPoint = exit.hasExitTime;
        tuning.exitPoint = exit.exitTime;
        return tuning;
    }

    private static ChildMotion[] GetMoveMotions(AnimatorController controller)
    {
        AnimatorState state = CSED_VillainAnimatorSetup.FindState(controller, CSED_VillainAnimatorSetup.locomotion);
        return state != null && state.motion is BlendTree tree ? tree.children : Array.Empty<ChildMotion>();
    }

    // 調整中の値をAnimator Controllerへ入れる(試すための複製と、保存するファイルの両方に使う)
    private void WriteTo(AnimatorController controller)
    {
        foreach (StateTuning tuning in _states)
        {
            AnimatorState state = CSED_VillainAnimatorSetup.FindState(controller, tuning.stateName);
            if (state == null) continue;

            state.motion = tuning.clip;
            state.speed = tuning.speed;
            AnimatorStateTransition enter = CSED_VillainAnimatorSetup.FindEnterTransition(controller, state);
            if (enter != null) enter.duration = tuning.enterTime;
            // 止まっていれば待機・動いていれば移動へ戻る、の両方に同じ値を入れる
            foreach (AnimatorStateTransition exit in state.transitions)
            {
                exit.duration = tuning.exitTime;
                if (tuning.hasExitPoint) exit.exitTime = tuning.exitPoint;
            }
        }

        ChildMotion[] children = GetMoveMotions(controller);
        if (children.Length == 0 || children.Length != _moveTunings.Count) return;

        for (int i = 0; i < children.Length; i++)
        {
            children[i].motion = _moveTunings[i].clip;
            children[i].timeScale = _moveTunings[i].speed;
        }
        int center = CSED_VillainAnimatorSetup.FindCenter(children);
        int walk = CSED_VillainAnimatorSetup.FindForwardWalk(children);
        if (isIdleSeparated && center >= 0 && walk >= 0)
        {
            children[center].motion = children[walk].motion;
            children[center].timeScale = children[walk].timeScale;
            children[center].mirror = children[walk].mirror;
        }
        ((BlendTree)CSED_VillainAnimatorSetup.FindState(controller, CSED_VillainAnimatorSetup.locomotion).motion).children = children;
    }

    private void Save()
    {
        AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(CSED_VillainAnimatorSetup.controllerPath);
        WriteTo(controller);
        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssetIfDirty(controller);

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(CSED_VillainAnimatorSetup.prefabPath);
        SerializedObject visual = new SerializedObject(prefab.GetComponent<CS_VillainVisual>());
        visual.FindProperty("_windupTime").floatValue = _timing.windupTime;
        visual.FindProperty("_strikeTime").floatValue = _timing.strikeTime;
        visual.FindProperty("_strikeDuration").floatValue = _timing.strikeDuration;
        visual.FindProperty("_blowDuration").floatValue = _timing.blowDuration;
        visual.ApplyModifiedPropertiesWithoutUndo();
        SerializedObject health = new SerializedObject(prefab.GetComponent<CS_VillainHealth>());
        health.FindProperty("_despawnDelay").floatValue = _timing.despawnDelay;
        health.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(prefab);
        AssetDatabase.SaveAssetIfDirty(prefab);

        _hasUnsaved = false;
        Debug.Log("CSED_VillainAnimationWindow: 悪人のモーションの調整を保存しました");
    }
}
