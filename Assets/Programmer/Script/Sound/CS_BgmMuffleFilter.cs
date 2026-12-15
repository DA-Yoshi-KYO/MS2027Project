using UnityEngine;

/*
 * BGMをこもらせて小さくするフィルター(BGMのAudioSourceと同じGameObjectに付ける)
 * ハイドポイントに隠れている間などに、CS_SoundManager.SetBgmMuffled(オン・オフ) / SetBgmMuffleAmount(0〜1)から切り替える
 *
 * 制作者：　中出峻輔
 */

// ========================================
/*
 * メモ
 * ・AudioSourceのvolumeはBGMのクロスフェード・ジングルのダッキングが書き換えるため、音量はここで別に掛ける(volumeには触らない)
 * ・こもらせ方: 2次のローパス(ビクアッド)を2段重ねて、カットオフより上を急に削る(24dB/オクターブ)
 *   さらにカットオフのあたりを少し持ち上げる(Q)。壁越し・水中のような「こもった音色」になり、
 *   低い音が出にくいノートPCのスピーカーなどでも、ただ小さくなるのではなく、こもったと分かるようにする
 * ・処理はOnAudioFilterRead(オーディオのスレッド)で行う。切り替えは目標の値を変えるだけで、
 *   実際の値はfadeTime秒かけてなめらかに近づける(急に変わってプツッと鳴らないように)
 * ・こもらせていない時(カットオフが最大・音量が1の時)は、何もしないで素通りさせる
 * ・ぼかし: 同じGameObjectにAudioReverbFilterを後ろに付け、こもらせた音に響きを足して輪郭をにじませる
 *   (強さはメインのスレッドのUpdateで少しずつ変える。ぼかしていない間はリバーブを止めて素通りさせる)
 */
// ========================================

[RequireComponent(typeof(AudioSource))]
public class CS_BgmMuffleFilter : MonoBehaviour
{
    private const float _maxCutoff = 20000f;   // こもらせていない時のカットオフ(Hz。実質素通り)
    private const int _stageCount = 2;         // ローパスを何段重ねるか

    private volatile float _targetCutoff = _maxCutoff;   // 目標のカットオフ(Hz)
    private volatile float _targetGain = 1f;             // 目標の音量の倍率
    private volatile float _targetQ = 0.707f;            // 目標のQ(大きいほどカットオフのあたりが持ち上がる)
    private volatile float _fadeTime = 0.3f;             // 目標に近づくまでの時間(秒)

    // ここから下はオーディオのスレッドだけが使う
    private float _cutoff = _maxCutoff;
    private float _gain = 1f;
    private float _q = 0.707f;
    private float[] _z1 = new float[_stageCount * 8];   // 段・チャンネルごとの状態
    private float[] _z2 = new float[_stageCount * 8];
    private bool _wasBypass = true;
    private int _sampleRate;

    // ぼかし(響き)。Unityのリバーブを、このフィルターの後ろに付けて使う(こもらせた音に響きを足して、輪郭をにじませる)
    private AudioReverbFilter _reverb;
    private float _blur;           // 今のぼかしの強さ(0〜1。メインのスレッドで使う)
    private float _targetBlur;     // 目標のぼかしの強さ

    private void Awake()
    {
        _sampleRate = AudioSettings.outputSampleRate;

        // このコンポーネントより後に付けることで、こもらせた後の音に響きが掛かる
        _reverb = gameObject.AddComponent<AudioReverbFilter>();
        _reverb.reverbPreset = AudioReverbPreset.User;
        _reverb.enabled = false;
    }

    // こもらせるか切り替える。muffledならcutoff(Hz)より上を削り、カットオフのあたりをq(0.7〜3)で持ち上げ、音量をgain倍にし、blur(0〜1)だけぼかす
    public void SetMuffled(bool muffled, float cutoff, float q, float gain, float blur, float fadeTime)
    {
        _fadeTime = Mathf.Max(0.01f, fadeTime);
        _targetCutoff = muffled ? Mathf.Clamp(cutoff, 50f, _maxCutoff) : _maxCutoff;
        _targetQ = muffled ? Mathf.Clamp(q, 0.5f, 5f) : 0.707f;
        _targetGain = muffled ? Mathf.Clamp01(gain) : 1f;
        _targetBlur = muffled ? Mathf.Clamp01(blur) : 0f;
    }

