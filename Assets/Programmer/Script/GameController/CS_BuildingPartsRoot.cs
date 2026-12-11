using UnityEngine;

/*
 * 建物の部品(Area01〜03)の一番上に付ける目印。中身の処理は無い
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・部品が約9万個あり、編集中に出しておくとシーンビュー・プレハブモードが重い。そのため、これを付けた物は非アクティブのまま保存する
 * ・Play開始時とビルド時は、CSED_BuildingPartsActivator がオンにする(その後、CSED_BuildingMeshCombiner が結合する)
 * ・編集中は、CSED_CityPreview が代わりに「編集用の街」(部品を結合した見た目だけの物。保存しない)を出す
 * ・部品を直接触りたい時は、メニュー「Tools/建物/ゲーム用の部品を表示する」
 */
// ========================================

[DisallowMultipleComponent]
public class CS_BuildingPartsRoot : MonoBehaviour
{
}
