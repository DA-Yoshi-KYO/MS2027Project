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
 * ・Follow Targetを入れると、追いかけるカメラになる(カメラ用。SAの乗り継ぎなど)
 *   位置: 追う相手の足元から、始めの目印の向き(左右だけ)を基準にFollow Offsetの所(x: 右、y: 上、z: 前)
 *   高さ: 始めの目印から終わりの目印への線(追う相手の足元の通り道)を基準にし、相手がそこから上がった分はFollow Heightの割合だけ付いていく
 *         (1未満にすると、ジャンプで相手が上がった時に、カメラが見上げる角度になる)
 *   向き: 追う相手の足元から、Follow Look Offsetの所を見る
 *   追う相手を動かすトラックは、このトラックより上に置く(先に動かしてから、カメラを合わせるため)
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

    [Tooltip("追いかける相手(入れると追いかけるカメラになる。空なら目印から目印へ動く)")]
    [SerializeField] private ExposedReference<Transform> _followTarget;

    [Tooltip("追いかける時のカメラの位置(相手の足元から。x: 右、y: 上、z: 前。向きは始めの目印の向き)")]
    [SerializeField] private Vector3 _followOffset = new Vector3(0.5f, 0.6f, -2.5f);

    [Tooltip("追いかける時に見る所(相手の足元から。x: 右、y: 上、z: 前)")]
    [SerializeField] private Vector3 _followLookOffset = new Vector3(0f, 1.2f, 1.5f);

    [Tooltip("相手が通り道から上がった分(ジャンプ)に、カメラの高さが付いていく割合(1で同じだけ上がる。小さいほど見上げる)")]
    [Range(0f, 1f)]
    [SerializeField] private float _followHeight = 0.6f;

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
        behaviour.followTarget = _followTarget.Resolve(resolver);
        behaviour.followOffset = _followOffset;
        behaviour.followLookOffset = _followLookOffset;
        behaviour.followHeight = _followHeight;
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
    public Transform followTarget;
    public Vector3 followOffset;
    public Vector3 followLookOffset;
    public float followHeight;

    // 進み具合(0〜1)での位置と向き
    public bool TryEvaluate(float progress, out Vector3 position, out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;
        if (from == null) return false;
        if (followTarget != null) return TryEvaluateFollow(progress, out position, out rotation);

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

    // 追いかけるカメラの位置と向き(相手の後ろの近くに付いていき、ジャンプで上がった分は少しだけ付いていく)
    private bool TryEvaluateFollow(float progress, out Vector3 position, out Quaternion rotation)
    {
        Transform end = to != null ? to : from;
        float rate = moveCurve != null ? moveCurve.Evaluate(progress) : progress;
        float pathY = Mathf.LerpUnclamped(from.position.y, end.position.y, rate);   // 相手の足元の通り道の高さ

        Vector3 forward = Vector3.ProjectOnPlane(from.forward, Vector3.up);
        Quaternion frame = Quaternion.LookRotation(forward.sqrMagnitude > 0.0001f ? forward.normalized : Vector3.forward, Vector3.up);

        Vector3 foot = followTarget.position;
        position = foot + frame * followOffset;
        position.y = pathY + followOffset.y + (foot.y - pathY) * followHeight;

        Vector3 toLook = foot + frame * followLookOffset - position;
        rotation = toLook.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(toLook, Vector3.up) : frame;
        return true;
    }
}
