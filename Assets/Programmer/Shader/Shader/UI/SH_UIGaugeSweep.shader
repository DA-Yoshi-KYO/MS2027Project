/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-15 | 初回作成
 * ================================================ */

/// <summary>
/// 
/// </summary>
Shader "Custom/SH_UIGaugeSweep"
{
    Properties
    {
        // ---- 本体(Image の Sprite が、ここに自動で入る) ----
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)

        // ---- 左から右へ、1回だけ通る模様(画像1枚) ----
        _PatternTex ("Pattern Tex", 2D) = "white" {}              // 通らせたい画像(背景は透明の PNG)
        _PatternColor ("Pattern Color", Color) = (1,1,1,1)        // 画像の色に掛ける色
        _PatternStrength ("Pattern Strength", Range(0,1)) = 1     // 模様の濃さ
        [Toggle] _PatternAdd ("Additive", Float) = 0              // ON: 足し算で明るく重ねる / OFF: ふつうに重ねる

        // ---- 模様の大きさ(画像全体を1とした割合) ----
        _PatternCount ("Pattern Count", Range(1,6)) = 2           // 模様(画像)を、横に何個並べて通すか。2なら「＞＞」
        _PatternGap ("Pattern Gap", Range(0,0.9)) = 0.2           // 並べた画像の間の間隔。0でくっつく。大きいほど離れる(1個ぶんのマスに対する割合)
        _PatternWidth ("Pattern Width", Range(0.01,1)) = 0.3      // 並べた全体の横幅。0.3なら、画像の横幅の30%
        _PatternHeight ("Pattern Height", Range(0.01,1)) = 1      // 模様の縦幅。1なら、画像の高さいっぱい

        // ---- 動き ----
        _Speed ("Speed", Float) = 1                               // 1秒に進む距離(画像の横幅を1として)。1なら、1秒で画像の横幅ぶん
        _Interval ("Interval", Float) = 1.5                       // 画面外へ消えてから、次に出るまでの待ち時間(秒)
        _TimeOffset ("Time Offset", Float) = 0                    // 開始のずらし(秒)。複数の画像で、ずらしたいとき用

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
            float _PatternCount;
            float _PatternGap;
            float _PatternWidth;
            float _PatternHeight;
            float _Speed;
            float _Interval;
            float _TimeOffset;

            v2f vert(appdata_t v)
            {
                v2f OUT;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                // 模様の位置は、画像の中の位置(UV)から作る。
                // → 画像の大きさや Pivot を、教えなくていい(マテリアルを付けるだけで動く)
                OUT.worldPosition = v.vertex;
                OUT.vertex = UnityObjectToClipPos(OUT.worldPosition);
                OUT.texcoord = TRANSFORM_TEX(v.texcoord, _MainTex);
                OUT.color = v.color * _Color;
                return OUT;
            }

            fixed4 frag(v2f IN) : SV_Target
            {
                // 本体(Image の Sprite)。形(透明な部分)は、この画像で決まる
                half4 baseColor = (tex2D(_MainTex, IN.texcoord) + _TextureSampleAdd) * IN.color;

                // 画像の中の位置(0〜1)。左下が(0,0)、右上が(1,1)
                float2 uv = IN.texcoord;

                float patternWidth = max(_PatternWidth, 0.0001);
                float patternHeight = max(_PatternHeight, 0.0001);

                // ---- 動き ----
                // 模様の左端は、「模様が全部画像の左の外」から、「全部画像の右の外」まで進む。
                // 進み終わったら、_Interval 秒だけ待って、また左から出る。
                float travel = 1.0 + patternWidth;
                float speed = max(_Speed, 0.0001);
                float moveTime = travel / speed;
                float period = moveTime + max(_Interval, 0.0);

                float t = _Time.y + _TimeOffset;
                t = t - period * floor(t / period);

                // 待ち時間のあいだは、模様を出さない
                float moving = step(t, moveTime);

                float leftEdge = -patternWidth + t * speed;

                // 模様の縦は、画像の縦の真ん中に合わせる
                float bottomEdge = 0.5 - patternHeight * 0.5;

                // 模様の画像の中の位置(0〜1)
                float2 g = float2(
                    (uv.x - leftEdge) / patternWidth,
                    (uv.y - bottomEdge) / patternHeight
                );

                float inside =
                    step(0.0, g.x) * step(g.x, 1.0) *
                    step(0.0, g.y) * step(g.y, 1.0);

                // 模様の端で、画像の縮小(ミップマップ)が乱れないように、傾きを渡す
                // 横に _PatternCount 個並べる。1個ぶんの中での位置(0〜1)に直す
                float count = max(1.0, floor(_PatternCount + 0.5));
                float cellX = g.x * count;

                // 1個ぶんのマスの中で、画像は (1 - 間隔) の幅になり、真ん中に置かれる。
                // 残りが、隣との間隔になる。
                float gap = saturate(_PatternGap);
                float imageRatio = max(1.0 - gap, 0.05);
                float cellFrac = cellX - floor(cellX);
                float2 gCell = float2(
                    (cellFrac - gap * 0.5) / imageRatio,
                    g.y
                );

                float cellInside = step(0.0, gCell.x) * step(gCell.x, 1.0);

                float2 gradX = ddx(g) * float2(count / imageRatio, 1.0);
                float2 gradY = ddy(g) * float2(count / imageRatio, 1.0);

                half4 pattern = tex2Dgrad(_PatternTex, gCell, gradX, gradY);
                pattern.a *= inside * cellInside * moving;

                // 模様は、画像の形(透明でない部分)の中だけに出す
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