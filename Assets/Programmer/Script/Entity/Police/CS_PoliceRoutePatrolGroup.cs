/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-07 | 初回作成
 * 2026-12-07 | 道路に出る所の前で、決めた時間だけ立ち止まって見回してから、先へ歩くようにした
 * ================================================ */

using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// プレイヤーの行く先で道路に出る所を、通りかかる巡回の警察のまとまり(CS_PoliceRoutePatrolが出す)
/// ・道路に出る所の前(立ち止まる場所。2人目以降は、1人目の後ろに並ぶ)まで、巡回の速さで歩く
/// ・着いたら、決めた時間だけ立ち止まり、見回す(決めた向きを順に向く)。プレイヤーは、隠れる・待つ、などで、やり過ごす
/// ・立ち止まり終えたら、道路に沿って先の点まで歩き、歩き終えたら、消える演出のあとに消える(帰還)
/// ・途中でプレイヤーを見つけた・怪しんだ時の動きは、いつもの警察と同じ(CS_PoliceBrainが行う)
///   追跡・探索などで道を外れた後は、道へは戻らずに帰還する
/// ・決められた時間を過ぎても歩き終えていなければ、帰還する
/// 向きを変えるのは、毎フレーム呼ぶUpdateLook(CS_PoliceRoutePatrolが呼ぶ)で行う(警察の判断は0.2秒ごとのため)
/// 巡回のグループ(CS_PoliceSquad)ではないので、周りの警察の数の管理(出現範囲)には入らない
/// </summary>
public class CS_PoliceRoutePatrolGroup : IPoliceGroup
{
    // メンバーが見つけた標的を、見えなくなってからも共有し続ける時間(秒)
    private const float _shareDuration = 0.5f;

    // 道の点に、この距離(m)まで近づいたら、次の点へ向かう(点で止まらないように)
    private const float _passPointDistance = 1.0f;

    // 立ち止まる場所に、この距離(m)まで近づいたら、立ち止まり始める
    private const float _waitArriveDistance = 0.6f;

    // 待機の判断(MoveIdle)がこの時間(秒)より空いたら、追跡などで道を外れたとみなす(判断は0.2秒ごと)
    private const float _interruptedGap = 0.6f;

    /// <summary>
    /// メンバーの今の動き
    /// </summary>
    private enum Phase
    {
        GoToWait,   // 立ち止まる場所へ歩いている
        Waiting,    // 立ち止まって見回している
        Walking,    // 先の点へ歩いている
        Returning,  // 帰還中(消える演出中)
    }

    /// <summary>
    /// メンバー1人の、進み具合
    /// </summary>
    private class MemberState
    {
        public Phase phase = Phase.GoToWait;
        public Vector3 waitPoint = Vector3.zero;
        public float waitEndTime = 0.0f;
        public int pointIndex = 0;
        public float lastIdleTime = -1.0f;
        public CS_PoliceMove move = null;
    }

    // 立ち止まり終えた後に歩く道(ワールド座標の点を順に)
    private readonly List<Vector3> _route = null;

    // 1人目・2人目…が立ち止まる場所(人数より少なければ、最後の場所を使う)
    private readonly List<Vector3> _waitPoints = null;

    // 立ち止まる時間(秒)と、その間に順に向く向き(水平。長さ1)
    private readonly float _waitDuration = 0.0f;
    private readonly Vector3[] _lookDirections = null;

    // これを過ぎたら帰還する時刻
    private readonly float _endTime = 0.0f;

    private readonly Dictionary<CS_PoliceBrain, MemberState> _members = new Dictionary<CS_PoliceBrain, MemberState>();
    private readonly CS_PoliceSharedTarget _sharedTarget = new CS_PoliceSharedTarget(_shareDuration);

    /// <summary>
    /// メンバーが全員消えたか
    /// </summary>
    public bool isFinished
    {
        get
        {
            foreach (CS_PoliceBrain member in _members.Keys)
            {
                if (member != null) return false;
            }
            return true;
        }
    }

    /// <summary>
    /// コンストラクタ
    /// </summary>
    /// <param name="waitPoints">1人目・2人目…が立ち止まる場所(1つ以上)</param>
    /// <param name="waitDuration">立ち止まる時間(秒)</param>
    /// <param name="lookDirections">立ち止まっている間に、順に向く向き(水平。空なら向きを変えない)</param>
    /// <param name="route">立ち止まり終えた後に歩く道(ワールド座標の点を順に。空なら、すぐ帰還する)</param>
    /// <param name="lifetime">帰還するまでの時間の上限(秒)</param>
    public CS_PoliceRoutePatrolGroup(List<Vector3> waitPoints, float waitDuration, Vector3[] lookDirections, List<Vector3> route, float lifetime)
    {
        _waitPoints = new List<Vector3>(waitPoints);
        _waitDuration = Mathf.Max(0.0f, waitDuration);
        _lookDirections = lookDirections ?? new Vector3[0];
        _route = new List<Vector3>(route);
        _endTime = Time.time + lifetime;
    }

