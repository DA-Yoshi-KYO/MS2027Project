/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-09-24 | 初回作成
 * 2026-11-13 | 復活後の無敵中のプレイヤーは、狙わない・追いかけない・攻撃を当てないようにした(仕様書「リスポーン」: この間は警察に視認されない。Issue #453)
 * 2026-11-28 | 悪人は、見つけても標的にしないようにした(Issue #570)
 * 2026-11-29 | 見回し(CS_PoliceLookAround)に合わせて、視界の向きを体の正面から左右にずらせるようにした
 * 2026-11-29 | 追跡している標的がSAを使っている間は、目で追い続けて、すぐには見失わないようにした(CS_PoliceSAChase。警察だけ)
 * 2026-11-29 | 遠距離攻撃の間も同じように目で追えるようにした。目で追う間は、頭が見えていれば見えていることにする
 * ================================================ */

using UnityEngine;

/// <summary>
/// 警察の視界を管理するクラス
/// 視界に映っている標的(プレイヤー・陽動ホログラム)の中から、追うべき標的を選ぶ
/// 悪人は、見つけても標的にしない(警察は悪人を追わない・倒さない)
/// </summary>
public class CS_PoliceVision : MonoBehaviour
{
    // 標的の優先度(大きいほど優先)
    // 陽動ホログラムは、気付いたら引き付けられるよう最優先にする
    public const int noTargetPriority = 0;
    public const int playerPriority = 2;
    public const int hologramPriority = 3;

    // 変身中のプレイヤーに付くタグ(CS_PlayerTransformationが変身状態に合わせて切り替える)
    private const string _transformedPlayerTag = "PlayerTransformation";

    // 周囲のコライダーを集める際に使い回すバッファ(判定のたびに配列を確保しないため)
    private readonly Collider[] _overlapBuffer = new Collider[32];

    // 発見視界の視野角度(視野全体の幅)
    private float _viewAngle = 0.0f;

    // 発見視界の視野距離(実際に目視でき、見つけてしまう視界)
    private float _viewDistance = 0.0f;

    // 巡回時の視界の視野角度・視野距離(判定の大きい視界。プレイヤーが入ると、怪しんで近づいてくる。発見視界より大きい時だけ使う)
    private float _suspicionAngle = 0.0f;
    private float _suspicionDistance = 0.0f;

    // 視野の高さ(目の高さから、上下にこの距離以内の標的だけが見える)
    private float _viewHeight = 0.0f;

    // 初期化処理を行わずに判定するのを防ぐためのフラグ
    private bool _isInitialized = false;

    // 視界の向きの、体の正面からのずれ(度。右が正。見回しをしない物は0のまま)
    private float _lookYaw = 0.0f;

    // 追跡している標的(追跡していなければnull)と、SA中の追跡をするか(警察だけ。同じ視界を使う巡回ドローンはしない)
    private Transform _chasedTarget = null;
    private bool _canTrackSA = false;

    [Header("＝＝＝ 視界 ＝＝＝")]
    [SerializeField, Min(0f)]
    [Tooltip("transformの位置から目までの高さ")]
    private float _eyeHeight = 0.6f;

    [SerializeField, Min(0f)]
    [Tooltip("この距離以内なら、視野角に関係なく(背後でも)気付く")]
    private float _noticeDistance = 1.5f;

    [Header("＝＝＝ 追跡中のSA ＝＝＝")]
    [SerializeField]
    private CS_PoliceSAChase _saChase = new CS_PoliceSAChase();

    // transformの位置から目までの高さ(視界の表示にも使う)
    public float eyeHeight => _eyeHeight;

    // 発見視界の視野角度(視野全体の幅)
    public float viewAngle => _viewAngle;

    // 発見視界の視野距離
    public float viewDistance => _viewDistance;

    // 巡回時の視界の視野角度・視野距離
    public float suspicionAngle => _suspicionAngle;
    public float suspicionDistance => _suspicionDistance;

    // 視野の高さ
    public float viewHeight => _viewHeight;

    // 視野角に関係なく気付く距離
    public float noticeDistance => _noticeDistance;

    // 視界の向きの、体の正面からのずれ(度。右が正)
    public float lookYaw => _lookYaw;

    // 視界の中心の向き(水平方向。判定と表示で共通して使う)
    public Vector3 lookForward => Quaternion.AngleAxis(_lookYaw, Vector3.up) * new Vector3(transform.forward.x, 0.0f, transform.forward.z);

    /// <summary>
    /// 視界の向きを、体の正面から左右にずらすメソッド(見回しに合わせて呼ぶ)
    /// </summary>
    /// <param name="yaw">ずれの角度(度。右が正)</param>
    public void SetLookYaw(float yaw)
    {
        _lookYaw = yaw;
    }

    /// <summary>
    /// 追跡している標的を、SA中と同じように目で追い続けるメソッド(遠距離攻撃で距離を取っている間、判断のたびに呼ぶ)
    /// </summary>
    /// <param name="target">追跡している標的</param>
    public void KeepTracking(Transform target)
    {
        _saChase.Extend(target);
    }

    /// <summary>
    /// 警察の視界に関する初期化メソッド
    /// </summary>
    /// <param name="viewAngle">視野角度(視野全体の幅)</param>
    /// <param name="viewDistance">視野距離</param>
    /// <param name="viewHeight">視野の高さ(目の高さから、上下にこの距離以内の標的だけが見える)</param>
    public void Setting(float viewAngle, float viewDistance, float viewHeight)
    {
        Setting(viewAngle, viewDistance, viewHeight, viewAngle, 0.0f);
    }

    /// <summary>
    /// 警察の視界に関する初期化メソッド(巡回時の視界つき)
    /// 発見視界: 実際に目視でき、見つけてしまう視界(ゲーム中に見える視界) / 巡回時の視界: 判定の大きい視界(プレイヤーが入ると、怪しんで近づいてくる)
    /// </summary>
    /// <param name="viewAngle">発見視界の視野角度(視野全体の幅)</param>
    /// <param name="viewDistance">発見視界の視野距離</param>
    /// <param name="viewHeight">視野の高さ(目の高さから、上下にこの距離以内の標的だけが見える。2つの視界で共通)</param>
    /// <param name="suspicionAngle">巡回時の視界の視野角度(視野全体の幅)</param>
    /// <param name="suspicionDistance">巡回時の視界の視野距離(発見視界より大きい時だけ使う。0なら使わない)</param>
    public void Setting(float viewAngle, float viewDistance, float viewHeight, float suspicionAngle, float suspicionDistance)
    {
        _viewAngle = viewAngle;
        _viewDistance = viewDistance;
        _viewHeight = viewHeight;
        _suspicionAngle = suspicionAngle;
        _suspicionDistance = suspicionDistance;
        _isInitialized = true;
    }

    private void Awake()
    {
        _canTrackSA = TryGetComponent(out CS_PoliceBrain _);
    }

    // 追跡している標的がSAを使っているかは、短い時間の動きで分かるので、毎フレーム調べる
    private void Update()
    {
        if (_canTrackSA) _saChase.Watch(_chasedTarget);
    }

    /// <summary>
    /// 巡回時の視界の中にいるプレイヤーのうち、一番近いプレイヤー(怪しいプレイヤー)を探すメソッド
    /// 巡回時の視界が、発見視界より大きい時だけ使う。見つけた(発見視界に入った)ことにはならず、近づいて確かめるのに使う
    /// ホログラムは対象にしない
    /// </summary>
    /// <returns>怪しいプレイヤー(いなければnull)</returns>
    public Transform FindSuspect()
    {
        if (!_isInitialized || _suspicionDistance <= _viewDistance) return null;

        Transform best = null;
        float bestSqrDistance = float.MaxValue;
        int count = Physics.OverlapSphereNonAlloc(transform.position, _suspicionDistance, _overlapBuffer, CS_PoliceLayers.entityLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Transform candidate = GetTargetRoot(_overlapBuffer[i], out int candidatePriority);
            if (candidate == null || candidatePriority != playerPriority) continue;
            if (!IsVisible(_overlapBuffer[i].bounds.center, candidate, false, _suspicionDistance, _suspicionAngle)) continue;

            float sqrDistance = (candidate.position - transform.position).sqrMagnitude;
            if (sqrDistance >= bestSqrDistance) continue;

            best = candidate;
            bestSqrDistance = sqrDistance;
        }
        return best;
    }

    /// <summary>
    /// 視界に映っている標的の中から、追うべき標的を探すメソッド
    /// 優先度が高い標的 → 今追っている標的 → 近い標的 の順に選ぶ
    /// </summary>
    /// <param name="currentTarget">今追っている標的(いなければnull)</param>
    /// <param name="priority">見つけた標的の優先度</param>
    /// <returns>追うべき標的(見えていなければnull)</returns>
    public Transform FindTarget(Transform currentTarget, out int priority)
    {
        Transform bestTarget = null;
        float bestSqrDistance = float.MaxValue;
        priority = noTargetPriority;

        if (!_isInitialized) return null;

        _chasedTarget = currentTarget;
        bool isCurrentSeen = false;

        // プレイヤーは、Entityレイヤーのコライダーから探す
        // (警察自身もEntityだが、HPを持たないので標的にはならない)
        int count = Physics.OverlapSphereNonAlloc(transform.position, _viewDistance, _overlapBuffer, CS_PoliceLayers.entityLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider targetCollider = _overlapBuffer[i];
            Transform candidate = GetTargetRoot(targetCollider, out int candidatePriority);
            if (candidate == null || !IsVisible(targetCollider.bounds.center, candidate, candidate == currentTarget, _viewDistance, _viewAngle)) continue;

            if (candidate == currentTarget)
            {
                isCurrentSeen = true;
                _saChase.KeepSight(true);
            }

            SelectBetterTarget(candidate, candidatePriority, currentTarget, ref bestTarget, ref bestSqrDistance, ref priority);
        }

        // 陽動ホログラムはコライダーを持たないので、展開中のホログラムから探す
        foreach (CS_Hologram hologram in CS_Hologram.activeHolograms)
        {
            Transform candidate = hologram.transform;
            if (!IsVisible(candidate.position, candidate, candidate == currentTarget, _viewDistance, _viewAngle)) continue;

            SelectBetterTarget(candidate, hologramPriority, currentTarget, ref bestTarget, ref bestSqrDistance, ref priority);
        }

        // 追跡している標的がSA中なら、普段の視界から外れても、目で追い続ける
        if (!isCurrentSeen && _saChase.IsTracking(currentTarget) && IsTrackedThroughSA(currentTarget))
        {
            SelectBetterTarget(currentTarget, playerPriority, currentTarget, ref bestTarget, ref bestSqrDistance, ref priority);
        }

        return bestTarget;
    }

    /// <summary>
    /// 追跡していてSA中の標的を、まだ追えているかを判定するメソッド
    /// 視野の角度・高さと、ハイドポイントの隠れる効果は見ない(目で追っているので)。追える距離は、普段の視野より長い
    /// 物の陰に入っても、少しの間は追える。煙幕・光学迷彩などの、見えなくする効果は、普段と同じように効く
    /// </summary>
    /// <param name="target">追跡している標的</param>
    /// <returns>追えていればtrue</returns>
    private bool IsTrackedThroughSA(Transform target)
    {
        if (!target.TryGetComponent(out CS_PlayerHealth player) || !IsPlayerTargetable(player)) return false;

        Vector3 eyePosition = transform.position + Vector3.up * _eyeHeight;
        Vector3 targetPosition = target.TryGetComponent(out Collider targetCollider) ? targetCollider.bounds.center : target.position;
        if ((targetPosition - eyePosition).sqrMagnitude > _saChase.trackDistance * _saChase.trackDistance) return false;
        if (IsConcealedByEffect(eyePosition, targetPosition, target)) return false;

        bool isClear = CS_PoliceLineOfSight.IsClear(eyePosition, targetPosition, target)
            || CS_PoliceLineOfSight.IsClear(eyePosition, CS_PoliceLineOfSight.GetHeadPoint(target), target);
        return _saChase.KeepSight(isClear);
    }

    /// <summary>
    /// 候補が今までの一番良い標的より優先すべきなら、一番良い標的を候補に置き換えるメソッド
    /// 優先度が高い標的 → 今追っている標的 → 近い標的 の順に優先する
    /// </summary>
    /// <param name="candidate">候補の標的</param>
    /// <param name="candidatePriority">候補の優先度</param>
    /// <param name="currentTarget">今追っている標的(いなければnull)</param>
    /// <param name="bestTarget">今までの一番良い標的</param>
    /// <param name="bestSqrDistance">今までの一番良い標的までの距離の2乗</param>
    /// <param name="bestPriority">今までの一番良い標的の優先度</param>
    private void SelectBetterTarget(Transform candidate, int candidatePriority, Transform currentTarget,
        ref Transform bestTarget, ref float bestSqrDistance, ref int bestPriority)
    {
        // 今追っている標的は距離を最小として扱い、同じ優先度なら追い続ける(標的が頻繁に切り替わるのを防ぐ)
        float sqrDistance = candidate == currentTarget ? -1.0f : (candidate.position - transform.position).sqrMagnitude;

        if (candidatePriority < bestPriority) return;
        if (candidatePriority == bestPriority && sqrDistance >= bestSqrDistance) return;

        bestTarget = candidate;
        bestSqrDistance = sqrDistance;
        bestPriority = candidatePriority;
    }

    /// <summary>
    /// コライダーから、標的の本体(HPを持つオブジェクト)と優先度を取得するメソッド
    /// </summary>
    /// <param name="targetCollider">調べるコライダー</param>
    /// <param name="priority">標的の優先度</param>
    /// <returns>標的の本体(標的でなければnull)</returns>
    private Transform GetTargetRoot(Collider targetCollider, out int priority)
    {
        CS_PlayerHealth player = targetCollider.GetComponentInParent<CS_PlayerHealth>();
        if (player != null)
        {
            priority = playerPriority;
            return IsPlayerTargetable(player) ? player.transform : null;
        }

        priority = noTargetPriority;
        return null;
    }

    /// <summary>
    /// プレイヤーが変身中かを判定するメソッド
    /// タグで判定する(変身状態の確定はサーバーで行われ、サーバーを含む全員のタグが切り替わる)
    /// </summary>
    /// <param name="player">判定するプレイヤー</param>
    /// <returns>変身中ならtrue</returns>
    public static bool IsTransformed(CS_PlayerHealth player)
    {
        return player.CompareTag(_transformedPlayerTag);
    }

    /// <summary>
    /// プレイヤーが警察の攻撃対象になるかを判定するメソッド(生きていて、変身中で、復活後の無敵中でないプレイヤーだけが対象)
    /// 視界(標的を探す。巡回ドローンも同じ視界を使う)と攻撃判定(ダメージを与える)の両方で使う
    /// </summary>
    /// <param name="player">判定するプレイヤー</param>
    /// <returns>攻撃対象ならtrue</returns>
    public static bool IsPlayerTargetable(CS_PlayerHealth player)
    {
        return !player.isDead && IsTransformed(player) && !IsRespawnInvincible(player);
    }

    /// <summary>
    /// プレイヤーが復活後の無敵中かを判定するメソッド(この間は警察陣営に見つからない。仕様書「リスポーン」)
    /// 被弾後・パリー後の無敵では見つかるので、CS_PlayerHealth.isInvincibleではなく、復活後の無敵だけを見る
    /// 無敵の終わる時刻は全員に同期されているので、どこで呼んでもよい
    /// </summary>
    /// <param name="player">判定するプレイヤー</param>
    /// <returns>復活後の無敵中ならtrue</returns>
    public static bool IsRespawnInvincible(CS_PlayerHealth player)
    {
        return player.TryGetComponent(out CS_PlayerRespawn respawn) && respawn.isRespawnInvincible;
    }

    /// <summary>
    /// プレイヤーが、必殺技の「警察に見つからない」効果の間かを判定するメソッド(この間は、警察・防犯装置に見つからず、ダメージ・減点も受けない)
    /// 警察の視界は、効果の間にタグが通常に戻ることで見つからなくなる(CS_PlayerTransformation)が、タグを見ない防犯装置(ライト・レーザー・ドローンのテーザー)は、これで判定する
    /// 効果の状態は全員に同期されているので、どこで呼んでもよい
    /// </summary>
    /// <param name="player">判定するプレイヤー</param>
    /// <returns>警察に見つからない効果の間ならtrue</returns>
    public static bool IsHiddenFromPolice(CS_PlayerHealth player)
    {
        return player != null && player.TryGetComponent(out CS_PlayerCharacter character) && character.IsEffectActive(CSE_PlayerSpecialEffect.HiddenFromPolice);
    }

    /// <summary>
    /// 標的が視界に映っているかを判定するメソッド
    /// </summary>
    /// <param name="targetPosition">標的の中心の位置</param>
    /// <param name="targetRoot">標的の本体</param>
    /// <param name="isChasing">今追っている標的か(追っている標的は、階段を上り下りして高さが離れても見失わないよう、視野の高さを見ない)</param>
    /// <param name="viewDistance">使う視界の視野距離</param>
    /// <param name="viewAngle">使う視界の視野角度(視野全体の幅)</param>
    /// <returns>見えていればtrue</returns>
    private bool IsVisible(Vector3 targetPosition, Transform targetRoot, bool isChasing, float viewDistance, float viewAngle)
    {
        Vector3 eyePosition = transform.position + Vector3.up * _eyeHeight;

        // 目の高さから視野の高さより離れている標的は見えない(二階にいる標的など)
        Vector3 toTarget = targetPosition - eyePosition;
        if (!isChasing && Mathf.Abs(toTarget.y) > _viewHeight) return false;

        // 距離と角度は水平方向だけで判定する(高さの差で見えなくならないように)
        Vector3 flatToTarget = new Vector3(toTarget.x, 0.0f, toTarget.z);
        Vector3 flatForward = lookForward;

        float sqrDistance = flatToTarget.sqrMagnitude;
        if (sqrDistance > viewDistance * viewDistance) return false;

        // Vector3.Angleは正面からのずれ(0〜180度)を返すので、視野全体の幅の半分と比べる
        bool isNear = sqrDistance <= _noticeDistance * _noticeDistance;
        if (!isNear && Vector3.Angle(flatForward, flatToTarget) > viewAngle * 0.5f) return false;

        // ハイドポイントに張り付いているプレイヤーは見えない(ハイドを抜けるか、近づくと見える)
        if (CS_PlayerHide.IsConcealedFrom(targetRoot, transform.position)) return false;

        if (IsConcealedByEffect(eyePosition, targetPosition, targetRoot)) return false;

        // 目から標的までの間に遮るものが無ければ見えている
        return CS_PoliceLineOfSight.IsClear(eyePosition, targetPosition, targetRoot);
    }

    /// <summary>
    /// 煙幕・光学迷彩・ランダムイベントの効果で、標的が見えないかを判定するメソッド
    /// </summary>
    private static bool IsConcealedByEffect(Vector3 eyePosition, Vector3 targetPosition, Transform targetRoot)
    {
        // 煙幕の中にいる標的・煙幕越しの標的は見えない(近くにいても気付かない)
        if (CS_SmokeScreen.IsLineBlocked(eyePosition, targetPosition)) return true;

        // 光学迷彩で透明になっているプレイヤーは見えない(近くにいても気付かない)
        if (CS_OpticalCamo.IsConcealed(targetRoot)) return true;

        // ランダムイベントの範囲の中にいる標的は見えない(警察に探知されないイベントの開催中のみ。近くにいても気付かない)
        return CS_RandomEventManager.IsPoliceDetectionBlocked(targetPosition);
    }
}
