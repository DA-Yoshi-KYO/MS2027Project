using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/*
+=====================================
 File   : CS_MayaPreviewSceneOutline
 Summary: シーンに置いたモデルに、exe の書き出しと同じアウトラインを付ける。
          exe で書き出していないモデル（古い FBX など）用。
          モデルを大きくした複製で線を出すと、法線が分かれた所（UVの境目・硬い辺）で線が切れたり
          二重になったりするので、その代わりに使う。
          - 元のメッシュ（Source）から外殻を作る（CS_MayaPreviewOutline.BuildOutlineMesh、exe と同じ）。
            位置ごとに面から作った向きに押し出し、開いた縁で閉じる
          - スキンメッシュはバインドポーズで作り、元と同じボーン・ウェイト・ブレンドシェイプで動く
          - 透明な部分と鼻の部分には線を付けない（exe と同じ）
          - 線の幅・色は部分ごとのマテリアル（SHG_Outline）。exe が書き出した MT_xxx_OutlineXxx をそのまま使える
          - 作ったメッシュと描く子オブジェクトはシーンに保存しない（開くたびに作り直す）
          - 元のメッシュは Read/Write を有効にする（読めないと線を作れない）
 使い方    : 空の GameObject に付け、Source に線を付けるレンダラー、Materials に部分ごとのアウトラインの
             マテリアル（元のマテリアルと同じ順）を入れる
 作者       : ヨシモト リョウ
 履歴       : 2026/12/12 新規作成
=====================================+
*/
[ExecuteAlways]
[DisallowMultipleComponent]
public class CS_MayaPreviewSceneOutline : MonoBehaviour
{
    private const string HolderSuffix = " (Hull)";

    [SerializeField, Tooltip("線を付けるメッシュのレンダラー（SkinnedMeshRenderer か MeshRenderer）")]
    private Renderer _source;
    [SerializeField, Tooltip("部分ごとのアウトラインのマテリアル（SHG_Outline）。順番は元のマテリアルと同じ")]
    private Material[] _materials = new Material[0];

    private GameObject _holder;                       // 外殻を描く子（保存しない）
    private Renderer _renderer;
    private Mesh _hull;
    private Mesh _hullFrom;                           // _hull を作った元のメッシュ
    private bool[] _skipped = new bool[0];            // 線を付けない部分
    private bool _dirty = true;
    private bool _warned;
    private readonly List<Material> _sourceMaterials = new List<Material>();

    public Renderer source => _source;
    public Renderer outlineRenderer => _renderer;

    // =========================================================
    // Unity
    // =========================================================

    private void OnEnable()
    {
        _dirty = true;
        Sync();
    }

    private void OnDisable() => Clear();

    // Inspector で変えたら作り直す（OnValidate の中では作らない）
    private void OnValidate() => _dirty = true;

    private void LateUpdate() => Sync();

    // =========================================================
    // 外殻
    // =========================================================

    // 元のメッシュ・部分が変わったら外殻を作り直し、毎回ブレンドシェイプと表示を合わせる
    private void Sync()
    {
        Mesh mesh = SourceMesh();
        if (mesh == null)
        {
            Clear();
            return;
        }
        bool skipChanged = SkipChanged(mesh);     // 作る前に _skipped を元に合わせる
        bool nowReadable = _hull == null && mesh.isReadable;   // Read/Write を後から有効にした（読み込み直した）
        if (_dirty || mesh != _hullFrom || skipChanged || nowReadable) Build(mesh);
        if (_renderer == null) return;

        _renderer.enabled = _source.enabled && _source.gameObject.activeInHierarchy;
        if (_renderer is SkinnedMeshRenderer target && _source is SkinnedMeshRenderer skinned) FollowSkin(target, skinned);
        else FollowTransform();
    }

