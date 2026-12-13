using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
#if UNITY_EDITOR
using UnityEngine.InputSystem;
#endif

/*
 * ソロのオープニングを順に進めるクラス(Issue #703)。SAと奇襲を、実際にボタンを押して行う
 * 映像① → SAの前のカメラ演出 → SA待ち → SA → 映像② → 奇襲待ち → 奇襲 → 映像③ → 鎌で画面を切る の順に進め、終わったらCS_PlayerIntroCameraへ返す(すぐゲームが始まる)
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・CS_PlayerIntroCameraが、ソロ(オフライン)で演出を始める時にTryBeginを呼ぶ。シーンにCS_OpeningStageが無ければ始めない(今までどおりのムービー1本)
 *   マルチでは使わない
 * ・映像(①②③・奇襲)は、CS_OpeningStageの子に置いたCS_TimelineMovie(PF_Opening〜のプレハブ)。流す時だけ出して、終わったら止める
 *   本素材に替える時は、PF_を書き出しで上書きすればよい。長さはTimelineの長さで決まる(ここでは秒数を持たない)。空の映像は飛ばして次へ進む
 *   映像の間は、本物のプレイヤーの見た目を隠す(映像の中にはムービー側のプレイヤーの複製が映るため、重ならないように)
 * ・止まって待つ間(SA待ち・奇襲待ち)は、時間で先へは進まない。ボタンを押すまで待つ
 *   プレイヤーは待つ位置(CS_OpeningStage)へ移す。カメラは待つ間のカメラ(CS_OpeningStageに置いたTransform)、無ければいつものカメラで映す
 *   移動・視点の操作は受け付けない(CS_Player.isPlayingIntro)
 *   SAの前のカメラ演出(CS_OpeningStage.saGuideMovie): プレイヤーを待つ位置に立たせ、出したまま映像のカメラで映す(サーチライトでまっすぐは行けない → SAポイントへ寄る)
 *           終わった時のカメラの位置は、SA待ちのカメラと同じにしておく(置き方はCS_OpeningStage)
 *   SA待ち: CS_PlayerHide.SetOpeningPointで飛ぶ先を決めておくと、ハイドマーカーが強調されて出る。ダッシュボタンで本物のSAで飛ぶ
 *           飛び終わったら(CS_PlayerHide.onFlyEnd)映像②へ
 *   奇襲待ち: 映像②の最後の絵のまま入る(立つ所・カメラは映像②の終わりと同じ。悪人は映像②から出しておく)。CS_PlayerLockOnUI.SetOverrideTargetでロックオンの目印を出す。攻撃ボタンで奇襲のムービーへ
 *             (本物の奇襲は使わない。必ず成功する)
 * ・映像の途中は飛ばせない。ただしエディタでPlayした時だけ、左クリックを2回連続(_skipDoubleClickTime秒以内)で押すとオープニングを全部飛ばせる(確かめる時に待たなくてよいように。ビルドには入らない)
 *   どこで押しても、終わった時と同じ後片付けをして開始地点へ戻す。
 *   SAで飛んでいる最中に押した時は、着いてから飛ばす(飛んでいる途中で移すとSAの処理が崩れるため)
 * ・鎌で画面を切る(CutScreen): 映像③の決めた時間(CS_OpeningStage.cutTime)の画面を絵に写し、後ろを普段のゲームの画面に戻してから、絵を2つに切ってずらす(CS_UIScreenCutModel)
 *   切れた絵が消えたらゲームが始まる。それまでは動けない
 * ・終わったら、プレイヤーを操作を始めた位置(ソロの開始地点)へ戻し、視点の向きも始めの向きに戻す
 * ・ゲームが始まるまでの扱い(CS_GameStartGate)はCS_PlayerIntroCameraが行う
 * ・カメラの動き・アニメーションは映像(Timeline)側で作る。ここでは決めない
 * ・オープニングの間は、本物の悪人・警察・ドローンを隠す(映らないように。ゲームが始まるまで止まっているだけなので)
 *   見た目(Renderer.forceRenderingOff)・頭上のUI(Canvasのオブジェクト)・ライトを消し、終わったら元に戻す
 *   他のスクリプトがenabledを切り替えても戻らないよう、RendererはforceRenderingOff、頭上のUIはオブジェクトごと止める(CS_VillainHpUIが距離でCanvasを切り替えるため)
 * ・オープニングの間は、画面のUI(HUD)を隠す。CS_UIKeepVisibleのDuring Opening Waitが付いたUI(ハイドマーカー・ロックオン)だけ残す
 *   隠すUIには、無効にしたCanvasを付ける(GameObjectは止めない。UIのスクリプトが動いたままでよいように)。終わったら外す
 *   ムービーの間は、CS_TimelineMovieが画面のUIを全部隠す
 * ・映像の間は、普段のプレイヤーカメラに描画をさせない(SetPlayerCameraDrawing。見えないのに街を2回描いて重くなるため)
 * ・映像の間は、上下に黒い帯を出す(CS_UILetterboxModel)。待つ間はしまう。続けて流れる映像の間は出したまま
 */
