using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;

/*
 * 奇襲が当たった時に、プレイヤーの体の中心を見たまま、プレイヤーの斜め下から斜め上へ回り込んでいくカメラ(回り込みカメラ)
 * 専用のCinemachineCameraへ切り替えて動かし、終わったらいつものカメラへなめらかに戻す
 * (ゲームロジック側はこのクラスの存在を知らない。外しても奇襲は動く)
 *
 * 制作者：　中出峻輔
 */

// ========================================
/*
 * メモ
 * ・流れ(奇襲した本人の画面(CS_Player.isLocalPlayer)だけ)
 *   1. 当たる瞬間(onAmbushHitTiming)に、回り込み用のCinemachineCameraへ切り替える(_enterBlendTime秒。0ならカット)
 *   2. _orbitTime秒かけて、カメラをプレイヤーの周りで回しながら持ち上げる
 *      位置はプレイヤーの正面から測った角度で決める(0°が真正面、90°が真横、180°が真後ろ)
 *      始め: _startAngle°・見上げる角度_startPitch°(負で下から)・距離_startDistance m
 *      終わり: _endAngle°・見下ろす角度_endPitch°・距離_endDistance m。間は_orbitCurveの形でつなぐ
 *      カメラは常にプレイヤーの体の中心(当たり判定の中心)を見る。プレイヤーが動いても付いていく
 *   3. 回り終えたら_holdTime秒そのまま保ち、_returnTime秒かけていつものカメラへなめらかに戻る
 *   時間はTime.timeScaleの影響を受けない時間で数える(連続奇襲のスロー中も同じ速さで回る)
 * ・回り込む側(左右)は、今のカメラがプレイヤーのどちら側にいるかで決める(切り替えた時に、カメラが飛ぶ量が少ない方)
 *   プレイヤーの正面は、当たった時のプレイヤーの向き(悪人の方)。回っている間は変えない
 * ・連続奇襲: 回っている間に次の悪人へ当てたら、同じ側のまま、始めから回り直す
 *   _returnOnNextAmbushがオンなら、次の奇襲の溜め・飛び込みが始まった時点で戻り始める(飛び込みをいつものカメラで見せる)
 * ・中止: 動けなくなった(死亡・スタン)時・無効にされた時は、すぐ(カットで)いつものカメラへ戻す
 * ・カメラが地面より下に行かないよう、地面から_groundClearance m上に保つ(建物では寄せない。間の建物は透過する)
 * ・建物の透過: 回っている間、CS_PlayerCameraOcclusion.SetExtraTargetで、回り込み用カメラの位置からプレイヤーまでの線を太め(_occlusionRadius)に調べて透過する
 * ・カメラの作り方・切り替え方はCS_PlayerAmbushFinishCameraと同じ
 *   (自分のプレイヤーの時だけ、使う時に実行時に作る。プレイヤーの子にしない。Lens・揺れの設定はプレイヤーのカメラと同じ。
 *    Priorityの上げ下げで切り替え、Brainの既定のブレンドは切り替えの間だけ差し替える)
 * ・UIを消す(_hideUi): 回り込んでいる間は、画面のUI(Screen Space - Overlay / Camera のCanvas)を_uiFadeOutTime秒で消し、
 *   戻り始めたら_uiFadeInTime秒で戻す(プレイヤーとエフェクトを、UIにさえぎられずに見せる。HDRPではUIより前に3Dを描けないため)
 *   CanvasGroupの付いていないCanvasには、消している間だけCanvasGroupを足してalphaで消す(戻したら外す)
 *   すでにCanvasGroupが付いているCanvasは、その値をほかの処理が動かしていることがあるので触らず、Canvasを無効にして消す(半分まで消えた時点で切り替える)
 *   消している途中に新しく出たCanvasも、_uiRescanInterval秒ごとに探して消す。_keepCanvasNamesに名前があるCanvasは消さない
 *   ワールド空間のCanvas(頭の上のHPなど)は、_hideWorldSpaceUiがオンの時だけ消す
 * ・見た目の演出用なので通信はしない
 */
