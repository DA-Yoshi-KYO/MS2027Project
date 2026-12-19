using System;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/*
 * タワーから降下している間(CS_PlayerTowerDescentFlight)、降下を映すカメラに切り替えるクラス(プレイヤーに付ける)
 * 映し方は2つ(降下ポイントごとに決まる)
 *   付いて落ちる: 飛んだ所の近くに置いたカメラ(引きの絵)の前をギロが通り過ぎたら、ギロの後ろの斜め上へ瞬間移動して、一緒に落ちる。着地して起き上がる間に寄ってから戻す
 *   固定カメラ  : 降下ポイントに置いた固定カメラ(DescentCamera)から、飛んでくるギロを映す。通り過ぎた瞬間に大きく揺らし、少し置いてから戻す
 * 最後は、いつもの3人称視点のカメラへなめらかに戻す
 * CS_PlayerTowerDescentFlightのイベントを見て、CinemachineCameraを切り替えるだけ(降下の処理はこのクラスを知らない。外しても降下は動く)
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・流れ(自分のプレイヤー(isLocalPlayer)の画面だけ)
 *   0. 助走(onRunUpStarted): 走り出す位置の後ろの低い所に置いて動かさず、向きだけ走っていくギロを追う
 *   1. 飛び始め(onFlightStarted): 引きの絵(置いたら動かない)へカットで切り替え、向きだけギロを追う
 *      置く所: 飛んだ所の足元から_wideCameraOffsetの所を、軌道の方へまっすぐ寄せ、軌道(見る所の通り道)から_wideCameraPathDistanceの所に置く
 *      (見る向きは_wideCameraOffsetの所から見た時とほぼ同じまま、ギロが目の前まで飛んでくる。0なら寄せない)
 *      ギロが引きの絵のカメラに一番近づいた時(FindPassRate。目の前を通り過ぎた時)に、向きを補間せずに、2の位置へ瞬間移動する
 *      (_useWideShotがfalseなら、飛び始めから2にする)
 *   2. 飛んでいる間: カメラはプレイヤーの足元から_cameraOffsetの所にぴったり付いて一緒に落ち、足元から_lookOffsetの所を見る
 *      _cameraOffset・_lookOffsetは「進む方」を基準にした向き(x: 右、y: 上、z: 進む方)。進む方は飛び始めに決まり、飛んでいる間は変わらない(CS_PlayerTowerDescentFlight.travelDirection)
 *      画面の上は_screenUpで選ぶ(進む方: 真下から見上げる時向き。真上: 後ろや横から映す時向き)
 *      着地点の高さ + _groundClearance(m)より下には行かない(地面の下に潜らない)
 *   3. 着地したら(onFlightFinished)、起き上がる間(_landingZoomTime秒)に、見る所へ_landingZoomRateの割合だけ寄せてから、_returnTime秒でいつものカメラへ戻す
 * ・固定カメラ(降下ポイントのfixedCameraがある時。CS_TowerDescentSAPoint)
 *   1. 飛び始めに、固定カメラの位置・向きへカットで切り替える
 *   2. 位置は動かさない。_trackPlayerなら、向きを見る所(足元から_lookOffset)へ向け続ける(falseなら置いた向きのまま)
 *   3. 見る所がカメラに一番近づく時を「通り過ぎた」とし、そこから_shakeTime秒、_shakeAngle度で揺らす(だんだん弱くなる)
 *      一番近づく時は、飛び始めに軌道を細かく区切って求める(軌道は始めに少し上がるので、「離れ始めた時」で決めると飛んですぐになってしまうため)
 *      揺れはこのクラスで作る(Perlinノイズで向きを揺らす。攻撃の揺れ(Impulse)とは別)
 *   4. 通り過ぎてから_fixedReturnDelay秒たったら(または飛び終わったら)、_returnTime秒でいつものカメラへ戻す(着地して寄せることはしない)
 *   通り過ぎる時・揺れ・向きは、エディタのプレビューも同じ関数(FindPassRate・TryGetFixedPose・GetShake)を使う
 * ・切り替え方は奇襲のフィニッシュカメラ(CS_PlayerAmbushFinishCamera)と同じ
 *   降下用のCinemachineCameraは、使う時に実行時に作る(プレイヤーの子にしない)。Lens・揺れの設定はプレイヤーのCinemachineCameraと同じにする
 *   Priorityを上げ下げして切り替える。Brainの既定のブレンドは、切り替えの間だけコードで差し替えて、終わったら元に戻す
 * ・2の間は、ゆっくりした手ぶれを足す(いつものカメラへ戻る間に消す)
 * ・引きの絵の間は、DoFのピントをギロに合わせる(実行時に作るVolume ProfileをCS_PlayerScreenEffectで出し入れし、夜のVolumeのDoFを上書きする)
 * ・数値はInspectorで変えられる(カメラの位置・見る所・画面の上・画角・寄せ方・戻る時間)
 *   エディタのプレビュー(CSED_TowerDescentPreview)の「カメラを動かす」で、カメラの位置・見る所をハンドルで動かすこともできる
 */
// ========================================

[RequireComponent(typeof(CS_Player))]
[RequireComponent(typeof(CS_PlayerTowerDescentFlight))]
public class CS_PlayerTowerDescentCamera : MonoBehaviour
{
    // 画面の上をどちらにするか
    public enum ScreenUp
    {
        TravelDirection,    // 真上・真下に近い向きを見る時は進む方、それ以外は真上(真下から見上げる時向き。進む方へ頭から落ちていくように見える)
        WorldUp,            // 真上(後ろや横から映す時向き)
    }