    // ぼかしの強さを、fadeTime秒かけて目標へ近づけ、リバーブに反映する(使っていない間はリバーブを止める)
    private void Update()
    {
        if (_reverb == null) return;

        _blur = Mathf.MoveTowards(_blur, _targetBlur, Time.unscaledDeltaTime / _fadeTime);
        bool isActive = _blur > 0.001f;
        if (_reverb.enabled != isActive) _reverb.enabled = isActive;
        if (!isActive) return;

        // 単位はミリベル(-10000で無音、0で等倍)。ぼかすほど元の音を下げ、響きを足して長く残す
        _reverb.dryLevel = Mathf.Lerp(0f, -900f, _blur);
        _reverb.room = Mathf.Lerp(-10000f, -300f, Mathf.Sqrt(_blur));
        _reverb.roomHF = -2500f;          // 響きの高い音は抑える(こもった感じを崩さない)
        _reverb.decayTime = Mathf.Lerp(0.8f, 2.6f, _blur);
        _reverb.decayHFRatio = 0.4f;
        _reverb.reflectionsLevel = -1500f;
        _reverb.reverbLevel = Mathf.Lerp(-2000f, 200f, _blur);
        _reverb.reverbDelay = 0.03f;
        _reverb.diffusion = 100f;
        _reverb.density = 100f;
    }

    private void OnAudioFilterRead(float[] data, int channels)
    {
        if (_sampleRate <= 0 || channels <= 0 || data.Length < channels) return;

        float targetCutoff = _targetCutoff;
        float targetGain = _targetGain;
        float targetQ = _targetQ;
        if (IsNeutral(_cutoff, _gain) && IsNeutral(targetCutoff, targetGain))
        {
            _wasBypass = true;
            return;
        }

        if (_z1.Length < _stageCount * channels)
        {
            _z1 = new float[_stageCount * channels];
            _z2 = new float[_stageCount * channels];
        }
        if (_wasBypass)
        {
            System.Array.Clear(_z1, 0, _z1.Length);
            System.Array.Clear(_z2, 0, _z2.Length);
            _wasBypass = false;
        }

        // このまとまりの長さの分だけ、目標へ近づける(カットオフは高さの感じ方に合わせて、対数で近づける)
        int frames = data.Length / channels;
        float step = Mathf.Clamp01((float)frames / (_sampleRate * _fadeTime) * 3f);
        float startGain = _gain;
        float endCutoff = Mathf.Exp(Mathf.Lerp(Mathf.Log(_cutoff), Mathf.Log(targetCutoff), step));
        float endGain = Mathf.Lerp(_gain, targetGain, step);
        float endQ = Mathf.Lerp(_q, targetQ, step);
        if (Mathf.Abs(endCutoff - targetCutoff) < 1f) endCutoff = targetCutoff;
        if (Mathf.Abs(endGain - targetGain) < 0.0001f) endGain = targetGain;
        if (Mathf.Abs(endQ - targetQ) < 0.001f) endQ = targetQ;

        // 2次ローパスの係数(このまとまりの中では同じ値を使う)
        float w0 = 2f * Mathf.PI * Mathf.Min(endCutoff, _sampleRate * 0.45f) / _sampleRate;
        float cos = Mathf.Cos(w0);
        float alpha = Mathf.Sin(w0) / (2f * endQ);
        float a0 = 1f + alpha;
        float b0 = (1f - cos) * 0.5f / a0;
        float b1 = (1f - cos) / a0;
        float b2 = b0;
        float a1 = -2f * cos / a0;
        float a2 = (1f - alpha) / a0;

        for (int i = 0; i < frames; i++)
        {
            float t = frames > 1 ? (float)i / (frames - 1) : 1f;
            float gain = Mathf.Lerp(startGain, endGain, t);

            for (int c = 0; c < channels; c++)
            {
                int index = i * channels + c;
                float x = data[index];
                for (int s = 0; s < _stageCount; s++)
                {
                    int k = s * channels + c;
                    float y = b0 * x + _z1[k];
                    _z1[k] = b1 * x - a1 * y + _z2[k];
                    _z2[k] = b2 * x - a2 * y;
                    x = y;
                }
                data[index] = x * gain;
            }
        }

        _cutoff = endCutoff;
        _gain = endGain;
        _q = endQ;
    }

    // こもらせていない状態か(カットオフが最大・音量が1)
    private static bool IsNeutral(float cutoff, float gain)
    {
        return cutoff >= _maxCutoff - 1f && gain >= 0.9999f;
    }
}
