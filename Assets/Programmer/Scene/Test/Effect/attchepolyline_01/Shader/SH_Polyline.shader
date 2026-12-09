// ポリライン(CS_PolylineEmitter の Line Renderer)に使う、シンプルな線のシェーダー
//
// 制作者：吉本竜
//
// メモ
// ・HDRP用のUnlit。ライトの影響は受けない
// ・Blend One OneMinusSrcAlpha(乗算済みアルファ)。白い地面の上でも色が見える
// ・色 = Color × Line Renderer の Color(Gradient) × Intensity
//   濃さ = Color の α × Line Renderer の Color の α(頭 1 → 尾 0 にすると尾が消えていく)
// ・Edge Softness : 線の太さ方向(UV.y)の端をぼかす量。0 ならくっきり
// ・Exposure Compensate が 1 のとき、シーンの露出に関係なく設定した色の明るさで見える
// ・崩れて消える(Dissolve)
//   Dissolve が 0 → 1 になるにつれて、Noise Texture の暗い所から穴が開いて、ぼろぼろに崩れて消える
//   Dissolve は CS_PolylineEmitter が、線を止めてから「消えるまでの時間」で 0 → 1 にする(マテリアルの値は再生中は使われない)
//   崩れ方を見る時は、CS_TestTimeControl で消えている途中に止めて(P)、1コマずつ(.)進めるとよい
//   Noise Texture : 崩れ方の模様(R を使う)。Tiling の X が線の長さ方向、Y が太さ方向の細かさ
//                   Line Renderer の Texture Mode が Stretch の時、UV.x は 頭 0 → 尾 1
//   Dissolve Tail First : 尾の方から先に崩す量。0 なら全体が同時に崩れる、1 なら尾から頭へ順に崩れていく
//   Dissolve Softness : 崩れた穴の縁のぼかし。0 ならパキッと欠ける
//   Dissolve Edge Width / Color : 崩れかけの縁に付ける色の幅と色(燃えカスのような縁)。幅 0 なら付けない
Shader "MS2027/Effect/SH_Polyline"
{
    Properties
    {
        _Color("Color", Color) = (1, 0.12, 0.08, 1)
        _Intensity("Intensity", Range(0, 10)) = 1.5
        _EdgeSoftness("Edge Softness", Range(0, 0.5)) = 0.2
        _ExposureCompensate("Exposure Compensate", Range(0, 1)) = 1

        [Header(Dissolve)]
        _NoiseTex("Noise Texture", 2D) = "gray" {}
        _Dissolve("Dissolve", Range(0, 1)) = 0
        _DissolveTailFirst("Dissolve Tail First", Range(0, 1)) = 0.5
        _DissolveSoftness("Dissolve Softness", Range(0, 0.5)) = 0.03
        _DissolveEdgeWidth("Dissolve Edge Width", Range(0, 0.5)) = 0.1
        [HDR] _DissolveEdgeColor("Dissolve Edge Color", Color) = (2.5, 0.5, 0.25, 1)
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

            TEXTURE2D(_NoiseTex);
            SAMPLER(sampler_NoiseTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float _Intensity;
                float _EdgeSoftness;
                float _ExposureCompensate;
                float4 _NoiseTex_ST;
                float _Dissolve;
                float _DissolveTailFirst;
                float _DissolveSoftness;
                float _DissolveEdgeWidth;
                float4 _DissolveEdgeColor;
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

            float4 Frag(Varyings input) : SV_Target
            {
                float edge = min(input.uv.y, 1.0 - input.uv.y);
                float alpha = saturate(input.color.a * _Color.a) * smoothstep(0.0, max(_EdgeSoftness, 1e-4), edge);
                float3 color = _Color.rgb * input.color.rgb * _Intensity;

                // 崩れて消える。尾(UV.x = 1)の方から先に進める
                float noise = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, input.uv * _NoiseTex_ST.xy + _NoiseTex_ST.zw).r;
                float progress = saturate(_Dissolve * (1.0 + _DissolveTailFirst) - _DissolveTailFirst * (1.0 - input.uv.x));
                float softness = max(_DissolveSoftness, 1e-4);
                float threshold = lerp(-softness - 0.01, 1.0, progress);   // 0 の時は1つも欠けない、1 の時は全部消える
                float remain = noise - threshold;
                alpha *= smoothstep(0.0, softness, remain);
                float burn = (1.0 - smoothstep(0.0, max(_DissolveEdgeWidth, 1e-4), remain)) * step(1e-4, _DissolveEdgeWidth) * saturate(progress * 20.0);
                color = lerp(color, _DissolveEdgeColor.rgb, burn);

                // HDRPは露出をかけた後の色を描く。0 ならシーンの露出どおり、1 なら設定した色のまま見える
                float exposure = lerp(GetCurrentExposureMultiplier(), 1.0, _ExposureCompensate);
                return float4(color * alpha * exposure, alpha);
            }
            ENDHLSL
        }
    }
}