// ========================================

[RequireComponent(typeof(CS_Player))]
public class CS_PlayerOpening : MonoBehaviour
{
    private const float _maxScreenCutTime = 3f;   // 画面が切れ終わるのを待つ最長の時間(秒。実時間)

    // オープニングの場面
    private enum Step
    {
        None,
        Movie1,         // 映像①
        SAGuide,        // 行く手(サーチライト)とSAポイントを見せるカメラ演出
        WaitSA,         // SAの入力を待つ
        SAFlying,       // SAで飛んでいる
        Movie2,         // 映像②
        WaitAmbush,     // 奇襲の入力を待つ
        AmbushMovie,    // 奇襲(専用のムービー)
        Movie3,         // 映像③
        ScreenCut,      // 鎌の軌跡で画面を切って、普段の画面へつなぐ
    }

    [Header("止まって待つ間のカメラ")]
    [SerializeField][Range(-89f, 89f)] private float _waitPitch = 10f;   // 上下の角度(度。プラスで見下ろす)。左右は狙う先の方を向く
    [SerializeField][Min(0.05f)] private float _skipDoubleClickTime = 0.3f; // エディタで飛ばす時、左クリック2回をこの秒数以内に押す(実時間)

    private CS_Player _player;
    private CS_PlayerHide _hide;
    private CS_PlayerLockOnUI _lockOn;
    private Rigidbody _rigidbody;
    private CS_OpeningStage _stage;
    private Step _step;
    private Action _onFinished;
    private CS_TimelineMovie _movie;        // 流している映像(流していなければnull)
    private Action _onMovieFinished;        // 流している映像が終わった時に進む先
    private bool _isHeldInPlace;            // 奇襲待ちの間、物理を止めてその場に固定しているか
    private bool _wasKinematic;             // 固定する前のisKinematic(戻す時に使う)
    private float _startYaw;                // 始めた時の視点の向き(終わったら戻す)
    private float _startPitch;
    private readonly List<Renderer> _hiddenRenderers = new List<Renderer>();
    private readonly List<Renderer> _hiddenWorldRenderers = new List<Renderer>();   // 隠した本物の悪人・警察・ドローンの見た目
    private readonly List<Behaviour> _hiddenWorldBehaviours = new List<Behaviour>(); // 隠した本物の悪人・警察・ドローンのライト
    private readonly List<GameObject> _hiddenWorldObjects = new List<GameObject>();  // 隠した本物の悪人・警察・ドローンの頭上のUI(Canvasのオブジェクト)
    private readonly List<Canvas> _addedHudCanvases = new List<Canvas>();       // HUDを隠すために付けたCanvas(終わったら外す)
    private readonly List<Canvas> _disabledHudCanvases = new List<Canvas>();    // HUDを隠すために無効にした、元からあるCanvas(終わったら戻す)
    private bool _isHudHidden;
    private CS_UILetterboxModel _letterbox;
    private CS_UIScreenCutModel _screenCut;
    private Coroutine _screenCutRoutine;    // 画面を切る流れ(動いていなければnull)
    private Texture2D _screenCutPicture;    // 切る直前の画面の絵(使い終わったら消す)
    private bool _isSkipRequested;          // SAで飛んでいる間に飛ばすよう押されたか(着いたら飛ばす)
    private float _lastSkipClickTime = -1f; // 飛ばす用の左クリックを最後に押した時刻(実時間。-1はまだ押していない)

