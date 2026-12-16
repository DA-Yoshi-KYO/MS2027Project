using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/*
 * 悪人のAnimator Controller(VillainAnimator)に、足りないState(攻撃・被弾・吹き飛び・死亡・犯罪)を追加するエディタ拡張
 * Tools/Villain/足りないStateを追加 から実行する
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・今あるStateは変えない(調整した値を戻さない)。無いStateだけを作る
 *   作り直したい時は、AnimatorウィンドウでそのStateを消してから実行する
 * ・パラメータ名はCS_VillainAnimatorParams、動かし方はCS_VillainVisualを参照
 * ・遷移の決まり
 *   死亡     : Deadの間。どの状態からでも移り、最後の姿勢で止まる。ただし吹き飛び中(Blowing)は移らない
 *              (奇襲で倒された時は、消えるまでBlowingのままなので、吹き飛びの倒れた姿勢で止まる)
 *   吹き飛び : CS_VillainVisualが直接再生する(animator.Play)。Blowingがfalseになったら移動へ戻る
 *   それ以外 : 倒れた後・吹き飛び中は移らない
 * ・拾う・置くは、実際に動作する時間(CS_VillainPatrolのpickUpTime・putDownTime)に収まるよう、作る時に再生速度を合わせる
 * ・待機(Idle)は移動のブレンドツリーに入れず、別のStateにする
 *   ブレンドツリーは混ぜているモーション全部の再生速度を平均して全体の速さを決めるため、
 *   ツリーに入れると、待機の再生速度を変えた時に巡回・追跡の歩く速さまで変わってしまう
 *   Speedが_idleSpeedより遅ければ待機、速ければ移動。動作の後も、止まっていれば待機・動いていれば移動へ戻る
 *   移動のツリーの中心(0, 0)には、前への歩きと同じモーションを置く(止まりかけでも待機が混ざらないように)
 */
// ========================================

public static class CSED_VillainAnimatorSetup
{
    public const string controllerPath = "Assets/Programmer/PlaceholderAsset/Generated/Villain/VillainAnimator.controller";
    public const string prefabPath = "Assets/Programmer/Prefab/Entity/Villain/Villain.prefab";
    public const string motionFolder = "Assets/Designer/Motion/Villan";

    public const string locomotion = "Locomotion";
    public const string idle = "Idle";
    public const string death = "Death";
    public const string charge = "Charge";
    public const string attack = "Attack";
    public const string hit = "Hit";
    public const string blow = CS_VillainAnimatorParams.blowState;
    public const string crimeKick = "Crime_Kick";
    public const string crimeTamper = "Crime_Tamper";
    public const string crimePickUp = "Crime_PickUp";
    public const string crimePutDown = "Crime_PutDown";

    // ウィンドウに並べる順番
    public static readonly string[] stateNames =
    {
        idle, charge, attack, hit, blow, death, crimeKick, crimeTamper, crimePickUp, crimePutDown,
    };

    private const float _transitionTime = 0.1f;
    private const float _hitExitTime = 0.5f;   // 被弾のモーションをどこまで見せて移動へ戻るか(0〜1)
    private const float _idleSpeed = 0.1f;     // Speedがこれより遅ければ待機にする
    private const float _idleTransitionTime = 0.2f;

