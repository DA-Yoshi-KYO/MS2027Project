/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-07 | 初回作成
 * ================================================ */

using UnityEngine;

/// <summary>
/// タイトル画面用の、風のようなゆっくりした左右のカメラの揺れ。
/// カメラの親オブジェクトに付け、親を揺らすことでカメラ本体の設定と干渉しないようにする。
/// </summary>
public class CS_TitleCameraSway : MonoBehaviour
{
    // =========================================================
    // Inspector
    // =========================================================

    [Header("全体")]

    [Tooltip("揺れ全体の強さ。0で揺れなし、1で下の揺れ幅どおり。まずここで調整する")]
    [Range(0f, 1f)]
    [SerializeField]
    private float _intensity = 1f;

    [Header("左右の揺れ")]

    [Tooltip("左右に動く幅(メートル)。片側にこの距離まで動く")]
    [Min(0f)]
    [SerializeField]
    private float _positionAmplitude = 0.03f;

    [Tooltip("左右に向きを振る幅(度)。0にすると平行移動だけになる")]
    [Min(0f)]
    [SerializeField]
    private float _yawAmplitude = 0.1f;

    [Header("速さ")]

    [Tooltip("揺れの速さ。小さいほどゆっくり揺れる")]
    [Min(0f)]
    [SerializeField]
    private float _speed = 0.15f;

    [Tooltip("trueの場合、Time.timeScaleの影響を受けずに揺らす")]
    [SerializeField]
    private bool _useUnscaledTime = true;

    // =========================================================
    // 内部フィールド
    // =========================================================

    // Perlin Noiseの取得位置をずらすためのシード。
    // 位置と向きで値を変え、同じ動きにならないようにする。
    private const float SeedRange = 100f;

    private float _seedPosition;
    private float _seedYaw;

    private Vector3 _basePosition;
    private Quaternion _baseRotation;

    // =========================================================
    // Unityイベント
    // =========================================================

    private void Awake()
    {
        // 揺れの基準となる位置と回転を保持する。
        _basePosition = transform.localPosition;
        _baseRotation = transform.localRotation;

        // 起動のたびに違う揺れ方にする。
        _seedPosition = Random.Range(0f, SeedRange);
        _seedYaw = Random.Range(0f, SeedRange);
    }

    private void LateUpdate()
    {
        float time =
            (_useUnscaledTime ? Time.unscaledTime : Time.time) * _speed;

        // 左右(X軸)だけを動かす。
        float positionX =
            SampleNoise(time, _seedPosition) *
            _positionAmplitude *
            _intensity;

        // 左右(Y軸回り)の向きだけを振る。
        float yaw =
            SampleNoise(time, _seedYaw) *
            _yawAmplitude *
            _intensity;

        transform.localPosition =
            _basePosition + new Vector3(positionX, 0f, 0f);

        transform.localRotation =
            _baseRotation * Quaternion.Euler(0f, yaw, 0f);
    }

    private void OnDisable()
    {
        // 無効化されたときは、揺れる前の状態へ戻す。
        transform.localPosition = _basePosition;
        transform.localRotation = _baseRotation;
    }

    // =========================================================
    // ノイズ
    // =========================================================

    /// <summary>
    /// Perlin Noiseを-1〜1の範囲で取得する。
    /// </summary>
    private static float SampleNoise(
        float time,
        float seed)
    {
        return Mathf.PerlinNoise(time, seed) * 2f - 1f;
    }
}