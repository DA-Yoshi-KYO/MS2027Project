#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// まだPrefabに保存していない、ビルの壁の変更。Unityを閉じるまで残る(コンパイルしても消えない)。
/// Ctrl+Z で戻せるように、変更の前に Undo に記録する。
/// </summary>
public class CSED_BuildingWallPending : ScriptableSingleton<CSED_BuildingWallPending>
{
    [Serializable]
    private class Change
    {
        public string prefabPath;
        public Material material;   // null は「元の壁に戻す」
    }

    [SerializeField] private List<Change> _changes = new List<Change>();

    public int count => _changes.Count;

    /// <summary>
    /// 変更したビルのPrefabのパスを返す。
    /// </summary>
    public List<string> GetPrefabPaths()
    {
        return _changes.ConvertAll(change => change.prefabPath);
    }

    /// <summary>
    /// 未保存の変更があれば true を返し、material に変更後のマテリアルを入れる。
    /// </summary>
    public bool TryGet(string prefabPath, out Material material)
    {
        Change change = _changes.Find(c => c.prefabPath == prefabPath);
        material = change?.material;
        return change != null;
    }

    public void Set(string prefabPath, Material material)
    {
        Remove(prefabPath);
        _changes.Add(new Change { prefabPath = prefabPath, material = material });
    }

    public void Remove(string prefabPath)
    {
        _changes.RemoveAll(c => c.prefabPath == prefabPath);
    }

    public void Clear()
    {
        _changes.Clear();
    }
}
#endif
