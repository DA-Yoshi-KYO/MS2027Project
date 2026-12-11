#if UNITY_EDITOR
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Play開始時とビルド時に、編集中は非アクティブで保存している建物の部品(CS_BuildingPartsRoot)をオンにする。
///
/// ・シーンやPrefabのファイルは書き換えない(読み込んだシーンにだけ適用される)
/// ・建物の結合(CSED_BuildingMeshCombiner、0)より先に動く。結合はアクティブな部品だけを対象にするため
/// </summary>
public class CSED_BuildingPartsActivator : IProcessSceneWithReport
{
    public int callbackOrder => -10;

    public void OnProcessScene(Scene scene, BuildReport report)
    {
        // 編集用の街(CSED_CityPreview)が残っていたら消す(部品と二重に描かないため)
        CSED_CityPreview.RemovePreviews(scene);

        int count = 0;
        foreach (GameObject rootObject in scene.GetRootGameObjects())
        {
            foreach (CS_BuildingPartsRoot partsRoot in rootObject.GetComponentsInChildren<CS_BuildingPartsRoot>(true))
            {
                partsRoot.gameObject.SetActive(true);
                count++;
            }
        }
        if (count > 0) Debug.Log($"[BuildingPartsActivator] {scene.name}: 建物の部品 {count} か所をオンにしました。");
    }
}
#endif
