/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-02 | 初回作成
 * ================================================ */

/// <summary>
/// 
/// </summary>
Shader "Custom/SH_UIGaugeFlow"
{
    Properties
    {
        // ---- ゲージ本体(Image の Sprite が、ここに自動で入る) ----
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)

        // ---- 流れる模様(○の画像1枚を、並べて流す) ----
        _PatternTex ("Pattern Tex", 2D) = "white" {}              // ○の画像を1枚入れる(背景は透明の PNG)
        _PatternColor ("Pattern Color", Color) = (1,1,1,1)        // ○の色(画像の色に掛ける)
        _PatternStrength ("Pattern Strength", Range(0,1)) = 1     // ○の濃さ
        [Toggle] _PatternAdd ("Additive", Float) = 0              // ON: 足し算で明るく重ねる / OFF: ふつうに重ねる
        _CellSize ("Cell Size", Float) = 40                       // ○1個ぶんのマスの大きさ(Canvas の単位。ピクセルに近い)
        _CircleScale ("Circle Scale", Range(0.2,1)) = 1           // マスの中の○の大きさ。小さくすると、○と○の間が空く
        [Toggle] _Stagger ("Stagger Rows", Float) = 1             // ON: 1段おきに半マスずらして並べる(○ ○ / ずらして ○ ○)
        _ScrollSpeed ("Scroll Speed", Float) = 0.5                // 1秒に何マス流れるか。マイナスで逆向き
        _Direction ("Direction", Vector) = (1,1,0,0)              // 流れる向き。(1,1)で、左下から右上へ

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
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            fixed4 _Color;
            fixed4 _TextureSampleAdd;
            float4 _ClipRect;
            float4 _MainTex_ST;

            sampler2D _PatternTex;
            fixed4 _PatternColor;
            float _PatternStrength;
            float _PatternAdd;
            float _CellSize;
            float _CircleScale;
            float _Stagger;
            float _ScrollSpeed;
            float4 _Direction;

            v2f vert(appdata_t v)
            {
                v2f OUT;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                // 模様の座標は、Sprite の UV ではなく、この位置(Canvas 上の位置)から作る。
                // → Sprite Atlas に入れた画像でも、○が歪まない(○は、いつも円のまま)
                OUT.worldPosition = v.vertex;
                OUT.vertex = UnityObjectToClipPos(OUT.worldPosition);
                OUT.texcoord = TRANSFORM_TEX(v.texcoord, _MainTex);
                OUT.color = v.color * _Color;
                return OUT;
            }

            fixed4 frag(v2f IN) : SV_Target
            {
                // ゲージ本体(Image の Sprite)。形(透明な部分)は、この画像で決まる
                half4 baseColor = (tex2D(_MainTex, IN.texcoord) + _TextureSampleAdd) * IN.color;

                // 流れる向き(長さ0なら、左下から右上へ)
                float2 direction = _Direction.xy;
                float directionLength = length(direction);
                direction =
                    directionLength > 0.0001
                        ? direction / directionLength
                        : float2(0.70710678, 0.70710678);

                // マス単位の座標。時間とともに、向きの逆へずらす
                // (= 模様が、向きの方へ流れて見える。Y は上が大きい)
                float2 p =
                    IN.worldPosition.xy / max(_CellSize, 0.0001)
                    - direction * (_ScrollSpeed * _Time.y);

                // 模様の端で、画像の縮小(ミップマップ)が乱れないように、先に傾きを取っておく
                float2 gradX = ddx(p);
                float2 gradY = ddy(p);

                // 段(行)の番号。奇数段だけ、半マスずらす(負の値でも 0/1 になる)
                float row = floor(p.y);
                float odd = row - 2.0 * floor(row * 0.5);

                // マスの中の位置(0〜1)
                float2 f = float2(
                    frac(p.x + odd * 0.5 * _Stagger),
                    frac(p.y)
                );

                // マスの中の○の大きさ(中心を保ったまま拡縮)。マスの外は、透明
                float circleScale = max(_CircleScale, 0.01);
                float2 g = (f - 0.5) / circleScale + 0.5;

                float inside =
                    step(0.0, g.x) * step(g.x, 1.0) *
                    step(0.0, g.y) * step(g.y, 1.0);

                half4 pattern = tex2Dgrad(_PatternTex, g, gradX / circleScale, gradY / circleScale);
                pattern.a *= inside;

                // ○は、ゲージの形の中だけに出す(ゲージが溜まっていない所には、そもそも描かれない)
                half a = pattern.a * _PatternStrength * _PatternColor.a * baseColor.a;
                half3 patternRgb = pattern.rgb * _PatternColor.rgb;

                half3 mixed = lerp(baseColor.rgb, patternRgb, a);   // ふつうに重ねる
                half3 added = baseColor.rgb + patternRgb * a;       // 足し算で重ねる

                half4 color = half4(lerp(mixed, added, _PatternAdd), baseColor.a);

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

