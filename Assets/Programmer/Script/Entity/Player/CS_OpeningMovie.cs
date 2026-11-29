using System;
using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;
using UnityEngine.UI;

/*
 * ゲームのスタート時のオープニングムービー(Timeline)を流すクラス
 * オープニングのプレハブ(PF_OpeningMovie)の一番上に付いている。CS_PlayerIntroCameraが作ってPlay()を呼び、終わったら消す
 *
 * 制作者：　秋野翔太
 */

// ========================================
/*
 * メモ
 * ・中身(撮影セット・登場するキャラクター・カメラ・Timeline)はエディタのツールで作る
 *   (Tools/Player/オープニングムービーを作り直す。CSED_OpeningMovieBuilder。手で直した所は作り直すと消えるので、ツールの方を直す)
 * ・撮影セットは街から離れた場所にある、ムービー専用のもの。登場するキャラクターは見た目だけ(ゲームの悪人・警察とは関係ない)
 * ・流れ(絵コンテ)
 *   たむろしている悪人 → 信号機に着地するギロの足元 → ギロが再び上がって移動開始
 *   → 警察の視界・レーザーをくぐり抜けて悪人を連続で奇襲 → カメラを回してギロの顔を見せてゲーム開始
 * ・カメラ: TimelineのCinemachineトラックで、ショットごとのCinemachineCameraへ切り替える
 *   映すのは自分のプレイヤーのカメラ(CinemachineBrain)。Play()の時にトラックへつなぐ
 *   終わるといつものプレイヤーのカメラへカットで戻る(撮影セットは街から遠いので、ブレンドすると街まで飛んで見えるため)
 *   流している間はBrainの既定のブレンドをカットにし、戻り終わってから(_restoreFrameCountフレーム後)元に戻して、onFinishedを呼ぶ
 * ・ゲームの時間を止めている間(CS_PlayerIntroCamera)も流れるよう、Timeline・Brainは時間の速さの影響を受けない設定にする
 * ・流している間は、他の画面のUI(HUD)を隠し、上下に黒い帯を出す。終わったら元に戻す
 * ・飛ばせない(仕様)
 * ・見た目の演出だけなので通信はしない(マルチでは各自の画面で流れる。全員が見終わるまでゲームを始めないのはCS_PlayerIntroCamera)
 */
// ========================================

[RequireComponent(typeof(PlayableDirector))]
public class CS_OpeningMovie : MonoBehaviour
{
    private const int _letterboxSortingOrder = 90;     // 黒い帯のCanvasの順番(他のUIより手前)
    private const float _letterboxHeight = 0.11f;      // 黒い帯の高さ(画面の高さに対する割合)
    private const int _restoreFrameCount = 3;          // 終わってから元に戻すまで待つフレーム数(Brainがカットで切り替え終わるまで)

    private PlayableDirector _director;
    private CinemachineBrain _brain;
    private bool _brainIgnoredTimeScale;
    private CinemachineBlendDefinition _brainDefaultBlend;
    private int _restoreCountdown;     // 0より大きい間は、終わった後で元に戻すのを待っている
    private readonly List<Canvas> _hiddenCanvases = new List<Canvas>();
    private GameObject _letterbox;
    private Action _onFinished;
    private bool _isPlaying;

    public bool isPlaying => _isPlaying;

    private void Awake()
    {
        _director = GetComponent<PlayableDirector>();
        _director.playOnAwake = false;
        _director.extrapolationMode = DirectorWrapMode.None;
    }

    // 流す。brainは映すカメラ(自分のプレイヤーのカメラのCinemachineBrain)。終わったらonFinishedを呼ぶ
    public void Play(CinemachineBrain brain, Action onFinished)
    {
        _brain = brain;
        _onFinished = onFinished;
        _isPlaying = true;

        BindBrain();
        HideOtherUI();
        CreateLetterbox();

        _director.timeUpdateMode = DirectorUpdateMode.UnscaledGameTime;
        _director.stopped += HandleStopped;
        _director.time = 0;
        _director.Play();
    }

    private void OnDestroy()
    {
        if (_director != null) _director.stopped -= HandleStopped;
        Restore();
    }

    private void HandleStopped(PlayableDirector director)
    {
        if (!_isPlaying) return;

        // 撮影セットのカメラを止めて、プレイヤーのカメラへカットで戻す
        foreach (CinemachineCamera cinemachineCamera in GetComponentsInChildren<CinemachineCamera>(true)) cinemachineCamera.enabled = false;
        _restoreCountdown = _restoreFrameCount;
    }

    private void Update()
    {
        if (_restoreCountdown <= 0 || --_restoreCountdown > 0) return;

        _isPlaying = false;
        Restore();
        Action onFinished = _onFinished;
        _onFinished = null;
        onFinished?.Invoke();
    }

    // CinemachineトラックにBrainをつなぎ、止めているゲームの時間でもカメラが動くようにする
    private void BindBrain()
    {
        if (_brain == null) return;

        _brainIgnoredTimeScale = _brain.IgnoreTimeScale;
        _brain.IgnoreTimeScale = true;
        _brainDefaultBlend = _brain.DefaultBlend;
        _brain.DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.Cut, 0f);

        if (_director.playableAsset is not TimelineAsset timeline) return;
        foreach (TrackAsset track in timeline.GetOutputTracks())
        {
            if (track is CinemachineTrack) _director.SetGenericBinding(track, _brain);
        }
    }

    // 画面に出ているUI(HUD)を隠す(終わったら元に戻す)
    private void HideOtherUI()
    {
        _hiddenCanvases.Clear();
        foreach (Canvas canvas in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
        {
            if (!canvas.enabled || !canvas.isRootCanvas || canvas.renderMode == RenderMode.WorldSpace) continue;

            canvas.enabled = false;
            _hiddenCanvases.Add(canvas);
        }
    }

    // 上下の黒い帯(映画のような見た目にする)
    private void CreateLetterbox()
    {
        _letterbox = new GameObject("OpeningLetterbox", typeof(RectTransform), typeof(Canvas));
        Canvas canvas = _letterbox.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = _letterboxSortingOrder;
        CreateBar(_letterbox.transform, 0f, _letterboxHeight);
        CreateBar(_letterbox.transform, 1f - _letterboxHeight, 1f);
    }

    private static void CreateBar(Transform parent, float minY, float maxY)
    {
        GameObject bar = new GameObject("Bar", typeof(RectTransform), typeof(Image));
        bar.transform.SetParent(parent, false);
        RectTransform rect = bar.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0f, minY);
        rect.anchorMax = new Vector2(1f, maxY);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        Image image = bar.GetComponent<Image>();
        image.color = Color.black;
        image.raycastTarget = false;
    }

    // UI・Brainを元に戻す
    private void Restore()
    {
        foreach (Canvas canvas in _hiddenCanvases)
        {
            if (canvas != null) canvas.enabled = true;
        }
        _hiddenCanvases.Clear();

        if (_letterbox != null) Destroy(_letterbox);
        _letterbox = null;

        if (_brain != null)
        {
            _brain.IgnoreTimeScale = _brainIgnoredTimeScale;
            _brain.DefaultBlend = _brainDefaultBlend;
        }
        _brain = null;
    }
}
