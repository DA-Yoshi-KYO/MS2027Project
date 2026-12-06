using System;
using UnityEngine;
using UnityEngine.InputSystem;

/*
 * エフェクト確認シーン用の簡易プレイヤー操作(移動・通常攻撃コンボ・必殺・カメラ追従)
 * 本番の CS_Player はネットワークやマネージャー前提で重いので、テストシーンではこちらを使う
 *
 * 制作者：吉本竜
 */

// ========================================
/*
 * メモ
 * ・Animator が付いているキャラクターの一番上(例: GrpMesh_Giro)に付ける
 * ・操作
 *   WASD       : 移動(カメラ基準)   Shift : ダッシュ
 *   左クリック / J : 通常攻撃(押し続け・連打で3段コンボ)
 *   K          : 必殺(Special)
 *   右ドラッグ  : カメラを回す        ホイール : カメラの距離
 * ・Animator のパラメータ名は CS_PlayerAnimatorParams と同じ
 *   (AttackSpeed が 0 のままだと攻撃が止まるので、開始時に 1 を入れる)
 * ・攻撃・必殺中はアニメーションのルートモーションで動く(「攻撃中はモーションで動く」)
 * ・OnAttackStarted(段数 0〜2)/ OnSpecialStarted は、軌跡エフェクトを出すときに使う
 * ・「武器を手に追従させる」が ON なら、名前に「武器ボーンの名前」を含むボーン(メッシュの付いていない物)を
 *   開始時のポーズで一番近い手に追従させる。ヒューマノイドのモーションは体以外のボーン(武器)を動かさないので、
 *   そのままだと武器が開始時の位置に止まったまま振られない
 * ・Slash Trail(CS_SlashTrail)を入れると(空なら同じオブジェクトから探す)、攻撃・必殺の出始めから
 *   モーションの「軌跡を止めるタイミング」の割合まで軌跡を出す
 */
// ========================================

[RequireComponent(typeof(Animator))]
[DefaultExecutionOrder(-10)] // 武器を手に合わせてから、CS_SlashTrail が記録する
public class CS_PolylineTestPlayer : MonoBehaviour
{
    [Header("移動")]
    [SerializeField, CS_Label("歩く速さ(m/秒)")]
    private float _moveSpeed = 3.0f;
    [SerializeField, CS_Label("ダッシュの速さ(m/秒)")]
    private float _sprintSpeed = 6.0f;
    [SerializeField, CS_Label("向きを変える速さ(度/秒)")]
    private float _turnSpeed = 720.0f;
    [SerializeField, CS_Label("攻撃中はモーションで動く"), Tooltip("攻撃・必殺中は、アニメーションのルートモーションでキャラクターを動かす")]
    private bool _useAttackRootMotion = true;

    [Header("攻撃")]
    [SerializeField, CS_Label("次の段に移れるタイミング", 0.0f, 1.0f), Tooltip("今の段のモーションがこの割合まで進んだら、次の段を出せる")]
    private float _comboInputTime = 0.45f;
    [SerializeField, CS_Label("攻撃モーションの速さ"), Tooltip("Animator の AttackSpeed に入れる値。1 で等倍")]
    private float _attackSpeed = 1.0f;
    [SerializeField, CS_Label("コンボの段数")]
    private int _maxCombo = 3;

    [Header("軌跡")]
    [SerializeField, CS_Label("軌跡"), Tooltip("空なら同じオブジェクトから探す。無ければ自動で付ける")]
    private CS_SlashTrail _slashTrail;
    [SerializeField, CS_Label("軌跡を止めるタイミング", 0.0f, 1.0f), Tooltip("攻撃モーションがこの割合まで進んだら、軌跡を出すのをやめる")]
    private float _trailEndTime = 0.7f;

