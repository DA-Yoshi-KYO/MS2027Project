using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

/*
 * 移動トラック(CS_CinematicMoveTrack)のクリップ: 始めの目印から終わりの目印へ動かす
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・Move Curveの横はクリップの始め0〜終わり1、縦は進み具合0(始めの目印)〜1(終わりの目印)
 * ・Face Move Directionがオンなら、進む向きを向く(キャラ用)。オフなら、目印の向きを始めから終わりへなめらかに変える(カメラ用)
 * ・Arc Heightが0より大きければ、途中が高くなる山なりに動く(ジャンプ用)
 * ・Field Of Viewが0より大きく、割り当て先にCameraが付いていれば、その画角にする(カメラ用)
 */
// ========================================

[System.Serializable]
public class CS_CinematicMoveClip : PlayableAsset, ITimelineClipAsset
{
    [Tooltip("始めの目印")]
    [SerializeField] private ExposedReference<Transform> _from;

    [Tooltip("終わりの目印(空なら始めの目印に止めておく)")]
    [SerializeField] private ExposedReference<Transform> _to;

    [Tooltip("進み方(横: クリップの始め0〜終わり1、縦: 始めの目印0〜終わりの目印1)")]
    [SerializeField] private AnimationCurve _moveCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);

    [Tooltip("オンなら進む向きを向く(キャラ用)。オフなら目印の向きに合わせる(カメラ用)")]
    [SerializeField] private bool _faceMoveDirection = true;

    [Tooltip("山なりに動く時の、山の高さ(m)。0ならまっすぐ動く(ジャンプ用)")]
    [Min(0f)]
    [SerializeField] private float _arcHeight = 0f;

    [Tooltip("カメラの画角(度)。0なら変えない")]
    [Min(0f)]
    [SerializeField] private float _fieldOfView = 0f;

    public ClipCaps clipCaps => ClipCaps.Blending;

    public override Playable CreatePlayable(PlayableGraph graph, GameObject owner)
    {
        ScriptPlayable<CS_CinematicMoveBehaviour> playable = ScriptPlayable<CS_CinematicMoveBehaviour>.Create(graph);
        CS_CinematicMoveBehaviour behaviour = playable.GetBehaviour();
        IExposedPropertyTable resolver = graph.GetResolver();
        behaviour.from = _from.Resolve(resolver);
        behaviour.to = _to.Resolve(resolver);
        behaviour.moveCurve = _moveCurve;
        behaviour.faceMoveDirection = _faceMoveDirection;
        behaviour.arcHeight = _arcHeight;
        behaviour.fieldOfView = _fieldOfView;
        return playable;
    }
}

public class CS_CinematicMoveBehaviour : PlayableBehaviour
{
    public Transform from;
    public Transform to;
    public AnimationCurve moveCurve;
    public bool faceMoveDirection;
    public float arcHeight;
    public float fieldOfView;

    // 進み具合(0〜1)での位置と向き
    public bool TryEvaluate(float progress, out Vector3 position, out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;
        if (from == null) return false;

        Transform end = to != null ? to : from;
        float rate = moveCurve != null ? moveCurve.Evaluate(progress) : progress;
        position = Vector3.LerpUnclamped(from.position, end.position, rate);
        position.y += arcHeight * 4f * rate * (1f - rate);   // 真ん中でarcHeight、始めと終わりで0になる放物線

        Vector3 move = end.position - from.position;
        move.y = 0f;
        bool canFace = faceMoveDirection && move.sqrMagnitude > 0.0001f;
        rotation = canFace ? Quaternion.LookRotation(move) : Quaternion.Slerp(from.rotation, end.rotation, rate);
        return true;
    }
}
