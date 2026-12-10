using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/*
 * 画面演出トラック(CS_CinematicEffectTrack)の効果を、ムービーのカメラに実際にかけるクラス
 * トラックが流れる時に、割り当て先のカメラへ自動で付く(手で付けなくてよい)
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・揺れ・寄りは、Timelineがカメラを動かした後(LateUpdate)に、その位置・向き・画角へ上乗せする
 *   前のフレームに上乗せした値のままなら(Timelineが動かしていないカメラなら)、上乗せ前の値に戻してからかけ直す(ずれがたまらないように)
 * ・画面効果は、Profileごとに全体にかかるVolumeを子に作り、重みで出し入れする(使い終わったら重み0)
 *   Volumeはムービーのカメラの子なので、ムービーを消すと一緒に消える
 * ・Timelineの画面でプレビューした時も効く。その時に作った物(これ自身・Volume)はシーンに保存しない(HideFlags.DontSave)。プレビューをやめると効果を外す
 * ・ノイズ(CS_CinematicGlitchClip)は、CSV_GlitchNoiseだけを入れたProfileをその場で作り、強さと広げる幅を入れる
 *   追う相手のモデルはCSV_GlitchNoise.SetTargetで渡す(形は描く時のモデルの姿で決まるので、動いてもずれない)
 * ・監視カメラの文字(CS_CinematicHudClip)は、UIのModel(CS_UICameraHudModel)を作ってBindし、文字と出し入れを渡す
 *   ゲームで流した時だけ作る(プレビューでは作らない。UIはゲーム中しか動かないため)。ムービーが終わったら破棄する
 * ・黒背景の上の文字とロゴ(CS_CinematicTitleClip)も同じく、UIのModel(CS_UIMovieTitleModel)を作ってBindし、中身と出し入れを渡す
 *   Timelineのプレビュー中は、MovieTitleCanvasの保存しない複製に直接中身を渡して見せる(UIはゲーム中しか動かないため)
 * ・Timelineのプレビュー中は、ムービー以外の画面に重なるUI(ゲームのUI)のCanvasを一時的にオフにする。プレビューをやめる・Play・保存・コンパイルの前に戻す
 */
// ========================================

[ExecuteAlways]
[DisallowMultipleComponent]
[RequireComponent(typeof(Camera))]
public class CS_CinematicCameraEffect : MonoBehaviour
{
    private const float _volumePriority = 100f;     // ほかのVolumeより優先する

    private Camera _camera;
    private readonly Dictionary<VolumeProfile, Volume> _volumes = new Dictionary<VolumeProfile, Volume>();

    // ノイズ用にその場で作るProfile
    private VolumeProfile _glitchProfile;
    private CSV_GlitchNoise _glitch;
    private Transform _glitchTarget;

    // 監視カメラの文字のModel(文字を出す間だけ作る)
    private CS_UICameraHudModel _hudModel;

    // 黒背景の上の文字とロゴのModel(出す間だけ作る)
    private CS_UIMovieTitleModel _titleModel;

    // 揺れ・寄り(Timelineから毎回もらう)
    private float _shakePosition;
    private float _shakeRotation;
    private float _shakeFrequency;
    private float _zoom = 1f;
    private float _noiseSeed;

    // 上乗せ前の値と、上乗せした値(上乗せした値のままなら、上乗せ前の値に戻してからかけ直す)
    private bool _isApplied;
    private Vector3 _basePosition;
    private Quaternion _baseRotation;
    private float _baseFieldOfView;
    private Vector3 _appliedPosition;
    private Quaternion _appliedRotation;
    private float _appliedFieldOfView;

    private bool hasCameraEffect => _shakePosition > 0f || _shakeRotation > 0f || !Mathf.Approximately(_zoom, 1f);

    // カメラに付いている物を返す。無ければ付ける
    public static CS_CinematicCameraEffect GetOrAdd(Camera targetCamera)
    {
        CS_CinematicCameraEffect effect = targetCamera.GetComponent<CS_CinematicCameraEffect>();
        if (effect != null) return effect;

        effect = targetCamera.gameObject.AddComponent<CS_CinematicCameraEffect>();
        if (!Application.isPlaying) effect.hideFlags = HideFlags.DontSave;
        return effect;
    }

