#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 地区の中の建物を、1棟ずつに見分ける。カメラとプレイヤーの間に入った建物を、丸ごと透過させるため。
///
/// ・地区Prefabには「どの部品がどの建物か」の情報がないので、当たり判定の箱(子の「Colliders」)がつながっている物を1棟とみなす
///   (壁がつながっている建物は、まとめて1棟になる)
/// ・見分けた建物ごとに、Building タグのオブジェクトを地区の子に作り、当たり判定をその下へ移す
///   透過させるのは CS_PlayerCameraOcclusion(タグを見て、その下の Renderer をまとめて透過する)
/// ・Play開始時・ビルド時と、Play用の軽い地区を作る時に使う。シーンやPrefabのファイルは書き換えない
/// </summary>
public class CSED_BuildingSplitter
{
    private const string buildingTag = "Building";
    private const string buildingPrefix = "Building_";

    // 箱の隙間がこの距離以内なら、つながっているとみなす(m)
    private const float connectDistance = 0.3f;

    private readonly Transform _district;
    private readonly BoxCollider[] _boxes;
    private readonly int[] _boxBuildings;       // 箱 → 建物の番号
    private readonly Bounds[] _boxBounds;       // ワールド座標の範囲
    private readonly List<Bounds> _buildingBounds = new List<Bounds>();

    public CSED_BuildingSplitter(Transform district)
    {
        _district = district;
        _boxes = district.Find(CSED_HdaTopOutputBaker.colliderRootName).GetComponentsInChildren<BoxCollider>(true);
        _boxBounds = new Bounds[_boxes.Length];
        for (int i = 0; i < _boxes.Length; i++) _boxBounds[i] = GetWorldBounds(_boxes[i]);
        _boxBuildings = ConnectBoxes();
    }

    /// <summary>
    /// 建物のオブジェクトの名前を返す。
    /// </summary>
    public static string GetBuildingName(int building) => $"{buildingPrefix}{building}";

    /// <summary>
    /// 建物を区別する名前(地区の名前/建物の名前)を返す。
    /// </summary>
    public static string GetBuildingKey(Transform district, int building) => $"{district.name}/{GetBuildingName(building)}";

    /// <summary>
    /// MoveColliders で作った建物のオブジェクトを集める(キーは GetBuildingKey)。
    /// </summary>
    public static Dictionary<string, Transform> FindBuildings(Transform root)
    {
        var result = new Dictionary<string, Transform>();
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
        {
            if (child.parent == null || !child.name.StartsWith(buildingPrefix) || !child.CompareTag(buildingTag)) continue;
            result[$"{child.parent.name}/{child.name}"] = child;
        }
        return result;
    }

    /// <summary>
    /// ワールド座標に一番近い建物の番号を返す。
    /// </summary>
    public int FindBuilding(Vector3 position)
    {
        // 範囲に入っている建物が1つだけなら、それに決まる(ほとんどの部品はここで決まる)
        int only = -1;
        int count = 0;
        for (int i = 0; i < _buildingBounds.Count; i++)
        {
            if (_buildingBounds[i].SqrDistance(position) > 1f) continue;
            only = i;
            count++;
        }
        if (count == 1) return only;

        int nearest = 0;
        float nearestDistance = float.MaxValue;
        for (int i = 0; i < _boxes.Length; i++)
        {
            if (_boxBounds[i].SqrDistance(position) >= nearestDistance) continue;
            float distance = GetSqrDistance(_boxes[i], position);
            if (distance >= nearestDistance) continue;
            nearestDistance = distance;
            nearest = _boxBuildings[i];
        }
        return nearest;
    }

