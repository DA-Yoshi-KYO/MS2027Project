using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

/*
 * 画面演出トラックのクリップ: 追う相手(プレイヤーなど)のシルエットの所だけ、または画面全体の映像をデジタルに乱す(ノイズ)
 * 速すぎてカメラが追いつけない、という速さの演出や、場面の切り替わりに使う
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・追う相手は、ムービー(PlayableDirectorのGameObject)からの道のり(例: Actors/Player)で指定する
 *   参照の表を使わないので、ムービーを置いた先の上書きにならない
 * ・乱れる範囲は、追う相手のモデルのシルエットを、Expandだけ周りへ広げた形(ひと回り大きいシルエット)
 *   追う相手の子にあるモデル(MeshRenderer・SkinnedMeshRenderer)を全部使う。画面の奥行きと比べるので、壁などに隠れている所には出ない
 * ・Full Screenをオンにすると、追う相手を使わずに画面全体を乱す。黒背景の上の文字とロゴ(CS_CinematicTitleClip)が出ていれば、それも一緒に乱れる
 *   (監視カメラの文字・上下の黒い帯はUIなので乱れない)
 * ・強さの変わり方はStrength Curve(横はクリップの始め0〜終わり1)
 * ・乱れ方の細かい値(帯の大きさ・ずれる量など)はCSV_GlitchNoiseの既定値を使う(画面全体の時は、CS_CinematicCameraEffectの「画面全体のグリッジ」の値)
 * ・実際の描画はCS_CinematicCameraEffectが、CSV_GlitchNoiseのVolumeを作ってかける
 */
// ========================================

[System.Serializable]
public class CS_CinematicGlitchClip : PlayableAsset, ITimelineClipAsset
{
    [Tooltip("オンにすると画面全体を乱す(追う相手は使わない)")]
    [SerializeField] private bool _fullScreen = false;

    [Tooltip("追う相手の、ムービーからの道のり(例: Actors/Player)")]
    [SerializeField] private string _targetPath = "Actors/Player";

    [Tooltip("シルエットを周りへ広げる幅(画面の高さを1とした長さ。0.01で画面の高さの1%)")]
    [Range(0f, 0.1f)]
    [SerializeField] private float _expand = 0.01f;

    [Tooltip("全体の強さ")]
    [Range(0f, 1f)]
    [SerializeField] private float _intensity = 1f;

    [Tooltip("強さの変わり方(横: クリップの始め0〜終わり1、縦: 0〜1)")]
    [SerializeField] private AnimationCurve _strengthCurve = new AnimationCurve(
        new Keyframe(0f, 0f), new Keyframe(0.2f, 1f), new Keyframe(0.7f, 1f), new Keyframe(1f, 0f));

    public ClipCaps clipCaps => ClipCaps.Blending;

    public override Playable CreatePlayable(PlayableGraph graph, GameObject owner)
    {
        ScriptPlayable<CS_CinematicGlitchBehaviour> playable = ScriptPlayable<CS_CinematicGlitchBehaviour>.Create(graph);
        CS_CinematicGlitchBehaviour behaviour = playable.GetBehaviour();
        behaviour.fullScreen = _fullScreen;
        behaviour.target = owner != null && !string.IsNullOrEmpty(_targetPath) ? owner.transform.Find(_targetPath) : null;
        behaviour.expand = _expand;
        behaviour.intensity = _intensity;
        behaviour.strengthCurve = _strengthCurve;
        return playable;
    }
}

public class CS_CinematicGlitchBehaviour : CS_CinematicEffectBehaviour
{
    public bool fullScreen;
    public Transform target;
    public float expand;
    public float intensity;
    public AnimationCurve strengthCurve;

    public override void Accumulate(CS_CinematicEffectState state, float progress, float weight)
    {
        if (!fullScreen && target == null) return;

        float strength = (strengthCurve != null ? Mathf.Max(0f, strengthCurve.Evaluate(progress)) : 1f) * intensity * weight;
        if (fullScreen) state.AddScreenGlitch(strength);
        else state.AddGlitch(target, expand, strength);
    }
}
