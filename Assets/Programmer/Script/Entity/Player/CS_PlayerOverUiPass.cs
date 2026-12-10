using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/*
 * プレイヤーをUIの上に出すための、HDRPのカスタムパス(CS_PlayerOverUiが作って使う)
 * カメラの描画の最後(後処理の後)に、ゲーム画面の写し・プレイヤーの「切り抜きの型」・エフェクトだけの絵を、それぞれテクスチャへ描く
 *
 * 制作者：　中出峻輔
 */

// ========================================
/*
 * メモ
 * ・差し込む場所はAfterPostProcess(後処理まで終わったゲーム画面)。CustomPassVolumeはCS_PlayerOverUiが実行時に作る
 * ・やること(isActiveの間、renderCameraの描画の時だけ)
 *   1. ゲーム画面(cameraColorBuffer)を、colorTargetへ写す(HDUtils.BlitCameraTexture。解像度を下げて描いている時も、全体を写す)
 *   2. maskTargetを黒で消し、renderersを型のマテリアル(白一色)で描く(CommandBuffer.DrawRenderer。カメラの行列はHDRPが入れたまま)
 *   3. effectLayerの物(エフェクト)を、透明な黒で消したテクスチャへ、それぞれのマテリアルのまま描き、effectTargetへ写す
 *      ・奥行きはカメラの物を使う(体や壁の後ろにあるエフェクトは隠れる)
 *      ・エフェクトは乗算済みアルファ・加算で描かれるので、透明な黒の上に描くと「色と透け具合」がそのまま残る
 *      ・effectLayerはカメラに映さない層(CS_PlayerOverUiがカメラから外す)。このパスの絞り込み(カリング)にだけ足して描く
 *      ・後処理の後なので、ブルーム・トーンマップはかからない(明るさ(露出)はエフェクトのシェーダーが入れている)
 * ・テクスチャ・マテリアル・描くRendererは、CS_PlayerOverUiが用意して渡す。エフェクトを描く途中のテクスチャ(カメラの奥行きと同じ大きさ)だけ、このクラスで作る
 */
// ========================================

[System.Serializable]
public class CS_PlayerOverUiPass : CustomPass
{
    private readonly List<Renderer> _renderers = new List<Renderer>();
    private RTHandle _effectBuffer;   // エフェクトを描く途中のテクスチャ(カメラの奥行きと同じ大きさ)

    public bool isActive { get; set; }              // 描くか(使っていない間は何もしない)
    public Camera renderCamera { get; set; }        // 描く対象のカメラ(これ以外のカメラの描画では何もしない)
    public RTHandle colorTarget { get; set; }       // ゲーム画面の写しを入れるテクスチャ
    public RTHandle maskTarget { get; set; }        // 切り抜きの型を入れるテクスチャ
    public RTHandle effectTarget { get; set; }      // エフェクトだけの絵を入れるテクスチャ(nullならエフェクトは描かない)
    public int effectLayer { get; set; } = -1;      // エフェクトを置く層(-1ならエフェクトは描かない)
    public Material maskMaterial { get; set; }      // 型を描くマテリアル(白一色)
    public List<Renderer> renderers => _renderers;  // 型に描くRenderer

    private bool drawsEffects => effectTarget != null && effectLayer >= 0 && effectLayer < 32;

    protected override void Setup(ScriptableRenderContext renderContext, CommandBuffer cmd)
    {
        _effectBuffer = RTHandles.Alloc(Vector2.one, TextureXR.slices, dimension: TextureXR.dimension, colorFormat: GraphicsFormat.R16G16B16A16_SFloat, useDynamicScale: true, name: "PlayerOverUiEffectBuffer");
    }

    protected override void Cleanup()
    {
        if (_effectBuffer != null) RTHandles.Release(_effectBuffer);
        _effectBuffer = null;
    }

    // エフェクトの層を、このパスの絞り込みにだけ足す(カメラからは外してあるので、ほかの描画には出ない)
    protected override void AggregateCullingParameters(ref ScriptableCullingParameters cullingParameters, HDCamera hdCamera)
    {
        if (!isActive || !drawsEffects) return;
        if (renderCamera != null && hdCamera.camera != renderCamera) return;

        cullingParameters.cullingMask |= 1u << effectLayer;
    }

    protected override void Execute(CustomPassContext ctx)
    {
        if (!isActive || colorTarget == null || maskTarget == null || maskMaterial == null) return;
        if (renderCamera != null && ctx.hdCamera.camera != renderCamera) return;

        CommandBuffer cmd = ctx.cmd;

        // 1. ゲーム画面の写し
        HDUtils.BlitCameraTexture(cmd, ctx.cameraColorBuffer, colorTarget);

        // 2. 切り抜きの型
        CoreUtils.SetRenderTarget(cmd, maskTarget, ClearFlag.Color, Color.black);
        foreach (Renderer target in renderers)
        {
            if (target == null || !target.enabled || !target.gameObject.activeInHierarchy || target.forceRenderingOff) continue;

            int subMeshCount = GetSubMeshCount(target);
            for (int i = 0; i < subMeshCount; i++) cmd.DrawRenderer(target, maskMaterial, i, 0);
        }

        // 3. エフェクトだけの絵(透明な黒の上に、それぞれのマテリアルのまま。奥行きはカメラの物)
        if (drawsEffects && _effectBuffer != null)
        {
            CoreUtils.SetRenderTarget(cmd, _effectBuffer, ctx.cameraDepthBuffer, ClearFlag.Color, Color.clear);
            CustomPassUtils.DrawRenderers(ctx, 1 << effectLayer, RenderQueueType.All, sorting: SortingCriteria.CommonTransparent);
            HDUtils.BlitCameraTexture(cmd, _effectBuffer, effectTarget);
        }

        // カメラの描画先を元に戻す(この後もHDRPが描くため)
        CoreUtils.SetRenderTarget(cmd, ctx.cameraColorBuffer);
    }

    private static int GetSubMeshCount(Renderer target)
    {
        if (target is SkinnedMeshRenderer skinned) return skinned.sharedMesh != null ? skinned.sharedMesh.subMeshCount : 0;
        if (target.TryGetComponent(out MeshFilter filter)) return filter.sharedMesh != null ? filter.sharedMesh.subMeshCount : 0;
        return 1;
    }
}
