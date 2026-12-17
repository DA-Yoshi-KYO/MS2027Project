/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-16 | 初回作成
 * ================================================ */

using UnityEngine;

/// <summary>
/// SAObject(SAで飛んで行く先の足場)の情報を持つクラス。見た目のモデルの形や名前に頼らないよう、着く高さはここで持つ
/// モデルに差し替える時は、SAObject.prefab の Model の中身を入れ替えて(当たり判定も付ける)、Stand Height をモデルの上面の高さにし、Head と Pole は空にする
/// </summary>
[DisallowMultipleComponent]
public class CS_SaObject : MonoBehaviour
{
    [SerializeField, Min(0.0f)]
    [Tooltip("根元から、飛んで着く位置(上面)までの高さ(m)")]
    private float _standHeight = 10.0f;

    [Header("仮の形だけで使う(モデルに差し替えたら空にする)")]
    [SerializeField]
    [Tooltip("柱の高さを変える時に、上下へ動かす頭の箱")]
    private Transform _head;

    [SerializeField]
    [Tooltip("柱の高さを変える時に、伸び縮みさせる柱")]
    private Transform _pole;

    public float standHeight => _standHeight;
    public Transform head => _head;
    public Transform pole => _pole;

    // 柱の高さを変えられる形か(モデルに差し替えた後は、変えられない)
    public bool canChangeHeight => _head != null && _pole != null;

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(transform.position + Vector3.up * _standHeight, 0.3f);
    }
}