    [MenuItem("Tools/Villain/足りないStateを追加")]
    public static void AddMissingStates()
    {
        AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
        if (controller == null)
        {
            Debug.LogError("CSED_VillainAnimatorSetup: Animator Controllerが見つかりません: " + controllerPath);
            return;
        }

        AnimatorStateMachine machine = controller.layers[0].stateMachine;
        AnimatorState move = FindState(controller, locomotion);
        if (move == null)
        {
            Debug.LogError("CSED_VillainAnimatorSetup: 移動のState(Locomotion)が見つかりません");
            return;
        }

        int count = machine.states.Length;
        AddDeath(machine);
        AddAttack(machine, move);
        AddHit(machine, move);
        AddBlow(machine, move);
        AddCrime(machine, move, crimeKick, CSE_VillainCrimeAction.Kick, "Anm_Villan_Kick", null);
        AddCrime(machine, move, crimeTamper, CSE_VillainCrimeAction.Tamper, "Anm_Villan_Tamper", null);
        AddCrime(machine, move, crimePickUp, CSE_VillainCrimeAction.PickUp, "Anm_Villan_PickUp", "_pickUpTime");
        AddCrime(machine, move, crimePutDown, CSE_VillainCrimeAction.PutDown, "Anm_Villan_PickUp", "_putDownTime");
        AddIdle(controller, machine, move);

        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssetIfDirty(controller);
        Debug.Log($"CSED_VillainAnimatorSetup: Stateを{machine.states.Length - count}個追加しました");
    }

    public static AnimatorState FindState(AnimatorController controller, string stateName)
    {
        foreach (ChildAnimatorState child in controller.layers[0].stateMachine.states)
        {
            if (child.state.name == stateName) return child.state;
        }
        return null;
    }

    // どの状態からでもstateへ移る遷移(無ければnull)
    public static AnimatorStateTransition FindEnterTransition(AnimatorController controller, AnimatorState state)
    {
        foreach (AnimatorStateTransition transition in controller.layers[0].stateMachine.anyStateTransitions)
        {
            if (transition.destinationState == state) return transition;
        }
        return null;
    }

    public static AnimationClip LoadClip(string fbxPath)
    {
        foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
        {
            if (asset is AnimationClip clip && !clip.name.StartsWith("__preview__")) return clip;
        }

        Debug.LogError("CSED_VillainAnimatorSetup: モーションが見つかりません: " + fbxPath);
        return null;
    }

    private static void AddDeath(AnimatorStateMachine machine)
    {
        AnimatorState state = CreateState(machine, death, "Anm_Villan_Dying", new Vector3(330f, 320f));
        if (state == null) return;

        AnimatorStateTransition enter = machine.AddAnyStateTransition(state);
        Setup(enter);
        enter.AddCondition(AnimatorConditionMode.If, 0f, CS_VillainAnimatorParams.dead);
        enter.AddCondition(AnimatorConditionMode.IfNot, 0f, CS_VillainAnimatorParams.blowing);
    }

    // 溜めと攻撃は同じモーションを使い、再生位置はCS_VillainVisualがAttackTimeで決める
    private static void AddAttack(AnimatorStateMachine machine, AnimatorState move)
    {
        AnimatorState chargeState = CreateState(machine, charge, "Anm_Villan_Attack", new Vector3(600f, -120f));
        if (chargeState != null)
        {
            UseAttackTime(chargeState);
            AddEnter(machine, chargeState, AnimatorConditionMode.If, 0f, CS_VillainAnimatorParams.charging);
            AnimatorStateTransition exit = AddExit(chargeState, move);
            exit.AddCondition(AnimatorConditionMode.IfNot, 0f, CS_VillainAnimatorParams.charging);
            exit.AddCondition(AnimatorConditionMode.IfNot, 0f, CS_VillainAnimatorParams.attacking);
        }

        AnimatorState attackState = CreateState(machine, attack, "Anm_Villan_Attack", new Vector3(600f, -60f));
        if (attackState == null) return;

        UseAttackTime(attackState);
        AddEnter(machine, attackState, AnimatorConditionMode.If, 0f, CS_VillainAnimatorParams.attacking);
        AddExit(attackState, move).AddCondition(AnimatorConditionMode.IfNot, 0f, CS_VillainAnimatorParams.attacking);
    }

    private static void AddHit(AnimatorStateMachine machine, AnimatorState move)
    {
        AnimatorState state = CreateState(machine, hit, "Anm_Villan_Damage", new Vector3(600f, 0f));
        if (state == null) return;

        // 続けて受けたら、最初から再生し直す
        AddEnter(machine, state, AnimatorConditionMode.If, 0f, CS_VillainAnimatorParams.hit).canTransitionToSelf = true;
        AnimatorStateTransition exit = AddExit(state, move);
        exit.hasExitTime = true;
        exit.exitTime = _hitExitTime;
    }

