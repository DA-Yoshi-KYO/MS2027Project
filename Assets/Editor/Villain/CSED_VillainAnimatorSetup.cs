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
 */
// ========================================

public static class CSED_VillainAnimatorSetup
{
    public const string controllerPath = "Assets/Programmer/PlaceholderAsset/Generated/Villain/VillainAnimator.controller";
    public const string prefabPath = "Assets/Programmer/Prefab/Entity/Villain/Villain.prefab";
    public const string motionFolder = "Assets/Designer/Motion/Villan";

    public const string locomotion = "Locomotion";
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
        charge, attack, hit, blow, death, crimeKick, crimeTamper, crimePickUp, crimePutDown,
    };

    private const float _transitionTime = 0.1f;
    private const float _hitExitTime = 0.5f;   // 被弾のモーションをどこまで見せて移動へ戻るか(0〜1)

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
