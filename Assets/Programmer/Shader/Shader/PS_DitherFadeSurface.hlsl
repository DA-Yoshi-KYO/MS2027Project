#ifndef PS_DITHER_FADE_SURFACE_INCLUDED
#define PS_DITHER_FADE_SURFACE_INCLUDED

// HDRP標準の Lit / Unlit の複製(SH_BuildingLit・SH_BuildingUnlit)に、透過処理を組み込む
// LitData.hlsl / UnlitData.hlsl の直後に読み込む。標準の計算の前に抜くだけで、色などの計算は変えない
#ifndef SHADER_STAGE_RAY_TRACING
#include "Assets/Programmer/Shader/Shader/PS_DitherFade.hlsl"

void GetSurfaceAndBuiltinDataDitherFade(FragInputs input, float3 V, inout PositionInputs posInput, out SurfaceData surfaceData, out BuiltinData builtinData)
{
    ClipDitherFade(_DitherFade, input.positionSS.xy);
    GetSurfaceAndBuiltinData(input, V, posInput, surfaceData, builtinData);
}
#define GetSurfaceAndBuiltinData GetSurfaceAndBuiltinDataDitherFade
#endif

#endif
