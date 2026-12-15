using UnityEngine;

/* ================================================
 *
 * ================================================
 * 制作者：秋野翔太
 * ------------------------------------------------
 * 2026-12-14 | 初回作成
 * ================================================ */

// ========================================
/*
 * メモ
 * ・街の地区(Area01〜03)を置く場所。地区の中身は、別のシーン(CityArea01 など)に入っている
 * ・地区には建物の部品が約24万個あり、Field_Common に直接入れておくと、シーンを読み込む時に長く止まる
 *   別のシーンにしておくと、ロード画面の間に1地区ずつ読み込める(止まる時間が分かれる)
 * ・Awake で、地区を自分の子に付ける(CS_CityAreaStore)
 *   先に読み込んだ地区があればそれを使い、無ければここで読み込む(1フレーム遅れて出る)
 * ・編集中は、CSED_CityPreview が「編集用の街」をここに出す(地区のシーンを開かなくても見える)
 */
// ========================================

/// <summary>
/// 街の地区を置く場所。地区の中身は別のシーンから読み込んで、子に付ける。
/// </summary>
[DisallowMultipleComponent]
public class CS_CityAreaSlot : MonoBehaviour
{
    [Header("地区のシーン名(Build Settings への登録が必要)")]
    [SerializeField]
    private string _sceneName;

    [Header("地区のプレハブ名(編集用の街を探す名前)")]
    [SerializeField]
    private string _areaName;

    public string sceneName => _sceneName;
    public string areaName => _areaName;

    // 付いている地区(まだ無ければ null)
    public GameObject area { get; private set; }

    private void Awake()
    {
        CS_CityAreaStore.Attach(this);
    }

    private void OnDestroy()
    {
        CS_CityAreaStore.Forget(this);
    }

    /// <summary>
    /// 地区を子に付けて、オンにする。
    /// </summary>
    public void SetArea(GameObject areaRoot)
    {
        area = areaRoot;
        areaRoot.transform.SetParent(transform, false);
        areaRoot.SetActive(true);
    }

    /// <summary>
    /// 地区を外して返す(次のシーンへ持っていく時)。
    /// </summary>
    public GameObject TakeArea()
    {
        GameObject taken = area;
        area = null;
        return taken;
    }
}
