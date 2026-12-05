// 悪人への道案内の点(空中の点線の1つ分)のシェーダー(仮の見た目。本番の素材ができたら差し替える)
// 四角いメッシュをカメラへ向けて、丸い点として描く。壁・建物・プレイヤーの後ろにある点は隠れる
//
// 制作者：　吉田京志郎
//
// メモ
// ・HDRP用のUnlit。ライトの影響は受けない
// ・普通の深度テスト(ZTest LEqual)。手前に物がある点は描かない
// ・四角は1辺1(中心が原点)。大きさは_Size(直径、m)。メッシュを置いた位置が点の中心
// ・色(アルファ)は_Color。大きさ・色はCS_UIScanGuideViewがMaterialPropertyBlockで渡す
Shader "Custom/SH_ScanGuideDot"
{
    Properties
    {
        [HDR] _Color("Color", Color) = (3, 0.2, 0.2, 0.9)
        _Size("Size(直径 m)", Range(0.01, 1)) = 0.15
        _EdgeSoftness("Edge Softness(ふちをやわらかく消す幅)", Range(0.01, 1)) = 0.3
    }

    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+10" }

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma only_renderers d3d11 playstation xboxone xboxseries vulkan metal switch switch2
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float _Size;
                float _EdgeSoftness;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                // HDRPはカメラ相対のワールド座標を使う。点の中心から、カメラの右と上の向きに広げる
                float3 centerRWS = TransformObjectToWorld(float3(0.0, 0.0, 0.0));
                float3 right = UNITY_MATRIX_V[0].xyz;
                float3 up = UNITY_MATRIX_V[1].xyz;
                float3 positionRWS = centerRWS + (right * input.positionOS.x + up * input.positionOS.y) * _Size;
                output.positionCS = TransformWorldToHClip(positionRWS);
                output.uv = input.uv;
                return output;
            }

            float4 Frag(Varyings input) : SV_Target
            {
                // 中心からの距離(ふちが1)。丸く切り抜いて、ふちをやわらかく消す
                float radius = length(input.uv - 0.5) * 2.0;
                float alpha = (1.0 - smoothstep(1.0 - _EdgeSoftness, 1.0, radius)) * _Color.a;
                clip(alpha - 0.001);
                return float4(_Color.rgb, alpha);
            }
            ENDHLSL
        }
    }
}
