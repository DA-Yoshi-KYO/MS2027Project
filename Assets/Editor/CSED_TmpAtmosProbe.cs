// 一時ツール(コミットしない): 空気感調整の前後比較用。スクショと GPU 時間を測る。
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;

[InitializeOnLoad]
public static class CSED_TmpAtmosProbe
{
    // プレイ中、5秒ごとに3回だけ各カメラの Fog の実効値と Volume 一覧をログに出す
    static double nextLog; static int logCount;
    static CSED_TmpAtmosProbe()
    {
        EditorApplication.playModeStateChanged += s => { if (s == PlayModeStateChange.EnteredPlayMode) { logCount = 0; nextLog = EditorApplication.timeSinceStartup + 8; } };
        EditorApplication.update += PlayLog;
    }

    static void PlayLog()
    {
        if (!EditorApplication.isPlaying || logCount >= 3 || EditorApplication.timeSinceStartup < nextLog) return;
        nextLog = EditorApplication.timeSinceStartup + 5; logCount++;
        var s = $"[TmpAtmos][Play] rp={UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline?.name} q={QualitySettings.GetQualityLevel()}";
        foreach (var cam in Camera.allCameras)
        {
            if (!cam.TryGetComponent<UnityEngine.Rendering.HighDefinition.HDAdditionalCameraData>(out var add)) continue;
            var hd = UnityEngine.Rendering.HighDefinition.HDCamera.GetOrCreate(cam);
            var f = hd.volumeStack.GetComponent<UnityEngine.Rendering.HighDefinition.Fog>();
            var fs = hd.frameSettings;
            s += $"\n cam={cam.name} pos={cam.transform.position} clear={add.clearColorMode} custom={add.customRenderingSettings} volMask={add.volumeLayerMask.value} fog.enabled={f.enabled.value} mode={f.colorMode.value} color={f.color.value} mfp={f.meanFreePath.value} base={f.baseHeight.value} maxH={f.maximumHeight.value} vol={f.enableVolumetricFog.value} fsAtmos={fs.IsEnabled(UnityEngine.Rendering.HighDefinition.FrameSettingsField.AtmosphericScattering)} fsVol={fs.IsEnabled(UnityEngine.Rendering.HighDefinition.FrameSettingsField.Volumetrics)}";
        }
        foreach (var v in Object.FindObjectsByType<UnityEngine.Rendering.Volume>(FindObjectsSortMode.None))
        {
            var pr = v.HasInstantiatedProfile() ? v.profile : v.sharedProfile;
            string fog = "-";
            if (pr != null && pr.TryGet<UnityEngine.Rendering.HighDefinition.Fog>(out var vf)) fog = $"en({vf.enabled.overrideState},{vf.enabled.value}) mfp({vf.meanFreePath.overrideState},{vf.meanFreePath.value})";
            s += $"\n vol {v.gameObject.scene.name}/{v.name} active={v.isActiveAndEnabled} global={v.isGlobal} prio={v.priority} w={v.weight} layer={v.gameObject.layer} profile={(pr ? pr.name : "-")} fog={fog}";
        }
        Debug.Log(s);
    }

    const string OutDir = "C:/Users/akino/AppData/Local/Temp/claude/s/290715889575/scratchpad/atmos";

    static Camera GetCam()
    {
        var sv = SceneView.lastActiveSceneView;
        return sv != null ? sv.camera : Camera.main;
    }

