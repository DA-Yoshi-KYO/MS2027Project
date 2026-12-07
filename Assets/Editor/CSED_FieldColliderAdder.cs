#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Play開始時とビルド時に、当たり判定が無い背景のメッシュへ MeshCollider を付ける。
/// デザイナーの FBX(Assets/Designer)が更新されると、Prefab に付けた当たり判定が外れてしまうため。
///
/// ・シーンやPrefabのファイルは書き換えない(読み込んだシーンにだけ適用される)
/// ・対象は名前で決める(下の _targetNames)。そのオブジェクトと子のうち、コライダーが無いメッシュに付ける
/// ・すでにコライダーがあるメッシュには何もしない
/// </summary>
public class CSED_FieldColliderAdder : IProcessSceneWithReport
{
    // 当たり判定を付けるオブジェクトの名前
    private static readonly HashSet<string> _targetNames = new HashSet<string>
    {
        "BG_Area_02_Bld",  // 区画2の背景の建物
        "BG_Area_03_Bld",  // 区画3の背景の建物
        "Area_01_Mesh",    // 区画1の屋根
        "station_roof",    // 駅の屋根(BG_UniqueMesh の子)
    };

    public int callbackOrder => 0;

    public void OnProcessScene(Scene scene, BuildReport report)
    {
        int addedCount = 0;

        foreach (GameObject rootObject in scene.GetRootGameObjects())
        {
            // Awake前に呼ばれるので、非アクティブも含めて探す
            foreach (Transform target in rootObject.GetComponentsInChildren<Transform>(true))
            {
                if (!_targetNames.Contains(target.name)) continue;
                addedCount += AddColliders(target);
            }
        }

        if (addedCount > 0)
        {
            Debug.Log($"[FieldColliderAdder] {scene.name}: 背景のメッシュ {addedCount} 個に当たり判定を付けました。");
        }
    }

    /// <summary>
    /// target とその子のうち、コライダーが無いメッシュに MeshCollider を付けて、付けた数を返す。
    /// </summary>
    private static int AddColliders(Transform target)
    {
        int count = 0;
        foreach (MeshFilter meshFilter in target.GetComponentsInChildren<MeshFilter>(true))
        {
            if (meshFilter.sharedMesh == null) continue;
            if (meshFilter.GetComponent<Collider>() != null) continue;

            MeshCollider meshCollider = meshFilter.gameObject.AddComponent<MeshCollider>();
            meshCollider.sharedMesh = meshFilter.sharedMesh;
            count++;
        }
        return count;
    }
}
#endif
