using System;
using UnityEngine;
using UnityEngine.InputSystem;
#if UNITY_EDITOR
using UnityEditor;
#endif

/*
 * 悪人のモーションを確認するシーン(VillainAnimationTest)で、悪人のモデルを動かすクラス
 * Villain.prefabのモデルだけを複製し、ゲーム中と同じパラメータをAnimatorへ渡す(通信・AI・当たり判定は動かさない)
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・操作は Tools/Villain/アニメーション調整 のウィンドウ(CSED_VillainAnimationWindow)から行う
 * ・モデルはシーンを開いた時・再生した時にVillain.prefabから複製する(シーンには保存しない)。モデルを差し替えてもこのシーンを直す必要はない
 * ・再生していない間は、待機の姿勢で立たせるだけ
 * ・前に開いたシーンの「編集用の街」(CSED_CityPreview)が消えずに残っていることがあるので、このシーンを開いた時に片付ける
 *   (保存されない一時的な物で、MainSceneなどを開けば自動でまた出る)
 * ・パラメータの渡し方はCS_VillainVisualに合わせている。CS_VillainVisualの動きを変えたら、ここも合わせる
 * ・スロー・一時停止・コマ送りのため、Animatorは自動では動かさず、このクラスが時間を決めて進める(animator.Update)
 * ・吹き飛んで移動する・浮く動きとヒットストップは再現しない(モーションだけを見る)
 * ・巡回・追跡・横歩き・近づいて攻撃は、ゲームと同じ速さ・時間(GamePace)で実際に進む。値はウィンドウがVillain.prefabから読んで渡す
 *   動き方はCS_VillainCombatとNavMeshAgent(加速して、止まる時はすぐ止まる)に合わせている。敵の判断・経路探索はしない
 * ・床は悪人に付いてくる。1mごとの線がずれて見えないよう、1m単位で動かすので、足が滑っていないかを線と見比べられる
 * ・カメラは悪人の胸のあたりを中心に回る。向きは悪人の向き基準(180でいつも顔の側から見る)
 *   Gameビューで右ドラッグすると左右・上下に回り、ホイールで寄る・離れる
 */
// ========================================

[ExecuteAlways]
public class CS_VillainAnimationPreview : MonoBehaviour
{
    public enum PreviewAction
    {
        Move,           // 移動だけ
        Attack,         // 溜め → 攻撃
        Hit,            // 被弾(ノックバック)
        Blow,           // 奇襲の吹き飛び
        Dead,           // 死亡
        AmbushDefeat,   // 奇襲で倒された(吹き飛びの倒れた姿勢のまま消える)
        Kick,           // 犯罪: 蹴る
        Tamper,         // 犯罪: いじる
        PickUp,         // 犯罪: 拾う
        PutDown,        // 犯罪: 置く
        Patrol,         // 巡回の速さで進む
        Chase,          // 追跡の速さで進む
        SurroundRight,  // 相手の方を向いたまま、右へ横歩きで回り込む
        SurroundLeft,   // 相手の方を向いたまま、左へ横歩きで回り込む
        ApproachAttack, // 走って近づく → 溜め → 攻撃 → 次の攻撃まで待つ(繰り返す)
    }

    // ウィンドウで調整中の値(Villain.prefabに保存する前の値でも試せるように、ここへ渡してもらう)
    [Serializable]
    public struct Timing
    {
        public float chargeTime;       // 溜め時間(秒)
        public float hitActiveTime;    // 攻撃判定が出ている時間(秒)
        public float windupTime;       // 腕を引き切った位置(0〜1)
        public float strikeTime;       // 腕が伸び切った位置(0〜1)
        public float strikeDuration;   // 腕が伸び切るまでの時間(秒)
        public float blowDuration;     // 吹き飛びのモーションを再生する時間(秒)
        public float despawnDelay;     // 撃退されてから消えるまでの時間(秒)
    }