    [MenuItem("Tools/TmpAtmos/Capture")]
    static void Capture()
    {
        Directory.CreateDirectory(OutDir);
        var cam = GetCam();
        var rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32);
        var prev = cam.targetTexture;
        cam.targetTexture = rt;
        for (int i = 0; i < 8; i++) cam.Render(); // 時間方向の積算(Volumetric/AE)を馴染ませる
        RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        cam.targetTexture = prev;
        var path = $"{OutDir}/shot_{System.DateTime.Now:HHmmss}.png";
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        rt.Release();
        Debug.Log($"[TmpAtmos] saved {path} cam={cam.name} pos={cam.transform.position}");
    }

    // シーンビューと同じ位置に、プレイヤーと同じ普通のゲームカメラを一時的に置いて撮る
    [MenuItem("Tools/TmpAtmos/CaptureGameCam")]
    static void CaptureGameCam()
    {
        var go = new GameObject("TmpAtmosCam") { hideFlags = HideFlags.HideAndDontSave };
        var sv = go.transform;
        sv.SetPositionAndRotation(JsonUtility.FromJson<Vector3>(EditorPrefs.GetString("TmpAtmos.eye", "{}")), JsonUtility.FromJson<Quaternion>(EditorPrefs.GetString("TmpAtmos.rot", "{\"w\":1}")));
        var savedPos = sv.position; var savedFwd = sv.forward;
        var cam = go.AddComponent<Camera>();
        cam.fieldOfView = 60; cam.nearClipPlane = 0.1f; cam.farClipPlane = 3000;
        go.AddComponent<UnityEngine.Rendering.HighDefinition.HDAdditionalCameraData>();
        Directory.CreateDirectory(OutDir);
        var rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32);
        cam.targetTexture = rt;
        for (int i = 0; i < 16; i++) cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        var path = $"{OutDir}/game_{System.DateTime.Now:HHmmss}.png";
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        cam.targetTexture = null;
        rt.Release();
        Object.DestroyImmediate(go);
        Debug.Log($"[TmpAtmos] saved {path} pos={savedPos} fwd={savedFwd} svCount={SceneView.sceneViews.Count}");
    }

    [MenuItem("Tools/TmpAtmos/PickCenter")]
    static void PickCenter()
    {
        var t = SceneView.lastActiveSceneView.camera.transform;
        var s = "[TmpAtmos] pick:";
        foreach (var off in new[] { 0f, 0.05f, -0.05f, 0.1f })
        {
            var dir = Quaternion.Euler(-off * 60, 0, 0) * t.forward;
            dir = t.rotation * Quaternion.Euler(-3 - off * 60, 0, 0) * Vector3.forward;
            if (!Physics.Raycast(t.position, dir, out var hit, 3000)) { s += "\n miss"; continue; }
            var r = hit.collider.GetComponentInParent<Renderer>() ?? hit.collider.GetComponentInChildren<Renderer>();
            var m = r ? r.sharedMaterial : null;
            s += $"\n dist={hit.distance:F0} obj={hit.collider.name} rend={(r ? r.name : "-")} mat={(m ? m.name : "-")} shader={(m ? m.shader.name : "-")} queue={(m ? m.renderQueue : 0)} surf={(m && m.HasProperty("_SurfaceType") ? m.GetFloat("_SurfaceType") : -1)} fogOnT={(m && m.HasProperty("_EnableFogOnTransparent") ? m.GetFloat("_EnableFogOnTransparent") : -1)}";
        }
        Debug.Log(s);
    }

    static void SetView(Vector3 pivot, Quaternion rot, float size)
    {
        var sv = SceneView.lastActiveSceneView;
        sv.LookAtDirect(pivot, rot, size);
        sv.Repaint();
    }

    // 地上目線: 街の中心付近の道路(上から Raycast)に立って水平に見る
    [MenuItem("Tools/TmpAtmos/ViewStreet")]
    static void ViewStreet()
    {
        var b = new Bounds();
        bool has = false;
        foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            if (!r.gameObject.activeInHierarchy) continue;
            if (!has) { b = r.bounds; has = true; } else b.Encapsulate(r.bounds);
        }
        Debug.Log($"[TmpAtmos] scene bounds {b.center} size {b.size}");
        var o = new Vector3(b.center.x + EditorPrefs.GetFloat("TmpAtmos.dx", 0), b.max.y + 10, b.center.z + EditorPrefs.GetFloat("TmpAtmos.dz", 0));
        foreach (var t in Resources.FindObjectsOfTypeAll<Transform>())
            if (t.name == "AreaSpawnPoints" && t.gameObject.scene.IsValid() && t.childCount > 0)
            {
                var c = t.GetChild(Mathf.Min(EditorPrefs.GetInt("TmpAtmos.spawn", 0), t.childCount - 1));
                o = new Vector3(c.position.x, c.position.y + 3, c.position.z);
                Debug.Log($"[TmpAtmos] spawn {c.name} {c.position}");
                break;
            }
        float gy = Physics.Raycast(o, Vector3.down, out var hit, 2000) ? hit.point.y : 0;
        var eye = new Vector3(o.x, gy + 2.5f, o.z);
        var toC = b.center - eye; var rot = Quaternion.Euler(-3, Mathf.Atan2(toC.x, toC.z) * Mathf.Rad2Deg + EditorPrefs.GetFloat("TmpAtmos.yaw", 180), 0);
        eye += Quaternion.Euler(0, rot.eulerAngles.y, 0) * Vector3.forward * 8; eye.y += 1;
        SetView(eye + rot * Vector3.forward * 5, rot, 5 * Mathf.Tan(30 * Mathf.Deg2Rad)); // size≒ pivot距離に合わせる
        EditorPrefs.SetString("TmpAtmos.eye", JsonUtility.ToJson(eye)); EditorPrefs.SetString("TmpAtmos.rot", JsonUtility.ToJson(rot));
        Debug.Log($"[TmpAtmos] street eye {eye} hit={hit.collider?.name}");
    }

    const string ProfilePath = "Assets/Programmer/Volume/VO_InGameNight.asset";

    static void ApplyFog(Color color, float mfp, float maxH, Color albedo, float aniso, bool volumetric)
    {
        var p = AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.VolumeProfile>(ProfilePath);
        if (!p.TryGet<UnityEngine.Rendering.HighDefinition.Fog>(out var f)) f = p.Add<UnityEngine.Rendering.HighDefinition.Fog>();
        f.enabled.Override(true);
        f.colorMode.Override(UnityEngine.Rendering.HighDefinition.FogColorMode.ConstantColor);
        f.color.Override(color);
        f.meanFreePath.Override(mfp);
        f.baseHeight.Override(0f);
        f.maximumHeight.Override(maxH);
        f.maxFogDistance.Override(2000f);
        f.enableVolumetricFog.Override(volumetric);
        f.albedo.Override(albedo);
        f.anisotropy.Override(aniso);
        f.depthExtent.Override(120f);
        f.quality.Override(0); // Low: Fog_Budget 0.25
        EditorUtility.SetDirty(p);
        AssetDatabase.SaveAssets();
        SceneView.RepaintAll();
        Debug.Log($"[TmpAtmos] fog applied color={color} mfp={mfp} maxH={maxH} vol={volumetric}");
    }

    [MenuItem("Tools/TmpAtmos/A_BlueNightMist")] static void A() => ApplyFog(new Color(0.22f, 0.28f, 0.38f), 180, 60, new Color(0.8f, 0.87f, 1f), 0.6f, true);
    [MenuItem("Tools/TmpAtmos/B_WarmSmog")] static void B() => ApplyFog(new Color(0.42f, 0.29f, 0.18f), 220, 80, new Color(1f, 0.88f, 0.72f), 0.6f, true);
    [MenuItem("Tools/TmpAtmos/C_LightHaze")] static void C() => ApplyFog(new Color(0.2f, 0.24f, 0.32f), 400, 40, new Color(0.85f, 0.9f, 1f), 0.5f, true);
    [MenuItem("Tools/TmpAtmos/Z_RedTest")] static void Z() => ApplyFog(Color.red, 20, 500, Color.white, 0f, false);
    [MenuItem("Tools/TmpAtmos/A_NoVolumetric")] static void A0() => ApplyFog(new Color(0.22f, 0.28f, 0.38f), 180, 60, new Color(0.8f, 0.87f, 1f), 0.6f, false);

    [MenuItem("Tools/TmpAtmos/ListVolumes")]
    static void ListVolumes()
    {
        var sv = SceneView.lastActiveSceneView;
        var s = $"[TmpAtmos] sceneView fog={sv.sceneViewState.fogEnabled} fx={sv.sceneViewState.showImageEffects} alwaysRefresh={sv.sceneViewState.alwaysRefreshEnabled}";
        foreach (var v in Resources.FindObjectsOfTypeAll<UnityEngine.Rendering.Volume>())
        {
            if (!v.gameObject.scene.IsValid()) continue;
            var pr = v.sharedProfile;
            bool hasFog = pr != null && pr.TryGet<UnityEngine.Rendering.HighDefinition.Fog>(out var f) && f.enabled.overrideState;
            s += $"\n {v.gameObject.scene.name}/{v.name} active={v.isActiveAndEnabled} global={v.isGlobal} prio={v.priority} w={v.weight} layer={LayerMask.LayerToName(v.gameObject.layer)} profile={(pr ? pr.name : "-")} fogOverride={hasFog}";
        }
        Debug.Log(s);
    }

    [MenuItem("Tools/TmpAtmos/CamFog")]
    static void CamFog()
    {
        var cam = GetCam();
        var hd = UnityEngine.Rendering.HighDefinition.HDCamera.GetOrCreate(cam);
        var f = hd.volumeStack.GetComponent<UnityEngine.Rendering.HighDefinition.Fog>();
        var fs = hd.frameSettings;
        Debug.Log($"[TmpAtmos] cam={cam.name} fog.enabled={f.enabled.value} mode={f.colorMode.value} color={f.color.value} mfp={f.meanFreePath.value} maxH={f.maximumHeight.value} vol={f.enableVolumetricFog.value} " +
                  $"fsAtmos={fs.IsEnabled(UnityEngine.Rendering.HighDefinition.FrameSettingsField.AtmosphericScattering)} fsVol={fs.IsEnabled(UnityEngine.Rendering.HighDefinition.FrameSettingsField.Volumetrics)}");
    }

    [MenuItem("Tools/TmpAtmos/ListMarkers")]
    static void ListMarkers()
    {
        var names = new System.Collections.Generic.List<string>();
        Sampler.GetNames(names);
        var s = "[TmpAtmos] markers:";
        foreach (var n in names)
        {
            var l = n.ToLowerInvariant();
            if (l.Contains("volumetric") || l.Contains("fog") || l.Contains("atmospher") || l.Contains("hdrenderpipeline") || l.Contains("render camera") || l.Contains("sky")) s += " | " + n;
        }
        Debug.Log(s);
    }

    static readonly string[] Markers = { "HDRenderPipelineRenderCamera", "VolumetricLighting", "VolumetricLightingFiltering", "Clear and Height Fog Voxelization", "Fog Volume And VFX Voxelization", "Generate Max Z Mask for Volumetric", "OpaqueAtmosphericScattering", "RenderSky", "Bloom" };
    static Recorder[] recs;
    static int frames;
    static double[] sum;

    [MenuItem("Tools/TmpAtmos/Measure")]
    static void Measure()
    {
        recs = new Recorder[Markers.Length];
        sum = new double[Markers.Length];
        for (int i = 0; i < Markers.Length; i++)
        {
            var smp = Sampler.Get(Markers[i]);
            recs[i] = smp.isValid ? smp.GetRecorder() : null;
            if (recs[i] != null) recs[i].enabled = true; else Debug.Log($"[TmpAtmos] marker not found: {Markers[i]}");
        }
        EditorApplication.update -= Tick;
        frames = 0;
        FrameTimingManager.CaptureFrameTimings();
        EditorApplication.update += Tick;
    }

    static double gpuSum; static int gpuN;
    static void Tick()
    {
        SceneView.lastActiveSceneView?.Repaint();
        if (frames > 10)
        {
            for (int i = 0; i < recs.Length; i++) if (recs[i] != null) sum[i] += recs[i].gpuElapsedNanoseconds / 1e6;
            FrameTimingManager.CaptureFrameTimings();
            var t = new FrameTiming[1];
            if (FrameTimingManager.GetLatestTimings(1, t) > 0 && t[0].gpuFrameTime > 0) { gpuSum += t[0].gpuFrameTime; gpuN++; }
        }
        if (++frames < 130) return;
        EditorApplication.update -= Tick;
        var s = "[TmpAtmos] GPU ms avg over 120 frames:";
        for (int i = 0; i < recs.Length; i++) { if (recs[i] == null) continue; s += $" | {Markers[i]}={sum[i] / 119:F3}"; recs[i].enabled = false; }
        s += $" | gpuFrame={(gpuN > 0 ? gpuSum / gpuN : -1):F2} (n={gpuN})";
        gpuSum = 0; gpuN = 0;
        Debug.Log(s);
    }
}

