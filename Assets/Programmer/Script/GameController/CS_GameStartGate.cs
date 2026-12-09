using UnityEngine;

/*
 * ゲームが始まるまで待たせるクラス(ソロのオープニング・スタート時のカメラの演出の間)
 * 待っている間は、タイマー・悪人・警察・警備(監視カメラ・ドローン・ライト・レーザー)・NPCのプレイヤー・ランダムイベントが進まない
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・Time.timeScaleは止めない(オープニングでSAを物理で動かすため)。代わりに、止めたいスクリプトが自分でisHeldを見て進めない
 *   isHeldを見ている所: CS_TimerController / CS_SoloAreaProgression / CS_VillainSpawner / CS_VillainCombat / CS_PoliceBrain /
 *   CS_PoliceAlertManager / CS_SecurityCamera / CS_SecurityDrone / CS_SecurityLight / CS_SecurityLaser / CS_RandomEventManager /
 *   CS_Player.canAct(NPCのプレイヤーも動かない)
 * ・待たせるのはCS_PlayerIntroCamera(ソロのみ。演出が終わったら放す)。マルチは今まで通りCS_PlayerIntroCamera.isMatchHeldで待つ
 * ・自分の画面だけの状態なので通信はしない(ソロはオフライン)
 */
// ========================================

public static class CS_GameStartGate
{
    private static bool s_isHeld;

    public static bool isHeld => s_isHeld;   // ゲームが始まるのを待っている間か

    // Domain Reloadオフ対策(再生のたびに消す)
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        s_isHeld = false;
    }

    // 待たせる・放す
    public static void SetHeld(bool held)
    {
        s_isHeld = held;
    }
}
