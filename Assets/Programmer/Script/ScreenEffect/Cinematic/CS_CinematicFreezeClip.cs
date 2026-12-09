using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

/*
 * 画面演出トラックのクリップ: その瞬間でムービーを止める(ヒットストップ・アニメの「止め」)
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・クリップの始めに来た時、ムービー(CS_TimelineMovie)をHold Seconds秒だけ止める。止めている間は絵が止まる(揺れのクリップは揺れ続ける)
 * ・クリップの長さは何秒でもよい(始めの位置だけを見る)。短く置いておけばよい
 * ・CS_TimelineMovieで流している時だけ効く(Timelineの画面でのプレビューでは止まらない)
 */
// ========================================

[System.Serializable]
public class CS_CinematicFreezeClip : PlayableAsset, ITimelineClipAsset
{
    [Tooltip("止める秒数(実時間)")]
    [Min(0f)]
    [SerializeField] private float _holdSeconds = 0.2f;

    public ClipCaps clipCaps => ClipCaps.None;

    public override double duration => 0.1d;

    public override Playable CreatePlayable(PlayableGraph graph, GameObject owner)
    {
        ScriptPlayable<CS_CinematicFreezeBehaviour> playable = ScriptPlayable<CS_CinematicFreezeBehaviour>.Create(graph);
        playable.GetBehaviour().holdSeconds = _holdSeconds;
        return playable;
    }
}

public class CS_CinematicFreezeBehaviour : CS_CinematicEffectBehaviour
{
    public float holdSeconds;

    public override void OnBehaviourPlay(Playable playable, FrameData info)
    {
        if (!Application.isPlaying) return;

        PlayableDirector director = playable.GetGraph().GetResolver() as PlayableDirector;
        CS_TimelineMovie movie = director != null ? director.GetComponent<CS_TimelineMovie>() : null;
        if (movie != null) movie.Hold(holdSeconds);
    }
}
