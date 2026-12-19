#ifndef PS_DITHER_FADE_INCLUDED
#define PS_DITHER_FADE_INCLUDED

// SHG_DitherLit(MT_DitherLit)の透過処理を、ほかのシェーダーに組み込むためのもの
// ・_DitherFade(1 = 不透明、0 = 全部抜ける)で、画素を網目(アルファディザ)に抜く
// ・値は CS_PlayerCameraOcclusion が渡す。1の時は何も抜かない
// ・SHG_DitherLit と同じで、影は抜かない。レイトレーシングでも抜かない

// SHG_DitherLit の Dither ノードと同じ網目
float GetDitherThreshold(float2 pixel)
{
    const float thresholds[16] =
    {
        1.0 / 17.0, 9.0 / 17.0, 3.0 / 17.0, 11.0 / 17.0,
        13.0 / 17.0, 5.0 / 17.0, 15.0 / 17.0, 7.0 / 17.0,
        4.0 / 17.0, 12.0 / 17.0, 2.0 / 17.0, 10.0 / 17.0,
        16.0 / 17.0, 8.0 / 17.0, 14.0 / 17.0, 6.0 / 17.0
    };
    uint2 index = uint2(pixel) % 4;
    return thresholds[index.x * 4 + index.y];
}

void ClipDitherFade(float fade, float2 pixel)
{
#if !defined(SHADERGRAPH_PREVIEW) && !defined(SHADER_STAGE_RAY_TRACING) && defined(SHADER_STAGE_FRAGMENT) && (SHADERPASS != SHADERPASS_SHADOWS) && (SHADERPASS != SHADERPASS_LIGHT_TRANSPORT)
    if (fade < 1.0) clip(fade - GetDitherThreshold(pixel));
#endif
}

// シェーダーグラフの Custom Function 用。Alpha はそのまま返す
void DitherFade_float(float Alpha, float3 PositionAWS, float Fade, out float Out)
{
    Out = Alpha;
#if !defined(SHADERGRAPH_PREVIEW) && !defined(SHADER_STAGE_RAY_TRACING)
    ClipDitherFade(Fade, ComputeNormalizedDeviceCoordinates(GetCameraRelativePositionWS(PositionAWS), UNITY_MATRIX_VP) * _ScreenSize.xy);
#endif
}

void DitherFade_half(half Alpha, half3 PositionAWS, half Fade, out half Out)
{
    float result;
    DitherFade_float(Alpha, PositionAWS, Fade, result);
    Out = result;
}

#endif
