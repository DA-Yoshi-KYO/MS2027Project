/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-11-29 | 初回作成
 * ================================================ */

using System;
using UnityEngine;

/// <summary>
/// 追跡している標的が、SA(SAポイントへの移動)を使っているかを調べるクラス(CS_PoliceVisionが使う)
/// 追跡中の標的がSAを使っている間は、警察は目で追い続けて、すぐには見失わない(追跡していない時は、今までどおり見つからない)
/// ・次のどれかに当てはまると「SA中」とする。当てはまらなくなっても、少しの間はSA中のままにする
///     SAやグラップルの速さで飛んでいる / ハイドポイントに隠れている / SAポイントの着く位置にいる
/// ・飛んでいるかは本人の画面でしか分からないので、サーバーでも分かる位置の変化(速さ)で判定する
/// </summary>
[Serializable]
public class CS_PoliceSAChase
{
    // 速さを調べる間隔(秒。毎フレームの位置の細かい揺れを、ならすため)
    private const float _speedSampleInterval = 0.1f;

    [SerializeField]
    [Tooltip("追跡中の標的がSAを使っている間、目で追い続けるか")]
    private bool _isEnabled = true;

    [SerializeField, Min(0f)]
    [Tooltip("SA中の標的を追える距離(m。高さ込み)。普段の発見視界の距離より遠くまで追う")]
    private float _trackDistance = 20.0f;

    [SerializeField, Min(0f)]
    [Tooltip("SA中の条件に当てはまらなくなってからも、SA中とする時間(秒。グラップルを放した後の落下などの分)")]
    private float _holdTime = 1.5f;

    [SerializeField, Min(0f)]
    [Tooltip("SA中の標的が物の陰に入っても、見失わない時間(秒。足場や柱に一瞬隠れるだけでは、見失わないようにする)")]
    private float _sightGraceTime = 1.5f;

    [SerializeField, Min(0f)]
    [Tooltip("この速さ(m/秒)以上で動いていたら、SAで飛んでいるとみなす(ダッシュより速く、SAより遅い値)")]
    private float _flySpeedMin = 18.0f;

    [SerializeField, Min(0f)]
    [Tooltip("この速さ(m/秒)を超える動きは、SAではない(奇襲の飛び込みや、瞬間移動)")]
    private float _flySpeedMax = 50.0f;

    [SerializeField, Min(0f)]
    [Tooltip("足元がSAポイントの着く位置からこの距離(m)以内なら、SAポイントにいるとみなす")]
    private float _standRadius = 1.5f;

    // 見ている標的と、その当たり判定・隠れる処理
    private Transform _target = null;
    private Collider _targetCollider = null;
    private CS_PlayerHide _targetHide = null;

    private Vector3 _samplePosition = Vector3.zero;
    private float _sampleTime = 0.0f;

    // SA中とする期限と、最後に視線が通った時刻
    private float _activeUntil = float.MinValue;
    private float _lastClearSightTime = float.MinValue;

    // SA中の標的を追える距離(m)
    public float trackDistance => _trackDistance;

    /// <summary>
    /// 追跡している標的を調べるメソッド(追跡していなければnullを渡す。毎フレーム呼ぶ)
    /// </summary>
    /// <param name="target">追跡している標的</param>
    public void Watch(Transform target)
    {
        if (target != _target) Begin(target);
        if (!_isEnabled || _target == null) return;

        bool isFlying = IsFlying();
        if (isFlying || (_targetHide != null && _targetHide.isHidden) || IsOnSAPoint()) _activeUntil = Time.time + _holdTime;
    }

    /// <summary>
    /// 見ている標的を、SA中の条件に当てはまらなくても、少しの間SA中とするメソッド(遠距離攻撃で距離を取っている間に使う)
    /// </summary>
    /// <param name="target">目で追い続ける標的</param>
    public void Extend(Transform target)
    {
        if (_isEnabled && target != null && target == _target) _activeUntil = Time.time + _holdTime;
    }

    /// <summary>
    /// 標的が追跡中で、SA中かを判定するメソッド
    /// </summary>
    /// <param name="target">調べる標的</param>
    /// <returns>SA中ならtrue</returns>
    public bool IsTracking(Transform target)
    {
        return _isEnabled && target != null && target == _target && Time.time <= _activeUntil;
    }

    /// <summary>
    /// SA中の標的を、視線が通っているかを踏まえて、見えていることにするかを判定するメソッド
    /// 視線が遮られても、少しの間は見えていることにする
    /// </summary>
    /// <param name="isSightClear">今、視線が通っているか</param>
    /// <returns>見えていることにするならtrue</returns>
    public bool KeepSight(bool isSightClear)
    {
        if (isSightClear) _lastClearSightTime = Time.time;
        return isSightClear || Time.time - _lastClearSightTime <= _sightGraceTime;
    }

    // 見る標的が変わった時の初期化
    private void Begin(Transform target)
    {
        _target = target;
        _targetCollider = target != null ? target.GetComponent<Collider>() : null;
        _targetHide = target != null ? target.GetComponent<CS_PlayerHide>() : null;
        _samplePosition = target != null ? target.position : Vector3.zero;
        _sampleTime = Time.time;
        _activeUntil = float.MinValue;
        _lastClearSightTime = Time.time;     // 追跡し始めた時は、見えている
    }

    // 一定の間隔の位置の変化から、SAの速さで飛んでいるかを判定する
    private bool IsFlying()
    {
        float elapsed = Time.time - _sampleTime;
        if (elapsed < _speedSampleInterval) return false;

        float speed = Vector3.Distance(_target.position, _samplePosition) / elapsed;
        _samplePosition = _target.position;
        _sampleTime = Time.time;
        return speed >= _flySpeedMin && speed <= _flySpeedMax;
    }

    // 足元が、どれかのSAポイントの着く位置にあるか
    private bool IsOnSAPoint()
    {
        Vector3 feet = _target.position;
        if (_targetCollider != null) feet.y = _targetCollider.bounds.min.y;

        foreach (CS_SAPoint point in CS_SAPoint.activePoints)
        {
            if (point != null && (point.standPosition - feet).sqrMagnitude <= _standRadius * _standRadius) return true;
        }
        return false;
    }
}
