using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

/*
 * 悪人のプレイヤー・警察への反撃を行うクラス
 * プレイヤー・警察が臨戦態勢範囲に入る、または攻撃されると臨戦態勢になり、
 * 一番近いプレイヤー(いなければ警察)を追いかけて攻撃する
 *
 * 制作者：　中出峻輔
 */

// ========================================
/*
 * メモ
 * ・状態の流れ
 *   犯罪中(Idle) → [プレイヤーが臨戦態勢範囲に入る / 攻撃される] → 追跡(Chase) ⇔ 攻撃(Attack)
 *   追跡中に以下のどれかになったら → 帰還(Return) → 犯罪中
 *     ・ターゲットが倒れた・いなくなった
 *     ・ターゲットのプレイヤーが隠れた(SAなどでハイドポイントの隠れられる箱に入った。CS_PlayerHide.isHidden)
 *       → 近づかれていても見失う(新しく見つける時の「revealDistance以内なら隠れていても見つかる」は、追跡中の相手には使わない)
 *       → 同じプレイヤーを追っている仲間も、それぞれ同じ判定で戻る。仲間から知らされた時も、隠れているプレイヤーは追わない
 *     ・ターゲットを見失った(警察の見失い方と同じ。下の「見失う」を参照)
 *     ・ランダムイベントの悪人は、ターゲットがイベントの範囲の外に出てから leaveAreaGiveUpTime 秒たった
 *     ・戻り先(巡回するグループはルートの今の位置、それ以外はスポーン位置)から leashRange 以上離れた(犯罪の場所から離れすぎないように)
 *   帰還は、巡回するグループなら自分のルートの今の進み具合の位置へ合流する(CS_VillainPatrol.TickReturn)。それ以外はスポーン位置へ戻る
 *   帰還中は、プレイヤーが臨戦態勢範囲に入っても追跡しない(戻って犯罪中になってから反応する)
 *   ただし帰還中に攻撃された場合は、反撃のため再び追跡する
 * ・グループの攻撃枠(CS_VillainGroup)
 *   追跡中は毎回攻撃枠を取りに行き、取れたら攻撃する
 *   取れなかったら、ターゲットを取り囲んで様子を見る(攻撃はしない。時代劇の殺陣のイメージ)
 *   攻撃枠は帰還する時・無効になる時(撃退・逃走)に空ける
 * ・取り囲み(様子見)
 *   様子見のメンバーの平均位置の方向を中心に、左右 surroundArcAngle 度の扇の上に、等間隔の角度で並べる
 *   (プレイヤーの向きには合わせない。今いる側から広がるだけなので、カメラを振っても動き回らない)
 *   → 並ぶ順番は、今ターゲットから見て左にいる人から順に割り当てる(移動中に互いの前を横切らないため)
 *   → ターゲットから watchDistance の距離を保ったまま、円に沿って回り込む(1回に surroundStepAngle 度ずつ目的地を進める)
 *     距離を変えないので、攻撃枠が空いて攻撃しに行くまでの時間は変わらない
 *   → 回り込む間もターゲットの方を向いたまま、surroundSpeedMultiplier 倍の速さで横歩きする
 *   → 並ぶ位置が壁の向こうなどNavMeshの外の時は、ターゲットとの間で壁に当たる手前に立つ(通路が狭い時)
 *   → 決まった位置から surroundTolerance 以上ずれたら位置を直す(少しのずれでは動かない)
 *   スポナーを通さずシーンに直接置いた悪人はグループに属さないため、常に攻撃する
 * ・見失う(警察(CS_PoliceVision / CS_PoliceBrain)と同じ)
 *   追跡中は scanInterval 秒ごとに標的が見えているかを調べ、見えていなければすぐ見失う
 *   見えている: 水平距離が loseSightDistance 以内で、目から標的までが壁などに遮られておらず、煙幕越しでなく、ハイドポイントに張り付いていない
 *   追跡中は標的の方を向くので、視野角は見ない(取り囲み・攻撃の溜めで向きが固定されている間に見失わないように)
 *   見失った後は、探さずに帰還する
 * ・ランダムイベントの範囲(SetEventArea)
 *   ・ターゲットが範囲の外に出てから leaveAreaGiveUpTime 秒たったらあきらめる(出入口で切り替わり続けないよう、一定時間待つ)
 *   ・レイドのボス(confineがtrue)は範囲の中に留まる
 *     範囲の中の標的に反応し、範囲の外の標的は見つけない。追いかける時も範囲の外へは出ない。視界では見失わない
 * ・近くの標的を探す時(OverlapSphere)、範囲の中のコライダー(地面・建物・仲間なども入る)が一度に受け取れる数を超えたら、
 *   受け取る入れ物を大きくして探し直す(_maxHitBufferSizeまで)
 *   (16個までしか受け取らず、溢れた分にプレイヤーがいると、目の前にいても気付かないことがあった)
 * ・犯罪中・巡回中にプレイヤーに気付くのは、正面の扇形の視界(半径: 臨戦態勢範囲、左右 noticeAngle 度)にいて、壁などに遮られていない時だけ
 *   背後から臨戦態勢範囲に入ったプレイヤーには気付かない(奇襲(CS_PlayerAmbush)で背後を取れるようにするため)
 *   視界の広さはNetworkVariableで全員へ同期し、CS_VillainVisionLightが地面の光で表示する(見ていない間は0)
 *   → 攻撃された時の反撃・追跡中の標的探し・陽動ホログラム・警察は、今まで通り向きに関係なく気付く
 * ・奇襲(CS_PlayerAmbush)で狙われた悪人は、Freeze(秒)でその場に止められる
 *   止まっている間は移動・向き変え・プレイヤーへの気付き・攻撃をすべて止める(ノックバック中と同じ扱い。攻撃中なら中断する)
 *   時間がたつか、Unfreeze()で動き出す
 * ・isEngagedがtrueの間は犯罪の手を止める(犯罪の進行側から参照する想定)
 * ・巡回: スポーン位置のあるグループのメンバーは全員、犯罪中(Idle)の間CS_VillainPatrolで自分の巡回ルートを往復する
 *   どこを歩くかはグループで共有する進み具合で決まる(CS_VillainGroup)。巡回中も犯罪中の扱い(グループの犯罪は進む)
 *   臨戦態勢範囲の確認は、巡回中も行う
 *   スポーン位置の無いグループ(ランダムイベント)・グループに属さない悪人は巡回せず、その場で犯罪を行う
 * ・プレイヤーを新しく見つけて臨戦態勢になった時(攻撃されて反撃する時も)、警察が発見した時と同じSE(PoliceSpotted)を全員に鳴らす
 *   仲間から知らされて臨戦態勢になった悪人は鳴らさない(グループ全員分の音が重ならないように)
 * ・仲間への通知
 *   犯罪中・帰還中から新しく臨戦態勢になった時(標的を見つけた・攻撃されて反撃する)、同じグループの仲間へ知らせる
 *   知らされた仲間は、犯罪中なら同じ標的を追跡し始める(臨戦態勢範囲の外にいても、煙幕越しでも気付く)
 *   帰還中の仲間は反応しない(スポーン位置に戻ってから、自分で見つけた時に反応する)
 *   知らされて臨戦態勢になった仲間は、さらに知らせ直さない
 * ・攻撃の流れ
 *   ターゲットまで attackStartDistance 以内に近づくと攻撃を始める
 *   → 攻撃を始めた時にターゲットがいた方向へ向き(方向で固定する)、chargeTime 秒溜める(この間は当たらない)
 *   → hitActiveTime 秒間、正面に攻撃判定を出す(その間に入ったプレイヤーに1回ずつ当たる)
 *   → attackInterval 秒待ってから、次の攻撃ができる
 * ・攻撃の段階(attackPhase)はNetworkVariableで全クライアントに同期し、CS_VillainAttackVisualが見た目に使う
 * ・臨戦態勢中に狙っているプレイヤーもNetworkVariableで全クライアントに同期する(IsTargeting)
 *   奇襲できる悪人を、クライアント側でロックオン表示するため(CS_PlayerAmbush.FindAmbushTarget)
 * ・攻撃範囲とダメージはCSO_AttackData(Attack Data)で決める(Attack DataのhitDelay・durationは使わない)
 *   判定 = 正面 hitRange 先、半径 hitRadius の球
 *   実際のダメージ = CSO_AttackData.CalculateDamage() × CS_VillainStats.attackPower
 *   → Attack DataのDamageを1にすると、攻撃力がそのままダメージになる
 * ・ダメージを与えるのはプレイヤー(CS_PlayerHealth)のみ。悪人同士では当たらない(警察はそもそもダメージを受けない)
 * ・移動速度 = プレイヤーの通常移動速度(Player Base Stats) × CS_VillainStats.moveSpeedMultiplier
 * ・移動(経路探索)はCS_VillainMove(NavMeshAgent)に任せる。このクラスは目的地を決めるだけ
 * ・攻撃されたら、攻撃者が警察なら逃げる(下の「警察から逃げる」)。それ以外は近くのプレイヤーを狙う
 *   (プレイヤーの攻撃は攻撃者が渡されないことがあるため、プレイヤーは今まで通り近くから探す)
 * ・警察から逃げる(CS_PoliceBrain。_fleeFromPolice)
 *   警察には攻撃しに行かず、逃げる(標的にするのは 陽動ホログラム > プレイヤー だけ)
 *   犯罪中・巡回中・帰還中・ホログラムを追っている間に、_fleeRange m以内に警察が来たら(攻撃された時も)、逃走(Flee)になる
 *   プレイヤーを追っている・攻撃している間(プレイヤーと接敵している間)は、警察が来ても逃げずにプレイヤーとの戦闘を続ける
 *   逃走中は、一番近い警察と反対の方へ_fleeStepDistance mずつ目的地を決めて、普段の_fleeSpeedMultiplier倍の速さで走る
 *   逃走中に攻撃された・視界にプレイヤーが入った時は、プレイヤーとの戦闘に移る
 *   _fleeSafeDistance m以内に警察がいない状態が_fleeCalmTime秒続いたら、帰還(Return)して犯罪に戻る
 *   逃走中は犯罪を進めない(isCommittingCrimeはfalse)。臨戦態勢でもない(isEngagedはfalse。奇襲もできる)
 * ・陽動ホログラム(CS_Hologram)
 *   臨戦態勢範囲にホログラムがあると気付き、プレイヤーより優先して標的にする(追いかけて攻撃するが、ホログラムは消えない)
 *   気付くのは犯罪中と、プレイヤーを追跡中(攻撃中は攻撃が終わってから)。帰還中は気付かない
 *   攻撃されて反撃する時は、ホログラムではなくプレイヤーを狙う
 *   ホログラムが消えたら、近くに別の標的がいればそちらを狙い、いなければ帰還する(プレイヤーが倒れた時も同じ)
 * ・煙幕(CS_SmokeScreen)の中にいるプレイヤー・煙幕越しのプレイヤーは見つけない(ホログラムも同じ)
 *   臨戦態勢範囲の確認と、攻撃された時の反撃相手探しの両方に効く(追跡中のターゲットは見失わない)
 * ・ノックバック(CS_VillainKnockback)中は、追跡・攻撃・移動などの行動を全て止める
 *   攻撃中にノックバックした場合(スーパーアーマーをオフにした時のみ)は攻撃を中断し、attackInterval 秒は次の攻撃をしない
 * ・処理はサーバー(オフライン時はその場)でのみ行う。位置はNetworkTransformで同期する
 */
