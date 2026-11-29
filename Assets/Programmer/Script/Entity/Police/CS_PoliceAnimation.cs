/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-11-29 | 初回作成
 * ================================================ */

using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 警察の状態を、モデルのAnimator(AC_Police)に伝えるクラス(見た目だけで、警察の判断は変えない)
/// ・移動の速さ: 各画面で、位置の変化から求める
/// ・戦闘の見た目か: CS_PoliceModelVisualの表示に合わせる
/// ・見回し・スタン・攻撃の溜め・攻撃を出した瞬間: サーバー(またはオフライン)にしか無いので、NetworkVariableで全員へ同期する
///   溜めの進み具合は、溜め時間だけを同期して、各画面で数える
/// </summary>
[RequireComponent(typeof(CS_PoliceBrain), typeof(CS_PoliceAttack), typeof(CS_PoliceModelVisual))]
public class CS_PoliceAnimation : NetworkBehaviour
{
    // AC_Policeのパラメータ
    private static readonly int _speedHash = Animator.StringToHash("Speed");
    private static readonly int _combatHash = Animator.StringToHash("Combat");
    private static readonly int _searchingHash = Animator.StringToHash("Searching");
    private static readonly int _stunnedHash = Animator.StringToHash("Stunned");
    private static readonly int _chargingHash = Animator.StringToHash("Charging");
    private static readonly int _chargeProgressHash = Animator.StringToHash("ChargeProgress");
    private static readonly int _attackHash = Animator.StringToHash("Attack");

    // 速さの変化をなめらかにする強さ・これより速い移動は、位置の飛び(出現・ワープ)とみなす(m/秒)
    private const float _speedSmoothing = 10.0f;
    private const float _teleportSpeed = 30.0f;

    // 同期する値(書き込みはサーバーのみ)。溜め時間は、溜めていない間は0。攻撃の回数は、変わった時に攻撃の動きを流す
    private readonly NetworkVariable<bool> _syncedSearching = new NetworkVariable<bool>();
    private readonly NetworkVariable<bool> _syncedStunned = new NetworkVariable<bool>();
    private readonly NetworkVariable<float> _syncedChargeDuration = new NetworkVariable<float>();
    private readonly NetworkVariable<byte> _syncedAttackCount = new NetworkVariable<byte>();

    private CS_PoliceBrain _brain = null;
    private CS_PoliceAttack _attack = null;
    private CS_PoliceModelVisual _modelVisual = null;

    // サーバー(またはオフライン)が出した攻撃の回数と、この画面で攻撃の動きを流した回数
    private byte _offlineAttackCount = 0;
    private byte _playedAttackCount = 0;

    private Vector3 _previousPosition = Vector3.zero;
    private float _speed = 0.0f;

    // 参加している側で数える、溜めの経過時間
    private float _chargeElapsed = 0.0f;

    [SerializeField]
    [Tooltip("モデルのAnimator")]
    private Animator _animator = null;

    private void Awake()
    {
        _brain = GetComponent<CS_PoliceBrain>();
        _attack = GetComponent<CS_PoliceAttack>();
        _modelVisual = GetComponent<CS_PoliceModelVisual>();
    }

    private void OnEnable()
    {
        _previousPosition = transform.position;
        _attack.onAttackFired += OnAttackFired;
    }

    private void OnDisable()
    {
        _attack.onAttackFired -= OnAttackFired;
    }

    public override void OnNetworkSpawn()
    {
        // 出現する前の攻撃は流さない
        _playedAttackCount = _syncedAttackCount.Value;
        _previousPosition = transform.position;
    }

    // 攻撃判定が出た時(サーバー、またはオフラインだけで呼ばれる)
    private void OnAttackFired(Vector3 center, Vector3 direction)
    {
        _offlineAttackCount++;
        if (IsSpawned && IsServer) _syncedAttackCount.Value = _offlineAttackCount;
    }

    private void Update()
    {
        if (_animator == null || Time.deltaTime <= 0.0f) return;

        UpdateSpeed();
        _animator.SetBool(_combatHash, _modelVisual.isShowingCombat);

        if (CS_PoliceSquad.IsNetworkClientOnly()) ApplySyncedState();
        else ApplyServerState();
    }

    // 水平方向の移動の速さを、位置の変化から求める
    private void UpdateSpeed()
    {
        Vector3 moved = transform.position - _previousPosition;
        _previousPosition = transform.position;
        moved.y = 0.0f;

        float speed = moved.magnitude / Time.deltaTime;
        if (speed > _teleportSpeed) speed = 0.0f;

        _speed = Mathf.Lerp(_speed, speed, Mathf.Clamp01(_speedSmoothing * Time.deltaTime));
        _animator.SetFloat(_speedHash, _speed);
    }

    // 判断をしているマシン(サーバー、またはオフライン)の状態を流し、他の画面へ同期する
    private void ApplyServerState()
    {
        bool isSearching = _brain.state == CSE_PoliceMoveState.Search || _brain.state == CSE_PoliceMoveState.Wait;
        bool isStunned = _brain.isStunned;

        if (IsSpawned && IsServer)
        {
            // 同じ値を入れても同期されないので、毎回入れてよい
            _syncedSearching.Value = isSearching;
            _syncedStunned.Value = isStunned;
            _syncedChargeDuration.Value = _attack.isCharging ? _attack.chargingDuration : 0.0f;
        }

        Apply(isSearching, isStunned, _attack.isCharging, _attack.chargeProgress, _offlineAttackCount);
    }

    // 参加している側は、同期された値を流す
    private void ApplySyncedState()
    {
        float duration = _syncedChargeDuration.Value;
        bool isCharging = duration > 0.0f;
        _chargeElapsed = isCharging ? _chargeElapsed + Time.deltaTime : 0.0f;
        float progress = isCharging ? Mathf.Clamp01(_chargeElapsed / duration) : 0.0f;

        Apply(_syncedSearching.Value, _syncedStunned.Value, isCharging, progress, _syncedAttackCount.Value);
    }

    private void Apply(bool isSearching, bool isStunned, bool isCharging, float chargeProgress, byte attackCount)
    {
        _animator.SetBool(_searchingHash, isSearching);
        _animator.SetBool(_stunnedHash, isStunned);
        _animator.SetBool(_chargingHash, isCharging);

        // 溜めが終わった後は、最後の姿勢から攻撃の動きへつなぐので、進み具合を戻さない
        if (isCharging) _animator.SetFloat(_chargeProgressHash, chargeProgress);

        if (attackCount != _playedAttackCount)
        {
            _playedAttackCount = attackCount;
            _animator.SetTrigger(_attackHash);
        }
        if (isStunned) _animator.ResetTrigger(_attackHash);
    }
}