    public bool isPlaying => _step != Step.None;
    // いつものカメラで映す場面か(止まって待つ間・SAで飛んでいる間・画面が切れている間。映像の間は映像のカメラが映す)
    public bool usesPlayerCamera => _step == Step.WaitSA || _step == Step.SAFlying || _step == Step.WaitAmbush || _step == Step.ScreenCut;

    private void Awake()
    {
        _player = GetComponent<CS_Player>();
        _hide = GetComponent<CS_PlayerHide>();
        _lockOn = GetComponent<CS_PlayerLockOnUI>();
        _rigidbody = GetComponent<Rigidbody>();
        _letterbox = new CS_UILetterboxModel();
        _screenCut = new CS_UIScreenCutModel();
    }

    private void OnDestroy()
    {
        _letterbox?.Dispose();
        _letterbox = null;
        StopScreenCut();
        _screenCut?.Dispose();
        _screenCut = null;
    }

    private void OnEnable()
    {
        if (_hide == null) return;
        _hide.onFlyBegin += HandleFlyBegin;
        _hide.onFlyEnd += HandleFlyEnd;
    }

    private void OnDisable()
    {
        if (_hide != null)
        {
            _hide.onFlyBegin -= HandleFlyBegin;
            _hide.onFlyEnd -= HandleFlyEnd;
        }
        Abort();
    }

    // オープニングを始める(始めたらtrue)。終わったらonFinishedを呼ぶ。CS_PlayerIntroCameraが呼ぶ
    public bool TryBegin(Action onFinished)
    {
        if (!enabled || isPlaying) return false;

        _stage = CS_OpeningStage.instance;
        if (_stage == null || !_stage.playOpening) return false;
        if (!_stage.isReady || _hide == null || _lockOn == null)
        {
            Debug.LogWarning("[CS_PlayerOpening] オープニングに要る物がそろっていないため、流しません(CS_OpeningStageの参照・CS_PlayerHide・CS_PlayerLockOnUI)", _stage);
            return false;
        }

        _onFinished = onFinished;
        _isSkipRequested = false;
        _startYaw = _player.viewYaw;
        _startPitch = _player.viewPitch;
        _stage.Begin();
        SetWorldCharactersVisible(false);
        SetHudVisible(false);
        _letterbox.Bind();
        _screenCut.Bind();
        GoTo(Step.Movie1);
        return true;
    }

    private void Update()
    {
        if (!isPlaying) return;

#if UNITY_EDITOR
        // エディタだけ: 左クリックを2回連続で押すとオープニングを全部飛ばす
        if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
        {
            float now = Time.unscaledTime;
            if (_lastSkipClickTime >= 0f && now - _lastSkipClickTime <= _skipDoubleClickTime)
            {
                _lastSkipClickTime = -1f;
                SkipAll();
                return;
            }
            _lastSkipClickTime = now;
        }
#endif

        switch (_step)
        {
            case Step.WaitSA:     UpdateWaitSA();     break;
            case Step.WaitAmbush: UpdateWaitAmbush(); break;
        }
    }

    // ========================================
    // 場面の切り替え
    // ========================================

    private void GoTo(Step step)
    {
        _step = step;
        switch (step)
        {
            case Step.Movie1:      PlayMovie(_stage.movie1, () => GoTo(Step.SAGuide));         break;
            case Step.SAGuide:     BeginSAGuide();                                             break;
            case Step.WaitSA:      BeginWaitSA();                                              break;
            case Step.Movie2:      BeginMovie2();                                              break;
            case Step.WaitAmbush:  BeginWaitAmbush();                                          break;
            case Step.AmbushMovie: PlayMovie(_stage.ambushMovie, () => GoTo(Step.Movie3));     break;
            case Step.Movie3:      BeginMovie3();                                              break;
        }
    }

    // 残りを全部飛ばす(エディタの左クリック)。SAで飛んでいる間は、着いてから飛ばす
    private void SkipAll()
    {
        if (_step == Step.SAFlying)
        {
            _isSkipRequested = true;
            return;
        }
        SkipNow();
    }

