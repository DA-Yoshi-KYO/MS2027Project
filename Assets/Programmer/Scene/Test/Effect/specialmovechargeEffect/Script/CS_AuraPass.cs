using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/*
 * キャラクターのシルエットのまわりにオーラを描くカスタムパス
 * CS_Aura が登録したキャラクターごとに、形をマスクに描いて、その外側に光を重ねる(SH_Aura)
 *
 * 制作者：吉本竜
 */

// ========================================
/*
 * メモ
 * ・元のモデルの描画には触らない。画面に光を足すだけ
 * ・キャラクター1人ごとに
 *     1) マスクの画像を消して、そのキャラクターの Renderer を全サブメッシュ分、SH_Aura のパス0で描く
 *        (カメラの深度を使うので、手前の物に隠れている所はマスクに入らない)
 *     2) SH_Aura のパス1で画面全体を1回描き、マスクの外側に光を足す
 *   キャラクターごとにマテリアル(色や幅)を変えられる
 * ・CustomPassVolume(全体適用・BeforePostProcess)は CS_Aura が作る。シーン・プレハブには置かない
 * ・ゲーム画面とシーンビューにだけ描く
 */
// ========================================

[Serializable]
public class CS_AuraPass : CustomPass
{
    // SH_Aura のパス番号(シェーダーに書いた順)
    private const int MaskPass = 0;
    private const int CompositePass = 1;

    private static readonly int MaskTextureId = Shader.PropertyToID("_AuraMaskTexture");
    private static readonly int BoundsCenterId = Shader.PropertyToID("_AuraBoundsCenter");
    private static readonly int BoundsExtentsId = Shader.PropertyToID("_AuraBoundsExtents");
    private static readonly int DistanceScaleId = Shader.PropertyToID("_AuraDistanceScale");
    private static readonly int FadeId = Shader.PropertyToID("_AuraFade");

    // 描くキャラクター(CS_Aura が有効な間だけ入る)
    public static readonly List<CS_Aura> auras = new List<CS_Aura>();

    private static readonly List<Material> _materialBuffer = new List<Material>();   // サブメッシュ数を数える用

    private RTHandle _mask;

    protected override void Setup(ScriptableRenderContext renderContext, CommandBuffer cmd)
    {
        _mask = RTHandles.Alloc(Vector2.one, colorFormat: GraphicsFormat.R8_UNorm, useDynamicScale: true, name: "AuraMask");
    }

    protected override void Execute(CustomPassContext ctx)
    {
        if (auras.Count == 0) return;

        Camera camera = ctx.hdCamera.camera;
        if (camera.cameraType != CameraType.Game && camera.cameraType != CameraType.SceneView) return;

        foreach (CS_Aura aura in auras)
        {
            if (aura == null || !aura.isActiveAndEnabled || aura.material == null || aura.fade <= 0f) continue;   // 停止中は描かない
            if (!aura.TryGetBounds(out Bounds bounds)) continue;
            float distance = Vector3.Distance(camera.transform.position, bounds.center);

            // 1) 形をマスクに描く
            CoreUtils.SetRenderTarget(ctx.cmd, _mask, ctx.cameraDepthBuffer, ClearFlag.Color, Color.clear);
            foreach (Renderer renderer in aura.renderers)
            {
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                renderer.GetSharedMaterials(_materialBuffer);
                for (int i = 0; i < _materialBuffer.Count; i++)
                    ctx.cmd.DrawRenderer(renderer, aura.material, i, MaskPass);
            }

            // 2) 画面に、形の外側へ光を足す
            CoreUtils.SetRenderTarget(ctx.cmd, ctx.cameraColorBuffer);
            ctx.cmd.SetGlobalTexture(MaskTextureId, _mask);
            ctx.cmd.SetGlobalVector(BoundsCenterId, bounds.center);
            ctx.cmd.SetGlobalVector(BoundsExtentsId, bounds.extents);
            ctx.cmd.SetGlobalFloat(DistanceScaleId, aura.referenceDistance / Mathf.Max(distance, 0.01f));
            ctx.cmd.SetGlobalFloat(FadeId, aura.fade);
            ctx.cmd.DrawProcedural(Matrix4x4.identity, aura.material, CompositePass, MeshTopology.Triangles, 3, 1);
        }
    }

    protected override void Cleanup()
    {
        if (_mask != null) _mask.Release();
        _mask = null;
    }
}
