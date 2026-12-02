/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-09-24 | 初回作成
 * 2026-09-25 | チャージしてから攻撃判定を生成する方式に変更
 * 2026-10-28 | 攻撃判定を出した時のイベント(onAttackFired)を追加(吉田京志郎)
 * 2026-11-01 | チャージ中も標的を追い続け、攻撃判定は出す時の標的の方向へ出すように変更。攻撃後の硬直を追加
 * 2026-11-29 | 遠距離攻撃(弾を撃つ)を追加。高さが離れていて届かない相手には、近距離攻撃を始めないようにした
 * ================================================ */

using UnityEngine;

/// <summary>
/// 警察の攻撃を管理するクラス
/// 標的が攻撃範囲に入ったらチャージを始め、溜め終わったら一定時間残る攻撃判定(CS_PoliceAttackHitbox)を生成する
/// チャージ中も警察は標的を追いかけて移動し、攻撃判定は、溜め終わった時の標的の方向へ出す
/// チャージを始めた後は、標的が範囲外に離れても中断せずに攻撃する(その場合は空振りになる)
/// 攻撃判定を出した後は、一定時間(硬直時間)動けなくなる
/// 遠距離攻撃も同じ流れで、溜め終わったら攻撃判定の代わりに弾を撃つ(CS_PoliceShooter。どちらを使うかはCS_PoliceBrainが決める)
/// </summary>
[RequireComponent(typeof(CS_PoliceShooter))]
public class CS_PoliceAttack : MonoBehaviour
{
    // 攻撃力(近距離攻撃・遠距離攻撃)
    private float _attackPower = 0.0f;
    private float _rangedAttackPower = 0.0f;

    // 今のチャージが遠距離攻撃か
    private bool _isRangedCharge = false;

    private CS_PoliceShooter _shooter = null;

    // 次にチャージを始められるまでの残り時間
    private float _cooldownTimer = 0.0f;

    // チャージ中か・チャージが終わるまでの残り時間
    private bool _isCharging = false;
    private float _chargeTimer = 0.0f;

    // 今回のチャージにかける時間(溜め始めた時の溜め時間。途中で溜め時間が変わっても、進み具合が飛ばないよう覚えておく)
    private float _chargingDuration = 1.0f;

    // 次のチャージから使う溜め時間
    private float _chargeTime = 0.0f;

    // チャージ中の標的(攻撃判定はこの標的の方向へ出す。破棄された場合は、最後にいた位置を使う)
    private Transform _chargeTarget = null;

    // チャージ中の標的がいる位置(標的がいる間は毎フレーム更新する)
    private Vector3 _chargeTargetPosition = Vector3.zero;

    // 攻撃判定を出した後の硬直の残り時間
    private float _recoveryTimer = 0.0f;

    // 今出している攻撃判定(消えるまで覚えておく。スタンされた時に、すぐ消すため)
    private CS_PoliceAttackHitbox _activeHitbox = null;

    // 初期化処理を行わずに攻撃するのを防ぐためのフラグ
    private bool _isInitialized = false;

    [Header("＝＝＝ 攻撃 ＝＝＝")]
    [SerializeField, Min(0f)]
    [Tooltip("チャージを始める距離(警察と標的の中心同士の水平距離)")]
    private float _attackRange = 1.5f;

    [SerializeField, Min(0f)]
    [Tooltip("攻撃判定を出してから、次のチャージを始められるまでの間隔(秒)")]
    private float _attackInterval = 1.0f;

    [SerializeField, Min(0f)]
    [Tooltip("攻撃判定を出した後に、その場で動けなくなる時間(秒。硬直)")]
    private float _recoveryTime = 1.0f;

    [SerializeField, Min(1f)]
    [Tooltip("攻撃をするまでの溜め時間(秒)")]
    private float _attackChargeTime = 2.0f;

    [SerializeField, Min(0f)]
    [Tooltip("標的との高さの差がこれ(m)より大きい時は、攻撃判定が届かないので、チャージを始めない")]
    private float _meleeHeight = 2.0f;

    [Header("＝＝＝ 遠距離攻撃 ＝＝＝")]
    [SerializeField, Min(0.1f)]
    [Tooltip("弾を撃つまでの溜め時間(秒)")]
    private float _rangedChargeTime = 1.0f;

    [SerializeField, Min(0f)]
    [Tooltip("弾を撃ってから、次のチャージを始められるまでの間隔(秒)")]
    private float _rangedInterval = 2.0f;

    [SerializeField, Min(0f)]
    [Tooltip("弾を撃った後に、その場で動けなくなる時間(秒)")]
    private float _rangedRecoveryTime = 0.5f;

    [SerializeField, Min(1f)]
    [Tooltip("撃てる標的までの距離(m。高さ込み)")]
    private float _rangedRange = 20.0f;

    [Header("＝＝＝ 攻撃判定 ＝＝＝")]
    [SerializeField, Min(0f)]
    [Tooltip("攻撃判定を出す位置(警察の中心から標的の方向へどれだけ離すか)")]
    private float _hitboxForwardOffset = 1.0f;