    /// <summary>
    /// 建物ごとのオブジェクトを地区の子に作り、当たり判定をその下へ移す。作ったオブジェクトを番号順に返す。
    /// </summary>
    public List<Transform> MoveColliders()
    {
        var buildings = new List<Transform>();
        for (int i = 0; i < Mathf.Max(_buildingBounds.Count, 1); i++)
        {
            var building = new GameObject(GetBuildingName(i)) { tag = buildingTag };
            building.transform.SetParent(_district, false);
            buildings.Add(building.transform);
        }

        // 部品に付いている当たり判定(箱にしていない角など)は、オブジェクトごと移す
        foreach (MeshCollider part in _district.GetComponentsInChildren<MeshCollider>(true))
        {
            if (part.sharedMesh == null || !part.sharedMesh.name.StartsWith(CSED_BuildingMeshCombiner.meshPrefix)) continue;
            int building = FindBuilding(part.transform.TransformPoint(part.sharedMesh.bounds.center));
            part.transform.SetParent(buildings[building], true);
        }

        // 箱は向きごとに1つのオブジェクトへまとまっているので、建物×元のオブジェクトごとに作り直す
        var holders = new Dictionary<(int building, Transform source), GameObject>();
        for (int i = 0; i < _boxes.Length; i++)
        {
            BoxCollider box = _boxes[i];
            var key = (_boxBuildings[i], box.transform);
            if (!holders.TryGetValue(key, out GameObject holder))
            {
                holder = new GameObject(box.gameObject.name) { layer = box.gameObject.layer };
                holder.SetActive(box.gameObject.activeSelf);
                holder.transform.SetParent(box.transform.parent, false);
                holder.transform.SetLocalPositionAndRotation(box.transform.localPosition, box.transform.localRotation);
                holder.transform.localScale = box.transform.localScale;
                holder.transform.SetParent(buildings[_boxBuildings[i]], true);
                holders.Add(key, holder);
            }
            BoxCollider copy = holder.AddComponent<BoxCollider>();
            copy.center = box.center;
            copy.size = box.size;
            copy.isTrigger = box.isTrigger;
            copy.sharedMaterial = box.sharedMaterial;
            copy.enabled = box.enabled;
        }
        foreach (BoxCollider box in _boxes) Object.DestroyImmediate(box);
        return buildings;
    }

    /// <summary>
    /// つながっている箱に同じ番号を付け、建物ごとの範囲を求める。
    /// </summary>
    private int[] ConnectBoxes()
    {
        var parents = new int[_boxes.Length];
        for (int i = 0; i < parents.Length; i++) parents[i] = i;

        for (int i = 0; i < _boxes.Length; i++)
        {
            Bounds expanded = _boxBounds[i];
            expanded.Expand(connectDistance * 2f);
            for (int j = i + 1; j < _boxes.Length; j++)
            {
                if (!expanded.Intersects(_boxBounds[j])) continue;
                int rootI = FindRoot(parents, i);
                int rootJ = FindRoot(parents, j);
                if (rootI != rootJ && IsConnected(_boxes[i], _boxes[j])) parents[rootJ] = rootI;
            }
        }

        var numbers = new Dictionary<int, int>();
        var result = new int[_boxes.Length];
        for (int i = 0; i < _boxes.Length; i++)
        {
            int root = FindRoot(parents, i);
            if (!numbers.TryGetValue(root, out int number))
            {
                number = numbers.Count;
                numbers.Add(root, number);
                _buildingBounds.Add(_boxBounds[i]);
            }
            result[i] = number;
            Bounds bounds = _buildingBounds[number];
            bounds.Encapsulate(_boxBounds[i]);
            _buildingBounds[number] = bounds;
        }
        return result;
    }

    private static int FindRoot(int[] parents, int index)
    {
        while (parents[index] != index)
        {
            parents[index] = parents[parents[index]];
            index = parents[index];
        }
        return index;
    }

    /// <summary>
    /// 2つの箱が近いか(どちらかの角か中心が、もう片方の箱のすぐ近くにあるか)を返す。
    /// </summary>
    private static bool IsConnected(BoxCollider a, BoxCollider b) => HasNearPoint(a, b) || HasNearPoint(b, a);

    private static bool HasNearPoint(BoxCollider box, BoxCollider points)
    {
        const float limit = connectDistance * connectDistance;
        if (GetSqrDistance(box, points.transform.TransformPoint(points.center)) <= limit) return true;
        for (int i = 0; i < 8; i++)
        {
            if (GetSqrDistance(box, GetCorner(points, i)) <= limit) return true;
        }
        return false;
    }

    // 箱の表面までの距離の2乗(中なら0)
    private static float GetSqrDistance(BoxCollider box, Vector3 position)
    {
        Vector3 local = box.transform.InverseTransformPoint(position);
        Vector3 closest = new Bounds(box.center, box.size).ClosestPoint(local);
        return (box.transform.TransformPoint(closest) - position).sqrMagnitude;
    }

    private static Vector3 GetCorner(BoxCollider box, int index)
    {
        var sign = new Vector3((index & 1) == 0 ? -0.5f : 0.5f, (index & 2) == 0 ? -0.5f : 0.5f, (index & 4) == 0 ? -0.5f : 0.5f);
        return box.transform.TransformPoint(box.center + Vector3.Scale(box.size, sign));
    }

    // 非アクティブだと Collider.bounds が取れないので、角から求める
    private static Bounds GetWorldBounds(BoxCollider box)
    {
        var bounds = new Bounds(GetCorner(box, 0), Vector3.zero);
        for (int i = 1; i < 8; i++) bounds.Encapsulate(GetCorner(box, i));
        return bounds;
    }
}
#endif
