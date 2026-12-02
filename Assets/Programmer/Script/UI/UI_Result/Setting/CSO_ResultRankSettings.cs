/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-11-28 | 初回作成
 * 2026-11-29 | 総合ランクの点数の境目を追加
 * ================================================ */

using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ランクのしきい値(エリアごとのクリアタイムと、総合の点数)を入れておく ScriptableObject
/// ・エリアごとに「何秒以内ならS / A / B」を決められる。それより遅ければC
/// ・総合は「エリアの点数の合計が何点以上ならS / A / B」を決められる。それより低ければC
/// ・エリアは「並んでいる順番(0から)」で指定する。エリアの順番と、下のリストの順番を合わせる
/// ・リストにないエリア番号は、_defaultThreshold を使う
/// ・Project 右クリック > Create > Result > Result Rank Settings
///   → DB_ResultRankSettings ができる
/// </summary>
[CreateAssetMenu(menuName = "Result/Result Rank Settings", fileName = "DB_ResultRankSettings")]
public sealed class CSO_ResultRankSettings : ScriptableObject
{
    // =========================================================
    // エリア1つ分のしきい値
    // =========================================================

    /// <summary>
    /// エリア1つ分の、ランクのしきい値(秒)。
    /// クリアタイムが sSeconds 以下ならS、aSeconds 以下ならA、bSeconds 以下ならB、それより遅ければC。
    /// </summary>
    [Serializable]
    public sealed class AreaThreshold
    {
        [Tooltip("Inspectorで見分けるための名前(コードでは使わない)")]
        [SerializeField]
        private string _label = "Area";

        [Tooltip("この秒数以内でクリアしたらS")]
        [Min(0f)]
        [SerializeField]
        private float _sSeconds = 60f;

        [Tooltip("この秒数以内でクリアしたらA")]
        [Min(0f)]
        [SerializeField]
        private float _aSeconds = 90f;

        [Tooltip("この秒数以内でクリアしたらB。これより遅ければC")]
        [Min(0f)]
        [SerializeField]
        private float _bSeconds = 120f;

        public string label => _label;
        public float sSeconds => _sSeconds;
        public float aSeconds => _aSeconds;
        public float bSeconds => _bSeconds;

        /// <summary>S ≦ A ≦ B の順になるように直す(Sのしきい値が一番短くなければ矛盾するため)</summary>
        public void Sanitize()
        {
            _sSeconds = Mathf.Max(0f, _sSeconds);
            _aSeconds = Mathf.Max(_sSeconds, _aSeconds);
            _bSeconds = Mathf.Max(_aSeconds, _bSeconds);
        }
    }

    // =========================================================
    // Inspector
    // =========================================================

    [Header("エリアごとのしきい値(エリアの並び順と同じ順番にする)")]
    [SerializeField]
    private List<AreaThreshold> _areaThresholds = new List<AreaThreshold>();

    [Header("リストにないエリアに使うしきい値")]
    [SerializeField]
    private AreaThreshold _defaultThreshold = new AreaThreshold();

    [Header("総合ランクの点数の境目(エリアの点数 S=3、A=2、B=1、C=0 の合計)")]
    [Tooltip("合計点がこれ以上なら総合S")]
    [Delayed]
    [SerializeField]
    private int _overallSPoints = 7;

    [Tooltip("合計点がこれ以上なら総合A")]
    [Delayed]
    [SerializeField]
    private int _overallAPoints = 5;

    [Tooltip("合計点がこれ以上なら総合B。これより低ければC")]
    [Delayed]
    [SerializeField]
    private int _overallBPoints = 3;

    // =========================================================
    // 取得
    // =========================================================

    /// <summary>総合Sに必要な合計点</summary>
    public int overallSPoints => _overallSPoints;

    /// <summary>総合Aに必要な合計点</summary>
    public int overallAPoints => _overallAPoints;

    /// <summary>総合Bに必要な合計点</summary>
    public int overallBPoints => _overallBPoints;

    /// <summary>
    /// 指定したエリア番号のしきい値を返す。
    /// リストにない番号(範囲外・空の要素)なら、既定のしきい値を返す。
    /// </summary>
    public AreaThreshold GetThreshold(int areaIndex)
    {
        if (areaIndex >= 0 &&
            areaIndex < _areaThresholds.Count &&
            _areaThresholds[areaIndex] != null)
        {
            return _areaThresholds[areaIndex];
        }

        return _defaultThreshold;
    }

    // =========================================================
    // Inspector値の補正
    // =========================================================

    private void OnValidate()
    {
        _defaultThreshold?.Sanitize();

        for (int i = 0; i < _areaThresholds.Count; i++)
        {
            _areaThresholds[i]?.Sanitize();
        }

        // 総合の点数は S ≧ A ≧ B ≧ 0 の順になるように直す
        _overallSPoints = Mathf.Max(0, _overallSPoints);
        _overallAPoints = Mathf.Clamp(_overallAPoints, 0, _overallSPoints);
        _overallBPoints = Mathf.Clamp(_overallBPoints, 0, _overallAPoints);
    }
}
