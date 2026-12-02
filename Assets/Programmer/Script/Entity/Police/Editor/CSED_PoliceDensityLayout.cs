/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-11-28 | 初回作成
 * ================================================ */

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// ソロの警察の配置に濃淡を付けるツール(Tools/警察の配置の濃淡)
/// ・各区域の大通り(生活は1本、エネルギー・インフラは十字の2本)だけに警察を集め、ほかの道は空ける
/// ・大通りを地上を通らずに渡れる所は、腕(交差点で分けた枝)ごとに1か所(200mを超える腕は2か所)にする
///   多すぎる所のSAポイントは無効にし、無い腕には、SAの対(往復)かグラップル(両方向の2つ)を足す
/// ・今までの配置は消さない。新しい物は「Police_濃淡」「Crossing_濃淡」に作り、メニューで、今までの配置と切り替えられる
/// ・置く位置・無効にする物は、PoliceDensityPlan.json(NavMeshと視線を調べて作った内容)から読む
/// 反映先は Field.prefab(その中の Field_Solo1)
/// </summary>
public static class CSED_PoliceDensityLayout
{
    private const string _fieldPrefabPath = "Assets/Programmer/Prefab/Field/Field.prefab";
    private const string _planPath = "Assets/Programmer/Script/Entity/Police/Editor/PoliceDensityPlan.json";
    private const string _squadPrefabPath = "Assets/Programmer/Prefab/Field/FieldElement/Police/PoliceSquad.prefab";
    private const string _headMaterialPath = "Assets/Programmer/Material/MT_SAPoint.mat";
    private const string _poleMaterialPath = "Assets/Programmer/PlaceholderAsset/Field/Material/Road.mat";

    private const string _soloName = "Field_Solo1";
    private const string _oldPoliceGroup = "Police";
    private const string _densePoliceGroup = "Police_濃淡";
    private const string _crossingGroup = "Crossing_濃淡";

    // 1グループの人数(2人が、細長い巡回ルートの両端から、離れて回る)
    private const int _membersPerSquad = 2;

    // SAの対の足場の高さと、頭の箱の大きさ(m。配置ツールと同じ)
    private const float _poleHeight = 8.0f;
    private const float _headSize = 2.0f;
    private const float _poleWidth = 0.5f;

    // SAの対の「SAできる範囲」は、向こうの足場の足元より、この距離(m)だけ外まで届くようにする
    private const float _pairReachMargin = 3.0f;

    [Serializable] private class Point { public float[] v; }
    [Serializable] private class Squad { public string area; public Point[] points; }
    [Serializable] private class SaPair { public float[] a; public float[] b; }
    [Serializable] private class Grapple { public float[] from; public float[] target; }
    [Serializable] private class Disable { public string path; public float[] position; }
    [Serializable] private class Plan { public Squad[] squads; public SaPair[] saPairs; public Grapple[] grapples; public Disable[] disable; }

    [MenuItem("Tools/警察の配置の濃淡/濃淡の配置にする")]
    private static void UseDense()
    {
        Switch(true);
    }

    [MenuItem("Tools/警察の配置の濃淡/今までの配置に戻す")]
    private static void UsePrevious()
    {
        Switch(false);
    }

