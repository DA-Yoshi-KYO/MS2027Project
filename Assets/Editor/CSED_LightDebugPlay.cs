/* ================================================
 * レイトレを切って軽く再生する「軽量プレイ」を追加するクラス(エディタ専用)
 * ================================================
 * 制作者：吉田京志郎
 * ------------------------------------------------
 * 2026-12-02 | 初回作成
 * ================================================ */

using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEditor.Toolbars;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// デバッグ用に、レイトレを切って再生する「軽量プレイ」
/// ・上のツールバーの「軽量プレイ」ボタン、またはメニュー「Tools/軽量デバッグプレイ/軽量プレイで開始」で再生を始める
///   (ボタンは各PCで最初の1回だけ自動で表示する。消した場合は、ツールバーの右クリックから戻せる)
/// ・その再生の間だけ、ゲーム画面のカメラのレイトレ(Frame Settings)を切る。GI・反射は、HDRPが画面空間版に切り替える
/// ・普通のPlayボタンで再生した時は、今まで通りレイトレありで動く
/// ・シーン、プレハブ、Volume、HDRPの設定ファイルは書き換えない(再生中のカメラだけを変えるので、止めると元に戻る)
/// ・Rendering Debugger を開いている間は、HDRPがカメラの設定より Debugger の値を使うので、切れないことがある
/// </summary>
[InitializeOnLoad]
public static class CSED_LightDebugPlay
{
    private const string _toolbarPath = "Play/軽量プレイ";
    private const string _menuPath = "Tools/軽量デバッグプレイ/軽量プレイで開始";
    private const string _activeKey = "CSED_LightDebugPlay.Active";   // 再生を始める時の再読み込みをまたいで残すため、SessionStateに保存する
    private const string _visibleOnceKey = "CSED_LightDebugPlay.VisibleOnce";   // ボタンを最初に1回だけ表示したか(PCごと)
    private const int _maxVisibilityAttempts = 30;    // ツールバーができるのを待つ回数(1秒おき)

    private static int _visibilityAttempts;
    private static double _nextVisibilityCheck;

    private static bool isActive
    {
        get => SessionState.GetBool(_activeKey, false);
        set => SessionState.SetBool(_activeKey, value);
    }

    static CSED_LightDebugPlay()
    {
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        // HDRP がカメラの Frame Settings を決める前に呼ばれる
        RenderPipelineManager.beginContextRendering += OnBeginContextRendering;
        if (!EditorPrefs.GetBool(_visibleOnceKey, false)) EditorApplication.update += ShowButtonOnce;
    }

    /// <summary>
    /// 追加したボタンは最初は隠れているので、PCごとに最初の1回だけ表示するメソッド(以降は各自のツールバーの設定に従う)
    /// Unity 6.3には表示する公開APIがないので、CSED_GitToolbarと同じく内部APIを使う。使えない時は何もしない(右クリックから表示できる)
    /// </summary>
    private static void ShowButtonOnce()
    {
        if (EditorApplication.timeSinceStartup < _nextVisibilityCheck) return;

        _nextVisibilityCheck = EditorApplication.timeSinceStartup + 1.0;
        _visibilityAttempts++;
        try
        {
            MethodInfo method = typeof(MainToolbar).GetMethod("TryGetOverlay", BindingFlags.Static | BindingFlags.NonPublic);
            object[] arguments = { _toolbarPath, null };
            if (method != null && (bool)method.Invoke(null, arguments) && arguments[1] is UnityEditor.Overlays.Overlay overlay)
            {
                overlay.displayed = true;
                FinishShowButton();
                return;
            }
            if (method == null) FinishShowButton();
        }
        catch (Exception)
        {
            FinishShowButton();
            return;
        }
        if (_visibilityAttempts >= _maxVisibilityAttempts) EditorApplication.update -= ShowButtonOnce;
    }

    private static void FinishShowButton()
    {
        EditorPrefs.SetBool(_visibleOnceKey, true);
        EditorApplication.update -= ShowButtonOnce;
    }

    [MainToolbarElement(_toolbarPath, defaultDockPosition = MainToolbarDockPosition.Middle)]
    private static MainToolbarElement CreateButton()
    {
        MainToolbarContent content = new MainToolbarContent("軽量プレイ", "レイトレを切って再生します(デバッグ用)");
        return new MainToolbarButton(content, StartLightPlay);
    }

    [MenuItem(_menuPath)]
    private static void StartLightPlay()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;

        isActive = true;
        EditorApplication.isPlaying = true;
    }

    [MenuItem(_menuPath, true)]
    private static bool ValidateStartLightPlay()
    {
        return !EditorApplication.isPlayingOrWillChangePlaymode;
    }

    private static void OnPlayModeChanged(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.EnteredPlayMode && isActive)
        {
            Debug.Log("CSED_LightDebugPlay: 軽量プレイで再生しています(ゲーム画面のレイトレはオフ)");
        }
        else if (change == PlayModeStateChange.EnteredEditMode)
        {
            isActive = false;
        }
    }

    private static void OnBeginContextRendering(ScriptableRenderContext context, List<Camera> cameras)
    {
        if (!isActive || !EditorApplication.isPlaying) return;

        foreach (Camera camera in cameras)
        {
            if (camera == null || camera.cameraType != CameraType.Game) continue;

            DisableRayTracing(camera);
        }
    }

    /// <summary>
    /// カメラの Frame Settings で、レイトレだけをオフにするメソッド(再生中のカメラなので、止めると元に戻る)
    /// </summary>
    private static void DisableRayTracing(Camera camera)
    {
        if (!camera.TryGetComponent(out HDAdditionalCameraData data)) return;
        if (data.customRenderingSettings
            && data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.RayTracing]
            && !data.renderingPathCustomFrameSettings.IsEnabled(FrameSettingsField.RayTracing)) return;

        data.customRenderingSettings = true;
        data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.RayTracing] = true;
        data.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.RayTracing, false);
    }
}
