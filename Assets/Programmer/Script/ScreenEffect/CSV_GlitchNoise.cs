using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/*
 * 追う相手(プレイヤーなど)のシルエットの所だけ、または画面全体に、デジタルの乱れ(横にずれる帯・赤と青のずれ・四角い欠け・砂嵐)を出すポストプロセス(HDRPのカスタムポストプロセス)
 * 描画はSH_GlitchNoise.shader、シルエットの型はSH_GlitchMask.shaderで描く
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・ムービーでは、画面演出トラックの「ノイズ」クリップ(CS_CinematicGlitchClip)から使う
 *   CS_CinematicCameraEffectが、追う相手のモデル(Renderer)をtargetRenderersに入れ、強さ・広げる幅を入れたProfileをその場で作る
 * ・描く時に、まず追う相手のモデルだけを白一色で型(_maskTexture)に描き、それを周りへexpandだけ広げた所を乱す(シルエットのひと回り大きい形)
 *   型は画面の奥行き(深度)と比べて描くので、壁などに隠れている所は乱れない(見えている所のまわりだけ広がる)
 * ・fullScreenがオンの時は、追う相手・型を使わずに画面全体を乱す(場面の切り替わりのグリッジ)
 * ・追う相手は画面に1つだけなので、staticで持つ(ムービーは同時に1本しか流れない)
 * ・HDRPのカスタムポストプロセスは、Project Settings → Graphics → HDRP の
 *   Custom Post Process Orders(After Post Process)に登録しないと描画されない(登録済み)。ホログラムの効果より前に描く
 * ・Intensityが0の時・追う相手がいない時(画面全体の時を除く)は描画しない(既定値0)
 * ・長さは「画面の高さを1」とした値
 * ・乱れ方はglitchRate回/秒で切り替わる。実時間を毎フレーム足し込んで求める(ヒットストップ中も止まらないように)
 * ・シェーダーはShader.Findで探すため、Graphics設定のAlways Included Shadersに入れている(ビルドで消えないように)
 */
// ========================================

[Serializable, VolumeComponentMenu("Post-processing/Custom/Glitch Noise")]
public sealed class CSV_GlitchNoise : CustomPostProcessVolumeComponent, IPostProcessComponent
{
    [Header("強さ・範囲")]
    [Tooltip("乱れの強さ(0で描画しない)")]
    public ClampedFloatParameter intensity = new ClampedFloatParameter(0f, 0f, 1f);

    [Tooltip("シルエットを周りへ広げる幅(画面の高さを1とした長さ)")]
    public ClampedFloatParameter expand = new ClampedFloatParameter(0.01f, 0f, 0.1f);

    [Tooltip("オンにすると、シルエットの所だけでなく画面全体を乱す")]
    public BoolParameter fullScreen = new BoolParameter(false);

    [Header("乱れ方")]
    [Tooltip("四角い欠け・横にずれる帯の大きさ")]
    public ClampedFloatParameter blockSize = new ClampedFloatParameter(0.012f, 0.002f, 0.2f);

    [Tooltip("横にずれる帯の、ずれる量の最大(画面の幅を1とした長さ)")]
    public ClampedFloatParameter shift = new ClampedFloatParameter(0.02f, 0f, 0.3f);

    [Tooltip("赤と青のずれ(画面の幅を1とした長さ)")]
    public ClampedFloatParameter rgbShift = new ClampedFloatParameter(0.006f, 0f, 0.05f);

    [Tooltip("四角い欠けの出る割合")]
    public ClampedFloatParameter dropout = new ClampedFloatParameter(0.15f, 0f, 1f);

    [Tooltip("砂嵐の濃さ")]
    public ClampedFloatParameter staticNoise = new ClampedFloatParameter(0.3f, 0f, 1f);

    [Tooltip("欠け・砂嵐の色")]
    public ColorParameter noiseColor = new ColorParameter(new Color(0.4f, 1f, 1f, 1f), false, false, true);

    [Tooltip("乱れ方が1秒に何回切り替わるか")]
    public ClampedFloatParameter glitchRate = new ClampedFloatParameter(24f, 0f, 60f);

    // 追う相手のモデル(CS_CinematicCameraEffectが入れる。空なら描画しない)
    private static readonly List<Renderer> _targetRenderers = new List<Renderer>();

    private const string _shaderName = "Hidden/Shader/SH_GlitchNoise";
    private const string _maskShaderName = "Hidden/Shader/SH_GlitchMask";
    private const float _maxDeltaTime = 0.1f;   // 足し込む経過時間の上限(しばらく描画していなかった時に一気に進まないように)

    private static readonly int _mainTexId = Shader.PropertyToID("_MainTex");
    private static readonly int _maskTexId = Shader.PropertyToID("_GlitchMaskTex");
    private static readonly int _intensityId = Shader.PropertyToID("_Intensity");
    private static readonly int _expandId = Shader.PropertyToID("_Expand");
    private static readonly int _blockSizeId = Shader.PropertyToID("_BlockSize");
    private static readonly int _shiftId = Shader.PropertyToID("_Shift");
    private static readonly int _rgbShiftId = Shader.PropertyToID("_RgbShift");
    private static readonly int _dropoutId = Shader.PropertyToID("_Dropout");
    private static readonly int _staticId = Shader.PropertyToID("_Static");
    private static readonly int _noiseColorId = Shader.PropertyToID("_NoiseColor");
    private static readonly int _glitchPhaseId = Shader.PropertyToID("_GlitchPhase");
    private static readonly int _aspectRatioId = Shader.PropertyToID("_AspectRatio");
    private static readonly int _fullScreenId = Shader.PropertyToID("_FullScreen");
    private static readonly int _maskSizeId = Shader.PropertyToID("_MaskSize");
    private static readonly int _depthToleranceId = Shader.PropertyToID("_DepthTolerance");

