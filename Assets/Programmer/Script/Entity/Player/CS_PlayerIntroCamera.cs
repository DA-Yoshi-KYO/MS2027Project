using Unity.Netcode;
using UnityEngine;
#if UNITY_EDITOR
using UnityEngine.InputSystem;
#endif

/*
 * ゲームのスタート時(自分のプレイヤーが出てきた時)に、カメラをプレイヤーの周りで下から上へ螺旋状に回すクラス
 * 回り終わると、いつものプレイヤー視点のカメラの位置・向きにぴったり重なって、そのまま操作に移る
 *
 * 制作者：　秋野翔太
 */

// ========================================
/*
 * メモ
 * ・自分のプレイヤー(CS_Player.isLocalPlayer)が操作を始めた時に、CS_PlayerがPlay()を呼ぶ。自分の画面だけの演出なので通信はしない
 *   NPC・他人のプレイヤーでは動かない。リスポーンでは流さない
 * ・カメラの動かし方: いつものカメラと同じく「注視点(プレイヤーの足元から高さ)の周りを、左右の角度・上下の角度・距離」で決める
 *   始め: 下から見上げる(_startPitch、マイナスが下)・近め(_startDistance)・いつもの向きから_turns回転分 手前
 *   終わり: いつものカメラ(CS_Playerのyaw・pitch・距離)
 *   この間を、ゆっくり動き出してゆっくり止まる(イーズイン・アウト)ように_duration秒で動かす。角度・高さ・距離が一緒に変わるので螺旋になる
 * ・オープニングのムービー(_openingMovie。CS_TimelineMovie。CreateOpeningシーンのOpeningを書き出したもの)があれば、螺旋の前に流す
 *   ムービー → 螺旋 → 操作できる、の順。ムービーの間、プレイヤーのカメラは螺旋の始めの位置で待つ(ムービーのカメラが手前に描くので見えない)
 *   ムービーは飛ばせない(攻撃ボタンの早送りは螺旋だけ)。ただしエディタでPlayした時だけ、左クリックでムービーを飛ばして螺旋へ移れる(確かめる時に待たなくてよいように。ビルドには入らない)。ゲームを始めるまでの扱い(時間を止める・全員を待つ)はムービーの間も同じ
 * ・ソロ(オフライン)で、シーンにCS_OpeningStageがあり、CS_PlayerOpeningが付いている時は、ムービー1本の代わりにCS_PlayerOpeningのオープニングを流す(Issue #703)
 *   映像①→SA→映像②→奇襲→映像③→鎌の遷移 → 螺旋 → 操作できる、の順。SA・奇襲を待つ間・SAで飛ぶ間は、いつものカメラで映す(TryGetPoseがfalseを返す)
 *   CS_OpeningStageの「オープニングを流す」がオフなら、オープニングもムービー1本も流さず、螺旋だけ流す
 *   エディタの左クリックでオープニングを飛ばした時は、螺旋も飛ばしてすぐ操作できるようにする(CS_PlayerOpening.wasSkipped)
 * ・演出中は動けない(CS_Player.canActがfalseになる)。視点の操作も受け付けない(終わりの位置がずれないように)
 * ・ゲームのスタートは演出が終わってから(_pauseGameがオンの時)
 *   ソロ(オフライン): 自分の演出中は、ゲームを始めない(CS_GameStartGate。タイマー・悪人・警察・警備・NPC・ランダムイベントが進まない)
 *     Time.timeScaleは止めない(オープニングでSAを物理で動かすため。Issue #703で時間を止める形から変えた)
 *   マルチ(オンライン): 人のプレイヤー全員の演出が終わるまでゲームを始めない(isMatchHeld)
 *     各プレイヤーの「演出が終わったか」を_hasFinished(本人が書き込む。全員が読める)で同期し、各マシンが自分で判定する(判定のための通信は足さない)
 *     始まるまでの間は
 *       ・サーバー(ホスト)はTime.timeScaleを0にする。悪人・警察・NPCはサーバーで動くので、全員の画面で止まる
 *         (クライアントのTime.timeScaleは変えない。止めるのはサーバーの世界だけでよい)
 *       ・タイマーはサーバー時刻で進むため、CS_TimerControllerがisMatchHeldの間は減らさない
 *       ・演出が先に終わったプレイヤーも、全員がそろうまで動けない(CS_Player.canAct)。視点は動かせる
 *     一度始まったら、後から接続した人の演出では止めない(s_hasMatchStarted)。全員そろわなくても、待ち始めてから_maxHoldTime秒(実時間)で始める
 *     (切断・読み込みの遅れで止まり続けないように)
 *   マルチのサーバーで止めている間も自分のプレイヤーのモーションは動くよう、自分のプレイヤーのAnimatorはTime.timeScaleの影響を受けない設定にし、戻す時に元に戻す
 *   プレイヤーがいなくなったら(ゲームシーンを出たら)、止めていた時間を戻し、次の試合のために状態を消す
 * ・攻撃ボタンで早送りする(_skipSpeed倍の速さで残りを回る。カットで切ると見た目が飛ぶため)
 *   押してすぐ攻撃が出ないよう、早送りは演出の終わりまで続け、終わった後に押し直すと攻撃になる
 * ・時間はTime.timeScaleの影響を受けない時間で数える
 *   1フレームで進める時間は_maxFrameStep秒まで(ソロではゲームシーンを読み込んだ直後にプレイヤーが出るため、
 *   最初のフレームが何秒もかかって(8秒近くかかることがある)、演出が始まった瞬間に終わってしまっていた。マルチは読み込みの完了を待ってから出るので起きにくい)
 */
