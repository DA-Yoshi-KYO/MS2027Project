// ノイズ(CSV_GlitchNoise)の範囲にする、追う相手のシルエットの型を描くシェーダー
// 追う相手のモデルの、画面に見えている所だけを白一色で描く(黒で消した型の上に描く)
//
// 制作者：　吉田京志郎
//
// メモ
// ・CSV_GlitchNoiseがCommandBuffer.DrawRendererで使う。マテリアルを付ける所は無い
// ・画面の奥行き(カメラの深度)と比べ、壁などに隠れている所は描かない(_DepthTolerance(m)までの差は見えているとみなす)
//   型は画面の半分の大きさなので、型の位置(_MaskSizeで割った0〜1)から、深度の画素の位置を求めて読む
// ・HDRPはカメラからの相対位置で描くので、HDRPのShaderVariables(TransformObjectToWorld)で位置を変換する
Shader "Hidden/Shader/SH_GlitchMask"
{
    SubShader
    {
        Tags{ "RenderPipeline" = "HDRenderPipeline" }
        Pass
        {
            Name "GlitchMask"

            ZWrite Off
            ZTest Always
            Blend Off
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

            float2 _MaskSize;
            float _DepthTolerance;

            float4 Vert(Attributes input) : SV_POSITION
            {
                float3 positionWS = TransformObjectToWorld(input.positionOS);
                return TransformWorldToHClip(positionWS);
            }

            float4 Frag(float4 positionCS : SV_POSITION) : SV_Target
            {
                // 同じ所の、画面に描かれている物の奥行き
                float2 uv = positionCS.xy / _MaskSize;
                uint2 depthPixel = min(uint2(uv * _ScreenSize.xy), uint2(_ScreenSize.xy) - 1);
                float sceneDepth = LinearEyeDepth(LoadCameraDepth(depthPixel), _ZBufferParams);
                float selfDepth = LinearEyeDepth(positionCS.z, _ZBufferParams);

                // 自分の方が奥なら(手前に壁などがあれば)描かない
                clip(sceneDepth + _DepthTolerance - selfDepth);
                return float4(1, 1, 1, 1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
