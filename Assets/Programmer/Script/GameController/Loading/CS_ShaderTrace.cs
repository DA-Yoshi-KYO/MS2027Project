/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-04 | 初回作成
 * ================================================ */

using UnityEngine;
using UnityEngine.Experimental.Rendering;

/// <summary>
/// 使われたシェーダーを記録する部品(記録する時だけ使う)
/// ・インゲームシーンの空オブジェクトに付ける
/// ・再生して、いろいろな場所やエフェクトを表示してから停止する
/// ・Assets/Loading.graphicsstate が保存される
/// </summary>
public sealed class CS_ShaderTrace : MonoBehaviour
{
    // 記録を入れておく入れ物
    private GraphicsStateCollection _collection;

    private void Awake()
    {
        _collection = new GraphicsStateCollection();

        // 記録を始める
        _collection.BeginTrace();
    }

    private void OnDestroy()
    {
        // 記録を終える
        _collection.EndTrace();

        // ファイルに保存する(同じ名前があれば上書き)
        _collection.SaveToFile(Application.dataPath + "/Loading.graphicsstate");
    }
}