/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-09 | 初回作成
 * ================================================ */

Shader "Custom/SH_UIChainPerspective"
{
    Properties
    {
        // ---- チェーンの画像(輪1つぶんの、左右がつながる画像。Wrap Mode は Repeat) ----
        [PerRendererData] _MainTex ("Chain Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)

        // ---- 並べ方と流れ ----
        _TileCount ("Tile Count", Float) = 4                         // 枠の長さに、画像を何回並べるか
        _ScrollSpeed ("Scroll Speed", Float) = 0.5                   // 1秒に、画像が何回ぶん流れるか。プラスで右(0側から1側)へ、マイナスで逆向き

        // ---- 遠近(左端=0側、右端=1側) ----
        _LeftScale ("Left Scale", Range(0.05, 1)) = 1                // 左端の高さの倍率
        _RightScale ("Right Scale", Range(0.05, 1)) = 0.5            // 右端の高さの倍率
        _Foreshortening ("Foreshortening", Range(0, 1)) = 1          // 0: 高さだけ変える。1: 遠い側ほど、輪の幅も詰まる(本物の遠近)
        _FarDarken ("Far Darken", Range(0, 1)) = 0                   // 遠い側(小さい側)を暗くする度合い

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
            "CanUseSpriteAtlas" = "False"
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

            float _TileCount;
            float _ScrollSpeed;
            float _LeftScale;
            float _RightScale;
            float _Foreshortening;
            float _FarDarken;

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
                return OUT;
            }

            fixed4 frag(v2f IN) : SV_Target
            {
                // 枠の中の位置(0〜1)。RawImage の uvRect を変えていなければ、texcoord がそのまま枠の位置になる
                float x = IN.texcoord.x;   // 長さの向き(0側 = 左端、1側 = 右端)
                float y = IN.texcoord.y;   // 幅の向き(0 = 下、1 = 上)

                // その位置での、高さの倍率(左端〜右端を、直線で結ぶ)
                float leftScale = max(_LeftScale, 0.01);
                float rightScale = max(_RightScale, 0.01);
                float s = lerp(leftScale, rightScale, x);

                // 枠の中央を基準に、高さを縮める。縮めた台形の外側は、後で透明にする
                float v = 0.5 + (y - 0.5) / s;

                // 長さの向きの、画像の貼り位置。
                // 本物の遠近(平面を傾けて見た時)の式は x * 右端の倍率 / その位置の倍率。
                // Foreshortening で、等間隔(0)と、この式(1)の間を選ぶ
                float perspectiveRate = x * rightScale / s;
                float rate = lerp(x, perspectiveRate, _Foreshortening);

                // 流れは、画像の貼り位置に足す(画像の側が、板の上を流れる)。
                // 近い側は大きく動き、遠い側は小さく動いて見える(= 奥行きに見える)
                float u = rate * _TileCount - _ScrollSpeed * _Time.y;

                float2 uv = float2(u, v);

                // 繰り返しの継ぎ目で、画像の縮小(ミップマップ)が乱れないよう、傾きは、折り返す前の値で取る
                half4 c = tex2Dgrad(_MainTex, uv, ddx(uv), ddy(uv)) + _TextureSampleAdd;

                // 台形の外側(v が 0〜1 の外)を、透明にする。縁は、1画素ぶんなめらかにする
                float edge = min(v, 1.0 - v);
                float aa = max(fwidth(v), 0.0001);
                float mask = saturate(edge / aa + 0.5);

                // 遠い側(小さい側)を暗くする
                float depth = s / max(leftScale, rightScale);
                c.rgb *= lerp(1.0, depth, _FarDarken);

                fixed4 color = c * IN.color;
                color.a *= mask;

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
