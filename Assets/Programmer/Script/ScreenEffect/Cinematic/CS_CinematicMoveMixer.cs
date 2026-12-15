using UnityEngine;
using UnityEngine.Playables;

/*
 * 移動トラック(CS_CinematicMoveTrack)の、今の時間のクリップの位置・向きを、割り当て先のTransformへ入れるクラス
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・クリップを重ねた(ブレンドした)時は、重みで位置・向きを混ぜる
 * ・どのクリップも効いていない時間は、何もしない(最後に置いた所に残る)
 * ・画角は、一番重いクリップの物を使う(0なら変えない)
 */
// ========================================

public class CS_CinematicMoveMixer : PlayableBehaviour
{
    public override void ProcessFrame(Playable playable, FrameData info, object playerData)
    {
        Transform target = playerData as Transform;
        if (target == null) return;

        Vector3 position = Vector3.zero;
        Quaternion rotation = Quaternion.identity;
        float totalWeight = 0f;
        float fieldOfView = 0f;
        float heaviest = 0f;

        int inputCount = playable.GetInputCount();
        for (int i = 0; i < inputCount; i++)
        {
            float weight = playable.GetInputWeight(i);
            if (weight <= 0f) continue;

            Playable input = playable.GetInput(i);
            if (input.GetPlayableType() != typeof(CS_CinematicMoveBehaviour)) continue;

            CS_CinematicMoveBehaviour behaviour = ((ScriptPlayable<CS_CinematicMoveBehaviour>)input).GetBehaviour();
            double duration = input.GetDuration();
            float progress = duration > 0d ? Mathf.Clamp01((float)(input.GetTime() / duration)) : 0f;
            if (!behaviour.TryEvaluate(progress, out Vector3 clipPosition, out Quaternion clipRotation)) continue;

            if (weight > heaviest) { heaviest = weight; fieldOfView = behaviour.fieldOfView; }
            totalWeight += weight;
            position += clipPosition * weight;
            rotation = totalWeight > weight ? Quaternion.Slerp(rotation, clipRotation, weight / totalWeight) : clipRotation;
        }

        if (totalWeight <= 0f) return;

        target.SetPositionAndRotation(position / totalWeight, rotation);

        if (fieldOfView > 0f && target.TryGetComponent(out Camera targetCamera)) targetCamera.fieldOfView = fieldOfView;
    }
}
