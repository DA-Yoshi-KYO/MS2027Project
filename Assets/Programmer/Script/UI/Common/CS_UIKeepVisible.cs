/* ================================================
 *
 * ================================================
 * 制作者：吉田京志郎
 * ------------------------------------------------
 * 2026-12-08 | 初回作成(オープニングの待ちの間・ムービーの間も出しておくUIの目印)
 * ================================================ */

using UnityEngine;

/// <summary>
/// 画面のUIを隠す場面でも、隠さずに出しておくUIに付ける目印。
///
/// ・During Movie: ムービー(CS_TimelineMovie)の間も隠さない。ムービー用の黒い帯(Letterbox)のキャンバスに付ける
///   (一番上のキャンバスに付けた時だけ見る)
/// ・During Opening Wait: ソロのオープニングの待ち(SA待ち・奇襲待ち)の間も隠さない。ハイドマーカー・ロックオンに付ける
///   (CS_PlayerOpening が、これの付いていないUIを隠す)
/// ・目印なので、これ自体は何もしない
/// </summary>
[DisallowMultipleComponent]
public class CS_UIKeepVisible : MonoBehaviour
{
    [SerializeField] private bool _duringMovie;
    [SerializeField] private bool _duringOpeningWait;

    public bool duringMovie => _duringMovie;
    public bool duringOpeningWait => _duringOpeningWait;

    /// <summary>
    /// ムービーの間も出しておくキャンバスか
    /// </summary>
    public static bool KeepsDuringMovie(Component target)
    {
        CS_UIKeepVisible keep = target.GetComponent<CS_UIKeepVisible>();
        return keep != null && keep.duringMovie;
    }

    /// <summary>
    /// オープニングの待ちの間も出しておくUIか(target自身に目印が付いているか)
    /// </summary>
    public static bool KeepsDuringOpeningWait(Component target)
    {
        CS_UIKeepVisible keep = target.GetComponent<CS_UIKeepVisible>();
        return keep != null && keep.duringOpeningWait;
    }

    /// <summary>
    /// targetの子孫(自身を含む)に、オープニングの待ちの間も出しておくUIがあるか
    /// </summary>
    public static bool ContainsOpeningWaitKeep(Transform target)
    {
        foreach (CS_UIKeepVisible keep in target.GetComponentsInChildren<CS_UIKeepVisible>(true))
        {
            if (keep.duringOpeningWait) return true;
        }
        return false;
    }
}