    [Header("武器")]
    [SerializeField, CS_Label("武器を手に追従させる"), Tooltip("ヒューマノイドのモーションは武器のボーンを動かさないので、一番近い手に合わせて動かす")]
    private bool _weaponFollowHand = true;
    [SerializeField, CS_Label("武器ボーンの名前"), Tooltip("名前にこの文字を含むボーン(メッシュの付いていない物)を武器として扱う")]
    private string _weaponBoneKeyword = "Weapon";

    [Header("カメラ")]
    [SerializeField, CS_Label("カメラ"), Tooltip("空なら Main Camera を使う")]
    private Transform _cameraTransform;
    [SerializeField, CS_Label("カメラの距離(m)")]
    private float _cameraDistance = 3.5f;
    [SerializeField, CS_Label("注視点の高さ(m)")]
    private float _cameraHeight = 1.3f;
    [SerializeField, CS_Label("見下ろす角度(度)")]
    private float _cameraPitch = 12.0f;
    [SerializeField, CS_Label("右ドラッグで回す速さ")]
    private float _orbitSensitivity = 0.2f;

    public event Action<int> OnAttackStarted;
    public event Action OnSpecialStarted;

    private Animator _animator;
    private Vector3 _velocity;
    private float _cameraYaw;
    private int _comboStep = -1;     // 今出している段(-1 は攻撃していない)
    private bool _attackBuffered;

    private readonly System.Collections.Generic.List<Transform> _weaponBones = new System.Collections.Generic.List<Transform>();
    private readonly System.Collections.Generic.List<Transform> _weaponHands = new System.Collections.Generic.List<Transform>();
    private readonly System.Collections.Generic.List<Matrix4x4> _weaponOffsets = new System.Collections.Generic.List<Matrix4x4>();

    private static readonly int s_locomotion = Animator.StringToHash("Locomotion");
    private static readonly int[] s_attackStates =
    {
        Animator.StringToHash("Attack1"),
        Animator.StringToHash("Attack2"),
        Animator.StringToHash("Attack3"),
    };
    private static readonly int s_special = Animator.StringToHash("Special");

    private void Awake()
    {
        _animator = GetComponent<Animator>();
        if (_cameraTransform == null && Camera.main != null) _cameraTransform = Camera.main.transform;
        _cameraYaw = transform.eulerAngles.y;
        if (_slashTrail == null) _slashTrail = GetComponent<CS_SlashTrail>();
        if (_slashTrail == null) _slashTrail = gameObject.AddComponent<CS_SlashTrail>(); // 付いていなければ自動で付ける
    }

    private void Start()
    {
        _animator.SetBool(CS_PlayerAnimatorParams.groundedHash, true);
        _animator.SetBool(CS_PlayerAnimatorParams.deadHash, false);
        _animator.SetFloat(CS_PlayerAnimatorParams.attackSpeedHash, _attackSpeed);
        _animator.SetFloat(CS_PlayerAnimatorParams.ambushSpeedHash, 1.0f);
        if (_weaponFollowHand) SetupWeaponFollow();
    }

    // 武器ボーンと、一番近い手の位置関係を覚える(まだモーションが入る前の、開始時のポーズで)
    private void SetupWeaponFollow()
    {
        if (!_animator.isHuman) return;
        Transform left = _animator.GetBoneTransform(HumanBodyBones.LeftHand);
        Transform right = _animator.GetBoneTransform(HumanBodyBones.RightHand);
        if (left == null && right == null) return;

        foreach (Transform t in GetComponentsInChildren<Transform>(true))
        {
            if (t.name.IndexOf(_weaponBoneKeyword, StringComparison.OrdinalIgnoreCase) < 0) continue;
            if (t.GetComponent<Renderer>() != null) continue;   // メッシュの方は除く
            if (t.parent != null && t.parent.name.IndexOf(_weaponBoneKeyword, StringComparison.OrdinalIgnoreCase) >= 0) continue; // 一番上の武器ボーンだけ

            Transform hand = left;
            if (left == null || (right != null &&
                (right.position - t.position).sqrMagnitude < (left.position - t.position).sqrMagnitude)) hand = right;

            _weaponBones.Add(t);
            _weaponHands.Add(hand);
            _weaponOffsets.Add(hand.worldToLocalMatrix * t.localToWorldMatrix);
        }
    }

