using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering;

/*
 * 画面演出トラックのクリップの中身(効果の足し方)の基底クラスと、足し合わせた効果(CS_CinematicEffectState)
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・progressはクリップの中での進み具合(0 = 始め、1 = 終わり)。各クリップのカーブはこれで読む
 * ・weightはクリップの重み(クリップ同士を重ねてブレンドした時に1より小さくなる)
 */
// ========================================

// (ScriptPlayable<T>で取り出すため、abstractにはしない)
public class CS_CinematicEffectBehaviour : PlayableBehaviour
{
    public virtual void Accumulate(CS_CinematicEffectState state, float progress, float weight)
    {
    }
}

// 今の時間にかける効果をまとめた物
public class CS_CinematicEffectState
{
    public float shakePosition;     // 揺れの大きさ(m)
    public float shakeRotation;     // 揺れの角度(度)
    public float shakeFrequency;    // 揺れの速さ(回/秒)
    public float zoom = 1f;         // 画角の倍率(1より小さいと寄る)
    public readonly Dictionary<VolumeProfile, float> volumeWeights = new Dictionary<VolumeProfile, float>();

    private float _strongestShake;

    public bool hasShake => shakePosition > 0f || shakeRotation > 0f;

    public void Clear()
    {
        shakePosition = 0f;
        shakeRotation = 0f;
        shakeFrequency = 0f;
        zoom = 1f;
        _strongestShake = 0f;
        volumeWeights.Clear();
    }

    public void AddShake(float position, float rotation, float frequency)
    {
        shakePosition += position;
        shakeRotation += rotation;

        float strength = position + rotation * 0.1f;
        if (strength < _strongestShake) return;

        _strongestShake = strength;
        shakeFrequency = frequency;
    }

    public void MultiplyZoom(float rate)
    {
        zoom *= rate;
    }

    public void AddVolume(VolumeProfile profile, float weight)
    {
        if (profile == null || weight <= 0f) return;

        volumeWeights.TryGetValue(profile, out float current);
        volumeWeights[profile] = Mathf.Min(1f, current + weight);
    }
}
