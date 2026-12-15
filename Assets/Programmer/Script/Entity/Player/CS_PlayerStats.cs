using System;
using Unity.Netcode;
using UnityEngine;

/*
 * プレイヤーの現在のステータス(HP上限、攻撃力、スピード、ジャンプ力など)を持つクラス
 * 装備・バフ・デバフ・レベルアップなどによる変更を想定し、値の変更用メソッドを公開する
 * プレイヤーに影響する数値の変更は、基本的にここを通す(窓口を一本化する)
 *
 * 制作者：　秋野翔太
 */

// ========================================
/*
 * メモ
 * ・起動時は Base Stats(CSO_PlayerStats)の値で初期化する
 * ・値はNetworkVariableで持つ(書き込みはサーバーのみ、読み取りは全員可)
 * ・変更方法
 *   固定値にする   : SetMaxHp / SetAttackPower / SetMoveSpeed / SetJumpPower / SetDashSpeed / SetSprintSpeed
 *                   / SetMaxGauge / SetSpecialAttackPower
 *   増減させる場合 : 例) SetAttackPower(attackPower + 5) のように現在値+差分を渡す
 *   基準値に戻す   : ResetToBase()(リスポーン時などに使う想定)
 * ・onXxxChangedは値が変わった時に呼ばれる。HUD表示や他システムからの購読用
 * ・attackPowerはCSO_AttackData.damageに掛ける倍率としてCS_PlayerAttackが使う
 * ・specialAttackPowerは必殺技のダメージに掛ける倍率としてCS_PlayerSpecialAttackが使う(attackPowerとは別枠)
 * ・moveSpeedはCS_Playerの移動速度として使う
 * ・sprintSpeedはCS_Playerの走り(普段の移動。歩きボタン・スティックを浅く倒している間はmoveSpeed)の速度として使う
 * ・maxHpが変化した際、現在HPの上限クランプはCS_PlayerHealth側が行う
 * ・maxGaugeが変化した際、現在ゲージの上限クランプはCS_PlayerSpecialGauge側が行う
 * ・currentGaugeは実体をCS_PlayerSpecialGaugeが持っており、ここでは読み取りを中継しているだけ
 *   (溜める・消費する処理はCS_PlayerSpecialGauge.Fill / TryConsumeFullを使う)
 * ・暗躍ボーナス(CS_PlayerStealthBonus)の倍率は、基準の値とは別にstealthBonusRateで持つ(SetStealthBonusRate)
 *   移動速度・スプリント速度・ジャンプ力・攻撃力・コンボのモーション速度に掛かる。使う側はcurrentXxx / comboSpeedRateを読む
 *   (アイテムは基準の値(moveSpeedなど)を読み書きするため、ボーナスを混ぜない。ボーナスが途切れても基準の値はそのまま)
 * ・キャラクター(CS_PlayerCharacter)が付いていて、そのキャラクターに基礎数値が設定されていれば、Base Statsの代わりにそれを使う
 * ・必殺技の「身体能力の強化」の倍率は、暗躍ボーナスとは別にspecialBoostRateで持つ(SetSpecialBoostRate。CS_PlayerCharacterが掛ける)
 *   暗躍ボーナスと同じ値(currentXxx / comboSpeedRate)に、暗躍ボーナスの倍率と掛け合わせて掛かる
 */
// ========================================

[RequireComponent(typeof(CS_PlayerSpecialGauge))]
public class CS_PlayerStats : NetworkBehaviour
{
    [SerializeField] private CSO_PlayerStats _baseStats;

    private CS_PlayerSpecialGauge _gauge;
    private CS_PlayerCharacter _character;   // 付いていれば、キャラクターの基礎数値を使う

    // 書き込みはサーバーのみ(NetworkVariableのデフォルト)。読み取りは全員可
    private readonly NetworkVariable<float> _maxHp = new NetworkVariable<float>();
    private readonly NetworkVariable<float> _attackPower = new NetworkVariable<float>();
    private readonly NetworkVariable<float> _moveSpeed = new NetworkVariable<float>();
    private readonly NetworkVariable<float> _jumpPower = new NetworkVariable<float>();
    private readonly NetworkVariable<float> _dashSpeed = new NetworkVariable<float>();
    private readonly NetworkVariable<float> _sprintSpeed = new NetworkVariable<float>();
    private readonly NetworkVariable<float> _maxGauge = new NetworkVariable<float>();
    private readonly NetworkVariable<float> _specialAttackPower = new NetworkVariable<float>();
    private readonly NetworkVariable<float> _stealthBonusRate = new NetworkVariable<float>(1f);   // 暗躍ボーナスの倍率(1で無し)
    private readonly NetworkVariable<float> _specialBoostRate = new NetworkVariable<float>(1f);   // 必殺技の「身体能力の強化」の倍率(1で無し)