// ========================================

[RequireComponent(typeof(CS_Player))]
public class CS_PlayerIntroCamera : NetworkBehaviour
{
    [Header("時間")]
    [SerializeField][Min(0.1f)] private float _duration = 3.5f;          // 回り終わるまでの時間(秒)
    [SerializeField][Min(1f)] private float _skipSpeed = 4f;             // 攻撃ボタンで早送りした時の速さ(倍)
    [SerializeField][Min(0.001f)] private float _maxFrameStep = 1f / 30f;   // 1フレームで進める時間の上限(秒。読み込み直後の重いフレームで飛ばないように)

    [Header("オープニング")]
    [SerializeField] private GameObject _openingMovie;                   // 螺旋の前に流すムービー(PF_Opening。CS_TimelineMovie)。空なら流さない

    [Header("ゲームのスタート")]
    [SerializeField] private bool _pauseGame = true;                     // 演出が終わるまでゲームを始めないか
    [SerializeField][Min(0f)] private float _maxHoldTime = 45f;          // マルチで全員の演出が終わるのを待つ最長の時間(秒。実時間。オープニングより長く)

    [Header("螺旋の始め")]
    [SerializeField] private float _turns = 1.25f;                       // 回る回数(いつもの向きの何回転手前から回り始めるか。マイナスで逆回り)
    [SerializeField][Range(-89f, 89f)] private float _startPitch = -20f; // 始めの上下の角度(度。マイナスで下から見上げる)
    [SerializeField][Min(0.5f)] private float _startDistance = 2.2f;     // 始めの注視点からの距離(m)
    [SerializeField][Min(0f)] private float _startPivotHeight = 0.9f;    // 始めの注視点の高さ(足元から。m。いつもの高さへ上がっていく)

    // 演出が終わったか(本人が書き込む。全員が読める。マルチでゲームを始めてよいかの判定に使う)
    private readonly NetworkVariable<bool> _hasFinished =
        new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

    // ゲームのスタートの状態(マシンごと。試合ごとに消す)
    private static int s_instanceCount;                 // 今いるこのクラスの数(0になったら試合が終わったとみなす)
    private static int s_lastUpdateFrame = -1;          // 状態を更新したフレーム(1フレームに1回だけ更新する)
    private static bool s_hasMatchStarted;              // マルチでゲームが始まったか(一度始まったら止めない)
    private static float s_holdStartTime = -1f;         // マルチで待ち始めた時刻(実時間。-1ならまだ待っていない)
    private static bool s_isPausing;                    // ゲームの時間を止めているか
    private static float s_pausedTimeScale = 1f;        // 止める前のTime.timeScale
    private static Animator[] s_animators = new Animator[0];                          // 止めている間も動かす、自分のプレイヤーのAnimator
    private static AnimatorUpdateMode[] s_animatorModes = new AnimatorUpdateMode[0];  // その元の設定

    private CS_Player _player;
    private bool _isPlaying;
    private bool _isSkipping;
    private float _elapsed;     // 演出を始めてからの時間(早送り分も含む。秒)
    private CS_TimelineMovie _opening;   // 流しているオープニング(流していなければnull)
    private CS_PlayerOpening _soloOpening;   // ソロのオープニング(SA・奇襲を操作する。付いていなければ使わない)
    private bool _isInSoloOpening;           // ソロのオープニングを流している間か(この間は螺旋を進めない)

    public bool isPlaying => _isPlaying;    // 演出中か(この間はCS_Player.canActがfalse)
    // マルチで、人のプレイヤー全員の演出が終わるのを待っている間か(全マシン共通。この間は誰も動けず、タイマーも減らない)
    public static bool isMatchHeld => CS_PlayerNetwork.isOnline && !s_hasMatchStarted && s_holdStartTime >= 0f;

