using UnityEngine;

/*
 * ソロのオープニングで、通路を照らすサーチライト(防犯ライトのドローン)の周回
 * 付けた物を、置いた位置を中心に、前後(青い矢印の向き)へ細長い輪を描いて、一定の速さで回す。光は真下の地面を照らす
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・見た目だけの演出(見つかる判定は無い)。OpeningStage > 2_SAWait > SearchLights の下に置き、オープニングの間だけ出す(CS_OpeningStageのOpening Only Objects)
 * ・ドローンと光は、本編の防犯ライト(SecurityLight.prefab)の Model と Beam を写した物。光は CS_SecurityBeam が、このクラスの値(ISecurityBeamSource)を見て描く
 * ・本編の CS_SecurityLight は使わない(オープニングの間は隠され、ソロでは今のエリアでないと消えるため)
 * ・輪の中心は、置いた時の位置(Awakeで覚える)。置く高さは地面に合わせる
 * ・同じ輪を回す物は、全部同じ位置・向きに置いて、_phaseをずらす(4台なら0・0.25・0.5・0.75で等間隔)
 * ・輪は、2本のまっすぐな道と、両端の半円。右側を前へ進み、左側を後ろへ戻る
 */
// ========================================

public class CS_OpeningSearchLight : MonoBehaviour, ISecurityBeamSource
{
    [Header("周回")]
    [SerializeField][Min(0.1f)] private float _loopLength = 30f;       // 輪の前後の長さ(m。両端の半円も含む)
    [SerializeField][Min(0.1f)] private float _loopWidth = 10.2f;      // 輪の左右の幅(m。長さより大きくしない)
    [SerializeField][Min(0.01f)] private float _moveSpeed = 10f;       // 動く速さ(m/秒)
    [SerializeField][Range(0f, 1f)] private float _phase;              // 動き始めのずれ(0〜1で1周分)

    [Header("光")]
    [SerializeField] private Transform _model;                         // ドローンのモデル(光が出る所の基準)
    [SerializeField][Min(0.5f)] private float _diameter = 12f;         // 地面を照らす円の直径(m)

    // モデルが元の大きさの時の、中心から下のレンズまでの長さとレンズの半径(m。CS_SecurityLightと同じ)
    private const float LensDrop = 0.31f;
    private const float LensRadius = 0.15f;

    private const float FloorOffset = 0.05f;   // 光の円を地面から浮かせる高さ(m。地面と重なってちらつかないように)

    private Vector3 _basePosition;

    // ========================================
    // 光の表示(CS_SecurityBeam)に渡す値
    // ========================================

    public bool isShining => _model != null;
    public float beamDiameter => _diameter;
    public Vector3 beamFloorCenter => transform.position + Vector3.up * FloorOffset;
    public Vector3 beamLensPosition => _model.position + Vector3.down * (LensDrop * _model.lossyScale.y);
    public float beamLensRadius => LensRadius * _model.lossyScale.y;
    public bool isBeamVertical => true;

    private void Awake()
    {
        _basePosition = transform.localPosition;
    }

    private void Update()
    {
        transform.localPosition = _basePosition + transform.localRotation * GetLoopOffset();
    }

    // 輪の中心から見た、今の位置(右がX、前がZ)
    private Vector3 GetLoopOffset()
    {
        float radius = Mathf.Min(_loopWidth, _loopLength) * 0.5f;
        float straight = _loopLength - radius * 2f;
        float arc = Mathf.PI * radius;
        float half = straight + arc;   // 輪の半周(まっすぐな道1本と、半円1つ)

        float travelled = Mathf.Repeat(Time.time * _moveSpeed + _phase * half * 2f, half * 2f);
        // 後ろの半周は、前の半周を180度回した形
        float sign = travelled < half ? 1f : -1f;
        float distance = travelled < half ? travelled : travelled - half;

        if (distance < straight) return new Vector3(radius, 0f, distance - straight * 0.5f) * sign;

        float angle = (distance - straight) / radius;
        return new Vector3(Mathf.Cos(angle) * radius, 0f, straight * 0.5f + Mathf.Sin(angle) * radius) * sign;
    }
}
