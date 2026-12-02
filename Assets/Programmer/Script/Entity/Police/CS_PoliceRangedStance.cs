/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-11-29 | 初回作成
 * ================================================ */

using System;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 追跡中の遠距離攻撃の立ち回りを決めるクラス(CS_PoliceBrainが使う)
/// ・標的が警察の行けない場所(SAポイントの上・足場の上など)にいる状態が続いたら、遠距離攻撃に切り替える
///   行ける場所に戻った状態が続いたら、近距離攻撃に戻す
/// ・遠距離攻撃の間は、標的から一定の距離を保ち、撃てる(視線が通る)位置へ移動する
///   一定の距離では視線が通らない時は、少し離れた位置も探す(高い足場の上は、離れた方が見えやすい)
/// </summary>
[Serializable]
public class CS_PoliceRangedStance
{
    // 警察の足元の、歩ける場所(NavMesh)を探す距離・立つ位置の候補の周りで歩ける場所を探す距離
    private const float _selfSampleDistance = 2.5f;
    private const float _spotSampleDistance = 1.5f;

    // 立つ位置に、この距離まで近づいたら着いたとする・他の警察とは、この距離以上離れた位置を選ぶ
    private const float _spotArriveDistance = 1.2f;
    private const float _spotSpacing = 1.5f;

    // 立つ位置の候補の向き(今いる側からの角度。小さいほど優先)と、保つ距離から更に離れる距離
    private static readonly float[] _angleOffsets = { 0f, 30f, -30f, 60f, -60f, 90f, -90f, 135f, -135f, 180f };
    private static readonly float[] _extraDistances = { 0f, 3f, 6f };

    [SerializeField]
    [Tooltip("標的が行けない場所にいる時に、遠距離攻撃を使うか")]
    private bool _isEnabled = true;

    [SerializeField, Min(0f)]
    [Tooltip("行けない場所にいる(行ける場所に戻った)状態がこの時間続いたら、攻撃を切り替える(秒。ジャンプなどで切り替わらないようにする)")]
    private float _switchDelay = 0.5f;

    [SerializeField, Min(0f)]
    [Tooltip("標的の足元が、歩ける場所からこの高さ(m)以内なら、行ける場所とする")]
    private float _reachHeight = 1.2f;

    [SerializeField, Min(1f)]
    [Tooltip("遠距離攻撃の間に保つ、標的との水平距離(m)")]
    private float _keepDistance = 7.0f;

    [SerializeField, Min(0.1f)]
    [Tooltip("保つ距離のずれをこの幅(m)まで許して、その場に留まる")]
    private float _keepTolerance = 1.5f;

    private Transform _target = null;
    private Collider _targetCollider = null;
    private bool _isActive = false;

    // 攻撃を切り替える条件が続き始めた時刻(続いていなければ負の値)
    private float _changeStartTime = -1.0f;

    // 向かっている、撃つ位置
    private bool _hasSpot = false;
    private Vector3 _spot = Vector3.zero;

    // 経路を調べる際に使い回す(インスタンスは最初に使う時に作る)
    private NavMeshPath _path = null;

    // 遠距離攻撃の立ち回りをしているか
    public bool isActive => _isActive;

    // 向かっている撃つ位置(無ければnull。他の警察が同じ位置を選ばないようにするのに使う)
    public Vector3? spot => _isActive && _hasSpot ? _spot : (Vector3?)null;

    /// <summary>
    /// 立ち回りを最初の状態(近距離攻撃)に戻すメソッド(追跡を始める時に呼ぶ)
    /// </summary>
    public void Reset()
    {
        _target = null;
        _targetCollider = null;
        _isActive = false;
        _hasSpot = false;
        _changeStartTime = -1.0f;
    }

    /// <summary>
    /// 標的の場所に合わせて、遠距離攻撃の立ち回りをするかを更新するメソッド(追跡の判断のたびに呼ぶ)
    /// </summary>
    /// <param name="self">自分(警察)の位置</param>
    /// <param name="target">追っている標的</param>
    /// <param name="meleeRange">近距離攻撃の射程(水平距離)</param>
    /// <returns>遠距離攻撃の立ち回りをするならtrue</returns>
    public bool UpdateStance(Vector3 self, Transform target, float meleeRange)
    {
        if (target != _target)
        {
            Reset();
            _target = target;
            _targetCollider = target.GetComponent<Collider>();
        }

        bool isOutOfReach = _isEnabled && !CanReach(self, meleeRange);
        if (isOutOfReach == _isActive)
        {
            _changeStartTime = -1.0f;
            return _isActive;
        }

        if (_changeStartTime < 0.0f) _changeStartTime = Time.time;
        if (Time.time - _changeStartTime < _switchDelay) return _isActive;

        _isActive = isOutOfReach;
        _hasSpot = false;
        _changeStartTime = -1.0f;
        return _isActive;
    }

    /// <summary>
    /// 警察が歩いて、標的に近距離攻撃が届く位置まで行けるかを判定するメソッド
    /// </summary>
    private bool CanReach(Vector3 self, float meleeRange)
    {
        // 自分がNavMeshの外にいる時は、判定できないので、行けることにする(今までの動きのまま)
        if (!NavMesh.SamplePosition(self, out NavMeshHit selfHit, _selfSampleDistance, NavMesh.AllAreas)) return true;

        Vector3 feet = _target.position;
        if (_targetCollider != null) feet.y = _targetCollider.bounds.min.y;

        float sampleDistance = Mathf.Sqrt(meleeRange * meleeRange + _reachHeight * _reachHeight);
        if (!NavMesh.SamplePosition(feet, out NavMeshHit targetHit, sampleDistance, NavMesh.AllAreas)) return false;
        if (Mathf.Abs(targetHit.position.y - feet.y) > _reachHeight) return false;
        if (GetFlatDistance(targetHit.position, feet) > meleeRange) return false;

        // 足場の上にNavMeshがあっても、道がつながっていなければ行けない
        return HasPath(selfHit.position, targetHit.position);
    }

