/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-11-29 | 初回作成(仮モデルのCS_PoliceTestModelと置き換え)
 * ================================================ */

using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 警察のモデル(PoliceBot)の見た目を、状態に合わせて切り替えるクラス(見た目だけで、警察の判断は変えない)
/// ・追跡している間は戦闘の見た目(目・腕・シールド)、それ以外は通常の見た目にする
///   見失ってすぐ見つけ直す時にちらつかないよう、追跡が終わっても少しの間は戦闘の見た目のままにする
/// ・部品は、GameObjectではなくRendererを有効・無効にして切り替える
///   (攻撃の溜めの色の表示(CS_PoliceChargeDebugVisual)が、最初にすべての部品を集められるようにするため)
/// ・頭の上のパトランプは、警察の状態に関係なく、常に赤と青で交互に点灯する
///   時間で決まる点灯なので、同期しなくても、各画面で同じように光る
/// 警察の判断はサーバー(またはオフライン)にしか無いので、戦闘の見た目かどうかはNetworkVariableで全員へ同期する
/// </summary>
[RequireComponent(typeof(CS_PoliceBrain))]
public class CS_PoliceModelVisual : NetworkBehaviour
{
    // 戦闘の見た目か(書き込みはサーバーのみ)
    private readonly NetworkVariable<bool> _syncedCombat = new NetworkVariable<bool>();

    // オフライン(NetworkManagerが動いていない)の時の値
    private bool _offlineCombat = false;

    private CS_PoliceBrain _brain = null;

    // 追跡が終わってから、戦闘の見た目を続ける残り時間
    private float _combatHoldTimer = 0.0f;

    // 今表示している見た目が戦闘か
    private bool _isShowingCombat = false;

    // 今、赤いランプが点いているか
    private bool _isRedPhase = false;

    [Header("＝＝＝ 状態ごとの部品 ＝＝＝")]
    [SerializeField]
    [Tooltip("通常の時だけ表示する部品")]
    private Renderer[] _normalRenderers = new Renderer[0];

    [SerializeField]
    [Tooltip("戦闘の時だけ表示する部品")]
    private Renderer[] _combatRenderers = new Renderer[0];

    [SerializeField, Min(0f)]
    [Tooltip("追跡が終わってから、戦闘の見た目を続ける時間(秒)")]
    private float _combatHoldTime = 1.5f;

    [Header("＝＝＝ パトランプ ＝＝＝")]
    [SerializeField]
    [Tooltip("赤いランプ")]
    private Renderer _redLamp = null;

    [SerializeField]
    [Tooltip("青いランプ")]
    private Renderer _blueLamp = null;

    [SerializeField]
    [Tooltip("点灯している時のマテリアル")]
    private Material _lampOnMaterial = null;

    [SerializeField]
    [Tooltip("消えている時のマテリアル")]
    private Material _lampOffMaterial = null;

    [SerializeField, Min(0.05f)]
    [Tooltip("赤と青が入れ替わる間隔(秒)")]
    private float _blinkInterval = 0.25f;

    // 今、戦闘の見た目を表示しているか(アニメーションを合わせるのに使う)
    public bool isShowingCombat => _isShowingCombat;

    private void Awake()
    {
        _brain = GetComponent<CS_PoliceBrain>();
        ShowCombat(false);
        ShowLamps(true);
    }

    private void Update()
    {
        bool isClientOnly = CS_PoliceSquad.IsNetworkClientOnly();
        if (!isClientOnly) UpdateCombatState();

        bool isCombat = isClientOnly ? _syncedCombat.Value : _offlineCombat;
        if (isCombat != _isShowingCombat) ShowCombat(isCombat);

        bool isRedPhase = Mathf.FloorToInt(Time.time / _blinkInterval) % 2 == 0;
        if (isRedPhase != _isRedPhase) ShowLamps(isRedPhase);
    }

    // 今の警察の状態から、戦闘の見た目にするかを決める(サーバー、またはオフライン)
    private void UpdateCombatState()
    {
        bool isChasing = _brain.state == CSE_PoliceMoveState.Chase;
        _combatHoldTimer = isChasing ? _combatHoldTime : Mathf.Max(0.0f, _combatHoldTimer - Time.deltaTime);
        _offlineCombat = isChasing || _combatHoldTimer > 0.0f;

        // 同じ値を入れても同期されないので、毎回入れてよい
        if (IsSpawned && IsServer) _syncedCombat.Value = _offlineCombat;
    }

    // 通常と戦闘の部品を切り替える
    private void ShowCombat(bool isCombat)
    {
        _isShowingCombat = isCombat;
        SetEnabled(_normalRenderers, !isCombat);
        SetEnabled(_combatRenderers, isCombat);
    }

    private static void SetEnabled(Renderer[] renderers, bool isEnabled)
    {
        foreach (Renderer target in renderers)
        {
            if (target != null) target.enabled = isEnabled;
        }
    }

    // 赤と青のランプの、片方を点灯し、もう片方を消す
    private void ShowLamps(bool isRedOn)
    {
        _isRedPhase = isRedOn;
        if (_redLamp != null) _redLamp.sharedMaterial = isRedOn ? _lampOnMaterial : _lampOffMaterial;
        if (_blueLamp != null) _blueLamp.sharedMaterial = isRedOn ? _lampOffMaterial : _lampOnMaterial;
    }
}
