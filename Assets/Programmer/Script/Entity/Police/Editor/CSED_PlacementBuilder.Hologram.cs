/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-16 | 初回作成
 * ================================================ */

using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public static partial class CSED_PlacementBuilder
{
    public const string hologramPrefabPath = "Assets/Programmer/Prefab/Field/FieldElement/Hologram/SymbolHologramObject.prefab";
    private const float _hologramBoardSize = 5.0f;   // プレハブの板の一辺(m)
    private const float _hologramWallGap = 0.1f;     // 壁に置く時に、壁から離す距離(m)

    /// <summary>
    /// ホログラム広告を置く位置と向きを返すメソッド
    /// 壁(傾いた面)をクリックした時は壁に沿わせ、床・屋上の時は下端を指定の高さにして、カメラの方を向けて立てる
    /// </summary>
    public static void GetHologramPose(Vector3 point, Vector3 normal, Vector3 cameraPosition, out Vector3 position, out Quaternion rotation)
    {
        if (Mathf.Abs(normal.y) < 0.5f)
        {
            Vector3 outward = Vector3.ProjectOnPlane(normal, Vector3.up).normalized;
            position = point + outward * _hologramWallGap;
            rotation = Quaternion.LookRotation(outward, Vector3.up);
            return;
        }

        Vector3 toCamera = Vector3.ProjectOnPlane(cameraPosition - point, Vector3.up);
        position = point + Vector3.up * (CSED_PlacementState.hologramBottomHeight + CSED_PlacementState.hologramSize * 0.5f);
        rotation = toCamera.sqrMagnitude > 0.01f ? Quaternion.LookRotation(toCamera.normalized, Vector3.up) : Quaternion.identity;
    }

    public static GameObject PlaceHologram(Vector3 point, Vector3 normal, Vector3 cameraPosition)
    {
        List<int> numbers = CSED_PlacementState.GetHologramNumbers(GetHologramSymbolCount());
        if (numbers.Count == 0)
        {
            Debug.LogWarning("CSED_PlacementBuilder: ホログラム広告に使う画像が、1つも選ばれていません");
            return null;
        }

        GameObject prefab = LoadPrefab<GameObject>(hologramPrefabPath);
        if (prefab == null) return null;

        Transform group = GetGroup(CSED_PlacementState.GroupKind.Hologram);
        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, group);
        instance.name = NextName(group, "SymbolHologramObject");
        GetHologramPose(point, normal, cameraPosition, out Vector3 position, out Quaternion rotation);
        instance.transform.SetPositionAndRotation(position, rotation);
        instance.transform.localScale = Vector3.one * (CSED_PlacementState.hologramSize / _hologramBoardSize);
        PrefabUtility.RecordPrefabInstancePropertyModifications(instance);
        PrefabUtility.RecordPrefabInstancePropertyModifications(instance.transform);
        ApplyHologramValues(instance.GetComponent<CS_HologramSymbol>());
        Finish(instance, "ホログラム広告を置く");
        return instance;
    }

    /// <summary>
    /// 設定の画像と表示モードを、広告へ入れるメソッド。固定の時は、選んだ画像から1つをランダムに決める
    /// </summary>
    public static void ApplyHologramValues(CS_HologramSymbol hologram)
    {
        List<int> numbers = CSED_PlacementState.GetHologramNumbers(hologram.symbolCount);
        if (numbers.Count == 0) return;

        SerializedObject serialized = new SerializedObject(hologram);
        SerializedProperty selected = serialized.FindProperty("_selectedNumbers");
        selected.arraySize = numbers.Count;
        for (int i = 0; i < numbers.Count; i++) selected.GetArrayElementAtIndex(i).intValue = numbers[i];

        serialized.FindProperty("_displayMode").enumValueIndex = (int)CSED_PlacementState.hologramMode;
        serialized.FindProperty("_symbolNumber").intValue = numbers[Random.Range(0, numbers.Count)];
        serialized.FindProperty("_order").enumValueIndex = (int)CSED_PlacementState.hologramOrder;
        serialized.FindProperty("_switchInterval").floatValue = CSED_PlacementState.hologramInterval;
        serialized.FindProperty("_transition").enumValueIndex = (int)CSED_PlacementState.hologramTransition;
        serialized.FindProperty("_transitionTime").floatValue = CSED_PlacementState.hologramTransitionTime;
        serialized.ApplyModifiedProperties();
    }

    private static int GetHologramSymbolCount()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(hologramPrefabPath);
        return prefab != null ? prefab.GetComponent<CS_HologramSymbol>().symbolCount : 0;
    }
}