    private void Awake()
    {
        _camera = GetComponent<Camera>();
        _noiseSeed = Random.Range(0f, 100f);
    }

    private void OnDisable()
    {
        Restore();
        DisposeHud();
        SetGlitchTarget(null);
    }

    private void OnDestroy()
    {
        foreach (Volume volume in _volumes.Values)
        {
            if (volume != null) DestroyObject(volume.gameObject);
        }
        _volumes.Clear();
        if (_glitch != null) DestroyObject(_glitch);
        if (_glitchProfile != null) DestroyObject(_glitchProfile);
        DisposeHud();
    }

    // 今の時間にかける効果を受け取る(Timelineが評価するたびに呼ばれる)
    public void SetState(CS_CinematicEffectState state)
    {
        _shakePosition = state.shakePosition;
        _shakeRotation = state.shakeRotation;
        _shakeFrequency = state.shakeFrequency;
        _zoom = state.zoom;

        foreach (KeyValuePair<VolumeProfile, Volume> pair in _volumes)
        {
            if (pair.Value != null && !state.volumeWeights.ContainsKey(pair.Key)) pair.Value.weight = 0f;
        }
        foreach (KeyValuePair<VolumeProfile, float> pair in state.volumeWeights)
        {
            GetVolume(pair.Key).weight = pair.Value;
        }
        ApplyGlitch(state);
        ApplyHud(state);
        ApplyTitle(state);
        if (!Application.isPlaying) HideOtherUIForPreview();

        // プレビューではLateUpdateが毎フレーム呼ばれないことがあるので、ここでもかける
        if (!Application.isPlaying) Apply();
    }

    // 効果を全部外す(ムービーが終わった・プレビューをやめた時)
    public void ClearState()
    {
        _shakePosition = 0f;
        _shakeRotation = 0f;
        _zoom = 1f;
        foreach (Volume volume in _volumes.Values)
        {
            if (volume != null) volume.weight = 0f;
        }
        Restore();
        DisposeHud();
        SetGlitchTarget(null);
    }

    // ノイズ: 追う相手と強さ・広げる幅を受け取る(強さ0ならVolumeの重みを0にして、追う相手を外す)
    private void ApplyGlitch(CS_CinematicEffectState state)
    {
        if (state.glitchStrength <= 0f || state.glitchTarget == null)
        {
            if (_glitchProfile != null) GetVolume(_glitchProfile).weight = 0f;
            SetGlitchTarget(null);
            return;
        }

        if (_glitchProfile == null)
        {
            _glitchProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            _glitchProfile.name = "CinematicGlitch";
            _glitchProfile.hideFlags = HideFlags.DontSave;
            _glitch = _glitchProfile.Add<CSV_GlitchNoise>();
            _glitch.hideFlags = HideFlags.DontSave;
            _glitch.intensity.overrideState = true;
            _glitch.expand.overrideState = true;
        }

        _glitch.intensity.value = state.glitchStrength;
        _glitch.expand.value = state.glitchExpand;
        GetVolume(_glitchProfile).weight = 1f;
        SetGlitchTarget(state.glitchTarget);
    }

    // 追う相手が変わった時だけ、モデルを探し直して渡す
    private void SetGlitchTarget(Transform target)
    {
        if (_glitchTarget == target) return;

        _glitchTarget = target;
        CSV_GlitchNoise.SetTarget(target);
    }

    // 監視カメラの文字: 出す間はModelを作って文字を渡す(ゲーム中だけ)
    private void ApplyHud(CS_CinematicEffectState state)
    {
        if (!Application.isPlaying) return;

        if (!state.hasHud)
        {
            if (_hudModel != null) _hudModel.SetShown(false);
            return;
        }

        if (_hudModel == null)
        {
            _hudModel = new CS_UICameraHudModel();
            _hudModel.Bind();
        }
        _hudModel.SetTexts(state.hudCameraName, state.hudDateText);
        _hudModel.SetShown(true);
    }

