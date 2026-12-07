// 攻撃の軌跡(CS_SlashTrail が作る帯メッシュ)に使うシェーダー
// 帯の形と明るさは Shape テクスチャ、色は Ramp テクスチャ、かすれと消え方は Noise テクスチャで決める
//
// 制作者：吉本竜
//
// メモ
// ・HDRP用のUnlit。ライトの影響は受けない
// ・Blend One OneMinusSrcAlpha(乗算済みアルファ)。暗い赤で背景を沈めつつ、明るい所は加算のように光る
//   (_Darken が 0 なら完全な加算、1 なら形の分だけ背景を隠す)
// ・メッシュの値(CS_SlashTrail が入れる)
//   UV.x : 帯の先頭(今の武器の位置)0 → 尾 1     UV.y : 根元(内側)0 → 刃先(外側)1
//   頂点カラーのα : その点の残り寿命(1 → 0 で消える)
// ・テクスチャ
//   Shape (RGBA, sRGB OFF, Clamp) : 横(U)が 先頭→尾、縦(V)が 内側→外側
//                                   R = 熱さ(0 暗い赤 … 1 白く光る)  A = 形(どこに帯があるか)
//   Ramp  (RGB, sRGB ON, Clamp)   : 左端が熱さ0、右端が熱さ1 の色。R の値をこの色に置き換える
//   Noise (グレー, sRGB OFF, Repeat): 流れ方向に長いすじ。帯の上を流して、かすれ・消え方に使う
// ・寿命が減るほど、Noise の暗い所から削れて消える(Dissolve)。尾の方ほど先に削れる(Tail Dissolve)
// ・熱さが Hot Threshold を超えた所は Hot Boost 倍に明るくする(Bloom で白くにじませるため)
// ・_ExposureCompensate が 1 のとき、シーンの露出に関係なく設定した色の明るさで見える
// ・にじみ(Glow): 画面の Bloom(Volume の Bloom)とは別に、このシェーダーの中で光をにじませる
//   Shape をぼかして(小さいミップで)読み、熱さが Glow Threshold を超えた所の周りに Glow Color の光を足す
//   背景を沈めずに足すだけ(加算)なので、形の外(帯の中の透明な所)にも光がにじむ
//   Glow Intensity : にじみの明るさ(0 で無し)。Glow Size : にじみの広さ(ぼかす量。1 上げるごとに倍に広がる)
//   Glow Edge Fade : 帯(メッシュ)の端でにじみをうすくする幅(端で光がスパッと切れないように)
//   にじみは帯のメッシュの中にしか出ない。もっと外まで光らせたい時は、層の 根元側 / 先端側 を広げる
//   Glow Intensity / Intensity を上げると色が 1 を超えて明るくなるので、画面の Bloom もそのぶん強くかかる
//   (画面の Bloom そのものの強さは、シーンの Volume の Bloom の Intensity / Scatter で決まる。画面全体に効く)
Shader "MS2027/Effect/SH_SlashTrail"
{
    Properties
    {
        [Header(Texture)]
        [NoScaleOffset] _ShapeTex("Shape (R:熱さ A:形)", 2D) = "white" {}
        [NoScaleOffset] _RampTex("Ramp (熱さ → 色)", 2D) = "white" {}
        _NoiseTex("Noise (流れるすじ)", 2D) = "gray" {}

        [Header(Color)]
        _Tint("Tint", Color) = (1, 1, 1, 1)
        _Intensity("Intensity", Range(0, 50)) = 2
        _HotThreshold("Hot Threshold", Range(0, 1)) = 0.85
        _HotBoost("Hot Boost", Range(1, 100)) = 6
        _Darken("Darken (背景を沈める強さ)", Range(0, 1)) = 0.6
        _ExposureCompensate("Exposure Compensate", Range(0, 1)) = 1

        [Header(Noise)]
        _NoiseScroll("Noise Scroll (U方向の流れ)", Float) = 1.5
        _NoiseShape("Noise → 形 (かすれ)", Range(0, 1)) = 0.35
        _NoiseHeat("Noise → 熱さ (むら)", Range(0, 1)) = 0.25

        [Header(Dissolve)]
        _Dissolve("Dissolve (寿命で削れる量)", Range(0, 1.5)) = 1
        _TailDissolve("Tail Dissolve (尾ほど削れる量)", Range(0, 1)) = 0.35
        _DissolveSoftness("Dissolve Softness", Range(0.01, 0.5)) = 0.12

        [Header(Glow)]
        _GlowIntensity("Glow Intensity (にじみの明るさ)", Range(0, 50)) = 0
        _GlowSize("Glow Size (にじみの広さ)", Range(0, 7)) = 3
        _GlowThreshold("Glow Threshold (にじませる熱さ)", Range(0, 1)) = 0.5
        [HDR] _GlowColor("Glow Color", Color) = (1, 0.3, 0.15, 1)
        _GlowEdgeFade("Glow Edge Fade (帯の端でうすく)", Range(0.001, 0.5)) = 0.15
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

            TEXTURE2D(_ShapeTex); SAMPLER(sampler_ShapeTex);
            TEXTURE2D(_RampTex);  SAMPLER(sampler_RampTex);
            TEXTURE2D(_NoiseTex); SAMPLER(sampler_NoiseTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _NoiseTex_ST;
                float4 _Tint;
                float _Intensity;
                float _HotThreshold;
                float _HotBoost;
                float _Darken;
                float _ExposureCompensate;
                float _NoiseScroll;
                float _NoiseShape;
                float _NoiseHeat;
                float _Dissolve;
                float _TailDissolve;
                float _DissolveSoftness;
                float _GlowIntensity;
                float _GlowSize;
                float _GlowThreshold;
                float4 _GlowColor;
                float _GlowEdgeFade;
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
                float2 uv = saturate(input.uv);
                float life = saturate(input.color.a);

                float4 shape = SAMPLE_TEXTURE2D(_ShapeTex, sampler_ShapeTex, uv);
                float2 noiseUV = uv * _NoiseTex_ST.xy + _NoiseTex_ST.zw + float2(-_TimeParameters.x * _NoiseScroll, 0.0);
                float noise = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, noiseUV).r;

                // 形: Noise でかすれさせ、寿命が減るほど(尾ほど)Noise の暗い所から削る
                float coverage = shape.a * lerp(1.0, noise * 2.0, _NoiseShape);
                float erode = (1.0 - life) * _Dissolve + uv.x * _TailDissolve;
                float alpha = saturate(smoothstep(erode, erode + _DissolveSoftness, coverage));

                // 熱さ → 色(消えかけは少し冷める)
                float heat = saturate(shape.r * lerp(1.0, noise * 2.0, _NoiseHeat) * lerp(0.7, 1.0, life));
                float3 color = SAMPLE_TEXTURE2D(_RampTex, sampler_RampTex, float2(heat, 0.5)).rgb * _Tint.rgb;
                color *= _Intensity * lerp(1.0, _HotBoost, smoothstep(_HotThreshold, 1.0, heat));

                // HDRPは露出をかけた後の色を描く。0 ならシーンの露出どおり、1 なら設定した色のまま見える
                float exposure = lerp(GetCurrentExposureMultiplier(), 1.0, _ExposureCompensate);

                alpha *= _Tint.a;

                // にじみ: Shape をぼかして読み、熱い所の周りに光を足す(加算。背景は沈めない)
                float3 glowColor = 0.0;
                if (_GlowIntensity > 0.0)
                {
                    float4 blurred = SAMPLE_TEXTURE2D_LOD(_ShapeTex, sampler_ShapeTex, uv, _GlowSize);
                    float glowHeat = blurred.r * lerp(0.7, 1.0, life);
                    float glow = saturate((glowHeat - _GlowThreshold) / max(1.0 - _GlowThreshold, 1e-3)) * blurred.a;
                    float2 edge = min(uv, 1.0 - uv);
                    glow *= smoothstep(0.0, _GlowEdgeFade, edge.y) * smoothstep(0.0, _GlowEdgeFade * 0.5, edge.x);
                    glow *= life * _Tint.a;   // 消えるのに合わせてうすく
                    glowColor = _GlowColor.rgb * _GlowIntensity * glow;
                }

                return float4((color * alpha + glowColor) * exposure, alpha * _Darken);
            }
            ENDHLSL
        }
    }
}