    // 今の場面の物を片付けて、終える
    private void SkipNow()
    {
        _isSkipRequested = false;
        StopMovie();
        if (_hide != null) _hide.SetOpeningPoint(null);
        if (_lockOn != null) _lockOn.SetOverrideTarget(null);
        Finish();
    }

    // 終える(プレイヤーをソロの開始地点へ戻して、CS_PlayerIntroCameraへ返す)
    private void Finish()
    {
        if (_step != Step.ScreenCut) ReturnToGame();   // 画面を切った時は、切る時にもう戻してある
        _step = Step.None;
        StopScreenCut();
        _letterbox.SetShown(false);

        Action onFinished = _onFinished;
        _onFinished = null;
        onFinished?.Invoke();
    }

    // プレイヤー・街・UIを普段のゲームの状態に戻す(プレイヤーはソロの開始地点へ)
    private void ReturnToGame()
    {
        SetHeldInPlace(false);
        SetPlayerVisible(true);
        _player.ReturnToSpawn();
        _player.SetViewAngles(_startYaw, _startPitch);
        _stage.End();
        SetWorldCharactersVisible(true);
        SetHudVisible(true);
    }

    // 途中でやめる(プレイヤーが無効になった時など)。戻せる物だけ戻す
    private void Abort()
    {
        if (!isPlaying) return;

        _step = Step.None;
        _onFinished = null;
        StopScreenCut();
        StopMovie();
        SetHeldInPlace(false);
        SetPlayerVisible(true);
        if (_hide != null) _hide.SetOpeningPoint(null);
        if (_lockOn != null) _lockOn.SetOverrideTarget(null);
        if (_stage != null) _stage.End();
        SetWorldCharactersVisible(true);
        SetHudVisible(true);
        if (_letterbox != null)
        {
            _letterbox.SetShown(false);
            _letterbox.Unbind();
        }
    }

    // 止まって待つ間のカメラの位置・向き(待つ間のカメラが置いてあればtrue)。CS_PlayerIntroCameraが使う
    public bool TryGetWaitCameraPose(out Vector3 position, out Quaternion rotation)
    {
        Transform waitCamera = null;
        if (_step == Step.WaitSA) waitCamera = _stage.saWaitCamera;
        else if (_step == Step.WaitAmbush) waitCamera = _stage.ambushWaitCamera;

        position = waitCamera != null ? waitCamera.position : Vector3.zero;
        rotation = waitCamera != null ? waitCamera.rotation : Quaternion.identity;
        return waitCamera != null;
    }

    // ========================================
    // SA
    // ========================================

    // SAを待つ前に、行く手(サーチライト)とSAポイントを見せるカメラ演出を流す。プレイヤーは待つ位置に立たせて映す
    private void BeginSAGuide()
    {
        PlaceAndLookAt(_stage.saWaitPoint, _stage.saPoint.standPosition);
        PlayMovie(_stage.saGuideMovie, () => GoTo(Step.WaitSA), false);
    }

    // SAの入力を待ち始める(待つ位置へ移し、飛ぶ先を決めてハイドマーカーを出す。ハイドマーカーは強調される)
    private void BeginWaitSA()
    {
        SetPlayerVisible(true);
        _letterbox.SetShown(false);
        PlaceAndLookAt(_stage.saWaitPoint, _stage.saPoint.standPosition);
        _hide.SetOpeningPoint(_stage.saPoint);
    }

    // ダッシュボタンで、決めたSAポイントへ本物のSAで飛ぶ(飛び始めたらHandleFlyBeginでSAFlyingへ)
    private void UpdateWaitSA()
    {
        if (_player.dashAction == null || !_player.dashAction.WasPressedThisFrame()) return;

        _hide.TryBeginHide();
    }

    // 決めたSAポイントへ飛び始めたら、飛び終わるのを待つ
    private void HandleFlyBegin(CS_SAPoint point)
    {
        if (_step != Step.WaitSA || point != _stage.saPoint) return;

        _step = Step.SAFlying;
    }

