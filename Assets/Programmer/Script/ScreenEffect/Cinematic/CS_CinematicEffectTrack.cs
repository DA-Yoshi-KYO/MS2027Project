using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

/*
 * ムービー(Timeline)に、アニメのような大げさな画面の演出をかけるトラック(画面演出トラック)
 * トラックの割り当て先は、ムービーを映すCamera。クリップを並べるだけで使える
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・Timelineのトラックを足す所(+)の「CS_CinematicEffectTrack」で足し、割り当て先にムービーのカメラを入れる
 * ・置けるクリップ
 *   CS_CinematicVolumeClip: 画面効果(Volume Profile)をかける。集中線・フラッシュ・白黒の決めコマなど。Profileを替えれば何でもかけられる
 *   CS_CinematicShakeClip : カメラを揺らす
 *   CS_CinematicZoomClip  : 一瞬グッと寄る(画角を狭める)
 *   CS_CinematicFreezeClip: その瞬間でムービーを止める(ヒットストップ・アニメの「止め」)。止めている間も揺れは続く
 *   CS_CinematicGlitchClip: 追う相手(プレイヤーなど)の周りだけ、映像をデジタルに乱す(速さの演出)
 *   CS_CinematicHudClip   : 監視カメラの文字(カメラ番号・日時)を出す。ゲームで流した時だけ出る
 *   CS_CinematicTitleClip : 黒背景の上に文字とロゴを出す(PRESENT BY・タイトルロゴなど)。プレビューでも出る
 * ・同じ時間に重ねて置いてよい(効果は足し合わされる)
 * ・実際にかけるのはカメラに付くCS_CinematicCameraEffect(無ければ流す時に自動で付ける)
 *   ムービーの書き出し(CSED_TimelineMovieExporter)はカメラを残すので、書き出したムービーでもそのまま動く
 * ・止め(CS_CinematicFreezeClip)は、CS_TimelineMovieで流している時だけ効く(Timelineの画面でのプレビューでは止まらない)
 */
// ========================================

[TrackColor(0.95f, 0.35f, 0.2f)]
[TrackBindingType(typeof(Camera))]
[TrackClipType(typeof(CS_CinematicVolumeClip))]
[TrackClipType(typeof(CS_CinematicShakeClip))]
[TrackClipType(typeof(CS_CinematicZoomClip))]
[TrackClipType(typeof(CS_CinematicFreezeClip))]
[TrackClipType(typeof(CS_CinematicGlitchClip))]
[TrackClipType(typeof(CS_CinematicHudClip))]
[TrackClipType(typeof(CS_CinematicTitleClip))]
public class CS_CinematicEffectTrack : TrackAsset
{
    public override Playable CreateTrackMixer(PlayableGraph graph, GameObject go, int inputCount)
    {
        return ScriptPlayable<CS_CinematicEffectMixer>.Create(graph, inputCount);
    }
}
