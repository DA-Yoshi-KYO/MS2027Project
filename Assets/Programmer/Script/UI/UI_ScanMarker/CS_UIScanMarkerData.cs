/* ================================================
 *
 * ================================================
 * 制作者：吉田京志郎
 * ------------------------------------------------
 * 2026-11-02 | 初回作成
 * 2026-11-29 | 距離による遅れを付けずに出す指定を追加
 * ================================================ */

using UnityEngine;

/// <summary>
/// スキャンの目印1つ分の表示内容
/// </summary>
public readonly struct CS_UIScanMarkerData
{
    public readonly CSE_UIScanTargetType type;  // 相手の種類
    public readonly Vector3 worldPosition;      // 相手の足元の位置(悪人グループはメンバーの中心)
    public readonly float distance;             // 自分からの距離(m)
    public readonly float crimeProgress;        // 犯罪完遂度(0〜1)。悪人グループだけ使う
    public readonly bool showImmediately;       // 距離による遅れを付けずに、すぐ出すか

    public CS_UIScanMarkerData(
        CSE_UIScanTargetType type,
        Vector3 worldPosition,
        float distance,
        float crimeProgress = 0f,
        bool showImmediately = false)
    {
        this.type = type;
        this.worldPosition = worldPosition;
        this.distance = distance;
        this.crimeProgress = Mathf.Clamp01(crimeProgress);
        this.showImmediately = showImmediately;
    }
}
