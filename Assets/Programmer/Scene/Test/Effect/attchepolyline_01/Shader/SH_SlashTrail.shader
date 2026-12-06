// 攻撃の軌跡(CS_SlashTrail が作る帯メッシュ)に使うシェーダー
// 刃先側のふちが白〜橙に光り、内側は赤、根元と尾は暗い赤の筆のかすれになる
//
// 制作者：吉本竜
//
// メモ
// ・HDRP用のUnlit。ライトの影響は受けない
// ・Blend One OneMinusSrcAlpha(乗算済みアルファ)。暗い色(_DarkColor)で背景を沈めつつ、光る色は加算のように足す
// ・メッシュの値(CS_SlashTrail が入れる)
//   UV.x : 帯の先頭(今の武器の位置)0 → 尾 1
//   UV.y : 根元 0 → 刃先 1
//   頂点カラーのα : その点の残り寿命(1 → 0 で消える)
// ・尾に行くほど、帯の幅が刃先側へ細くなる(_TailWidth)。三日月のような形になる
// ・_ExposureCompensate が 1 のとき、シーンの露出に関係なく設定した色の明るさで見える
Shader "MS2027/Effect/SH_SlashTrail"
{
    Properties
    {
        [Header(Color)]
        [HDR] _CoreColor("Core Color (刃先のふち)", Color) = (6, 4.5, 2.5, 1)
        [HDR] _GlowColor("Glow Color (帯の中)", Color) = (3, 0.35, 0.12, 1)
        _DarkColor("Dark Color (根元と尾のかすれ / αで背景を沈める)", Color) = (0.12, 0.0, 0.01, 0.85)
        _Intensity("Intensity", Range(0, 5)) = 1
        _ExposureCompensate("Exposure Compensate", Range(0, 1)) = 1

        [Header(Shape)]
        _EdgeWidth("Edge Width (光るふちの太さ)", Range(0.01, 0.5)) = 0.12
        _GlowWidth("Glow Width (赤く光る範囲)", Range(0.05, 1)) = 0.55
        _TailWidth("Tail Width (尾の幅 0で尖る)", Range(0, 1)) = 0.15
        _HeadFade("Head Fade (先頭のぼかし)", Range(0, 0.3)) = 0.04
        _RootFade("Root Fade (根元のぼかし)", Range(0, 1)) = 0.35

        [Header(Brush)]
        _NoiseScale("Noise Scale (x:流れ方向 y:幅方向)", Vector) = (3, 24, 0, 0)
        _NoiseScroll("Noise Scroll", Float) = 1.5
        _Breakup("Breakup (尾のかすれ)", Range(0, 1)) = 0.7
    }

    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "RenderType" = "Transparent" "Queue" = "Transparent" }

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }

            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma only_renderers d3d11 playstation xboxone xboxseries vulkan metal switch switch2
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _CoreColor;
                float4 _GlowColor;
                float4 _DarkColor;
                float _Intensity;
                float _ExposureCompensate;
                float _EdgeWidth;
                float _GlowWidth;
                float _TailWidth;
                float _HeadFade;
                float _RootFade;
                float4 _NoiseScale;
                float _NoiseScroll;
                float _Breakup;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                float4 color      : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float4 color      : COLOR;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                // HDRPはカメラ相対のワールド座標を使う
                float3 positionRWS = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(positionRWS);
                output.uv = input.uv;
                output.color = input.color;
                return output;
            }

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            // なめらかな乱数(0〜1)
            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 w = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1, 0));
                float c = Hash21(i + float2(0, 1));
                float d = Hash21(i + float2(1, 1));
                return lerp(lerp(a, b, w.x), lerp(c, d, w.x), w.y);
            }

            float4 Frag(Varyings input) : SV_Target
            {
                float u = saturate(input.uv.x);   // 先頭 0 → 尾 1
                float v = saturate(input.uv.y);   // 根元 0 → 刃先 1
                float life = saturate(input.color.a);

                // 尾に行くほど刃先側だけ残る(三日月の形)
                float visibleFrom = lerp(0.0, 1.0 - _TailWidth, u);
                float w = saturate((v - visibleFrom) / max(1.0 - visibleFrom, 1e-4)); // 残った幅の中での位置 0〜1
                float inside = step(visibleFrom, v);

                // 筆のかすれ(流れ方向に長いすじ)
                float2 np = float2(u * _NoiseScale.x - _TimeParameters.x * _NoiseScroll, v * _NoiseScale.y);
                float n = ValueNoise(np) * 0.65 + ValueNoise(np * 2.13 + 7.1) * 0.35;
                float breakup = saturate(u * _Breakup + (1.0 - life) * 0.6);
                float brush = smoothstep(breakup - 0.15, breakup + 0.15, n);

                // 光るふち(刃先側)と赤く光る範囲
                float edge = smoothstep(1.0 - _EdgeWidth, 1.0 - _EdgeWidth * 0.3, w) * (1.0 - smoothstep(0.97, 1.0, w));
                float glow = smoothstep(1.0 - _GlowWidth, 1.0, w);

                // 先頭・根元のぼかし、寿命
                float headMask = smoothstep(0.0, max(_HeadFade, 1e-4), u);
                float rootMask = smoothstep(0.0, max(_RootFade, 1e-4), w);
                float fade = inside * headMask * life;

                // 光(加算ぶん)。ふちは尾に行くほど弱く、かすれにくい
                float edgeAmount = edge * lerp(1.0, 0.3, u) * lerp(brush, 1.0, 0.5);
                float glowAmount = glow * brush * (1.0 - edge) * lerp(1.0, 0.4, u);
                float3 light = (_CoreColor.rgb * edgeAmount + _GlowColor.rgb * glowAmount) * _Intensity;

                // 暗い色で背景を沈める(根元と尾)
                float darkAlpha = _DarkColor.a * brush * rootMask * (1.0 - edge * 0.8);

                // HDRPは露出をかけた後の色を描く。0 ならシーンの露出どおり(物理的な明るさ)、1 なら設定した色のまま見える
                float exposure = lerp(GetCurrentExposureMultiplier(), 1.0, _ExposureCompensate);
                float3 rgb = (_DarkColor.rgb * darkAlpha + light) * exposure;
                return float4(rgb * fade, darkAlpha * fade);
            }
            ENDHLSL
        }
    }
}
