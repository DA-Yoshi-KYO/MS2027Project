#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// Sceneビューのカメラだけレイトレを無効にして、編集中の描画を軽くする。
///
/// ・Sceneビューのカメラ(保存されない)に HDAdditionalCameraData を付け、レイトレの Frame Settings をオフにする
/// ・Gameビュー、Play中のゲーム画面、ビルドは変わらない
/// ・シーン、Volume、HDRPの設定ファイルは書き換えない
/// ・メニュー「Tools/Sceneビュー/レイトレを無効にする」で切り替える(PCごとに保存、初期値は無効)
/// ・Rendering Debugger を開いている間などは HDRP がカメラの設定を使わず Debugger 側の値を使うので、そちらもオフにする
/// </summary>
[InitializeOnLoad]
public static class CSED_SceneViewRayTracing
{
    private const string menuPath = "Tools/Sceneビュー/レイトレを無効にする";
    private const string prefsKey = "CSED_SceneViewRayTracing.Disabled";

    private static bool isDisabled
    {
        get => EditorPrefs.GetBool(prefsKey, true);
        set => EditorPrefs.SetBool(prefsKey, value);
    }

    // Rendering Debugger 側の値(HDRPの非公開の型なので、リフレクションで触る)
    private static readonly Assembly _hdrpAssembly = typeof(HDAdditionalCameraData).Assembly;
    private static readonly Type _historyType = _hdrpAssembly.GetType("UnityEngine.Rendering.HighDefinition.FrameSettingsHistory");
    private static readonly FieldInfo _containerField = _historyType?.GetField("sceneViewFrameSettingsContainer", BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly PropertyInfo _historyProperty = _hdrpAssembly.GetType("UnityEngine.Rendering.HighDefinition.IFrameSettingsHistoryContainer")?.GetProperty("frameSettingsHistory");
    private static readonly FieldInfo _debugField = _historyType?.GetField("debug");
    private static readonly FieldInfo _sanitizedField = _historyType?.GetField("sanitazed");   // HDRP側の綴りのまま

    static CSED_SceneViewRayTracing()
    {
        // HDRP がカメラの Frame Settings を決める前に呼ばれる
        RenderPipelineManager.beginContextRendering += OnBeginContextRendering;
    }

    [MenuItem(menuPath)]
    private static void Toggle()
    {
        isDisabled = !isDisabled;
        if (!isDisabled)
        {
            RemoveCameraData();
            RestoreDebuggerRayTracing();
        }
        SceneView.RepaintAll();
    }

    [MenuItem(menuPath, true)]
    private static bool ValidateToggle()
    {
        Menu.SetChecked(menuPath, isDisabled);
        return true;
    }

    private static void OnBeginContextRendering(ScriptableRenderContext context, List<Camera> cameras)
    {
        if (!isDisabled || !(GraphicsSettings.currentRenderPipeline is HDRenderPipelineAsset)) return;

        foreach (Camera camera in cameras)
        {
            if (camera == null || camera.cameraType != CameraType.SceneView) continue;

            ApplyCameraData(camera);
            SetDebuggerRayTracing(false);
        }
    }

    /// <summary>
    /// Rendering Debugger が持つSceneビュー用の Frame Settings の、レイトレを切り替える。
    /// </summary>
    private static void SetDebuggerRayTracing(bool enabled)
    {
        if (_containerField == null || _historyProperty == null || _debugField == null) return;

        object container = _containerField.GetValue(null);
        object history = _historyProperty.GetValue(container);     // 構造体なので、書き換えて戻す
        FrameSettings debug = (FrameSettings)_debugField.GetValue(history);
        debug.SetEnabled(FrameSettingsField.RayTracing, enabled);
        _debugField.SetValue(history, debug);
        _historyProperty.SetValue(container, history);
    }

    /// <summary>
    /// Rendering Debugger 側のレイトレを、HDRPが決めた値に戻す。
    /// </summary>
    private static void RestoreDebuggerRayTracing()
    {
        if (_containerField == null || _historyProperty == null || _sanitizedField == null) return;

        object history = _historyProperty.GetValue(_containerField.GetValue(null));
        FrameSettings sanitized = (FrameSettings)_sanitizedField.GetValue(history);
        SetDebuggerRayTracing(sanitized.IsEnabled(FrameSettingsField.RayTracing));
    }

    /// <summary>
    /// Sceneビューのカメラに、レイトレを切った設定を付ける。
    /// </summary>
    private static void ApplyCameraData(Camera camera)
    {
        if (!camera.TryGetComponent(out HDAdditionalCameraData data))
        {
            data = camera.gameObject.AddComponent<HDAdditionalCameraData>();
            data.hideFlags = HideFlags.DontSave;
            data.screenCoordScaleBias = new Vector4(1f, 1f, 0f, 0f);
        }

        data.customRenderingSettings = true;
        data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.RayTracing] = true;
        data.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.RayTracing, false);

        CopySceneViewBackground(camera, data);
        CopyMainCameraVolume(data);
    }

    /// <summary>
    /// 背景の指定(Sceneビューの Skybox の切り替え)を引き継ぐ。
    /// </summary>
    private static void CopySceneViewBackground(Camera camera, HDAdditionalCameraData data)
    {
        data.clearColorMode = camera.clearFlags == CameraClearFlags.Skybox
            ? HDAdditionalCameraData.ClearColorMode.Sky
            : HDAdditionalCameraData.ClearColorMode.Color;
        data.backgroundColorHDR = camera.backgroundColor.linear;
    }

    /// <summary>
    /// 設定が付いていないSceneビューと同じように、メインカメラの Volume の対象を使う。
    /// </summary>
    private static void CopyMainCameraVolume(HDAdditionalCameraData data)
    {
        Camera mainCamera = Camera.main;
        if (mainCamera != null && mainCamera.TryGetComponent(out HDAdditionalCameraData mainData))
        {
            data.volumeLayerMask = mainData.volumeLayerMask;
            data.volumeAnchorOverride = mainData.volumeAnchorOverride;
        }
        else
        {
            data.volumeLayerMask = -1;
            data.volumeAnchorOverride = null;
        }
    }

    /// <summary>
    /// 付けた設定を外して、Sceneビューを元の描画に戻す。
    /// </summary>
    private static void RemoveCameraData()
    {
        foreach (Camera camera in SceneView.GetAllSceneCameras())
        {
            if (camera.TryGetComponent(out HDAdditionalCameraData data)) UnityEngine.Object.DestroyImmediate(data);
        }
    }
}
#endif