// ========================================

[RequireComponent(typeof(CS_VillainMove))]
[RequireComponent(typeof(CS_VillainStats))]
[RequireComponent(typeof(CS_VillainHealth))]
public class CS_VillainCombat : NetworkBehaviour
{
    private enum State
    {
        Idle,       // 犯罪中(臨戦態勢ではない)
        Chase,      // ターゲットを追いかけている
        Attack,     // 攻撃中(溜め・攻撃判定)
        Return,     // スポーン位置へ戻っている
        Flee,       // 警察から逃げている
    }

    private const float _scanInterval = 0.2f;     // 臨戦態勢範囲を確認する間隔(秒)
    private const float _arriveDistance = 0.3f;   // スポーン位置に着いたとみなす距離
    private const int _hitBufferSize = 16;        // 一度に判定できるコライダーの数(最初の大きさ。足りなければ大きくする)
    private const int _maxHitBufferSize = 1024;   // 判定できるコライダーの数の上限
    private const float _surroundTolerance = 1f;  // 取り囲み中、決まった位置からこれ以上ずれたら位置を直す(m)
    private const float _navMeshSampleRadius = 1f; // ターゲットの足元のNavMeshを探す半径(m)。取り囲む位置の計算に使う
    private const float _eyeHeight = 0.6f;        // 体の中心(transform.position)から目までの高さ(m)。煙幕の視線判定に使う
    private const ulong _noTargetPlayer = ulong.MaxValue;   // プレイヤーを狙っていない時の_targetPlayerIdの値

    [Header("参照")]
    [SerializeField]
    [Tooltip("移動速度の基準にするプレイヤーのステータス(DB_PlayerStats)")]
    private CSO_PlayerStats _playerBaseStats;

    [Header("攻撃")]
    [SerializeField]
    [Tooltip("攻撃範囲とダメージのデータ。Damageを1にすると攻撃力がそのままダメージになる")]
    private CSO_AttackData _attackData;

    [SerializeField, Min(0f)]
    [Tooltip("ターゲットにこの距離(m)まで近づいたら攻撃を始める")]
    private float _attackStartDistance = 1f;

    [SerializeField, Min(0f)]
    [Tooltip("攻撃を始めてから攻撃判定が出るまでの溜め時間(秒)")]
    private float _chargeTime = 1f;

    [SerializeField, Min(0f)]
    [Tooltip("攻撃判定が出ている時間(秒)")]
    private float _hitActiveTime = 1f;

    [SerializeField, Min(0f)]
    [Tooltip("攻撃が終わってから次の攻撃までの間隔(秒)")]
    private float _attackInterval = 1f;

    [SerializeField, Min(0f)]
    [Tooltip("攻撃枠が空いていない時に、ターゲットとの間に保つ距離(m)")]
    private float _watchDistance = 3f;

