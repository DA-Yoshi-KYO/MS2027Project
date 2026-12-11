/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-11 | 初回作成
 * ================================================ */

using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 戦闘の駆け付け(CS_PoliceBattleResponse)と、倒した後の出口の巡回(CS_PoliceExitPatrol)の警察を、来させるかを決める抽選のクラス
/// CS_PoliceAlertManagerが持ち、両方に渡す。サーバー(またはオフライン)だけで使う。設定はCSO_PoliceAlertData
/// ・抽選は悪人グループごとに1回。結果を覚えておき、同じグループの戦闘の駆け付けと出口の巡回に、同じ結果を使う(両方来るか、どちらも来ないか)
/// ・区画ごとに「何回に1回来るか(N)」を決める。外れるたびに確率が上がる(1/N → 1/(N-1) → … → 1)。N回目は必ず来る
///   来たら、外れた回数を0に戻して、また1回目から。外れた回数は、区画ごとに数える
/// ・Nが0の区画では、来ない。抽選をしない設定なら、毎回来る
/// </summary>
public class CS_PoliceDispatchLottery
{
    // 覚えている結果が、この数より多くなったら、消えた悪人の分を捨てる
    private const int _pruneCount = 64;

    private readonly CSO_PoliceAlertData _data = null;

    // 区画ごとの、続けて外れた回数(区画が分からない場所は、別に数える)
    private readonly Dictionary<CSE_CrimeAreaType, int> _misses = new Dictionary<CSE_CrimeAreaType, int>();
    private int _unknownAreaMisses = 0;

    // 悪人グループ(グループが無い悪人は、悪人自身)ごとの、抽選の結果
    private readonly Dictionary<object, bool> _results = new Dictionary<object, bool>();
    private readonly List<object> _removeBuffer = new List<object>();

    public CS_PoliceDispatchLottery(CSO_PoliceAlertData data)
    {
        _data = data;
    }

    /// <summary>
    /// 悪人グループの抽選の結果を返すメソッド(まだ引いていなければ、その場所の区画で引いて覚える)
    /// </summary>
    /// <param name="key">悪人グループ(グループが無い悪人は、悪人自身)</param>
    /// <param name="position">区画を決める位置(戦闘・倒した場所)</param>
    /// <returns>警察が来るならtrue</returns>
    public bool GetOrDraw(object key, Vector3 position)
    {
        if (_results.TryGetValue(key, out bool result)) return result;

        if (_results.Count >= _pruneCount) PruneGone();
        result = Draw(position);
        _results[key] = result;
        return result;
    }

    /// <summary>
    /// 悪人グループの結果を忘れるメソッド(出口の巡回まで終わって、もう使わない時)
    /// </summary>
    public void Forget(object key)
    {
        _results.Remove(key);
    }

    /// <summary>
    /// 覚えていることを、すべて捨てるメソッド
    /// </summary>
    public void Clear()
    {
        _results.Clear();
        _misses.Clear();
        _unknownAreaMisses = 0;
    }

    // 抽選する。外れた回数で確率を上げ、来たら外れた回数を0に戻す
    private bool Draw(Vector3 position)
    {
        if (_data == null || !_data.useDispatchLottery) return true;

        CS_CrimeArea area = CS_CrimeAreaLayout.FindArea(position);
        int oneIn = _data.GetDispatchOneIn(area);
        if (oneIn <= 0)
        {
            // 0なら、その区画では来ない(外れた回数は数えない)
            if (_data.dispatchLotteryLog) Debug.Log($"[駆け付けの抽選] {(area != null ? area.areaType.ToString() : "区画なし")}: 0(来ない設定) → 来ない");
            return false;
        }

        int misses = area != null ? GetMisses(area.areaType) : _unknownAreaMisses;
        float chance = 1.0f / Mathf.Max(1, oneIn - misses);
        bool isHit = chance >= 1.0f || Random.value < chance;

        int nextMisses = isHit ? 0 : misses + 1;
        if (area != null) _misses[area.areaType] = nextMisses;
        else _unknownAreaMisses = nextMisses;

        if (_data.dispatchLotteryLog)
        {
            string areaName = area != null ? area.areaType.ToString() : "区画なし";
            Debug.Log($"[駆け付けの抽選] {areaName}: {oneIn}回に1回 / {misses + 1}回目 / 確率{chance * 100.0f:0}% → {(isHit ? "来る" : "来ない")}");
        }
        return isHit;
    }

    private int GetMisses(CSE_CrimeAreaType areaType)
    {
        return _misses.TryGetValue(areaType, out int misses) ? misses : 0;
    }

    // 消えた悪人・全滅した悪人グループの結果を捨てる(出口の巡回を出さない設定の時は、Forgetされずに残るため)
    private void PruneGone()
    {
        _removeBuffer.Clear();
        foreach (object key in _results.Keys)
        {
            if ((key is Object unityObject && unityObject == null) || (key is CS_VillainGroup group && !group.isAlive)) _removeBuffer.Add(key);
        }
        foreach (object key in _removeBuffer) _results.Remove(key);
    }
}
