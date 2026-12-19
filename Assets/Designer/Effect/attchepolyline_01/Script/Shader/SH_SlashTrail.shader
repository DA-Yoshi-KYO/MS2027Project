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
// ・横から見た時にうすくする(Side Fade): 帯は厚みの無い板なので、真横から見ると平べったい板が潰れて見える
//   「振りの平面をすれすれ(横)から見ている」かつ「帯の面を真横に近い角度で見ている」所だけ、うすくして消す
//   振りの平面より上(や下)から見ている時(いつものゲームのカメラ)は何も変わらない。帯の面を正面に近く見ている所も変わらない
//   Side View Angle : カメラが振りの平面からこの角度より上(下)にいる時は効かない。その半分の角度より低い(横から)と全部効く
//                     (角度は 振りの円の中心 から見たカメラの高さ。ゲームで変わってしまう時は下げる。横から見てまだ変な時は上げる)
//   Side Fade Angle : 帯の面をこの角度より真横に近く見ている所をうすくする(0° で消えきる)
//   振りの平面の向きと中心は CS_SlashRibbonEmitter がメッシュの UV1 / UV2 に入れる(入っていないメッシュでは効かない)
// ・浅く見える所だけ帯をカメラへ起こす(View Raise): 帯は振りの平面に寝た板なので、振りの平面をすれすれに見るカメラ
//   (振りの平面が傾いていて、前から見る時など)からは潰れて小さく見える
//   帯の面をカメラから Min View Angle より浅い角度で見ている所だけ、先端の道(UV3)を軸に、足りない角度の分だけ帯をカメラの方へ回す
//   Min View Angle 以上の角度で見えている所(後ろ・横から見た時など)は1ミリも動かない。形(長さ・太さ・三日月)は変えない
//   帯の流れる向きがカメラを向いている所(帯を端から見ている所)は、回しても太く見えないので回さない(Side Fade でうすくなる)
//   View Raise : 起こす強さ(0 で今まで通り)   Min View Angle : 帯がカメラからこの角度より浅く見えないようにする
//   Side Fade Angle は Min View Angle より小さくしておく(起こした所までうすくしないように)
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

        [Header(Side Fade)]
        _SideFade("Side Fade (横から見た時にうすくする強さ)", Range(0, 1)) = 1
        _SideViewAngle("Side View Angle (振りの平面をこの角度より横から見た時だけ)", Range(1, 45)) = 8
        _SideFadeAngle("Side Fade Angle (帯の面をこの角度より真横から見たらうすく)", Range(1, 89)) = 6

        [Header(View Raise)]
        _ViewRaise("View Raise (浅く見える所を起こす強さ)", Range(0, 1)) = 1
        _MinViewAngle("Min View Angle (帯がこの角度より浅く見えないように起こす)", Range(1, 45)) = 10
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
                float _SideFade;
                float _SideViewAngle;
                float _SideFadeAngle;
                float _ViewRaise;
                float _MinViewAngle;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                float4 plane      : TEXCOORD1;   // xyz: 振りの平面の向き  w: 1 なら入っている(CS_SlashRibbonEmitter が入れる)
                float3 center     : TEXCOORD2;   // 振りの円の中心
                float3 hinge      : TEXCOORD3;   // 帯を起こす軸の点(先端の道を振りの平面に乗せた所)
                float4 color      : COLOR;
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 positionRWS : TEXCOORD1;
                float  sideView    : TEXCOORD2;   // 振りの平面を横から見ている度合い(0 上・下から 〜 1 真横から)
                float4 color       : COLOR;
            };

            // 帯の点 position を、軸の点 hinge を通る「帯の流れる向き」の軸で回して、カメラから Min View Angle より浅く見えないようにする
            // (もう Min View Angle 以上で見えている所は、そのままの位置を返す)
            float3 RaiseTowardView(float3 position, float3 hinge, float3 center, float3 planeNormal)
            {
                // 帯の断面の向き: u = 軸の点 → 円の中心(振りの平面に沿った向き)、n = 振りの平面の向き
                float3 toCenter = center - hinge;
                toCenter -= planeNormal * dot(toCenter, planeNormal);
                float toCenterLength = length(toCenter);
                if (toCenterLength < 1e-4) return position;
                float3 u = toCenter / toCenterLength;
                float3 n = planeNormal;

                float3 offset = position - hinge;
                float t = dot(offset, u);
                float h = dot(offset, n);
                float3 rest = offset - u * t - n * h;   // 帯の流れる向きの分(回さない)
                if (t * t + h * h < 1e-10) return position;

                // カメラの向きを断面(u, n)に写す。R が小さい = 帯の流れる向きがカメラを向いている(帯を端から見ている)
                float3 view = GetWorldSpaceNormalizeViewDir(hinge);
                float a = dot(view, u);
                float b = dot(view, n);
                float R = sqrt(a * a + b * b);
                float s = sin(radians(_MinViewAngle));
                float weight = smoothstep(s, s * 2.0, R) * _ViewRaise;   // 端から見ている所は回しても太く見えないので回さない
                if (weight <= 0.0) return position;

                // 断面の角度 gamma(u → n の向き。π ごとに同じ)での面の見え方は |N・view| = R |cos(gamma + phi)|
                float gamma = atan2(h, t);
                float phi = atan2(a, b);
                float psi = acos(saturate(s / R));   // |cos| = s / R になる所(ここまで回せば Min View Angle で見える)
                float x = gamma + phi;
                x -= PI * floor(x / PI);              // 0 〜 π
                float delta = 0.0;
                if (x > psi && x < PI - psi)          // 浅すぎる: 近い方の境目まで回す
                    delta = (x - psi < PI - psi - x) ? (psi - x) : (PI - psi - x);
                delta *= weight;
                if (delta == 0.0) return position;

                float c = cos(delta);
                float sn = sin(delta);
                return hinge + rest + u * (t * c - h * sn) + n * (t * sn + h * c);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                // HDRPはカメラ相対のワールド座標を使う
                float3 positionRWS = TransformObjectToWorld(input.positionOS);

                // 振りの円の中心から見て、カメラが振りの平面からどれだけ上(下)にいるか
                float3 planeNormalWS = TransformObjectToWorldNormal(input.plane.xyz);
                float3 toCamera = GetWorldSpaceNormalizeViewDir(TransformObjectToWorld(input.center));
                float viewSin = abs(dot(planeNormalWS, toCamera));
                float viewAngle = radians(_SideViewAngle);
                float sideView = 1.0 - smoothstep(sin(viewAngle * 0.5), sin(viewAngle), viewSin);
                bool hasPlane = input.plane.w > 0.5 && dot(input.plane.xyz, input.plane.xyz) > 0.25;
                sideView = hasPlane ? sideView : 0.0;   // 入っていないメッシュ(CS_SlashTrail など)では効かない

                // 浅く見える所だけ帯をカメラへ起こす: 先端の道(軸の点)を通る、帯の流れる向きの軸で、足りない角度の分だけ回す
                if (hasPlane && _ViewRaise > 0.0)
                {
                    positionRWS = RaiseTowardView(positionRWS, TransformObjectToWorld(input.hinge), TransformObjectToWorld(input.center), planeNormalWS);
                }

                output.positionCS = TransformWorldToHClip(positionRWS);
                output.positionRWS = positionRWS;
                output.uv = input.uv;
                output.color = input.color;
                output.sideView = sideView;
                return output;
            }

            float4 Frag(Varyings input) : SV_Target
            {
                float2 uv = saturate(input.uv);
                float life = saturate(input.color.a);

                // 横から見た時にうすくする: 帯の面(三角形の向き)を真横に近く見ている所だけ
                float3 faceNormal = cross(ddy(input.positionRWS), ddx(input.positionRWS));
                float faceLength2 = dot(faceNormal, faceNormal);
                float3 viewDir = GetWorldSpaceNormalizeViewDir(input.positionRWS);
                float faceSin = faceLength2 > 1e-30 ? abs(dot(faceNormal, viewDir)) * rsqrt(faceLength2) : 1.0;
                float edgeOn = 1.0 - smoothstep(0.0, sin(radians(_SideFadeAngle)), faceSin);
                float sideFade = 1.0 - saturate(_SideFade * edgeOn * saturate(input.sideView));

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

                return float4((color * alpha + glowColor) * exposure, alpha * _Darken) * sideFade;
            }
            ENDHLSL
        }
    }
}