    private void OnGUI()
    {
        AnimatorStateInfo st = _animator.GetCurrentAnimatorStateInfo(0);
        string state = st.shortNameHash == s_locomotion ? "Locomotion" : st.shortNameHash == s_special ? "Special" : "?";
        for (int i = 0; i < s_attackStates.Length; i++) if (st.shortNameHash == s_attackStates[i]) state = "Attack" + (i + 1);
        GUI.Label(new Rect(10, 75, 900, 22), $"[Player] ステート: {state} ({st.normalizedTime:F2})   コンボ段: {_comboStep}   武器追従: {_weaponBones.Count}本   軌跡: {(_slashTrail != null ? "あり" : "なし(CS_SlashTrail が付いていない)")}");
    }

    private void UpdateWeaponFollow()
    {
        for (int i = 0; i < _weaponBones.Count; i++)
        {
            Matrix4x4 m = _weaponHands[i].localToWorldMatrix * _weaponOffsets[i];
            _weaponBones[i].SetPositionAndRotation(m.GetColumn(3), m.rotation);
        }
    }

    private void Update()
    {
        Keyboard kb = Keyboard.current;
        Mouse mouse = Mouse.current;
        if (kb == null) return;

        bool inAction = IsInAction(out int actionStep, out float actionTime);

        // ---- 移動 ----
        Vector2 input = Vector2.zero;
        if (kb.wKey.isPressed) input.y += 1;
        if (kb.sKey.isPressed) input.y -= 1;
        if (kb.dKey.isPressed) input.x += 1;
        if (kb.aKey.isPressed) input.x -= 1;
        input = Vector2.ClampMagnitude(input, 1.0f);
        bool sprint = kb.leftShiftKey.isPressed && input.sqrMagnitude > 0.01f;

        Quaternion yaw = Quaternion.Euler(0, _cameraYaw, 0);
        Vector3 moveDir = yaw * new Vector3(input.x, 0, input.y);

        if (!inAction)
        {
            _velocity = moveDir * (sprint ? _sprintSpeed : _moveSpeed);
            if (moveDir.sqrMagnitude > 0.001f)
            {
                Quaternion target = Quaternion.LookRotation(moveDir);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, target, _turnSpeed * Time.deltaTime);
            }
        }
        else
        {
            _velocity = Vector3.zero;
        }

        float speed01 = inAction ? 0.0f : input.magnitude;
        _animator.SetFloat(CS_PlayerAnimatorParams.speedHash, speed01, 0.1f, Time.deltaTime);
        _animator.SetFloat(CS_PlayerAnimatorParams.moveXHash, 0.0f);
        _animator.SetFloat(CS_PlayerAnimatorParams.moveZHash, speed01, 0.1f, Time.deltaTime);
        _animator.SetBool(CS_PlayerAnimatorParams.sprintHash, sprint && !inAction);
        _animator.SetBool(CS_PlayerAnimatorParams.groundedHash, true);

        // ---- 攻撃 ----
        bool attackPressed = kb.jKey.wasPressedThisFrame || (mouse != null && mouse.leftButton.wasPressedThisFrame);
        if (attackPressed) _attackBuffered = true;

        if (!inAction) _comboStep = -1;

        if (_attackBuffered)
        {
            if (!inAction && !_animator.IsInTransition(0))
            {
                // 入力方向があればそちらを向いてから振る
                if (moveDir.sqrMagnitude > 0.001f) transform.rotation = Quaternion.LookRotation(moveDir);
                FireAttack(0);
            }
            else if (actionStep >= 0 && actionStep == _comboStep && actionStep + 1 < _maxCombo
                     && actionTime >= _comboInputTime && !_animator.IsInTransition(0))
            {
                if (moveDir.sqrMagnitude > 0.001f) transform.rotation = Quaternion.LookRotation(moveDir);
                FireAttack(actionStep + 1);
            }
            else if (actionStep < 0 && inAction)
            {
                _attackBuffered = false; // 必殺中の入力は捨てる
            }
        }

