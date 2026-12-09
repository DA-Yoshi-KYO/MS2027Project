// キャラクターのシルエットのまわりにオーラを描くシェーダー(必殺技のチャージなど)
// CS_AuraPass(カスタムパス)が使う。2つのパスを使い分ける
//   0: マスク(キャラクターの映っている形を、一時的な画像に描く。画面には出ない)
//   1: 合成(画面全体を1回描く。マスクの形の外側に、上へ揺らめく光を重ねる)
//
// 制作者：吉本竜
//
// メモ
// ・HDRP用。加算(Blend One One)。カスタムパスの BeforePostProcess で描くので、Bloomがかかる
// ・モデルを膨らませる方式ではないので、髪や服が細かいパーツに分かれていても、形はシルエットにぴったり沿う
// ・体の表面には描かない(マスクの内側は何も足さない)
// ・オーラの幅は_Width(画面の高さに対する割合)。CS_Aura の Reference Distance の距離で、この幅になる
//   (遠くにいるほど細くなるよう、スクリプトが_AuraDistanceScaleを渡す)
// ・下からなぞるように上へ長く伸ばす(_RiseStretch 倍)。ノイズで伸び方がばらつき、炎のような形になる
// ・ノイズは上へ流れる(_FlowSpeed)。横の揺れは_Wobble、明るさの揺らぎは_Flicker、明るい筋は_CoreAmount
// ・全体の強さは_Intensity(0で消える)。さらに CS_Aura の再生・停止のフェード(_AuraFade)を掛ける。_PulseSpeed(回/秒)で脈打つ(深さは_PulseDepth)
// ・カメラの露出は掛けない(自動露出のシーンでも消えないように)。明るさは色(HDR)と_Intensityで決まる
// ・計算はキャラクターのまわりの四角の中だけ。外は何もしない(軽くするため)
//   四角は、スクリプトが渡す囲みの箱(_AuraBoundsCenter / _AuraBoundsExtents。ワールド座標)を、
//   マスクと同じ変換で画面に写して、頂点シェーダーで1回だけ求める(画面の上下の向きがずれないように)
Shader "Custom/SH_Aura"
{
    Properties
    {
        [HDR] _AuraColor("Aura Color(オーラの色)", Color) = (0.6, 1.2, 3.0, 1)
        [HDR] _CoreColor("Core Color(明るい筋の色)", Color) = (2.0, 2.6, 3.0, 1)
        _Intensity("Intensity(全体の強さ。0で消える)", Range(0, 3)) = 1

        [Header(Shape)]
        _Width("Width(オーラの幅。画面の高さに対する割合)", Range(0.002, 0.1)) = 0.018
        _RiseStretch("Rise Stretch(上へ伸びる倍率)", Range(1, 6)) = 2.5
        _Falloff("Falloff(外へ向かう消え方。大きいほど体の近くに集まる)", Range(0.3, 4)) = 1.4

        [Header(Flicker)]
        _FlameScale("Flame Scale(ゆらめきの細かさ。画面の高さあたりの数)", Range(1, 60)) = 18
        _FlowSpeed("Flow Speed(上へ流れる速さ)", Range(0, 5)) = 1.2
        _Wobble("Wobble(横の揺れ。幅に対する割合)", Range(0, 2)) = 0.6
        _Flicker("Flicker(明るさの揺らぎ)", Range(0, 1)) = 0.6
        _CoreAmount("Core Amount(明るい筋の強さ)", Range(0, 3)) = 1

        [Header(Pulse)]
        _PulseSpeed("Pulse Speed(脈打つ速さ 回/秒)", Range(0, 8)) = 1.5
        _PulseDepth("Pulse Depth(脈の深さ)", Range(0, 1)) = 0.3
    }

    HLSLINCLUDE
    #pragma target 4.5
    #pragma only_renderers d3d11 playstation xboxone xboxseries vulkan metal switch switch2

    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

    CBUFFER_START(UnityPerMaterial)
        float4 _AuraColor;
        float4 _CoreColor;
        float _Intensity;
        float _Width;
        float _RiseStretch;
        float _Falloff;
        float _FlameScale;
        float _FlowSpeed;
        float _Wobble;
        float _Flicker;
        float _CoreAmount;
        float _PulseSpeed;
        float _PulseDepth;
    CBUFFER_END

    // CS_AuraPass が渡す
    TEXTURE2D(_AuraMaskTexture);     // キャラクターの映っている形(r)
    float4 _AuraBoundsCenter;        // キャラクターを囲む箱の中心(絶対ワールド座標)
    float4 _AuraBoundsExtents;       // キャラクターを囲む箱の半分の大きさ
    float _AuraDistanceScale;        // 距離による幅の倍率
    float _AuraFade;                 // 再生・停止のフェード(0〜1。CS_Aura の Play / Stop)
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "RenderType" = "Transparent" "Queue" = "Transparent" }

        // 0: マスク
        Pass
        {
            Name "AuraMask"
            Tags { "LightMode" = "ForwardOnly" }

            Blend Off
            ZWrite Off
            ZTest LEqual      // 手前の物に隠れている所は描かない
            Cull Off

            HLSLPROGRAM
            #pragma vertex VertMask
            #pragma fragment FragMask

            float4 VertMask(float3 positionOS : POSITION) : SV_POSITION
            {
                return TransformWorldToHClip(TransformObjectToWorld(positionOS));
            }

            float4 FragMask() : SV_Target
            {
                return 1.0;
            }
            ENDHLSL
        }

        // 1: 合成(画面全体に1回)
        Pass
        {
            Name "AuraComposite"
            Tags { "LightMode" = "ForwardOnly" }

            Blend One One
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma vertex VertFull
            #pragma fragment FragFull

            struct VaryingsFull
            {
                float4 positionCS : SV_POSITION;
                nointerpolation float4 rect : TEXCOORD0;   // キャラクターのまわりの四角(画素。xmin, ymin, xmax, ymax)
            };

            // 囲みの箱を画面に写して、四角を求める(カメラの後ろに回り込む時は画面全体)
            float4 ScreenRect()
            {
                float2 rmin = float2(1e9, 1e9);
                float2 rmax = float2(-1e9, -1e9);
                [unroll] for (int i = 0; i < 8; i++)
                {
                    float3 sign = float3((i & 1) ? 1 : -1, (i & 2) ? 1 : -1, (i & 4) ? 1 : -1);
                    float3 positionRWS = GetCameraRelativePositionWS(_AuraBoundsCenter.xyz + _AuraBoundsExtents.xyz * sign);
                    float4 positionCS = TransformWorldToHClip(positionRWS);
                    if (positionCS.w <= 0.0) return float4(0, 0, _ScreenSize.xy);
                    float2 pixel = ComputeNormalizedDeviceCoordinates(positionRWS, UNITY_MATRIX_VP) * _ScreenSize.xy;
                    rmin = min(rmin, pixel);
                    rmax = max(rmax, pixel);
                }
                return float4(rmin, rmax);
            }

            VaryingsFull VertFull(uint vertexID : SV_VertexID)
            {
                VaryingsFull output;
                output.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
                output.rect = ScreenRect();
                return output;
            }

            // ---- 2Dのバリューノイズ(0〜1)
            float Hash2(float2 p)
            {
                p = frac(p * float2(0.1031, 0.1030));
                p += dot(p, p.yx + 33.33);
                return frac((p.x + p.y) * p.x);
            }

            float ValueNoise2(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
                float a = Hash2(i), b = Hash2(i + float2(1, 0)), c = Hash2(i + float2(0, 1)), d = Hash2(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            // 上へ流れるノイズ(縦に伸ばす)。p は画面の高さを1とした座標(上が0)
            float FlowNoise(float2 p, float seed)
            {
                float time = _TimeParameters.x;
                float2 q = float2(p.x * _FlameScale, (p.y + time * _FlowSpeed * 0.2) * _FlameScale * 0.45) + seed;
                return ValueNoise2(q) * 0.65 + ValueNoise2(q * 2.03 + 7.1) * 0.35;
            }

            float Mask(int2 pixel)
            {
                pixel = clamp(pixel, int2(0, 0), int2(_ScreenSize.xy) - 1);
                return LOAD_TEXTURE2D(_AuraMaskTexture, pixel).r;
            }

            float4 FragFull(VaryingsFull input) : SV_Target
            {
                float2 pixel = input.positionCS.xy;
                float4 rect = input.rect;
                float widthPx = _Width * _ScreenSize.y * _AuraDistanceScale;
                float reach = widthPx * (_RiseStretch + 1.0);

                // キャラクターのまわりの四角の外は何もしない
                if (pixel.x < rect.x - reach || pixel.x > rect.z + reach ||
                    pixel.y < rect.y - reach || pixel.y > rect.w + reach) discard;

                // 体の表面には描かない
                if (Mask(int2(pixel)) > 0.5) discard;

                float2 p = pixel / _ScreenSize.y;
                float n = FlowNoise(p, 0.0);

                // 横に揺らしてから、まわりにキャラクターの形があるか探す
                float2 center = pixel + float2((FlowNoise(p, 13.7) - 0.5) * _Wobble * widthPx, 0);
                float glow = 0.0;
                const int DIRS = 12;
                const int RINGS = 4;
                [unroll] for (int i = 0; i < DIRS; i++)
                {
                    float angle = i * (TWO_PI / DIRS);
                    float2 dir = float2(cos(angle), sin(angle));
                    // 下(画素のyが大きい方)を見る時ほど遠くまで見る = 形の上へ長く伸びる。ノイズで伸び方をばらつかせる
                    float stretch = lerp(1.0, _RiseStretch * (0.4 + 1.2 * n), saturate(dir.y));
                    [unroll] for (int j = 1; j <= RINGS; j++)
                    {
                        float t = j / (float)RINGS;   // 0〜1(外ほど大きい)
                        float m = Mask(int2(center + dir * (widthPx * stretch * t)));
                        glow = max(glow, m * (1.0 - t + 1.0 / RINGS));
                    }
                }
                glow = pow(saturate(glow), _Falloff);

                float flicker = lerp(1.0 - _Flicker, 1.0, n);
                float core = pow(saturate(n * 1.25), 4.0) * _CoreAmount * glow;
                float pulse = lerp(1.0 - _PulseDepth, 1.0, 0.5 + 0.5 * sin(_TimeParameters.x * _PulseSpeed * TWO_PI));

                float3 color = (_AuraColor.rgb * flicker * glow + _CoreColor.rgb * core) * pulse * _Intensity;
                return float4(color * _AuraFade, 1.0);   // 露出は掛けない(シーンの露出設定に関係なく、同じ明るさで見える)
            }
            ENDHLSL
        }
    }
}