    [Header("取り囲み(攻撃枠が空いていない時)")]
    [SerializeField, Range(0f, 180f)]
    [Tooltip("様子見のメンバーの平均位置の方向から左右に、この角度(度)の範囲に並ぶ(60なら左右60度ずつ、全体で120度)")]
    private float _surroundArcAngle = 60f;

    [SerializeField, Range(1f, 180f)]
    [Tooltip("回り込む時、1回に目的地を進める角度(度)。小さいほど円に沿って回る")]
    private float _surroundStepAngle = 30f;

    [SerializeField, Min(0f)]
    [Tooltip("回り込む時の速さ(通常の移動速度に対する倍率)")]
    private float _surroundSpeedMultiplier = 0.6f;

    [SerializeField]
    [Tooltip("プレイヤーを探す・攻撃するレイヤー")]
    private LayerMask _targetLayers = ~0;

    [Header("索敵")]
    [SerializeField, Range(0f, 180f)]
    [Tooltip("犯罪中・巡回中にプレイヤーに気付く視野。正面から左右にこの角度(度)以内のプレイヤーだけ気付く(180で全方向)。奇襲の背後の角度(CS_PlayerAmbushのBack Angle)以下にしておくこと")]
    private float _noticeAngle = 60f;   // 左右60度(全体で120度)。広くすると、円に並んだグループの隣の仲間から横で見つかる

    [SerializeField, Min(0f)]
    [Tooltip("追跡中、この水平距離(m)より離れた標的は見失う(警察の発見視界の距離と同じ考え方)")]
    private float _loseSightDistance = 10f;

    [SerializeField, Min(0f)]
    [Tooltip("攻撃された時に、反撃相手のプレイヤーを探す範囲(m)")]
    private float _counterSearchRange = 15f;

    [SerializeField, Min(0f)]
    [Tooltip("スポーン位置からこれ以上離れたら追跡をやめて戻る距離(m)")]
    private float _leashRange = 15f;

    [Header("警察から逃げる")]
    [SerializeField]
    [Tooltip("警察が近くに来たら逃げるか(プレイヤーと接敵している間は逃げない)")]
    private bool _fleeFromPolice = true;

    [SerializeField, Min(0f)]
    [Tooltip("この距離(m)以内に警察が来たら逃げ始める")]
    private float _fleeRange = 8f;

    [SerializeField, Min(0f)]
    [Tooltip("この距離(m)以内に警察がいない状態が続いたら、逃げるのをやめて戻る")]
    private float _fleeSafeDistance = 14f;

    [SerializeField, Min(0f)]
    [Tooltip("警察がいない状態がこの秒数続いたら、逃げるのをやめて戻る")]
    private float _fleeCalmTime = 1f;

    [SerializeField, Min(0f)]
    [Tooltip("逃げる時の速さ(通常の移動速度に対する倍率)")]
    private float _fleeSpeedMultiplier = 1.2f;

    [SerializeField, Min(0.5f)]
    [Tooltip("逃げる時、警察と反対の方へ一度に目的地を決める距離(m)")]
    private float _fleeStepDistance = 6f;

    [Header("ランダムイベント")]
    [SerializeField, Min(0f)]
    [Tooltip("ターゲットがイベントの範囲の外に出てから、追跡をやめるまでの時間(秒)")]
    private float _leaveAreaGiveUpTime = 2f;

    private CS_VillainMove _move;
    private CS_VillainStats _stats;
    private CS_VillainHealth _health;
    private CS_VillainKnockback _knockback;   // 付いていなければノックバックしない
    private CS_VillainPatrol _patrol;         // 付いていなければ巡回しない
    private CS_VillainGroup _group;       // 所属するグループ。スポナーを通さず置いた悪人はnull
    private Collider[] _hitBuffer = new Collider[_hitBufferSize];
    private readonly HashSet<IDamageable> _hitTargets = new HashSet<IDamageable>();
    private readonly HashSet<IDamageable> _damagedTargets = new HashSet<IDamageable>();   // 今回の攻撃で既にダメージを与えた相手

    // 攻撃の段階。書き込みはサーバーのみ(NetworkVariableのデフォルト)。見た目の切り替えに全クライアントで使う
    private readonly NetworkVariable<CSE_VillainAttackPhase> _attackPhase = new NetworkVariable<CSE_VillainAttackPhase>();

    // 臨戦態勢中に狙っているプレイヤーのNetworkObjectId(狙っていない時は_noTargetPlayer)。書き込みはサーバーのみ
    private readonly NetworkVariable<ulong> _targetPlayerId = new NetworkVariable<ulong>(_noTargetPlayer);

    // 正面の視界で見張っている時の視界の半径(m。見張っていない時は0)。書き込みはサーバーのみ。視界の表示に全クライアントで使う
    private readonly NetworkVariable<float> _sightRange = new NetworkVariable<float>();
    private float _offlineSightRange;   // オフライン時の_sightRange

    private State _state = State.Idle;
    private bool _isSurrounding;             // 攻撃枠が無く、取り囲んで様子を見ているか
    private Transform _target;               // 標的(プレイヤー、警察、または陽動ホログラム)
    private CS_PlayerHealth _targetPlayer;   // 標的がプレイヤーの時のHP(倒れたかの判定に使う)。それ以外の時はnull
    private CS_PoliceBrain _targetPolice;    // 標的が警察の時の行動(消える演出中かの判定に使う)。それ以外の時はnull
    private Transform _fleeFrom;             // 逃げている相手(一番近い警察)
    private float _fleeCalmTimer;            // 近くに警察がいない状態が続いている秒数
    private float _fleeScanTimer;            // 次に近くの警察を調べるまでの時間(秒)
    private CS_PlayerHide _targetHide;       // 標的がプレイヤーの時の隠れている判定。それ以外の時・付いていない時はnull
    private Vector3 _homePosition;        // スポーンした位置(犯罪を行う場所)
    private Quaternion _homeRotation;
    private float _scanTimer;
    private float _attackElapsed;         // 攻撃開始からの経過時間
    private float _attackCooldown;        // 次の攻撃までの残り時間
    private Vector3 _attackAimDirection;  // 攻撃を始めた時にターゲットがいた方向(水平。溜め中はこの方向を向く)
    private float _sightCheckTimer;       // 追跡中に標的が見えているかを次に調べるまでの時間
    private float _outsideAreaTime;       // ターゲットがランダムイベントの範囲の外に出てからの時間
    private bool _hasEventArea;           // ランダムイベントの範囲があるか
    private Vector3 _eventAreaCenter;     // ランダムイベントの範囲の中心
    private float _eventAreaRadius;       // ランダムイベントの範囲の半径(水平方向)
    private bool _isConfinedToEventArea;  // ランダムイベントの範囲の中に留まるか(レイドのボス)
    private float _freezeRemaining;       // 奇襲で止められている残り時間(秒)

