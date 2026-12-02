/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-11-28 | 初回作成
 * ================================================ */

using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ソロの終わり方
/// </summary>
public enum CSE_SoloEndReason
{
    AllCleared,     // 全エリアを守れた
    TimeUp,         // 時間切れで守れなかったエリアがある(1つ以上は守れた)
    CrimeCompleted, // 1つもエリアを守れなかった(失敗)
}

/// <summary>
/// ソロのリザルトに出す、エリアの結果
/// ・CS_SoloGameJudge が終了時に作り、CS_ResultDataStore でリザルトのシーンへ運ぶ
/// </summary>
public readonly struct CS_SoloAreaResult
{
    public readonly CSE_SoloEndReason reason;
    public readonly int protectedAreaCount;   // 守れた(悪人を倒しきった)エリアの数
    public readonly int areaCount;            // エリアの数
    public readonly float stoppedRate;        // 食い止めた率(0〜1)。倒した悪人の合計 ÷ 出した悪人の合計

    // 追加: エリアごとのクリアタイム(エリアの並び順)。クリアできなかったエリアも入れる。無ければnull
    public readonly IReadOnlyList<CS_SoloAreaTime> areaTimes;

    // 追加した areaTimes は省略できる(今までの呼び出しは、そのままコンパイルできる)
    public CS_SoloAreaResult(
        CSE_SoloEndReason reason,
        int protectedAreaCount,
        int areaCount,
        float stoppedRate,
        IReadOnlyList<CS_SoloAreaTime> areaTimes = null)
    {
        this.reason = reason;
        this.protectedAreaCount = protectedAreaCount;
        this.areaCount = areaCount;
        this.stoppedRate = Mathf.Clamp01(stoppedRate);
        this.areaTimes = areaTimes;
    }

    public bool isCleared => reason == CSE_SoloEndReason.AllCleared;
}
