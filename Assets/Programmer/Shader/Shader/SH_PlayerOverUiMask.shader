// プレイヤーをUIの上に出す時の「切り抜きの型」を描くシェーダー(CS_PlayerOverUiPassが使う)
// プレイヤーのメッシュを白一色で描く。黒く消した型のテクスチャに描き、白い所だけがUIの上に出る
//
// 制作者：　中出峻輔
//
// メモ
// ・HDRP用。カスタムパス(CommandBuffer.DrawRenderer)から描くので、LightModeは付けない
// ・深度は見ない(型なので、重なっていても白になればよい)。裏面も描く
// ・HDRPはカメラ相対のワールド座標を使うので、TransformObjectToWorld → TransformWorldToHClipで変換する
Shader "Hidden/SH_PlayerOverUiMask"
{
    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" }

        Pass
        {
            Name "Mask"

            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma only_renderers d3d11 playstation xboxone xboxseries vulkan metal switch switch2
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

            struct Attributes
            {
                float3 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformWorldToHClip(TransformObjectToWorld(input.positionOS));
                return output;
            }

            float4 Frag(Varyings input) : SV_Target
            {
                return float4(1.0, 1.0, 1.0, 1.0);
            }
            ENDHLSL
        }
    }
}