    public bool isEngaged => _state == State.Chase || _state == State.Attack;   // 臨戦態勢中か
    public bool isCommittingCrime => enabled && _state == State.Idle;             // 犯罪を進めているか(巡回している間も含む)
    public bool isAttacking => _state == State.Attack;                           // 攻撃中か(溜め・攻撃判定)
    public bool isFrozen => _freezeRemaining > 0f;                                // 奇襲で止められているか(サーバーのみ)
    public bool isSurrounding => enabled && _state == State.Chase && _isSurrounding;   // 取り囲んで様子を見ているか(サーバーのみ。倒れた・逃走中はfalse)
    public Transform target => _target;                                           // 標的(サーバーのみ)
    public CSE_VillainAttackPhase attackPhase => _attackPhase.Value;              // 攻撃の段階(全クライアントで参照可)
    public float chargeTime => _chargeTime;
    public CS_VillainGroup group => _group;   // 所属するグループ(サーバーのみ。スポナーを通さず置いた悪人はnull)。NPC(CS_PlayerNpcBrain)が犯罪の進み具合を見るのに使う
    public Vector3 hitCenter => transform.position + transform.forward * _attackData.hitRange;   // 攻撃判定(球)の中心
    public CSO_AttackData attackData => _attackData;
    public float counterSearchRange => _counterSearchRange;
    public float leashRange => _leashRange;
    public Vector3 homePosition => _homePosition;
    public float eyeHeight => _eyeHeight;
    public float sightAngle => _noticeAngle * 2f;                                         // 正面の視界の角度(視野全体の幅)
    public float sightRange => IsSpawned ? _sightRange.Value : _offlineSightRange;        // 見張っている時の視界の半径(見張っていない時は0。全クライアントで参照可)

    // このマシンが悪人を動かす権威を持つか(オフライン、またはサーバー)
    private bool hasAuthority => !IsSpawned || IsServer;

    private float moveSpeed => _playerBaseStats.moveSpeed * _stats.moveSpeedMultiplier;
    public float patrolSpeed => _playerBaseStats.moveSpeed * _stats.patrolSpeedMultiplier;   // 巡回時の速さ(グループが進み具合の速さを決めるのに使う)

    // 臨戦態勢になる範囲。範囲の中に留まる悪人(レイドのボス)は、イベントの範囲全体を見る
    // (範囲の外の標的はFindNearestPlayer / FindNearestHologramで外す)
    private float engageRange => _isConfinedToEventArea
        ? Vector3.Distance(transform.position, _eventAreaCenter) + _eventAreaRadius
        : _stats.engageRange;
    private bool isTargetHologram => _target != null && _targetPlayer == null && _targetPolice == null;   // 陽動ホログラムを狙っているか

    private void Awake()
    {
        _move = GetComponent<CS_VillainMove>();
        _stats = GetComponent<CS_VillainStats>();
        _health = GetComponent<CS_VillainHealth>();
        _knockback = GetComponent<CS_VillainKnockback>();
        _patrol = GetComponent<CS_VillainPatrol>();

        // スポナーはInstantiate時に位置を決めるので、Awakeの時点でスポーン位置になっている
        _homePosition = transform.position;
        _homeRotation = transform.rotation;

        // RequireComponentは後から付けたプレハブには効かないので、CS_VillainMoveの有無もここで確認する
        if (_move == null)
        {
            Debug.LogError("CS_VillainCombat: CS_VillainMove が付いていません", this);
            enabled = false;
            return;
        }

        if (_playerBaseStats != null && _attackData != null) return;

        Debug.LogError("CS_VillainCombat: Player Base Stats または Attack Data が未設定です", this);
        enabled = false;
    }

    private void OnEnable()
    {
        // 確認のタイミングを悪人ごとにずらす(一緒に出た悪人が、同じ物理フレームで一斉に範囲を調べて重くならないように)
        _scanTimer = Random.Range(0f, _scanInterval);

        _health.onDamagedBy += HandleDamagedBy;
        if (_knockback != null) _knockback.onKnockbackStarted += HandleKnockbackStarted;
    }

    private void OnDisable()
    {
        _health.onDamagedBy -= HandleDamagedBy;
        if (_knockback != null) _knockback.onKnockbackStarted -= HandleKnockbackStarted;
        ReleaseAttackSlot();

        // 倒れた・逃走した時は見張りをやめる(視界を表示しない)
        _offlineSightRange = 0f;
        if (IsSpawned && IsServer) _sightRange.Value = 0f;

        // 逃走などで無効になった時、最後の目的地へ歩き続けないようにする(破棄中は既に消えていることがある)
        if (_move != null) _move.Stop();
    }

    // 所属するグループを設定する(CS_VillainGroup.AddMemberから呼ばれる)
    public void SetGroup(CS_VillainGroup group)
    {
        _group = group;
    }

    // ランダムイベントの範囲(中心から水平に半径radius)を設定する(イベントで生成した悪人に、生成直後に呼ぶ)
    // ターゲットが範囲の外に出てから一定時間たつと、追跡をあきらめる
    // confine: 範囲の中に留まる(レイドのボス用)
    //   臨戦態勢範囲の代わりに、範囲の中にいる標的に反応し、範囲の外の標的は見つけない(攻撃されても追わない)
    //   追いかける時も範囲の外へは出ない
    public void SetEventArea(Vector3 center, float radius, bool confine = false)
    {
        _hasEventArea = true;
        _eventAreaCenter = center;
        _eventAreaRadius = radius;
        _isConfinedToEventArea = confine;
    }

    private void FixedUpdate()
    {
        if (!hasAuthority) return;

        SyncTargetPlayer();
        SyncSightRange();

        _attackCooldown = Mathf.Max(0f, _attackCooldown - Time.fixedDeltaTime);

        // ゲームが始まるまで(オープニングの間)は、その場で何もしない(始まったら巡回の続きから動く)
        if (CS_GameStartGate.isHeld)
        {
            _move.Stop();
            return;
        }

        // 奇襲で止められている間は、その場で何もしない
        if (_freezeRemaining > 0f)
        {
            _freezeRemaining -= Time.fixedDeltaTime;
            _move.Stop();
            return;
        }

        // ノックバック中は他の行動を止める(移動はCS_VillainKnockbackが行う)
        if (_knockback != null && _knockback.isKnockedBack) return;

        switch (_state)
        {
            case State.Idle:   UpdateIdle();   break;
            case State.Chase:  UpdateChase();  break;
            case State.Attack: UpdateAttack(); break;
            case State.Return: UpdateReturn(); break;
            case State.Flee:   UpdateFlee();   break;
        }
    }

    // 犯罪中。臨戦態勢範囲にプレイヤーが入ったら追跡を始める
    // 巡回するグループのメンバーは、犯罪中は自分のルートを巡回する(巡回中も臨戦態勢範囲は確認する)
    private void UpdateIdle()
    {
        bool isPatrolling = _patrol != null && _group != null && _patrol.Tick(this, _group, moveSpeed, Time.fixedDeltaTime);
        if (!isPatrolling) _move.Stop();

        if (ScanEngageRange()) return;
        TryStartFlee();
    }