    /// <summary>
    /// 出したメンバーを加えるメソッド(加えた順に、立ち止まる場所を割り当てる)
    /// </summary>
    public void AddMember(CS_PoliceBrain member)
    {
        if (member == null || _members.ContainsKey(member)) return;

        int slot = Mathf.Min(_members.Count, _waitPoints.Count - 1);
        _members.Add(member, new MemberState { waitPoint = _waitPoints[Mathf.Max(0, slot)] });
    }

    public void ReportTarget(Transform target, int priority)
    {
        _sharedTarget.Report(target, priority);
    }

    public Transform GetSharedTarget(out int priority)
    {
        return _sharedTarget.Get(out priority);
    }

    /// <summary>
    /// 追う標的も指示も無い時の行動をさせるメソッド(立ち止まる場所へ歩き、見回し、先へ歩く。道を外れた後は帰還する)
    /// </summary>
    public CSE_PoliceMoveState MoveIdle(CS_PoliceBrain member, CS_PoliceMove move)
    {
        if (!_members.TryGetValue(member, out MemberState state))
        {
            state = new MemberState { waitPoint = _waitPoints.Count > 0 ? _waitPoints[_waitPoints.Count - 1] : member.transform.position };
            _members.Add(member, state);
        }

        state.move = move;
        bool isInterrupted = state.lastIdleTime >= 0.0f && Time.time - state.lastIdleTime > _interruptedGap;
        state.lastIdleTime = Time.time;
        if (state.phase == Phase.Returning) return CSE_PoliceMoveState.Patrol;
        if (isInterrupted || Time.time >= _endTime)
        {
            Return(member, state);
            return CSE_PoliceMoveState.Patrol;
        }

        switch (state.phase)
        {
            case Phase.GoToWait:
                move.SetDestination(state.waitPoint, CSE_PoliceMoveState.Patrol);
                if (move.IsNearDestination(_waitArriveDistance))
                {
                    state.phase = Phase.Waiting;
                    state.waitEndTime = Time.time + _waitDuration;
                }
                break;

            case Phase.Waiting:
                // 立ち止まる場所を目的地のままにして、その場に止まっておく
                move.SetDestination(state.waitPoint, CSE_PoliceMoveState.Patrol);
                if (Time.time >= state.waitEndTime) state.phase = Phase.Walking;
                break;
        }

        if (state.phase == Phase.Walking) UpdateWalking(member, state, move);
        return CSE_PoliceMoveState.Patrol;
    }

    /// <summary>
    /// 立ち止まっているメンバーを、見回す向きへ少しずつ向けるメソッド(サーバー・オフラインで毎フレーム呼ぶこと)
    /// </summary>
    public void UpdateLook()
    {
        if (_lookDirections.Length == 0 || _waitDuration <= 0.0f) return;

        foreach (KeyValuePair<CS_PoliceBrain, MemberState> pair in _members)
        {
            MemberState state = pair.Value;
            if (pair.Key == null || state.move == null || state.phase != Phase.Waiting) continue;

            // 追跡などで判断が止まっている間は、向きを変えない(警察自身が向きを決める)
            if (Time.time - state.lastIdleTime > _interruptedGap) continue;

            // 立ち止まっている時間を、向きの数で等分して、順に向く
            float rate = Mathf.Clamp01(1.0f - (state.waitEndTime - Time.time) / _waitDuration);
            int index = Mathf.Min(Mathf.FloorToInt(rate * _lookDirections.Length), _lookDirections.Length - 1);
            state.move.TurnTowards(pair.Key.transform.position + _lookDirections[index]);
        }
    }

    /// <summary>
    /// 巡回ルートを直接目指す先頭のメンバーかを判定するメソッド(巡回ルートが無いので、常にfalse)
    /// </summary>
    public bool IsLeader(CS_PoliceBrain member)
    {
        return false;
    }

    /// <summary>
    /// 異常事態(詰まりなど)になったメンバーを消すメソッド(出し直さない)
    /// </summary>
    public void RequestRespawn(CS_PoliceBrain member)
    {
        if (_members.TryGetValue(member, out MemberState state)) state.phase = Phase.Returning;
        CS_PoliceSpawnUtility.Despawn(member.gameObject);
    }

    // 立ち止まり終えた後、先の点へ順に歩く(歩き終えたら帰還する)
    private void UpdateWalking(CS_PoliceBrain member, MemberState state, CS_PoliceMove move)
    {
        if (state.pointIndex >= _route.Count)
        {
            Return(member, state);
            return;
        }

        move.SetDestination(_route[state.pointIndex], CSE_PoliceMoveState.Patrol);
        if (!move.IsNearDestination(_passPointDistance)) return;

        state.pointIndex++;
        if (state.pointIndex >= _route.Count)
        {
            Return(member, state);
            return;
        }
        move.SetDestination(_route[state.pointIndex], CSE_PoliceMoveState.Patrol);
    }

    // 帰還(消える演出のあとに消える)を始める
    private static void Return(CS_PoliceBrain member, MemberState state)
    {
        if (state.phase == Phase.Returning) return;

        state.phase = Phase.Returning;
        if (member.TryGetComponent(out CS_PoliceFadeOut fadeOut))
        {
            fadeOut.StartFadeOut();
            return;
        }

        CS_PoliceSpawnUtility.Despawn(member.gameObject);
    }
}
