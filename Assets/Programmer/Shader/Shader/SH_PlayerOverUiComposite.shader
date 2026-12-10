// プレイヤーをUIの上に出す時に、一番上のUIとして貼るシェーダー(CS_PlayerOverUiが使う)
// ゲーム画面の写しを、体の「切り抜きの型」とエフェクトの覆っている範囲で切り抜いて貼る
//
// 制作者：　中出峻輔
//
// メモ
// ・_MainTex: ゲーム画面の写し(後処理まで終わった、いつもの見た目) / _MaskTex: 体の切り抜きの型(赤の値が濃さ)
//   _EffectTex: エフェクトだけを透明な黒の上に描いた絵(後処理の前。覆っている範囲を決めるのにだけ使う)
// ・色はゲーム画面の写しそのまま。濃さ(アルファ)は、体の型とエフェクトの覆っている範囲の大きい方 × RawImageの色のアルファ(フェードに使う)
//   エフェクトの覆っている範囲 = (エフェクトのアルファと、明るさ(RGBの最大)の大きい方) × _EffectGain を0〜1に切った値
//   (アルファで描く半透明のエフェクトはアルファで、アルファを書かない加算のエフェクトは明るさで拾う)
// ・_UseEffectが0なら、エフェクトは見ない(体だけ)
// ・Screen Space - OverlayのCanvasで使うUI用のシェーダー(UnityCG)。ライト・深度は使わない
Shader "Hidden/SH_PlayerOverUiComposite"
{
    Properties
    {
        _MainTex("Scene", 2D) = "black" {}
        _MaskTex("Mask", 2D) = "black" {}
        _EffectTex("Effect", 2D) = "black" {}
        _UseEffect("Use Effect", Float) = 1
        _EffectGain("Effect Gain", Float) = 2
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "IgnoreProjector" = "True" "RenderType" = "Transparent" "PreviewType" = "Plane" }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            sampler2D _MaskTex;
            sampler2D _EffectTex;
            float _UseEffect;
            float _EffectGain;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 color = tex2D(_MainTex, i.uv).rgb;
                float coverage = saturate(tex2D(_MaskTex, i.uv).r);

                if (_UseEffect > 0.5)
                {
                    float4 effect = max(tex2D(_EffectTex, i.uv), 0.0);
                    float effectCoverage = saturate(max(effect.a, max(effect.r, max(effect.g, effect.b))) * _EffectGain);
                    coverage = max(coverage, effectCoverage);
                }

                return float4(color, coverage * i.color.a);
            }
            ENDCG
        }
    }
}