    private void UpdateChase()
    {
        _isSurrounding = false;

        // 標的が倒れた・ホログラムが消えた時は、近くに別の標的がいればそちらを狙う
        if (!IsTargetValid() && TryEngageInRange(engageRange, true)) return;

        if (!IsTargetValid() || IsTargetHidden() || HasLostTarget() || HasTargetLeftEventArea() || IsTooFarFromHome())
        {
            ClearTarget();
            _state = State.Return;
            ReleaseAttackSlot();
            return;
        }

        // 追っている標的より優先度が高い標的(ホログラム)に気付いたら、そちらを狙う
        if (!isTargetHologram) ScanHigherPriorityTarget();

        // プレイヤーと接敵していない時(ホログラムを追っている時)は、警察が来たら逃げる
        if (_targetPlayer == null && TryStartFlee()) return;

        Vector3 toTarget = GetFlatDirection(_target.position);
        if (!TryAcquireAttackSlot())
        {
            _isSurrounding = true;
            Surround(toTarget);
            return;
        }

        if (toTarget.magnitude > _attackStartDistance)
        {
            _move.MoveTo(ClampToEventArea(_target.position), moveSpeed);
            return;
        }

        _move.Stop();
        _move.FaceTowards(toTarget);
        if (_attackCooldown <= 0f) StartAttack();
    }

    // 攻撃中。chargeTime秒溜めてから、hitActiveTime秒間攻撃判定を出し、追跡に戻る
    private void UpdateAttack()
    {
        _move.Stop();
        _attackElapsed += Time.fixedDeltaTime;

        // 溜め中も、攻撃を始めた時にターゲットがいた方向を向き続ける(ターゲットは追いかけない)
        // 位置ではなく方向で持つので、自分の位置が少しずれても狙いが後ろへひっくり返らない
        _move.FaceTowards(_attackAimDirection);

        if (_attackElapsed < _chargeTime) return;

        if (_attackPhase.Value == CSE_VillainAttackPhase.Charge)
        {
            SetAttackPhase(CSE_VillainAttackPhase.Hit);
        }

        if (_attackElapsed < _chargeTime + _hitActiveTime)
        {
            HitPlayers();
            return;
        }

        SetAttackPhase(CSE_VillainAttackPhase.None);
        _attackCooldown = _attackInterval;
        _state = State.Chase;
    }

    // 戻り先へ戻る。着いたら犯罪を再開する
    // 巡回するグループのメンバーは、自分のルートの今の進み具合の位置へ合流する。それ以外はスポーン位置へ戻る
    // 戻っている間は、プレイヤーが臨戦態勢範囲に入っても追跡しない(攻撃された時の反撃はHandleDamagedByで行う)
    private void UpdateReturn()
    {
        if (TryStartFlee()) return;

        if (_patrol != null && _group != null)
        {
            bool hasRejoined = _patrol.TickReturn(this, _group, moveSpeed, out bool isPatrol);
            if (isPatrol)
            {
                if (hasRejoined) _state = State.Idle;
                return;
            }
        }

        // 経路に沿った残りの距離で到着を判定する(曲がり角や障害物を考慮するため)
        _move.MoveTo(_homePosition, moveSpeed);
        if (!_move.IsNearDestination(_arriveDistance)) return;

        _move.Stop();
        transform.rotation = _homeRotation;
        _state = State.Idle;
    }

    // 攻撃枠が無い間、ターゲットを取り囲むように広がり、ターゲットの方を向いて様子を見る
    private void Surround(Vector3 toTarget)
    {
        float slotAngle = GetSurroundSlotAngle(toTarget, out Vector3 front);

        // 決まった位置の近くにいれば、止まってターゲットを見る
        Vector3 slotPoint = GetSurroundPoint(front, slotAngle);
        if (GetFlatDirection(slotPoint).magnitude <= _surroundTolerance)
        {
            _move.Stop();
            _move.FaceTowards(toTarget);
            return;
        }

        // 円に沿って回り込むよう、今いる角度から surroundStepAngle 度だけ進めた円の上を目的地にする
        Vector3 fromTarget = -toTarget;
        float currentAngle = fromTarget.sqrMagnitude > 0f ? Vector3.SignedAngle(front, fromTarget, Vector3.up) : slotAngle;
        float nextAngle = Mathf.MoveTowardsAngle(currentAngle, slotAngle, _surroundStepAngle);

        Vector3 destination = ClampToEventArea(GetSurroundPoint(front, nextAngle));
        _move.MoveToFacing(destination, moveSpeed * _surroundSpeedMultiplier, toTarget);
    }

    // 取り囲む時に並ぶ角度(扇の中心frontからの角度、右が+)
    // 扇の中心は、ターゲットから見た取り囲んでいるメンバーの平均位置の方向(1人なら今いる方向)
    // 同じターゲットを取り囲んでいるグループのメンバーを、左にいる人から順に扇の上へ等間隔に並べる
    private float GetSurroundSlotAngle(Vector3 toTarget, out Vector3 front)
    {
        front = toTarget.sqrMagnitude > 0f ? -toTarget.normalized : -transform.forward;
        if (_group == null) return 0f;

        _group.GetSurroundOrder(this, _target, out front, out int index, out int count);
        if (count <= 1) return 0f;

        return Mathf.Lerp(-_surroundArcAngle, _surroundArcAngle, (float)index / (count - 1));
    }

    // 扇の中心(front)から angle 度の方向に、ターゲットから watchDistance 離れた位置
    // 壁の向こうなど、ターゲットからまっすぐ行けない位置の時は、壁に当たる手前にする
    private Vector3 GetSurroundPoint(Vector3 front, float angle)
    {
        Vector3 point = _target.position + Quaternion.Euler(0f, angle, 0f) * front * _watchDistance;

        // ジャンプ中などでターゲットの足元にNavMeshが無い時は、そのままの位置にする(NavMeshAgentが近い所へ向かう)
        if (!NavMesh.SamplePosition(_target.position, out NavMeshHit origin, _navMeshSampleRadius, NavMesh.AllAreas)) return point;

        return NavMesh.Raycast(origin.position, point, out NavMeshHit hit, NavMesh.AllAreas) ? hit.position : point;
    }

    // グループに属していなければ、常に攻撃できる
    private bool TryAcquireAttackSlot()
    {
        return _group == null || _group.TryAcquireAttackSlot(this);
    }

    private void ReleaseAttackSlot()
    {
        _group?.ReleaseAttackSlot(this);
    }

    // 攻撃の段階を変える(サーバー、またはオフライン)。オフラインはOnValueChangedが呼ばれないので直接鳴らす
    private void SetAttackPhase(CSE_VillainAttackPhase phase)
    {
        CSE_VillainAttackPhase previous = _attackPhase.Value;
        _attackPhase.Value = phase;
        if (!IsSpawned) PlayAttackSe(previous, phase);
    }

    public override void OnNetworkSpawn()
    {
        _attackPhase.OnValueChanged += PlayAttackSe;
    }

    public override void OnNetworkDespawn()
    {
        _attackPhase.OnValueChanged -= PlayAttackSe;
    }

    // 攻撃の始まりを、全員の端末でその場で鳴らす
    // (攻撃の予兆のSEは、予告のエフェクトが光るのと同じ時に、CS_VillainAttackVisualが鳴らす)
    private void PlayAttackSe(CSE_VillainAttackPhase previous, CSE_VillainAttackPhase current)
    {
        if (previous == current) return;

        if (current == CSE_VillainAttackPhase.Hit) CS_SoundManager.instance?.PlaySe(CSE_SeId.VillainAttack, transform.position);
    }

    private void StartAttack()
    {
        _state = State.Attack;
        _attackElapsed = 0f;
        Vector3 toTarget = GetFlatDirection(_target.position);
        _attackAimDirection = toTarget.sqrMagnitude > 0f ? toTarget : transform.forward;
        _damagedTargets.Clear();
        SetAttackPhase(CSE_VillainAttackPhase.Charge);
    }

