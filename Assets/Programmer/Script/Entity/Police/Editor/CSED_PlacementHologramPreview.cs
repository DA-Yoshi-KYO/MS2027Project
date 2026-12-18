/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-17 | 初回作成
 * ================================================ */

using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 配置ツールを開いている間、再生していなくても、ホログラム広告の動き(順番に流す・切り替わり方)をSceneビューで見られるようにするクラス
/// 見た目を動かすだけで、シーンには保存しない(保存・再生・コンパイルの前に、最初の画像へ戻す)
/// </summary>
[InitializeOnLoad]
public static class CSED_PlacementHologramPreview
{
    private const string _enabledKey = "CSED_Placement_HologramPreview";
    private const double _frameInterval = 1.0 / 30.0;   // 描き直す間隔(秒)

    private static double _lastTime;
    private static bool _running;

    static CSED_PlacementHologramPreview()
    {
        EditorApplication.update += OnUpdate;
        EditorSceneManager.sceneSaving += (scene, path) => Stop();
        PrefabStage.prefabSaving += root => Stop();
        AssemblyReloadEvents.beforeAssemblyReload += Stop;
        EditorApplication.playModeStateChanged += state => { if (state == PlayModeStateChange.ExitingEditMode) Stop(); };
    }

    private static bool enabled
    {
        get => EditorPrefs.GetBool(_enabledKey, false);
        set => EditorPrefs.SetBool(_enabledKey, value);
    }

    /// <summary>
    /// 動きを見るチェックボックスを描くメソッド
    /// </summary>
    public static void DrawToggle()
    {
        enabled = EditorGUILayout.ToggleLeft(new GUIContent("ホログラム広告の動きを再生する", "置いてある広告の切り替わりを、再生していなくてもSceneビューで動かす(表示モードが「順番に流す」の広告だけ動く)"), enabled);
    }

    private static void OnUpdate()
    {
        if (!enabled || EditorApplication.isPlayingOrWillChangePlaymode || !EditorWindow.HasOpenInstances<CSED_PlacementWindow>())
        {
            Stop();
            return;
        }

        double now = EditorApplication.timeSinceStartup;
        if (_running && now - _lastTime < _frameInterval) return;

        float deltaTime = _running ? (float)(now - _lastTime) : 0.0f;
        _lastTime = now;
        _running = true;
        foreach (CS_HologramSymbol hologram in StageUtility.GetCurrentStageHandle().FindComponentsOfType<CS_HologramSymbol>())
        {
            hologram.Advance(deltaTime);
        }
        SceneView.RepaintAll();
    }

    // 動かしていた広告を、最初の画像へ戻す
    private static void Stop()
    {
        if (!_running) return;

        _running = false;
        foreach (CS_HologramSymbol hologram in StageUtility.GetCurrentStageHandle().FindComponentsOfType<CS_HologramSymbol>())
        {
            hologram.Restart();
        }
        SceneView.RepaintAll();
    }
}