    private const float _depthTolerance = 0.3f;     // 深度の差がこれ(m)までなら、隠れていないとみなす(自分の体で自分を隠さないように)

    private Material _material;
    private Material _maskMaterial;
    private RenderTexture _maskTexture;
    private float _glitchPhase;     // 乱れ方を切り替えた回数(足し込んだ値)
    private float _lastRenderTime = -1f;

    public bool IsActive() => _material != null && _maskMaterial != null && intensity.value > 0f && (fullScreen.value || _targetRenderers.Count > 0);

    public override CustomPostProcessInjectionPoint injectionPoint => CustomPostProcessInjectionPoint.AfterPostProcess;

    // シーンビューでは出さない(ムービーの演出のため)
    public override bool visibleInSceneView => false;

    // 追う相手のモデルを入れる(nullで外す)
    public static void SetTarget(Transform target)
    {
        _targetRenderers.Clear();
        if (target == null) return;

        foreach (Renderer renderer in target.GetComponentsInChildren<Renderer>())
        {
            if (renderer is MeshRenderer || renderer is SkinnedMeshRenderer) _targetRenderers.Add(renderer);
        }
    }

    public override void Setup()
    {
        Shader shader = Shader.Find(_shaderName);
        Shader maskShader = Shader.Find(_maskShaderName);
        if (shader == null || maskShader == null)
        {
            Debug.LogError($"CSV_GlitchNoise: シェーダー {_shaderName} か {_maskShaderName} が見つかりません");
            return;
        }

        _material = new Material(shader);
        _maskMaterial = new Material(maskShader);
    }

    public override void Render(CommandBuffer cmd, HDCamera camera, RTHandle source, RTHandle destination)
    {
        if (_material == null || _maskMaterial == null) return;

        AdvancePhase();
        DrawMask(cmd, camera.actualWidth, camera.actualHeight);

        _material.SetTexture(_mainTexId, source);
        _material.SetTexture(_maskTexId, _maskTexture);
        _material.SetFloat(_intensityId, intensity.value);
        _material.SetFloat(_expandId, expand.value);
        _material.SetFloat(_blockSizeId, blockSize.value);
        _material.SetFloat(_shiftId, shift.value);
        _material.SetFloat(_rgbShiftId, rgbShift.value);
        _material.SetFloat(_dropoutId, dropout.value);
        _material.SetFloat(_staticId, staticNoise.value);
        _material.SetColor(_noiseColorId, noiseColor.value);
        _material.SetFloat(_glitchPhaseId, _glitchPhase);
        _material.SetFloat(_aspectRatioId, (float)camera.actualWidth / camera.actualHeight);
        _material.SetFloat(_fullScreenId, fullScreen.value ? 1f : 0f);

        HDUtils.DrawFullScreen(cmd, _material, destination, shaderPassId: 0);
    }

    // 追う相手のモデルだけを、白一色で型に描く(型は画面の半分の大きさで十分)
    private void DrawMask(CommandBuffer cmd, int width, int height)
    {
        int maskWidth = Mathf.Max(1, width / 2);
        int maskHeight = Mathf.Max(1, height / 2);
        if (_maskTexture == null || _maskTexture.width != maskWidth || _maskTexture.height != maskHeight)
        {
            if (_maskTexture != null) CoreUtils.Destroy(_maskTexture);
            _maskTexture = new RenderTexture(maskWidth, maskHeight, 0, GraphicsFormat.R8_UNorm)
            {
                name = "GlitchMask",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave,
            };
        }

        _maskMaterial.SetVector(_maskSizeId, new Vector2(maskWidth, maskHeight));
        _maskMaterial.SetFloat(_depthToleranceId, _depthTolerance);

        cmd.SetRenderTarget(_maskTexture);
        cmd.ClearRenderTarget(false, true, Color.clear);
        foreach (Renderer renderer in _targetRenderers)
        {
            if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;

            int subMeshCount = Mathf.Max(1, renderer.sharedMaterials.Length);
            for (int i = 0; i < subMeshCount; i++) cmd.DrawRenderer(renderer, _maskMaterial, i, 0);
        }
    }

    // 前回の描画からの実時間 × 切り替わる速さを足し込む
    private void AdvancePhase()
    {
        float now = Time.unscaledTime;
        float deltaTime = _lastRenderTime < 0f ? 0f : Mathf.Clamp(now - _lastRenderTime, 0f, _maxDeltaTime);
        _lastRenderTime = now;
        _glitchPhase += deltaTime * glitchRate.value;
    }

    public override void Cleanup()
    {
        CoreUtils.Destroy(_material);
        CoreUtils.Destroy(_maskMaterial);
        CoreUtils.Destroy(_maskTexture);
    }
}
