/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-07 | 初回作成
 * ================================================ */

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 先読みしたものを、シーンの切り替え後も残しておく入れ物
/// ・ローディング中に、CS_LoadingController が作って、中身を入れる
/// ・インゲームは、プールから CS_PreloadHolder.instance.Take(...) で取り出して使う
/// </summary>
public sealed class CS_PreloadHolder : MonoBehaviour
{
    // どこからでも呼べる、唯一の入れ物
    public static CS_PreloadHolder instance { get; private set; }

    // 先読みしたアセットを持っておく(持たないと、切り替え時に解放されることがある)
    private readonly List<Object> _keep = new List<Object>();

    // プレハブごとの、使っていないオブジェクトの置き場
    private readonly Dictionary<GameObject, Stack<GameObject>> _pools =
        new Dictionary<GameObject, Stack<GameObject>>();

    /// <summary>入れ物を取得する。無ければ作って、切り替えで消えないようにする</summary>
    public static CS_PreloadHolder GetOrCreate()
    {
        if (instance == null)
        {
            GameObject go = new GameObject("CS_PreloadHolder");
            instance = go.AddComponent<CS_PreloadHolder>();

            // シーンを切り替えても破棄されない
            DontDestroyOnLoad(go);
        }

        return instance;
    }

    /// <summary>アセットを保持する(解放されないようにする)</summary>
    public void Keep(Object asset)
    {
        if (asset != null)
        {
            _keep.Add(asset);
        }
    }

    /// <summary>プレハブを1つ生成し、非表示にして、プールに入れる</summary>
    public void AddToPool(GameObject prefab)
    {
        if (prefab == null)
        {
            return;
        }

        // 子にすると、入れ物と一緒に切り替えを越えて残る
        GameObject obj = Instantiate(prefab, transform);
        obj.SetActive(false);

        if (!_pools.TryGetValue(prefab, out Stack<GameObject> stack))
        {
            stack = new Stack<GameObject>();
            _pools[prefab] = stack;
        }

        stack.Push(obj);
    }

    /// <summary>
    /// プールから取り出して表示する。プールが空なら、普通に生成する。
    /// インゲームでは、Instantiate(prefab, ...) の代わりに、これを呼ぶ。
    /// </summary>
    public GameObject Take(GameObject prefab, Vector3 position, Quaternion rotation)
    {
        if (_pools.TryGetValue(prefab, out Stack<GameObject> stack) &&
            stack.Count > 0)
        {
            GameObject obj = stack.Pop();

            // 入れ物の子から外し、今のシーンに移す
            obj.transform.SetParent(null);
            SceneManager.MoveGameObjectToScene(obj, SceneManager.GetActiveScene());

            obj.transform.SetPositionAndRotation(position, rotation);
            obj.SetActive(true);

            return obj;
        }

        return Instantiate(prefab, position, rotation);
    }
}