/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-11-28 | 初回作成
 * 2026-11-29 | 総合ランクの点数の境目を追加
 * 2026-12-02 | エリアのランクを、残り時間の割合で決めるように変更(吉田京志郎)
 * ================================================ */

using UnityEngine;

/// <summary>
/// ランクのしきい値(エリアごとの残り時間の割合と、総合の点数)を入れておく ScriptableObject
/// ・エリアは「制限時間のうち何割を残してクリアしたか」で S / A / B を決める(全エリア共通)。それより少なければC
///   仕様書「ゲームループ」各エリアのクリア報酬: 50%以上残せばS、40%ならA、30%ならB、それ以下ならC
/// ・総合は「エリアの点数の合計が何点以上ならS / A / B」を決められる。それより低ければC
/// ・Project 右クリック > Create > Result > Result Rank Settings
///   → DB_ResultRankSettings ができる
/// </summary>
[CreateAssetMenu(menuName = "Result/Result Rank Settings", fileName = "DB_ResultRankSettings")]
public sealed class CSO_ResultRankSettings : ScriptableObject
{
    // =========================================================
    // Inspector
    // =========================================================

    [Header("エリアのランク(制限時間のうち残した時間の割合。全エリア共通)")]
    [Tooltip("残した時間の割合がこれ以上ならS(0.5 = 50%)")]
    [Range(0f, 1f)]
    [SerializeField]
    private float _sRemainingRate = 0.5f;

    [Tooltip("残した時間の割合がこれ以上ならA(0.4 = 40%)")]
    [Range(0f, 1f)]
    [SerializeField]
    private float _aRemainingRate = 0.4f;

    [Tooltip("残した時間の割合がこれ以上ならB(0.3 = 30%)。これより少なければC")]
    [Range(0f, 1f)]
    [SerializeField]
    private float _bRemainingRate = 0.3f;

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

    /// <summary>エリアSに必要な、残した時間の割合(0〜1)</summary>
    public float sRemainingRate => _sRemainingRate;

    /// <summary>エリアAに必要な、残した時間の割合(0〜1)</summary>
    public float aRemainingRate => _aRemainingRate;

    /// <summary>エリアBに必要な、残した時間の割合(0〜1)</summary>
    public float bRemainingRate => _bRemainingRate;

    /// <summary>総合Sに必要な合計点</summary>
    public int overallSPoints => _overallSPoints;

    /// <summary>総合Aに必要な合計点</summary>
    public int overallAPoints => _overallAPoints;

    /// <summary>総合Bに必要な合計点</summary>
    public int overallBPoints => _overallBPoints;

    // =========================================================
    // Inspector値の補正
    // =========================================================

    private void OnValidate()
    {
        // エリアの割合は S ≧ A ≧ B の順になるように直す(Sが一番多く残さないと矛盾するため)
        _sRemainingRate = Mathf.Clamp01(_sRemainingRate);
        _aRemainingRate = Mathf.Clamp(_aRemainingRate, 0f, _sRemainingRate);
        _bRemainingRate = Mathf.Clamp(_bRemainingRate, 0f, _aRemainingRate);

        // 総合の点数は S ≧ A ≧ B ≧ 0 の順になるように直す
        _overallSPoints = Mathf.Max(0, _overallSPoints);
        _overallAPoints = Mathf.Clamp(_overallAPoints, 0, _overallSPoints);
        _overallBPoints = Mathf.Clamp(_overallBPoints, 0, _overallAPoints);
    }
}
