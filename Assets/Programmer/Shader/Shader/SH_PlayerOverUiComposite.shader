// プレイヤーをUIの上に出す時に、一番上のUIとして貼るシェーダー(CS_PlayerOverUiが使う)
// 体: ゲーム画面の写しを「切り抜きの型」で切り抜いて貼る / エフェクト: エフェクトだけの絵を乗算済みアルファで重ねる
//
// 制作者：　中出峻輔
//
// メモ
// ・_UseMaskが1(体): _MainTexがゲーム画面の写し、_MaskTexが切り抜きの型(赤の値が濃さ)
//   色はゲーム画面の写しそのまま、アルファは型の濃さ × RawImageの色のアルファ(フェードに使う)。Blend [_SrcBlend] [_DstBlend]
// ・_UseMaskが0(エフェクト): _MainTexが透明な黒の上に描いたエフェクトの絵(乗算済みアルファ)。Blend One OneMinusSrcAlpha
//   半透明のエフェクトは下のUIが透け、加算のエフェクトは光が上乗せされる。後処理はかかっていないので、明るすぎる所は1で切る
// ・重ね方(_SrcBlend・_DstBlend)と_UseMaskは、CS_PlayerOverUiがマテリアルに入れる
// ・Screen Space - OverlayのCanvasで使うUI用のシェーダー(UnityCG)。ライト・深度は使わない
Shader "Hidden/SH_PlayerOverUiComposite"
{
    Properties
    {
        _MainTex("Scene", 2D) = "black" {}
        _MaskTex("Mask", 2D) = "black" {}
        _UseMask("Use Mask", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend("Src Blend", Float) = 5
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend("Dst Blend", Float) = 10
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "IgnoreProjector" = "True" "RenderType" = "Transparent" "PreviewType" = "Plane" }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend [_SrcBlend] [_DstBlend]

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            sampler2D _MaskTex;
            float _UseMask;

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
                // エフェクト: 乗算済みアルファのまま(フェードは色・アルファの両方に掛ける)
                if (_UseMask < 0.5) return saturate(tex2D(_MainTex, i.uv)) * i.color.a;

                // 体: 写しを型で切り抜く
                float3 color = tex2D(_MainTex, i.uv).rgb;
                float alpha = saturate(tex2D(_MaskTex, i.uv).r) * i.color.a;
                return float4(color, alpha);
            }
            ENDCG
        }
    }
}
