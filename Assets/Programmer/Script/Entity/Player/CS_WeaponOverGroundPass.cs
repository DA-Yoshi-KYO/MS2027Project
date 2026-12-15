using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/*
 * プレイヤーの武器(鎌)が地面にめり込んだ部分を、地面より手前に描き直すカスタムパス
 * CS_PlayerWeaponOverGroundが渡した「武器のRenderer + 足元の高さ」を、深度を書き換えてから元のマテリアルで描き直す
 *
 * 制作者：　秋野翔太
 */

// ========================================
/*
 * メモ
 * ・不透明の物と空を描き終わった後(AfterOpaqueAndSky)に描く(地面も武器も描き終わっている)
 * ・手順(シェーダーはSH_WeaponOverGround)
 *   1. 武器の面のうち、足元の高さより下にあって、手前にあるのが地面だけの画素に、ステンシルの印を付ける
 *   2. 印の付いた画素の深度を、武器の一番手前の面の深度にする(印は消す)
 *   3. 武器を元のマテリアルで描き直す。元のマテリアルは深度が「同じ」所にしか描かない設定(深度の先描きの結果に合わせるため)なので、
 *      深度の比べ方だけを「同じか手前」にしたコピーを使う(コピーは元のマテリアルごとに1つ作って使い回す)
 *   → 地面にめり込んだ部分だけが、地面の手前に描かれる。壁・敵・他のキャラなどに隠れている部分は、今まで通り隠れたまま
 * ・元のマテリアルとRendererには触らない(描き直しは、このパスの中でだけ)
 * ・ゲーム画面とシーンビューにだけ描く(リフレクションプローブ・プレビューのカメラには描かない)
 */
// ========================================

[Serializable]
public class CS_WeaponOverGroundPass : CustomPass
{
    // 描き直す武器1つ分
    public struct Target
    {
        public Renderer renderer;
        public int subMeshIndex;      // 武器のマテリアルが付いているサブメッシュ
        public Material material;     // 元のマテリアル
        public float groundHeight;    // 足元の高さ(ワールドのY)
        public int order;             // 描き直す順(小さい順。アウトラインを先、本体を後にする)
    }

    // SH_WeaponOverGroundのパス番号(シェーダーに書いた順)
    private const int MarkBuriedPass = 0;
    private const int ClearDepthPass = 1;
    private const int WriteDepthPass = 2;
    private const int ClearMarkPass = 3;

    private const string DepthEqualProperty = "_ZTestDepthEqualForOpaque";   // HDRPのShader Graphの、不透明の描画での深度の比べ方

    private static readonly int GroundHeightId = Shader.PropertyToID("_WeaponGroundHeight");
    private static readonly int GroundMarginId = Shader.PropertyToID("_WeaponGroundMargin");
    private static readonly int DepthPushId = Shader.PropertyToID("_WeaponDepthPush");

    // 毎フレーム、CS_PlayerWeaponOverGroundが入れ替える(プレイヤーが何人いても1つにまとめる)
    public static readonly List<Target> targets = new List<Target>();

    // CS_PlayerWeaponOverGroundが入れる
    public static Shader shader;               // SH_WeaponOverGround
    public static float groundMargin = 0.1f;   // 地面とみなす厚み(m)
    public static float depthPush = 0.001f;    // 深度を書き換える時に、武器の面より奥へずらす距離(m)

    private Material _overGroundMaterial;
    private readonly Dictionary<Material, Material> _redrawMaterials = new Dictionary<Material, Material>();   // 元のマテリアル → 深度の比べ方を変えたコピー
    private readonly List<Target> _sorted = new List<Target>();

    protected override void Execute(CustomPassContext ctx)
    {
        if (targets.Count == 0 || shader == null) return;

        CameraType cameraType = ctx.hdCamera.camera.cameraType;
        if (cameraType != CameraType.Game && cameraType != CameraType.SceneView) return;

        if (_overGroundMaterial == null || _overGroundMaterial.shader != shader)
        {
            CoreUtils.Destroy(_overGroundMaterial);
            _overGroundMaterial = CoreUtils.CreateEngineMaterial(shader);
        }

        _sorted.Clear();
        foreach (Target target in targets)
        {
            if (IsDrawable(target)) _sorted.Add(target);
        }
        if (_sorted.Count == 0) return;
        _sorted.Sort((a, b) => a.order.CompareTo(b.order));

        CoreUtils.SetRenderTarget(ctx.cmd, ctx.cameraColorBuffer, ctx.cameraDepthBuffer);
        ctx.cmd.SetGlobalFloat(GroundMarginId, groundMargin);
        ctx.cmd.SetGlobalFloat(DepthPushId, depthPush);

        // 1〜2. 深度の書き換え(全部の武器の印付け → 全部の深度を奥に → 全部の深度書換 → 全部の印消し)
        DrawOverGround(ctx.cmd, MarkBuriedPass);
        DrawOverGround(ctx.cmd, ClearDepthPass);
        DrawOverGround(ctx.cmd, WriteDepthPass);
        DrawOverGround(ctx.cmd, ClearMarkPass);

        // 3. 元のマテリアル(深度の比べ方だけ変えたコピー)で描き直す
        foreach (Target target in _sorted)
        {
            Material redraw = GetRedrawMaterial(target.material);
            int pass = FindForwardPass(redraw);
            if (pass < 0) continue;
            ctx.cmd.DrawRenderer(target.renderer, redraw, target.subMeshIndex, pass);
        }
    }

    protected override void Cleanup()
    {
        CoreUtils.Destroy(_overGroundMaterial);
        _overGroundMaterial = null;
        foreach (Material material in _redrawMaterials.Values) CoreUtils.Destroy(material);
        _redrawMaterials.Clear();
    }

    private void DrawOverGround(CommandBuffer cmd, int pass)
    {
        foreach (Target target in _sorted)
        {
            cmd.SetGlobalFloat(GroundHeightId, target.groundHeight);
            cmd.DrawRenderer(target.renderer, _overGroundMaterial, target.subMeshIndex, pass);
        }
    }

    private Material GetRedrawMaterial(Material source)
    {
        if (_redrawMaterials.TryGetValue(source, out Material redraw) && redraw != null) return redraw;

        redraw = new Material(source) { name = source.name + " (OverGround)", hideFlags = HideFlags.HideAndDontSave };
        redraw.SetFloat(DepthEqualProperty, (float)CompareFunction.LessEqual);
        _redrawMaterials[source] = redraw;
        return redraw;
    }

    // 不透明の色を描くパス(HDRPのUnlitはForwardOnly、LitはForward)
    private static int FindForwardPass(Material material)
    {
        int pass = material.FindPass("ForwardOnly");
        if (pass < 0) pass = material.FindPass("Forward");
        return pass;
    }

    // プレイヤーが消えた・見た目が隠れている時は描かない
    private static bool IsDrawable(Target target)
    {
        return target.renderer != null && target.material != null && target.renderer.enabled && target.renderer.gameObject.activeInHierarchy;
    }
}
