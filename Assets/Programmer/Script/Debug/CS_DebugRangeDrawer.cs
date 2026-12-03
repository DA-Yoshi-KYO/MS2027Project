/* ================================================
 *
 * ================================================
 * 制作者：吉田京志郎
 * ------------------------------------------------
 * 2026-09-24 | 初回作成
 * 2026-10-31 | 表示する要素を細かく分け、切り替えウィンドウ(CSED_DebugRangeWindow)に対応
 * 2026-10-31 | 攻撃判定を攻撃中だけ表示するように変更
 * 2026-11-15 | 対象の一覧を毎フレームFindせず、0.5秒ごとに取り直して使い回すように変更(負荷の軽減)
 * 2026-11-30 | 悪人の臨戦態勢範囲を、正面の視界に合わせて扇形で表示するように変更(中出峻輔)
 * ================================================ */

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

/// <summary>
/// 警察・悪人・プレイヤー・防犯装置(巡回ドローン)の攻撃判定や視界を、Game画面に線で表示するデバッグ用クラス
/// </summary>
// ========================================
/*
 * メモ
 * ・シーンに1つ置き、Line Materialに MT_DebugRange を割り当てて使う
 * ・Toggle Key(初期値F3)で表示のON/OFFを切り替える
 * ・表示する要素ごとのON/OFFは、Inspectorか Tools/DebugRangeDrawer のウィンドウで切り替える
 * ・線はLineRendererを使い回して描く(毎フレーム、必要な本数だけ有効にする)
 * ・表示するもの
 *   警察  : 巡回時の視界(青)と発見視界(黄色。追跡中は赤)の扇形、背後でも気付く距離、攻撃範囲
 *   巡回ドローン : 視界(扇形)を、ドローンの高さと真下の地面の両方に表示。色は状態で変わる
 *   悪人  : 攻撃判定、臨戦態勢範囲(正面の視界の扇形)、反撃の索敵範囲、スポーン位置からの追跡限界
 *   プレイヤー : 各段の攻撃判定、必殺技の判定
 *   攻撃判定(球)は、攻撃中だけ球(3方向の円)で表示する。攻撃していない時は表示しない
 * ・対象(警察・悪人・プレイヤー・巡回ドローン)の一覧は、0.5秒ごとにだけ探し直して使い回す
 *   (新しく出てきたものは最大0.5秒遅れて表示される。表示がOFFの間は探さない)
 * ・判定は権威を持つマシン(サーバー/ホスト)で行われるため、
 *   クライアントでは他人の攻撃中表示や警察(ホストにしかいない)が出ないことがある
 */
// ========================================
public class CS_DebugRangeDrawer : MonoBehaviour
{
    // 円を何分割して描くか
    private const int _circleSegments = 48;

    // 地面の範囲を足元から少し浮かせる高さ(地面に埋もれないように)
    private const float _groundOffset = 0.05f;

    // 対象の一覧を探し直す間隔(秒)
    private const float _refreshInterval = 0.5f;

    // HDRP/Unlitの色のプロパティ
    private static readonly int _unlitColorId = Shader.PropertyToID("_UnlitColor");

    // 使い回すLineRenderer
    private readonly List<LineRenderer> _lines = new List<LineRenderer>();

    // 今のフレームで使ったLineRendererの本数
    private int _usedLineCount = 0;

    // 線の色を変えるためのプロパティブロック
    private MaterialPropertyBlock _propertyBlock = null;

    // 描画対象のキャッシュ(0.5秒ごとに探し直す)
    private readonly List<CS_PoliceBrain> _policeCache = new List<CS_PoliceBrain>();
    private readonly List<CS_VillainCombat> _villainCache = new List<CS_VillainCombat>();
    private readonly List<CS_PlayerAttack> _playerCache = new List<CS_PlayerAttack>();
    private readonly List<CS_SecurityDrone> _droneCache = new List<CS_SecurityDrone>();