    // Domain Reloadオフ対策(再生のたびに消す)
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        s_instanceCount = 0;
        s_lastUpdateFrame = -1;
        ResetMatchState();
        s_isPausing = false;
        s_pausedTimeScale = 1f;
        s_animators = new Animator[0];
        s_animatorModes = new AnimatorUpdateMode[0];
    }

    private void Awake()
    {
        _player = GetComponent<CS_Player>();
        _soloOpening = GetComponent<CS_PlayerOpening>();
        s_instanceCount++;
    }

    public override void OnDestroy()
    {
        // プレイヤーがいなくなったら(ゲームシーンを出たら)、時間を戻して次の試合のために状態を消す
        if (--s_instanceCount <= 0)
        {
            s_instanceCount = 0;
            SetGamePaused(false);
            CS_GameStartGate.SetHeld(false);
            ResetMatchState();
        }
        base.OnDestroy();
    }

    private void OnDisable()
    {
        StopOpening();
        if (_isPlaying) Finish();
    }

    // 演出を始める(CS_Playerが、自分のプレイヤーとして操作を始めた時に呼ぶ)
    public void Play()
    {
        if (!enabled) return;

        _isPlaying = true;
        _isSkipping = false;
        _elapsed = 0f;

        // ソロでオープニングの場所が用意されていれば、SA・奇襲を操作するオープニングを流す(無ければ今までどおりのムービー1本)
        _isInSoloOpening = !CS_PlayerNetwork.isOnline && _soloOpening != null && _soloOpening.TryBegin(FinishSoloOpening);
        if (!_isInSoloOpening && _openingMovie != null && !IsOpeningTurnedOff()) StartOpening();
    }

    // オープニングの場所(CS_OpeningStage)で「オープニングを流す」がオフにされているか(オフならムービー1本も流さない)
    private static bool IsOpeningTurnedOff()
    {
        return CS_OpeningStage.instance != null && !CS_OpeningStage.instance.playOpening;
    }

    // ソロのオープニングが終わったら、螺旋を始めから流す(エディタの左クリックで飛ばした時は、螺旋も飛ばす)
    private void FinishSoloOpening()
    {
        if (_soloOpening != null && _soloOpening.wasSkipped)
        {
            Finish();
            return;
        }

        _isInSoloOpening = false;
        _isSkipping = false;
        _elapsed = 0f;
    }

    // オープニングのムービーを流す(終わったら螺旋を始める)
    private void StartOpening()
    {
        _opening = Instantiate(_openingMovie).GetComponent<CS_TimelineMovie>();
        if (_opening == null)
        {
            Debug.LogWarning("[CS_PlayerIntroCamera] オープニングのプレハブにCS_TimelineMovieがありません", _openingMovie);
            return;
        }
        _opening.Play(StopOpening);
    }

    private void StopOpening()
    {
        if (_opening == null) return;

        Destroy(_opening.gameObject);
        _opening = null;
    }

    private void Update()
    {
        UpdateMatchStart(_pauseGame, _maxHoldTime);

#if UNITY_EDITOR
        // エディタだけ: 左クリックでオープニングを飛ばして螺旋へ移る(同じクリックで螺旋まで早送りしないよう、このフレームは進めない)
        if (_opening != null && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
        {
            StopOpening();
            return;
        }
#endif

        if (!_isPlaying || _opening != null || _isInSoloOpening) return;   // オープニングの間は螺旋を進めない(飛ばせない)

        if (!_isSkipping && _player.attackAction != null && _player.attackAction.WasPressedThisFrame()) _isSkipping = true;

        // 1フレームで進める時間には上限を付ける(シーンを読み込んだ直後は1フレームが何秒もかかり、演出が一瞬で終わってしまうため)
        float deltaTime = Mathf.Min(Time.unscaledDeltaTime, _maxFrameStep);
        _elapsed += deltaTime * (_isSkipping ? _skipSpeed : 1f);
    }

    // 演出中のカメラの位置・向きを求める(演出中でなければfalse)。CS_PlayerがLateUpdateでカメラを置く時に呼ぶ
    // yaw・pitch・distance・pivotHeightは、いつものカメラの値(演出の終わりの位置)
    public bool TryGetPose(float yaw, float pitch, float distance, float pivotHeight, out Vector3 position, out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;
        if (!_isPlaying) return false;

        // ソロのオープニングで、止まって待つ間は待つ間のカメラ(置いてあれば)、SAで飛ぶ間はいつものカメラで映す
        if (_isInSoloOpening && _soloOpening.usesPlayerCamera) return _soloOpening.TryGetWaitCameraPose(out position, out rotation);

        if (_elapsed >= _duration)
        {
            Finish();
            return false;
        }

        float t = EaseInOut(_elapsed / _duration);
        float currentYaw = yaw - _turns * 360f * (1f - t);
        float currentPitch = Mathf.Lerp(_startPitch, pitch, t);
        float currentDistance = Mathf.Lerp(_startDistance, distance, t);
        float currentPivotHeight = Mathf.Lerp(_startPivotHeight, pivotHeight, t);

        rotation = Quaternion.Euler(currentPitch, currentYaw, 0f);
        Vector3 pivot = transform.position + Vector3.up * currentPivotHeight;
        position = pivot - rotation * Vector3.forward * currentDistance;
        return true;
    }

    // 演出を終える。マルチでは終わったことを全員へ知らせる
    private void Finish()
    {
        _isPlaying = false;
        _isInSoloOpening = false;
        if (IsSpawned && IsOwner) _hasFinished.Value = true;
    }

    // ========================================
    // ゲームのスタート(マシンごとに、1フレームに1回)
    // ========================================

    // ゲームを始めてよいかを判定し、始まるまではゲームの時間を止める
    private static void UpdateMatchStart(bool pauseGame, float maxHoldTime)
    {
        if (s_lastUpdateFrame == Time.frameCount) return;
        s_lastUpdateFrame = Time.frameCount;

        if (!CS_PlayerNetwork.isOnline)
        {
            // ソロ: 自分の演出の間だけ、ゲームを始めない(時間は止めない)
            CS_Player local = CS_Player.localPlayer;
            bool isLocalPlaying = local != null && local.TryGetComponent(out CS_PlayerIntroCamera intro) && intro._isPlaying;
            CS_GameStartGate.SetHeld(pauseGame && isLocalPlaying);
            return;
        }

        if (!s_hasMatchStarted && HasHumanPlayer(out bool isAnyPlaying))
        {
            if (s_holdStartTime < 0f) s_holdStartTime = Time.realtimeSinceStartup;

            bool isTimeOver = Time.realtimeSinceStartup - s_holdStartTime >= maxHoldTime;
            if (!pauseGame || !isAnyPlaying || isTimeOver) s_hasMatchStarted = true;
        }

        // マルチ: 止めるのはサーバー(ホスト)の世界だけ
        SetGamePaused(isMatchHeld && NetworkManager.Singleton.IsServer);
    }

    // 人のプレイヤーがいるか。isAnyPlayingには、まだ演出が終わっていない人がいるかを返す
    private static bool HasHumanPlayer(out bool isAnyPlaying)
    {
        bool hasHuman = false;
        isAnyPlaying = false;
        foreach (CS_Player player in CS_Player.activePlayers)
        {
            if (player == null || player.isNpc) continue;
            if (!player.TryGetComponent(out CS_PlayerIntroCamera intro) || !intro.IsSpawned) continue;

            hasHuman = true;
            if (!intro._hasFinished.Value) isAnyPlaying = true;
        }
        return hasHuman;
    }

    private static void ResetMatchState()
    {
        s_hasMatchStarted = false;
        s_holdStartTime = -1f;
    }

    // ゲームの時間を止める・戻す(止めている間も、自分のプレイヤーのモーションは動かし続ける)
    private static void SetGamePaused(bool paused)
    {
        if (paused == s_isPausing) return;

        s_isPausing = paused;
        if (paused)
        {
            s_pausedTimeScale = Time.timeScale;
            Time.timeScale = 0f;

            CS_Player local = CS_Player.localPlayer;
            s_animators = local != null ? local.GetComponentsInChildren<Animator>(true) : new Animator[0];
            s_animatorModes = new AnimatorUpdateMode[s_animators.Length];
            for (int i = 0; i < s_animators.Length; i++)
            {
                s_animatorModes[i] = s_animators[i].updateMode;
                s_animators[i].updateMode = AnimatorUpdateMode.UnscaledTime;
            }
            return;
        }

        Time.timeScale = s_pausedTimeScale;
        for (int i = 0; i < s_animators.Length; i++)
        {
            if (s_animators[i] != null) s_animators[i].updateMode = s_animatorModes[i];
        }
        s_animators = new Animator[0];
        s_animatorModes = new AnimatorUpdateMode[0];
    }

    // ゆっくり動き出して、ゆっくり止まる(始めと終わりの速さが0。加速度も0なので、止まる時にカクッとしない)
    private static float EaseInOut(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * t * (t * (t * 6f - 15f) + 10f);
    }
}
