/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-10-06 | 初回作成
 * 2026-11-29 | ソロのエリアの結果も運ぶように変更
 * ================================================ */

using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// シーンをまたいでリザルトデータを運ぶ static クラス
/// ・MainScene → ResultScene へのスコアと、ソロのエリアの結果の受け渡しに使う
/// ・タイマー終了時（シーン移動の直前）に Save() で保存する
/// ・ソロのエリアの結果は、CS_SoloGameJudge が終了時に SaveSoloResult() で保存する(マルチでは保存しない)
/// ・ResultScene で読み取ったら Clear() で消す
/// ・Domain Reload オフ対策に RuntimeInitializeOnLoadMethod でクリア
/// </summary>
public static class CS_ResultDataStore
{
    // =========================================================
    // バッキングフィールド
    // =========================================================

    private static readonly List<CS_ResultData> _results = new();

    private static CS_SoloAreaResult _soloResult;
    private static bool _hasSoloResult;

    // =========================================================
    // プロパティ公開（読み取り専用）
    // =========================================================

    /// <summary>保存データがあるか</summary>
    public static bool hasData => _results.Count > 0;

    /// <summary>保存された全プレイヤーのリザルトデータ</summary>
    public static IReadOnlyList<CS_ResultData> results => _results;

    /// <summary>ソロのエリアの結果があるか(マルチではfalse)</summary>
    public static bool hasSoloResult => _hasSoloResult;

    /// <summary>ソロのエリアの結果(hasSoloResult が true の時だけ使う)</summary>
    public static CS_SoloAreaResult soloResult => _soloResult;

    // =========================================================
    // 保存 / クリア
    // =========================================================

    /// <summary>
    /// 全プレイヤーの CS_ResultData を保存する
    /// タイマー終了時・シーン移動の直前に呼ぶ
    /// </summary>
    public static void Save(IEnumerable<CS_ResultData> results)
    {
        _results.Clear();
        _results.AddRange(results);
    }

    /// <summary>
    /// ソロのエリアの結果を保存する
    /// ソロの終了時に呼ぶ(後から呼ぶ Save() では消えない)
    /// </summary>
    public static void SaveSoloResult(CS_SoloAreaResult result)
    {
        _soloResult = result;
        _hasSoloResult = true;
    }

    /// <summary>
    /// 保存データをクリアする
    /// ResultScene で読み取ったあとに呼ぶ
    /// </summary>
    public static void Clear()
    {
        _results.Clear();
        _soloResult = default;
        _hasSoloResult = false;
    }

    // =========================================================
    // Domain Reload オフ対策
    // =========================================================

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Clear();
}