    [Header("カメラの位置(足元から。x: 右、y: 上、z: 進む方。m)")]
    [SerializeField] private Vector3 _cameraOffset = new Vector3(0f, -3.5f, 0f);   // カメラを置く所
    [SerializeField] private Vector3 _lookOffset = new Vector3(0f, 1f, 0f);        // 見る所
    [SerializeField] private ScreenUp _screenUp = ScreenUp.TravelDirection;        // 画面の上
    [SerializeField][Range(10f, 120f)] private float _fieldOfView = 60f;  // 画角(度。縦)
    [SerializeField][Min(0f)] private float _groundClearance = 1f;        // 着地点の高さから、カメラをどれだけ上に保つか(m)

    [Header("飛んだ後の引きの絵(付いて落ちる時。固定カメラの時は使わない)")]
    [SerializeField] private bool _useWideShot = true;                    // 飛んだ後、ギロが目の前を通り過ぎるまで引きの絵で映すか
    [SerializeField] private Vector3 _wideCameraOffset = new Vector3(10f, -20f, 25f);  // 引きの絵のカメラを置く所(飛んだ所の足元から。x: 右、y: 上、z: 進む方。m。置いたら動かない。既定はタワーの斜め下)
    [SerializeField][Min(0f)] private float _wideCameraPathDistance = 3f;             // 引きの絵のカメラを、軌道(見る所の通り道)からこの距離まで寄せる(m。0なら寄せずに_wideCameraOffsetの所)
    [SerializeField] private Vector3 _wideLookOffset = new Vector3(0f, 1f, 0f);       // 引きの絵で見る所(今の足元から。向きだけギロを追う)
    [SerializeField][Range(10f, 120f)] private float _wideFieldOfView = 40f;          // 引きの絵の画角(度。縦)
    [SerializeField][Min(0f)] private float _handShakeAngle = 0.8f;       // 手ぶれ: 後ろの斜め上へ移ってから、いつものカメラへ戻るまでの揺れの強さ(度。戻る間に_returnTime秒で消す)
    [SerializeField][Min(0.01f)] private float _handShakeFrequency = 3f;  // 手ぶれ: 揺れの速さ(ゆっくり揺れる)
    [SerializeField] private bool _useWideShotFocus = true;               // 引きの絵の間、DoFのピントをギロに合わせるか(夜のVolumeのDoFを上書きする)
    [SerializeField][Min(0f)] private float _focusRange = 5f;             // ピント: ギロの前後この距離(m)はくっきり見せる
    [SerializeField][Min(0.1f)] private float _farBlurRange = 30f;        // ピント: くっきりの所から外れて、一番ぼけるまでの距離(m。手前・奥とも)
    [SerializeField][Min(0f)] private float _focusFadeInTime = 0.1f;      // ピントの上書きを入れる時間(実際の時間で秒)
    [SerializeField][Min(0f)] private float _focusFadeOutTime = 0.3f;     // ピントの上書きを外す時間(実際の時間で秒。寄り始めた時から外す)
    [SerializeField] private float _focusPriority = 120f;                 // ピントの上書きのVolumeの優先度(夜のVolumeより上にする)

    [Header("建物をよける(付いて落ちる時)")]
    [SerializeField] private LayerMask _buildingMask = ~0;                // 建物として見るレイヤー(カメラの真下にこの当たり判定があれば、その上へ持ち上げる)
    [SerializeField][Min(0f)] private float _buildingProbeHeight = 3f;    // 建物を探し始める高さ(足元からこの高さの所から、カメラの真下へ調べる。m)
    [SerializeField][Min(0.01f)] private float _liftReturnTime = 0.3f;    // 建物を出た後、持ち上げた分を戻す時間(秒。急に落ちて見えないように)

    [Header("助走(屋上で立つ・走る。カメラは走り出す位置の足元から。x: 右、y: 上、z: 走る方。m)")]
    [SerializeField] private Vector3 _runCameraOffset = new Vector3(0f, 0.3f, -3.5f);  // カメラを置く所(走り出す位置の後ろの低い所。走っている間も動かない)
    [SerializeField] private Vector3 _runLookOffset = new Vector3(0f, 1.5f, 3f);       // 見る所(今の足元から。走っていくギロを追う)
    [SerializeField][Range(10f, 120f)] private float _runFieldOfView = 30f;           // 画角(度。縦)
    [SerializeField][Min(0f)] private float _windShakeAngle = 1.5f;       // 風を切る揺れ: 細かく速い揺れの強さ(度)
    [SerializeField][Min(0.1f)] private float _windShakeFrequency = 25f;  // 風を切る揺れ: 細かく速い揺れの速さ
    [SerializeField][Min(0f)] private float _windSwayAngle = 2f;          // 風を切る揺れ: ゆっくり大きく揺れる強さ(度)
    [SerializeField][Min(0.01f)] private float _windSwayFrequency = 1.5f; // 風を切る揺れ: ゆっくり大きく揺れる速さ
    [SerializeField][Min(0.01f)] private float _windRampTime = 1f;        // 走り出してから、揺れが一番強くなるまで(秒)

