// 集中線の元の画面を読む部分(SHG_SpeedLines.shadergraphのCustom Functionから使う)
// 元の画面の色を、画面上の位置(UV。0〜1)から読んで返す
//
// 制作者：　吉田京志郎
//
// メモ
// ・以前はHD Sample BufferノードのPost Process Inputで読んでいたが、DLSS(動的解像度)が効いている時に
//   ノードが「低い内部解像度の大きさ」で画素の位置を計算するため、画面の左下の一部だけを読んで拡大した絵になっていた
//   (ダッシュ中にキャラが右上にずれて見えた原因)
// ・SHG_EdgeBlur.hlslと同じく、HDRPの解像度の補正(ClampAndScaleUVForBilinearPostProcessTexture)を通して読む
// ・元の画面はHDRPがカスタムポストプロセスの直前に_CustomPostProcessInputへ渡している
// ・Shader Graphのプレビューでは_CustomPostProcessInputがないので、灰色を返す
#ifndef SHG_SPEED_LINES_SOURCE_INCLUDED
#define SHG_SPEED_LINES_SOURCE_INCLUDED

#ifndef SHADERGRAPH_PREVIEW
TEXTURE2D_X(_CustomPostProcessInput);
#endif

void SpeedLinesSource_float(float4 UV, out float4 Color)
{
#ifdef SHADERGRAPH_PREVIEW
    Color = float4(0.5, 0.5, 0.5, 1.0);
#else
    Color = SAMPLE_TEXTURE2D_X_LOD(_CustomPostProcessInput, s_linear_clamp_sampler, ClampAndScaleUVForBilinearPostProcessTexture(UV.xy), 0);
#endif
}

#endif
