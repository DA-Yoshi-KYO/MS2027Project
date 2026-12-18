using UnityEngine;

/*
 * ムービー(オープニングの映像①②③・奇襲・鎌)のプレハブに付ける、ムービーのカメラの目印
 * インスペクター(CSED_OpeningMovieSetupEditor)の「カメラの視点で見る」で、このカメラの視点からTimelineをプレビューする
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・ゲーム中は何もしない(カメラを持つだけ)
 * ・前は、キャラ・動き・カットの設定を持ち、「Timelineに反映」でTimelineを作り直していたが、消した
 *   (作り直すと手で直したクリップの値が消えるため)。Timelineは直接直す
 * ・目印は、ムービーの中の空のオブジェクト(Marks・Camerasの下)。シーンビューでドラッグして直す
 */
// ========================================

public class CS_OpeningMovieSetup : MonoBehaviour
{
    [Tooltip("ムービーを映すカメラ")]
    [SerializeField] private Camera _movieCamera;

    public Camera movieCamera => _movieCamera;
}