    [Header("固定カメラ(降下ポイントにDescentCameraがある時)")]
    [SerializeField] private bool _trackPlayer = true;                    // 向きを、飛んでくるギロ(見る所)へ向け続けるか(falseなら置いた向きのまま)
    [SerializeField][Min(0f)] private float _shakeAngle = 6f;             // 通り過ぎた時の揺れの強さ(度)
    [SerializeField][Min(0.1f)] private float _shakeFrequency = 18f;      // 揺れの速さ(大きいほど細かく揺れる)
    [SerializeField][Min(0.01f)] private float _shakeTime = 0.6f;         // 揺れの長さ(秒。だんだん弱くなる)
    [SerializeField][Min(0f)] private float _fixedReturnDelay = 0.8f;     // 通り過ぎてから、いつものカメラへ戻し始めるまで(秒)

    [Header("着地して戻る(付いて落ちる時)")]
    [SerializeField][Min(0f)] private float _landingZoomTime = 0.5f;      // 着地してから、起き上がる間に寄せる時間(秒)。寄せ終わったら、いつものカメラへ戻し始める
    [SerializeField][Range(0f, 0.95f)] private float _landingZoomRate = 0.5f;   // 寄せる量(カメラから見る所までの距離の割合。0で寄せない)

    [Header("戻る")]
    [SerializeField][Min(0.01f)] private float _returnTime = 0.6f;        // いつものカメラへ戻る時間(秒)

    [Header("切り替え")]
    [SerializeField] private int _activePriority = 100;                   // 降下用のカメラを使っている間のPriority(プレイヤーのカメラより大きく)
    [SerializeField] private int _idlePriority = -100;                    // 使っていない間のPriority(プレイヤーのカメラより小さく)

    private enum State
    {
        Idle,       // 降下用のカメラを使っていない
        RunUp,      // 助走(立つ・走る)を後ろの低い所から映している
        Active,     // 降下用のカメラでプレイヤーを映している
        Landing,    // 着地して、起き上がる間に寄せている(付いて落ちる時)
        Returning,  // いつものカメラへ戻っている
    }

    private const int _restoreFrames = 2;          // Brainのブレンドを元に戻すまで待つフレーム数(Brainが切り替えを処理し終えるまで)
    private const float _returnMargin = 0.1f;      // 戻りが終わったとみなすまでの余裕(秒)
    private const int _passSamples = 400;
    private const float _travelUpStart = 0.94f;     // TravelDirection: 見る向きの縦の成分がこれより大きいと、画面の上を進む方へ寄せ始める(真上から約20度)
    private const float _travelUpFull = 0.995f;     // TravelDirection: これ以上で、画面の上は進む方だけになる(真上から約6度)          // 通り過ぎる時を求める時に、飛ぶ時間を区切る数

    private CS_Player _player;
    private CS_PlayerTowerDescentFlight _flight;
    private CinemachineBrain _brain;                    // 自分のカメラのBrain(無ければ何もしない)
    private CinemachineCamera _playerCamera;            // プレイヤーのCinemachineCamera(Lens・揺れの設定の元)
    private CinemachineCamera _descentCamera;           // 降下用のCinemachineCamera(使う時に作る)
    private State _state = State.Idle;
    private float _timer;                               // 戻る残り時間(秒)
    private bool _isBlendOverridden;                    // Brainの既定のブレンドを差し替えているか
    private CinemachineBlendDefinition _originalBlend;  // 差し替える前のBrainの既定のブレンド
    private int _restoreCountdown;                      // 0より大きい間は、Brainのブレンドを元に戻すのを待っている(フレーム数)

    private Transform _fixedCamera;                     // 今の降下の固定カメラ(nullなら付いて落ちる)
    private float _passRate;                            // 通り過ぎる時(飛ぶ時間の割合。0〜1)
    private bool _hasPassed;                            // 通り過ぎたか
    private float _sincePass;                           // 通り過ぎてからの時間(秒)
    private float _lift;                                // 建物をよけるため、カメラを持ち上げている高さ(m)
    private bool _isWideShot;                           // 引きの絵の間か
    private float _widePassRate;                        // 引きの絵のカメラの前を通り過ぎる時(飛ぶ時間の割合。0〜1。飛び始めに求める)
    private float _handShakeTime = -1f;                 // 手ぶれを始めてからの時間(実際の時間で秒。負なら揺らさない)
    private float _handShakeWeight;                     // 手ぶれの強さの割合(いつものカメラへ戻る間に0へ下げる)
    private Vector3 _wideCameraPosition;                // 引きの絵のカメラの位置(飛び始めに決める)
    private float _landingTime;                         // 着地してからの時間(秒。寄せる進み具合に使う)
    private CS_PlayerScreenEffect _screenEffect;        // 画面効果(ピントの上書きに使う。無ければ上書きしない)
    private VolumeProfile _focusEffect;                 // 実行時に作るピントの上書き(DoF + CSV_ScreenEffectTiming)
    private DepthOfField _focusDepthOfField;
    private CSV_ScreenEffectTiming _focusTiming;
    private bool _isFlightCamera;                       // 飛ぶ間のカメラを使っているか(false: 助走のカメラ)
    private float _landingY;                            // 着地点の高さ(飛び始めに覚える。着地した後の戻りの間も使う)
    private float _liftVelocity;                        // 持ち上げた分を戻す速さ(SmoothDamp用)
    private float _runTime;                             // 走り出してからの時間(秒。風を切る揺れに使う)