// ========================================

[RequireComponent(typeof(CS_Player))]
[RequireComponent(typeof(CS_PlayerAmbush))]
public class CS_PlayerAmbushOrbitCamera : MonoBehaviour
{
    [Header("回り込み(角度はプレイヤーの正面から。0°が真正面、90°が真横、180°が真後ろ)")]
    [SerializeField][Range(0f, 180f)] private float _startAngle = 150f;      // 始めの位置(度)
    [SerializeField][Range(0f, 180f)] private float _endAngle = 50f;         // 終わりの位置(度)
    [SerializeField][Range(-80f, 80f)] private float _startPitch = -20f;     // 始めの上下の角度(度。負で下から見上げる)
    [SerializeField][Range(-80f, 80f)] private float _endPitch = 40f;        // 終わりの上下の角度(度。正で上から見下ろす)
    [SerializeField][Min(0.3f)] private float _startDistance = 2.2f;         // 始めの、プレイヤーの体の中心からの距離(m)
    [SerializeField][Min(0.3f)] private float _endDistance = 3.2f;           // 終わりの距離(m)
    [SerializeField] private AnimationCurve _orbitCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);   // 始め(0)から終わり(1)への進み方(横は時間の割合0〜1)
    [SerializeField][Range(10f, 90f)] private float _fieldOfView = 50f;      // 画角(度。縦)

    [Header("時間(秒。実時間)")]
    [SerializeField][Min(0f)] private float _enterBlendTime = 0f;            // 回り込み用カメラへ切り替える時間(0でカット)
    [SerializeField][Min(0.05f)] private float _orbitTime = 0.9f;            // 回り込む時間
    [SerializeField][Min(0f)] private float _holdTime = 0.1f;                // 回り終えてから、保つ時間
    [SerializeField][Min(0.01f)] private float _returnTime = 0.35f;          // いつものカメラへ戻る時間
    [SerializeField] private bool _returnOnNextAmbush = true;                // 次の奇襲の溜め・飛び込みが始まったら、戻り始めるか

    [Header("UIを消す")]
    [SerializeField] private bool _hideUi = true;                            // 回り込んでいる間、画面のUIを消すか
    [SerializeField][Min(0f)] private float _uiFadeOutTime = 0.1f;           // 消える時間(秒)
    [SerializeField][Min(0f)] private float _uiFadeInTime = 0.25f;           // 戻る時間(秒)
    [SerializeField] private bool _hideWorldSpaceUi = false;                 // ワールド空間のCanvas(頭の上のHPなど)も消すか
    [SerializeField] private string[] _keepCanvasNames = new string[0];      // 消さないCanvasの名前(GameObjectの名前)
    [SerializeField][Min(0.05f)] private float _uiRescanInterval = 0.25f;    // 消している間に、新しく出たCanvasを探す間隔(秒)

    [Header("地面")]
    [SerializeField] private LayerMask _groundLayers = ~0;                   // 地面のレイヤー(カメラが地面の下に行かないようにする)
    [SerializeField][Min(0f)] private float _groundClearance = 0.3f;         // カメラを地面から離す高さ(m)

    [Header("建物の透過")]
    [SerializeField][Min(0f)] private float _occlusionRadius = 0.6f;         // 回っている間、カメラ→プレイヤーの線を調べる太さ(m)

    [Header("切り替え")]
    [SerializeField] private int _activePriority = 110;                      // 回り込み用カメラを使っている間のPriority(プレイヤーのカメラより大きく)
    [SerializeField] private int _idlePriority = -100;                       // 使っていない間のPriority(プレイヤーのカメラより小さく)

    private enum State
    {
        Idle,       // 使っていない
        Orbiting,   // 回り込んでいる・回り終えて保っている
        Returning,  // いつものカメラへ戻っている
    }

    private const int _maxHitCount = 16;               // 地面を調べる時の当たりの上限
    private const float _groundCastHeight = 2f;        // 地面を調べる時、カメラの何m上から下へ調べるか
    private const float _groundCastDistance = 20f;     // 地面を調べる距離(m)
    private const int _restoreFrames = 2;              // Brainのブレンドを元に戻すまで待つフレーム数(Brainが切り替えを処理し終えるまで)
    private const float _returnMargin = 0.1f;          // 戻りが終わったとみなすまでの余裕(秒)
    private const float _fallbackCenterHeight = 0.9f;  // 当たり判定が無い時の、体の中心の高さ(m)

    private readonly RaycastHit[] _hits = new RaycastHit[_maxHitCount];

    private CS_Player _player;
    private CS_PlayerAmbush _ambush;
    private Collider _body;
    private CS_PlayerCameraOcclusion _occlusion;        // 建物の透過(付いていなければ透過しない)
    private CinemachineBrain _brain;
    private CinemachineCamera _playerCamera;
    private CinemachineCamera _orbitCamera;             // 回り込み用のCinemachineCamera(使う時に作る)
    private State _state = State.Idle;
    private float _startTime;                           // 回り始めた時刻(Time.unscaledTime)
    private float _returnTimer;
    private float _frontYaw;                            // プレイヤーの正面の向き(度。当たった時に決める)
    private float _side;                                // 回り込む側(1: プレイヤーの右側 / -1: 左側)
    private bool _isBlendOverridden;
    private CinemachineBlendDefinition _originalBlend;
    private int _restoreCountdown;

    // UIを消す
    private class HiddenCanvas
    {
        public CanvasGroup group;      // 足したCanvasGroup(足していなければnull)
        public bool isCanvasDisabled;  // Canvasを無効にしたか
    }
    private readonly Dictionary<Canvas, HiddenCanvas> _hiddenCanvases = new Dictionary<Canvas, HiddenCanvas>();
    private readonly List<Canvas> _canvasBuffer = new List<Canvas>();
    private float _uiAlpha = 1f;       // UIの見え具合(0で消えている)
    private float _nextRescanTime;

    public bool isOrbiting => _state != State.Idle;     // 回り込みカメラを使っている間か(本人の手元)
    public bool isOrbitHolding => _state == State.Orbiting;   // 回り込んでいる・保っている間か(戻っている間は含まない。本人の手元)

    private void Awake()
    {
        _player = GetComponent<CS_Player>();
        _ambush = GetComponent<CS_PlayerAmbush>();
        _body = GetComponent<Collider>();
        _occlusion = GetComponent<CS_PlayerCameraOcclusion>();
    }

    private void OnEnable()
    {
        _ambush.onAmbushHitTiming += HandleHitTiming;
    }

    private void OnDisable()
    {
        _ambush.onAmbushHitTiming -= HandleHitTiming;

        Cancel();
        RestoreBlend();
        RestoreUi();
    }

    private void OnDestroy()
    {
        RestoreUi();
        if (_orbitCamera != null) Destroy(_orbitCamera.gameObject);
    }

    private void Update()
    {
        if (_restoreCountdown > 0 && --_restoreCountdown == 0 && _state != State.Returning) RestoreBlend();

        switch (_state)
        {
            case State.Orbiting:
                UpdateOrbiting();
                break;
            case State.Returning:
                UpdateReturning();
                break;
        }

        UpdateUi();
    }

    // カメラの位置は、プレイヤーが動いた後に決める
    private void LateUpdate()
    {
        if (_state == State.Idle || _orbitCamera == null) return;

        Vector3 cameraPosition = PlaceCamera(GetOrbitRate());
        if (_occlusion != null && _state == State.Orbiting) _occlusion.SetCameraPositionOverride(cameraPosition);
    }

    // ========================================
    // 奇襲のイベント
    // ========================================

    private void HandleHitTiming(CS_VillainHealth villain)
    {
        if (!_player.isLocalPlayer || !EnsureCameras()) return;

        // プレイヤーの正面は、当たった時の向き(悪人の方)
        _frontYaw = transform.eulerAngles.y;

        // 回っている途中(連続奇襲)なら同じ側のまま。始める時は、今のカメラがいる側にする
        if (_state != State.Orbiting) _side = ChooseSide();

        _startTime = Time.unscaledTime;
        Vector3 cameraPosition = PlaceCamera(0f);

        if (_occlusion != null) _occlusion.SetExtraTarget(transform, _occlusionRadius, cameraPosition);

        // 切り替える(使っていない時だけ。戻っている途中なら、すぐ回り込み用カメラへ戻す)
        if (_state != State.Orbiting)
        {
            bool isCut = _enterBlendTime <= 0f;
            SetBlend(isCut
                ? new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.Cut, 0f)
                : new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.EaseInOut, _enterBlendTime));
            _restoreCountdown = isCut ? _restoreFrames : 0;
            _orbitCamera.Priority = _activePriority;
        }
        _state = State.Orbiting;
    }

    // ========================================
    // 状態
    // ========================================

    private void UpdateOrbiting()
    {
        if (!_player.canAct)
        {
            Cancel();
            return;
        }

        // 切り替えのブレンドが終わったら、Brainの既定のブレンドを元に戻す(カットの時はUpdateの始めで戻す)
        if (_enterBlendTime > 0f && _restoreCountdown == 0 && Time.unscaledTime - _startTime > _enterBlendTime + _returnMargin && (_brain == null || !_brain.IsBlending))
        {
            RestoreBlend();
        }

        bool isNextStarted = _returnOnNextAmbush && (_ambush.isWindingUp || _ambush.isLunging);
        bool isFinished = Time.unscaledTime - _startTime >= _orbitTime + _holdTime;
        if (isNextStarted || isFinished) BeginReturn();
    }

    // いつものカメラへ、_returnTime秒かけてなめらかに戻り始める
    private void BeginReturn()
    {
        SetBlend(new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.EaseInOut, _returnTime));
        _restoreCountdown = 0;
        _orbitCamera.Priority = _idlePriority;
        _state = State.Returning;
        _returnTimer = _returnTime + _returnMargin;

        // 戻りのブレンドの間は、実際のカメラの位置から調べる
        if (_occlusion != null) _occlusion.SetCameraPositionOverride(null);
    }

    private void UpdateReturning()
    {
        _returnTimer -= Time.unscaledDeltaTime;
        if (_returnTimer > 0f) return;
        if (_brain != null && _brain.IsBlending) return;

        RestoreBlend();
        if (_occlusion != null) _occlusion.ClearExtraTarget();
        _state = State.Idle;
    }

    // すぐ(カットで)いつものカメラへ戻す
    private void Cancel()
    {
        if (_state == State.Idle) return;

        SetBlend(new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.Cut, 0f));
        _restoreCountdown = _restoreFrames;
        if (_orbitCamera != null) _orbitCamera.Priority = _idlePriority;
        if (_occlusion != null) _occlusion.ClearExtraTarget();
        _state = State.Idle;
    }

    private void SetBlend(CinemachineBlendDefinition blend)
    {
        if (_brain == null) return;

        if (!_isBlendOverridden)
        {
            _originalBlend = _brain.DefaultBlend;
            _isBlendOverridden = true;
        }
        _brain.DefaultBlend = blend;
    }

    private void RestoreBlend()
    {
        if (!_isBlendOverridden) return;

        _isBlendOverridden = false;
        if (_brain != null) _brain.DefaultBlend = _originalBlend;
    }

    // ========================================
    // UIを消す
    // ========================================

    // 回り込んでいる間は消し、それ以外は戻す
    private void UpdateUi()
    {
        bool isHiding = _hideUi && _state == State.Orbiting;
        if (!isHiding && _hiddenCanvases.Count == 0)
        {
            _uiAlpha = 1f;
            return;
        }

        // 消している間は、新しく出たCanvasも探して消す
        if (isHiding && Time.unscaledTime >= _nextRescanTime)
        {
            _nextRescanTime = Time.unscaledTime + _uiRescanInterval;
            CollectCanvases();
        }

        float fadeTime = isHiding ? _uiFadeOutTime : _uiFadeInTime;
        float step = fadeTime > 0f ? Time.unscaledDeltaTime / fadeTime : 1f;
        _uiAlpha = Mathf.MoveTowards(_uiAlpha, isHiding ? 0f : 1f, step);

        if (!isHiding && _uiAlpha >= 1f)
        {
            RestoreUi();
            return;
        }

        foreach (KeyValuePair<Canvas, HiddenCanvas> pair in _hiddenCanvases)
        {
            if (pair.Key == null) continue;
            if (pair.Value.group != null)
            {
                pair.Value.group.alpha = _uiAlpha;
                continue;
            }

            // CanvasGroupが元から付いている物は、半分まで消えた時点でCanvasを無効にする
            bool shouldDisable = _uiAlpha < 0.5f;
            if (shouldDisable && pair.Key.enabled)
            {
                pair.Key.enabled = false;
                pair.Value.isCanvasDisabled = true;
            }
            else if (!shouldDisable && pair.Value.isCanvasDisabled)
            {
                pair.Key.enabled = true;
                pair.Value.isCanvasDisabled = false;
            }
        }
    }

    // 消すCanvas(表示されている一番上のCanvas)を集める
    private void CollectCanvases()
    {
        _canvasBuffer.Clear();
        _canvasBuffer.AddRange(FindObjectsByType<Canvas>(FindObjectsSortMode.None));
        foreach (Canvas canvas in _canvasBuffer)
        {
            if (_hiddenCanvases.ContainsKey(canvas)) continue;
            if (!canvas.isRootCanvas || !canvas.enabled || !canvas.gameObject.activeInHierarchy) continue;
            if (canvas.renderMode == RenderMode.WorldSpace && !_hideWorldSpaceUi) continue;
            if (System.Array.IndexOf(_keepCanvasNames, canvas.gameObject.name) >= 0) continue;

            HiddenCanvas hidden = new HiddenCanvas();
            if (!canvas.TryGetComponent(out CanvasGroup _))
            {
                hidden.group = canvas.gameObject.AddComponent<CanvasGroup>();
                hidden.group.alpha = _uiAlpha;
            }
            _hiddenCanvases.Add(canvas, hidden);
        }
        _canvasBuffer.Clear();
    }

    // 消したUIを全部元に戻す(足したCanvasGroupは外し、無効にしたCanvasは有効に戻す)
    private void RestoreUi()
    {
        foreach (KeyValuePair<Canvas, HiddenCanvas> pair in _hiddenCanvases)
        {
            if (pair.Value.group != null) Destroy(pair.Value.group);
            if (pair.Key != null && pair.Value.isCanvasDisabled) pair.Key.enabled = true;
        }
        _hiddenCanvases.Clear();
        _uiAlpha = 1f;
        _nextRescanTime = 0f;
    }

    // ========================================
    // カメラ
    // ========================================

    // 回り込みの進み具合(0〜1。_orbitCurveの形)。回り終えたら1のまま
    private float GetOrbitRate()
    {
        float t = Mathf.Clamp01((Time.unscaledTime - _startTime) / _orbitTime);
        return _orbitCurve != null && _orbitCurve.length > 0 ? _orbitCurve.Evaluate(t) : t;
    }

    // 進み具合rateの位置に置き、プレイヤーの体の中心へ向ける(置いた位置を返す)
    private Vector3 PlaceCamera(float rate)
    {
        Vector3 center = GetBodyCenter();
        float angle = Mathf.LerpUnclamped(_startAngle, _endAngle, rate);
        float pitch = Mathf.LerpUnclamped(_startPitch, _endPitch, rate);
        float distance = Mathf.Max(0.3f, Mathf.LerpUnclamped(_startDistance, _endDistance, rate));

        // 正面から_side側へangle度回した方向に、pitch度の高さで置く(正のpitchで上から見下ろす)
        float yaw = _frontYaw + _side * angle;
        Vector3 direction = Quaternion.Euler(-pitch, yaw, 0f) * Vector3.forward;   // 中心からカメラへの向き
        Vector3 cameraPosition = center + direction * distance;
        cameraPosition.y = Mathf.Max(cameraPosition.y, GetGroundHeight(cameraPosition) + _groundClearance);

        LensSettings lens = _orbitCamera.Lens;
        lens.FieldOfView = _fieldOfView;
        _orbitCamera.Lens = lens;

        _orbitCamera.transform.SetPositionAndRotation(cameraPosition, Quaternion.LookRotation(center - cameraPosition, Vector3.up));
        return cameraPosition;
    }

    // 回り込む側(今のカメラがいる側。正面から右回り・左回りのうち、今のカメラの位置に近い方)
    private float ChooseSide()
    {
        Vector3 toCamera = Quaternion.Euler(0f, _player.viewYaw, 0f) * Vector3.back;   // プレイヤーから今のカメラへの向き
        Vector3 right = Quaternion.Euler(0f, _frontYaw, 0f) * Vector3.right;
        return Vector3.Dot(toCamera, right) >= 0f ? 1f : -1f;
    }

    // プレイヤーの体の中心(当たり判定の中心。無ければ足元から既定の高さ)
    private Vector3 GetBodyCenter()
    {
        return _body != null ? _body.bounds.center : transform.position + Vector3.up * _fallbackCenterHeight;
    }

    // 回り込み用のCinemachineCameraを用意する(初めて使う時に1回だけ作る)。使えない時はfalse
    private bool EnsureCameras()
    {
        if (_brain == null) _brain = GetComponentInChildren<CinemachineBrain>(true);
        if (_playerCamera == null) _playerCamera = GetComponentInChildren<CinemachineCamera>(true);
        if (_brain == null || _playerCamera == null) return false;
        if (_orbitCamera != null) return true;

        // プレイヤーの子にはしない(シーンの直下に置く)
        GameObject cameraObject = new GameObject("AmbushOrbitCamera");
        _orbitCamera = cameraObject.AddComponent<CinemachineCamera>();
        _orbitCamera.Lens = _playerCamera.Lens;
        _orbitCamera.Priority = _idlePriority;
        _orbitCamera.OutputChannel = _playerCamera.OutputChannel;
        _orbitCamera.StandbyUpdate = CinemachineVirtualCameraBase.StandbyUpdateMode.Never;

        // 揺れが乗るよう、プレイヤーのカメラと同じ設定のImpulse Listenerを付ける
        CinemachineImpulseListener source = _playerCamera.GetComponent<CinemachineImpulseListener>();
        if (source != null)
        {
            CinemachineImpulseListener listener = cameraObject.AddComponent<CinemachineImpulseListener>();
            listener.ApplyAfter = source.ApplyAfter;
            listener.ChannelMask = source.ChannelMask;
            listener.Gain = source.Gain;
            listener.Use2DDistance = source.Use2DDistance;
            listener.UseCameraSpace = source.UseCameraSpace;
            listener.SignalCombinationMode = source.SignalCombinationMode;
            listener.ReactionSettings = source.ReactionSettings;
        }
        return true;
    }

    // positionの真下の地面の高さ(Building・Propと、キャラクターは地面として扱わない。見つからなければ-無限大)
    private float GetGroundHeight(Vector3 position)
    {
        Vector3 origin = position + Vector3.up * _groundCastHeight;
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, _hits, _groundCastDistance, _groundLayers, QueryTriggerInteraction.Ignore);

        float ground = float.NegativeInfinity;
        for (int i = 0; i < count; i++)
        {
            Collider hit = _hits[i].collider;
            if (hit.GetComponentInParent<IDamageable>() != null) continue;
            if (hit.CompareTag("Building") || hit.CompareTag("Prop")) continue;

            ground = Mathf.Max(ground, _hits[i].point.y);
        }
        return ground;
    }
}