    // 次に探し直す時刻(unscaledTime)
    private float _nextPoliceRefresh = 0.0f;
    private float _nextVillainRefresh = 0.0f;
    private float _nextPlayerRefresh = 0.0f;
    private float _nextDroneRefresh = 0.0f;

    // 円や扇形の頂点を作る際に使い回すバッファ
    private readonly List<Vector3> _points = new List<Vector3>();

    [Header("＝＝＝ 表示 ＝＝＝")]
    [SerializeField]
    [Tooltip("線のマテリアル(HDRP/Unlit)")]
    private Material _lineMaterial = null;

    [SerializeField, Min(0.001f)]
    [Tooltip("線の太さ")]
    private float _lineWidth = 0.06f;

    [SerializeField]
    [Tooltip("表示するか")]
    private bool _isVisible = false;

    [SerializeField]
    [Tooltip("表示のON/OFFを切り替えるキー")]
    private Key _toggleKey = Key.F3;

    [Header("＝＝＝ 表示する要素(警察) ＝＝＝")]
    [SerializeField]
    [Tooltip("巡回時の視界(発見視界より大きい時だけ表示される)")]
    private bool _showPolicePatrolView = true;

    [SerializeField]
    [Tooltip("発見視界")]
    private bool _showPoliceAlertView = true;

    [SerializeField]
    [Tooltip("背後でも気付く距離")]
    private bool _showPoliceNotice = true;

    [SerializeField]
    [Tooltip("攻撃範囲")]
    private bool _showPoliceAttack = true;

    [Header("＝＝＝ 表示する要素(悪人) ＝＝＝")]
    [SerializeField]
    [Tooltip("臨戦態勢範囲(正面の視界の扇形)")]
    private bool _showVillainEngage = true;

    [SerializeField]
    [Tooltip("反撃の索敵範囲")]
    private bool _showVillainCounter = true;

    [SerializeField]
    [Tooltip("スポーン位置からの追跡限界")]
    private bool _showVillainLeash = true;

    [SerializeField]
    [Tooltip("攻撃判定(攻撃中だけ)")]
    private bool _showVillainHit = true;

    [Header("＝＝＝ 表示する要素(プレイヤー) ＝＝＝")]
    [SerializeField]
    [Tooltip("通常攻撃の判定(攻撃中だけ、今出している段)")]
    private bool _showPlayerAttack = true;

    [SerializeField]
    [Tooltip("必殺技の判定(出している間だけ)")]
    private bool _showPlayerSpecial = true;

    [Header("＝＝＝ 表示する要素(防犯装置) ＝＝＝")]
    [SerializeField]
    [Tooltip("巡回ドローンの高さに表示する視界")]
    private bool _showSecurityAirView = true;

    [SerializeField]
    [Tooltip("巡回ドローンの真下の地面に表示する視界(高さの視界とつなぐ縦の線も含む)")]
    private bool _showSecurityGroundView = true;

    [Header("＝＝＝ 色(警察) ＝＝＝")]
    [SerializeField]
    [Tooltip("巡回時の視界(判定の大きい視界。プレイヤーが入ると、怪しんで近づいてくる)。巡回ドローンの巡回中の視界にも使う")]
    private Color _policeViewPatrolColor = new Color(0.3f, 0.8f, 1.0f);

    [SerializeField]
    [Tooltip("発見視界(実際に目視でき、警戒状態に移行する視界)。追跡中でない時の色。巡回ドローンの追っている(見失ったあと)時の視界にも使う")]
    private Color _policeViewAlertColor = new Color(1.0f, 0.8f, 0.2f);

    [SerializeField]
    [Tooltip("追跡中の発見視界。巡回ドローンの見つけている間の視界にも使う")]
    private Color _policeViewChaseColor = new Color(1.0f, 0.3f, 0.3f);

    [SerializeField]
    [Tooltip("背後でも気付く距離")]
    private Color _policeNoticeColor = new Color(0.6f, 0.6f, 1.0f);

