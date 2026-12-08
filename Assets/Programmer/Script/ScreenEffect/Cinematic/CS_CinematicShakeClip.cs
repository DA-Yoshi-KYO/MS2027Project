using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

/*
 * 画面演出トラックのクリップ: カメラを揺らす
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・カメラの位置(上下左右)と向きを、なめらかなノイズで揺らす。揺れはカメラの向きに対して上下左右
 * ・強さの変わり方はStrength Curve(横はクリップの始め0〜終わり1)。既定は始めが一番強く、だんだん収まる
 * ・揺れの時間はゲームの時間ではなく実時間で進むので、止め(CS_CinematicFreezeClip)の間も揺れ続ける
 */
// ========================================

[System.Serializable]
public class CS_CinematicShakeClip : PlayableAsset, ITimelineClipAsset
{
    [Tooltip("揺れの大きさ(m)")]
    [Min(0f)]
    [SerializeField] private float _positionAmplitude = 0.15f;

    [Tooltip("揺れの角度(度)")]
    [Min(0f)]
    [SerializeField] private float _rotationAmplitude = 1.5f;

    [Tooltip("揺れの速さ(回/秒)")]
    [Min(0f)]
    [SerializeField] private float _frequency = 25f;

    [Tooltip("強さの変わり方(横: クリップの始め0〜終わり1、縦: 0〜1)")]
    [SerializeField] private AnimationCurve _strengthCurve = new AnimationCurve(
        new Keyframe(0f, 1f, 0f, -2f), new Keyframe(1f, 0f, 0f, 0f));

    public ClipCaps clipCaps => ClipCaps.Blending;

    public override Playable CreatePlayable(PlayableGraph graph, GameObject owner)
    {
        ScriptPlayable<CS_CinematicShakeBehaviour> playable = ScriptPlayable<CS_CinematicShakeBehaviour>.Create(graph);
        CS_CinematicShakeBehaviour behaviour = playable.GetBehaviour();
        behaviour.positionAmplitude = _positionAmplitude;
        behaviour.rotationAmplitude = _rotationAmplitude;
        behaviour.frequency = _frequency;
        behaviour.strengthCurve = _strengthCurve;
        return playable;
    }
}

public class CS_CinematicShakeBehaviour : CS_CinematicEffectBehaviour
{
    public float positionAmplitude;
    public float rotationAmplitude;
    public float frequency;
    public AnimationCurve strengthCurve;

    public override void Accumulate(CS_CinematicEffectState state, float progress, float weight)
    {
        float strength = (strengthCurve != null ? Mathf.Max(0f, strengthCurve.Evaluate(progress)) : 1f) * weight;
        state.AddShake(positionAmplitude * strength, rotationAmplitude * strength, frequency);
    }
}
