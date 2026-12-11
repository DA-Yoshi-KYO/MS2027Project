using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

/*
+=====================================
 File   : CSE_MayaPreviewHostBuild
 Summary: Builds the Maya preview player (MS2027.exe) from "HDRP_Maya_Toon_Scene 1" (the export scene).
          - Menu: Tools > Maya Preview > Build Preview Host
          - Command line (the project must not be open in another editor):
            Unity.exe -batchmode -quit -projectPath <project>
                      -executeMethod CSE_MayaPreviewHostBuild.BuildFromCommandLine
                      [-mpOutput <folder>] -logFile <log>
          Default output: <project>/out/maya_unity/MS2027.exe (the folder Maya starts it from)
          The project's Assets path is written next to the player
          (MS2027_Data/StreamingAssets/MayaPreviewProject.txt): the player's Export writes
          into <project>/Assets/Designer by default.
 History: 2026/10/11 New
          2026/10/11 Project path for the export
          2026/11/05 Built with DirectX 11 (less memory), project setting restored afterwards
          2026/11/18 Default output out/maya_unity (was the Desktop)
          2026/11/18 Version "2026_1118_02" (year_monthday_build of that day) written next to the
                     player (StreamingAssets/MayaPreviewVersion.txt); the window title shows it
          2026/11/18 Models of the scene are built with Read/Write on (only for the build, then put
                     back), so the player's Export can write scene objects (Chara_Test_UNLIT ...)
          2026/12/10 Scene path follows the rename to "HDRP_Maya_Toon_Scene 1" (the build failed: no such scene)
=====================================+
*/
public static class CSE_MayaPreviewHostBuild
{
    // The scene of the Build Profile "MayaPreviewHost_Windows" (renamed from HDRP_Maya_Toon_Scene_01 on 2026/12/09).
    private const string Scene = "Assets/Programmer/Scene/Test/Maya/HDRP_Maya_Toon_Scene 1.unity";

    public static string DefaultFolder =>
        Path.GetFullPath(Path.Combine(Application.dataPath, "..", "out", "maya_unity"));

    [MenuItem("Tools/Maya Preview/Build Preview Host")]
    private static void BuildMenu()
    {
        string folder = DefaultFolder;
        if (!EditorUtility.DisplayDialog("Maya Preview", "Build the preview player to\n" + folder + "\n\nClose MS2027.exe first.", "Build", "Cancel")) return;
        BuildReport report = Build(folder);
        EditorUtility.DisplayDialog("Maya Preview", "Build " + report.summary.result + "\n" + folder, "OK");
    }

    public static void BuildFromCommandLine()
    {
        string folder = DefaultFolder;
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "-mpOutput") folder = args[i + 1];
        BuildReport report = Build(folder);
        EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
    }

    public static BuildReport Build(string folder)
    {
        Directory.CreateDirectory(folder);
        var options = new BuildPlayerOptions
        {
            scenes = new[] { Scene },
            locationPathName = Path.Combine(folder, "MS2027.exe"),
            target = BuildTarget.StandaloneWindows64,
            targetGroup = BuildTargetGroup.Standalone,
            options = BuildOptions.None
        };
        // The preview player uses DirectX 11: much less driver memory than DirectX 12 and no
        // ray tracing structures (ray tracing is off in the preview anyway). The project's own
        // setting (DX12 first) is put back right after the build.
        GraphicsDeviceType[] previousApis = PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneWindows64);
        bool previousAuto = PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64);
        // The preview starts as a 960 x 540 resizable window (the game's own settings are full screen).
        FullScreenMode previousMode = PlayerSettings.fullScreenMode;
        int previousWidth = PlayerSettings.defaultScreenWidth, previousHeight = PlayerSettings.defaultScreenHeight;
        bool previousResizable = PlayerSettings.resizableWindow;
        string version = NextVersion(folder);
        BuildReport report;
        List<ModelImporter> readable = null;
        try
        {
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 960;
            PlayerSettings.defaultScreenHeight = 540;
            PlayerSettings.resizableWindow = true;
            readable = MakeModelsReadable(Scene);
            report = BuildPipeline.BuildPlayer(options);
        }
        finally
        {
            RestoreModels(readable);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, previousApis);
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, previousAuto);
            PlayerSettings.fullScreenMode = previousMode;
            PlayerSettings.defaultScreenWidth = previousWidth;
            PlayerSettings.defaultScreenHeight = previousHeight;
            PlayerSettings.resizableWindow = previousResizable;
        }
        if (report.summary.result == BuildResult.Succeeded)
        {
            try
            {
                string streaming = Path.Combine(folder, "MS2027_Data", "StreamingAssets");
                Directory.CreateDirectory(streaming);
                File.WriteAllText(Path.Combine(streaming, CS_MayaPreviewExport.ProjectFile), Application.dataPath);
                File.WriteAllText(Path.Combine(streaming, CS_MayaPreviewWindow.VersionFile), version);
                // The record of the last unpack (Unpack.ps1) is not about this build any more: without it
                // Maya compares times, and this new build is newer than data.mpk, so it is not unpacked over.
                string stamp = Path.Combine(folder, ".mpk_stamp");
                if (File.Exists(stamp)) File.Delete(stamp);
            }
            catch (Exception exception) { Debug.LogWarning("Maya Preview Host build: could not write the project path. " + exception.Message); }
        }
        Debug.Log("Maya Preview Host build: " + report.summary.result + "  errors " + report.summary.totalErrors +
                  "  " + options.locationPathName + "  version " + version);
        return report;
    }

    // "2026_1118_01", then _02, _03 ... for later builds of the same day into the same folder
    // (the number is read back from the version file of the previous build there).
    private static string NextVersion(string folder)
    {
        string today = DateTime.Now.ToString("yyyy_MMdd");
        int number = 1;
        try
        {
            string file = Path.Combine(folder, "MS2027_Data", "StreamingAssets", CS_MayaPreviewWindow.VersionFile);
            string previous = File.Exists(file) ? File.ReadAllText(file).Trim() : "";
            if (previous.StartsWith(today + "_") && int.TryParse(previous.Substring(today.Length + 1), out int last)) number = last + 1;
        }
        catch (Exception) { /* first build */ }
        return today + "_" + number.ToString("00");
    }

    // The player reads mesh data when it exports (CS_MayaPreviewExport): a model imported without
    // Read/Write has no vertices in the player, so its objects could not be exported.
    // Turned on for the models the scene uses, only while building; RestoreModels puts it back.
    private static List<ModelImporter> MakeModelsReadable(string scene)
    {
        var changed = new List<ModelImporter>();
        foreach (string path in AssetDatabase.GetDependencies(scene, true))
        {
            if (!(AssetImporter.GetAtPath(path) is ModelImporter importer) || importer.isReadable) continue;
            importer.isReadable = true;
            importer.SaveAndReimport();
            changed.Add(importer);
        }
        if (changed.Count > 0) Debug.Log("Maya Preview Host build: Read/Write on for " + changed.Count + " model(s) while building");
        return changed;
    }

    private static void RestoreModels(List<ModelImporter> changed)
    {
        if (changed == null) return;
        foreach (ModelImporter importer in changed)
        {
            if (importer == null) continue;
            importer.isReadable = false;
            importer.SaveAndReimport();
        }
    }
}