    /// <summary>
    /// 遠距離攻撃の間の移動先と、今撃ってよいかを求めるメソッド
    /// </summary>
    /// <param name="self">自分(警察)</param>
    /// <param name="attack">自分の攻撃(撃てる位置かを調べる)</param>
    /// <param name="canShoot">今の位置で撃ち始めてよいか(距離を取り直している間は撃たない)</param>
    /// <returns>移動先</returns>
    public Vector3 GetDestination(CS_PoliceBrain self, CS_PoliceAttack attack, out bool canShoot)
    {
        Vector3 position = self.transform.position;
        canShoot = true;
        if (!NavMesh.SamplePosition(position, out NavMeshHit selfHit, _selfSampleDistance, NavMesh.AllAreas)) return position;

        // 保つ距離にいて撃てるなら、その場に留まる
        float distance = GetFlatDistance(position, _target.position);
        bool canAimHere = attack.TryGetAimPoint(position, _target, out _);
        if (canAimHere && Mathf.Abs(distance - _keepDistance) <= _keepTolerance)
        {
            _hasSpot = false;
            return selfHit.position;
        }

        // 向かっている位置が使えなくなっていたら(標的が動いたなど)、選び直す
        float bodyHeight = position.y - selfHit.position.y;
        if (_hasSpot && !IsGoodSpot(_spot, bodyHeight, attack)) _hasSpot = false;
        if (!_hasSpot) _hasSpot = TryFindSpot(self, selfHit.position, bodyHeight, attack, out _spot);

        if (_hasSpot)
        {
            // 着いて撃てるようになるまでは、撃たずに移動する
            canShoot = canAimHere && GetFlatDistance(position, _spot) <= _spotArriveDistance;
            return canShoot ? selfHit.position : _spot;
        }

        // 良い位置が無い(追い詰められた・狭い)時は、撃てるならその場から撃つ。遠すぎる時は近づく
        if (distance <= _keepDistance + _keepTolerance) return selfHit.position;
        return new Vector3(_target.position.x, selfHit.position.y, _target.position.z);
    }

    // 撃つ位置として使えるか(標的に近すぎず・離れすぎず、そこから撃てる)
    private bool IsGoodSpot(Vector3 spotPosition, float bodyHeight, CS_PoliceAttack attack)
    {
        float distance = GetFlatDistance(spotPosition, _target.position);
        float maxDistance = _keepDistance + _extraDistances[_extraDistances.Length - 1] + _keepTolerance;
        if (distance < _keepDistance - _keepTolerance || distance > maxDistance) return false;

        return attack.TryGetAimPoint(spotPosition + Vector3.up * bodyHeight, _target, out _);
    }

    // 今いる側に近い向きから順に、歩いて行けて撃てる位置を探す
    private bool TryFindSpot(CS_PoliceBrain self, Vector3 selfNavPosition, float bodyHeight, CS_PoliceAttack attack, out Vector3 found)
    {
        Vector3 away = selfNavPosition - _target.position;
        away.y = 0.0f;
        if (away.sqrMagnitude < 0.01f) away = -self.transform.forward;
        away.y = 0.0f;
        away.Normalize();

        Vector3 center = new Vector3(_target.position.x, selfNavPosition.y, _target.position.z);
        foreach (float angle in _angleOffsets)
        {
            Vector3 direction = Quaternion.AngleAxis(angle, Vector3.up) * away;
            foreach (float extra in _extraDistances)
            {
                Vector3 candidate = center + direction * (_keepDistance + extra);
                if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, _spotSampleDistance, NavMesh.AllAreas)) continue;
                if (IsTaken(self, hit.position) || !IsGoodSpot(hit.position, bodyHeight, attack)) continue;
                if (!HasPath(selfNavPosition, hit.position)) continue;

                found = hit.position;
                return true;
            }
        }

        found = Vector3.zero;
        return false;
    }

    // 他の警察がいる・向かっている位置か(同じ位置を目指すと、押し合って詰まる)
    private static bool IsTaken(CS_PoliceBrain self, Vector3 position)
    {
        foreach (CS_PoliceBrain other in CS_PoliceBrain.activeBrains)
        {
            if (other == null || other == self) continue;
            if (IsClose(other.transform.position, position)) return true;
            if (other.rangedSpot.HasValue && IsClose(other.rangedSpot.Value, position)) return true;
        }
        return false;
    }

    // 立つ位置が重なるほど近いか(高さが違う階は別の位置とする)
    private static bool IsClose(Vector3 a, Vector3 b)
    {
        return Mathf.Abs(a.y - b.y) < 2.0f && GetFlatDistance(a, b) < _spotSpacing;
    }

    // 歩いて行ける道がつながっているか
    private bool HasPath(Vector3 from, Vector3 to)
    {
        if (_path == null) _path = new NavMeshPath();
        return NavMesh.CalculatePath(from, to, NavMesh.AllAreas, _path) && _path.status == NavMeshPathStatus.PathComplete;
    }

    private static float GetFlatDistance(Vector3 a, Vector3 b)
    {
        float x = a.x - b.x;
        float z = a.z - b.z;
        return Mathf.Sqrt(x * x + z * z);
    }
}