    [SerializeField]
    [Tooltip("攻撃範囲")]
    private Color _policeAttackColor = new Color(1.0f, 0.2f, 0.2f);

    [Header("＝＝＝ 色(防犯装置) ＝＝＝")]
    [SerializeField]
    [Tooltip("止まっている(スタン中の)ドローンの視界")]
    private Color _securityStunnedColor = new Color(0.5f, 0.5f, 0.5f);

    [Header("＝＝＝ 色(悪人) ＝＝＝")]
    [SerializeField]
    [Tooltip("臨戦態勢範囲(正面の視界の扇形)")]
    private Color _villainEngageColor = new Color(1.0f, 0.5f, 0.1f);

    [SerializeField]
    [Tooltip("反撃の索敵範囲")]
    private Color _villainCounterColor = new Color(0.7f, 0.3f, 1.0f);

    [SerializeField]
    [Tooltip("スポーン位置からの追跡限界")]
    private Color _villainLeashColor = new Color(0.5f, 0.5f, 0.5f);

    [Header("＝＝＝ 色(攻撃判定) ＝＝＝")]
    [SerializeField]
    [Tooltip("攻撃中の判定(プレイヤーの通常攻撃・悪人)")]
    private Color _hitActiveColor = new Color(1.0f, 1.0f, 0.2f);

    [SerializeField]
    [Tooltip("プレイヤーの必殺技を出している間の判定")]
    private Color _specialColor = new Color(1.0f, 0.4f, 1.0f);

    private void Awake()
    {
        _propertyBlock = new MaterialPropertyBlock();
    }