    private void Build(Mesh mesh)
    {
        _dirty = false;
        Clear();
        _hull = CS_MayaPreviewOutline.BuildOutlineMesh(mesh, _skipped, out _);
        _hullFrom = mesh;
        if (_hull == null)
        {
            if (!_warned) Debug.LogWarning("CS_MayaPreviewSceneOutline : " + mesh.name + " を読めないのでアウトラインを作れません（モデルの Read/Write を有効に）", this);
            _warned = true;
            return;
        }
        _warned = false;
        RemoveLeftHolders();

        _holder = new GameObject(name + HolderSuffix) { hideFlags = HideFlags.DontSave | HideFlags.NotEditable };
        _holder.layer = _source.gameObject.layer;
        _holder.transform.SetParent(transform, false);
        if (_source is SkinnedMeshRenderer skinned)
        {
            var target = _holder.AddComponent<SkinnedMeshRenderer>();
            target.sharedMesh = _hull;
            target.bones = skinned.bones;
            target.rootBone = skinned.rootBone;
            target.localBounds = skinned.localBounds;
            target.updateWhenOffscreen = skinned.updateWhenOffscreen;
            _renderer = target;
        }
        else
        {
            _holder.AddComponent<MeshFilter>().sharedMesh = _hull;
            _renderer = _holder.AddComponent<MeshRenderer>();
        }
        // 線は影を落とさない（キャラの下に黒い輪ができる）
        _renderer.shadowCastingMode = ShadowCastingMode.Off;
        _renderer.receiveShadows = false;
        _renderer.sharedMaterials = PartMaterials(Mathf.Max(1, _hull.subMeshCount));
    }

    // 部分ごとのマテリアル。足りない分は最後のマテリアル
    private Material[] PartMaterials(int count)
    {
        var parts = new Material[count];
        for (int i = 0; i < count; i++)
            parts[i] = _materials.Length == 0 ? null : _materials[Mathf.Min(i, _materials.Length - 1)];
        return parts;
    }

    // 透明・鼻の部分が変わったか（変わったら _skipped を新しくする）
    private bool SkipChanged(Mesh mesh)
    {
        _source.GetSharedMaterials(_sourceMaterials);
        int count = Mathf.Max(1, mesh.subMeshCount);
        bool changed = _skipped.Length != count;
        if (changed) _skipped = new bool[count];
        for (int i = 0; i < count; i++)
        {
            bool skip = CS_MayaPreviewOutline.SkipsPart(i < _sourceMaterials.Count ? _sourceMaterials[i] : null);
            changed |= _skipped[i] != skip;
            _skipped[i] = skip;
        }
        return changed;
    }

    // スキンメッシュ: ボーンは同じ。表情（ブレンドシェイプ）を元に合わせる
    private void FollowSkin(SkinnedMeshRenderer target, SkinnedMeshRenderer skinned)
    {
        int count = Mathf.Min(_hull.blendShapeCount, skinned.sharedMesh.blendShapeCount);
        for (int i = 0; i < count; i++)
        {
            float weight = skinned.GetBlendShapeWeight(i);
            if (target.GetBlendShapeWeight(i) != weight) target.SetBlendShapeWeight(i, weight);
        }
        if (skinned.rootBone == null) FollowTransform();   // ルートボーンが無いと、描く子の位置で描かれる
    }

    // 描く子を元のレンダラーと同じ位置・向き・大きさにする
    private void FollowTransform()
    {
        Transform from = _source.transform;
        Transform to = _holder.transform;
        to.SetPositionAndRotation(from.position, from.rotation);
        Vector3 scale = from.lossyScale;
        Vector3 parent = transform.lossyScale;
        to.localScale = new Vector3(Ratio(scale.x, parent.x), Ratio(scale.y, parent.y), Ratio(scale.z, parent.z));
    }

    private static float Ratio(float value, float by) => Mathf.Abs(by) > 1e-6f ? value / by : value;

    private Mesh SourceMesh()
    {
        if (_source is SkinnedMeshRenderer skinned) return skinned.sharedMesh;
        return _source != null && _source.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
    }

    // =========================================================
    // 片付け
    // =========================================================

    private void Clear()
    {
        Discard(_holder);
        Discard(_hull);
        _holder = null;
        _renderer = null;
        _hull = null;
        _hullFrom = null;
    }

    // スクリプトの読み直しなどで残った描く子
    private void RemoveLeftHolders()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            GameObject child = transform.GetChild(i).gameObject;
            if ((child.hideFlags & HideFlags.DontSave) != 0 && child.name.EndsWith(HolderSuffix)) Discard(child);
        }
    }

    private static void Discard(Object target)
    {
        if (target == null) return;
        if (Application.isPlaying) Destroy(target);
        else DestroyImmediate(target);
    }
}
