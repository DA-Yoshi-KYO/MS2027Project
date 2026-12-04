/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-11-30 | 初回作成
 * ================================================ */

using UnityEngine;

/// <summary>
/// 巡回ドローンのモデル(PatrolDrone)の見た目を、状態に合わせて切り替えるクラス(見た目だけで、ドローンの判断は変えない)
/// ・顔: 巡回中と攻撃後の隙は通常の顔、それ以外(見つけた・追っている・攻撃中)は警戒の顔にする。スタン中は顔を消す
///   目の色の点滅は、CS_SecurityBlinkが行う(点滅させるかはCS_SecurityDroneが決める)
/// ・サイレン: 赤と青を交互に点灯する。スタン中は消える
/// ・ファン: 回し続ける。スタン中は、だんだん遅くなって止まる
/// ドローンの状態は全員に同期されているので、このクラスは各画面で動き、何も同期しない
/// </summary>
[RequireComponent(typeof(CS_SecurityDrone))]
public class CS_SecurityDroneModel : MonoBehaviour
{
    // HDRP/Litの、光の色と基本の色のプロパティ
    private static readonly int _emissiveColorId = Shader.PropertyToID("_EmissiveColor");
    private static readonly int _baseColorId = Shader.PropertyToID("_BaseColor");

    // 消えているサイレンの色の暗さ(元の色に掛ける)
    private const float _sirenOffBrightness = 0.35f;

    private CS_SecurityDrone _drone = null;

    // 消えているサイレンの色の上書きに使い回すプロパティブロック
    private MaterialPropertyBlock _propertyBlock = null;

    // 今点いているサイレン(0: どちらも消灯 / 1: 赤 / 2: 青。-1はまだ反映していない)
    private int _sirenPhase = -1;

    // ファンの、回していない時の向きと、今の回転角度・回転の速さ
    private Quaternion[] _fanBaseRotations = null;
    private float _fanAngle = 0.0f;
    private float _currentFanSpeed = 0.0f;
    private Material[] _bodyMaterials = null;   // 本体のマテリアル

    [Header("＝＝＝ 顔 ＝＝＝")]
    [SerializeField]
    [Tooltip("通常の顔")]
    private Renderer _normalFace = null;

    [SerializeField]
    [Tooltip("警戒の顔")]
    private Renderer _alertFace = null;

    [Header("＝＝＝ サイレン ＝＝＝")]
    [SerializeField]
    [Tooltip("サイレンのマテリアルを持つ見た目(本体)")]
    private Renderer _bodyRenderer = null;

    [SerializeField, Min(0)]
    [Tooltip("本体のマテリアルのうち、赤いサイレンの番号")]
    private int _redSirenMaterialIndex = 0;

    [SerializeField, Min(0)]
    [Tooltip("本体のマテリアルのうち、青いサイレンの番号")]
    private int _blueSirenMaterialIndex = 1;

    [SerializeField, Min(0.05f)]
    [Tooltip("赤と青が入れ替わる間隔(秒)")]
    private float _sirenInterval = 0.25f;

    [Header("＝＝＝ ファン ＝＝＝")]
    [SerializeField]
    [Tooltip("回すファン(それぞれ自分の上向きの軸で回る)")]
    private Transform[] _fans = new Transform[0];

    [SerializeField, Min(0f)]
    [Tooltip("ファンの回る速さ(度/秒)")]
    private float _fanSpeed = 1080.0f;

    [SerializeField, Min(0f)]
    [Tooltip("ファンの速さが変わる速さ(度/秒を、1秒あたりどれだけ変えるか)")]
    private float _fanAcceleration = 1800.0f;

    private void Awake()
    {
        _drone = GetComponent<CS_SecurityDrone>();
        _propertyBlock = new MaterialPropertyBlock();
        _currentFanSpeed = _fanSpeed;

        _fanBaseRotations = new Quaternion[_fans.Length];
        for (int i = 0; i < _fans.Length; i++)
        {
            if (_fans[i] != null) _fanBaseRotations[i] = _fans[i].localRotation;
        }
    }

