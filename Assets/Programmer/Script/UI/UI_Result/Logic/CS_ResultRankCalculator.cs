/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-11-28 | 初回作成
 * 2026-11-29 | 総合ランクを、エリアの点数の合計で決めるように変更
 * ================================================ */

using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// リザルトのランクを決める(状態を持たない計算だけのクラス)
/// ・エリアごとのランク : クリアタイムを、エリアごとのしきい値と比べて決める
/// ・総合のランク       : エリアごとのランクを点数(S=3、A=2、B=1、C=0)にして合計し、点数の境目と比べて決める
///                        例(境目が 7 / 5 / 3 の時): SSA(8点) → S、SAB(6点) → A
/// ・クリアできなかったエリアは C として扱う
/// ・ランクの決め方を変える時は、ここだけ直す
/// </summary>
public static class CS_ResultRankCalculator
{
    // =========================================================
    // エリアごとのランク
    // =========================================================

    /// <summary>
    /// 1エリアのランクを決める。
    /// ・クリアできていなければ C
    /// ・クリアタイムがしきい値「以下」なら、そのランク(S → A → B の順に調べる)
    /// ・どれにも届かなければ C
    /// </summary>
    public static CSE_ResultRank EvaluateArea(
        CSO_ResultRankSettings settings,
        int areaIndex,
        bool isCleared,
        float clearSeconds)
    {
        if (!isCleared)
        {
            return CSE_ResultRank.C;
        }

        if (settings == null)
        {
            Debug.LogError(
                $"{nameof(CS_ResultRankCalculator)}: " +
                "ランクの設定(CSO_ResultRankSettings)が未設定です。Cにします。"
            );

            return CSE_ResultRank.C;
        }

        CSO_ResultRankSettings.AreaThreshold threshold =
            settings.GetThreshold(areaIndex);

        if (clearSeconds <= threshold.sSeconds)
        {
            return CSE_ResultRank.S;
        }

        if (clearSeconds <= threshold.aSeconds)
        {
            return CSE_ResultRank.A;
        }

        if (clearSeconds <= threshold.bSeconds)
        {
            return CSE_ResultRank.B;
        }

        return CSE_ResultRank.C;
    }

    // =========================================================
    // 総合のランク
    // =========================================================

    /// <summary>
    /// エリアごとのランクの点数の合計から、総合のランクを決める。
    /// ・点数は S=3、A=2、B=1、C=0(CSE_ResultRank の値)
    /// ・合計点が境目「以上」なら、そのランク(S → A → B の順に調べる)。どれにも届かなければ C
    /// ・境目の点数は CSO_ResultRankSettings で決める
    /// ・エリアが1つもない、または設定がなければ C
    /// ・どのエリアを含めるか(クリアできなかったエリアも含めるか)は、呼ぶ側が決める
    /// </summary>
    public static CSE_ResultRank EvaluateOverall(
        CSO_ResultRankSettings settings,
        IReadOnlyList<CSE_ResultRank> areaRanks)
    {
        if (settings == null ||
            areaRanks == null ||
            areaRanks.Count == 0)
        {
            return CSE_ResultRank.C;
        }

        int totalPoints = 0;

        for (int i = 0; i < areaRanks.Count; i++)
        {
            totalPoints += (int)areaRanks[i];
        }

        if (totalPoints >= settings.overallSPoints)
        {
            return CSE_ResultRank.S;
        }

        if (totalPoints >= settings.overallAPoints)
        {
            return CSE_ResultRank.A;
        }

        if (totalPoints >= settings.overallBPoints)
        {
            return CSE_ResultRank.B;
        }

        return CSE_ResultRank.C;
    }
}
