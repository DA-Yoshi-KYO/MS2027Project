using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/*
 * 巡回エディタのプレビュー(プレイせずにSceneビューで悪人を動かす)と、ルートの道の計算
 * ルート1本分の1周の流れ(移動・やること)を作り、時刻から悪人の位置と向きを求める
 *
 * 制作者：　中出峻輔
 */

// ========================================
/*
 * メモ
 * ・ポイントの間の道は、NavMeshで実際に通る道(NavMesh.CalculatePath)。通れない区間は直線で、isBlockedになる
 *   → Sceneビューでは通れない区間を赤い線で表示する
 * ・1周の流れはゲーム中(CS_VillainPatrolCrew)と同じ
 *   ポイント1から、回り方の順にポイントへ歩き(ルートの速さ)、着いたらやることを上から順に実行する
 *   見回し: 左右を1往復 / 向きを変える: CSO_VillainPatrolPattern.turnDuration秒かけて回る
 * ・1周が終わったら最初から繰り返す
 * ・付いてくる人は、先頭がそれまでに歩いた道(足跡)の上で、隊列の形の分だけ後ろ・横の位置に置く(ゲーム中と同じCS_VillainPatrolTrailの計算)
 *   歩き始める前は、ルートを1周してポイント1へ戻ってくる道を逆にたどった足跡を使う(ゲーム中に湧いた時と同じ並び)
 * ・犯罪実行役(EvaluateExecutor)
 *   蹴る・いじる: 実行役の位置で、実行役の向きのまま動かない
 *   運ぶ: 貨物の位置で拾う → 車へ歩く → 置く → 貨物へ戻る を繰り返す(ゲーム中のCS_VillainPatrolと同じ順)
 *   歩く速さ・拾う/置く時間は目安(ゲーム中は悪人のステータスとCS_VillainPatrolの値で決まる)
 */
// ========================================

public static class CSED_VillainPatrolPreview
{
    // ポイントの間の道1本分
    public class Leg
    {
        public Vector3[] corners;   // 通る点(最初のポイントから次のポイントまで)
        public bool isBlocked;      // NavMeshで通れない(直線で結んでいる)
        public float length;
    }

    // ある時刻の悪人の様子
    public struct Pose
    {
        public Vector3 position;
        public float yaw;        // 向き(度)
        public string label;     // していること(移動 / 停止 / 見回し / 向きを変える)
        public List<Vector3> trail;   // それまでに歩いた道(古い順)。付いてくる人の位置に使う。nullなら湧いた時の向きのまっすぐな足跡
    }

    private const float _seedTrailMargin = 2f;    // 歩き始める前の足跡を、一番後ろの人の距離よりどれだけ長くするか(m)
    private const int _keptCycles = 2;            // 足跡に入れておく、前の周の数(付いてくる人の距離に足りる分)
    private const float _carrySpeed = 1.5f;       // プレビューで運ぶ実行役が歩く速さ(m/秒。目安)
    private const float _carryActionTime = 1.5f;  // プレビューで拾う・置くのにかかる時間(秒。CS_VillainPatrolの初期値)

    private class Step
    {
        public float start;
        public float duration;
        public Leg leg;                                  // 移動の時
        public CSO_VillainPatrolPattern.Action action;   // やることの時
        public Vector3 position;                         // やることをする位置
        public float yaw;                                // やることを始めた時の向き
    }