    [SerializeField, Min(0.1f)]
    [Tooltip("攻撃判定の球の半径")]
    private float _hitboxRadius = 1.0f;

    [SerializeField, Min(0.1f)]
    [Tooltip("攻撃判定が残る時間(秒)")]
    private float _hitboxLifetime = 1.0f;

    // チャージを始める距離
    public float attackRange => _attackRange;

    // 次のチャージから使う溜め時間(秒)
    public float chargeTime => _chargeTime;

    // チャージ中か
    public bool isCharging => _isCharging;

    // 攻撃判定が出るまでの残り時間(秒。チャージしていない時は0)
    public float chargeRemaining => _isCharging ? Mathf.Max(0.0f, _chargeTimer) : 0.0f;

    // 今のチャージ全体の溜め時間(秒。近距離攻撃と遠距離攻撃で違うことがある)
    public float chargingDuration => _chargingDuration;

    // チャージの進み具合(0:開始直後 〜 1:溜め終わり。チャージしていない時は0)
    public float chargeProgress => _isCharging ? 1.0f - Mathf.Clamp01(_chargeTimer / _chargingDuration) : 0.0f;

    // 攻撃の硬直中か(攻撃判定を出した後、動けない間)
    public bool isRecovering => _recoveryTimer > 0.0f;

    // チャージ中の標的がいる位置(標的が破棄された場合は、最後にいた位置)
    public Vector3 chargeTargetPosition => _chargeTargetPosition;

    // 攻撃を出した時に呼ばれる(攻撃判定の中心・弾が出た位置, 攻撃の向き)。サーバー(またはオフライン)のみ。エフェクトなどの見た目が購読する
    public event System.Action<Vector3, Vector3> onAttackFired;

    private void Awake()
    {
        _shooter = GetComponent<CS_PoliceShooter>();
    }

    /// <summary>
    /// 警察の攻撃に関する初期化メソッド
    /// </summary>
    /// <param name="attackPower">近距離攻撃の攻撃力</param>
    /// <param name="rangedAttackPower">遠距離攻撃の攻撃力</param>
    public void Setting(float attackPower, float rangedAttackPower)
    {
        _attackPower = attackPower;
        _rangedAttackPower = rangedAttackPower;
        _chargeTime = _attackChargeTime;
        _isInitialized = true;
    }

    private void Update()
    {
        if (_cooldownTimer > 0.0f) _cooldownTimer -= Time.deltaTime;
        if (_recoveryTimer > 0.0f) _recoveryTimer -= Time.deltaTime;

        if (!_isCharging) return;

        // チャージ中は標的の位置を追い続ける(標的が破棄された場合は、最後にいた位置のまま)
        if (_chargeTarget != null) _chargeTargetPosition = _chargeTarget.position;

        // チャージを始めた後は、標的が範囲外に離れても中断せずに溜め終わるまで待つ
        _chargeTimer -= Time.deltaTime;
        if (_chargeTimer > 0.0f) return;

        _isCharging = false;
        if (_isRangedCharge) FireShot();
        else SpawnHitbox();
        _cooldownTimer = _isRangedCharge ? _rangedInterval : _attackInterval;
        _recoveryTimer = _isRangedCharge ? _rangedRecoveryTime : _recoveryTime;
    }

    /// <summary>
    /// 今の攻撃(チャージ中と、出している攻撃判定。硬直も含む)を中断するメソッド(スタンされた時に使う。チャージしていなくても呼んでよい)
    /// 中断した後は、攻撃の間隔が経つまで、新しいチャージを始められない
    /// </summary>
    public void CancelAttack()
    {
        _isCharging = false;
        _chargeTimer = 0.0f;
        _recoveryTimer = 0.0f;
        _chargeTarget = null;
        _cooldownTimer = _attackInterval;

        // 攻撃判定は、消えるまでの時間が残っていても、すぐ消す(Unityのnullチェックで、消えている場合は何もしない)
        if (_activeHitbox != null) Destroy(_activeHitbox.gameObject);
        _activeHitbox = null;
    }

    /// <summary>
    /// 標的が攻撃範囲内にいれば、攻撃のチャージを始めるメソッド
    /// </summary>
    /// <param name="target">攻撃する標的(HPを持つオブジェクト)</param>
    /// <returns>チャージを始めた場合はtrue</returns>
    public bool TryStartCharge(Transform target)
    {
        if (!_isInitialized || target == null || _isCharging || _cooldownTimer > 0.0f) return false;

        // 高さの差は無視し、水平方向の距離で攻撃範囲を判定する
        Vector3 toTarget = target.position - transform.position;
        toTarget.y = 0.0f;
        if (toTarget.sqrMagnitude > _attackRange * _attackRange) return false;

        // 足場の上など、高さが離れていて攻撃判定が届かない相手にはチャージを始めない
        Vector3 targetCenter = GetTargetCenter(target);
        if (Mathf.Abs(targetCenter.y - transform.position.y) > _meleeHeight) return false;

        // 壁越しの標的にはチャージを始めない(仲間から共有された標的は、自分からは見えていないことがある)
        if (!CS_PoliceLineOfSight.IsClear(transform.position, targetCenter, target)) return false;

        StartCharge(target, _chargeTime, false);
        return true;
    }