    public float maxHp => _maxHp.Value;
    public float attackPower => _attackPower.Value;
    public float moveSpeed => _moveSpeed.Value;
    public float jumpPower => _jumpPower.Value;
    public float dashSpeed => _dashSpeed.Value;
    public float sprintSpeed => _sprintSpeed.Value;
    public float maxGauge => _maxGauge.Value;
    public float specialAttackPower => _specialAttackPower.Value;
    public float stealthBonusRate => _stealthBonusRate.Value;
    public float specialBoostRate => _specialBoostRate.Value;

    // 暗躍ボーナス・必殺技の強化を掛けた、実際に使う値
    public float currentMoveSpeed => moveSpeed * bonusRate;
    public float currentSprintSpeed => sprintSpeed * bonusRate;
    public float currentJumpPower => jumpPower * bonusRate;
    public float currentAttackPower => attackPower * bonusRate;
    public float comboSpeedRate => bonusRate;            // コンボのモーション速度の倍率
    private float bonusRate => stealthBonusRate * specialBoostRate;
    public float currentGauge => _gauge.currentGauge;   // 実体はCS_PlayerSpecialGaugeにある値の中継

    public event Action<float> onMaxHpChanged;
    private int _statusUpSeFrame = -1;     // 能力アップのSEを鳴らした最後のフレーム
    public event Action<float> onAttackPowerChanged;
    public event Action<float> onMoveSpeedChanged;
    public event Action<float> onJumpPowerChanged;
    public event Action<float> onDashSpeedChanged;
    public event Action<float> onSprintSpeedChanged;
    public event Action<float> onMaxGaugeChanged;
    public event Action<float> onSpecialAttackPowerChanged;

    private void Awake()
    {
        _gauge = GetComponent<CS_PlayerSpecialGauge>();
        _character = GetComponent<CS_PlayerCharacter>();

        if (_baseStats == null)
        {
            Debug.LogError("CS_PlayerStats: Base Stats が未設定です", this);
        }
    }

    // オフライン(NetworkManagerが動いていない)のテストシーン用
    private void Start()
    {
        if (IsSpawned) return;
        if (CS_PlayerNetwork.isOnline) return;

        ApplyBaseStats();
    }

    public override void OnNetworkSpawn()
    {
        _maxHp.OnValueChanged += HandleMaxHpChanged;
        _attackPower.OnValueChanged += HandleAttackPowerChanged;
        _moveSpeed.OnValueChanged += HandleMoveSpeedChanged;
        _jumpPower.OnValueChanged += HandleJumpPowerChanged;
        _dashSpeed.OnValueChanged += HandleDashSpeedChanged;
        _sprintSpeed.OnValueChanged += HandleSprintSpeedChanged;
        _maxGauge.OnValueChanged += HandleMaxGaugeChanged;
        _specialAttackPower.OnValueChanged += HandleSpecialAttackPowerChanged;

        if (IsServer)
        {
            ApplyBaseStats();
        }
    }

    public override void OnNetworkDespawn()
    {
        _maxHp.OnValueChanged -= HandleMaxHpChanged;
        _attackPower.OnValueChanged -= HandleAttackPowerChanged;
        _moveSpeed.OnValueChanged -= HandleMoveSpeedChanged;
        _jumpPower.OnValueChanged -= HandleJumpPowerChanged;
        _dashSpeed.OnValueChanged -= HandleDashSpeedChanged;
        _sprintSpeed.OnValueChanged -= HandleSprintSpeedChanged;
        _maxGauge.OnValueChanged -= HandleMaxGaugeChanged;
        _specialAttackPower.OnValueChanged -= HandleSpecialAttackPowerChanged;
    }

    // HP上限を変更する(サーバーのみ)
    public void SetMaxHp(float value)
    {
        SetStat(_maxHp, value, 1f);
    }

    // 攻撃力(倍率)を変更する(サーバーのみ)
    public void SetAttackPower(float value)
    {
        SetStat(_attackPower, value, 0f);
    }

    // 移動速度を変更する(サーバーのみ)
    public void SetMoveSpeed(float value)
    {
        SetStat(_moveSpeed, value, 0f);
    }

    // ジャンプ力を変更する(サーバーのみ)
    public void SetJumpPower(float value)
    {
        SetStat(_jumpPower, value, 0f);
    }

    // ダッシュ速度を変更する(サーバーのみ)
    public void SetDashSpeed(float value)
    {
        SetStat(_dashSpeed, value, 0f);
    }

