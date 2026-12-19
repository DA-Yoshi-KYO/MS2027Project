#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// どのビルの壁に、どのマテリアルを割り当てたかの表。
/// ベイクし直すとビルのPrefabは作り直されるので、その後に同じ色を付け直すために残しておく。
/// ツールの見本に登録したマテリアルも、ここに残す。
/// </summary>
public class CSO_BuildingWallTable : ScriptableObject
{
    [Serializable]
    private class Entry
    {
        public string buildingKey;
        public Material material;
    }

    [SerializeField] private List<Entry> _entries = new List<Entry>();
    [SerializeField] private List<Material> _materials = new List<Material>();

    /// <summary>
    /// ツールの見本に登録したマテリアル(並び順も同じ)。
    /// </summary>
    public List<Material> materials => _materials;

    /// <summary>
    /// 割り当てたマテリアルを返す。無ければ null。
    /// </summary>
    public Material Find(string buildingKey)
    {
        Entry entry = _entries.Find(e => e.buildingKey == buildingKey);
        return entry != null ? entry.material : null;
    }

    /// <summary>
    /// 割り当てを記録する。material が null なら記録を消す。
    /// </summary>
    public void Set(string buildingKey, Material material)
    {
        _entries.RemoveAll(e => e.buildingKey == buildingKey);
        if (material != null) _entries.Add(new Entry { buildingKey = buildingKey, material = material });

        // 並びをそろえて、Gitの差分を小さくする
        _entries.Sort((a, b) => string.CompareOrdinal(a.buildingKey, b.buildingKey));
    }
}
#endif
