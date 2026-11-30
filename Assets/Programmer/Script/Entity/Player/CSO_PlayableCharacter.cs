using System;
using UnityEngine;

/*
 * プレイアブルキャラクター1人分の設定(ScriptableObject)
 * 基礎数値・必殺技(攻撃と、使った後に続く効果)をキャラクターごとに持つ
 *
 * 制作者：　秋野翔太
 */

// ========================================
/*
 * メモ
 * ・プランナーは「Tools → プレイヤー調整」のウィンドウから編集する(Inspectorで直接編集してもよい)
 * ・4キャラ並べた一覧はCSO_PlayableCharacterRosterが持つ。プレイヤーへの反映はCS_PlayerCharacterが行う
 * ・基礎数値(_stats)・必殺技の攻撃(_specialAttack)が未設定の時は、Player.prefabに設定されている共通の値を使う
 * ・必殺技は「攻撃する」か「効果だけ」かを_hasSpecialAttackで選ぶ(仕様書「必殺技とは」11/20更新: ギロ・イシュは効果だけ、アブは範囲攻撃)
 *   攻撃する  : ボタン → 攻撃のモーション → 当たる瞬間にゲージを消費して、効果が始まる(_specialAttackを使う)
 *   効果だけ  : ボタンを押した瞬間にゲージを消費して、効果が始まる(攻撃のモーション・ダメージ・カメラの揺れは無い。_specialAttackは使わない)
 * ・見た目(モデル・モーション・マテリアル)もキャラクターごとに持つ。プレイヤーへの反映はCS_PlayerCharacterVisualが行う
 *   _modelPrefab      : モデル(人型のAnimatorが付いたプレハブ)。空ならPlayer.prefabに入っているモデルのまま
 *   _animatorController: モーション(Animator Controller)。空ならPlayer.prefabのモデルに設定されているもの
 *                        パラメータはCS_PlayerAnimatorParamsの名前にそろえる(無いパラメータは使われないだけ)
 *   _materialSwaps    : マテリアルの差し替え(モデルの中の「元」のマテリアルを「差し替え後」にする)。色違いなどに使う
 * ・必殺技のムービー(_specialMovie): 必殺技を使った瞬間に、使った本人の画面で流すTimelineのムービー(CS_TimelineMovie)。空なら流さない
 *   CreateOpeningシーンのTimelineを書き出したプレハブ(PF_<Timeline名>)。プレイヤー調整のウィンドウでTimelineを選ぶと書き出して設定する
 * ・必殺技の効果(効果の種類はCSE_PlayerSpecialEffect)
 *   ゲージを消費した時から_effectDuration秒続く
 *   _boostRateは「身体能力の強化」の時だけ使う
 */
// ========================================

[CreateAssetMenu(fileName = "DB_PlayableCharacter", menuName = "Player/Playable Character")]
public class CSO_PlayableCharacter : ScriptableObject
{
    [Header("キャラクター")]
    [SerializeField] private string _displayName = "キャラクター";     // 表示名
    [SerializeField] private Sprite _icon;                             // アイコン(UI用。未設定でもよい)
    [SerializeField] private Color _themeColor = Color.white;          // キャラクターの色(UI用)

    [Header("見た目")]
    [SerializeField] private GameObject _modelPrefab;                              // モデル(人型のAnimatorが付いたプレハブ)。空ならPlayer.prefabのモデル
    [SerializeField] private RuntimeAnimatorController _animatorController;        // モーション。空ならPlayer.prefabのモデルのもの
    [SerializeField] private MaterialSwap[] _materialSwaps = new MaterialSwap[0];  // マテリアルの差し替え(色違いなど)

    [Header("基礎数値")]
    [SerializeField] private CSO_PlayerStats _stats;                   // 未設定ならPlayer.prefabの共通の値

    [Header("必殺技")]
    [SerializeField] private string _specialName = "必殺技";           // 必殺技の名前
    [SerializeField] private bool _hasSpecialAttack = true;            // 必殺技で攻撃するか(しないなら、使った瞬間に効果だけが始まる)
    [SerializeField] private CSO_AttackData _specialAttack;            // 必殺技の攻撃。未設定ならPlayer.prefabの共通の攻撃
    [SerializeField] private CSE_PlayerSpecialEffect _specialEffect;   // 必殺技を使った後に続く効果
    [SerializeField][Min(0f)] private float _effectDuration = 60f;     // 効果が続く時間(秒)
    [SerializeField][Min(0f)] private float _boostRate = 1.5f;         // 身体能力の強化の倍率(1で変化なし)
    [SerializeField] private GameObject _specialMovie;                 // 必殺技を使った瞬間に流すムービー(PF_<Timeline名>。CS_TimelineMovie)。空なら流さない

    [Header("メモ")]
    [SerializeField][TextArea(2, 5)] private string _memo;             // プランナー用のメモ(ゲームには使わない)

    // マテリアルの差し替え1つ分(モデルの中のsourceを、replacementにする)
    [Serializable]
    public struct MaterialSwap
    {
        public Material source;        // 元のマテリアル
        public Material replacement;   // 差し替え後のマテリアル
    }

    public string displayName => _displayName;
    public GameObject modelPrefab => _modelPrefab;
    public RuntimeAnimatorController animatorController => _animatorController;
    public MaterialSwap[] materialSwaps => _materialSwaps;
    public Sprite icon => _icon;
    public Color themeColor => _themeColor;
    public CSO_PlayerStats stats => _stats;
    public string specialName => _specialName;
    public bool hasSpecialAttack => _hasSpecialAttack;
    public CSO_AttackData specialAttack => _specialAttack;
    public CSE_PlayerSpecialEffect specialEffect => _specialEffect;
    public float effectDuration => _effectDuration;
    public float boostRate => _boostRate;
    public GameObject specialMovie => _specialMovie;
}