    // アニメーション(まばたき)がボーンを動かした後に反映するため、LateUpdateで行う
    private void LateUpdate()
    {
        CSE_SecurityDroneState state = _drone.state;
        UpdateFace(state);

        // 画面に映っていない時は、飾りの動きを止める(見た目だけのものなので、止めても困らない)
        if (_bodyRenderer != null && !_bodyRenderer.isVisible) return;

        UpdateSiren(state);
        UpdateFans(state);
    }

    // 状態に合わせて、表示する顔を切り替える
    private void UpdateFace(CSE_SecurityDroneState state)
    {
        bool isStunned = state == CSE_SecurityDroneState.Stunned;
        bool isCalm = state == CSE_SecurityDroneState.Patrol || state == CSE_SecurityDroneState.Recovery;

        SetEnabled(_normalFace, !isStunned && isCalm);
        SetEnabled(_alertFace, !isStunned && !isCalm);
    }

    private static void SetEnabled(Renderer target, bool isEnabled)
    {
        if (target != null && target.enabled != isEnabled) target.enabled = isEnabled;
    }

    // 赤と青のサイレンを交互に点灯する(スタン中は両方消す)
    private void UpdateSiren(CSE_SecurityDroneState state)
    {
        if (_bodyRenderer == null) return;

        int phase = Mathf.FloorToInt(Time.time / _sirenInterval) % 2 == 0 ? 1 : 2;
        if (state == CSE_SecurityDroneState.Stunned) phase = 0;
        if (phase == _sirenPhase) return;

        _sirenPhase = phase;
        SetSirenLit(_redSirenMaterialIndex, phase == 1);
        SetSirenLit(_blueSirenMaterialIndex, phase == 2);
    }

    // サイレンの1色を、点ける(マテリアル本来の色)・消す(光を消して暗くする)
    private void SetSirenLit(int materialIndex, bool isLit)
    {
        // sharedMaterialsは呼ぶたびに配列を作るので、最初の1回だけ取る
        if (_bodyMaterials == null) _bodyMaterials = _bodyRenderer.sharedMaterials;
        Material[] materials = _bodyMaterials;
        if (materialIndex >= materials.Length || materials[materialIndex] == null) return;

        if (isLit)
        {
            _bodyRenderer.SetPropertyBlock(null, materialIndex);
            return;
        }

        _propertyBlock.Clear();
        _propertyBlock.SetColor(_emissiveColorId, Color.black);
        if (materials[materialIndex].HasProperty(_baseColorId))
        {
            Color baseColor = materials[materialIndex].GetColor(_baseColorId);
            _propertyBlock.SetColor(_baseColorId, new Color(baseColor.r * _sirenOffBrightness, baseColor.g * _sirenOffBrightness, baseColor.b * _sirenOffBrightness, baseColor.a));
        }
        _bodyRenderer.SetPropertyBlock(_propertyBlock, materialIndex);
    }

    // ファンを回す(スタン中は、だんだん止まる)
    private void UpdateFans(CSE_SecurityDroneState state)
    {
        float targetSpeed = state == CSE_SecurityDroneState.Stunned ? 0.0f : _fanSpeed;
        _currentFanSpeed = Mathf.MoveTowards(_currentFanSpeed, targetSpeed, _fanAcceleration * Time.deltaTime);
        _fanAngle = Mathf.Repeat(_fanAngle + _currentFanSpeed * Time.deltaTime, 360.0f);

        Quaternion spin = Quaternion.AngleAxis(_fanAngle, Vector3.up);
        for (int i = 0; i < _fans.Length; i++)
        {
            if (_fans[i] != null) _fans[i].localRotation = _fanBaseRotations[i] * spin;
        }
    }
}