    // ゲームでの速さと距離(Villain.prefabとステータスのデータの値)
    public struct GamePace
    {
        public float referenceSpeed;       // アニメーションで1とする速さ(プレイヤーの通常移動速度。m/秒)
        public float patrolSpeed;          // 巡回の速さ(m/秒)
        public float chaseSpeed;           // 追跡の速さ(m/秒)
        public float surroundSpeed;        // 横歩きで回り込む速さ(m/秒)
        public float acceleration;         // 加速度(m/秒^2)
        public float attackStartDistance;  // 攻撃を始める距離(m)
        public float attackInterval;       // 次の攻撃までの間隔(秒)
        public float watchDistance;        // 回り込む時の、相手との距離(m)
    }

    private const float _approachDistance = 10f;       // 「近づいて攻撃」で、走り始める位置から相手までの距離(m)
    private const float _stepTime = 1f / 30f;          // コマ送り1回で進める時間(モーションは30fps)
    private const float _locomotionDamping = 0.08f;    // CS_VillainVisualと同じなめらかさ

    [SerializeField]
    [Tooltip("複製するモデル(Villain.prefabの子のModel)")]
    private Animator _sourceModel;

    [SerializeField]
    [Tooltip("モデルを写すカメラ")]
    private Camera _camera;

    [SerializeField]
    [Tooltip("床(1mごとに線がある)。悪人に付いてくる")]
    private Transform _floor;

    [SerializeField]
    [Tooltip("殴る相手の位置の目印。相手がいる動作の時だけ出す")]
    private GameObject _targetMarker;

    private Animator _animator;
    private Renderer[] _renderers;
    private float _elapsed;         // 今の動作を始めてからの時間(秒)
    private bool _isActionActive;   // 動作の途中か
    private bool _stepRequested;
    private float _speed;           // 今進んでいる速さ(m/秒)
    private Vector3 _velocity;
    private float _attackElapsed = -1f;   // 攻撃(溜め)を始めてからの時間(秒)。攻撃していない時は-1

    public Animator animator => _animator;
    public float elapsed => _elapsed;
    public PreviewAction action { get; private set; }
    public Timing timing { get; set; }
    public GamePace pace { get; set; }
    public float speed => _speed;
    public Vector2 move { get; set; }                  // 「移動」の時の、体から見た移動方向(x: 右、y: 前。1でプレイヤーの通常移動速度)
    public float playSpeed { get; set; } = 1f;
    public bool isPaused { get; set; }
    public bool isRepeating { get; set; }              // 同じ動作を繰り返すか
    public float repeatInterval { get; set; } = 3f;    // 繰り返す間隔(秒)
    public bool hidesOnDespawn { get; set; } = true;   // 消えるまでの時間が過ぎたら、ゲームと同じようにモデルを消すか
    public float cameraYaw { get; set; } = 180f;       // カメラの向き(度。悪人の向き基準で、180で正面から見る)
    public float cameraPitch { get; set; } = 10f;      // カメラの上下の角度(度。+で上から見下ろす)
    public float cameraDistance { get; set; } = 4f;

    public const float minCameraPitch = -30f;
    public const float maxCameraPitch = 80f;
    public const float minCameraDistance = 1.5f;
    public const float maxCameraDistance = 10f;
    private const float _cameraPivotHeight = 1.1f;     // カメラが回る中心の高さ(悪人の胸のあたり。m)
    private const float _dragSensitivity = 0.25f;      // 右ドラッグ1ピクセルで回る角度(度)
    private const float _zoomSensitivity = 0.001f;     // ホイール1目盛り(120)で、距離の何割寄るか