    // 飛び終わったら映像②へ
    private void HandleFlyEnd(CS_SAPoint point)
    {
        if (_step != Step.SAFlying) return;

        _hide.SetOpeningPoint(null);
        if (_isSkipRequested)
        {
            SkipNow();
            return;
        }
        GoTo(Step.Movie2);
    }

    // ========================================
    // 奇襲
    // ========================================

    // 映像②を流す。最後の絵のまま奇襲待ちにつなぐので、オープニング用の悪人はここから出しておく(映像②にも映る)
    private void BeginMovie2()
    {
        _stage.SetVillainVisible(true);
        PlayMovie(_stage.movie2, () => GoTo(Step.WaitAmbush));
    }

    // 奇襲の入力を待ち始める(待つ位置へ移し、オープニング用の悪人にロックオンする)
    // 体の向きは待つ位置の向きのまま(悪人の方へ向け直すと、映像②の最後の絵とずれるため)
    private void BeginWaitAmbush()
    {
        SetPlayerVisible(true);
        _letterbox.SetShown(false);
        _stage.SetVillainVisible(true);
        Place(_stage.ambushWaitPoint.position, _stage.ambushWaitPoint.rotation);
        SetHeldInPlace(true);
        _lockOn.SetOverrideTarget(_stage.villainMarker);
    }

    // 攻撃ボタンで、奇襲のムービーへ
    private void UpdateWaitAmbush()
    {
        if (_player.attackAction == null || !_player.attackAction.WasPressedThisFrame()) return;

        _lockOn.SetOverrideTarget(null);
        SetHeldInPlace(false);
        _stage.SetVillainVisible(false);
        GoTo(Step.AmbushMovie);
    }

    // 物理を止めてその場に固定する・戻す
    // 映像②のキャラと同じ場所は、壁に近く床より少し低いので、固定しないと壁に押されたり床を抜けたりする
    private void SetHeldInPlace(bool held)
    {
        if (held == _isHeldInPlace || _rigidbody == null) return;

        _isHeldInPlace = held;
        _player.SetCarried(held);
        if (held)
        {
            _wasKinematic = _rigidbody.isKinematic;
            _rigidbody.isKinematic = true;
            return;
        }
        _rigidbody.isKinematic = _wasKinematic;
        if (!_rigidbody.isKinematic) _rigidbody.linearVelocity = Vector3.zero;
    }

    // プレイヤーを待つ位置へ移し、体と視点をtargetの方へ向ける
    private void PlaceAndLookAt(Transform waitPoint, Vector3 target)
    {
        Vector3 toTarget = target - waitPoint.position;
        toTarget.y = 0f;
        Quaternion rotation = toTarget.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(toTarget) : waitPoint.rotation;

        Place(waitPoint.position, rotation);
    }

    // プレイヤーを移し、体と視点をrotationの向きにする
    private void Place(Vector3 position, Quaternion rotation)
    {
        _player.TeleportTo(position, rotation);
        _player.SetViewAngles(rotation.eulerAngles.y, _waitPitch);
    }

    // ========================================
    // 映像③と、鎌で画面を切るつなぎ
    // ========================================

    // 映像③を流し、決めた時間の絵で画面を切る(切る時間が映像③より後なら、切らずに終える)
    private void BeginMovie3()
    {
        PlayMovie(_stage.movie3, Finish);
        if (_step == Step.Movie3 && _movie != null) _screenCutRoutine = StartCoroutine(CutScreen());
    }

    // 切る時間になったら、今の画面を絵に写し、後ろを普段のゲームの画面にしてから、絵を2つに切る。切れた絵が消えたら終える
    private IEnumerator CutScreen()
    {
        WaitForEndOfFrame endOfFrame = new WaitForEndOfFrame();
        do
        {
            yield return endOfFrame;   // 画面を写せるのは、描き終わった後だけ
            if (_step != Step.Movie3 || _movie == null) yield break;
        }
        while (_movie.time < _stage.cutTime);

        _screenCutPicture = CaptureScreen();
        _step = Step.ScreenCut;
        StopMovie();
        ReturnToGame();
        _letterbox.Unbind();   // 黒い帯は絵に写っているので、後ろの本物はすぐ消す
        _screenCut.Play(_screenCutPicture, _stage.cutLineStart, _stage.cutLineEnd);

        // 表示が無い時などに止まったままにならないよう、待つ時間に上限を付ける
        float limit = Time.unscaledTime + _maxScreenCutTime;
        while (_screenCut.isPlaying.CurrentValue && Time.unscaledTime < limit) yield return null;

        _screenCutRoutine = null;
        Finish();
    }

