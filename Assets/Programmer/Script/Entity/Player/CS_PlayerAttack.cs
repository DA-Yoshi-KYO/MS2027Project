using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/*
 * プレイヤーの3段コンボ攻撃を行うクラス(仕様書「攻撃」)
 * 攻撃ボタンを続けて押すと、1段目 → 2段目 → 3段目と派生する(段数はAttack Stepsの数で決まる)
 *
 * 制作者：　秋野翔太
 */

// ========================================
/*
 * メモ
 * ・各段の数値や追加効果は CSO_AttackData(ScriptableObject) で決める
 *   Attack Steps に 1段目、2段目…の順で割り当てる(DB_PlayerAttack1〜3)
 * ・1段の時間の流れ(60fps。数値は各段のモーションに合わせてある)
 *   1段目(攻撃モーション Anm_Giro_Attack_One、全78フレーム)
 *
 *     0F          7F            16F                         78F
 *     攻撃開始     判定が出る     次の段へ移れる                モーションの終わり
 *     |------ 動けない時間 ------|------ 受付時間(1秒) ------|
 *        (Hit Delay = 7F)       (Duration = 16F)            (Combo Window)
 *
 *   2段目(攻撃モーション Anm_Giro_Attack_Two、全120フレーム)
 *     判定が出るのは振りの一番大きい20F(Hit Delay)、次の段へ移れるのは振りが止まり切る40F(Duration)
 *
 *   3段目(攻撃モーション Anm_Giro_Attack_Three、全211フレーム)
 *     判定が出るのは最初の振りの21F(Hit Delay)、動けるのは2回目の振りが終わる60F(Duration)
 *     受付時間はモーションの残り151F(Combo Window = 2.52秒)
 *
 *   ・動けない時間は、移動・ダッシュ・SA・ジャンプを受け付けない(isActionLocked。CS_Playerが見る)
 *     この間に押した攻撃ボタンは「先行入力」として覚え、16Fになった瞬間に次の段を出す
 *   ・16F以降に攻撃ボタン → 次の段へ
 *   ・16F以降に移動・ダッシュ・SA → コンボを終える(onCanceled)。見た目は攻撃のモーションを止めて、動きのモーションへ移る
 *   ・何もしなければモーションは最後まで再生され、受付時間が過ぎたら待機に戻る
 *   ・最終段も、受付時間が終わるまでコンボを続ける(この間に動いたら、モーションを止めて動きのモーションへ移る)
 *     受付時間の間に攻撃ボタンを押したら、1段目からやり直す
 *   ・1・2段目の受付時間はデータ表「次コンボのバッファ」の1秒(CSO_AttackDataのCombo Window)
 * ・攻撃判定の流れ
 *   1. 操作しているプレイヤー(Owner)が、判定のタイミングでHitRpcを呼ぶ(手元の位置・向きも一緒に送る)
 *   2. サーバーが、送られてきた位置・向きの正面に球状の判定を出し、当たったIDamageableのTakeDamageを呼ぶ
 *      (手元の向きはエイムアシスト(CS_PlayerAimAssist)で補正済み。サーバー上の位置から大きく離れていれば使わない)
 *   ※ オフライン(NetworkManagerが動いていない)のテストシーンでは、その場で判定する
 * ・入力(攻撃ボタン)はCS_Playerが持っているものを使う
 *   攻撃ボタンはインタラクト(CS_PlayerInteractor)と共有。操作できるものの近く・操作中は攻撃を出さない
 * ・フレンドリーファイアは常に有効(チーム判定なし)。IDamageableを実装していれば
 *   プレイヤーだろうと敵だろうと関係なく当たる
 * ・実際のダメージ = CSO_AttackData.CalculateDamage() × CS_PlayerStats.currentAttackPower(倍率。暗躍ボーナス込み)
 * ・ヒットする度に、各段のGauge Gain分だけCS_PlayerSpecialGaugeが溜まる
 *   (仕様では通常攻撃のヒットでは溜まらないため、DB_PlayerAttack1〜3のGauge Gainは0にしている)
 * ・奇襲(CS_PlayerAmbush)はこの3段コンボとは別の攻撃
 *   待機中に攻撃ボタンを押した時、奇襲できる悪人がいれば1段目の代わりに奇襲を始める(いなければ1段目から)
 *   奇襲中は通常攻撃を出さない。奇襲が終わった後にボタンを押すと、1段目から始まる
 * ・SAでハイドポイントへ飛んでいる間(CS_PlayerHide.isHiding)は、通常攻撃を出さない
 *   着いた後は普通の状態に戻るので、いつも通り攻撃・奇襲できる(隠れられる箱の中なら、奇襲の「背後か上」は見ない)
 * ・動けなくなった(死亡・スタン)時はコンボを中断する
 * ・必殺技(CS_PlayerSpecialAttack)を行っている間は、通常攻撃を行わない(isAttacking/isPerformingSpecialで排他制御)
 */
