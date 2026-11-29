using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/*
 * 必殺ゲージが満タンの時に使える必殺技を行うクラス
 *
 * 制作者：　秋野翔太
 */

// ========================================
/*
 * メモ
 * ・必殺ゲージ(CS_PlayerSpecialGauge)が満タンでないと発動できない
 * ・通常攻撃(CS_PlayerAttack)のコンボ中は発動できず、必殺技を行っている間は通常攻撃もできない
 *   (お互いのisAttacking/isPerformingSpecialを見て排他制御している)
 * ・流れ
 *   満タン中にボタン → 発動 → Special Attack DataのhitDelay秒後に判定・ゲージ消費 → duration秒後に終了
 *   判定タイミングで改めてゲージが満タンか確認してから消費するため、
 *   発動直後に状態が変化していた場合は不発(ダメージなし・ゲージ消費なし)になる
 * ・判定・ダメージの仕組みはCS_PlayerAttackと同じ(CS_AttackHitDetector、IDamageable、サーバー確定)
 *   判定は使った本人の手元の位置・向きをサーバーへ送って行う(エイムアシストで踏み込んだ後の位置で当たるように)
 * ・必殺技自体はゲージを増やさない想定(Special Attack DataのGauge Gainは0を推奨)
 * ・動けなくなった(死亡・スタン)時は必殺技を中断する
 * ・ダメージ倍率はCS_PlayerStats.specialAttackPowerを使う(通常攻撃のattackPowerとは別枠)
 * ・キャラクター(CS_PlayerCharacter)が付いていて、そのキャラクターに必殺技の攻撃が設定されていれば、Special Attack Dataの代わりにそれを使う
 * ・ゲージを消費した時(必殺技が決まった時)にonSpecialActivatedを出す(サーバー、またはオフラインのみ)。キャラクターごとの効果が始まる
 * ・キャラクターの必殺技が「効果だけ」(CSO_PlayableCharacter.hasSpecialAttackがfalse。ギロ・イシュなど)の時は、攻撃のモーションを出さず、
 *   ボタンを押した瞬間にサーバーへ頼んでゲージを消費し、onSpecialActivatedを出す(効果が始まる)。onSpecialStarted・onSpecialHitTimingは出さない
 *   (攻撃の見た目・エイムアシストの踏み込み・カメラの揺れが出ないように)。本人の手元ではonEffectOnlyUsedを出す(カットインなどの演出用)
 */
// ========================================

[RequireComponent(typeof(CS_Player))]
[RequireComponent(typeof(CS_PlayerStats))]
[RequireComponent(typeof(CS_PlayerSpecialGauge))]
public class CS_PlayerSpecialAttack : NetworkBehaviour
{
    [Header("必殺技")]
    [SerializeField] private CSO_AttackData _specialAttackData;

    [Header("攻撃判定")]
    [SerializeField] private LayerMask _targetLayers;           // ダメージを与える対象のレイヤー

    [Header("SE")]
    [SerializeField] private bool _playAttackSpecialSe = false;   // 攻撃のある必殺技を出した時にSE(PlayerSpecialAttack)を鳴らすか(PlayerSpecialAttackは「効果だけ」の必殺技のカットインの音にしたため。攻撃用の音を作るまで保留で既定オフ)

    private const int _specialStepIndex = -1;   // AttackContext上で「必殺技」を表す値
    private const int _hitBufferSize = 16;
    private const float _effectOnlyLockTime = 0.5f;   // 「効果だけ」の必殺技を使った後、もう一度使えるようになるまでの秒数(ゲージの同期待ち)

    private CS_Player _player;
    private CS_PlayerStats _stats;
    private CS_PlayerSpecialGauge _gauge;
    private CS_PlayerAttack _attack;
    private CS_PlayerScoring _scoring;
    private CS_PlayerCharacter _character;   // 付いていれば、キャラクターの必殺技の攻撃を使う
    private readonly Collider[] _hitBuffer = new Collider[_hitBufferSize];
    private readonly HashSet<IDamageable> _hitTargets = new HashSet<IDamageable>();

    private bool _isPerforming;
    private float _elapsed;
    private bool _hasHit;
    private float _effectOnlyLockUntil;   // 「効果だけ」の必殺技を使ってから、ゲージが同期されるまで連打で何度も出さないための時刻

    public bool isPerformingSpecial => _isPerforming;   // 必殺技中か(CS_PlayerAttackが参照)

    // 操作しているクライアントでだけ発生する。見た目などが購読する
    public event System.Action onSpecialStarted;
    // 操作しているクライアントでだけ発生する。判定が出る瞬間に呼ばれる。カメラの揺れなどが購読する
    public event System.Action onSpecialHitTiming;
    // ゲージを消費して必殺技が決まった時(サーバー、またはオフラインのみ)。キャラクターごとの効果(CS_PlayerCharacter)が購読する
    public event System.Action onSpecialActivated;
    // 「効果だけ」の必殺技を使った時(操作しているクライアントでだけ発生する)。カットインなどの演出用
    public event System.Action onEffectOnlyUsed;
    // 今使う必殺技の攻撃(キャラクターに設定されていればそれ、無ければSpecial Attack Data)
    public CSO_AttackData specialAttackData
    {
        get
        {
            CSO_PlayableCharacter character = _character != null ? _character.currentCharacter : null;
            return character != null && character.specialAttack != null ? character.specialAttack : _specialAttackData;
        }
    }
    public LayerMask targetLayers => _targetLayers;     // ダメージを与える対象のレイヤー(カメラの揺れの当たり確認にも使う)
    // 今のキャラクターの必殺技が攻撃するか(キャラクターが無ければ攻撃する)
    public bool usesAttack
    {
        get
        {
            CSO_PlayableCharacter character = _character != null ? _character.currentCharacter : null;
            return character == null || character.hasSpecialAttack;
        }
    }