    private void OnEnable()
    {
#if UNITY_EDITOR
        if (!Application.isPlaying) EditorApplication.delayCall += RemoveLeftoverCity;
#endif
        if (_sourceModel == null)
        {
            Debug.LogError("CS_VillainAnimationPreview: 複製するモデルが設定されていません", this);
            return;
        }

        // スクリプトの読み込み直しの後は、前に複製した物がそのまま残っている
        _animator = GetComponentInChildren<Animator>();
        if (_animator == null) _animator = Instantiate(_sourceModel, transform.position, transform.rotation, transform);

        _animator.name = _sourceModel.name;
        _animator.gameObject.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;
        _animator.applyRootMotion = false;
        _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        _animator.enabled = false;   // 時間はこのクラスが進める
        _renderers = _animator.GetComponentsInChildren<Renderer>(true);
        if (!Application.isPlaying) _animator.Update(0f);
    }

#if UNITY_EDITOR
    // どのシーンにも属していない「編集用の街」だけを消す(開いているシーンの街には触らない)
    private static void RemoveLeftoverCity()
    {
        foreach (Transform target in Resources.FindObjectsOfTypeAll<Transform>())
        {
            if (target == null || target.parent != null || !target.name.StartsWith("CityPreview_")) continue;
            if (EditorUtility.IsPersistent(target) || target.gameObject.scene.IsValid()) continue;

            DestroyImmediate(target.gameObject);
        }
    }
#endif

    // ゲームと同じ速さで進み続ける動作か
    public static bool IsTraveling(PreviewAction target)
    {
        return target >= PreviewAction.Patrol;
    }

    // 調整中のAnimator Controllerに差し替える
    // 進み続ける動作と移動は、動いているのを見ながら調整できるよう途中から続ける。それ以外は最初からやり直す
    public void SetController(RuntimeAnimatorController controller)
    {
        if (_animator == null) return;

        bool isContinued = (IsTraveling(action) || action == PreviewAction.Move) && _animator.runtimeAnimatorController != null;
        AnimatorStateInfo state = default;
        if (isContinued) state = _animator.IsInTransition(0) ? _animator.GetNextAnimatorStateInfo(0) : _animator.GetCurrentAnimatorStateInfo(0);

        _animator.runtimeAnimatorController = controller;
        if (!isContinued)
        {
            Play(action);
            return;
        }

        _animator.Play(state.fullPathHash, 0, state.normalizedTime);
        ApplyParameters(0f);
        _animator.Update(0f);
    }

    public void Play(PreviewAction newAction)
    {
        if (_animator == null) return;

        action = newAction;
        _elapsed = 0f;
        _isActionActive = newAction != PreviewAction.Move && !IsTraveling(newAction);
        _speed = 0f;
        _velocity = Vector3.zero;
        _attackElapsed = action == PreviewAction.Attack ? 0f : -1f;
        _animator.transform.SetPositionAndRotation(transform.position, transform.rotation);
        PlaceTargetMarker();
        SetVisible(true);

        // 前の動作を残さないよう、待機から始める
        _animator.Rebind();
        _animator.Update(0f);

        if (action == PreviewAction.Hit) _animator.SetTrigger(CS_VillainAnimatorParams.hitHash);
        if (action == PreviewAction.Blow || action == PreviewAction.AmbushDefeat)
        {
            _animator.Play(CS_VillainAnimatorParams.blowStateHash, 0, 0f);
        }
        ApplyParameters(0f);
    }

    public void Step()
    {
        isPaused = true;
        _stepRequested = true;
    }

    private void Update()
    {
        if (!Application.isPlaying || _animator == null) return;

        float deltaTime = isPaused ? 0f : Time.deltaTime * playSpeed;
        if (_stepRequested)
        {
            _stepRequested = false;
            deltaTime = _stepTime;
        }
        if (deltaTime <= 0f) return;

        _elapsed += deltaTime;
        if (isRepeating && _isActionActive && _elapsed >= repeatInterval) Play(action);
        if (_attackElapsed >= 0f) _attackElapsed += deltaTime;

        UpdateMovement(deltaTime);
        ApplyParameters(deltaTime);
        _animator.Update(deltaTime);
    }

    private void LateUpdate()
    {
        if (!Application.isPlaying || _animator == null) return;

        Vector3 center = _animator.transform.position;
        if (_floor != null) _floor.position = new Vector3(Mathf.Round(center.x), _floor.position.y, Mathf.Round(center.z));
        if (_camera == null) return;

        UpdateCameraInput();
        Vector3 pivot = center + Vector3.up * _cameraPivotHeight;
        Quaternion rotation = Quaternion.Euler(cameraPitch, _animator.transform.eulerAngles.y + cameraYaw, 0f);
        _camera.transform.SetPositionAndRotation(pivot + rotation * Vector3.back * cameraDistance, rotation);
    }