    // fromからtoまでの道(NavMeshで通れなければ直線)
    public static Leg CalculateLeg(Vector3 from, Vector3 to)
    {
        Leg leg = new Leg();
        NavMeshPath path = new NavMeshPath();
        bool found = NavMesh.CalculatePath(from, to, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete;
        leg.corners = found ? path.corners : new[] { from, to };
        leg.isBlocked = !found;
        for (int i = 1; i < leg.corners.Length; i++)
        {
            leg.length += Vector3.Distance(leg.corners[i - 1], leg.corners[i]);
        }
        return leg;
    }

    // ポイントのワールド座標(NavMeshの上)
    public static Vector3[] GetPointPositions(CS_VillainPatrolRoute owner, CSO_VillainPatrolPattern.Route route)
    {
        Vector3[] positions = new Vector3[route.points.Count];
        for (int i = 0; i < positions.Length; i++)
        {
            positions[i] = owner.GetPointWorldPosition(route, i);
        }
        return positions;
    }

    // 時刻time(秒)の先頭の様子
    public static Pose Evaluate(CS_VillainPatrolRoute owner, CSO_VillainPatrolPattern.Route route, float time)
    {
        Vector3[] points = GetPointPositions(owner, route);
        float startYaw = owner.GetStartRotation(route).eulerAngles.y;
        if (points.Length == 0) return new Pose { position = owner.transform.position, yaw = startYaw, label = "" };

        List<Vector3> trail = CreateSeedTrail(route, points, startYaw);

        // 1周目は湧いた時の向きから始める。2周目からは、ポイント1へ戻ってきた向きから始める(ゲーム中と同じ)
        List<Step> steps = BuildSteps(route, points, startYaw, out float total, out float endYaw);
        if (total < 0.01f) return new Pose { position = points[0], yaw = startYaw, label = "", trail = trail };

        Pose pose;
        if (time < total)
        {
            AppendTraveled(trail, steps, time);
            pose = EvaluateSteps(steps, time);
        }
        else
        {
            AppendTraveled(trail, steps, total);
            List<Step> loopSteps = BuildSteps(route, points, endYaw, out float loopTotal, out _);
            float rest = time - total;
            int cycles = Mathf.FloorToInt(rest / loopTotal);
            float t = rest - cycles * loopTotal;
            for (int i = 0; i < Mathf.Min(cycles, _keptCycles); i++)
            {
                AppendTraveled(trail, loopSteps, loopTotal);
            }
            AppendTraveled(trail, loopSteps, t);
            pose = EvaluateSteps(loopSteps, t);
        }

        pose.trail = trail;
        return pose;
    }

    // 歩き始める前の足跡(ルートを1周してポイント1へ戻ってくる道を逆にたどる。ゲーム中と同じ)
    private static List<Vector3> CreateSeedTrail(CSO_VillainPatrolPattern.Route route, Vector3[] points, float yaw)
    {
        Vector3 forward = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
        return CS_VillainPatrolTrail.CreateSeed(points, route.GetOrder(), forward, route.formation.farthestDistance + _seedTrailMargin);
    }

    // 流れの時刻tまでに歩いた道を、足跡に足す
    private static void AppendTraveled(List<Vector3> trail, List<Step> steps, float t)
    {
        foreach (Step step in steps)
        {
            if (step.leg == null) continue;
            if (step.start >= t) return;

            Vector3[] corners = step.leg.corners;
            float rate = step.duration > 0f ? Mathf.Clamp01((t - step.start) / step.duration) : 1f;
            float distance = step.leg.length * rate;
            for (int i = 1; i < corners.Length; i++)
            {
                float segment = Vector3.Distance(corners[i - 1], corners[i]);
                if (distance >= segment)
                {
                    trail.Add(corners[i]);
                    distance -= segment;
                    continue;
                }

                trail.Add(Vector3.Lerp(corners[i - 1], corners[i], segment > 0f ? distance / segment : 1f));
                return;
            }
        }
    }

    // 流れの中の時刻tの様子
    private static Pose EvaluateSteps(List<Step> steps, float t)
    {
        foreach (Step step in steps)
        {
            if (t > step.start + step.duration) continue;

            float rate = step.duration > 0f ? Mathf.Clamp01((t - step.start) / step.duration) : 1f;
            return step.leg != null ? EvaluateMove(step, rate) : EvaluateAction(step, rate);
        }

        Step last = steps[steps.Count - 1];
        return last.leg != null ? EvaluateMove(last, 1f) : EvaluateAction(last, 1f);
    }

    // 先頭の様子(それまでに歩いた道)から、隊列のfollowerIndex番目の人の位置と向き(度。立っている所の道の進む向き)
    public static Vector3 GetFollowerPosition(CSO_VillainPatrolPattern.Route route, Pose leader, int followerIndex, out float yaw)
    {
        List<Vector3> trail = leader.trail ?? new List<Vector3> { leader.position - Quaternion.Euler(0f, leader.yaw, 0f) * Vector3.forward, leader.position };
        Vector3 position = CS_VillainPatrolTrail.GetFollowerPosition(trail, leader.position, route.formation, followerIndex, out Vector3 forward);
        yaw = forward.sqrMagnitude > 0f ? Quaternion.LookRotation(forward).eulerAngles.y : leader.yaw;
        return position;
    }

    // 1周分の流れを作る(ポイント1から回り、最後にポイント1へ歩いて戻るまで)
    // 周回: 最後のポイント → ポイント1 / 往復: ポイント2 → ポイント1 と戻る(戻った後のポイント1のやることは、次の周の最初に行う)
    // endYaw: ポイント1へ戻ってきた時の向き
    private static List<Step> BuildSteps(CSO_VillainPatrolPattern.Route route, Vector3[] points, float startYaw, out float total, out float endYaw)
    {
        List<Step> steps = new List<Step>();
        Vector3 position = points[0];
        float yaw = startYaw;
        total = 0f;

        foreach (int index in route.GetOrder())
        {
            AddMove(steps, route, ref position, points[index], ref yaw, ref total);

            foreach (CSO_VillainPatrolPattern.Action action in route.points[index].actions)
            {
                Step act = new Step { start = total, duration = action.duration, action = action, position = position, yaw = yaw };
                steps.Add(act);
                total += act.duration;
                if (action.type == CSE_VillainPatrolActionType.Turn) yaw += action.angle;
            }
        }

        AddMove(steps, route, ref position, points[0], ref yaw, ref total);
        endYaw = yaw;
        return steps;
    }

    // positionからtoまで歩く流れを足す(ほとんど動かない時は足さない)
    private static void AddMove(List<Step> steps, CSO_VillainPatrolPattern.Route route, ref Vector3 position, Vector3 to, ref float yaw, ref float total)
    {
        Leg leg = CalculateLeg(position, to);
        position = to;
        if (leg.length <= 0.01f) return;

        Step move = new Step { start = total, duration = leg.length / route.speed, leg = leg };
        steps.Add(move);
        total += move.duration;
        yaw = GetEndYaw(leg, yaw);
    }

    private static Pose EvaluateMove(Step step, float rate)
    {
        Vector3[] corners = step.leg.corners;
        float distance = step.leg.length * rate;
        for (int i = 1; i < corners.Length; i++)
        {
            float segment = Vector3.Distance(corners[i - 1], corners[i]);
            if (distance > segment && i < corners.Length - 1)
            {
                distance -= segment;
                continue;
            }

            float r = segment > 0f ? Mathf.Clamp01(distance / segment) : 1f;
            return new Pose
            {
                position = Vector3.Lerp(corners[i - 1], corners[i], r),
                yaw = GetYaw(corners[i] - corners[i - 1]),
                label = "移動",
            };
        }
        return new Pose { position = corners[corners.Length - 1], yaw = 0f, label = "移動" };
    }

    private static Pose EvaluateAction(Step step, float rate)
    {
        Pose pose = new Pose { position = step.position, yaw = step.yaw };
        switch (step.action.type)
        {
            case CSE_VillainPatrolActionType.Look:
                pose.yaw += Mathf.Sin(rate * Mathf.PI * 2f) * step.action.angle;
                pose.label = "見回し";
                break;
            case CSE_VillainPatrolActionType.Turn:
                pose.yaw += step.action.angle * rate;
                pose.label = "向きを変える";
                break;
            default:
                pose.label = "停止";
                break;
        }
        return pose;
    }

    // 時刻time(秒)の犯罪実行役の様子(labelは、していること)
    public static Pose EvaluateExecutor(CS_VillainPatrolRoute owner, int executorIndex, float time)
    {
        Vector3 cargo = owner.GetExecutorPosition(executorIndex);
        float yaw = owner.GetExecutorRotation(executorIndex).eulerAngles.y;
        CSE_VillainCrimeMotion motion = owner.GetExecutorMotion(executorIndex);
        if (motion != CSE_VillainCrimeMotion.Carry)
        {
            CSE_VillainCrimeAction action = motion == CSE_VillainCrimeMotion.Tamper ? CSE_VillainCrimeAction.Tamper
                : motion == CSE_VillainCrimeMotion.Guard ? CSE_VillainCrimeAction.None : CSE_VillainCrimeAction.Kick;
            return new Pose { position = cargo, yaw = yaw, label = CSED_VillainPatrolLabels.GetCrimeActionName(action) };
        }

        Vector3 car = owner.GetExecutorCarryPosition(executorIndex);
        Leg toCar = CalculateLeg(cargo, car);
        Leg toCargo = CalculateLeg(car, cargo);
        float walkToCar = toCar.length / _carrySpeed;
        float walkToCargo = toCargo.length / _carrySpeed;
        float cycle = _carryActionTime * 2f + walkToCar + walkToCargo;
        if (cycle <= 0f) return new Pose { position = cargo, yaw = yaw, label = "" };

        float t = time % cycle;
        if (t < _carryActionTime) return new Pose { position = cargo, yaw = yaw, label = "拾う" };
        t -= _carryActionTime;

        if (t < walkToCar) return WalkPose(toCar, t / walkToCar, "運ぶ");
        t -= walkToCar;

        float carYaw = GetEndYaw(toCar, yaw);
        if (t < _carryActionTime) return new Pose { position = car, yaw = carYaw, label = "置く" };
        t -= _carryActionTime;

        return walkToCargo > 0f ? WalkPose(toCargo, t / walkToCargo, "戻る") : new Pose { position = cargo, yaw = yaw, label = "" };
    }

    private static Pose WalkPose(Leg leg, float rate, string label)
    {
        Pose pose = EvaluateMove(new Step { leg = leg }, Mathf.Clamp01(rate));
        pose.label = label;
        return pose;
    }

    // 道の最後の向き(道が無ければ元の向き)
    private static float GetEndYaw(Leg leg, float fallback)
    {
        Vector3[] corners = leg.corners;
        for (int i = corners.Length - 1; i > 0; i--)
        {
            Vector3 direction = corners[i] - corners[i - 1];
            direction.y = 0f;
            if (direction.sqrMagnitude > 0.0001f) return GetYaw(direction);
        }
        return fallback;
    }

    private static float GetYaw(Vector3 direction)
    {
        direction.y = 0f;
        return direction.sqrMagnitude > 0f ? Quaternion.LookRotation(direction).eulerAngles.y : 0f;
    }
}