    private void Awake()
    {
        _player = GetComponent<CS_Player>();
        _stats = GetComponent<CS_PlayerStats>();
        _gauge = GetComponent<CS_PlayerSpecialGauge>();
        _attack = GetComponent<CS_PlayerAttack>();
        _scoring = GetComponent<CS_PlayerScoring>();
        _character = GetComponent<CS_PlayerCharacter>();

        if (_specialAttackData != null) return;

        Debug.LogError("CS_PlayerSpecialAttack: Special Attack Data が未設定です", this);
        enabled = false;
    }

    private void Update()
    {
        // 動けなくなった(死亡・スタン)ら、必殺技を中断する(止まっていた判定が、動けるようになった後に出ないように)
        if (!_player.canAct)
        {
            _isPerforming = false;
            return;
        }

        // コンボ攻撃中は何もしない
        if (_attack.isAttacking) return;

        if (!_isPerforming && _gauge.isFull && _player.specialAction.WasPressedThisFrame())
        {
            if (usesAttack) StartSpecial();
            else UseEffectOnly();
        }

        UpdateSpecial();
    }

    // 必殺技のモーションを開始する
    private void StartSpecial()
    {
        _isPerforming = true;
        _elapsed = 0f;
        _hasHit = false;
        onSpecialStarted?.Invoke();
        if (_playAttackSpecialSe) CS_NetworkSoundPlayer.instance?.PlaySeForEveryone(CSE_SeId.PlayerSpecialAttack, transform.position);
    }

    // 「効果だけ」の必殺技: 攻撃のモーションを出さず、その場でゲージの消費をサーバーへ頼む(効果はonSpecialActivatedで始まる)
    private void UseEffectOnly()
    {
        if (Time.time < _effectOnlyLockUntil) return;
        _effectOnlyLockUntil = Time.time + _effectOnlyLockTime;

        onEffectOnlyUsed?.Invoke();
        CS_NetworkSoundPlayer.instance?.PlaySeForEveryone(CSE_SeId.PlayerSpecialAttack, transform.position);   // カットインの音。使った瞬間に鳴らす(本人の手元でだけ起きるので全員へ)

        if (!IsSpawned) Activate();   // オフライン(テストシーン)
        else ActivateRpc();
    }

    // Ownerからサーバーへ、「効果だけ」の必殺技の発動を依頼する
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
    private void ActivateRpc()
    {
        Activate();
    }

    // ゲージが満タンかを再確認しつつ消費し、必殺技が決まったことを知らせる(サーバー、またはオフラインで実行される)
    // 満タンでなければ(連打した時など)何もしない
    private bool Activate()
    {
        if (!_gauge.TryConsumeFull()) return false;

        onSpecialActivated?.Invoke();
        return true;
    }

    // 経過時間を進め、判定の発生とモーション終了を管理する
    private void UpdateSpecial()
    {
        if (!_isPerforming) return;

        _elapsed += Time.deltaTime;

        if (!_hasHit && _elapsed >= specialAttackData.hitDelay)
        {
            _hasHit = true;
            RequestHit();
            onSpecialHitTiming?.Invoke();
        }

        if (_elapsed >= specialAttackData.duration)
        {
            _isPerforming = false;
        }
    }

    // 必殺技の判定実行を依頼する(ゲージ消費の確定はサーバーで行う)
    private void RequestHit()
    {
        // 判定は、使った本人の手元の位置・向き(エイムアシストで踏み込んだ後の位置)で行う(CS_PlayerAttackと同じ)
        Vector3 position = transform.position;
        Vector3 forward = transform.forward;

        // オフライン(テストシーン)では、その場で判定する
        if (!IsSpawned)
        {
            ExecuteHit(position, forward);
            return;
        }

        HitRpc(position, forward);
    }

    // Ownerからサーバーへ、判定の実行を依頼する
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
    private void HitRpc(Vector3 position, Vector3 forward)
    {
        ExecuteHit(position, forward);
    }

    // ゲージが満タンかを再確認しつつ消費し、判定を行う(サーバー、またはオフラインで実行される)
    private void ExecuteHit(Vector3 position, Vector3 forward)
    {
        if (!Activate()) return;

        CSO_AttackData attackData = specialAttackData;

        AttackContext context = new AttackContext(transform, _specialStepIndex);
        CS_AttackHitDetector.ResolvePose(transform, ref position, ref forward);
        CS_AttackHitDetector.FindTargets(transform, position, forward, attackData, _targetLayers, _hitBuffer, _hitTargets);

        foreach (IDamageable target in _hitTargets)
        {
            float damage = attackData.CalculateDamage(context, target) * _stats.specialAttackPower;
            DealDamage(target, damage);
            CS_AttackHitDetector.TryKnockback(target, position);   // 攻撃した位置から離れる方向へ下がる
            attackData.OnHit(context, target);
        }
    }

    // ダメージを与える。スコア(CS_PlayerScoring)があればそれを通し、誰が倒したかをスコアに反映する
    private void DealDamage(IDamageable target, float damage)
    {
        if (_scoring != null)
        {
            _scoring.DealDamage(target, damage);
            return;
        }

        target.TakeDamage(damage, gameObject);
    }

    // 選択中に、判定範囲をシーンビューへ表示する(調整用)
    private void OnDrawGizmosSelected()
    {
        CSO_AttackData attackData = Application.isPlaying ? specialAttackData : _specialAttackData;
        if (attackData == null) return;

        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(
            transform.position + transform.forward * attackData.hitRange, attackData.hitRadius);
    }
}
