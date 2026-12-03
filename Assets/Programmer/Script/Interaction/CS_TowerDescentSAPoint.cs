using UnityEngine;

/*
 * ソロで、タワーの屋上から攻略エリアへ降下するためだけのSAポイント
 * 仕様はConfluence「ゲームループ」の「スタート時の演出(ソロ)」。Issue #647
 *
 * 制作者：　秋野翔太
 */

// ========================================
/*
 * メモ
 * ・置き方(プランナー): タワーの屋上の、各エリアの方向の壁際に1つずつ置く(生活・エネルギー・インフラで計3つ)
 *   _area           : このSAポイントで降りる先のエリア(CS_CrimeArea)
 *   StandPoint(基底): 降りた先の着地点(エリアの地面)。ここへSAで飛ぶ
 *   SAReachBox(基底): 屋上の壁際に置く箱。プレイヤーがこの中に入るとSAのボタン(強調UI)が出る
 *   _markerPoint    : 強調UI(SAのボタン)を出す位置(屋上の壁際。空ならSAReachBoxの位置)
 * ・有効・無効はCS_TowerDescentControllerが決める(今攻略するエリアの降下ポイントだけ、降下が済むまで有効)
 *   最初は無効にしておく(Awakeで無効にする。コントローラーが有効にする)
 * ・着地点ははるか下で画面に映らないことが多いので、立つ位置が見えているかは見ない(needsSightToStandPoint = false)
 *   強調UIの位置(_markerPoint)が画面に映っていれば飛べる
 * ・飛ぶ速さは_pullSpeed(m/秒)。屋上から地面まで遠いので、ふつうのSAより速くする
 */
// ========================================

public class CS_TowerDescentSAPoint : CS_SAPoint
{
    [SerializeField] private CS_CrimeArea _area;                       // 降りる先のエリア
    [SerializeField] private Transform _markerPoint;                   // 強調UI(SAのボタン)を出す位置(屋上の壁際。空ならSAReachBoxの位置)
    [SerializeField][Min(1f)] private float _pullSpeed = 70f;         // 降下する速さ(m/秒)

    public CS_CrimeArea area => _area;
    public override float pullSpeed => _pullSpeed;
    public override bool needsSightToStandPoint => false;
    public override Transform markerTransform => _markerPoint != null ? _markerPoint : (reachBox != null ? reachBox : standTransform);

    private void Awake()
    {
        // 最初は無効(CS_TowerDescentControllerが、今攻略するエリアの分だけ有効にする)
        enabled = false;
    }
}
