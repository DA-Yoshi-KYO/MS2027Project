using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/*
+=====================================
 File   : CS_MayaPreviewInspector.Scaler
 Summary: MayaScaler (toolbar check box left of Outline).
          Maya sends its values in centimetres and the mesh is built 1 Maya unit = 1 Unity unit.
          Off          : real size. Maya_Model_Root is scaled 0.01 (cm -> m, like an FBX import),
                         so a 170 cm character in Maya is 1.7 m here.
          On (default) : 100x the real size (Maya_Model_Root scale 1: 1 cm in Maya = 1 m here).
          Only the view: Export still writes the Maya values unchanged.
          The choice is remembered between runs (PlayerPrefs).
 History: 2026/11/05 New
          2026/11/06 Off was 1 cm = 1 m (100x too big) and On another 100x on top: Off is now
                     the real size and On is 100x
          2026/11/09 On by default
          2026/12/16 Shadow range from the camera's distance: at 100x the camera stands 100x as far, and the
                     scene's shadow distance (CharacterShadowVolume: 30 m) was passed a few steps back (the
                     hair's shadow on the face went out first). Range = 4 x the orbit distance (what is looked
                     at falls in the scene's 3rd cascade, 0.6 - 1.2 x): the same detail on screen at any distance.
                     Near (under the scene's 30 m) the scene's own settings, unchanged (a fixed 600 m made
                     everything seen at real size blurred: the first cascade 30 m deep)
=====================================+
*/
public partial class CS_MayaPreviewInspector
{
    // New key: the old one stored "On" as the default, which is not the real size any more.
    // v3: on by default (applied once to everyone).
    private const string MayaScalerPrefsKey = "MayaPreview.MayaScaler.v3";
    private const float MayaScalerFactor = 100f;
    private const float MayaCentimetresToMetres = 0.01f;

    private bool _mayaScaler;
    private Rect _mayaScalerButton;

    private const float ShadowRangeScene = 30f;          // the scene's own range (CharacterShadowVolume): kept up to it
    private const float ShadowRangePerDistance = 4f;     // x the orbit distance; the scene's splits 0.05 / 0.15 / 0.3
    private Volume _shadowRange;
    private HDShadowSettings _shadowRangeSettings;

    private void LoadMayaScaler()
    {
        _mayaScaler = PlayerPrefs.GetInt(MayaScalerPrefsKey, 1) != 0;   // default: on
        ApplyMayaScaler();
    }

    private void SetMayaScaler(bool on)
    {
        _mayaScaler = on;
        PlayerPrefs.SetInt(MayaScalerPrefsKey, on ? 1 : 0);
        PlayerPrefs.Save();
        ApplyMayaScaler();
        Flash(on ? "MayaScaler: x" + MayaScalerFactor + " (1 cm in Maya = 1 m)" : "MayaScaler: real size (cm -> m)");
    }

    // Also called from Scan (the root can be created after this component).
    private void ApplyMayaScaler()
    {
        Transform root = _scanModelRoot != null ? _scanModelRoot : CS_MayaPreviewExport.ModelRoot();
        if (root == null) return;
        Vector3 scale = Vector3.one * (MayaCentimetresToMetres * (_mayaScaler ? MayaScalerFactor : 1f));
        if (root.localScale != scale) root.localScale = scale;
    }

    // Every frame: the shadows reach 4 x as far as the camera's pivot (the scene's splits put what is looked at in
    // the 3rd cascade). Under the scene's range: the scene's settings, this volume off.
    private void TickShadowRange()
    {
        float range = _controller != null ? _controller.OrbitDistance * ShadowRangePerDistance : 0f;
        bool on = range > ShadowRangeScene;
        if (on && _shadowRange == null)
        {
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "Preview Shadow Range";
            profile.hideFlags = HideFlags.DontSave;
            _shadowRangeSettings = profile.Add<HDShadowSettings>(false);
            _shadowRangeSettings.maxShadowDistance.overrideState = true;
            _owned.Add(_shadowRangeSettings);
            _owned.Add(profile);

            var holder = new GameObject("Preview Shadow Range");
            holder.AddComponent<CS_MayaPreviewInternal>();
            holder.transform.SetParent(transform, false);
            _shadowRange = holder.AddComponent<Volume>();
            _shadowRange.isGlobal = true;
            _shadowRange.priority = 1000f;
            _shadowRange.sharedProfile = profile;
        }
        if (_shadowRange == null) return;
        if (_shadowRange.enabled != on) _shadowRange.enabled = on;
        if (on) _shadowRangeSettings.maxShadowDistance.value = range;
    }
}
