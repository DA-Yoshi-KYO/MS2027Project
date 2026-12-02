/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-11-28 | 初回作成
 * 2026-12-02 | エリアの制限時間を追加(吉田京志郎)
 * ================================================ */

using UnityEngine;

/// <summary>
/// ソロの、エリア1つ分のクリアタイム
/// ・クリアできなかったエリアも、この形で受け取る(isCleared を false にする)
/// ・seconds は、そのエリアにかかった秒数(未クリアのエリアの秒数の決め方は、渡す側が決める)
/// ・timeLimit は、そのエリアの制限時間(秒)。ランク(残した時間の割合)を決めるのに使う
/// ・CS_SoloAreaResult の areaTimes に、エリアの並び順で入れて渡す
/// </summary>
public readonly struct CS_SoloAreaTime
{
    private readonly bool _isCleared;
    private readonly float _seconds;
    private readonly float _timeLimit;

    /// <summary>そのエリアをクリアできたか</summary>
    public bool isCleared => _isCleared;

    /// <summary>そのエリアにかかった秒数</summary>
    public float seconds => _seconds;

    /// <summary>そのエリアの制限時間(秒)</summary>
    public float timeLimit => _timeLimit;

    public CS_SoloAreaTime(bool isCleared, float seconds, float timeLimit)
    {
        _isCleared = isCleared;
        _seconds = Mathf.Max(0f, seconds);
        _timeLimit = Mathf.Max(0f, timeLimit);
    }
}
