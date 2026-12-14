// プレイヤーの武器(鎌)が地面にめり込んだ部分を、地面より手前に描くための深度の書き換え用シェーダー
// CS_WeaponOverGroundPass(カスタムパス)が、武器のRendererをこのシェーダーで描く。画面の色には何も描かない(深度とステンシルだけ)
//   0: 印付け  : 武器の面のうち、足元の高さ(_WeaponGroundHeight)より下にあって、手前にあるのが「地面」だけの画素に、ステンシルの印を付ける
//   1: 深度を一番奥に: 印の付いた画素の深度を、いったん一番奥にする
//   2: 深度書換: 印の付いた画素に、武器の一番手前の面の深度(ほんの少し奥)を書く
//   3: 印消し  : ステンシルの印を消す
//   (Rendererが複数ある時は、全部の0 → 全部の1 → 全部の2 → 全部の3の順に描く)
//   この後でCS_WeaponOverGroundPassが、武器の元のマテリアル(深度の比べ方だけLessEqualにしたコピー)で描き直すと、
//   地面にめり込んだ部分だけが地面の手前に描かれる
//
// 制作者：　秋野翔太
//
// メモ
// ・「地面」は、足元の高さの水平面より下の空間とみなす(地面のマテリアルやレイヤーでは見分けない)
//   カメラから武器の面までの線が、足元の水平面と交わる点より(_WeaponGroundMargin(m)だけ手前より)奥に、手前の物があれば、それは地面とみなす
//   それより手前にある物(壁・敵・他のキャラなど)に隠れている部分は、今まで通り隠れたまま
// ・深度は逆向き(Reversed-Z)でも、ZTestの向きはUnityが合わせるので、LEqualのまま書く
// ・ステンシルはHDRPがユーザー用に空けているビット(UserBit0 = 64)だけを使い、パス3で必ず消す
// ・色は書かない(ColorMask 0)。見た目は元のマテリアルの描き直しで出る
Shader "Hidden/Custom/SH_WeaponOverGround"
{
    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" }

        HLSLINCLUDE
        #pragma target 4.5
        #pragma only_renderers d3d11 playstation xboxone xboxseries vulkan metal switch switch2

        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
        #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

        // CS_WeaponOverGroundPassが、武器ごとに描く前に入れる
        float _WeaponGroundHeight;   // 足元の高さ(ワールドのY)
        float _WeaponGroundMargin;   // 地面とみなす厚み(m)。足元の面よりこれだけ上にある物までは地面とみなす
        float _WeaponDepthPush;      // 深度を書き換える時に、武器の面より奥へずらす距離(m)。描き直しの時に必ず通るように

        struct Attributes
        {
            float3 positionOS : POSITION;
        };

        struct Varyings
        {
            float4 positionCS  : SV_POSITION;
            float3 positionRWS : TEXCOORD0;   // カメラ相対のワールド座標
        };

        Varyings Vert(Attributes input)
        {
            Varyings output;
            output.positionRWS = TransformObjectToWorld(input.positionOS);
            output.positionCS = TransformWorldToHClip(output.positionRWS);
            return output;
        }

        float DeviceDepth(float3 positionRWS)
        {
            float4 positionCS = TransformWorldToHClip(positionRWS);
            return positionCS.z / positionCS.w;
        }
        ENDHLSL

        // 0: 印付け(手前にあるのが地面だけの画素に印を付ける)
        Pass
        {
            Name "MarkBuried"

            ColorMask 0
            ZWrite Off
            ZTest LEqual
            Cull Off

            Stencil
            {
                Ref 64
                WriteMask 64
                Comp Always
                Pass Replace
            }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            float Frag(Varyings input) : SV_Depth
            {
                float3 cameraRWS = GetCurrentViewPosition();
                float groundY = GetCameraRelativePositionWS(float3(0.0, _WeaponGroundHeight, 0.0)).y;

                // 足元の面より上の部分と、カメラが面より下にある時は対象外
                if (input.positionRWS.y >= groundY || cameraRWS.y <= groundY) discard;

                // カメラから武器の面への線が、足元の面と交わる点(そこから_WeaponGroundMarginだけ手前)
                float3 ray = input.positionRWS - cameraRWS;
                float t = (cameraRWS.y - groundY) / (cameraRWS.y - input.positionRWS.y);
                float3 groundRWS = cameraRWS + ray * t - normalize(ray) * _WeaponGroundMargin;

                // その点より奥に手前の物があれば(=手前の物は地面)、ZTestが通って印が付く
                return DeviceDepth(groundRWS);
            }
            ENDHLSL
        }

        // 1: 深度を一番奥に(印の付いた画素の深度を、いったん一番奥にする。印は残す)
        Pass
        {
            Name "ClearDepth"

            ColorMask 0
            ZWrite On
            ZTest Always
            Cull Off

            Stencil
            {
                Ref 64
                ReadMask 64
                Comp Equal
                Pass Keep
            }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            float Frag(Varyings input) : SV_Depth
            {
                return UNITY_RAW_FAR_CLIP_VALUE;
            }
            ENDHLSL
        }

        // 2: 深度書換(印の付いた画素に、武器の一番手前の面の深度(ほんの少し奥)を書く。両面のどちらが先に描かれても、手前の面が残る)
        Pass
        {
            Name "WriteDepth"

            ColorMask 0
            ZWrite On
            ZTest LEqual
            Cull Off

            Stencil
            {
                Ref 64
                ReadMask 64
                Comp Equal
                Pass Keep
            }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            float Frag(Varyings input) : SV_Depth
            {
                float3 cameraRWS = GetCurrentViewPosition();
                float3 ray = input.positionRWS - cameraRWS;
                return DeviceDepth(input.positionRWS + normalize(ray) * _WeaponDepthPush);
            }
            ENDHLSL
        }

        // 3: 印消し(ステンシルの印を消す。深度・色は書かない)
        Pass
        {
            Name "ClearMark"

            ColorMask 0
            ZWrite Off
            ZTest Always
            Cull Off

            Stencil
            {
                Ref 64
                ReadMask 64
                WriteMask 64
                Comp Equal
                Pass Zero
            }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            void Frag(Varyings input)
            {
            }
            ENDHLSL
        }
    }
}
