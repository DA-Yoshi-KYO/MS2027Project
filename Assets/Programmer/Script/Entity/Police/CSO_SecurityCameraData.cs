/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-04 | 初回作成
 * ================================================ */

using UnityEngine;

/// <summary>
/// 防犯カメラのデータを管理するScriptableObject
/// 視線の動く速さ・距離・大きさは、置く場所ごとに変えられるよう、CS_SecurityCameraのインスペクタで設定する
/// </summary>
[CreateAssetMenu(menuName = "Police/Security Camera Data")]
public class CSO_SecurityCameraData : ScriptableObject
{
    [SerializeField, Min(0.1f)]
    [Tooltip("プレイヤーを見つけてから、赤と青で点滅する時間(秒)。同じプレイヤーは、この間は知らせ直さない")]
    private float _flashDuration = 2.0f;
    public float flashDuration => _flashDuration;

    [SerializeField, Min(0f)]
    [Tooltip("追いかけているプレイヤーが物の陰に入ってから、追うのをやめるまでの時間(秒)")]
    private float _loseDelay = 0.5f;
    public float loseDelay => _loseDelay;

    [SerializeField, Min(0.1f)]
    [Tooltip("追うのをやめた後、視線を元の動きの位置へ戻す速さ(m/秒)")]
    private float _returnSpeed = 8.0f;
    public float returnSpeed => _returnSpeed;
}
