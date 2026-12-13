using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

/*
 * 画面演出トラックのクリップ: 黒背景の上に、文字とロゴを出す(PRESENT BY + チームロゴ、タイトルロゴなど)
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・クリップの間だけ、画面全体を黒で覆って、文字とロゴを真ん中に出す。中身はクリップごとに決める
 * ・表示はUI(CS_UIMovieTitle〇〇、MVP)。CS_CinematicCameraEffectがModelを作って中身を渡す
 *   表示するView・Presenterは、ムービーのプレハブの中のMovieTitleCanvasに置いてある
 * ・ロゴの画像が空なら、代わりの文字を出す(画像ができるまでの仮置き)
 * ・Timelineの画面で時間を動かした時(プレビュー)も、Gameビューに出る(保存しない一時的な複製で見せる。CS_CinematicCameraEffect)
 * ・同じ時間に2つ重ねた時は、後に読まれた方を出す
 */
// ========================================

[System.Serializable]
public class CS_CinematicTitleClip : PlayableAsset, ITimelineClipAsset
{
    [Tooltip("ロゴの上に出す文字(例: PRESENT BY。空なら出さない)")]
    [SerializeField] private string _headText = "PRESENT BY";

    [Tooltip("ロゴの画像(空なら下の文字を代わりに出す)")]
    [SerializeField] private Sprite _logoSprite;

    [Tooltip("ロゴの画像が無い時に、代わりに出す文字")]
    [SerializeField] private string _logoText = "MS2027";

    public ClipCaps clipCaps => ClipCaps.None;

    public override Playable CreatePlayable(PlayableGraph graph, GameObject owner)
    {
        ScriptPlayable<CS_CinematicTitleBehaviour> playable = ScriptPlayable<CS_CinematicTitleBehaviour>.Create(graph);
        CS_CinematicTitleBehaviour behaviour = playable.GetBehaviour();
        behaviour.headText = _headText;
        behaviour.logoText = _logoText;
        behaviour.logoSprite = _logoSprite;
        return playable;
    }
}

public class CS_CinematicTitleBehaviour : CS_CinematicEffectBehaviour
{
    public string headText;
    public string logoText;
    public Sprite logoSprite;

    public override void Accumulate(CS_CinematicEffectState state, float progress, float weight)
    {
        state.SetTitle(headText, logoText, logoSprite);
    }
}