// ========================================

[RequireComponent(typeof(CS_Player))]
[RequireComponent(typeof(CS_PlayerStats))]
[RequireComponent(typeof(CS_PlayerSpecialGauge))]
[RequireComponent(typeof(CS_PlayerSpecialAttack))]
public class CS_PlayerAttack : NetworkBehaviour
{
    [Header("コンボ")]
    [SerializeField] private CSO_AttackData[] _attackSteps;     // 1段目、2段目…の順に割り当てる

    [Header("攻撃判定")]
    [SerializeField] private LayerMask _targetLayers;           // ダメージを与える対象のレイヤー

    private const int _noStep = -1;         // 待機中(攻撃していない)を表す値
    private const int _hitBufferSize = 16;  // 一度に判定できるコライダーの上限

    private CS_Player _player;
    private CS_PlayerStats _stats;
    private CS_PlayerSpecialGauge _gauge;
    private CS_PlayerSpecialAttack _specialAttack;
    private CS_PlayerScoring _scoring;
    private CS_PlayerInteractor _interactor;   // ケアパッケージなどの操作(攻撃と同じボタンを使う)。付いていなければnull
    private CS_PlayerAmbush _ambush;           // 奇襲(コンボとは別の攻撃)。付いていなければ奇襲しない
    private readonly Collider[] _hitBuffer = new Collider[_hitBufferSize];
    private readonly HashSet<IDamageable> _hitTargets = new HashSet<IDamageable>();

    private int _currentStep = _noStep;     // 現在の段(0始まり)
    private float _elapsed;                 // 現在の段が始まってからの経過時間
    private bool _hasHit;                   // 現在の段の攻撃判定を行ったか
    private bool _isInputBuffered;          // 動けない時間に次の入力があったか(先行入力)

    public bool isAttacking => _currentStep != _noStep || isAmbushing;   // コンボ中・奇襲中か(CS_PlayerSpecialAttackが参照)
    private bool isAmbushing => _ambush != null && _ambush.isAmbushing;
    public bool isActionLocked => _currentStep != _noStep && !IsStepFinished();   // 動けない時間か(段を始めてからDurationの間)。CS_Playerが移動などを止めるのに使う

    // 操作しているクライアントでだけ発生する(引数は何段目か、0始まり)。見た目などが購読する
    public event System.Action<int> onStepStarted;
    // 操作しているクライアントでだけ発生する(引数は何段目か)。判定が出る瞬間に呼ばれる。カメラの揺れなどが購読する
    public event System.Action<int> onStepHitTiming;
    // 操作しているクライアントでだけ発生する。受付時間の間に動いてコンボを終えた時に呼ばれる。見た目(CS_PlayerVisual)が攻撃のモーションを止める
    public event System.Action onCanceled;
    public int currentStep => _currentStep;               // 現在の段(0始まり、攻撃していなければ-1)
    public IReadOnlyList<CSO_AttackData> attackSteps => _attackSteps;
    public LayerMask targetLayers => _targetLayers;       // ダメージを与える対象のレイヤー(カメラの揺れの当たり確認にも使う)

    private void Awake()
    {
        _player = GetComponent<CS_Player>();
        _stats = GetComponent<CS_PlayerStats>();
        _gauge = GetComponent<CS_PlayerSpecialGauge>();
        _specialAttack = GetComponent<CS_PlayerSpecialAttack>();
        _scoring = GetComponent<CS_PlayerScoring>();
        _interactor = GetComponent<CS_PlayerInteractor>();
        _ambush = GetComponent<CS_PlayerAmbush>();

        if (HasValidSteps()) return;

        Debug.LogError("CS_PlayerAttack: Attack Steps が未設定、または空の要素があります", this);
        enabled = false;
    }