    private void LateUpdate()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard[_toggleKey].wasPressedThisFrame) _isVisible = !_isVisible;

        _usedLineCount = 0;
        if (_isVisible && _lineMaterial != null)
        {
            DrawPolice();
            DrawVillains();
            DrawPlayers();
            DrawSecurityDrones();
        }

        // 今回使わなかった線は隠す
        for (int i = _usedLineCount; i < _lines.Count; i++)
        {
            if (_lines[i].enabled) _lines[i].enabled = false;
        }
    }

    /// <summary>
    /// 描画対象の一覧を、一定間隔ごとにだけ探し直すメソッド(毎フレームFindしないため)
    /// </summary>
    /// <param name="cache">探した結果を入れる一覧</param>
    /// <param name="nextRefreshTime">次に探し直す時刻</param>
    private static void RefreshCache<T>(List<T> cache, ref float nextRefreshTime) where T : Object
    {
        if (Time.unscaledTime < nextRefreshTime) return;

        nextRefreshTime = Time.unscaledTime + _refreshInterval;
        cache.Clear();
        cache.AddRange(FindObjectsByType<T>(FindObjectsSortMode.None));
    }

    /// <summary>
    /// 一覧の要素がまだ描画できる状態か(破棄されていない・有効なオブジェクト上にある)を判定するメソッド
    /// </summary>
    /// <param name="target">対象</param>
    /// <returns>描画できるならtrue</returns>
    private static bool IsAlive(Component target)
    {
        return target != null && target.gameObject.activeInHierarchy;
    }

    /// <summary>
    /// 警察の視界と攻撃範囲を描画するメソッド
    /// </summary>
    private void DrawPolice()
    {
        if (!_showPolicePatrolView && !_showPoliceAlertView && !_showPoliceNotice && !_showPoliceAttack) return;

        RefreshCache(_policeCache, ref _nextPoliceRefresh);
        foreach (CS_PoliceBrain brain in _policeCache)
        {
            if (!IsAlive(brain)) continue;

            Vector3 foot = GetFootPosition(brain);

            if (brain.TryGetComponent(out CS_PoliceVision vision) && vision.viewDistance > 0.0f)
            {
                // 巡回時の視界(青。発見視界より大きい時だけ)と、発見視界(黄色。追跡中は赤)を描く
                if (_showPolicePatrolView && vision.suspicionDistance > vision.viewDistance)
                {
                    DrawSector(foot, brain.transform.forward, vision.suspicionAngle, vision.suspicionDistance, _policeViewPatrolColor);
                }
                if (_showPoliceAlertView) DrawSector(foot, brain.transform.forward, vision.viewAngle, vision.viewDistance, GetPoliceViewColor(brain.state));
                if (_showPoliceNotice) DrawCircle(foot, vision.noticeDistance, _policeNoticeColor);
            }

            if (_showPoliceAttack && brain.TryGetComponent(out CS_PoliceAttack attack))
            {
                DrawCircle(foot, attack.attackRange, _policeAttackColor);
            }
        }
    }

    /// <summary>
    /// 巡回ドローンの視界を描画するメソッド
    /// ドローンの高さの扇形と、その真下の地面の扇形を、縦の線でつないで表示する(空中にいても、地面のどこまで見えるかが分かる)
    /// 色はドローンの状態で変わる(巡回: 水色 / 見つけている間: 赤 / 見失ったあと追っている: 黄 / スタン: 灰色)
    /// </summary>
    private void DrawSecurityDrones()
    {
        if (!_showSecurityAirView && !_showSecurityGroundView) return;

        RefreshCache(_droneCache, ref _nextDroneRefresh);
        foreach (CS_SecurityDrone drone in _droneCache)
        {
            if (!IsAlive(drone)) continue;
            if (!drone.TryGetComponent(out CS_PoliceVision vision) || vision.viewDistance <= 0.0f) continue;

            Color color = GetSecurityViewColor(drone.state);
            Vector3 position = drone.transform.position;
            if (_showSecurityAirView) DrawSector(position, drone.transform.forward, vision.viewAngle, vision.viewDistance, color);

            // 真下の地面にも描く(地面が見つからなければ、ドローンの高さだけ)
            if (!_showSecurityGroundView) continue;
            if (!Physics.Raycast(position, Vector3.down, out RaycastHit ground, Mathf.Infinity, ~0, QueryTriggerInteraction.Ignore)) continue;

            Vector3 groundPosition = ground.point + Vector3.up * _groundOffset;
            DrawSector(groundPosition, drone.transform.forward, vision.viewAngle, vision.viewDistance, color);
            DrawVerticalEdges(position, groundPosition, drone.transform.forward, vision.viewAngle, vision.viewDistance, color);
        }
    }

    /// <summary>
    /// 扇形の要と、左右の端を、上の扇形から下の扇形へつなぐ縦の線を描画するメソッド
    /// </summary>
    private void DrawVerticalEdges(Vector3 top, Vector3 bottom, Vector3 forward, float angle, float radius, Color color)
    {
        forward.y = 0.0f;
        if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
        forward.Normalize();

        float half = Mathf.Min(angle, 360.0f) * 0.5f;
        foreach (float current in new[] { 0.0f, -half, half })
        {
            Vector3 offset = current == 0.0f ? Vector3.zero : Quaternion.AngleAxis(current, Vector3.up) * forward * radius;
            _points.Clear();
            _points.Add(top + offset);
            _points.Add(bottom + offset);
            DrawLine(_points, color, false);
        }
    }

    /// <summary>
    /// 巡回ドローンの状態に応じた視界の色を取得するメソッド
    /// </summary>
    private Color GetSecurityViewColor(CSE_SecurityDroneState state)
    {
        switch (state)
        {
            case CSE_SecurityDroneState.Detected: return _policeViewChaseColor;
            case CSE_SecurityDroneState.Chase: return _policeViewAlertColor;
            case CSE_SecurityDroneState.Stunned: return _securityStunnedColor;
            case CSE_SecurityDroneState.Recovery: return _securityStunnedColor;
            case CSE_SecurityDroneState.TaserCharge:
            case CSE_SecurityDroneState.TaserAim:
            case CSE_SecurityDroneState.KillApproach:
            case CSE_SecurityDroneState.KillCharge: return _policeViewChaseColor;
            default: return _policeViewPatrolColor;
        }
    }

    /// <summary>
    /// 悪人の攻撃判定と索敵範囲を描画するメソッド
    /// </summary>
    private void DrawVillains()
    {
        if (!_showVillainEngage && !_showVillainCounter && !_showVillainLeash && !_showVillainHit) return;

        RefreshCache(_villainCache, ref _nextVillainRefresh);
        foreach (CS_VillainCombat combat in _villainCache)
        {
            if (!IsAlive(combat) || !combat.enabled) continue;

            Vector3 foot = GetFootPosition(combat);
            float footOffset = foot.y - combat.transform.position.y;

            if (_showVillainEngage && combat.TryGetComponent(out CS_VillainStats stats)) DrawSector(foot, combat.transform.forward, combat.sightAngle, stats.engageRange, _villainEngageColor);
            if (_showVillainCounter) DrawCircle(foot, combat.counterSearchRange, _villainCounterColor);
            if (_showVillainLeash) DrawCircle(combat.homePosition + Vector3.up * footOffset, combat.leashRange, _villainLeashColor);
            if (_showVillainHit && combat.isAttacking) DrawHitSphere(combat.transform, combat.attackData, _hitActiveColor);
        }
    }

    /// <summary>
    /// プレイヤーの攻撃判定を描画するメソッド
    /// </summary>
    private void DrawPlayers()
    {
        if (!_showPlayerAttack && !_showPlayerSpecial) return;

        RefreshCache(_playerCache, ref _nextPlayerRefresh);
        foreach (CS_PlayerAttack attack in _playerCache)
        {
            if (!IsAlive(attack)) continue;

            // 通常攻撃は、今出している段の判定だけ描く(攻撃していなければcurrentStepは-1)
            int step = attack.currentStep;
            if (_showPlayerAttack && attack.attackSteps != null && step >= 0 && step < attack.attackSteps.Count)
            {
                DrawHitSphere(attack.transform, attack.attackSteps[step], _hitActiveColor);
            }

            if (_showPlayerSpecial && attack.TryGetComponent(out CS_PlayerSpecialAttack special) && special.isPerformingSpecial)
            {
                DrawHitSphere(attack.transform, special.specialAttackData, _specialColor);
            }
        }
    }

    /// <summary>
    /// 警察の行動状態に応じた、発見視界の色を取得するメソッド(追跡中は赤、それ以外は黄色)
    /// </summary>
    /// <param name="state">行動状態</param>
    /// <returns>視界の色</returns>
    private Color GetPoliceViewColor(CSE_PoliceMoveState state)
    {
        return state == CSE_PoliceMoveState.Chase ? _policeViewChaseColor : _policeViewAlertColor;
    }

    /// <summary>
    /// 足元の位置を取得するメソッド(コライダーの下端。無ければtransformの位置)
    /// </summary>
    /// <param name="owner">対象</param>
    /// <returns>足元の位置</returns>
    private Vector3 GetFootPosition(Component owner)
    {
        Vector3 position = owner.transform.position;
        if (owner.TryGetComponent(out Collider ownerCollider)) position.y = ownerCollider.bounds.min.y;
        position.y += _groundOffset;
        return position;
    }

    /// <summary>
    /// 攻撃中の判定の球を描画するメソッド(CS_AttackHitDetectorと同じ位置・大きさ)
    /// 3方向の円で球を表す
    /// </summary>
    /// <param name="origin">攻撃する側</param>
    /// <param name="data">攻撃データ</param>
    /// <param name="color">色</param>
    private void DrawHitSphere(Transform origin, CSO_AttackData data, Color color)
    {
        if (data == null) return;

        Vector3 center = origin.position + origin.forward * data.hitRange;
        DrawCircle(center, data.hitRadius, color, Vector3.right, Vector3.forward);
        DrawCircle(center, data.hitRadius, color, Vector3.right, Vector3.up);
        DrawCircle(center, data.hitRadius, color, Vector3.forward, Vector3.up);
    }

    /// <summary>
    /// 水平の円を描画するメソッド
    /// </summary>
    private void DrawCircle(Vector3 center, float radius, Color color)
    {
        DrawCircle(center, radius, color, Vector3.right, Vector3.forward);
    }

    /// <summary>
    /// 2つの軸が張る平面上に円を描画するメソッド
    /// </summary>
    /// <param name="center">中心</param>
    /// <param name="radius">半径</param>
    /// <param name="color">色</param>
    /// <param name="axisA">平面の軸1</param>
    /// <param name="axisB">平面の軸2</param>
    private void DrawCircle(Vector3 center, float radius, Color color, Vector3 axisA, Vector3 axisB)
    {
        if (radius <= 0.0f) return;

        _points.Clear();
        for (int i = 0; i < _circleSegments; i++)
        {
            float angle = Mathf.PI * 2.0f * i / _circleSegments;
            _points.Add(center + (axisA * Mathf.Cos(angle) + axisB * Mathf.Sin(angle)) * radius);
        }
        DrawLine(_points, color, true);
    }

    /// <summary>
    /// 水平の扇形を描画するメソッド
    /// </summary>
    /// <param name="center">扇の要</param>
    /// <param name="forward">扇の中心の向き</param>
    /// <param name="angle">扇全体の角度(度)</param>
    /// <param name="radius">半径</param>
    /// <param name="color">色</param>
    private void DrawSector(Vector3 center, Vector3 forward, float angle, float radius, Color color)
    {
        if (radius <= 0.0f) return;
        if (angle >= 360.0f)
        {
            DrawCircle(center, radius, color);
            return;
        }

        forward.y = 0.0f;
        if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
        forward.Normalize();

        int segmentCount = Mathf.Max(2, Mathf.CeilToInt(_circleSegments * angle / 360.0f));
        _points.Clear();
        _points.Add(center);
        for (int i = 0; i <= segmentCount; i++)
        {
            float current = Mathf.Lerp(-angle * 0.5f, angle * 0.5f, (float)i / segmentCount);
            _points.Add(center + Quaternion.AngleAxis(current, Vector3.up) * forward * radius);
        }
        DrawLine(_points, color, true);
    }

    /// <summary>
    /// 頂点を結んだ線を描画するメソッド
    /// </summary>
    /// <param name="points">頂点</param>
    /// <param name="color">色</param>
    /// <param name="isLoop">最後の頂点と最初の頂点を結ぶか</param>
    private void DrawLine(List<Vector3> points, Color color, bool isLoop)
    {
        LineRenderer line = GetLine();
        line.loop = isLoop;
        line.widthMultiplier = _lineWidth;
        line.positionCount = points.Count;
        for (int i = 0; i < points.Count; i++) line.SetPosition(i, points[i]);

        line.GetPropertyBlock(_propertyBlock);
        _propertyBlock.SetColor(_unlitColorId, color);
        line.SetPropertyBlock(_propertyBlock);
    }

    /// <summary>
    /// 使っていないLineRendererを取得するメソッド(足りなければ作る)
    /// </summary>
    /// <returns>LineRenderer</returns>
    private LineRenderer GetLine()
    {
        if (_usedLineCount >= _lines.Count)
        {
            GameObject lineObject = new GameObject("DebugRangeLine");
            lineObject.transform.SetParent(transform, false);

            LineRenderer created = lineObject.AddComponent<LineRenderer>();
            created.useWorldSpace = true;
            created.sharedMaterial = _lineMaterial;
            created.shadowCastingMode = ShadowCastingMode.Off;
            created.receiveShadows = false;
            created.numCornerVertices = 2;
            _lines.Add(created);
        }

        LineRenderer line = _lines[_usedLineCount++];
        if (!line.enabled) line.enabled = true;
        return line;
    }
}