    private static void AddBlow(AnimatorStateMachine machine, AnimatorState move)
    {
        AnimatorState state = CreateState(machine, blow, "Anm_Villan_Blow", new Vector3(600f, 60f));
        if (state == null) return;

        // 倒されていなければ、移動へ戻る
        AnimatorStateTransition exit = AddExit(state, move);
        exit.AddCondition(AnimatorConditionMode.IfNot, 0f, CS_VillainAnimatorParams.blowing);
        exit.AddCondition(AnimatorConditionMode.IfNot, 0f, CS_VillainAnimatorParams.dead);
    }

    // durationField: 動作の時間を決めているCS_VillainPatrolの項目(nullなら再生速度を合わせない)
    private static void AddCrime(AnimatorStateMachine machine, AnimatorState move, string stateName,
        CSE_VillainCrimeAction action, string motionName, string durationField)
    {
        AnimatorState state = CreateState(machine, stateName, motionName, new Vector3(600f, 60f + 60f * (int)action));
        if (state == null) return;

        AddEnter(machine, state, AnimatorConditionMode.Equals, (int)action, CS_VillainAnimatorParams.crimeAction);
        AddExit(state, move).AddCondition(AnimatorConditionMode.NotEqual, (int)action, CS_VillainAnimatorParams.crimeAction);

        if (durationField == null || state.motion == null) return;

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        CS_VillainPatrol patrol = prefab != null ? prefab.GetComponent<CS_VillainPatrol>() : null;
        SerializedProperty duration = patrol != null ? new SerializedObject(patrol).FindProperty(durationField) : null;
        if (duration != null && duration.floatValue > 0f) state.speed = state.motion.averageDuration / duration.floatValue;
    }

    // 待機を移動のブレンドツリーから出して、別のStateにする
    // あわせて、動作から移動へ戻る遷移を、止まっていれば待機へ戻るようにする(後から足した動作にも効くよう、毎回確かめる)
    private static void AddIdle(AnimatorController controller, AnimatorStateMachine machine, AnimatorState move)
    {
        AnimatorState idleState = FindState(controller, idle);
        if (idleState == null)
        {
            idleState = CreateIdle(machine, move);
            if (idleState == null) return;
        }

        foreach (ChildAnimatorState child in machine.states)
        {
            AnimatorState state = child.state;
            if (state == move || state == idleState) continue;

            foreach (AnimatorStateTransition exit in state.transitions)
            {
                if (exit.destinationState != move || HasCondition(exit, CS_VillainAnimatorParams.speed)) continue;

                AnimatorStateTransition toIdle = state.AddTransition(idleState);
                toIdle.hasExitTime = exit.hasExitTime;
                toIdle.exitTime = exit.exitTime;
                toIdle.hasFixedDuration = exit.hasFixedDuration;
                toIdle.duration = exit.duration;
                toIdle.offset = exit.offset;
                toIdle.interruptionSource = exit.interruptionSource;
                toIdle.canTransitionToSelf = exit.canTransitionToSelf;
                foreach (AnimatorCondition condition in exit.conditions) toIdle.AddCondition(condition.mode, condition.threshold, condition.parameter);
                toIdle.AddCondition(AnimatorConditionMode.Less, _idleSpeed, CS_VillainAnimatorParams.speed);
                exit.AddCondition(AnimatorConditionMode.Greater, _idleSpeed, CS_VillainAnimatorParams.speed);
            }
        }
    }

