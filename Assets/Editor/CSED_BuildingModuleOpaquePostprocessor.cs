using System.IO;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// ビルの部品のFBXを読み込むときに、FBXに入っているマテリアルを不透明(Opaque)にする。
///
/// ・HDRPのFBX取り込み(Arnold Standard Surface 用)は、FBXに「opacity」が無いと不透明度0とみなし、
///   マテリアルを Transparent にしてしまう(ビルの部品のFBXにはこれが無い)
/// ・Transparent は並べ替えのため1個ずつ描かれ、GPU Resident Drawer でもまとまらない。
///   編集中は部品が結合されないので、シーンビューが極端に重くなる
/// ・デザイナーのFBXやimportの設定は書き換えない。デザイナーがFBXを更新しても自動で直る
/// </summary>
public class CSED_BuildingModuleOpaquePostprocessor : AssetPostprocessor
{
    // 対象のFBXが置かれているフォルダと、ファイル名の頭
    private const string targetFolder = "Assets/Designer/Mesh/Module/";
    private const string targetPrefix = "Bld_";

    // HDRPの値(SurfaceType.Opaque、BlendingMode.Alpha)
    private const float surfaceTypeOpaque = 0f;
    private const float blendModeAlpha = 0f;

    // 処理を変えたら上げる(対象のFBXが読み込み直される)
    public override uint GetVersion() => 2;

    // HDRPのマテリアル取り込み(-980〜-960)より後に動かす
    public override int GetPostprocessOrder() => 0;

    // FBXのマテリアルは OnPostprocessMaterial が呼ばれないので、マテリアル作成時の処理で直す
    private void OnPreprocessMaterialDescription(MaterialDescription description, Material material, AnimationClip[] clips)
    {
        if (!assetPath.StartsWith(targetFolder)) return;
        if (!Path.GetFileName(assetPath).StartsWith(targetPrefix)) return;
        if (!material.HasProperty("_SurfaceType")) return;

        MakeOpaque(material);
    }

    /// <summary>
    /// HDRPのFBX取り込みが半透明用に変えた値を、不透明の値に戻す。
    /// </summary>
    private static void MakeOpaque(Material material)
    {
        material.SetFloat("_SurfaceType", surfaceTypeOpaque);
        material.SetFloat("_BlendMode", blendModeAlpha);
        material.SetFloat("_AlphaCutoffEnable", 0f);
        material.SetFloat("_UseShadowThreshold", 0f);
        material.SetFloat("_OPACITY", 1f);      // Arnold のマテリアルの不透明度
        material.SetInt("_SrcBlend", 1);        // One
        material.SetInt("_DstBlend", 0);        // Zero
        material.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        material.DisableKeyword("_ENABLE_FOG_ON_TRANSPARENT");
        material.renderQueue = -1;  // シェーダーの既定(不透明)に任せる

        // 不透明度0として入れられた色のアルファを戻す
        if (material.HasProperty("_BaseColor"))
        {
            Color baseColor = material.GetColor("_BaseColor");
            baseColor.a = 1f;
            material.SetColor("_BaseColor", baseColor);
        }

        // キーワードや描画パスを、上の値に合わせて作り直す
        HDMaterial.ValidateMaterial(material);
    }
}
