using UnityEngine;

/*
 * ソロのオープニングで、通路を照らすサーチライト(仮)の首振り
 * 付けた物(スポットライトの付いた物)を、置いた向きを中心に左右・上下へゆっくり振る
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・見た目だけの演出(見つかる判定は無い)。OpeningStage > 2_SAWait > SearchLights の下に置き、オープニングの間だけ出す(CS_OpeningStageのOpening Only Objects)
 * ・光の筋は、スポットライトのVolumetrics(霧に光が当たって見える)で出す。SearchLightsのLocal Volumetric Fogで、通路だけ霧を濃くしている
 * ・振る中心は、置いた時の向き(Awakeで覚える)。向きを変えたい時は、シーンビューで回して置き直す
 * ・ライトごとに_phaseをずらすと、ばらばらに振れる
 */
// ========================================

public class CS_OpeningSearchLight : MonoBehaviour
{
    [SerializeField][Range(0f, 90f)] private float _yawRange = 35f;    // 左右に振る幅(度。中心から片側)
    [SerializeField][Range(0f, 45f)] private float _pitchRange = 8f;   // 上下に振る幅(度。中心から片側)
    [SerializeField][Min(0.01f)] private float _period = 4f;           // 1往復の秒数
    [SerializeField][Range(0f, 1f)] private float _phase;              // 振り始めのずれ(0〜1で1往復分)

    private Quaternion _baseRotation;

    private void Awake()
    {
        _baseRotation = transform.localRotation;
    }

    private void Update()
    {
        // 左右は1往復、上下はその倍の速さで振る(光が8の字を描くように)
        float angle = (Time.time / _period + _phase) * Mathf.PI * 2f;
        float yaw = Mathf.Sin(angle) * _yawRange;
        float pitch = Mathf.Sin(angle * 2f) * _pitchRange;
        transform.localRotation = _baseRotation * Quaternion.Euler(pitch, yaw, 0f);
    }
}