    // 正面の攻撃範囲(hitCenter)にいるプレイヤーのうち、今回の攻撃でまだ当たっていない相手にダメージを与える
    private void HitPlayers()
    {
        CS_AttackHitDetector.FindTargets(transform, _attackData, _targetLayers, _hitBuffer, _hitTargets);

        AttackContext context = new AttackContext(transform, 0);
        foreach (IDamageable target in _hitTargets)
        {
            if (!(target is CS_PlayerHealth)) continue;   // 悪人同士では当たらない
            if (!_damagedTargets.Add(target)) continue;   // 判定が出ている間も、同じ相手には1回だけ当てる

            float damage = _attackData.CalculateDamage(context, target) * _stats.attackPower;
            target.TakeDamage(damage);
            _attackData.OnHit(context, target);
        }
    }

    // 攻撃中にノックバックしたら、攻撃を中断して追跡に戻る(サーバーのみ呼ばれる)
    // スーパーアーマーがオンの間は攻撃中にノックバックしないので、ここで中断されるのはオフの時だけ
    // 奇襲(CS_PlayerAmbush)で狙われた時に、duration秒その場で止める(サーバー、またはオフラインで呼ぶ)
    public void Freeze(float duration)
    {
        if (!hasAuthority || duration <= 0f) return;

        _freezeRemaining = Mathf.Max(_freezeRemaining, duration);
        _move.Stop();
        HandleKnockbackStarted();   // 攻撃中なら中断する(ノックバックと同じ)
    }

    // 止めていたのをやめて、すぐに動き出させる(奇襲が中止された時など)
    public void Unfreeze()
    {
        _freezeRemaining = 0f;
    }

    private void HandleKnockbackStarted()
    {
        if (_state != State.Attack) return;

        SetAttackPhase(CSE_VillainAttackPhase.None);
        _attackCooldown = _attackInterval;
        _state = State.Chase;
    }

    // 攻撃されたら、臨戦態勢でなければ反撃する(サーバーのみ呼ばれる)
    // 攻撃者が警察ならその警察を、それ以外は近くのプレイヤー(いなければ警察)を狙う
    // onDamagedByは撃退より先に呼ばれるので、HPが0になった(撃退される)攻撃には反撃しない
    private void HandleDamagedBy(GameObject attacker, float damage)
    {
        if (isEngaged || _health.currentHp <= 0f) return;

        // 警察に攻撃されたら逃げる(プレイヤーと接敵している間は、上で戻っているので逃げない)
        CS_PoliceBrain police = attacker != null ? attacker.GetComponentInParent<CS_PoliceBrain>() : null;
        if (IsValidTarget(police))
        {
            if (_fleeFromPolice) StartFlee(police.transform);
            return;
        }

        // 反撃なので、ホログラムではなく攻撃してきたプレイヤー(の候補)を狙う
        TryEngageInRange(_counterSearchRange, false);
    }

    // 一定間隔ごとに、臨戦態勢範囲に陽動ホログラム・プレイヤーがいないか確認する
    private bool ScanEngageRange()
    {
        if (!TickScanTimer()) return false;

        return TryEngageInRange(engageRange, true, true);
    }

    // 一定間隔ごとに、臨戦態勢範囲に今の標的より優先度が高い標的がないか確認し、あれば切り替える
    // 陽動ホログラムは常に優先する
    private void ScanHigherPriorityTarget()
    {
        if (!TickScanTimer()) return;

        Transform hologram = FindNearestHologram(engageRange);
        if (hologram != null) SetTarget(hologram, null);
    }

    // 確認する間隔(scanInterval)がたったか
    private bool TickScanTimer()
    {
        _scanTimer -= Time.fixedDeltaTime;
        if (_scanTimer > 0f) return false;

        _scanTimer = _scanInterval;
        return true;
    }

    // 指定範囲で一番近い標的を探し、見つかったら追跡を始める
    // 優先度は 陽動ホログラム > プレイヤー(警察は標的にせず、逃げる。TryStartFlee)
    // includeHolograms: 陽動ホログラムも探すか(見つかればプレイヤーより優先する)
    // useSight: プレイヤーは正面の視野(noticeAngle)にいる時だけ気付くか(犯罪中・巡回中の確認だけtrue)
    private bool TryEngageInRange(float range, bool includeHolograms, bool useSight = false)
    {
        Transform hologram = includeHolograms ? FindNearestHologram(range) : null;
        if (hologram != null)
        {
            SetTarget(hologram, null);
            return true;
        }

        CS_PlayerHealth player = FindNearestPlayer(range, useSight);
        if (player == null) return false;

        SetTarget(player.transform, player);
        return true;
    }

    // ========================================
    // 警察から逃げる
    // ========================================

    // 一定間隔ごとに、_fleeRange m以内に警察がいないか確認し、いれば逃げ始める
    private bool TryStartFlee()
    {
        if (!_fleeFromPolice || !TickFleeScanTimer()) return false;

        CS_PoliceBrain police = FindNearestPolice(_fleeRange);
        if (police == null) return false;

        StartFlee(police.transform);
        return true;
    }

    // 逃走を始める(追っている標的・攻撃枠は手放す)
    private void StartFlee(Transform from)
    {
        if (_state == State.Attack) SetAttackPhase(CSE_VillainAttackPhase.None);
        ClearTarget();
        ReleaseAttackSlot();
        _fleeFrom = from;
        _fleeCalmTimer = 0f;
        _state = State.Flee;
    }

    // 逃走中。警察と反対の方へ走り、警察が離れたら戻る。プレイヤーが視界に入ったら、プレイヤーとの戦闘に移る
    private void UpdateFlee()
    {
        // 視界に入ったプレイヤーとは戦う(接敵したら逃げない)
        if (TickScanTimer())
        {
            CS_PlayerHealth player = FindNearestPlayer(engageRange, true);
            if (player != null)
            {
                _fleeFrom = null;
                SetTarget(player.transform, player);
                return;
            }
        }

        // 一番近い警察を調べ直す。いない状態が続いたら戻る
        if (TickFleeScanTimer())
        {
            CS_PoliceBrain police = FindNearestPolice(_fleeSafeDistance);
            _fleeFrom = police != null ? police.transform : null;
        }
        if (_fleeFrom == null || !_fleeFrom.gameObject.activeInHierarchy)
        {
            _fleeCalmTimer += Time.fixedDeltaTime;
            if (_fleeCalmTimer >= _fleeCalmTime)
            {
                _fleeFrom = null;
                _state = State.Return;
            }
            return;
        }
        _fleeCalmTimer = 0f;

        // 警察と反対の方へ、_fleeStepDistance m先を目的地にして走る(NavMeshの上に収める)
        Vector3 away = transform.position - _fleeFrom.position;
        away.y = 0f;
        if (away.sqrMagnitude < 0.0001f) away = -transform.forward;
        Vector3 destination = transform.position + away.normalized * _fleeStepDistance;
        if (NavMesh.SamplePosition(destination, out NavMeshHit hit, _fleeStepDistance, NavMesh.AllAreas)) destination = hit.position;

        _move.MoveTo(ClampToEventArea(destination), moveSpeed * _fleeSpeedMultiplier);
    }