    private void Update()
    {
        // 動けなくなった(死亡・スタン)ら、コンボを中断する(止まっていた判定が、動けるようになった後に出ないように)
        if (!_player.canAct)
        {
            if (isAttacking) ResetCombo();
            return;
        }

        // 必殺技中、奇襲中は何もしない
        if (_specialAttack.isPerformingSpecial || isAmbushing) return;

        // SAでハイドポイントへ飛んでいる間は、通常攻撃を出さない
        if (_player.isHiding) return;

        // ゲームパッドは攻撃(RT)と必殺技(RT+LT)が同じRTを共有するため、
        // LTを押しながらの場合は必殺技の合図とみなし、攻撃としては発動させない
        // 通常攻撃ボタンはインタラクトと共有のため、操作できるもの(ケアパッケージなど)の近く・操作中は攻撃しない
        // 奇襲できる悪人がいれば、操作できるものの近くでも奇襲を優先する(奇襲のロックオン表示が出ているのに、押しても奇襲にならないことが無いように)
        if (_player.attackAction.WasPressedThisFrame() && !_player.isSpecialModifierHeld)
        {
            if (TryAmbush()) return;
            if (!IsInteractPriority()) OnAttackPressed();
        }

        UpdateCombo();
    }

    // インタラクトを攻撃より優先する状況か(操作できるものが近くにある、または操作の途中)
    private bool IsInteractPriority()
    {
        if (_interactor == null) return false;

        return _interactor.isInteracting || _interactor.hasInteractTarget;
    }

    // 奇襲できる悪人がいれば奇襲を始める(始めたらtrue)。通常攻撃のコンボの途中でも奇襲を優先し、コンボはそこで終える
    // (以前は待機中だけ奇襲を試していたので、通常攻撃の後の受付時間中に押すと、奇襲のロックオン表示が出ていても次の段の攻撃になっていた)
    private bool TryAmbush()
    {
        if (_ambush == null || !_ambush.TryStartAmbush()) return false;

        if (_currentStep != _noStep) ResetCombo();
        return true;
    }

    // 攻撃ボタンが押されたときの処理(奇襲にならなかった時)
    private void OnAttackPressed()
    {
        // 待機中 → 1段目から開始する
        if (_currentStep == _noStep)
        {
            StartStep(0);
            return;
        }

        // 動けない時間 → 先行入力として覚えておく
        if (!IsStepFinished())
        {
            _isInputBuffered = true;
            return;
        }

        // 動けない時間の後の受付時間内 → 次の段へ派生する(最終段なら1段目からやり直す)
        if (!TryStartNextStep()) StartStep(0);
    }

    // 経過時間を進め、判定の発生とコンボの終了を管理する
    private void UpdateCombo()
    {
        if (_currentStep == _noStep) return;

        CSO_AttackData step = _attackSteps[_currentStep];
        _elapsed += Time.deltaTime * _stats.comboSpeedRate;   // 暗躍ボーナスでコンボのモーションが速くなる

        // 判定のタイミングになったら、一度だけ判定を依頼する
        if (!_hasHit && _elapsed >= step.hitDelay)
        {
            _hasHit = true;
            RequestHit(_currentStep);
            onStepHitTiming?.Invoke(_currentStep);
        }

        // 動けない時間は、これ以上何もしない
        if (!IsStepFinished()) return;

        // 先行入力があれば、すぐに次の段へ派生する
        if (_isInputBuffered && TryStartNextStep()) return;

        // 動けない時間の後に移動・ダッシュ・SAをしたら、コンボを終える(次に攻撃すると1段目から)
        if (_player.isMovingByInput)
        {
            ResetCombo();
            onCanceled?.Invoke();
            return;
        }

        // 受付時間を過ぎたらコンボ終了(最終段も、モーションの残りの間は動いたら止められるように続ける)
        if (_elapsed >= step.duration + step.comboWindow)
        {
            ResetCombo();
        }
    }

    // 指定した段の攻撃を開始する
    private void StartStep(int stepIndex)
    {
        _currentStep = stepIndex;
        _elapsed = 0f;
        _hasHit = false;
        _isInputBuffered = false;
        onStepStarted?.Invoke(stepIndex);
        PlayStepSe(stepIndex);
    }

    // 通常攻撃の各段のSE(6段目以降は5段目のものを使う)。段の開始は操作している本人の手元で起きるので、全員へ鳴らす
    private static readonly CSE_SeId[] _stepSeIds =
    {
        CSE_SeId.PlayerNormalAttack1,
        CSE_SeId.PlayerNormalAttack2,
        CSE_SeId.PlayerNormalAttack3,
        CSE_SeId.PlayerNormalAttack4,
        CSE_SeId.PlayerNormalAttack5,
    };