    // 監視カメラの文字と、黒背景の上の文字とロゴのModelを破棄する
    private void DisposeHud()
    {
        if (_hudModel != null)
        {
            _hudModel.Dispose();
            _hudModel = null;
        }
        if (_titleModel != null)
        {
            _titleModel.Dispose();
            _titleModel = null;
        }
        DisposeTitlePreview();
        RestoreOtherUI();
    }

    // ---- Timelineのプレビュー中は、ムービー以外の画面に重なるUI(ゲーム中のUI)を隠す ----
    // MainSceneに置いたゲームのUIは、Playしていなくても Gameビューに重なって、プレビューの邪魔になるため
    // Canvasを一時的にオフにして、プレビューをやめた時(ClearState)・Play・コンパイル・保存の前に元へ戻す(シーンに残さない)
    private readonly List<Canvas> _hiddenCanvases = new List<Canvas>();

    private void HideOtherUIForPreview()
    {
        if (_hiddenCanvases.Count > 0) return;

        UnityEngine.Playables.PlayableDirector director = GetComponentInParent<UnityEngine.Playables.PlayableDirector>(true);
        Transform movieRoot = director != null ? director.transform : transform;
        foreach (Canvas canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (!canvas.enabled || !canvas.isRootCanvas || canvas.renderMode == RenderMode.WorldSpace) continue;
            if (canvas.transform.IsChildOf(movieRoot)) continue;                              // ムービーの中のUIは残す
            if (_previewTitle != null && canvas.transform.IsChildOf(_previewTitle.transform)) continue;
            if (canvas.gameObject.scene.IsValid() == false) continue;                         // プレハブのファイルなどは触らない

            canvas.enabled = false;
            _hiddenCanvases.Add(canvas);
        }

#if UNITY_EDITOR
        if (_hiddenCanvases.Count > 0)
        {
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaving += OnSceneSavingRestoreUI;
            UnityEditor.EditorApplication.playModeStateChanged += OnPlayModeRestoreUI;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += RestoreOtherUI;
        }
#endif
    }

    private void RestoreOtherUI()
    {
#if UNITY_EDITOR
        UnityEditor.SceneManagement.EditorSceneManager.sceneSaving -= OnSceneSavingRestoreUI;
        UnityEditor.EditorApplication.playModeStateChanged -= OnPlayModeRestoreUI;
        UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= RestoreOtherUI;
#endif
        foreach (Canvas canvas in _hiddenCanvases)
        {
            if (canvas != null) canvas.enabled = true;
        }
        _hiddenCanvases.Clear();
    }

#if UNITY_EDITOR
    private void OnSceneSavingRestoreUI(UnityEngine.SceneManagement.Scene scene, string path) => RestoreOtherUI();

    private void OnPlayModeRestoreUI(UnityEditor.PlayModeStateChange state)
    {
        if (state == UnityEditor.PlayModeStateChange.ExitingEditMode) RestoreOtherUI();
    }
#endif

    // ---- Timelineのプレビュー中の、黒背景の上の文字とロゴ ----
    // UI(Presenter)はゲーム中しか動かないので、プレビュー中は、ムービーの中のMovieTitleCanvasの複製を
    // 保存しない一時的な物として作り、Viewに直接中身を渡して見せる(元のCanvasには触らないので、シーン・プレハブは変わらない)
    // プレビューをやめた・タイトルの無い時間に来た・Playを押した時は、複製を消す
    private CS_UIMovieTitleView _previewTitle;

    private void ApplyTitlePreview(CS_CinematicEffectState state)
    {
        if (!state.hasTitle)
        {
            DisposeTitlePreview();
            return;
        }

        if (_previewTitle == null)
        {
            UnityEngine.Playables.PlayableDirector director = GetComponentInParent<UnityEngine.Playables.PlayableDirector>(true);
            CS_UIMovieTitleView source = director != null ? director.GetComponentInChildren<CS_UIMovieTitleView>(true) : null;
            if (source == null) return;

            GameObject copy = Instantiate(source.gameObject);
            copy.name = "MovieTitleCanvas(プレビュー)";
            foreach (Transform child in copy.GetComponentsInChildren<Transform>(true)) child.gameObject.hideFlags = HideFlags.HideAndDontSave;
            copy.SetActive(true);
            _previewTitle = copy.GetComponent<CS_UIMovieTitleView>();
        }

        _previewTitle.SetHeadText(state.titleHeadText);
        _previewTitle.SetLogoText(state.titleLogoText);
        _previewTitle.SetLogoSprite(state.titleLogoSprite);
        _previewTitle.SetShown(true);
    }