    // Gameビューでの右ドラッグ(回す)とホイール(寄る・離れる)
    private void UpdateCameraInput()
    {
        Mouse mouse = Mouse.current;
        if (mouse == null) return;

        if (mouse.rightButton.isPressed)
        {
            Vector2 delta = mouse.delta.ReadValue();
            cameraYaw = Mathf.Repeat(cameraYaw + delta.x * _dragSensitivity, 360f);
            cameraPitch = Mathf.Clamp(cameraPitch - delta.y * _dragSensitivity, minCameraPitch, maxCameraPitch);
        }

        float scroll = mouse.scroll.ReadValue().y;
        if (scroll != 0f)
        {
            cameraDistance = Mathf.Clamp(cameraDistance * (1f - scroll * _zoomSensitivity), minCameraDistance, maxCameraDistance);
        }
    }

    // 相手がいる動作の時だけ、相手の位置に目印を出す
    private void PlaceTargetMarker()
    {
        if (_targetMarker == null) return;

        bool isSurrounding = action == PreviewAction.SurroundRight || action == PreviewAction.SurroundLeft;
        _targetMarker.SetActive(isSurrounding || action == PreviewAction.ApproachAttack);

        Vector3 position = transform.position + transform.forward * (isSurrounding ? pace.watchDistance : _approachDistance);
        position.y = _targetMarker.transform.position.y;
        _targetMarker.transform.position = position;
    }

    // ゲームと同じ速さで進める
    private void UpdateMovement(float deltaTime)
    {
        Transform body = _animator.transform;
        switch (action)
        {
            case PreviewAction.Move:
                Advance(body.TransformDirection(new Vector3(move.x, 0f, move.y)).normalized, move.magnitude * pace.referenceSpeed, deltaTime);
                break;
            case PreviewAction.Patrol:
                Advance(body.forward, pace.patrolSpeed, deltaTime);
                break;
            case PreviewAction.Chase:
                Advance(body.forward, pace.chaseSpeed, deltaTime);
                break;
            case PreviewAction.SurroundRight:
                Surround(1f, deltaTime);
                break;
            case PreviewAction.SurroundLeft:
                Surround(-1f, deltaTime);
                break;
            case PreviewAction.ApproachAttack:
                UpdateApproachAttack(deltaTime);
                break;
            default:
                Advance(Vector3.zero, 0f, deltaTime);
                break;
        }
    }

    // 加速しながら進む。止まる時は、ゲーム(CS_VillainMove.Stop)と同じくすぐ止まる
    private void Advance(Vector3 direction, float targetSpeed, float deltaTime)
    {
        _speed = targetSpeed > 0f ? Mathf.MoveTowards(_speed, targetSpeed, pace.acceleration * deltaTime) : 0f;
        _velocity = direction * _speed;
        _animator.transform.position += _velocity * deltaTime;
    }

    // 相手の方を向いたまま、相手を中心にした円に沿って横歩きする(sideは右が1、左が-1)
    private void Surround(float side, float deltaTime)
    {
        if (pace.watchDistance <= 0f) return;

        Transform body = _animator.transform;
        Vector3 center = transform.position + transform.forward * pace.watchDistance;
        _speed = Mathf.MoveTowards(_speed, pace.surroundSpeed, pace.acceleration * deltaTime);
        float angle = _speed * deltaTime / pace.watchDistance * Mathf.Rad2Deg;
        body.RotateAround(center, Vector3.up, -side * angle);
        _velocity = body.right * (side * _speed);
    }

