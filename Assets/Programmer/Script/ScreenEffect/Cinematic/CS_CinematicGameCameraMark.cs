using UnityEngine;

/*
 * ムービーの最後に、いつものカメラ(プレイヤーのカメラ)へつなぐためのカメラの目印
 * ムービーの中のカメラの目印(Cameras の下)に付ける。流している間、CS_PlayerOpeningがいつものカメラの位置・向きに合わせ続ける
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・いつものカメラの位置は、プレイヤーの立つ所と視点の向きで決まるので、ムービーを作る時には決められない
 *   置いてある位置・向きは、Timelineの画面でプレビューする時の仮の物(ゲームでは流している間に上書きされる)
 * ・この目印へ向かうカットの終わりと、いつものカメラの絵が同じになるので、ムービーが終わって切り替わっても絵が飛ばない
 */
// ========================================

public class CS_CinematicGameCameraMark : MonoBehaviour
{
    // いつものカメラの位置・向きに合わせる
    public void Match(Transform gameCamera)
    {
        if (gameCamera == null) return;
        transform.SetPositionAndRotation(gameCamera.position, gameCamera.rotation);
    }
}