    private void Awake()
    {
        _player = GetComponent<CS_Player>();
        _flight = GetComponent<CS_PlayerTowerDescentFlight>();
        _screenEffect = GetComponent<CS_PlayerScreenEffect>();
    }

    private void OnEnable()
    {
        _flight.onRunUpStarted += HandleRunUpStarted;
        _flight.onFlightStarted += HandleFlightStarted;
        _flight.onFlightFinished += HandleFlightFinished;
    }

    private void OnDisable()
    {
        _flight.onRunUpStarted -= HandleRunUpStarted;
        _flight.onFlightStarted -= HandleFlightStarted;
        _flight.onFlightFinished -= HandleFlightFinished;

        Cancel();
        RestoreBlend();
    }

    private void OnDestroy()
    {
        if (_focusEffect != null) Destroy(_focusEffect);
        if (_descentCamera != null) Destroy(_descentCamera.gameObject);
    }

    private void Update()
    {
        if (_restoreCountdown > 0 && --_restoreCountdown == 0 && _state != State.Returning) RestoreBlend();

        switch (_state)
        {
            case State.RunUp:
                if (_flight.isRunning) _runTime += Time.deltaTime;
                PlaceRunCamera();
                break;
            case State.Active:
                UpdateHandShake();
                UpdateActive();
                break;
            case State.Landing:
                UpdateHandShake();
                UpdateLanding();
                break;
            case State.Returning:
                UpdateHandShake();
                if (_isFlightCamera) PlaceCamera();   // 戻っている間も降下カメラをギロに付いて動かす(止めると、切り替えの途中でギロが画面から外れる。固定カメラはギロを追い、揺れを続ける)
                UpdateReturning();
                break;
        }
    }

