using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEngine.Timeline;

/*
 * 画面演出トラックのクリップ: 画面効果(Volume Profile)をかける
 * 集中線・フラッシュ・白黒の決めコマなどは、Profileを替えるだけで作れる
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・用意しているProfile(Assets/Programmer/Volume/Postprocess/)
 *   VO_CinematicSpeedLines: 集中線 / VO_CinematicFlash: 白く飛ばすフラッシュ / VO_CinematicImpact: 白黒・強いコントラストの決めコマ
 *   新しく作る時は、Volume Profileを作ってOverrideを足す(Profileの値がそのままかかる。重みで出し入れする)
 * ・かかり具合はWeight Curve(横はクリップの始め0〜終わり1、縦は0〜1)× Intensity
 *   フラッシュ・決めコマは、クリップを短く(1〜3コマ)してカーブを1のままにすると、アニメのようにパッと切り替わる
 */
// ========================================

[System.Serializable]
public class CS_CinematicVolumeClip : PlayableAsset, ITimelineClipAsset
{
    [Tooltip("かける画面効果")]
    [SerializeField] private VolumeProfile _profile;

    [Tooltip("かかり具合(横: クリップの始め0〜終わり1、縦: 0〜1)")]
    [SerializeField] private AnimationCurve _weightCurve = new AnimationCurve(
        new Keyframe(0f, 0f), new Keyframe(0.15f, 1f), new Keyframe(0.75f, 1f), new Keyframe(1f, 0f));

    [Tooltip("全体の強さ")]
    [Range(0f, 1f)]
    [SerializeField] private float _intensity = 1f;

    public ClipCaps clipCaps => ClipCaps.Blending;

    public override Playable CreatePlayable(PlayableGraph graph, GameObject owner)
    {
        ScriptPlayable<CS_CinematicVolumeBehaviour> playable = ScriptPlayable<CS_CinematicVolumeBehaviour>.Create(graph);
        CS_CinematicVolumeBehaviour behaviour = playable.GetBehaviour();
        behaviour.profile = _profile;
        behaviour.weightCurve = _weightCurve;
        behaviour.intensity = _intensity;
        return playable;
    }
}

public class CS_CinematicVolumeBehaviour : CS_CinematicEffectBehaviour
{
    public VolumeProfile profile;
    public AnimationCurve weightCurve;
    public float intensity;

    public override void Accumulate(CS_CinematicEffectState state, float progress, float weight)
    {
        float curve = weightCurve != null ? Mathf.Clamp01(weightCurve.Evaluate(progress)) : 1f;
        state.AddVolume(profile, curve * intensity * weight);
    }
}
