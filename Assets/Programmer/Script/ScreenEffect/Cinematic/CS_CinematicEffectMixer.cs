using UnityEngine;
using UnityEngine.Playables;

/*
 * 画面演出トラック(CS_CinematicEffectTrack)の、今の時間にかかっているクリップの効果をまとめてカメラへ渡すクラス
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・毎回の評価で、効いているクリップ(重みが0より大きい物)の効果を足し合わせ、CS_CinematicCameraEffectへ渡す
 *   揺れ: 強さは足し合わせ、速さは一番強い揺れの物を使う / 寄り: 倍率を掛け合わせる / 画面効果: Profileごとに重みを足す(1まで)
 * ・トラックが止まった(ムービーが終わった・プレビューをやめた)ら、効果を全部外す
 */
// ========================================

public class CS_CinematicEffectMixer : PlayableBehaviour
{
    private CS_CinematicCameraEffect _effect;
    private readonly CS_CinematicEffectState _state = new CS_CinematicEffectState();

    public override void ProcessFrame(Playable playable, FrameData info, object playerData)
    {
        Camera targetCamera = playerData as Camera;
        if (targetCamera == null) return;

        if (_effect == null) _effect = CS_CinematicCameraEffect.GetOrAdd(targetCamera);

        _state.Clear();
        int inputCount = playable.GetInputCount();
        for (int i = 0; i < inputCount; i++)
        {
            float weight = playable.GetInputWeight(i);
            if (weight <= 0f) continue;

            Playable input = playable.GetInput(i);
            if (!typeof(CS_CinematicEffectBehaviour).IsAssignableFrom(input.GetPlayableType())) continue;

            CS_CinematicEffectBehaviour behaviour = ((ScriptPlayable<CS_CinematicEffectBehaviour>)input).GetBehaviour();
            double duration = input.GetDuration();
            float progress = duration > 0d ? Mathf.Clamp01((float)(input.GetTime() / duration)) : 0f;
            behaviour.Accumulate(_state, progress, weight);
        }

        _effect.SetState(_state);
    }

    public override void OnPlayableDestroy(Playable playable)
    {
        if (_effect != null) _effect.ClearState();
        _effect = null;
    }

    public override void OnGraphStop(Playable playable)
    {
        if (_effect != null) _effect.ClearState();
    }
}