    // 助走を始めた時: 走り出す位置の後ろの低い所へ、カットで切り替える
    private void HandleRunUpStarted(CS_TowerDescentSAPoint point)
    {
        if (!_player.isLocalPlayer || !EnsureCameras()) return;

        _runTime = 0f;
        _isFlightCamera = false;
        PlaceRunCamera();

        SetBlend(new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.Cut, 0f));
        _restoreCountdown = _restoreFrames;
        _descentCamera.Priority = _activePriority;
        _state = State.RunUp;
    }

    // 助走のカメラを置く(位置は走り出す位置から動かさず、向きは走っていくギロを追う。走っている間は風を切るように揺らす)
    private void PlaceRunCamera()
    {
        Vector3 foot = new Vector3(transform.position.x, GetFootY(), transform.position.z);
        Vector3 cameraPosition;
        Quaternion cameraRotation;
        if (!TryGetRunPose(_flight.runStartFoot, _flight.runDirection, foot, _flight.isRunning ? _runTime : -1f, out cameraPosition, out cameraRotation)) return;

        LensSettings lens = _descentCamera.Lens;
        lens.FieldOfView = _runFieldOfView;
        _descentCamera.Lens = lens;
        _descentCamera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
    }

    // 助走のカメラの位置と向き(runTimeは走り出してからの時間。負なら立っている(揺れない))
    public bool TryGetRunPose(Vector3 runStartFoot, Vector3 runDirection, Vector3 foot, float runTime, out Vector3 position, out Quaternion rotation)
    {
        Quaternion frame = GetFrame(runDirection);
        position = runStartFoot + frame * _runCameraOffset;
        rotation = Quaternion.identity;

        Vector3 toTarget = foot + frame * _runLookOffset - position;
        if (toTarget.sqrMagnitude < 0.0001f) return false;

        Vector3 up = Vector3.Cross(toTarget.normalized, Vector3.up).sqrMagnitude < 0.0001f ? frame * Vector3.forward : Vector3.up;
        rotation = Quaternion.LookRotation(toTarget, up) * GetWindShake(runTime);
        return true;
    }

    // 風を切る揺れ(細かく速い揺れ + ゆっくり大きく揺れる)。走り出してから_windRampTimeかけて強くなる
    public Quaternion GetWindShake(float runTime)
    {
        if (runTime < 0f) return Quaternion.identity;

        float ramp = Mathf.Clamp01(runTime / _windRampTime);
        ramp *= ramp;   // 始めはゆっくり強くなる
        float fast = runTime * _windShakeFrequency;
        float slow = runTime * _windSwayFrequency;
        float pitch = Noise(fast, 1.7f) * _windShakeAngle + Noise(slow, 8.3f) * _windSwayAngle;
        float yaw = Noise(3.9f, fast) * _windShakeAngle + Noise(12.1f, slow) * _windSwayAngle;
        float roll = Noise(fast, 6.2f) * _windShakeAngle * 0.5f + Noise(slow, 15.4f) * _windSwayAngle * 1.5f;
        return Quaternion.Euler(pitch * ramp, yaw * ramp, roll * ramp);
    }

    private void HandleFlightStarted(CS_TowerDescentSAPoint point)
    {
        if (!_player.isLocalPlayer || !EnsureCameras()) return;

        _fixedCamera = point.fixedCamera;
        _isFlightCamera = true;
        _landingY = _flight.landingPosition.y;
        _lift = 0f;
        _liftVelocity = 0f;
        _hasPassed = false;
        _sincePass = 0f;
        _landingTime = 0f;
        if (_fixedCamera != null) _passRate = FindPassRate(_flight.EvaluateFoot, _fixedCamera.position, _flight.travelDirection);

        // 付いて落ちる時は、飛んだ所の近くに置いた引きの絵のカメラで、ギロが目の前を通り過ぎるまで映す
        EndWideShot();
        StopHandShake();
        if (_fixedCamera == null && _useWideShot)
        {
            Vector3 startFoot = new Vector3(transform.position.x, GetFootY(), transform.position.z);
            _wideCameraPosition = GetWideCameraPosition(startFoot, _flight.EvaluateFoot, _flight.travelDirection);
            _widePassRate = FindWidePassRate(_flight.EvaluateFoot, _wideCameraPosition, _flight.travelDirection);
            _isWideShot = true;
            SetFocusHeld(true);
        }
        else if (_fixedCamera == null)
        {
            StartHandShake();
        }
        PlaceCamera();

        SetBlend(new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.Cut, 0f));
        _restoreCountdown = _restoreFrames;
        _descentCamera.Priority = _activePriority;
        _state = State.Active;
    }

    // 着地した時: 付いて落ちる時は、起き上がる間に寄せてから戻す。それ以外はすぐ戻す
    private void HandleFlightFinished(CS_TowerDescentSAPoint point)
    {
        if (_state == State.Active && _fixedCamera == null && _landingZoomTime > 0f)
        {
            EndWideShot();   // 通り過ぎる前に着いた時も、後ろの斜め上から寄せる
            _landingTime = 0f;
            _state = State.Landing;
            PlaceCamera();
            return;
        }
        if (_state == State.Active || _state == State.RunUp) BeginReturn();
    }

    private void UpdateActive()
    {
        // 引きの絵のカメラの前を通り過ぎたら、後ろの斜め上へ瞬間移動する(同じカメラの位置・向きを書き換えるだけなので、補間されない)
        if (_isWideShot && _flight.isFlying && _flight.progress >= _widePassRate)
        {
            EndWideShot();
            StartHandShake();
        }

        PlaceCamera();

        if (_fixedCamera != null && _hasPassed && _sincePass >= _fixedReturnDelay) BeginReturn();
    }

    // 着地して起き上がる間: 見る所へ寄せていき、寄せ終わったら戻す
    private void UpdateLanding()
    {
        _landingTime += Time.deltaTime;
        PlaceCamera();
        if (_landingTime >= _landingZoomTime) BeginReturn();
    }

    // 寄せる割合(0〜1)。着地してからの時間で、始めは速く、最後はゆっくり止まる
    private float GetLandingZoom()
    {
        if (_state != State.Landing && !(_state == State.Returning && _landingTime > 0f)) return 0f;
        float t = _landingZoomTime > 0f ? Mathf.Clamp01(_landingTime / _landingZoomTime) : 1f;
        return 1f - (1f - t) * (1f - t);
    }

    private void BeginReturn()
    {
        EndWideShot();
        SetBlend(new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.EaseInOut, _returnTime));
        _descentCamera.Priority = _idlePriority;
        _state = State.Returning;
        _timer = _returnTime + _returnMargin;
    }

    private void UpdateReturning()
    {
        _timer -= Time.unscaledDeltaTime;
        if (_timer > 0f) return;
        if (_brain != null && _brain.IsBlending) return;

        RestoreBlend();
        StopHandShake();
        _state = State.Idle;
    }

    private void Cancel()
    {
        EndWideShot();
        StopHandShake();
        _landingTime = 0f;
        if (_state == State.Idle) return;

        SetBlend(new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.Cut, 0f));
        _restoreCountdown = _restoreFrames;
        if (_descentCamera != null) _descentCamera.Priority = _idlePriority;
        _state = State.Idle;
    }

    // カメラを置く(付いて落ちる: 足元から_cameraOffsetの所に置き、_lookOffsetの所を見る。固定カメラ: 固定カメラの所からギロを見て、通り過ぎたら揺らす)
    private void PlaceCamera()
    {
        Vector3 foot = new Vector3(transform.position.x, GetFootY(), transform.position.z);
        Vector3 cameraPosition;
        Quaternion cameraRotation;
        if (_fixedCamera != null)
        {
            UpdatePass(foot);
            TryGetFixedPose(_fixedCamera, foot, _flight.travelDirection, _hasPassed ? _sincePass : -1f, out cameraPosition, out cameraRotation);
        }
        else if (!TryGetPose(foot, _flight.travelDirection, _landingY, out cameraPosition, out cameraRotation, UpdateLift(foot)))
        {
            return;
        }

        float fieldOfView = _fieldOfView;
        if (_fixedCamera == null && _isWideShot) ApplyWideShot(foot, ref cameraPosition, ref cameraRotation, ref fieldOfView);
        if (_fixedCamera == null) cameraPosition = ApplyLandingZoom(foot, cameraPosition);
        if (_fixedCamera == null && _handShakeTime >= 0f) cameraRotation *= GetHandShake();
        UpdateFocus(cameraPosition);

        LensSettings lens = _descentCamera.Lens;
        lens.FieldOfView = fieldOfView;
        _descentCamera.Lens = lens;
        _descentCamera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
    }

    // 着地して起き上がる間: カメラを見る所へまっすぐ寄せる(同じ線の上を動くので、向きは変わらない)
    private Vector3 ApplyLandingZoom(Vector3 foot, Vector3 cameraPosition)
    {
        float zoom = GetLandingZoom() * _landingZoomRate;
        if (zoom <= 0f) return cameraPosition;
        return Vector3.Lerp(cameraPosition, GetLookPosition(foot, _flight.travelDirection), zoom);
    }

    // 手ぶれを始める(後ろの斜め上へ移った時から)
    private void StartHandShake()
    {
        _handShakeTime = 0f;
        _handShakeWeight = 1f;
    }

    // 手ぶれを進める(降りている間も揺らし続け、いつものカメラへ戻る間に_returnTime秒で消す)
    private void UpdateHandShake()
    {
        if (_handShakeTime < 0f) return;

        _handShakeTime += Time.unscaledDeltaTime;
        if (_state != State.Returning) return;

        _handShakeWeight -= Time.unscaledDeltaTime / _returnTime;
        if (_handShakeWeight <= 0f) StopHandShake();
    }

    private void StopHandShake()
    {
        _handShakeTime = -1f;
        _handShakeWeight = 0f;
    }

    // 手ぶれの向き(ゆっくりした小さな揺れ。Perlinノイズ)
    private Quaternion GetHandShake()
    {
        float time = _handShakeTime * _handShakeFrequency;
        float angle = _handShakeAngle * _handShakeWeight;
        float pitch = Noise(time, 21.3f) * angle;
        float yaw = Noise(33.7f, time) * angle;
        float roll = Noise(time, 47.1f) * angle * 0.5f;
        return Quaternion.Euler(pitch, yaw, roll);
    }

    // 引きの絵: カメラは軌道のすぐ横に置いたまま動かさず、向きだけギロ(見る所)を追う
    private void ApplyWideShot(Vector3 foot, ref Vector3 position, ref Quaternion rotation, ref float fieldOfView)
    {
        position = _wideCameraPosition;
        rotation = GetWideRotation(_wideCameraPosition, foot, _flight.travelDirection, rotation);
        fieldOfView = _wideFieldOfView;
    }

    public bool useWideShot => _useWideShot;             // 飛んだ後に引きの絵で映すか(エディタのプレビューも使う)
    public float wideFieldOfView => _wideFieldOfView;    // 引きの絵の画角(エディタのプレビューも使う)

    // 引きの絵のカメラを置く所(ゲームとエディタのプレビューで同じ計算を使う)
    // 飛んだ所の足元から_wideCameraOffsetの所を、軌道(見る所の通り道)の一番近い点の方へまっすぐ寄せ、そこから_wideCameraPathDistanceの所にする
    public Vector3 GetWideCameraPosition(Vector3 startFoot, Func<float, Vector3> footAt, Vector3 travelDirection)
    {
        Quaternion frame = GetFrame(travelDirection);
        Vector3 basePosition = startFoot + frame * _wideCameraOffset;
        if (_wideCameraPathDistance <= 0f) return basePosition;

        // 軌道の上で、置く所に一番近い点
        Vector3 nearest = footAt(0f) + frame * _wideLookOffset;
        for (int i = 1; i <= _passSamples; i++)
        {
            Vector3 point = footAt((float)i / _passSamples) + frame * _wideLookOffset;
            if ((point - basePosition).sqrMagnitude < (nearest - basePosition).sqrMagnitude) nearest = point;
        }

        Vector3 away = basePosition - nearest;
        if (away.magnitude <= _wideCameraPathDistance) return basePosition;   // もう十分近い
        return nearest + away.normalized * _wideCameraPathDistance;
    }

    // 引きの絵のカメラの向き(見る所へ向ける。ゲームとエディタのプレビューで同じ計算を使う)
    public Quaternion GetWideRotation(Vector3 cameraPosition, Vector3 foot, Vector3 travelDirection, Quaternion fallback)
    {
        Vector3 toTarget = foot + GetFrame(travelDirection) * _wideLookOffset - cameraPosition;
        return toTarget.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(toTarget, Vector3.up) : fallback;
    }

    // 引きの絵をやめる
    private void EndWideShot()
    {
        _isWideShot = false;
        SetFocusHeld(false);
    }

    // 引きの絵のカメラの前を通り過ぎる時(見る所が引きの絵のカメラに一番近づく時。飛ぶ時間の割合0〜1)
    public float FindWidePassRate(Func<float, Vector3> footAt, Vector3 cameraPosition, Vector3 travelDirection)
    {
        Quaternion frame = GetFrame(travelDirection);
        float closest = float.PositiveInfinity;
        float passRate = 0f;
        for (int i = 0; i <= _passSamples; i++)
        {
            float rate = (float)i / _passSamples;
            float distance = Vector3.Distance(cameraPosition, footAt(rate) + frame * _wideLookOffset);
            if (distance < closest)
            {
                closest = distance;
                passRate = rate;
            }
        }
        return passRate;
    }

    // ピントの上書きを入れる・外す(CS_PlayerScreenEffectで、実際の時間でふわっと出し入れする)
    private void SetFocusHeld(bool isHeld)
    {
        if (_screenEffect == null) return;
        if (isHeld && !_useWideShotFocus) return;
        if (isHeld && _focusEffect == null) CreateFocusEffect();
        if (_focusEffect == null) return;

        _focusTiming.fadeInTime.value = _focusFadeInTime;
        _focusTiming.fadeOutTime.value = _focusFadeOutTime;
        _screenEffect.SetHeld(_focusEffect, isHeld);
    }

    // ピントの距離を、カメラからギロまでの距離に合わせる(外している途中もギロに合わせ続ける)
    private void UpdateFocus(Vector3 cameraPosition)
    {
        if (_focusEffect == null) return;

        float distance = Vector3.Distance(cameraPosition, transform.position + Vector3.up);
        float nearEnd = Mathf.Max(0f, distance - _focusRange);
        _focusDepthOfField.nearFocusStart.value = Mathf.Max(0f, nearEnd - _farBlurRange);
        _focusDepthOfField.nearFocusEnd.value = nearEnd;
        _focusDepthOfField.farFocusStart.value = distance + _focusRange;
        _focusDepthOfField.farFocusEnd.value = distance + _focusRange + _farBlurRange;
    }

    // ピントの上書きを作る(DoFは手動で、手前・奥のぼけ始めの距離を毎フレーム変える)
    private void CreateFocusEffect()
    {
        _focusEffect = ScriptableObject.CreateInstance<VolumeProfile>();
        _focusEffect.name = "DescentFocus";

        _focusDepthOfField = _focusEffect.Add<DepthOfField>(true);
        _focusDepthOfField.focusMode.value = DepthOfFieldMode.Manual;

        // 優先度はCS_PlayerScreenEffectが最初にVolumeを作る時に読むので、ここで入れておく
        _focusTiming = _focusEffect.Add<CSV_ScreenEffectTiming>(true);
        _focusTiming.priority.value = _focusPriority;
    }

    public float fieldOfView => _fieldOfView;     // 画角(度。縦。エディタのプレビューも使う)

    // 固定カメラ: 通り過ぎたかを調べ、通り過ぎた後は時間を数える
    private void UpdatePass(Vector3 foot)
    {
        if (_hasPassed)
        {
            _sincePass += Time.deltaTime;
            return;
        }

        if (_flight.isFlying && _flight.progress >= _passRate)
        {
            _hasPassed = true;
            _sincePass = (_flight.progress - _passRate) * _flight.duration;
        }
    }

    public float shakeTime => _shakeTime;                 // 揺れの長さ(秒。エディタのプレビューも使う)
    public float fixedReturnDelay => _fixedReturnDelay;   // 通り過ぎてから戻し始めるまで(秒。エディタのプレビューも使う)

    // 見る所(足元から_lookOffset。進む方が基準)
    public Vector3 GetLookPosition(Vector3 foot, Vector3 travelDirection)
    {
        return foot + GetFrame(travelDirection) * _lookOffset;
    }

    // 通り過ぎる時(見る所が固定カメラに一番近づく時。飛ぶ時間の割合0〜1)。footAtは飛ぶ時間の割合から足元の位置を返す(ゲームとエディタのプレビューで同じ計算を使う)
    public float FindPassRate(Func<float, Vector3> footAt, Vector3 cameraPosition, Vector3 travelDirection)
    {
        float closest = float.PositiveInfinity;
        float passRate = 0f;
        for (int i = 0; i <= _passSamples; i++)
        {
            float rate = (float)i / _passSamples;
            float distance = Vector3.Distance(cameraPosition, GetLookPosition(footAt(rate), travelDirection));
            if (distance < closest)
            {
                closest = distance;
                passRate = rate;
            }
        }
        return passRate;
    }

    // 固定カメラの位置と向き(sincePassは通り過ぎてからの時間。負なら通り過ぎていない)(ゲームとエディタのプレビューで同じ計算を使う)
    public void TryGetFixedPose(Transform fixedCamera, Vector3 foot, Vector3 travelDirection, float sincePass, out Vector3 position, out Quaternion rotation)
    {
        position = fixedCamera.position;
        rotation = fixedCamera.rotation;

        if (_trackPlayer)
        {
            Vector3 toTarget = GetLookPosition(foot, travelDirection) - position;
            if (toTarget.sqrMagnitude > 0.0001f)
            {
                // 真上・真下を見る時は、画面の上を固定カメラの上にする
                Vector3 up = Vector3.Cross(toTarget.normalized, Vector3.up).sqrMagnitude < 0.0001f ? fixedCamera.up : Vector3.up;
                rotation = Quaternion.LookRotation(toTarget, up);
            }
        }

        rotation *= GetShake(sincePass);
    }

    // 通り過ぎてからの時間から、揺れの回転(負・_shakeTime以上なら揺れない)。だんだん弱くなる
    public Quaternion GetShake(float sincePass)
    {
        if (sincePass < 0f || sincePass >= _shakeTime || _shakeAngle <= 0f) return Quaternion.identity;

        float strength = _shakeAngle * (1f - sincePass / _shakeTime);
        float t = sincePass * _shakeFrequency;
        return Quaternion.Euler(Noise(t, 0.3f) * strength, Noise(0.7f, t) * strength, Noise(t, 5.1f) * strength * 0.5f);
    }

    // -1〜1のノイズ
    private static float Noise(float x, float y)
    {
        return Mathf.Clamp((Mathf.PerlinNoise(x, y) - 0.5f) * 4f, -1f, 1f);
    }

    public Vector3 cameraOffset => _cameraOffset; // カメラを置く所(足元から。進む方が基準。エディタのプレビューも使う)
    public Vector3 lookOffset => _lookOffset;     // 見る所(足元から。進む方が基準。エディタのプレビューも使う)

    // 進む方(水平)を基準にした向き(x: 右、y: 上、z: 進む方)。_cameraOffset・_lookOffsetをワールドの向きにする時に使う
    public static Quaternion GetFrame(Vector3 travelDirection)
    {
        Vector3 forward = Vector3.ProjectOnPlane(travelDirection, Vector3.up);
        return Quaternion.LookRotation(forward.sqrMagnitude > 0.0001f ? forward.normalized : Vector3.forward, Vector3.up);
    }

    // 付いて落ちるカメラを置く所(持ち上げる前)
    private Vector3 GetCameraPosition(Vector3 foot, Vector3 travelDirection, float landingY)
    {
        Vector3 position = foot + GetFrame(travelDirection) * _cameraOffset;
        position.y = Mathf.Max(position.y, landingY + _groundClearance);
        return position;
    }

    // 建物をよける: カメラの真下に建物の床があれば、床から_groundClearanceの高さまで持ち上げる
    // 持ち上げる時はすぐ(建物の中に入らないように)、下ろす時は_liftReturnTimeかけてなめらかに
    private float UpdateLift(Vector3 foot)
    {
        Vector3 position = GetCameraPosition(foot, _flight.travelDirection, _landingY);
        float target = 0f;
        float top = foot.y + _buildingProbeHeight;
        if (top > position.y && TryFindFloor(new Vector3(position.x, top, position.z), top - position.y + _groundClearance, out float floorY))
        {
            target = Mathf.Max(0f, floorY + _groundClearance - position.y);
        }

        if (target >= _lift)
        {
            _lift = target;
            _liftVelocity = 0f;
        }
        else
        {
            _lift = Mathf.SmoothDamp(_lift, target, ref _liftVelocity, _liftReturnTime);
        }
        return _lift;
    }

    // originから真下へ、建物の床を探す(自分の当たり判定・トリガーは除く)
    private bool TryFindFloor(Vector3 origin, float distance, out float floorY)
    {
        floorY = float.NegativeInfinity;
        bool found = false;
        foreach (RaycastHit hit in Physics.RaycastAll(origin, Vector3.down, distance, _buildingMask, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.transform.IsChildOf(transform)) continue;
            if (hit.point.y <= floorY) continue;

            floorY = hit.point.y;
            found = true;
        }
        return found;
    }

    // 足元の位置・進む方(水平)・着地点の高さから、降下カメラの位置と向きを求める(ゲームとエディタのプレビューで同じ計算を使う)
    // liftは建物をよけるために持ち上げる高さ(ゲームだけ。プレビューは0)
    public bool TryGetPose(Vector3 foot, Vector3 travelDirection, float landingY, out Vector3 position, out Quaternion rotation, float lift = 0f)
    {
        Quaternion frame = GetFrame(travelDirection);
        position = GetCameraPosition(foot, travelDirection, landingY) + Vector3.up * lift;
        rotation = Quaternion.identity;

        Vector3 toTarget = foot + frame * _lookOffset - position;
        if (toTarget.sqrMagnitude < 0.0001f) return false;

        // 画面の上。見る向きとほぼ同じ向きだと決まらないので、その時はもう一方を使う
        // TravelDirectionでも、進む方を上にするのは真上・真下に近い向きを見る時だけ(横から見る時に進む方を上にすると画面が大きく傾くため)。間はなめらかに切り替える
        Vector3 forward = frame * Vector3.forward;
        Vector3 up = Vector3.up;
        if (_screenUp == ScreenUp.TravelDirection)
        {
            float vertical = Mathf.InverseLerp(_travelUpStart, _travelUpFull, Mathf.Abs(toTarget.normalized.y));
            up = Vector3.Slerp(Vector3.up, forward, Mathf.SmoothStep(0f, 1f, vertical));
        }
        if (Vector3.Cross(toTarget.normalized, up).sqrMagnitude < 0.0001f) up = _screenUp == ScreenUp.TravelDirection ? Vector3.up : forward;

        rotation = Quaternion.LookRotation(toTarget, up);
        return true;
    }

    // 足元の高さ。見た目の位置(transform。Rigidbodyの補間でなめらかに動く)から求める
    // (当たり判定(Collider)の位置は物理の更新の時にしか動かないので、それを使うとギロとカメラが毎フレームずれて、ギロがぶるぶるして見える)
    private float GetFootY()
    {
        return transform.position.y - _flight.footOffset;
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

    // 自分のカメラのBrain・プレイヤーのCinemachineCameraを探し、降下用のCinemachineCameraを作る(作れなければfalse)
    private bool EnsureCameras()
    {
        if (_brain == null) _brain = GetComponentInChildren<CinemachineBrain>(true);
        if (_playerCamera == null) _playerCamera = GetComponentInChildren<CinemachineCamera>(true);
        if (_brain == null || _playerCamera == null) return false;
        if (_descentCamera != null) return true;

        GameObject cameraObject = new GameObject("TowerDescentCamera");
        _descentCamera = cameraObject.AddComponent<CinemachineCamera>();
        _descentCamera.Lens = _playerCamera.Lens;
        _descentCamera.Priority = _idlePriority;
        _descentCamera.OutputChannel = _playerCamera.OutputChannel;
        _descentCamera.StandbyUpdate = CinemachineVirtualCameraBase.StandbyUpdateMode.Never;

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
}
