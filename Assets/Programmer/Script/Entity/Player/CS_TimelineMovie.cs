using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;

/*
 * Timelineのムービー(オープニング・必殺技)を流すクラス
 * ムービーのプレハブ(PF_<Timeline名>)の一番上に付いている。使う側がプレハブを作ってPlay()を呼び、終わったら消す
 *
 * 制作者：　秋野翔太
 */

// ========================================
/*
 * メモ
 * ・ムービーのプレハブは、CreateOpeningシーンのTimelineから「Tools → プレイヤー → タイムラインのムービーを書き出す」で作る
 *   (CSED_TimelineMovieExporter。Timelineで動かしている物を、見た目だけの複製にしてプレハブにする。シーンを直したら書き出し直す)
 * ・映すのはムービーの中のカメラ(Timelineで動かしているCamera)。いつものカメラより手前(_cameraDepth)に描くので、流している間はムービーの絵になる
 * ・ゲームの時間を止めていても流れるよう、Timelineは自分で時間を進める(時間の速さの影響を受けない時間で、1フレームに_maxFrameStep秒まで)
 *   (ゲームシーンを読み込んだ直後は1フレームが何秒もかかることがあり、そのまま進めると始めが飛んでしまうため)
 * ・流している間は、画面のUI(HUD)を隠す。終わったら元に戻す
 *   ただしCS_UIKeepVisibleのDuring Movieが付いたキャンバス(ムービー用の黒い帯など)は隠さない
 * ・Hold(秒)で、その秒数だけ止める(画面演出トラックの止め。CS_CinematicFreezeClip)
 * ・置いたままの物を使い回してもよい(ソロのオープニングは、OpeningStageの子に置いたものを出して流し、終わったら隠す)
 * ・ゲームの時間を止めるかどうかは、使う側が決める(オープニングはCS_PlayerIntroCamera、必殺技はCS_PlayerSpecialMovie)
 * ・見た目の演出だけなので通信はしない(自分の画面だけで流れる)
 */
// ========================================

[RequireComponent(typeof(PlayableDirector))]
public class CS_TimelineMovie : MonoBehaviour
{
    private const float _maxFrameStep = 0.1f;       // 1フレームで進める時間の上限(秒)。小さくすると、処理が重い時に映像がスローになる
    private const float _cameraDepth = 50f;         // ムービーのカメラの描く順番(いつものカメラより手前)

    private PlayableDirector _director;
    private readonly List<Canvas> _hiddenCanvases = new List<Canvas>();
    private Action _onFinished;
    private bool _isPlaying;
    private float _holdTime;     // 止めている残りの秒数

    public bool isPlaying => _isPlaying;
    public double time => _director != null ? _director.time : 0d;   // 今流している所(秒)
    public double duration => _director != null ? _director.duration : 0d;

    private void Awake()
    {
        _director = GetComponent<PlayableDirector>();
        _director.playOnAwake = false;
        _director.extrapolationMode = DirectorWrapMode.None;
        _director.timeUpdateMode = DirectorUpdateMode.Manual;
    }

    // 流す。終わったらonFinishedを呼ぶ(このオブジェクトは使う側が消す)
    public void Play(Action onFinished)
    {
        _onFinished = onFinished;
        _isPlaying = true;
        _holdTime = 0f;

        foreach (Camera movieCamera in GetComponentsInChildren<Camera>(true)) movieCamera.depth = _cameraDepth;
        HideOtherUI();

        _director.time = 0d;
        _director.Play();
        _director.Evaluate();
    }

    private void Update()
    {
        if (!_isPlaying) return;

        if (_holdTime > 0f)
        {
            _holdTime -= Time.unscaledDeltaTime;
            return;
        }

        double next = _director.time + Mathf.Min(Time.unscaledDeltaTime, _maxFrameStep);
        if (next < _director.duration)
        {
            _director.time = next;
            _director.Evaluate();
            return;
        }

        _director.time = _director.duration;
        _director.Evaluate();
        Finish();
    }

    private void OnDestroy()
    {
        RestoreUI();
    }

    // 流している途中で止められた(オブジェクトごと隠された)時も、UIを戻す。次にPlayされたら頭から流す
    private void OnDisable()
    {
        if (!_isPlaying) return;

        _isPlaying = false;
        _holdTime = 0f;
        _onFinished = null;
        _director.Stop();
        RestoreUI();
    }

    // seconds秒だけ止める(実時間。止めている間にまた呼ばれたら、長い方にする)
    public void Hold(float seconds)
    {
        _holdTime = Mathf.Max(_holdTime, seconds);
    }

    private void Finish()
    {
        _isPlaying = false;
        _director.Stop();
        RestoreUI();

        Action onFinished = _onFinished;
        _onFinished = null;
        onFinished?.Invoke();
    }

    // 画面に出ているUI(HUD)を隠す
    private void HideOtherUI()
    {
        _hiddenCanvases.Clear();
        foreach (Canvas canvas in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
        {
            if (!canvas.enabled || !canvas.isRootCanvas || canvas.renderMode == RenderMode.WorldSpace) continue;
            if (canvas.transform.IsChildOf(transform)) continue;
            if (CS_UIKeepVisible.KeepsDuringMovie(canvas)) continue;

            canvas.enabled = false;
            _hiddenCanvases.Add(canvas);
        }
    }

    private void RestoreUI()
    {
        foreach (Canvas canvas in _hiddenCanvases)
        {
            if (canvas != null) canvas.enabled = true;
        }
        _hiddenCanvases.Clear();
    }
}
