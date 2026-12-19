using UnityEngine;
using UnityEngine.InputSystem;
#if UNITY_EDITOR
using UnityEditor.Animations;
#endif

/*
 * エフェクト確認用：指定したモーションをキャラクターに再生させる(移動などの操作は無し)
 *
 * 制作者：吉本竜
 */

// ========================================
/*
 * メモ
 * ・Animator が付いているキャラクター(例: GrpMesh_Giro)に付ける
 * ・「再生するキー」で「再生するモーション」を最初から再生する。終わったら「待機モーション」に戻る
 *   待機モーションが空なら、始まる前は再生するモーションの最初のポーズで待ち、終わったら最後のポーズで止まる
 * ・「くり返し再生」が ON なら、終わってから「くり返すまでの間」たつと自動でもう一度再生する
 * ・このスクリプトが有効な間だけ、Animator のコントローラーをその場で作った物に入れ替える(無効にすると元に戻る)
 *   Animator の再生として動くので、CS_PolylineEmitter の「出すモーション」でそのまま判定できる
 * ・コントローラーを作るのにエディターの機能を使うので、エディターの再生(Play)でだけ動く
 * ・「その場で再生」が ON なら、ルートモーションでキャラクターを動かさない(何度再生しても同じ場所)
 * ・「再生の速さ」は再生中に変えてもすぐ効く
 */
// ========================================

[RequireComponent(typeof(Animator))]
public class CS_MotionTestPlayer : MonoBehaviour
{
    [SerializeField, CS_Label("再生するモーション")]
    private AnimationClip _motion;
    [SerializeField, CS_Label("待機モーション"), Tooltip("空なら、再生するモーションの最初のポーズで待つ")]
    private AnimationClip _idleMotion;
    [SerializeField, CS_Label("再生するキー")]
    private Key _playKey = Key.Space;
    [SerializeField, CS_Label("くり返し再生")]
    private bool _autoRepeat = false;
    [SerializeField, CS_Label("くり返すまでの間(秒)")]
    private float _repeatInterval = 1.0f;
    [SerializeField, CS_Label("再生の速さ")]
    private float _speed = 1.0f;
    [SerializeField, CS_Label("つなぐ時間(秒)"), Tooltip("待機 → モーション → 待機 に切り替わる時に混ぜる時間")]
    private float _fadeTime = 0.1f;
    [SerializeField, CS_Label("その場で再生"), Tooltip("ON ならルートモーションでキャラクターを動かさない")]
    private bool _inPlace = true;
    [SerializeField, CS_Label("状態を画面に出す")]
    private bool _showGui = true;

    private const string c_speedParam = "MotionTestSpeed";
    private static readonly int s_speedParam = Animator.StringToHash(c_speedParam);
    private static readonly int s_motionState = Animator.StringToHash("Motion");

    private Animator _animator;
    private RuntimeAnimatorController _originalController;
    private bool _originalRootMotion;
    private RuntimeAnimatorController _testController;
    private float _waitTimer;
    private string _error = "";

    private void OnEnable()
    {
        _animator = GetComponent<Animator>();
        _originalController = _animator.runtimeAnimatorController;
        _originalRootMotion = _animator.applyRootMotion;
        _error = "";
        _waitTimer = 0.0f;

        if (_motion == null)
        {
            _error = "「再生するモーション」が空です";
            return;
        }
#if UNITY_EDITOR
        AnimatorController ctrl = new AnimatorController { name = "MotionTest_" + _motion.name };
        ctrl.AddParameter(new AnimatorControllerParameter { name = c_speedParam, type = AnimatorControllerParameterType.Float, defaultFloat = 1.0f });
        ctrl.AddLayer("Base Layer");
        AnimatorStateMachine sm = ctrl.layers[0].stateMachine;

        AnimatorState idle = sm.AddState("Idle");
        idle.motion = _idleMotion != null ? _idleMotion : _motion;
        idle.speed = _idleMotion != null ? 1.0f : 0.0f; // 待機モーションが無ければ、最初のポーズで止めておく

        AnimatorState motion = sm.AddState("Motion");
        motion.motion = _motion;
        motion.speedParameter = c_speedParam;
        motion.speedParameterActive = true;

        if (_idleMotion != null)
        {
            AnimatorStateTransition back = motion.AddTransition(idle);
            back.hasExitTime = true;
            back.exitTime = 1.0f;
            back.hasFixedDuration = true;
            back.duration = _fadeTime;
        }
        sm.defaultState = idle;

        _testController = ctrl;
        _animator.runtimeAnimatorController = ctrl;
        _animator.applyRootMotion = !_inPlace;
#else
        _error = "エディターの再生(Play)でだけ動きます";
#endif
    }

    private void OnDisable()
    {
        if (_animator == null || _testController == null) return;
        _animator.runtimeAnimatorController = _originalController;
        _animator.applyRootMotion = _originalRootMotion;
        Destroy(_testController);
        _testController = null;
    }

    private void Update()
    {
        if (_testController == null) return;
        _animator.SetFloat(s_speedParam, _speed);

        Keyboard kb = Keyboard.current;
        if (kb != null && kb[_playKey].wasPressedThisFrame) PlayMotion();

        if (_autoRepeat && !IsPlaying())
        {
            _waitTimer += Time.deltaTime;
            if (_waitTimer >= _repeatInterval) PlayMotion();
        }
    }

    private void PlayMotion()
    {
        _waitTimer = 0.0f;
        AnimatorStateInfo state = _animator.GetCurrentAnimatorStateInfo(0);
        // 再生中・終わった直後は最初から再生し直す。待機中からは混ぜてつなぐ
        if (state.shortNameHash == s_motionState || _animator.IsInTransition(0)) _animator.Play(s_motionState, 0, 0.0f);
        else _animator.CrossFadeInFixedTime(s_motionState, _fadeTime, 0, 0.0f);
    }

    // モーションを再生している途中か(終わって止まっている・待機に戻る途中は false)
    private bool IsPlaying()
    {
        if (_animator.IsInTransition(0)) return _animator.GetNextAnimatorStateInfo(0).shortNameHash == s_motionState;
        AnimatorStateInfo state = _animator.GetCurrentAnimatorStateInfo(0);
        return state.shortNameHash == s_motionState && state.normalizedTime < 1.0f;
    }

    private void OnGUI()
    {
        if (!_showGui) return;
        string text;
        if (_error.Length > 0)
        {
            text = _error;
        }
        else
        {
            AnimatorStateInfo state = _animator.GetCurrentAnimatorStateInfo(0);
            string now = IsPlaying() ? $"再生中 ({state.normalizedTime:F2})" : "待機中";
            text = $"{_motion.name}   {now}   ({_playKey}: 再生)   くり返し: {(_autoRepeat ? "ON" : "OFF")}   速さ: x{_speed:F2}";
        }
        GUI.Label(new Rect(10, 10, 1200, 22), $"[モーション] {text}");
    }
}
