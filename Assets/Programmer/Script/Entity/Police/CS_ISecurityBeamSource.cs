/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-04 | 初回作成
 * 2026-12-11 | 光が真下を向くか(isBeamVertical)を足した
 * ================================================ */

using UnityEngine;

/// <summary>
/// 地面を照らす光を表示する防犯装置(ストリートライト・防犯カメラ)が実装するインターフェース
/// 光の形を作るために使う(CS_SecurityBeam)
/// </summary>
public interface ISecurityBeamSource
{
    // 今、光を表示するか
    bool isShining { get; }

    // 地面を照らす円の直径(m)と、円の中心(ワールド座標)
    float beamDiameter { get; }
    Vector3 beamFloorCenter { get; }

    // 光が出る所の位置(ワールド座標)と半径(m)
    Vector3 beamLensPosition { get; }
    float beamLensRadius { get; }

    // 光が、いつも真下を向くか(trueなら、光の形を作り直さず、縦の大きさだけで高さを合わせる)
    bool isBeamVertical { get; }
}
