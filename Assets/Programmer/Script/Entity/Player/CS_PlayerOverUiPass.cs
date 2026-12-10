using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/*
 * プレイヤーをUIの上に出すための、HDRPのカスタムパス(CS_PlayerOverUiが作って使う)
 * 後処理の前に「エフェクトが画面のどこを覆っているか」の絵を描き、後処理の後にゲーム画面の写しと体の「切り抜きの型」を描く
 *
 * 制作者：　中出峻輔
 */

// ========================================
/*
 * メモ
 * ・同じクラスを2つの場所に差し込む(CustomPassVolumeはCS_PlayerOverUiが実行時に作る)
 *   EffectCoverage(BeforePostProcess。後処理の前): エフェクトの覆っている範囲を描く
 *     エフェクトのRendererを、それぞれのマテリアルのまま(CommandBuffer.DrawRenderer)、透明な黒で消したテクスチャへ描き、effectTargetへ写す
 *     ・ゲーム画面と同じ解像度・同じ奥行きで描く(動的解像度で小さく描いている時も、体や壁の後ろのエフェクトが正しく隠れる)
 *       写す時に画面の解像度へ広げる(HDUtils.BlitCameraTexture)
 *     ・この絵は「覆っている範囲(濃さ)」を決めるのにだけ使う(色はゲーム画面の写しを使う)。エフェクトはゲーム画面にも普段どおり描かれる
 *   ScreenCopy(AfterPostProcess。後処理の後): ゲーム画面(cameraColorBuffer)をcolorTargetへ写し、maskTargetを黒で消して体のRendererを型のマテリアル(白一色)で描く
 *     ・後処理まで終わった画面なので、露出・トーンマップ・ブルームがかかった、いつもの見た目のまま
 * ・テクスチャ・マテリアル・描くRendererは、CS_PlayerOverUiが用意して渡す。エフェクトを描く途中のテクスチャ(ゲーム画面と同じ大きさ)だけ、このクラスで作る
 * ・最後に実行したフレーム(lastExecutedFrame)を残す。HDRPがカスタムパスを実行しない時(エディタでPrefabを単独で開いている間など)は、
 *   CS_PlayerOverUiが古い絵を貼らないようにする
 */
// ========================================

[System.Serializable]
public class CS_PlayerOverUiPass : CustomPass
{
    public enum Stage
    {
        EffectCoverage,   // 後処理の前: エフェクトの覆っている範囲
        ScreenCopy,       // 後処理の後: ゲーム画面の写しと体の型
    }

    // エフェクトのマテリアルで描くパス(HDRPの透明なマテリアルが使う名前の順に探す)
    private static readonly string[] EffectPassNames = { "ForwardOnly", "Forward", "SRPDefaultUnlit" };

    private readonly List<Renderer> _bodyRenderers = new List<Renderer>();
    private readonly List<Renderer> _effectRenderers = new List<Renderer>();
    private RTHandle _effectBuffer;   // エフェクトを描く途中のテクスチャ(ゲーム画面と同じ大きさ)

    public Stage stage { get; set; }
    public bool isActive { get; set; }              // 描くか(使っていない間は何もしない)
    public Camera renderCamera { get; set; }        // 描く対象のカメラ(これ以外のカメラの描画では何もしない)
    public RTHandle colorTarget { get; set; }       // ゲーム画面の写しを入れるテクスチャ(ScreenCopy)
    public RTHandle maskTarget { get; set; }        // 体の切り抜きの型を入れるテクスチャ(ScreenCopy)
    public RTHandle effectTarget { get; set; }      // エフェクトの絵を入れるテクスチャ(EffectCoverage。nullならエフェクトは描かない)
    public Material maskMaterial { get; set; }      // 型を描くマテリアル(白一色)
    public List<Renderer> bodyRenderers => _bodyRenderers;       // 型に描くRenderer(ScreenCopy)
    public List<Renderer> effectRenderers => _effectRenderers;   // 覆っている範囲を描くRenderer(EffectCoverage)
    public int lastExecutedFrame { get; private set; } = -1;     // 最後に描いたフレーム(Time.frameCount)

