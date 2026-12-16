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
          2026/12/16 Shadows for the 100x size: the camera stands 100x as far from the model, and the scene's
                     shadow distance (CharacterShadowVolume: 30 m) was passed a few steps back (the hair's
                     shadow on the face went out first). While on, a volume of the preview's own (above the
                     scene's) gives the shadows 600 m (6 m at real size), the first cascade to 30 m: a
                     close-up keeps the detail it had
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

    private const float ScalerShadowDistance = 600f;                         // m at 100x = 6 m at real size
    private static readonly float[] ScalerShadowSplits = { 0.05f, 0.15f, 0.35f };   // 30 m, 90 m, 210 m
    private Volume _scalerShadows;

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
        ApplyScalerShadows();
        Transform root = _scanModelRoot != null ? _scanModelRoot : CS_MayaPreviewExport.ModelRoot();
        if (root == null) return;
        Vector3 scale = Vector3.one * (MayaCentimetresToMetres * (_mayaScaler ? MayaScalerFactor : 1f));
        if (root.localScale != scale) root.localScale = scale;
    }

    // On: the preview's own shadow range for the 100x size, above the scene's volumes. Off: the scene's.
    private void ApplyScalerShadows()
    {
        if (_scalerShadows == null)
        {
            if (!_mayaScaler) return;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "MayaScaler Shadows";
            profile.hideFlags = HideFlags.DontSave;
            HDShadowSettings shadow = profile.Add<HDShadowSettings>(false);
            shadow.maxShadowDistance.Override(ScalerShadowDistance);
            shadow.cascadeShadowSplitCount.Override(4);
            shadow.cascadeShadowSplit0.Override(ScalerShadowSplits[0]);
            shadow.cascadeShadowSplit1.Override(ScalerShadowSplits[1]);
            shadow.cascadeShadowSplit2.Override(ScalerShadowSplits[2]);
            _owned.Add(shadow);
            _owned.Add(profile);

            var holder = new GameObject("MayaScaler Shadows");
            holder.AddComponent<CS_MayaPreviewInternal>();
            holder.transform.SetParent(transform, false);
            _scalerShadows = holder.AddComponent<Volume>();
            _scalerShadows.isGlobal = true;
            _scalerShadows.priority = 1000f;
            _scalerShadows.sharedProfile = profile;
        }
        _scalerShadows.enabled = _mayaScaler;
    }
}