    // 攻撃を始める距離まで走り、止まって攻撃し、次の攻撃まで待ったら最初の位置からやり直す
    private void UpdateApproachAttack(float deltaTime)
    {
        if (_attackElapsed >= 0f)
        {
            Advance(Vector3.zero, 0f, deltaTime);
            if (_attackElapsed >= timing.chargeTime + timing.hitActiveTime + pace.attackInterval) Play(action);
            return;
        }

        Transform body = _animator.transform;
        float remaining = _approachDistance - Vector3.Distance(transform.position, body.position);
        if (remaining > pace.attackStartDistance)
        {
            Advance(body.forward, pace.chaseSpeed, deltaTime);
            return;
        }

        Advance(Vector3.zero, 0f, deltaTime);
        _attackElapsed = 0f;
    }

    // CS_VillainVisualと同じ決め方で、今の時間のパラメータを渡す
    private void ApplyParameters(float deltaTime)
    {
        Vector3 local = pace.referenceSpeed > 0f ? _animator.transform.InverseTransformDirection(_velocity) / pace.referenceSpeed : Vector3.zero;
        SetMove(CS_VillainAnimatorParams.moveXHash, local.x, deltaTime);
        SetMove(CS_VillainAnimatorParams.moveZHash, local.z, deltaTime);
        SetMove(CS_VillainAnimatorParams.speedHash, new Vector2(local.x, local.z).magnitude, deltaTime);

        bool isCharging = _attackElapsed >= 0f && _attackElapsed < timing.chargeTime;
        bool isAttacking = _attackElapsed >= timing.chargeTime && _attackElapsed < timing.chargeTime + timing.hitActiveTime;
        _animator.SetBool(CS_VillainAnimatorParams.chargingHash, isCharging);
        _animator.SetBool(CS_VillainAnimatorParams.attackingHash, isAttacking);
        if (isCharging || isAttacking) _animator.SetFloat(CS_VillainAnimatorParams.attackTimeHash, GetAttackTime(isCharging));

        bool hasBlow = action == PreviewAction.Blow || action == PreviewAction.AmbushDefeat;
        bool staysDown = action == PreviewAction.AmbushDefeat;   // 倒された時は、消えるまで倒れたまま
        _animator.SetBool(CS_VillainAnimatorParams.blowingHash, hasBlow && (staysDown || _elapsed < timing.blowDuration));

        bool isDead = action == PreviewAction.Dead || action == PreviewAction.AmbushDefeat;
        _animator.SetBool(CS_VillainAnimatorParams.deadHash, isDead);
        if (isDead) SetVisible(!hidesOnDespawn || _elapsed < timing.despawnDelay);

        _animator.SetInteger(CS_VillainAnimatorParams.crimeActionHash, (int)GetCrimeAction());
    }

    private void SetMove(int hash, float value, float deltaTime)
    {
        if (deltaTime > 0f) _animator.SetFloat(hash, value, _locomotionDamping, deltaTime);
        else _animator.SetFloat(hash, value);
    }

    private float GetAttackTime(bool isCharging)
    {
        if (isCharging) return Mathf.Lerp(0f, timing.windupTime, Mathf.Clamp01(_attackElapsed / timing.chargeTime));

        float strikeElapsed = _attackElapsed - timing.chargeTime;
        float progress = timing.strikeDuration > 0f ? Mathf.Clamp01(strikeElapsed / timing.strikeDuration) : 1f;
        return Mathf.Lerp(timing.windupTime, timing.strikeTime, progress);
    }

    private CSE_VillainCrimeAction GetCrimeAction()
    {
        switch (action)
        {
            case PreviewAction.Kick: return CSE_VillainCrimeAction.Kick;
            case PreviewAction.Tamper: return CSE_VillainCrimeAction.Tamper;
            case PreviewAction.PickUp: return CSE_VillainCrimeAction.PickUp;
            case PreviewAction.PutDown: return CSE_VillainCrimeAction.PutDown;
            default: return CSE_VillainCrimeAction.None;
        }
    }

    private void SetVisible(bool isVisible)
    {
        foreach (Renderer target in _renderers)
        {
            if (target.enabled != isVisible) target.enabled = isVisible;
        }
    }
}
