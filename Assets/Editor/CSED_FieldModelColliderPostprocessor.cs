using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// フィールドの背景のFBXを読み込むときに、当たり判定(MeshCollider)を付ける。
/// エディタ上の配置ツールのレイキャストでも当たるようにするため、Play時ではなく読み込み時に付ける。
///
/// ・デザイナーのFBXやPrefab、importの設定は書き換えない。デザイナーがFBXを更新しても自動で付き直す
/// ・すでにコライダーがある部品には何もしない
/// </summary>
public class CSED_FieldModelColliderPostprocessor : AssetPostprocessor
{
    // 対象のFBXが置かれているフォルダ
    private const string targetFolder = "Assets/Designer/Mesh/Background/";

    // 全部の部品に当たり判定を付けるFBX(拡張子なしのファイル名)
    private static readonly HashSet<string> _wholeModelNames = new HashSet<string>
    {
        "BG_Area_02_Bld",  // 区画2の背景の建物
        "BG_Area_03_Bld",  // 区画3の背景の建物
        "Area_01_Mesh",    // 区画1の屋根
    };

    // 一部の部品だけに当たり判定を付けるFBXと、その部品の名前
    private static readonly Dictionary<string, HashSet<string>> _partNames = new Dictionary<string, HashSet<string>>
    {
        { "BG_UniqueMesh", new HashSet<string> { "station_roof" } },  // 駅の屋根
    };

    private void OnPostprocessModel(GameObject model)
    {
        if (!assetPath.StartsWith(targetFolder)) return;

        string fileName = Path.GetFileNameWithoutExtension(assetPath);
        bool isWholeModel = _wholeModelNames.Contains(fileName);
        _partNames.TryGetValue(fileName, out HashSet<string> parts);
        if (!isWholeModel && parts == null) return;

        foreach (MeshFilter meshFilter in model.GetComponentsInChildren<MeshFilter>(true))
        {
            if (!isWholeModel && !parts.Contains(meshFilter.name)) continue;
            AddMeshCollider(meshFilter);
        }
    }

    /// <summary>
    /// コライダーが無ければ、見た目と同じ形の MeshCollider を付ける。
    /// </summary>
    private static void AddMeshCollider(MeshFilter meshFilter)
    {
        if (meshFilter.sharedMesh == null) return;
        if (meshFilter.GetComponent<Collider>() != null) return;

        MeshCollider meshCollider = meshFilter.gameObject.AddComponent<MeshCollider>();
        meshCollider.sharedMesh = meshFilter.sharedMesh;
    }
}
