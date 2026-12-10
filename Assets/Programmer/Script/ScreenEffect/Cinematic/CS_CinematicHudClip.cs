using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

/*
 * 画面演出トラックのクリップ: 監視カメラの文字(カメラ番号・日時)を画面に出す
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・クリップの間だけ文字を出す。文字はクリップごとに決める(カットごとに別のカメラ番号にできる)
 * ・文字はUI(CS_UICameraHud〇〇、MVP)で出す。CS_CinematicCameraEffectがModelを作って文字を渡す
 *   表示するView・Presenterは、ムービーのプレハブの中のCameraHudCanvasに置いてある
 * ・UIはゲームで流した時だけ動く(Timelineの画面で時間を動かしただけでは出ない)
 * ・同じ時間に2つ重ねた時は、後に読まれた方の文字を出す
 */
// ========================================

[System.Serializable]
public class CS_CinematicHudClip : PlayableAsset, ITimelineClipAsset
{
    [Tooltip("カメラ番号(例: LivingArea00153)")]
    [SerializeField] private string _cameraName = "LivingArea00153";

    [Tooltip("日時(例: 2127/01/11(SAT))")]
    [SerializeField] private string _dateText = "2127/01/11(SAT)";

    public ClipCaps clipCaps => ClipCaps.None;

    public override Playable CreatePlayable(PlayableGraph graph, GameObject owner)
    {
        ScriptPlayable<CS_CinematicHudBehaviour> playable = ScriptPlayable<CS_CinematicHudBehaviour>.Create(graph);
        CS_CinematicHudBehaviour behaviour = playable.GetBehaviour();
        behaviour.cameraName = _cameraName;
        behaviour.dateText = _dateText;
        return playable;
    }
}

public class CS_CinematicHudBehaviour : CS_CinematicEffectBehaviour
{
    public string cameraName;
    public string dateText;

    public override void Accumulate(CS_CinematicEffectState state, float progress, float weight)
    {
        state.SetHud(cameraName, dateText);
    }
}