    // 今の画面を絵に写す(描き終わった後に呼ぶ)
    private static Texture2D CaptureScreen()
    {
        // 写した絵はそのままUIに貼ると白っぽくなる(色がリニア扱いのため)ので、同じ中身をsRGBの絵に入れ直す
        Texture2D captured = ScreenCapture.CaptureScreenshotAsTexture();
        Texture2D picture = new Texture2D(captured.width, captured.height, captured.format, false, false);
        picture.LoadRawTextureData(captured.GetRawTextureData<byte>());
        picture.Apply(false, true);
        Destroy(captured);
        return picture;
    }

    // 画面を切る流れを止めて、絵を消す
    private void StopScreenCut()
    {
        if (_screenCutRoutine != null) StopCoroutine(_screenCutRoutine);
        _screenCutRoutine = null;
        _screenCut?.Stop();
        if (_screenCutPicture != null) Destroy(_screenCutPicture);
        _screenCutPicture = null;
    }

    // ========================================
    // 映像
    // ========================================

    // 映像(CS_OpeningStageの子)を出して流し、終わったらnextへ進む(空なら、すぐ進む)
    // hidePlayerがfalseなら、本物のプレイヤーを出したまま映す(映像の中にプレイヤーの複製を置かない演出用)
    private void PlayMovie(CS_TimelineMovie movie, Action next, bool hidePlayer = true)
    {
        SetPlayerVisible(!hidePlayer);
        _letterbox.SetShown(true);
        if (movie == null)
        {
            next();
            return;
        }

        _movie = movie;
        _onMovieFinished = next;
        _movie.gameObject.SetActive(true);
        SetPlayerCameraDrawing(false);
        _movie.Play(FinishMovie);
    }

    // 映像を終えて次へ進む
    private void FinishMovie()
    {
        Action next = _onMovieFinished;
        StopMovie();
        next?.Invoke();
    }

    // 流している映像を止めて、隠す
    private void StopMovie()
    {
        _onMovieFinished = null;
        if (_movie == null) return;

        _movie.gameObject.SetActive(false);
        _movie = null;
        SetPlayerCameraDrawing(true);
    }

    // 普段のカメラに街を描かせるか(映像の間は映像のカメラに隠れて見えないので、描かせずに軽くする)
    private void SetPlayerCameraDrawing(bool isDrawing)
    {
        // Camera.enabledを切るとCamera.mainがnullになり、他のスクリプトが困るので、描画だけを飛ばす
        if (_player.playerCamera != null && _player.playerCamera.TryGetComponent(out HDAdditionalCameraData cameraData))
            cameraData.fullscreenPassthrough = !isDrawing;
    }

    // 本物の悪人・警察・ドローン・防犯ライト(街を照らすロボット)を出す・隠す(隠す時に出ていた物だけを、出す時に戻す)
    private void SetWorldCharactersVisible(bool visible)
    {
        if (!visible)
        {
            if (_hiddenWorldRenderers.Count > 0 || _hiddenWorldBehaviours.Count > 0 || _hiddenWorldObjects.Count > 0) return;   // もう隠している

            foreach (CS_VillainCombat target in FindObjectsByType<CS_VillainCombat>(FindObjectsSortMode.None)) HideCharacter(target.gameObject);
            foreach (CS_PoliceBrain target in FindObjectsByType<CS_PoliceBrain>(FindObjectsSortMode.None)) HideCharacter(target.gameObject);
            foreach (CS_SecurityDrone target in FindObjectsByType<CS_SecurityDrone>(FindObjectsSortMode.None)) HideCharacter(target.gameObject);
            foreach (CS_SecurityLight target in FindObjectsByType<CS_SecurityLight>(FindObjectsSortMode.None)) HideCharacter(target.gameObject);
            return;
        }

        foreach (Renderer target in _hiddenWorldRenderers)
        {
            if (target != null) target.forceRenderingOff = false;
        }
        foreach (Behaviour target in _hiddenWorldBehaviours)
        {
            if (target != null) target.enabled = true;
        }
        foreach (GameObject target in _hiddenWorldObjects)
        {
            if (target != null) target.SetActive(true);
        }
        _hiddenWorldRenderers.Clear();
        _hiddenWorldBehaviours.Clear();
        _hiddenWorldObjects.Clear();
    }

