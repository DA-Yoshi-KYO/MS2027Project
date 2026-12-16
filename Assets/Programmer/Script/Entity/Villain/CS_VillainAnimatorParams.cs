using UnityEngine;

/*
 * 悪人のAnimator Controllerが持つべきパラメータ名(コードとController側の約束事)
 * 本番アセットに差し替えるときは、Controller側にここと同じ名前・型のパラメータを用意すればよい
 * (無いパラメータは無視されるので、全部揃っていなくても動く)
 *
 * 制作者：　中出峻輔
 */

// ========================================
/*
 * メモ
 * ・パラメータを更新するのはCS_VillainVisual
 * ・名前を変えるときは、このクラスと仮アセット用のController生成ツール
 *   (CSED_VillainTempVisualBuilder)の両方に反映される(生成ツールもこの定数を使っている)
 */
// ========================================

public static class CS_VillainAnimatorParams
{
    // 移動(常時更新)
    public const string speed = "Speed";           // float 0〜  移動の速さ(プレイヤーの通常移動の速さで割った値)
    public const string moveX = "MoveX";           // float      体から見た左右方向の移動(右が+)
    public const string moveZ = "MoveZ";           // float      体から見た前後方向の移動(前が+)

    // 攻撃(常時更新)
    public const string charging = "Charging";     // bool 攻撃の溜め中か
    public const string attacking = "Attacking";   // bool 攻撃判定が出ているか
    public const string attackTime = "AttackTime"; // float 0〜1 攻撃モーションの再生位置(溜め・攻撃のStateのMotion Timeに使う)

    // 撃退(常時更新)
    public const string dead = "Dead";             // bool 撃退されて倒れているか(死亡モーション)

    // 犯罪(常時更新)
    public const string crimeAction = "CrimeAction"; // int 今している犯罪の動作(CSE_VillainCrimeAction。0は何もしていない)

    // 奇襲(常時更新)
    public const string blowing = "Blowing";       // bool 奇襲で吹き飛んでいる間(強い被弾のモーション。CS_VillainVisualのblowDurationの間。奇襲で倒された時は消えるまでtrue)

    // 単発の動作(トリガー)
    public const string hit = "Hit";               // ノックバックした瞬間

    // コードから直接再生するState名
    public const string blowState = "Blow";        // 奇襲が当たった瞬間に、先頭から再生する(強い被弾のモーション)

    public static readonly int speedHash = Animator.StringToHash(speed);
    public static readonly int moveXHash = Animator.StringToHash(moveX);
    public static readonly int moveZHash = Animator.StringToHash(moveZ);
    public static readonly int chargingHash = Animator.StringToHash(charging);
    public static readonly int attackingHash = Animator.StringToHash(attacking);
    public static readonly int attackTimeHash = Animator.StringToHash(attackTime);
    public static readonly int hitHash = Animator.StringToHash(hit);
    public static readonly int deadHash = Animator.StringToHash(dead);
    public static readonly int blowingHash = Animator.StringToHash(blowing);
    public static readonly int crimeActionHash = Animator.StringToHash(crimeAction);
    public static readonly int blowStateHash = Animator.StringToHash(blowState);
}
