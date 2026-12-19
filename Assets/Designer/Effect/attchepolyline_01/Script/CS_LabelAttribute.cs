using UnityEngine;

/*
 * Inspector に出す項目名を日本語にする属性
 * 描画は Editor/CS_LabelDrawer
 *
 * 制作者：吉本竜
 */

// ========================================
/*
 * メモ
 * ・[SerializeField, CS_Label("移動の速さ")] のように付ける
 * ・スライダーにしたい時は [Range] ではなく CS_Label("名前", 最小, 最大) を使う
 *   (Range と一緒に付けると、どちらか一方しか効かないため)
 * ・説明は Unity の [Tooltip("...")] をそのまま付ければ、項目にマウスを乗せた時に出る
 * ・配列・リストには付けない(要素1つ1つの名前になってしまう)
 */
// ========================================

public class CS_LabelAttribute : PropertyAttribute
{
    public readonly string label;
    public readonly bool hasRange;
    public readonly float min;
    public readonly float max;

    public CS_LabelAttribute(string label)
    {
        this.label = label;
    }

    public CS_LabelAttribute(string label, float min, float max)
    {
        this.label = label;
        hasRange = true;
        this.min = min;
        this.max = max;
    }
}