    protected override void Setup(ScriptableRenderContext renderContext, CommandBuffer cmd)
    {
        if (stage != Stage.EffectCoverage) return;
        _effectBuffer = RTHandles.Alloc(Vector2.one, TextureXR.slices, dimension: TextureXR.dimension, colorFormat: GraphicsFormat.R16G16B16A16_SFloat, useDynamicScale: true, name: "PlayerOverUiEffectBuffer");
    }

    protected override void Cleanup()
    {
        if (_effectBuffer != null) RTHandles.Release(_effectBuffer);
        _effectBuffer = null;
    }

    protected override void Execute(CustomPassContext ctx)
    {
        if (!isActive) return;
        if (renderCamera != null && ctx.hdCamera.camera != renderCamera) return;

        if (stage == Stage.EffectCoverage) DrawEffectCoverage(ctx);
        else DrawScreenCopy(ctx);
    }

    // 後処理の前: エフェクトだけを透明な黒の上に、それぞれのマテリアルのまま描く(奥行きはカメラの物)
    private void DrawEffectCoverage(CustomPassContext ctx)
    {
        if (effectTarget == null || _effectBuffer == null) return;

        CommandBuffer cmd = ctx.cmd;
        CoreUtils.SetRenderTarget(cmd, _effectBuffer, ctx.cameraDepthBuffer, ClearFlag.Color, Color.clear);
        foreach (Renderer target in _effectRenderers)
        {
            if (!IsDrawable(target)) continue;

            Material[] materials = target.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                Material material = materials[i];
                if (material == null) continue;

                int pass = FindEffectPass(material);
                if (pass >= 0) cmd.DrawRenderer(target, material, i, pass);
            }
        }
        HDUtils.BlitCameraTexture(cmd, _effectBuffer, effectTarget);

        CoreUtils.SetRenderTarget(cmd, ctx.cameraColorBuffer, ctx.cameraDepthBuffer);
        lastExecutedFrame = Time.frameCount;
    }

    // 後処理の後: ゲーム画面の写しと、体の切り抜きの型
    private void DrawScreenCopy(CustomPassContext ctx)
    {
        if (colorTarget == null || maskTarget == null || maskMaterial == null) return;

        CommandBuffer cmd = ctx.cmd;
        HDUtils.BlitCameraTexture(cmd, ctx.cameraColorBuffer, colorTarget);

        CoreUtils.SetRenderTarget(cmd, maskTarget, ClearFlag.Color, Color.black);
        foreach (Renderer target in _bodyRenderers)
        {
            if (!IsDrawable(target)) continue;

            int subMeshCount = GetSubMeshCount(target);
            for (int i = 0; i < subMeshCount; i++) cmd.DrawRenderer(target, maskMaterial, i, 0);
        }

        CoreUtils.SetRenderTarget(cmd, ctx.cameraColorBuffer);
        lastExecutedFrame = Time.frameCount;
    }

    private static bool IsDrawable(Renderer target)
    {
        return target != null && target.enabled && target.gameObject.activeInHierarchy && !target.forceRenderingOff;
    }

    private static int FindEffectPass(Material material)
    {
        foreach (string passName in EffectPassNames)
        {
            int pass = material.FindPass(passName);
            if (pass >= 0) return pass;
        }
        return -1;
    }

    private static int GetSubMeshCount(Renderer target)
    {
        if (target is SkinnedMeshRenderer skinned) return skinned.sharedMesh != null ? skinned.sharedMesh.subMeshCount : 0;
        if (target.TryGetComponent(out MeshFilter filter)) return filter.sharedMesh != null ? filter.sharedMesh.subMeshCount : 0;
        return 1;
    }
}
