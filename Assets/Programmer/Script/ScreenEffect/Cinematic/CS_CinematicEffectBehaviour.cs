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

    // ノイズ(一番強い物だけ使う)
    public float glitchStrength;     // 強さ(0なら出さない)
    public Transform glitchTarget;   // 追う相手
    public float glitchExpand;       // シルエットを周りへ広げる幅(画面の高さを1とした長さ)

    // 画面全体のグリッジの強さ(0なら出さない。追う相手のノイズより優先する)
    public float screenGlitchStrength;

    // 監視カメラの文字(hasHudがfalseなら出さない)
    public bool hasHud;
    public string hudCameraName;
    public string hudDateText;

    // 黒背景の上の文字とロゴ(hasTitleがfalseなら出さない)
    public bool hasTitle;
    public string titleHeadText;
    public string titleLogoText;
    public Sprite titleLogoSprite;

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
        glitchStrength = 0f;
        glitchTarget = null;
        screenGlitchStrength = 0f;
        hasHud = false;
        hudCameraName = null;
        hudDateText = null;
        hasTitle = false;
        titleHeadText = null;
        titleLogoText = null;
        titleLogoSprite = null;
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

    // ノイズを足す(重なった時は強い方を使う)
    public void AddGlitch(Transform target, float expand, float strength)
    {
        if (target == null || strength <= glitchStrength) return;

        glitchStrength = Mathf.Min(1f, strength);
        glitchTarget = target;
        glitchExpand = expand;
    }

    // 画面全体のグリッジを足す(重なった時は強い方を使う)
    public void AddScreenGlitch(float strength)
    {
        screenGlitchStrength = Mathf.Max(screenGlitchStrength, Mathf.Min(1f, strength));
    }

    // 監視カメラの文字を出す
    public void SetHud(string cameraName, string dateText)
    {
        hasHud = true;
        hudCameraName = cameraName;
        hudDateText = dateText;
    }

    // 黒背景の上の文字とロゴを出す
    public void SetTitle(string headText, string logoText, Sprite logoSprite)
    {
        hasTitle = true;
        titleHeadText = headText;
        titleLogoText = logoText;
        titleLogoSprite = logoSprite;
    }

    public void AddVolume(VolumeProfile profile, float weight)
    {
        if (profile == null || weight <= 0f) return;

        volumeWeights.TryGetValue(profile, out float current);
        volumeWeights[profile] = Mathf.Min(1f, current + weight);
    }
}