    // ダッシュ後、ダッシュボタンを押し続けている間の速度を変更する(サーバーのみ)
    public void SetSprintSpeed(float value)
    {
        SetStat(_sprintSpeed, value, 0f);
    }

    // 必殺ゲージの上限を変更する(サーバーのみ)
    public void SetMaxGauge(float value)
    {
        SetStat(_maxGauge, value, 1f);
    }

    // 必殺技の威力(倍率)を変更する(サーバーのみ)
    public void SetSpecialAttackPower(float value)
    {
        SetStat(_specialAttackPower, value, 0f);
    }

    // 暗躍ボーナスの倍率を変更する(サーバーのみ。CS_PlayerStealthBonusが呼ぶ)
    public void SetStealthBonusRate(float value)
    {
        SetStat(_stealthBonusRate, value, 0f);
    }

    // 必殺技の「身体能力の強化」の倍率を変える(サーバーのみ。CS_PlayerCharacterが使う)
    public void SetSpecialBoostRate(float value)
    {
        SetStat(_specialBoostRate, value, 0f);
    }

    // ステータスを書き換える(サーバー、またはオフラインのみ。minimum未満にはしない)
    private void SetStat(NetworkVariable<float> stat, float value, float minimum)
    {
        if (!this.IsServerOrOffline()) return;

        stat.Value = Mathf.Max(minimum, value);
    }

    // 全ステータスをBase Statsの値に戻す(サーバーのみ。リスポーン処理などからの呼び出しを想定)
    public void ResetToBase()
    {
        if (!this.IsServerOrOffline()) return;

        ApplyBaseStats();
    }

    private void ApplyBaseStats()
    {
        CSO_PlayerStats baseStats = GetBaseStats();
        if (baseStats == null) return;

        _maxHp.Value = baseStats.maxHp;
        _attackPower.Value = baseStats.attackPower;
        _moveSpeed.Value = baseStats.moveSpeed;
        _jumpPower.Value = baseStats.jumpPower;
        _dashSpeed.Value = baseStats.dashSpeed;
        _sprintSpeed.Value = baseStats.sprintSpeed;
        _maxGauge.Value = baseStats.maxGauge;
        _specialAttackPower.Value = baseStats.specialAttackPower;
    }

    // 使う基準の値(キャラクターに基礎数値が設定されていればそれ、無ければBase Stats)
    private CSO_PlayerStats GetBaseStats()
    {
        CSO_PlayableCharacter character = _character != null ? _character.currentCharacter : null;
        return character != null && character.stats != null ? character.stats : _baseStats;
    }

    // 能力が上がった時のSE。最初の設定(前の値が0以下)と下がった時は鳴らさない。
    // 同じフレームに複数の能力が上がっても1回だけ。全クライアントで起きるので、各自のPCで鳴らす(通信しない)
    private void PlayStatusUpSe(float previous, float current)
    {
        if (previous <= 0f || current <= previous) return;
        if (_statusUpSeFrame == Time.frameCount) return;

        _statusUpSeFrame = Time.frameCount;
        CS_SoundManager.instance?.PlaySe(CSE_SeId.PlayerStatusUp, transform.position);
    }

    private void HandleMaxHpChanged(float previous, float current)
    {
        onMaxHpChanged?.Invoke(current);
        PlayStatusUpSe(previous, current);
    }
    private void HandleAttackPowerChanged(float previous, float current)
    {
        onAttackPowerChanged?.Invoke(current);
        PlayStatusUpSe(previous, current);
    }
    private void HandleMoveSpeedChanged(float previous, float current)
    {
        onMoveSpeedChanged?.Invoke(current);
        PlayStatusUpSe(previous, current);
    }
    private void HandleJumpPowerChanged(float previous, float current)
    {
        onJumpPowerChanged?.Invoke(current);
        PlayStatusUpSe(previous, current);
    }
    private void HandleDashSpeedChanged(float previous, float current)
    {
        onDashSpeedChanged?.Invoke(current);
        PlayStatusUpSe(previous, current);
    }
    private void HandleSprintSpeedChanged(float previous, float current)
    {
        onSprintSpeedChanged?.Invoke(current);
        PlayStatusUpSe(previous, current);
    }
    private void HandleMaxGaugeChanged(float previous, float current)
    {
        onMaxGaugeChanged?.Invoke(current);
        PlayStatusUpSe(previous, current);
    }
    private void HandleSpecialAttackPowerChanged(float previous, float current)
    {
        onSpecialAttackPowerChanged?.Invoke(current);
        PlayStatusUpSe(previous, current);
    }
}