    private void DisposeTitlePreview()
    {
        if (_previewTitle == null) return;

        DestroyImmediate(_previewTitle.gameObject);
        _previewTitle = null;
    }

    // 黒背景の上の文字とロゴ: 出す間はModelを作って中身を渡す(ゲーム中だけ)
    private void ApplyTitle(CS_CinematicEffectState state)
    {
        if (!Application.isPlaying)
        {
            ApplyTitlePreview(state);
            return;
        }

        if (!state.hasTitle)
        {
            if (_titleModel != null) _titleModel.SetShown(false);
            return;
        }

        if (_titleModel == null)
        {
            _titleModel = new CS_UIMovieTitleModel();
            _titleModel.Bind();
        }
        _titleModel.SetContent(state.titleHeadText, state.titleLogoText, state.titleLogoSprite);
        _titleModel.SetShown(true);
    }

    private void LateUpdate()
    {
        Apply();
    }

    // 揺れ・寄りを、今のカメラの位置・向き・画角へ上乗せする
    private void Apply()
    {
        if (_camera == null) _camera = GetComponent<Camera>();
        Transform target = transform;

        // Timelineが動かした後なら、それを上乗せ前の値にする
        if (!_isApplied || target.localPosition != _appliedPosition) _basePosition = target.localPosition;
        if (!_isApplied || target.localRotation != _appliedRotation) _baseRotation = target.localRotation;
        if (!_isApplied || !Mathf.Approximately(_camera.fieldOfView, _appliedFieldOfView)) _baseFieldOfView = _camera.fieldOfView;

        if (!hasCameraEffect)
        {
            Restore();
            return;
        }

        float time = Time.realtimeSinceStartup * _shakeFrequency;
        Vector3 positionNoise = new Vector3(Noise(time, 0f), Noise(time, 10f), 0f) * _shakePosition;
        Vector3 rotationNoise = new Vector3(Noise(time, 20f), Noise(time, 30f), Noise(time, 40f) * 0.5f) * _shakeRotation;

        target.localPosition = _basePosition + _baseRotation * positionNoise;
        target.localRotation = _baseRotation * Quaternion.Euler(rotationNoise);
        _camera.fieldOfView = Mathf.Clamp(_baseFieldOfView * _zoom, 1f, 179f);

        _appliedPosition = target.localPosition;
        _appliedRotation = target.localRotation;
        _appliedFieldOfView = _camera.fieldOfView;
        _isApplied = true;
    }

    // 上乗せした分を外して、上乗せ前の値に戻す
    private void Restore()
    {
        if (!_isApplied) return;

        _isApplied = false;
        if (_camera == null) _camera = GetComponent<Camera>();
        Transform target = transform;
        if (target.localPosition == _appliedPosition) target.localPosition = _basePosition;
        if (target.localRotation == _appliedRotation) target.localRotation = _baseRotation;
        if (_camera != null && Mathf.Approximately(_camera.fieldOfView, _appliedFieldOfView)) _camera.fieldOfView = _baseFieldOfView;
    }

    // -1〜1のなめらかなノイズ
    private float Noise(float time, float offset)
    {
        return Mathf.PerlinNoise(time, _noiseSeed + offset) * 2f - 1f;
    }

    // Profileごとの全体にかかるVolume(無ければ子に作る)
    private Volume GetVolume(VolumeProfile profile)
    {
        if (_volumes.TryGetValue(profile, out Volume volume) && volume != null) return volume;

        GameObject child = new GameObject($"CinematicVolume_{profile.name}");
        if (!Application.isPlaying) child.hideFlags = HideFlags.DontSave;
        child.transform.SetParent(transform, false);

        volume = child.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = _volumePriority;
        volume.sharedProfile = profile;
        volume.weight = 0f;
        _volumes[profile] = volume;
        return volume;
    }

    private static void DestroyObject(Object target)
    {
        if (Application.isPlaying) Destroy(target);
        else DestroyImmediate(target);
    }
}