    // 配置を切り替えるメソッド(濃淡の配置の物がまだ無ければ、先に作る)
    private static void Switch(bool useDense)
    {
        TextAsset planAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(_planPath);
        if (planAsset == null)
        {
            Debug.LogError($"CSED_PoliceDensityLayout: 配置の内容がありません({_planPath})");
            return;
        }
        Plan plan = JsonUtility.FromJson<Plan>(planAsset.text);

        GameObject contents = PrefabUtility.LoadPrefabContents(_fieldPrefabPath);
        try
        {
            Transform solo = contents.transform.Find(_soloName);
            Transform oldPolice = solo != null ? solo.Find(_oldPoliceGroup) : null;
            if (oldPolice == null)
            {
                Debug.LogError($"CSED_PoliceDensityLayout: {_soloName}/{_oldPoliceGroup} が見つかりません");
                return;
            }

            // 無効にする物は、先にすべて見つける(見つからない物があれば、何も変えない)
            List<GameObject> targets = new List<GameObject>();
            foreach (Disable entry in plan.disable)
            {
                Transform found = FindAt(contents.transform, entry.path, ToVector(entry.position));
                if (found == null)
                {
                    Debug.LogError($"CSED_PoliceDensityLayout: 無効にする物が見つかりません({entry.path})。配置が変わっているので、何も変えていません");
                    return;
                }
                targets.Add(found.gameObject);
            }

            Transform dense = solo.Find(_densePoliceGroup);
            if (dense == null) dense = CreatePolice(solo, oldPolice, plan);
            Transform crossing = solo.Find(_crossingGroup);
            if (crossing == null) crossing = CreateCrossings(solo, plan);

            oldPolice.gameObject.SetActive(!useDense);
            dense.gameObject.SetActive(useDense);
            crossing.gameObject.SetActive(useDense);
            foreach (GameObject target in targets) target.SetActive(!useDense);

            PrefabUtility.SaveAsPrefabAsset(contents, _fieldPrefabPath);
            Debug.Log($"CSED_PoliceDensityLayout: {(useDense ? "濃淡の配置にしました" : "今までの配置に戻しました")}(警察 {dense.childCount}グループ / 足した渡る手段 {crossing.childCount}個 / 切り替えた今までの物 {targets.Count}個)");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    // 大通りの警察のグループを作る(ステータスなどは、今までのグループと同じにする)
    private static Transform CreatePolice(Transform solo, Transform oldPolice, Plan plan)
    {
        CS_PoliceSquad template = oldPolice.GetComponentInChildren<CS_PoliceSquad>(true);
        SerializedObject source = new SerializedObject(template);
        UnityEngine.Object status = source.FindProperty("_memberStatuses").GetArrayElementAtIndex(0).objectReferenceValue;

        Transform group = CreateGroup(solo, _densePoliceGroup);
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(_squadPrefabPath);
        for (int i = 0; i < plan.squads.Length; i++)
        {
            Point[] points = plan.squads[i].points;
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, group);
            instance.name = $"PoliceSquad_D{i + 1:00}_{plan.squads[i].area}";
            instance.transform.position = ToVector(points[0].v);   // グループの位置が出現位置(どの区域のグループかも、この位置で決まる)

            for (int k = 0; k < points.Length; k++)
            {
                GameObject point = new GameObject($"RoadPatrolPoint_{k:000}");
                point.transform.SetParent(instance.transform, false);
                point.transform.position = ToVector(points[k].v);
            }

            SerializedObject target = new SerializedObject(instance.GetComponent<CS_PoliceSquad>());
            SerializedProperty statuses = target.FindProperty("_memberStatuses");
            statuses.arraySize = _membersPerSquad;
            for (int k = 0; k < statuses.arraySize; k++) statuses.GetArrayElementAtIndex(k).objectReferenceValue = status;
            target.FindProperty("_spreadPatrol").boolValue = true;
            foreach (string name in new[] { "_policePrefab", "_playerBaseStats", "_patrolPointPassDistance", "_formationSpacing", "_shareDuration" })
            {
                target.CopyFromSerializedProperty(source.FindProperty(name));
            }
            target.ApplyModifiedPropertiesWithoutUndo();
        }
        return group;
    }

    // 大通りを渡る手段(SAの対と、グラップル)を作る
    private static Transform CreateCrossings(Transform solo, Plan plan)
    {
        Transform group = CreateGroup(solo, _crossingGroup);
        Transform saObjects = solo.Find("SAObjects");
        int layer = saObjects != null ? CSED_PlacementBuilder.FindSaLayer(saObjects) : 0;
        Material head = AssetDatabase.LoadAssetAtPath<Material>(_headMaterialPath);
        Material pole = AssetDatabase.LoadAssetAtPath<Material>(_poleMaterialPath);

        int number = 0;
        foreach (SaPair pair in plan.saPairs)
        {
            Vector3 a = ToVector(pair.a);
            Vector3 b = ToVector(pair.b);
            foreach ((Vector3 root, Vector3 other) in new[] { (a, b), (b, a) })
            {
                number++;
                GameObject saObject = new GameObject($"CrossingSAObject_{number:00}");
                saObject.transform.SetParent(group, false);
                saObject.transform.position = root;
                CSED_PlacementBuilder.CreateCube(saObject.transform, "Cube", root + Vector3.up * (_poleHeight + _headSize * 0.5f), Vector3.one * _headSize, head, layer);
                CSED_PlacementBuilder.CreateCube(saObject.transform, "Cube (1)", root + Vector3.up * (_poleHeight * 0.5f), new Vector3(_poleWidth, _poleHeight, _poleWidth), pole, layer);

                Vector3 stand = root + Vector3.up * (_poleHeight + _headSize);
                GameObject hide = CSED_PlacementBuilder.CreateHidePoint(group, root, stand, root.y, false);
                hide.name = $"CrossingHidePoint_{number:00}";

                // 道の向こう側の地面からも飛んで来られる広さにする
                Transform reach = hide.transform.Find("SAReachBox");
                float size = (Vector3.Distance(root, other) + _pairReachMargin) * 2.0f;
                reach.localScale = new Vector3(size, reach.localScale.y, size);
            }
        }

        GameObject grapplePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CSED_PlacementBuilder.grapplePrefabPath);
        for (int i = 0; i < plan.grapples.Length; i++)
        {
            Vector3 from = ToVector(plan.grapples[i].from);
            Vector3 targetPosition = ToVector(plan.grapples[i].target);
            Vector3 forward = Vector3.ProjectOnPlane(targetPosition - from, Vector3.up).normalized;

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(grapplePrefab, group);
            instance.name = $"CrossingGrapple_{i + 1:00}";
            instance.transform.SetPositionAndRotation(targetPosition, Quaternion.LookRotation(forward, Vector3.up));

            // 片方向の物なので、飛び立てるのは手前側の地面だけにする(的の4〜16m手前。道に沿って24m)
            Transform reach = instance.transform.Find("SAReachBox");
            reach.localPosition = new Vector3(0.0f, reach.localPosition.y, -10.0f);
            reach.localScale = new Vector3(24.0f, reach.localScale.y, 12.0f);
        }
        return group;
    }

    private static Transform CreateGroup(Transform parent, string name)
    {
        GameObject group = new GameObject(name);
        group.transform.SetParent(parent, false);
        return group.transform;
    }

    // パス(rootからの名前を / でつないだ物)と位置が合う物を探す(同じ名前が複数あるので、位置も合わせる)
    private static Transform FindAt(Transform root, string path, Vector3 position)
    {
        List<Transform> current = new List<Transform> { root };
        foreach (string part in path.Split('/'))
        {
            List<Transform> next = new List<Transform>();
            foreach (Transform parent in current)
            {
                foreach (Transform child in parent)
                {
                    if (child.name == part) next.Add(child);
                }
            }
            current = next;
        }
        return current.Find(candidate => (candidate.position - position).sqrMagnitude < 0.01f);
    }

    private static Vector3 ToVector(float[] v)
    {
        return new Vector3(v[0], v[1], v[2]);
    }
}
