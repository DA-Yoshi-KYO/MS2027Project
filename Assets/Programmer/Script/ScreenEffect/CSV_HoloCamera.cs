using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/*
 * ホログラムの監視カメラ風の見た目にするポストプロセス(HDRPのカスタムポストプロセス)
 * Volume Profileに追加して使う(Add Override → Post-processing/Custom/Holo Camera)
 * 描画はSH_HoloCamera.shaderで行う
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・HDRPのカスタムポストプロセスは、Project Settings → Graphics → HDRP の
 *   Custom Post Process Orders(After Post Process)に登録しないと描画されない(登録済み)
 * ・Intensityが0の時は描画しない。Volumeのweightでなめらかに出し入れできるよう、既定値は0にしている
 * ・色を薄くする・明るい所を光らせる・周りを暗くする・色のにじみは、HDRP標準の効果(Color Adjustments・Bloom・Vignette・Chromatic Aberration)を
 *   同じProfileに入れて作る(VO_CinematicHoloCamera)。ここでは標準に無い物(走査線・光の帯・ちらつき・格子・四隅の枠・録画の丸)を描く
 * ・長さは「画面の高さを1」とした値
 * ・枠と録画の丸は、上下の黒い帯(Letterbox、画面の高さの12%)に隠れないよう、frameMarginの分だけ内側に描く
 * ・動きは実時間を毎フレーム足し込んで求める(ヒットストップ中も止まらないように)
 * ・シェーダーはShader.Findで探すため、Graphics設定のAlways Included Shadersに入れている(ビルドで消えないように)
 */
// ========================================

[Serializable, VolumeComponentMenu("Post-processing/Custom/Holo Camera")]
public sealed class CSV_HoloCamera : CustomPostProcessVolumeComponent, IPostProcessComponent
{
    [Header("強さ・色")]
    [Tooltip("効果全体の強さ(0で描画しない)")]
    public ClampedFloatParameter intensity = new ClampedFloatParameter(0f, 0f, 1f);

    [Tooltip("ホログラムの色")]
    public ColorParameter tint = new ColorParameter(new Color(0.35f, 0.95f, 1f, 1f), false, false, true);

    [Tooltip("映像をホログラムの色の単色に寄せる割合")]
    public ClampedFloatParameter tintAmount = new ClampedFloatParameter(0.6f, 0f, 1f);

    [Header("走査線")]
    [Tooltip("画面の高さあたりの走査線の本数")]
    public ClampedFloatParameter scanlineCount = new ClampedFloatParameter(360f, 10f, 1080f);

    [Tooltip("走査線の濃さ")]
    public ClampedFloatParameter scanlineStrength = new ClampedFloatParameter(0.25f, 0f, 1f);

    [Header("流れる光の帯")]
    [Tooltip("1秒に何回、上から下へ流れるか")]
    public ClampedFloatParameter sweepSpeed = new ClampedFloatParameter(0.4f, 0f, 5f);

    [Tooltip("帯の太さ")]
    public ClampedFloatParameter sweepWidth = new ClampedFloatParameter(0.04f, 0.001f, 0.5f);

    [Tooltip("帯の明るさ")]
    public ClampedFloatParameter sweepStrength = new ClampedFloatParameter(0.25f, 0f, 2f);

    [Tooltip("帯の所で映像を横にずらす量(画面の幅を1とした長さ)")]
    public ClampedFloatParameter sweepDistortion = new ClampedFloatParameter(0.01f, 0f, 0.1f);

    [Header("ちらつき")]
    [Tooltip("1秒に何回、ちらつくかを決め直すか")]
    public ClampedFloatParameter flickerRate = new ClampedFloatParameter(12f, 0f, 60f);

    [Tooltip("ちらついた時に暗くする割合")]
    public ClampedFloatParameter flickerStrength = new ClampedFloatParameter(0.25f, 0f, 1f);

    [Header("格子")]
    [Tooltip("格子の1マスの大きさ")]
    public ClampedFloatParameter gridSize = new ClampedFloatParameter(0.08f, 0.01f, 1f);

    [Tooltip("格子の明るさ")]
    public ClampedFloatParameter gridStrength = new ClampedFloatParameter(0.025f, 0f, 1f);

    [Header("四隅の枠・録画の丸")]
    [Tooltip("画面の端から枠までの間(横, 縦)")]
    public Vector2Parameter frameMargin = new Vector2Parameter(new Vector2(0.06f, 0.15f));

    [Tooltip("カギ型の枠の1辺の長さ")]
    public ClampedFloatParameter frameLength = new ClampedFloatParameter(0.08f, 0f, 0.5f);

    [Tooltip("枠の線の太さ")]
    public ClampedFloatParameter frameThickness = new ClampedFloatParameter(0.004f, 0.001f, 0.05f);

    [Tooltip("枠の濃さ")]
    public ClampedFloatParameter frameStrength = new ClampedFloatParameter(0.8f, 0f, 1f);

    [Tooltip("録画の丸の色(アルファで濃さを決める)")]
    public ColorParameter recColor = new ColorParameter(new Color(1f, 0.2f, 0.25f, 1f), false, true, true);

