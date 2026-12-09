using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

/*
 * 画面演出トラックのクリップ: 一瞬グッと寄る(カメラの画角を狭める)
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・Zoom Rateは一番寄った時の画角の倍率(0.75なら画角が3/4になり、少し大きく映る)
 * ・寄り具合はZoom Curve(横はクリップの始め0〜終わり1、縦は0〜1。1の時にZoom Rateになる)
 *   既定は、すばやく寄ってからゆっくり戻る
 */
// ========================================

[System.Serializable]
public class CS_CinematicZoomClip : PlayableAsset, ITimelineClipAsset
{
    [Tooltip("一番寄った時の画角の倍率(1より小さいと寄る、大きいと引く)")]
    [Range(0.2f, 2f)]
    [SerializeField] private float _zoomRate = 0.75f;

    [Tooltip("寄り具合(横: クリップの始め0〜終わり1、縦: 0〜1)")]
    [SerializeField] private AnimationCurve _zoomCurve = new AnimationCurve(
        new Keyframe(0f, 0f, 0f, 12f), new Keyframe(0.12f, 1f, 0f, 0f), new Keyframe(1f, 0f, 0f, 0f));

    public ClipCaps clipCaps => ClipCaps.Blending;

    public override Playable CreatePlayable(PlayableGraph graph, GameObject owner)
    {
        ScriptPlayable<CS_CinematicZoomBehaviour> playable = ScriptPlayable<CS_CinematicZoomBehaviour>.Create(graph);
        CS_CinematicZoomBehaviour behaviour = playable.GetBehaviour();
        behaviour.zoomRate = _zoomRate;
        behaviour.zoomCurve = _zoomCurve;
        return playable;
    }
}

public class CS_CinematicZoomBehaviour : CS_CinematicEffectBehaviour
{
    public float zoomRate;
    public AnimationCurve zoomCurve;

    public override void Accumulate(CS_CinematicEffectState state, float progress, float weight)
    {
        float amount = (zoomCurve != null ? Mathf.Clamp01(zoomCurve.Evaluate(progress)) : 1f) * weight;
        state.MultiplyZoom(Mathf.Lerp(1f, zoomRate, amount));
    }
}
