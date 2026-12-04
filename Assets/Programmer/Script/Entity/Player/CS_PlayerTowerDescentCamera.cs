using Unity.Cinemachine;
using UnityEngine;

/*
 * タワーから降下している間(CS_PlayerTowerDescentFlight)、プレイヤーの真下から見上げて映すカメラに切り替えるクラス(プレイヤーに付ける)
 * スカイダイビングで、落ちる人の真下にカメラが付いて一緒に落ちるような映し方
 * 地面の近くまで下りたら、いつもの3人称視点のカメラへなめらかに戻す
 * CS_PlayerTowerDescentFlightのイベントを見て、CinemachineCameraを切り替えるだけ(降下の処理はこのクラスを知らない。外しても降下は動く)
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・流れ(自分のプレイヤー(isLocalPlayer)の画面だけ)
 *   1. 飛び始め(onFlightStarted): 降下用のCinemachineCameraへカットで切り替える
 *   2. 飛んでいる間: カメラはプレイヤーの足元の真下_cameraBelow(m)にぴったり付いて一緒に落ち、真上のプレイヤー(足元から_lookHeight)を見上げる
 *      画面の上が進む方(水平)になるように向ける(進む方へ頭から落ちていくように見える)
 *      着地点の高さ + _groundClearance(m)より下には行かない(地面の下に潜らない)
 *   3. プレイヤーの足元が、着地点の高さから_returnHeight(m)まで下りたら(または飛び終わったら)、_returnTime秒でいつものカメラへ戻す
 * ・切り替え方は奇襲のフィニッシュカメラ(CS_PlayerAmbushFinishCamera)と同じ
 *   降下用のCinemachineCameraは、使う時に実行時に作る(プレイヤーの子にしない)。Lens・揺れの設定はプレイヤーのCinemachineCameraと同じにする
 *   Priorityを上げ下げして切り替える。Brainの既定のブレンドは、切り替えの間だけコードで差し替えて、終わったら元に戻す
 * ・数値はInspectorで変えられる(下からの距離・見上げる高さ・画角・戻る高さ・戻る時間)
 */
// ========================================

[RequireComponent(typeof(CS_Player))]
[RequireComponent(typeof(CS_PlayerTowerDescentFlight))]
public class CS_PlayerTowerDescentCamera : MonoBehaviour
{
    [Header("カメラの位置(プレイヤーの真下)")]
    [SerializeField][Min(0.5f)] private float _cameraBelow = 3.5f;        // プレイヤーの足元から、カメラをどれだけ真下に置くか(m)
    [SerializeField] private float _lookHeight = 1f;                      // 注視点の高さ(プレイヤーの足元から。m)
    [SerializeField][Range(10f, 120f)] private float _fieldOfView = 60f;  // 画角(度。縦)
    [SerializeField][Min(0f)] private float _groundClearance = 1f;        // 着地点の高さから、カメラをどれだけ上に保つか(m)

    [Header("戻る")]
    [SerializeField][Min(0f)] private float _returnHeight = 5f;           // 足元が着地点の高さからこの高さ(m)まで下りたら、いつものカメラへ戻し始める(_cameraBelow + _groundClearance 以上にする)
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

    private CS_Player _player;
    private CS_PlayerTowerDescentFlight _flight;
    private Collider _collider;
    private CinemachineBrain _brain;                    // 自分のカメラのBrain(無ければ何もしない)
    private CinemachineCamera _playerCamera;            // プレイヤーのCinemachineCamera(Lens・揺れの設定の元)
    private CinemachineCamera _descentCamera;           // 降下用のCinemachineCamera(使う時に作る)
    private State _state = State.Idle;
    private float _timer;                               // 戻る残り時間(秒)
    private bool _isBlendOverridden;                    // Brainの既定のブレンドを差し替えているか
    private CinemachineBlendDefinition _originalBlend;  // 差し替える前のBrainの既定のブレンド
    private int _restoreCountdown;                      // 0より大きい間は、Brainのブレンドを元に戻すのを待っている(フレーム数)
    private Vector3 _travelDirection = Vector3.forward; // 進む方(水平。画面の上にする。止まっている時は前の向きのまま)

    private void Awake()
    {
        _player = GetComponent<CS_Player>();
        _flight = GetComponent<CS_PlayerTowerDescentFlight>();
        _collider = GetComponent<Collider>();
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
                UpdateReturning();
                break;
        }
    }

    private void HandleFlightStarted(CS_TowerDescentSAPoint point)
    {
        if (!_player.isLocalPlayer || !EnsureCameras()) return;

        Vector3 forward = Vector3.ProjectOnPlane(point.standPosition - transform.position, Vector3.up);
        _travelDirection = forward.sqrMagnitude > 0.0001f ? forward.normalized : transform.forward;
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

    // プレイヤーの真下にカメラを置き、真上のプレイヤーを見上げる(画面の上が進む方)
    private void PlaceCamera()
    {
        Vector3 horizontal = Vector3.ProjectOnPlane(_flight.velocity, Vector3.up);
        if (horizontal.sqrMagnitude > 0.01f) _travelDirection = horizontal.normalized;

        Vector3 foot = new Vector3(transform.position.x, GetFootY(), transform.position.z);
        if (!TryGetPose(foot, _travelDirection, _flight.landingPosition.y, out Vector3 cameraPosition, out Quaternion cameraRotation)) return;

        LensSettings lens = _descentCamera.Lens;
        lens.FieldOfView = _fieldOfView;
        _descentCamera.Lens = lens;
        _descentCamera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
    }

    public float fieldOfView => _fieldOfView;     // 画角(度。縦。エディタのプレビューも使う)
    public float returnHeight => _returnHeight;   // いつものカメラへ戻り始める高さ(m。エディタのプレビューも使う)

    // 足元の位置・進む方(水平)・着地点の高さから、降下カメラの位置と向きを求める(ゲームとエディタのプレビューで同じ計算を使う)
    public bool TryGetPose(Vector3 foot, Vector3 travelDirection, float landingY, out Vector3 position, out Quaternion rotation)
    {
        position = foot + Vector3.down * _cameraBelow;
        position.y = Mathf.Max(position.y, landingY + _groundClearance);
        rotation = Quaternion.identity;

        Vector3 toTarget = foot + Vector3.up * _lookHeight - position;
        if (toTarget.sqrMagnitude < 0.0001f) return false;

        Vector3 up = travelDirection.sqrMagnitude > 0.0001f ? travelDirection : Vector3.forward;
        rotation = Quaternion.LookRotation(toTarget, up);
        return true;
    }

    // 足元の高さ
    private float GetFootY()
    {
        return _collider != null ? _collider.bounds.min.y : transform.position.y;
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