    [Tooltip("録画の丸の半径")]
    public ClampedFloatParameter recSize = new ClampedFloatParameter(0.012f, 0f, 0.1f);

    private const string _shaderName = "Hidden/Shader/SH_HoloCamera";
    private const float _maxDeltaTime = 0.1f;   // 足し込む経過時間の上限(しばらく描画していなかった時に一気に進まないように)

    private static readonly int _mainTexId = Shader.PropertyToID("_MainTex");
    private static readonly int _intensityId = Shader.PropertyToID("_Intensity");
    private static readonly int _tintId = Shader.PropertyToID("_Tint");
    private static readonly int _tintAmountId = Shader.PropertyToID("_TintAmount");
    private static readonly int _scanlineCountId = Shader.PropertyToID("_ScanlineCount");
    private static readonly int _scanlineStrengthId = Shader.PropertyToID("_ScanlineStrength");
    private static readonly int _sweepSpeedId = Shader.PropertyToID("_SweepSpeed");
    private static readonly int _sweepWidthId = Shader.PropertyToID("_SweepWidth");
    private static readonly int _sweepStrengthId = Shader.PropertyToID("_SweepStrength");
    private static readonly int _sweepDistortionId = Shader.PropertyToID("_SweepDistortion");
    private static readonly int _flickerRateId = Shader.PropertyToID("_FlickerRate");
    private static readonly int _flickerStrengthId = Shader.PropertyToID("_FlickerStrength");
    private static readonly int _gridSizeId = Shader.PropertyToID("_GridSize");
    private static readonly int _gridStrengthId = Shader.PropertyToID("_GridStrength");
    private static readonly int _frameMarginId = Shader.PropertyToID("_FrameMargin");
    private static readonly int _frameLengthId = Shader.PropertyToID("_FrameLength");
    private static readonly int _frameThicknessId = Shader.PropertyToID("_FrameThickness");
    private static readonly int _frameStrengthId = Shader.PropertyToID("_FrameStrength");
    private static readonly int _recColorId = Shader.PropertyToID("_RecColor");
    private static readonly int _recSizeId = Shader.PropertyToID("_RecSize");
    private static readonly int _holoTimeId = Shader.PropertyToID("_HoloTime");
    private static readonly int _aspectRatioId = Shader.PropertyToID("_AspectRatio");

    private Material _material;
    private float _holoTime;        // 足し込んだ実時間
    private float _lastRenderTime = -1f;

    public bool IsActive() => _material != null && intensity.value > 0f;

    // 色調補正などが終わった後の画面に重ねる
    public override CustomPostProcessInjectionPoint injectionPoint => CustomPostProcessInjectionPoint.AfterPostProcess;

    // シーンビューでは出さない(ムービーの演出のため)
    public override bool visibleInSceneView => false;

    public override void Setup()
    {
        Shader shader = Shader.Find(_shaderName);
        if (shader == null)
        {
            Debug.LogError($"CSV_HoloCamera: シェーダー {_shaderName} が見つかりません");
            return;
        }

        _material = new Material(shader);
    }

    public override void Render(CommandBuffer cmd, HDCamera camera, RTHandle source, RTHandle destination)
    {
        if (_material == null) return;

        AdvanceTime();

        _material.SetTexture(_mainTexId, source);
        _material.SetFloat(_intensityId, intensity.value);
        _material.SetColor(_tintId, tint.value);
        _material.SetFloat(_tintAmountId, tintAmount.value);
        _material.SetFloat(_scanlineCountId, scanlineCount.value);
        _material.SetFloat(_scanlineStrengthId, scanlineStrength.value);
        _material.SetFloat(_sweepSpeedId, sweepSpeed.value);
        _material.SetFloat(_sweepWidthId, sweepWidth.value);
        _material.SetFloat(_sweepStrengthId, sweepStrength.value);
        _material.SetFloat(_sweepDistortionId, sweepDistortion.value);
        _material.SetFloat(_flickerRateId, flickerRate.value);
        _material.SetFloat(_flickerStrengthId, flickerStrength.value);
        _material.SetFloat(_gridSizeId, gridSize.value);
        _material.SetFloat(_gridStrengthId, gridStrength.value);
        _material.SetVector(_frameMarginId, frameMargin.value);
        _material.SetFloat(_frameLengthId, frameLength.value);
        _material.SetFloat(_frameThicknessId, frameThickness.value);
        _material.SetFloat(_frameStrengthId, frameStrength.value);
        _material.SetColor(_recColorId, recColor.value);
        _material.SetFloat(_recSizeId, recSize.value);
        _material.SetFloat(_holoTimeId, _holoTime);
        _material.SetFloat(_aspectRatioId, (float)camera.actualWidth / camera.actualHeight);

        HDUtils.DrawFullScreen(cmd, _material, destination, shaderPassId: 0);
    }

    // 前回の描画からの実時間を足し込む
    private void AdvanceTime()
    {
        float now = Time.unscaledTime;
        float deltaTime = _lastRenderTime < 0f ? 0f : Mathf.Clamp(now - _lastRenderTime, 0f, _maxDeltaTime);
        _lastRenderTime = now;
        _holoTime += deltaTime;
    }

    public override void Cleanup()
    {
        CoreUtils.Destroy(_material);
    }
}