    /// <summary>
    /// 今の位置から標的を撃てれば、遠距離攻撃のチャージを始めるメソッド
    /// </summary>
    /// <param name="target">撃つ標的</param>
    /// <returns>チャージを始めた場合はtrue</returns>
    public bool TryStartRangedCharge(Transform target)
    {
        if (!_isInitialized || target == null || _isCharging || _cooldownTimer > 0.0f) return false;
        if (!TryGetAimPoint(transform.position, target, out _)) return false;

        StartCharge(target, _rangedChargeTime, true);
        return true;
    }

    /// <summary>
    /// 指定した位置に立った時に、標的を撃てるか(射程内で、視線が通るか)を判定し、狙う位置を求めるメソッド
    /// 体の中心が足場の角に隠れていても、頭が見えれば、頭を狙う
    /// </summary>
    /// <param name="bodyPosition">警察の中心の位置</param>
    /// <param name="target">標的</param>
    /// <param name="aimPoint">狙う位置(撃てない時は標的の中心)</param>
    /// <returns>撃てるならtrue</returns>
    public bool TryGetAimPoint(Vector3 bodyPosition, Transform target, out Vector3 aimPoint)
    {
        aimPoint = GetTargetCenter(target);
        Vector3 origin = _shooter.GetAimOrigin(bodyPosition);
        if ((aimPoint - origin).sqrMagnitude > _rangedRange * _rangedRange) return false;
        if (CS_PoliceLineOfSight.IsClear(origin, aimPoint, target)) return true;

        Vector3 head = CS_PoliceLineOfSight.GetHeadPoint(target);
        if (!CS_PoliceLineOfSight.IsClear(origin, head, target)) return false;

        aimPoint = head;
        return true;
    }

    // チャージを始める
    private void StartCharge(Transform target, float duration, bool isRanged)
    {
        _isCharging = true;
        _isRangedCharge = isRanged;
        _chargingDuration = duration;
        _chargeTimer = duration;
        _chargeTarget = target;
        _chargeTargetPosition = target.position;
        CS_NetworkSoundPlayer.instance?.PlaySeForEveryone(CSE_SeId.PoliceAttackWarning, transform.position);
    }

    // 溜め終わった時の標的の位置に向かって、弾を撃つ(撃った後の弾は曲がらないので、動けばよけられる)
    private void FireShot()
    {
        // 標的が物の陰に入っていても、その位置へ撃つ(弾は物に当たって消える)。標的が破棄された場合は、最後にいた位置を撃つ
        Vector3 aimPoint = _chargeTargetPosition;
        if (_chargeTarget != null) TryGetAimPoint(transform.position, _chargeTarget, out aimPoint);

        Vector3 muzzle = _shooter.Fire(aimPoint, _rangedAttackPower);
        onAttackFired?.Invoke(muzzle, GetAttackDirection());
        CS_NetworkSoundPlayer.instance?.PlaySeForEveryone(CSE_SeId.PoliceAttack, muzzle);
    }

    /// <summary>
    /// 溜め終わった時の標的の位置に向かって、攻撃判定を生成するメソッド
    /// </summary>
    private void SpawnHitbox()
    {
        Vector3 direction = GetAttackDirection();
        Vector3 center = transform.position + direction * _hitboxForwardOffset;

        // 攻撃判定には攻撃を出した位置(警察の中心)を渡し、そこから壁越しになる相手には当たらないようにする
        // 攻撃した警察(自分)も渡し、プレイヤー側が「警察に倒された」と判定できるようにする
        _activeHitbox = CS_PoliceAttackHitbox.Create(center, transform.position, gameObject, _attackPower, _hitboxRadius, _hitboxLifetime);
        onAttackFired?.Invoke(center, direction);
        CS_NetworkSoundPlayer.instance?.PlaySeForEveryone(CSE_SeId.PoliceAttack, center);
    }

    /// <summary>
    /// 標的の中心(コライダーがあればその中心、無ければTransformの位置)を取得するメソッド
    /// </summary>
    /// <param name="target">標的</param>
    /// <returns>標的の中心</returns>
    private Vector3 GetTargetCenter(Transform target)
    {
        return target.TryGetComponent(out Collider targetCollider) ? targetCollider.bounds.center : target.position;
    }

    /// <summary>
    /// 攻撃判定を出す向き(水平方向)を取得するメソッド
    /// 警察の現在位置から、溜め終わった時の標的の位置(標的が破棄されていれば最後にいた位置)へ向かう
    /// </summary>
    /// <returns>攻撃判定を出す向き(長さ1)</returns>
    private Vector3 GetAttackDirection()
    {
        Vector3 direction = _chargeTargetPosition - transform.position;
        direction.y = 0.0f;

        // 警察が標的の位置と重なっている場合など、水平方向の向きが無い場合は警察の正面を使う
        if (direction.sqrMagnitude < 0.0001f) direction = new Vector3(transform.forward.x, 0.0f, transform.forward.z);
        return direction.normalized;
    }
}
