// らせん状に回りながら上がっていく帯(CS_SpiralBand が作るメッシュ)に使うシェーダー
// 紫の帯テクスチャ(T_SpiralBand)を帯の長さ方向に流して、尾と頭をやわらかく消す
//
// 制作者：吉本竜
//
// メモ
// ・HDRP用のUnlit。ライトの影響は受けない
// ・Blend One OneMinusSrcAlpha(乗算済みアルファ)。暗い紫の所は背景を沈め、明るい筋は加算のように光る
//   (_Darken が 0 なら完全な加算、1 なら帯の形の分だけ背景を隠す)
// ・メッシュの値(CS_SpiralBand が入れる)
//   UV0   : テクスチャを貼る座標。x が帯の長さ方向(尾 → 頭)、y が幅方向(0 → 1)
//   UV1.x : 帯の中での位置。尾 0 → 頭 1(UV0 を「軌跡に貼り付け」にしていても、こちらは必ず 0〜1)
//   UV1.y : 帯ごとの乱数(0〜1)。帯ごとに流れの位置をずらすのに使う
//   頂点カラー : 色と全体の濃さ(α)。スクリプトが再生の始め・終わりのフェードを入れる
// ・テクスチャ(RGBA, sRGB ON, 横 Repeat / 縦 Clamp)
//   横(U)が帯の長さ方向(ループする)、縦(V)が帯の幅方向。RGB が色、A が形(どこに帯があるか)
// ・テクスチャは2枚重ねで流す(Layer 2)。同じ絵を違う速さ・違う繰り返し数で流して掛け合わせ、筋がずっと同じに見えないようにする
// ・明るさ(RGB の明るさ)が Hot Threshold を超えた所は Hot Boost 倍に明るくする(Bloom で白くにじませるため)
// ・_ExposureCompensate が 1 のとき、シーンの露出に関係なく設定した色の明るさで見える
// ・Houdini から書き出した Alembic(spiral_band.abc)に使う時は「Alembic Mesh」を ON にする(MT_SpiralBand_Alembic)
//   Alembic のメッシュには UV1 と頂点カラーが無いので、尾 → 頭 の位置は UV0.x から取り、頂点カラーは使わない
//   (Houdini の spiral_trail の「UV の付け方」は「帯全体で 0→1」にしておく。UV0.x がそのまま 尾 0 → 頭 1 になる)
Shader "MS2027/Effect/SH_SpiralBand"
{
    Properties
    {
        [Header(Texture)]
        _MainTex("Band Texture (RGB:色 A:形)", 2D) = "white" {}

        [Header(Ramp)]
        [ToggleUI] _UseRamp("Use Ramp (ON: テクスチャの明るさを熱さとして Ramp の色にする)", Float) = 0
        _RampTex("Ramp (左 熱さ0 → 右 熱さ1 の色)", 2D) = "white" {}
        _NoiseTex("Noise (流れるすじ。かすれと熱さのむら)", 2D) = "gray" {}
        _NoiseScroll("Noise Scroll (すじが流れる速さ)", Float) = -4
        _NoiseShape("Noise Shape (すじで形をかすれさせる強さ)", Range(0, 1)) = 0.5
        _NoiseHeat("Noise Heat (すじで熱さをむらにする強さ)", Range(0, 1)) = 0.5
        _RampGlowFrom("Ramp Glow From (Ramp の色がこの明るさを超えた所から光らせる。黒・赤黒は光らない)", Range(0, 1)) = 0.35
        _RampGlowTo("Ramp Glow To (この明るさで光りきる)", Range(0, 1)) = 0.7
        _Opacity("Opacity (形の濃さの倍率。上げるほど帯がべったり埋まる)", Range(0, 4)) = 1
        _ScrollSpeed("Scroll Speed (長さ方向に流れる速さ。1秒あたり)", Float) = 0.6

        [Header(Layer 2)]
        _Layer2Strength("Layer 2 Strength (2枚目を重ねる強さ)", Range(0, 1)) = 0.5
        _Layer2Tiling("Layer 2 Tiling (2枚目の繰り返し数の倍率)", Range(0.25, 4)) = 1.7
        _Layer2Speed("Layer 2 Speed (2枚目の流れる速さの倍率)", Range(-4, 4)) = 1.8

        [Header(Color)]
        [HDR] _Tint("Tint (色)", Color) = (1, 1, 1, 1)
        _Fade("Fade (全体の濃さ。スクリプトから 1→0 にしてフェードアウト)", Range(0, 1)) = 1
        _ShadowColor("Shadow Color (暗い所の色。黒にすると黒い煙になる)", Color) = (0, 0, 0, 1)
        _ShadowThreshold("Shadow Threshold (この明るさより暗い所を Shadow Color にする。0 = 使わない)", Range(0, 1)) = 0
        [HDR] _CoreColor("Core Color (明るい筋の芯の色)", Color) = (1, 1, 1, 1)
        _Intensity("Intensity (明るさ)", Range(0, 20)) = 2
        _HotThreshold("Hot Threshold (光らせる明るさ)", Range(0, 1)) = 0.55
        _HotBoost("Hot Boost (明るい筋を何倍にするか)", Range(1, 20)) = 4
        _Darken("Darken (背景を沈める強さ)", Range(0, 1)) = 0.7
        _ExposureCompensate("Exposure Compensate", Range(0, 1)) = 1

        [Header(Fade)]
        _TailFade("Tail Fade (尾をうすくする長さ。帯の長さの割合)", Range(0.001, 1)) = 0.35
        _HeadFade("Head Fade (頭をうすくする長さ。帯の長さの割合)", Range(0.001, 0.5)) = 0.04
        _EdgeFade("Edge Fade (幅の端をうすくする幅)", Range(0.001, 0.5)) = 0.08

        [Header(Mesh)]
        [ToggleUI] _AlembicMesh("Alembic Mesh (Houdini の .abc に使う時 ON)", Float) = 0

        [Header(Render)]
        [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull (Off で両面。Back で外側だけ)", Float) = 0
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
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 4.5
            #pragma only_renderers d3d11 playstation xboxone xboxseries vulkan metal switch switch2
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_RampTex); SAMPLER(sampler_RampTex);
            TEXTURE2D(_NoiseTex); SAMPLER(sampler_NoiseTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _NoiseTex_ST;
                float _UseRamp;
                float _NoiseScroll;
                float _NoiseShape;
                float _NoiseHeat;
                float _Opacity;
                float _RampGlowFrom;
                float _RampGlowTo;
                float _ScrollSpeed;
                float _Layer2Strength;
                float _Layer2Tiling;
                float _Layer2Speed;
                float4 _Tint;
                float4 _CoreColor;
                float4 _ShadowColor;
                float _ShadowThreshold;
                float _Fade;
                float _Intensity;
                float _HotThreshold;
                float _HotBoost;
                float _Darken;
                float _ExposureCompensate;
                float _TailFade;
                float _HeadFade;
                float _EdgeFade;
                float _Cull;
                float _AlembicMesh;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                float2 band       : TEXCOORD1;   // x: 尾 0 → 頭 1   y: 帯ごとの乱数
                float4 color      : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float2 band       : TEXCOORD1;
                float4 color      : COLOR;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                // HDRPはカメラ相対のワールド座標を使う
                float3 positionRWS = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(positionRWS);
                output.uv = input.uv;
                output.band = input.band;
                output.color = input.color;
                return output;
            }

            float4 Frag(Varyings input) : SV_Target
            {
                float time = _TimeParameters.x;
                // Alembic のメッシュは UV1 と頂点カラーが無いので、UV0.x と白を使う
                float2 band = lerp(input.band, float2(input.uv.x, 0.0), _AlembicMesh);
                float4 vertexColor = lerp(input.color, float4(1.0, 1.0, 1.0, 1.0), _AlembicMesh);
                float offset = band.y * 7.31;   // 帯ごとに流れの位置をずらす

                // 1枚目: 長さ方向に流す(尾 → 頭 の向きに流れる)
                float2 uv1 = input.uv * _MainTex_ST.xy + _MainTex_ST.zw;
                uv1.x += offset - time * _ScrollSpeed;
                float4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv1);

                // 2枚目: 違う繰り返し数・速さで流して掛け合わせる(筋がずっと同じ形に見えないように)
                float2 uv2 = input.uv * _MainTex_ST.xy * float2(_Layer2Tiling, 1.0) + _MainTex_ST.zw;
                uv2.x += offset * 1.37 - time * _ScrollSpeed * _Layer2Speed;
                uv2.y = 1.0 - uv2.y;                  // 上下を入れ替えて、筋が重ならないようにする
                float4 tex2 = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv2);
                tex.rgb = lerp(tex.rgb, max(tex.rgb, tex2.rgb), _Layer2Strength);
                tex.a *= lerp(1.0, saturate(0.35 + tex2.a), _Layer2Strength);

                // 形: 尾・頭・幅の端をやわらかく消す
                float along = saturate(band.x);
                float fade = smoothstep(0.0, _TailFade, along) * smoothstep(0.0, _HeadFade, 1.0 - along);
                float across = saturate(input.uv.y);
                fade *= smoothstep(0.0, _EdgeFade, across) * smoothstep(0.0, _EdgeFade, 1.0 - across);
                float luma = dot(tex.rgb, float3(0.299, 0.587, 0.114));

                // Ramp: 攻撃の軌跡と同じく、Noise でかすれさせ、熱さ(明るさ)を Ramp の色にする
                float noise = 0.5;
                if (_UseRamp > 0.5)
                {
                    float2 noiseUV = input.uv * _NoiseTex_ST.xy + _NoiseTex_ST.zw + float2(-time * _NoiseScroll, 0.0);
                    noise = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, noiseUV).r;
                    tex.a *= lerp(1.0, noise * 2.0, _NoiseShape);
                }
                float alpha = saturate(tex.a * _Opacity * fade * vertexColor.a * _Tint.a) * _Fade;

                // 色: 明るい筋はさらに明るくして Bloom でにじませる
                // テクスチャは白黒。暗い所は Tint、明るい筋ほど Core Color になる
                float3 tint = lerp(_Tint.rgb, _CoreColor.rgb, smoothstep(_HotThreshold, 1.0, luma));
                float3 color = tex.rgb * tint * vertexColor.rgb * _Intensity;
                // 暗い所は Shadow Color(黒)にする。Darken が高いと背景を隠すので、黒い煙として見える
                if (_ShadowThreshold > 0.0)
                    color = lerp(_ShadowColor.rgb, color, smoothstep(0.0, _ShadowThreshold, luma));
                if (_UseRamp > 0.5)
                {
                    // 光らせるのは Ramp の色が明るい所(赤)だけ。黒・赤黒い所は Hot Boost をかけない
                    float heat = saturate(luma * lerp(1.0, noise * 2.0, _NoiseHeat));
                    float3 ramp = SAMPLE_TEXTURE2D(_RampTex, sampler_RampTex, float2(heat, 0.5)).rgb;
                    float glow = smoothstep(_RampGlowFrom, max(_RampGlowTo, _RampGlowFrom + 1e-3), max(ramp.r, max(ramp.g, ramp.b)));
                    color = ramp * _Tint.rgb * vertexColor.rgb * _Intensity * lerp(1.0, _HotBoost, glow);
                }
                else
                {
                    color *= lerp(1.0, _HotBoost, smoothstep(_HotThreshold, 1.0, luma));
                }

                // HDRPは露出をかけた後の色を描く。0 ならシーンの露出どおり、1 なら設定した色のまま見える
                float exposure = lerp(GetCurrentExposureMultiplier(), 1.0, _ExposureCompensate);

                return float4(color * alpha * exposure, alpha * _Darken);
            }
            ENDHLSL
        }
    }
}
