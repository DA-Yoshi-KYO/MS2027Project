// 画面の一部(追う相手のシルエットの所)だけ、または画面全体に、デジタルの乱れを出すポストプロセス(CSV_GlitchNoiseから使う)
// 横にずれる帯・赤と青のずれ・四角い欠け・砂嵐を重ねる
//
// 制作者：　吉田京志郎
//
// メモ
// ・乱れる範囲は、追う相手のシルエットの型(_GlitchMaskTex。CSV_GlitchNoiseがSH_GlitchMaskで描く)を、周りへ_Expandだけ広げた所
//   広げ方: 中心と、周り8方向 × 2段(_Expandと、その半分)の型を読み、どれかに型があれば範囲に入れる
// ・乱れ方は_GlitchPhaseの整数部分が変わるたびに変わる(パラパラ切り替わる)
//   _GlitchPhaseはCSV_GlitchNoiseが毎フレーム「経過時間 × 切り替わる速さ」を足し込んだ値
// ・_FullScreenが1なら、型を使わずに画面全体を乱す
// ・横にずれる帯は、範囲の中だけずらす(範囲の外の映像はそのまま)
Shader "Hidden/Shader/SH_GlitchNoise"
{
    Properties
    {
        // CommandBuffer.Blitで元の画面を_MainTexに渡すために必要
        _MainTex("Main Texture", 2DArray) = "grey" {}
    }

    HLSLINCLUDE

    #pragma target 4.5
    #pragma only_renderers d3d11 playstation xboxone xboxseries vulkan metal switch switch2

    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/PostProcessing/Shaders/RTUpscale.hlsl"

    struct Attributes
    {
        uint vertexID : SV_VertexID;
        UNITY_VERTEX_INPUT_INSTANCE_ID
    };

    struct Varyings
    {
        float4 positionCS : SV_POSITION;
        float2 texcoord   : TEXCOORD0;
        UNITY_VERTEX_OUTPUT_STEREO
    };

    Varyings Vert(Attributes input)
    {
        Varyings output;
        UNITY_SETUP_INSTANCE_ID(input);
        UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
        output.positionCS = GetFullScreenTriangleVertexPosition(input.vertexID);
        output.texcoord = GetFullScreenTriangleTexCoord(input.vertexID);
        return output;
    }

    TEXTURE2D_X(_MainTex);
    float _Intensity;
    TEXTURE2D(_GlitchMaskTex);
    float _Expand;
    float _BlockSize;
    float _Shift;
    float _RgbShift;
    float _Dropout;
    float _Static;
    float4 _NoiseColor;
    float _GlitchPhase;
    float _AspectRatio;
    float _FullScreen;

    // 0〜1の乱数(同じ入力なら同じ値)
    float Hash11(float p)
    {
        p = frac(p * 0.1031);
        p *= p + 33.33;
        p *= p + p;
        return frac(p);
    }

    float Hash21(float2 p)
    {
        float3 p3 = frac(float3(p.xyx) * 0.1031);
        p3 += dot(p3, p3.yzx + 33.33);
        return frac((p3.x + p3.y) * p3.z);
    }

    float3 SampleSource(float2 uv)
    {
        return SAMPLE_TEXTURE2D_X(_MainTex, s_linear_clamp_sampler, ClampAndScaleUVForBilinearPostProcessTexture(saturate(uv))).xyz;
    }

    // シルエットの型を周りへ広げた値(0〜1)
    float ExpandedMask(float2 uv)
    {
        float mask = SAMPLE_TEXTURE2D_LOD(_GlitchMaskTex, s_linear_clamp_sampler, uv, 0).r;
        float2 reach = float2(_Expand / _AspectRatio, _Expand);

        [unroll]
        for (int i = 0; i < 8; i++)
        {
            float angle = i * (TWO_PI / 8.0);
            float2 dir = float2(cos(angle), sin(angle));
            mask = max(mask, SAMPLE_TEXTURE2D_LOD(_GlitchMaskTex, s_linear_clamp_sampler, uv + dir * reach, 0).r);
            mask = max(mask, SAMPLE_TEXTURE2D_LOD(_GlitchMaskTex, s_linear_clamp_sampler, uv + dir * reach * 0.5, 0).r);
        }
        return mask;
    }

    float4 CustomPostProcess(Varyings input) : SV_Target
    {
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

        float2 uv = input.texcoord;
        float frame = floor(_GlitchPhase);

        // 乱れる範囲(シルエットを広げた所。画面全体の時は全部)
        float mask = (_FullScreen > 0.5 ? 1.0 : ExpandedMask(uv)) * saturate(_Intensity);
        if (mask <= 0.0) return float4(SampleSource(uv), 1);

        // 横にずれる帯(帯ごとに、ずらすか・どれだけずらすかを乱数で決める)
        float blockSize = max(_BlockSize, 0.001);
        float row = floor(uv.y / blockSize * 0.5);
        float rowRandom = Hash11(row + frame * 17.0);
        float shift = step(0.5, rowRandom) * (Hash11(row * 3.1 + frame * 5.0) - 0.5) * 2.0 * _Shift * mask;
        float2 shiftedUV = uv + float2(shift, 0.0);

        // 赤と青をずらす
        float rgbShift = _RgbShift * mask * (0.5 + Hash11(frame * 7.0));
        float3 color;
        color.r = SampleSource(shiftedUV + float2(rgbShift, 0.0)).r;
        color.g = SampleSource(shiftedUV).g;
        color.b = SampleSource(shiftedUV - float2(rgbShift, 0.0)).b;

        // 四角い欠け(マスごとに乱数で、欠けた所はノイズの色で塗る)
        float2 cell = floor(float2(uv.x * _AspectRatio, uv.y) / blockSize);
        float cellRandom = Hash21(cell + frame * 13.0);
        float dropout = step(cellRandom, _Dropout * mask);
        float3 noiseColor = _NoiseColor.rgb * lerp(0.3, 1.5, Hash21(cell * 1.7 + frame));
        color = lerp(color, noiseColor, dropout);

        // 砂嵐(細かいノイズ)。帯ごとに出す・出さないを変えて、筋状にする
        float grain = Hash21(floor(uv * float2(_AspectRatio, 1.0) * 400.0) + frame * 3.0);
        float grainRow = step(0.45, Hash11(floor(uv.y / blockSize * 2.0) * 1.3 + frame * 9.0));
        color = lerp(color, grain.xxx * _NoiseColor.rgb * 1.5, _Static * mask * grain * grainRow);

        return float4(color, 1);
    }

    ENDHLSL

    SubShader
    {
        Tags{ "RenderPipeline" = "HDRenderPipeline" }
        Pass
        {
            Name "GlitchNoise"

            ZWrite Off
            ZTest Always
            Blend Off
            Cull Off

            HLSLPROGRAM
                #pragma fragment CustomPostProcess
                #pragma vertex Vert
            ENDHLSL
        }
    }
    Fallback Off
}