    private void PlayStepSe(int stepIndex)
    {
        if (stepIndex < 0) return;

        CSE_SeId id = _stepSeIds[Mathf.Min(stepIndex, _stepSeIds.Length - 1)];
        CS_NetworkSoundPlayer.instance?.PlaySeForEveryone(id, transform.position);
    }

    // 次の段があれば派生する(派生できたらtrue)
    private bool TryStartNextStep()
    {
        if (!HasNextStep()) return false;

        StartStep(_currentStep + 1);
        return true;
    }

    // コンボを終了して待機に戻る
    private void ResetCombo()
    {
        _currentStep = _noStep;
        _elapsed = 0f;
        _hasHit = false;
        _isInputBuffered = false;
    }

    private bool HasNextStep()
    {
        return _currentStep + 1 < _attackSteps.Length;
    }

    // 現在の段の動けない時間が終わったか(次の段へ移れるか)
    private bool IsStepFinished()
    {
        return _elapsed >= _attackSteps[_currentStep].duration;
    }

    private bool HasValidSteps()
    {
        if (_attackSteps == null || _attackSteps.Length == 0) return false;

        foreach (CSO_AttackData step in _attackSteps)
        {
            if (step == null) return false;
        }

        return true;
    }

    // 攻撃判定を依頼する(ダメージはサーバーで確定させる)
    private void RequestHit(int stepIndex)
    {
        // 判定は、攻撃した本人の手元の位置・向き(エイムアシストで補正済み)で行う
        // (サーバー上の位置・向きはNetworkTransformの同期で少し遅れるため、補正した向きがまだ届いていないことがある)
        Vector3 position = transform.position;
        Vector3 forward = transform.forward;

        // オフライン(テストシーン)では、その場で判定する
        if (!IsSpawned)
        {
            ExecuteHit(stepIndex, position, forward);
            return;
        }

        HitRpc(stepIndex, position, forward);
    }

    // Ownerからサーバーへ、判定の実行を依頼する
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
    private void HitRpc(int stepIndex, Vector3 position, Vector3 forward)
    {
        ExecuteHit(stepIndex, position, forward);
    }

    // 攻撃判定を行い、当たった相手のダメージ処理を呼ぶ(サーバー、またはオフラインで実行される)
    private void ExecuteHit(int stepIndex, Vector3 position, Vector3 forward)
    {
        // 不正な段番号は無視する(クライアントからの値は信用しない)
        if (stepIndex < 0 || stepIndex >= _attackSteps.Length) return;

        CSO_AttackData step = _attackSteps[stepIndex];
        AttackContext context = new AttackContext(transform, stepIndex);

        // 送られてきた位置・向きが、サーバー上の位置から大きく離れていないか確かめてから使う
        CS_AttackHitDetector.ResolvePose(transform, ref position, ref forward);
        CS_AttackHitDetector.FindTargets(transform, position, forward, step, _targetLayers, _hitBuffer, _hitTargets);

        foreach (IDamageable target in _hitTargets)
        {
            float damage = step.CalculateDamage(context, target) * _stats.currentAttackPower;

            DealDamage(target, damage);
            CS_AttackHitDetector.TryKnockback(target, position);   // 攻撃した位置から離れる方向へ下がる
            step.OnHit(context, target);
            PlayHitSe(target, position);   // 当たった相手ごとに鳴らす(空振りでは鳴らさない。判定はサーバーなので全員へ)
            _gauge.Fill(step.gaugeGain);
        }
    }

    // 攻撃命中のSE。相手の位置(取れなければ攻撃の判定位置)から鳴らす
    private void PlayHitSe(IDamageable target, Vector3 fallbackPosition)
    {
        Vector3 hitPosition = target is Component component ? component.transform.position : fallbackPosition;
        CS_NetworkSoundPlayer.instance?.PlaySeForEveryone(CSE_SeId.PlayerAttackHit, hitPosition);
    }

    // ダメージを与える。スコア(CS_PlayerScoring)があればそれを通し、誰が倒したかをスコアに反映する
    private void DealDamage(IDamageable target, float damage)
    {
        if (_scoring != null)
        {
            _scoring.DealDamage(target, damage);
            return;
        }

        target.TakeDamage(damage, gameObject);
    }

    // 選択中に、各段の判定範囲をシーンビューへ表示する(調整用)
    private void OnDrawGizmosSelected()
    {
        if (_attackSteps == null) return;

        Gizmos.color = Color.red;
        foreach (CSO_AttackData step in _attackSteps)
        {
            if (step == null) continue;

            Gizmos.DrawWireSphere(transform.position + transform.forward * step.hitRange, step.hitRadius);
        }
    }
}
