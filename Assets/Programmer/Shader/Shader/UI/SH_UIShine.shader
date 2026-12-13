/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-12 | 初回作成
 * ================================================ */

/// <summary>
/// 
/// </summary>
Shader "Custom/UI/SH_UIShine"
{
    Properties
    {
        // ---- 画像本体(Image の Sprite が、ここに自動で入る) ----
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)

        // ---- 光の帯 ----
        _ShineColor ("Shine Color", Color) = (1,1,1,1)             // 光の色
        _ShineStrength ("Shine Strength", Range(0,2)) = 1           // 光の強さ
        _ShineWidth ("Shine Width", Range(0.02,1)) = 0.18           // 帯の太さ(画面の高さに対する割合)
        _ShineAngle ("Shine Angle", Range(0,180)) = 45              // 帯の傾き(度)。45 で、左下から右上へ向かう、斜めの帯
        _ShineSpeed ("Shine Speed", Float) = 0.9                    // 帯が進む速さ(1秒に、画面の高さの何倍ぶん進むか)
        _ShineInterval ("Shine Interval", Float) = 3.5              // 帯が通る間隔(秒)。この間隔で、1回ずつ通る
        _ShineOffset ("Shine Offset", Float) = 0                    // 通り始めの時刻のずらし(秒)

        // ---- 光る/光らない ----
        _ShineActive ("Shine Active", Float) = 1                    // 1: 光る / 0: 光らない。初期値は 1(最初から、ずっと光る)

        // ---- UI のマスク用(Inspector には出さない) ----
        [HideInInspector] _StencilComp ("Stencil Comparison", Float) = 8
        [HideInInspector] _Stencil ("Stencil ID", Float) = 0
        [HideInInspector] _StencilOp ("Stencil Operation", Float) = 0
        [HideInInspector] _StencilWriteMask ("Stencil Write Mask", Float) = 255
        [HideInInspector] _StencilReadMask ("Stencil Read Mask", Float) = 255
        [HideInInspector] _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
            "CanUseSpriteAtlas" = "True"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "Default"
        CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP

            struct appdata_t
            {
                float4 vertex   : POSITION;
                float4 color    : COLOR;
                float2 texcoord : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 vertex        : SV_POSITION;
                fixed4 color         : COLOR;
                float2 texcoord      : TEXCOORD0;
                float4 worldPosition : TEXCOORD1;
                float2 screenPos     : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            fixed4 _Color;
            fixed4 _TextureSampleAdd;
            float4 _ClipRect;
            float4 _MainTex_ST;

            fixed4 _ShineColor;
            float _ShineStrength;
            float _ShineWidth;
            float _ShineAngle;
            float _ShineSpeed;
            float _ShineInterval;
            float _ShineOffset;
            float _ShineActive;

            v2f vert(appdata_t v)
            {
                v2f OUT;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                OUT.worldPosition = v.vertex;
                OUT.vertex = UnityObjectToClipPos(OUT.worldPosition);
                OUT.texcoord = TRANSFORM_TEX(v.texcoord, _MainTex);
                OUT.color = v.color * _Color;

                // 画面上の位置(0〜1)。画像ごとではなく、画面全体で、1本の帯が通るように、この座標で光を計算する。
                // 画面の外(Overlay の Canvas)でも、Camera の Canvas でも、同じように 0〜1 になる
                float2 ndc = OUT.vertex.xy / OUT.vertex.w;
                OUT.screenPos = ndc * 0.5 + 0.5;
                return OUT;
            }

            fixed4 frag(v2f IN) : SV_Target
            {
                half4 color = (tex2D(_MainTex, IN.texcoord) + _TextureSampleAdd) * IN.color;

                // 光らせない時は、ここで終わり(演出が終わるまでは、何もしない)
                if (_ShineActive > 0.5)
                {
                    // 画面の縦横比を考えた、画面上の位置(縦を1とした座標)。帯が、画面の角度どおりの斜めになるように
                    float aspect = _ScreenParams.x / _ScreenParams.y;
                    float2 p = float2(IN.screenPos.x * aspect, IN.screenPos.y);

                    // 帯の進む向き(単位ベクトル)。角度 0 = 右向き、90 = 上向き、45 = 右上向き
                    float rad = radians(_ShineAngle);
                    float2 dir = float2(cos(rad), sin(rad));

                    // 帯の位置の基準になる軸(進む向きに、どれだけ進んだか)。画面の角から角まで、帯が通る長さ
                    float span = aspect * abs(dir.x) + abs(dir.y);
                    float along = dot(p, dir);
                    // 画面の左下の角が、いちばん手前(最小)、右上の角が、いちばん奥(最大)になるように、ずらす
                    float minAlong = min(min(0.0, aspect * dir.x), min(dir.y, aspect * dir.x + dir.y));
                    float pos = along - minAlong;

                    // 時刻。間隔ごとに繰り返す。ゲーム開始からの時刻(_Time.y)をそのまま使う。
                    // 時刻が増え続けるので、いつ画面に出ても、帯は、間隔ごとに、通り続ける
                    float t = _Time.y - _ShineOffset;
                    float interval = max(_ShineInterval, 0.01);
                    float cycle = t - floor(t / interval) * interval;
                    float travel = span + _ShineWidth * 2.0;

                    // 帯の中心の位置。-帯の太さ から、画面の長さ + 帯の太さ まで、進む。
                    float center = -_ShineWidth + cycle * _ShineSpeed;

                    // 帯の中での位置(中心が 0、端が ±1)。なめらかに、端で 0 になる光の山
                    float d = (pos - center) / max(_ShineWidth, 0.001);
                    float band = saturate(1.0 - abs(d));
                    band = band * band * (3.0 - 2.0 * band);   // なめらかにする(SmoothStep)

                    // 画像の形の中だけ(透明な部分には、光らせない)
                    float shine = band * _ShineStrength * color.a;

                    // 足し算で、明るくする
                    color.rgb += _ShineColor.rgb * _ShineColor.a * shine;
                }

                #ifdef UNITY_UI_CLIP_RECT
                color.a *= UnityGet2DClipping(IN.worldPosition.xy, _ClipRect);
                #endif

                #ifdef UNITY_UI_ALPHACLIP
                clip(color.a - 0.001);
                #endif

                return color;
            }
        ENDCG
        }
    }
}