    // 近くの警察を調べる間隔(scanInterval)がたったか
    private bool TickFleeScanTimer()
    {
        _fleeScanTimer -= Time.fixedDeltaTime;
        if (_fleeScanTimer > 0f) return false;

        _fleeScanTimer = _scanInterval;
        return true;
    }

    // 標的を設定して追跡を始める(player: 標的がプレイヤーの時のHP。それ以外の時はnull)
    // 警察かどうかは標的から調べる(仲間から知らされた時も同じように扱えるように)
    // notifyGroup: 臨戦態勢になった時に、同じグループの仲間へ知らせるか(仲間から知らされて臨戦態勢になる時はfalse)
    private void SetTarget(Transform target, CS_PlayerHealth player, bool notifyGroup = true)
    {
        bool wasEngaged = isEngaged;
        _target = target;
        _targetPlayer = player;
        _targetPolice = player == null ? target.GetComponentInParent<CS_PoliceBrain>() : null;
        _targetHide = player != null ? player.GetComponent<CS_PlayerHide>() : null;
        _state = State.Chase;
        if (_patrol != null) _patrol.StopCrimeAction();   // 犯罪実行役は、犯罪の動作をやめて戦う

        // 追跡を始めた時点では見えている・範囲の中にいるものとして数え直す
        _sightCheckTimer = _scanInterval;
        _outsideAreaTime = 0f;

        if (!wasEngaged && notifyGroup)
        {
            // プレイヤーを新しく見つけた時は、警察が発見した時と同じSEを鳴らす(仲間から知らされた悪人は鳴らさない。重ならないように)
            if (player != null) CS_NetworkSoundPlayer.instance?.PlaySeForEveryone(CSE_SeId.PoliceSpotted, transform.position);

            // 新しく臨戦態勢になった時だけ知らせる(追跡中に標的を切り替えた時は知らせない)
            _group?.NotifyEngaged(this, target, player);
        }
    }

    // 同じグループの仲間が標的を見つけた時に呼ばれる(CS_VillainGroup.NotifyEngagedから。サーバーのみ)
    // 犯罪中なら、仲間と同じ標的を追跡し始める(帰還中・既に臨戦態勢の時は何もしない)
    public void OnAllyEngaged(Transform target, CS_PlayerHealth player)
    {
        if (!enabled || _state != State.Idle) return;
        if (target == null || (player != null && !IsValidTarget(player))) return;
        if (player != null && player.TryGetComponent(out CS_PlayerHide hide) && hide.isHidden) return;   // 隠れているプレイヤーは追わない
        if (IsOutsideConfinedArea(target.position)) return;

        SetTarget(target, player, false);
    }

    // 狙っているプレイヤーを全クライアントへ知らせる(変わった時だけ送られる)
    private void SyncTargetPlayer()
    {
        if (!IsSpawned) return;

        ulong id = isEngaged && _targetPlayer != null ? _targetPlayer.NetworkObjectId : _noTargetPlayer;
        if (_targetPlayerId.Value != id) _targetPlayerId.Value = id;
    }

    // 正面の視界で見張っている間(犯罪中・巡回中で、止められていない時)の視界の半径を全クライアントへ知らせる
    // 範囲の中に留まる悪人(レイドのボス)は、視界ではなくイベントの範囲で見つけるので表示しない
    private void SyncSightRange()
    {
        bool isWatching = enabled && _state == State.Idle && !isFrozen && !_isConfinedToEventArea
            && (_knockback == null || !_knockback.isKnockedBack);
        _offlineSightRange = isWatching ? engageRange : 0f;
        if (IsSpawned && _sightRange.Value != _offlineSightRange) _sightRange.Value = _offlineSightRange;
    }

    // playerRootのプレイヤーに気づいて狙っているか(全クライアントで参照可)
    // サーバー・オフラインは標的をそのまま見る。クライアントは同期されたNetworkObjectIdで見る(1フレームほど遅れる)
    public bool IsTargeting(Transform playerRoot)
    {
        if (hasAuthority) return isEngaged && _target != null && _target.root == playerRoot;
        if (!playerRoot.TryGetComponent(out NetworkObject networkObject)) return false;

        return _targetPlayerId.Value == networkObject.NetworkObjectId;
    }

    private void ClearTarget()
    {
        _target = null;
        _targetPlayer = null;
        _targetPolice = null;
        _targetHide = null;
    }

    // 追っているプレイヤーが隠れたか(SAなどでハイドポイントの隠れられる箱に入った。サーバーが決めて全員に同期している値)
    // 近づかれていても見失う(追跡をやめて戻る)
    private bool IsTargetHidden()
    {
        return _targetHide != null && _targetHide.isHidden;
    }

    // 標的がまだ狙える状態か(プレイヤーは倒れていない、警察は消える演出中でない、ホログラムは消えていない)
    private bool IsTargetValid()
    {
        if (_target == null) return false;   // Destroy(Despawn)されたホログラム・プレイヤー・警察もnull扱いになる

        if (_targetPlayer != null) return IsValidTarget(_targetPlayer);
        if (_targetPolice != null) return IsValidTarget(_targetPolice);
        return true;
    }

    // 指定範囲で、見えている(煙幕に遮られていない)一番近い陽動ホログラムを探す
    // ホログラムはコライダーを持たないので、展開中のホログラムの一覧から探す
    private Transform FindNearestHologram(float range)
    {
        Vector3 eyePosition = transform.position + Vector3.up * _eyeHeight;
        Transform nearest = null;
        float nearestSqr = range * range;
        foreach (CS_Hologram hologram in CS_Hologram.activeHolograms)
        {
            Vector3 position = hologram.transform.position;
            float sqr = (position - transform.position).sqrMagnitude;
            if (sqr > nearestSqr) continue;
            if (IsOutsideConfinedArea(position)) continue;

            // 煙幕の中にある・煙幕越しのホログラムは見えない
            if (CS_SmokeScreen.IsLineBlocked(eyePosition, position)) continue;

            nearest = hologram.transform;
            nearestSqr = sqr;
        }
        return nearest;
    }

