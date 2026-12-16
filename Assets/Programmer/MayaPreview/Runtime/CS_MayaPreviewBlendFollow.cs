using UnityEngine;

/*
+=====================================
 File   : CS_MayaPreviewBlendFollow
 Summary: exe で書き出したモデルの「<メッシュ>_Outline」「<メッシュ>_Mask<n>」に付ける。
          元のメッシュ（親）の表情（ブレンドシェイプの重み）を毎フレーム写す。
          - アウトラインとマスクのレイヤーは、元と同じブレンドシェイプを持つ別のレンダラー。
            アニメーションは元のメッシュの重みしか動かさないので、写さないと線やレイヤーが顔からずれる
          - 同じ名前のシェイプどうしを合わせる（名前が無ければ同じ番号）
          - ほかのスクリプトが LateUpdate で重みを変えても間に合うよう、最後に動く
          - 再生中だけ動く（エディタで動かすとシーン・プレハブが変更扱いになるため）
          - CSE_MayaPreviewExportImporter が書き出しの取り込み時にプレハブへ付ける
 History: 2026/12/15 New
=====================================+
*/
[DefaultExecutionOrder(10000)]
[DisallowMultipleComponent]
[RequireComponent(typeof(SkinnedMeshRenderer))]
public class CS_MayaPreviewBlendFollow : MonoBehaviour
{
    [SerializeField, Tooltip("表情を写す元のメッシュ。空なら親のレンダラー")]
    private SkinnedMeshRenderer _source;

    private SkinnedMeshRenderer _target;
    private Mesh _sourceMesh;
    private Mesh _targetMesh;
    private int[] _map = new int[0];    // 写す先のシェイプごとの、元のシェイプの番号（-1 = 写さない）

    public SkinnedMeshRenderer Source
    {
        get => _source;
        set { _source = value; _sourceMesh = null; }
    }

    private void LateUpdate()
    {
        if (_target == null && !TryGetComponent(out _target)) return;
        if (_source == null && transform.parent != null) transform.parent.TryGetComponent(out _source);
        if (_source == null) return;
        Mesh from = _source.sharedMesh;
        Mesh to = _target.sharedMesh;
        if (from == null || to == null) return;
        if (from != _sourceMesh || to != _targetMesh) Map(from, to);
        for (int i = 0; i < _map.Length; i++)
        {
            if (_map[i] < 0) continue;
            float weight = _source.GetBlendShapeWeight(_map[i]);
            if (_target.GetBlendShapeWeight(i) != weight) _target.SetBlendShapeWeight(i, weight);
        }
    }

    private void Map(Mesh from, Mesh to)
    {
        _sourceMesh = from;
        _targetMesh = to;
        _map = new int[to.blendShapeCount];
        bool sameCount = from.blendShapeCount == to.blendShapeCount;
        for (int i = 0; i < _map.Length; i++)
        {
            int index = from.GetBlendShapeIndex(to.GetBlendShapeName(i));
            _map[i] = index >= 0 ? index : sameCount ? i : -1;
        }
    }
}
