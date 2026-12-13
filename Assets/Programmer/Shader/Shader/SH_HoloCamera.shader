// ホログラムの監視カメラ風のポストプロセス(CSV_HoloCameraから使う)
// 元の画面を青緑の単色寄りにし、走査線・流れる光の帯・ちらつき・格子・四隅の枠・録画の丸を重ねる
//
// 制作者：　吉田京志郎
//
// メモ
// ・長さは「画面の高さを1」とした値。横は画面比(_AspectRatio)で伸ばして、横長でも正方形になるようにする
// ・_HoloTimeはCSV_HoloCameraが毎フレーム足し込んだ実時間(ヒットストップ中も動くように)
// ・光の帯は上から下へ流れる。帯の所だけ、横に少しずらして映像を乱す
// ・ちらつきは1秒に_FlickerRate回、乱数で「暗くするか」を決める
// ・枠と録画の丸は、上下の黒い帯(Letterbox)に隠れないよう、_FrameMarginだけ内側に描く
Shader "Hidden/Shader/SH_HoloCamera"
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
    float4 _Tint;
    float _TintAmount;
    float _ScanlineCount;
    float _ScanlineStrength;
    float _SweepSpeed;
    float _SweepWidth;
    float _SweepStrength;
    float _SweepDistortion;
    float _FlickerRate;
    float _FlickerStrength;
    float _GridSize;
    float _GridStrength;
    float2 _FrameMargin;
    float _FrameLength;
    float _FrameThickness;
    float _FrameStrength;
    float4 _RecColor;
    float _RecSize;
    float _HoloTime;
    float _AspectRatio;

    // 0〜1の乱数(同じ入力なら同じ値)
    float Hash11(float p)
    {
        p = frac(p * 0.1031);
        p *= p + 33.33;
        p *= p + p;
        return frac(p);
    }

    float3 SampleSource(float2 uv)
    {
        return SAMPLE_TEXTURE2D_X(_MainTex, s_linear_clamp_sampler, ClampAndScaleUVForBilinearPostProcessTexture(saturate(uv))).xyz;
    }

    // 線の太さthicknessの、値valueが0に近い所だけ1になる線
    float LineMask(float value, float thickness)
    {
        return 1.0 - smoothstep(thickness * 0.5, thickness, abs(value));
    }

    // 四隅のカギ型の枠(pは画面の高さを1とした座標、boxMin・boxMaxは枠の内側の四角)
    float FrameMask(float2 p, float2 boxMin, float2 boxMax)
    {
        float mask = 0.0;
        float2 corners[4] = { boxMin, float2(boxMax.x, boxMin.y), float2(boxMin.x, boxMax.y), boxMax };
        float2 dirs[4] = { float2(1, 1), float2(-1, 1), float2(1, -1), float2(-1, -1) };

        [unroll]
        for (int i = 0; i < 4; i++)
        {
            float2 local = (p - corners[i]) * dirs[i];   // 角から内側へ向かう向きを正にする
            float inX = step(0.0, local.x) * step(local.x, _FrameLength);
            float inY = step(0.0, local.y) * step(local.y, _FrameLength);
            mask = max(mask, LineMask(local.y, _FrameThickness) * inX);
            mask = max(mask, LineMask(local.x, _FrameThickness) * inY);
        }
        return mask;
    }

    float4 CustomPostProcess(Varyings input) : SV_Target
    {
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

        float2 uv = input.texcoord;
        float3 sourceColor = SampleSource(uv);

        // 光の帯(上から下へ流れる)。帯の所は横に少しずらして映像を乱す
        float sweepPos = 1.0 - frac(_HoloTime * _SweepSpeed);
        float sweep = exp(-pow((uv.y - sweepPos) / max(_SweepWidth, 0.001), 2.0));
        float2 sweptUV = uv + float2(sweep * _SweepDistortion * (Hash11(floor(uv.y * 400.0) + floor(_HoloTime * 30.0)) - 0.5), 0.0);
        float3 color = SampleSource(sweptUV);

        // 青緑の単色寄りにする(明るさは残す)
        float luminance = Luminance(color);
        color = lerp(color, luminance * _Tint.rgb * 1.6, _TintAmount);

        // 走査線(暗い横線)
        float scan = 0.5 + 0.5 * sin(uv.y * _ScanlineCount * PI);
        color *= 1.0 - _ScanlineStrength * scan;

        // 光の帯を明るく足す
        color += _Tint.rgb * sweep * _SweepStrength;

        // 格子(画面の高さを1とした座標で、_GridSizeごとに線)
        float2 p = float2(uv.x * _AspectRatio, uv.y);
        float2 grid = abs(frac(p / max(_GridSize, 0.001) + 0.5) - 0.5) * _GridSize;
        float gridMask = max(LineMask(grid.x, 0.002), LineMask(grid.y, 0.002));
        color += _Tint.rgb * gridMask * _GridStrength;

        // 四隅のカギ型の枠
        float2 boxMin = float2(_FrameMargin.x, _FrameMargin.y);
        float2 boxMax = float2(_AspectRatio - _FrameMargin.x, 1.0 - _FrameMargin.y);
        color = lerp(color, _Tint.rgb * 1.5, FrameMask(p, boxMin, boxMax) * _FrameStrength);

        // 録画の丸(右上、1秒ごとに点滅)
        float2 recCenter = float2(boxMax.x - _FrameLength * 0.5, boxMax.y - _FrameLength * 0.5);
        float recMask = 1.0 - smoothstep(_RecSize * 0.8, _RecSize, length(p - recCenter));
        float recBlink = step(0.5, frac(_HoloTime));
        color = lerp(color, _RecColor.rgb, recMask * recBlink * _RecColor.a);

        // ちらつき(ときどき全体が暗くなる)
        float flickerFrame = floor(_HoloTime * _FlickerRate);
        float flicker = step(0.85, Hash11(flickerFrame)) * Hash11(flickerFrame + 0.5);
        color *= 1.0 - _FlickerStrength * flicker;

        return float4(lerp(sourceColor, color, saturate(_Intensity)), 1);
    }

    ENDHLSL

    SubShader
    {
        Tags{ "RenderPipeline" = "HDRenderPipeline" }
        Pass
        {
            Name "HoloCamera"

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