    // 指定範囲で、見えている(煙幕に遮られていない)一番近いプレイヤーを探す
    // useSight: 正面の視野(noticeAngle)の外にいるプレイヤー・壁などの向こうにいるプレイヤーは見つけない
    private CS_PlayerHealth FindNearestPlayer(float range, bool useSight = false)
    {
        int count = OverlapTargets(range);

        Vector3 eyePosition = transform.position + Vector3.up * _eyeHeight;
        CS_PlayerHealth nearest = null;
        float nearestSqr = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            CS_PlayerHealth player = _hitBuffer[i].GetComponentInParent<CS_PlayerHealth>();
            if (!IsValidTarget(player)) continue;
            if (IsOutsideConfinedArea(player.transform.position)) continue;
            if (useSight && !IsInSight(player.transform.position)) continue;

            // 煙幕の中にいる標的・煙幕越しの標的は見えない(近くにいても気付かない)
            if (CS_SmokeScreen.IsLineBlocked(eyePosition, _hitBuffer[i].bounds.center)) continue;

            // ハイドポイントに張り付いているプレイヤーには気付かない(ハイドを抜けるか、近づくと気付く)
            if (CS_PlayerHide.IsConcealedFrom(player.transform, transform.position)) continue;

            // 視界で探す時は、壁などの向こうにいるプレイヤーには気付かない(警察の視界と同じ判定)
            if (useSight && !CS_PoliceLineOfSight.IsClear(eyePosition, _hitBuffer[i].bounds.center, player.transform)) continue;

            float sqr = (player.transform.position - transform.position).sqrMagnitude;
            if (sqr >= nearestSqr) continue;

            nearest = player;
            nearestSqr = sqr;
        }
        return nearest;
    }

    // 自分の周りrangeの中のコライダーを_hitBufferに集め、数を返す
    // 入れ物がいっぱいになったら(溢れた物があるかもしれないので)、大きくして集め直す(溢れた所に標的がいて、見落とさないように)
    private int OverlapTargets(float range)
    {
        int count = Physics.OverlapSphereNonAlloc(transform.position, range, _hitBuffer, _targetLayers, QueryTriggerInteraction.Ignore);
        while (count >= _hitBuffer.Length && _hitBuffer.Length < _maxHitBufferSize)
        {
            _hitBuffer = new Collider[Mathf.Min(_hitBuffer.Length * 2, _maxHitBufferSize)];
            count = Physics.OverlapSphereNonAlloc(transform.position, range, _hitBuffer, _targetLayers, QueryTriggerInteraction.Ignore);
        }
        return count;
    }

    // 正面の視野(左右noticeAngle度)の中か。真上・真下など水平方向に離れていない時は見えている扱い
    private bool IsInSight(Vector3 position)
    {
        Vector3 toTarget = GetFlatDirection(position);
        Vector3 forward = new Vector3(transform.forward.x, 0f, transform.forward.z);
        if (toTarget.sqrMagnitude < 0.0001f || forward.sqrMagnitude < 0.0001f) return true;

        return Vector3.Angle(forward, toTarget) <= _noticeAngle;
    }

    // 指定範囲で、見えている(煙幕に遮られていない)一番近い警察を探す
    private CS_PoliceBrain FindNearestPolice(float range)
    {
        int count = OverlapTargets(range);

        Vector3 eyePosition = transform.position + Vector3.up * _eyeHeight;
        CS_PoliceBrain nearest = null;
        float nearestSqr = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            CS_PoliceBrain police = _hitBuffer[i].GetComponentInParent<CS_PoliceBrain>();
            if (!IsValidTarget(police)) continue;
            if (IsOutsideConfinedArea(police.transform.position)) continue;

            // 煙幕の中にいる・煙幕越しの警察は見えない(プレイヤーと同じ)
            if (CS_SmokeScreen.IsLineBlocked(eyePosition, _hitBuffer[i].bounds.center)) continue;

            float sqr = (police.transform.position - transform.position).sqrMagnitude;
            if (sqr >= nearestSqr) continue;

            nearest = police;
            nearestSqr = sqr;
        }
        return nearest;
    }

    private bool IsValidTarget(CS_PlayerHealth player)
    {
        return player != null && !player.isDead;
    }

    // 消える演出中の警察は行動が止まっている(CS_PoliceBrainが無効になる)ので、標的にしない
    private bool IsValidTarget(CS_PoliceBrain police)
    {
        return police != null && police.isActiveAndEnabled;
    }

    // 追跡中の標的を見失ったか(警察と同じく、scanInterval秒ごとに見えているかを調べ、見えていなければすぐ見失う)
    // 範囲の中に留まる悪人(レイドのボス)は、視界では見失わない(範囲の外に出た時だけあきらめる)
    private bool HasLostTarget()
    {
        if (_isConfinedToEventArea) return false;

        _sightCheckTimer -= Time.fixedDeltaTime;
        if (_sightCheckTimer > 0f) return false;

        _sightCheckTimer = _scanInterval;
        return !IsTargetVisible();
    }

    // 追跡中の標的が見えているか(視野角は見ない。CS_PoliceVision.IsVisibleの、追跡中の標的の判定と同じ条件)
    private bool IsTargetVisible()
    {
        Vector3 eyePosition = transform.position + Vector3.up * _eyeHeight;
        Vector3 targetPosition = _target.TryGetComponent(out Collider targetCollider) ? targetCollider.bounds.center : _target.position;

        Vector3 flatToTarget = targetPosition - eyePosition;
        flatToTarget.y = 0f;
        if (flatToTarget.sqrMagnitude > _loseSightDistance * _loseSightDistance) return false;

        if (CS_SmokeScreen.IsLineBlocked(eyePosition, targetPosition)) return false;
        if (_targetPlayer != null && CS_PlayerHide.IsConcealedFrom(_target, transform.position)) return false;

        return CS_PoliceLineOfSight.IsClear(eyePosition, targetPosition, _target);
    }

    // ターゲットがランダムイベントの範囲の外に出てから、あきらめる時間がたったか
    private bool HasTargetLeftEventArea()
    {
        if (!_hasEventArea) return false;

        if (IsInEventArea(_target.position))
        {
            _outsideAreaTime = 0f;
            return false;
        }

        _outsideAreaTime += Time.fixedDeltaTime;
        return _outsideAreaTime >= _leaveAreaGiveUpTime;
    }

    // 位置がランダムイベントの範囲の中か(水平方向)
    private bool IsInEventArea(Vector3 position)
    {
        Vector3 offset = position - _eventAreaCenter;
        offset.y = 0f;
        return offset.sqrMagnitude <= _eventAreaRadius * _eventAreaRadius;
    }

    // 範囲の中に留まる悪人(レイドのボス)は、目的地を範囲の中に収める(範囲の外へは追わない)
    private Vector3 ClampToEventArea(Vector3 destination)
    {
        if (!_isConfinedToEventArea) return destination;

        Vector3 offset = destination - _eventAreaCenter;
        float height = offset.y;
        offset.y = 0f;
        if (offset.sqrMagnitude <= _eventAreaRadius * _eventAreaRadius) return destination;

        Vector3 clamped = _eventAreaCenter + offset.normalized * _eventAreaRadius;
        clamped.y = _eventAreaCenter.y + height;
        return clamped;
    }

    // 標的が範囲の外にいて、見つけてはいけないか(範囲の中に留まる悪人のみ)
    private bool IsOutsideConfinedArea(Vector3 position)
    {
        return _isConfinedToEventArea && !IsInEventArea(position);
    }

    // 戻り先から leashRange 以上離れたか(巡回するグループはルートの今の位置、それ以外はスポーン位置から測る)
    private bool IsTooFarFromHome()
    {
        Vector3 offset = transform.position - _homePosition;
        if (_group != null && _group.TryGetPatrolTarget(this, 0f, out _, out Vector3 patrolPosition, out _, out _))
        {
            offset = transform.position - patrolPosition;
            offset.y = 0f;   // ルートの位置は足元(NavMeshの上)なので、高さは比べない
        }
        return offset.sqrMagnitude > _leashRange * _leashRange;
    }

    // 目的地までの水平方向のベクトル(長さ = 距離)
    private Vector3 GetFlatDirection(Vector3 destination)
    {
        Vector3 direction = destination - transform.position;
        direction.y = 0f;
        return direction;
    }
}