    // 1体の見た目・頭上のUI・ライトを消す
    private void HideCharacter(GameObject character)
    {
        foreach (Renderer target in character.GetComponentsInChildren<Renderer>())
        {
            if (target.forceRenderingOff) continue;

            target.forceRenderingOff = true;
            _hiddenWorldRenderers.Add(target);
        }
        // 頭上のUIは、悪人のスクリプトが距離でCanvasのenabledを切り替えるので、オブジェクトごと止める
        foreach (Canvas target in character.GetComponentsInChildren<Canvas>())
        {
            if (target.gameObject == character || !target.gameObject.activeSelf) continue;

            target.gameObject.SetActive(false);
            _hiddenWorldObjects.Add(target.gameObject);
        }
        foreach (Light target in character.GetComponentsInChildren<Light>()) HideBehaviour(target);
    }

    private void HideBehaviour(Behaviour target)
    {
        if (!target.enabled) return;

        target.enabled = false;
        _hiddenWorldBehaviours.Add(target);
    }

    // 画面のUI(HUD)を出す・隠す。隠す時は、待ちの間も出すUI(CS_UIKeepVisible)以外を隠す
    private void SetHudVisible(bool visible)
    {
        if (!visible)
        {
            if (_isHudHidden) return;

            _isHudHidden = true;
            foreach (Canvas canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!canvas.isRootCanvas || canvas.renderMode == RenderMode.WorldSpace) continue;
                if (CS_UIKeepVisible.KeepsDuringMovie(canvas) || CS_UIKeepVisible.KeepsDuringOpeningWait(canvas)) continue;

                foreach (Transform child in canvas.transform) HideHudTree(child);
            }
            return;
        }

        if (!_isHudHidden) return;

        _isHudHidden = false;
        foreach (Canvas canvas in _addedHudCanvases)
        {
            if (canvas != null) Destroy(canvas);
        }
        foreach (Canvas canvas in _disabledHudCanvases)
        {
            if (canvas != null) canvas.enabled = true;
        }
        _addedHudCanvases.Clear();
        _disabledHudCanvases.Clear();
    }

    // targetより下のUIを隠す。待ちの間も出すUIが中にあれば、それ以外の子だけを隠す
    private void HideHudTree(Transform target)
    {
        if (CS_UIKeepVisible.KeepsDuringOpeningWait(target)) return;

        // 待ちの間も出すUIが中にある時・Canvasを付けられない物(RectTransformでない物)は、子を1つずつ見る
        if (!(target is RectTransform) || CS_UIKeepVisible.ContainsOpeningWaitKeep(target))
        {
            foreach (Transform child in target) HideHudTree(child);
            return;
        }

        Canvas canvas = target.GetComponent<Canvas>();
        if (canvas != null)
        {
            if (!canvas.enabled) return;

            canvas.enabled = false;
            _disabledHudCanvases.Add(canvas);
            return;
        }

        canvas = target.gameObject.AddComponent<Canvas>();
        canvas.enabled = false;
        _addedHudCanvases.Add(canvas);
    }

    // 本物のプレイヤーの見た目を出す・隠す(隠す時に出ていた物だけを、出す時に戻す)
    private void SetPlayerVisible(bool visible)
    {
        if (!visible)
        {
            if (_hiddenRenderers.Count > 0) return;   // もう隠している

            foreach (Renderer target in GetComponentsInChildren<Renderer>())
            {
                if (!target.enabled) continue;

                target.enabled = false;
                _hiddenRenderers.Add(target);
            }
            return;
        }

        foreach (Renderer target in _hiddenRenderers)
        {
            if (target != null) target.enabled = true;
        }
        _hiddenRenderers.Clear();
    }
}