    private static AnimatorState CreateIdle(AnimatorStateMachine machine, AnimatorState move)
    {
        if (!(move.motion is BlendTree tree))
        {
            Debug.LogError("CSED_VillainAnimatorSetup: 移動(Locomotion)がブレンドツリーではありません");
            return null;
        }

        ChildMotion[] children = tree.children;
        int center = FindCenter(children);
        int walk = FindForwardWalk(children);
        if (center < 0 || walk < 0)
        {
            Debug.LogError("CSED_VillainAnimatorSetup: 移動のブレンドツリーに、待機(0, 0)か前への歩きが見つかりません");
            return null;
        }

        AnimatorState state = machine.AddState(idle, new Vector3(330f, -180f));
        state.motion = children[center].motion;
        state.speed = children[center].timeScale;

        children[center].motion = children[walk].motion;
        children[center].timeScale = children[walk].timeScale;
        children[center].mirror = children[walk].mirror;
        tree.children = children;

        if (machine.defaultState == move) machine.defaultState = state;

        AnimatorStateTransition start = state.AddTransition(move);
        Setup(start);
        start.duration = _idleTransitionTime;
        start.AddCondition(AnimatorConditionMode.Greater, _idleSpeed, CS_VillainAnimatorParams.speed);

        AnimatorStateTransition stop = move.AddTransition(state);
        Setup(stop);
        stop.duration = _idleTransitionTime;
        stop.AddCondition(AnimatorConditionMode.Less, _idleSpeed, CS_VillainAnimatorParams.speed);
        return state;
    }

    // ブレンドツリーの中心(0, 0)
    public static int FindCenter(ChildMotion[] children)
    {
        return System.Array.FindIndex(children, child => child.position == Vector2.zero);
    }

    // 前への歩き(真っすぐ前で、一番遅いもの)
    public static int FindForwardWalk(ChildMotion[] children)
    {
        int walk = -1;
        for (int i = 0; i < children.Length; i++)
        {
            Vector2 position = children[i].position;
            if (position.x != 0f || position.y <= 0f) continue;
            if (walk < 0 || position.y < children[walk].position.y) walk = i;
        }
        return walk;
    }

    private static bool HasCondition(AnimatorStateTransition transition, string parameter)
    {
        foreach (AnimatorCondition condition in transition.conditions)
        {
            if (condition.parameter == parameter) return true;
        }
        return false;
    }

    // ---- 共通の部品 ----

    // 既にあればnullを返す(今あるStateは変えない)
    private static AnimatorState CreateState(AnimatorStateMachine machine, string stateName, string motionName, Vector3 position)
    {
        foreach (ChildAnimatorState child in machine.states)
        {
            if (child.state.name == stateName) return null;
        }

        AnimatorState state = machine.AddState(stateName, position);
        state.motion = LoadClip($"{motionFolder}/{motionName}.fbx");
        return state;
    }

    private static void UseAttackTime(AnimatorState state)
    {
        state.timeParameterActive = true;
        state.timeParameter = CS_VillainAnimatorParams.attackTime;
    }

    // どの状態からでも移る遷移。倒れた後・吹き飛び中は移らない
    private static AnimatorStateTransition AddEnter(AnimatorStateMachine machine, AnimatorState state,
        AnimatorConditionMode mode, float threshold, string parameter)
    {
        AnimatorStateTransition transition = machine.AddAnyStateTransition(state);
        Setup(transition);
        transition.AddCondition(mode, threshold, parameter);
        transition.AddCondition(AnimatorConditionMode.IfNot, 0f, CS_VillainAnimatorParams.dead);
        transition.AddCondition(AnimatorConditionMode.IfNot, 0f, CS_VillainAnimatorParams.blowing);
        return transition;
    }

    private static AnimatorStateTransition AddExit(AnimatorState state, AnimatorState destination)
    {
        AnimatorStateTransition transition = state.AddTransition(destination);
        Setup(transition);
        return transition;
    }

    private static void Setup(AnimatorStateTransition transition)
    {
        transition.hasExitTime = false;
        transition.exitTime = 0f;
        transition.hasFixedDuration = true;
        transition.duration = _transitionTime;
        transition.canTransitionToSelf = false;
    }
}
