using System;
using Unity.Cinemachine;
using UnityEngine;

/*
 * タワーから降下している間(CS_PlayerTowerDescentFlight)、降下を映すカメラに切り替えるクラス(プレイヤーに付ける)
 * 映し方は2つ(降下ポイントごとに決まる)
 *   付いて落ちる: プレイヤーに付いて一緒に落ちる(既定は、真下から見上げるスカイダイビングのような映し方)。地面の近くまで下りたら戻す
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
 *   1. 飛び始め(onFlightStarted): 降下用のCinemachineCameraへカットで切り替える
 *   2. 飛んでいる間: カメラはプレイヤーの足元から_cameraOffsetの所にぴったり付いて一緒に落ち、足元から_lookOffsetの所を見る
 *      _cameraOffset・_lookOffsetは「進む方」を基準にした向き(x: 右、y: 上、z: 進む方)。進む方は飛び始めに決まり、飛んでいる間は変わらない(CS_PlayerTowerDescentFlight.travelDirection)
 *      画面の上は_screenUpで選ぶ(進む方: 真下から見上げる時向き。真上: 後ろや横から映す時向き)
 *      着地点の高さ + _groundClearance(m)より下には行かない(地面の下に潜らない)
 *   3. プレイヤーの足元が、着地点の高さから_returnHeight(m)まで下りたら(または飛び終わったら)、_returnTime秒でいつものカメラへ戻す
 * ・固定カメラ(降下ポイントのfixedCameraがある時。CS_TowerDescentSAPoint)
 *   1. 飛び始めに、固定カメラの位置・向きへカットで切り替える
 *   2. 位置は動かさない。_trackPlayerなら、向きを見る所(足元から_lookOffset)へ向け続ける(falseなら置いた向きのまま)
 *   3. 見る所がカメラに一番近づく時を「通り過ぎた」とし、そこから_shakeTime秒、_shakeAngle度で揺らす(だんだん弱くなる)
 *      一番近づく時は、飛び始めに軌道を細かく区切って求める(軌道は始めに少し上がるので、「離れ始めた時」で決めると飛んですぐになってしまうため)
 *      揺れはこのクラスで作る(Perlinノイズで向きを揺らす。攻撃の揺れ(Impulse)とは別)
 *   4. 通り過ぎてから_fixedReturnDelay秒たったら(または飛び終わったら)、_returnTime秒でいつものカメラへ戻す(_returnHeightは使わない)
 *   通り過ぎる時・揺れ・向きは、エディタのプレビューも同じ関数(FindPassRate・TryGetFixedPose・GetShake)を使う
 * ・切り替え方は奇襲のフィニッシュカメラ(CS_PlayerAmbushFinishCamera)と同じ
 *   降下用のCinemachineCameraは、使う時に実行時に作る(プレイヤーの子にしない)。Lens・揺れの設定はプレイヤーのCinemachineCameraと同じにする
 *   Priorityを上げ下げして切り替える。Brainの既定のブレンドは、切り替えの間だけコードで差し替えて、終わったら元に戻す
 * ・数値はInspectorで変えられる(カメラの位置・見る所・画面の上・画角・戻る高さ・戻る時間)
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
        TravelDirection,    // 進む方(真下から見上げる時向き。進む方へ頭から落ちていくように見える)
        WorldUp,            // 真上(後ろや横から映す時向き)
    }

    [Header("カメラの位置(足元から。x: 右、y: 上、z: 進む方。m)")]
    [SerializeField] private Vector3 _cameraOffset = new Vector3(0f, -3.5f, 0f);   // カメラを置く所
    [SerializeField] private Vector3 _lookOffset = new Vector3(0f, 1f, 0f);        // 見る所
    [SerializeField] private ScreenUp _screenUp = ScreenUp.TravelDirection;        // 画面の上
    [SerializeField][Range(10f, 120f)] private float _fieldOfView = 60f;  // 画角(度。縦)
    [SerializeField][Min(0f)] private float _groundClearance = 1f;        // 着地点の高さから、カメラをどれだけ上に保つか(m)

    [Header("固定カメラ(降下ポイントにDescentCameraがある時)")]
    [SerializeField] private bool _trackPlayer = true;                    // 向きを、飛んでくるギロ(見る所)へ向け続けるか(falseなら置いた向きのまま)
    [SerializeField][Min(0f)] private float _shakeAngle = 6f;             // 通り過ぎた時の揺れの強さ(度)
    [SerializeField][Min(0.1f)] private float _shakeFrequency = 18f;      // 揺れの速さ(大きいほど細かく揺れる)
    [SerializeField][Min(0.01f)] private float _shakeTime = 0.6f;         // 揺れの長さ(秒。だんだん弱くなる)
    [SerializeField][Min(0f)] private float _fixedReturnDelay = 0.8f;     // 通り過ぎてから、いつものカメラへ戻し始めるまで(秒)

    [Header("戻る")]
    [SerializeField][Min(0f)] private float _returnHeight = 5f;           // 足元が着地点の高さからこの高さ(m)まで下りたら、いつものカメラへ戻し始める(カメラが地面に着く高さより上にする)
    [SerializeField][Min(0.01f)] private float _returnTime = 0.6f;        // いつものカメラへ戻る時間(秒)

    [Header("切り替え")]
    [SerializeField] private int _activePriority = 100;                   // 降下用のカメラを使っている間のPriority(プレイヤーのカメラより大きく)
    [SerializeField] private int _idlePriority = -100;                    // 使っていない間のPriority(プレイヤーのカメラより小さく)

    private enum State
    {
        Idle,       // 降下用のカメラを使っていない
        Active,     // 降下用のカメラでプレイヤーを映している
        Returning,  // いつものカメラへ戻っている
    }

    private const int _restoreFrames = 2;          // Brainのブレンドを元に戻すまで待つフレーム数(Brainが切り替えを処理し終えるまで)
    private const float _returnMargin = 0.1f;      // 戻りが終わったとみなすまでの余裕(秒)
    private const int _passSamples = 400;          // 通り過ぎる時を求める時に、飛ぶ時間を区切る数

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

    private void Awake()
    {
        _player = GetComponent<CS_Player>();
        _flight = GetComponent<CS_PlayerTowerDescentFlight>();
    }

    private void OnEnable()
    {
        _flight.onFlightStarted += HandleFlightStarted;
        _flight.onFlightFinished += HandleFlightFinished;
    }

    private void OnDisable()
    {
        _flight.onFlightStarted -= HandleFlightStarted;
        _flight.onFlightFinished -= HandleFlightFinished;

        Cancel();
        RestoreBlend();
    }

    private void OnDestroy()
    {
        if (_descentCamera != null) Destroy(_descentCamera.gameObject);
    }

    private void Update()
    {
        if (_restoreCountdown > 0 && --_restoreCountdown == 0 && _state != State.Returning) RestoreBlend();

        switch (_state)
        {
            case State.Active:
                UpdateActive();
                break;
            case State.Returning:
                if (_fixedCamera != null) PlaceCamera();   // 固定カメラは、戻っている間もギロを追い、揺れを続ける
                UpdateReturning();
                break;
        }
    }

    private void HandleFlightStarted(CS_TowerDescentSAPoint point)
    {
        if (!_player.isLocalPlayer || !EnsureCameras()) return;

        _fixedCamera = point.fixedCamera;
        _hasPassed = false;
        _sincePass = 0f;
        if (_fixedCamera != null) _passRate = FindPassRate(_flight.EvaluateFoot, _fixedCamera.position, _flight.travelDirection);
        PlaceCamera();

        SetBlend(new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.Cut, 0f));
        _restoreCountdown = _restoreFrames;
        _descentCamera.Priority = _activePriority;
        _state = State.Active;
    }

    private void HandleFlightFinished(CS_TowerDescentSAPoint point)
    {
        if (_state == State.Active) BeginReturn();
    }

    private void UpdateActive()
    {
        PlaceCamera();

        if (_fixedCamera != null)
        {
            if (_hasPassed && _sincePass >= _fixedReturnDelay) BeginReturn();
            return;
        }

        float footHeight = GetFootY() - _flight.landingPosition.y;
        if (footHeight <= _returnHeight) BeginReturn();
    }

    private void BeginReturn()
    {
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
        _state = State.Idle;
    }

    private void Cancel()
    {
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
        else if (!TryGetPose(foot, _flight.travelDirection, _flight.landingPosition.y, out cameraPosition, out cameraRotation))
        {
            return;
        }

        LensSettings lens = _descentCamera.Lens;
        lens.FieldOfView = _fieldOfView;
        _descentCamera.Lens = lens;
        _descentCamera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
    }

    public float fieldOfView => _fieldOfView;     // 画角(度。縦。エディタのプレビューも使う)
    public float returnHeight => _returnHeight;   // いつものカメラへ戻り始める高さ(m。エディタのプレビューも使う)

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

    // 足元の位置・進む方(水平)・着地点の高さから、降下カメラの位置と向きを求める(ゲームとエディタのプレビューで同じ計算を使う)
    public bool TryGetPose(Vector3 foot, Vector3 travelDirection, float landingY, out Vector3 position, out Quaternion rotation)
    {
        Quaternion frame = GetFrame(travelDirection);
        position = foot + frame * _cameraOffset;
        position.y = Mathf.Max(position.y, landingY + _groundClearance);
        rotation = Quaternion.identity;

        Vector3 toTarget = foot + frame * _lookOffset - position;
        if (toTarget.sqrMagnitude < 0.0001f) return false;

        // 画面の上。見る向きとほぼ同じ向きだと決まらないので、その時はもう一方を使う
        Vector3 forward = frame * Vector3.forward;
        Vector3 up = _screenUp == ScreenUp.TravelDirection ? forward : Vector3.up;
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
