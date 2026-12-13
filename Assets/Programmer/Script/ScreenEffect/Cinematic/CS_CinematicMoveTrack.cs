using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

/*
 * ムービー(Timeline)で、キャラやカメラを目印から目印へ動かすトラック(移動トラック)
 * トラックの割り当て先は、動かすTransform。クリップに「始めの目印」「終わりの目印」を入れるだけで使える
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・目印(空のオブジェクト)をシーンビューでドラッグすれば、キーを打ち直さなくても道筋が変わる
 * ・クリップ(CS_CinematicMoveClip)の間、始めの目印から終わりの目印まで、Move Curveの進み方で動かす
 *   終わりの目印が空なら、始めの目印に止めておく
 * ・クリップの外の時間では動かさない(最後に置いた所に残る)
 * ・Timelineの画面でプレビューした後は、動かした位置・向きを元に戻す(GatherProperties)
 * ・キャラを動かす時は、モーションを流すAnimatorを子に置き、このトラックでは親を動かす
 *   (同じTransformをAnimationトラックと取り合わないように)
 */
// ========================================

[TrackColor(0.3f, 0.75f, 0.35f)]
[TrackBindingType(typeof(Transform))]
[TrackClipType(typeof(CS_CinematicMoveClip))]
public class CS_CinematicMoveTrack : TrackAsset
{
    public override Playable CreateTrackMixer(PlayableGraph graph, GameObject go, int inputCount)
    {
        return ScriptPlayable<CS_CinematicMoveMixer>.Create(graph, inputCount);
    }

    public override void GatherProperties(PlayableDirector director, IPropertyCollector driver)
    {
        Transform target = director.GetGenericBinding(this) as Transform;
        if (target == null) return;

        driver.AddFromName<Transform>(target.gameObject, "m_LocalPosition");
        driver.AddFromName<Transform>(target.gameObject, "m_LocalRotation");
        if (target.TryGetComponent(out Camera targetCamera)) driver.AddFromName<Camera>(target.gameObject, "field of view");
        base.GatherProperties(director, driver);
    }
}