        // ---- 必殺 ----
        if (kb.kKey.wasPressedThisFrame && !inAction)
        {
            _attackBuffered = false;
            _animator.SetTrigger(CS_PlayerAnimatorParams.specialHash);
            OnSpecialStarted?.Invoke();
            if (_slashTrail != null) _slashTrail.Begin();
        }

        // ---- 軌跡を止める ----
        if (_slashTrail != null && _slashTrail.IsEmitting)
        {
            bool justFired = _comboStep >= 0 && _animator.GetBool(CS_PlayerAnimatorParams.attackHash);
            bool justSpecial = _animator.GetBool(CS_PlayerAnimatorParams.specialHash);
            if (!justFired && !justSpecial && (!inAction || actionTime >= _trailEndTime)) _slashTrail.End();
        }

        // ---- カメラ操作 ----
        if (mouse != null)
        {
            if (mouse.rightButton.isPressed) _cameraYaw += mouse.delta.ReadValue().x * _orbitSensitivity;
            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f)
                _cameraDistance = Mathf.Clamp(_cameraDistance - Mathf.Sign(scroll) * 0.3f, 1.5f, 10.0f);
        }
    }

    private void FireAttack(int step)
    {
        _attackBuffered = false;
        _comboStep = step;
        _animator.SetInteger(CS_PlayerAnimatorParams.comboStepHash, step);
        _animator.SetTrigger(CS_PlayerAnimatorParams.attackHash);
        OnAttackStarted?.Invoke(step);
        if (_slashTrail != null) _slashTrail.Begin();   // コンボ中は前の段とつながった1本の帯になる
    }

    // 攻撃・必殺のステート中か。攻撃なら段数(0〜)、必殺なら -1 を返す
    private bool IsInAction(out int attackStep, out float normalizedTime)
    {
        attackStep = -1;
        normalizedTime = 0.0f;
        AnimatorStateInfo cur = _animator.GetCurrentAnimatorStateInfo(0);
        AnimatorStateInfo state = _animator.IsInTransition(0) ? _animator.GetNextAnimatorStateInfo(0) : cur;

        // 攻撃 → 待機 に戻る途中は、もう動ける扱い
        if (_animator.IsInTransition(0) && state.shortNameHash == s_locomotion) return false;

        for (int i = 0; i < s_attackStates.Length; i++)
        {
            if (state.shortNameHash == s_attackStates[i])
            {
                attackStep = i;
                normalizedTime = state.normalizedTime;
                return true;
            }
        }
        if (state.shortNameHash == s_special)
        {
            normalizedTime = state.normalizedTime;
            return true;
        }
        // トリガーを入れた直後(まだ遷移が始まっていないフレーム)
        return _comboStep >= 0 && _animator.GetBool(CS_PlayerAnimatorParams.attackHash);
    }

    private void OnAnimatorMove()
    {
        bool inAction = IsInAction(out _, out _);
        if (inAction && _useAttackRootMotion)
        {
            Vector3 delta = _animator.deltaPosition;
            delta.y = 0.0f;
            transform.position += delta;
            transform.rotation *= _animator.deltaRotation;
        }
        else
        {
            transform.position += _velocity * Time.deltaTime;
        }
    }

    private void LateUpdate()
    {
        UpdateWeaponFollow();

        if (_cameraTransform == null) return;
        Vector3 pivot = transform.position + Vector3.up * _cameraHeight;
        Quaternion rot = Quaternion.Euler(_cameraPitch, _cameraYaw, 0);
        _cameraTransform.position = pivot - rot * Vector3.forward * _cameraDistance;
        _cameraTransform.rotation = rot;
    }
}
