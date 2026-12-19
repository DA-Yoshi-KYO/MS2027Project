using System;
using System.Collections.Generic;
using UnityEngine;

/*
 * 指定したモーションの間、このオブジェクト(ポイント)が通る道にポリライン(線)を出す
 * 出すタイミング・形の作り方・プレハブの反映は CS_MotionTrailBase と同じ(メモはそちら)
 *
 * 制作者：吉本竜
 */

// ========================================
/*
 * メモ
 * ・ポリラインを出したい位置に置いたポイント(空のオブジェクト)に付ける
 *   Line Renderer も一緒に付くので、線の太さ・色・マテリアルはそちらで変える
 * ・Line Renderer の頭(0)が今のポイント、尾(1)が一番古い所。Width の Curve / Color の Gradient もこの向き
 * ・消え方: 止めてから「消えるまでの時間」で、マテリアルの _Dissolve を 0 → 1 にする(SH_Polyline ならノイズでぼろぼろに崩れて消える)
 *   崩れ方の模様・尾から崩す量・縁の色は、マテリアル(SH_Polyline)の Dissolve の項目で変える
 *   _Dissolve はこの線(Line Renderer)にだけ入れるので、同じマテリアルを使う他の線には影響しない
 * ・プレハブの変更を実行中に反映する時は、Line Renderer の見た目も写す
 * ・Line Renderer にマテリアルが入っていない時は、白い線(HDRP/Unlit)で出す
 */
// ========================================

[RequireComponent(typeof(LineRenderer))]
public class CS_PolylineEmitter : CS_MotionTrailBase
{
    private readonly List<float> _frames = new List<float>();
    private Vector3[] _positions = new Vector3[64];
    private LineRenderer _line;
    private MaterialPropertyBlock _block;
    private float _appliedDissolve = -1.0f;

    private static readonly int s_dissolveId = Shader.PropertyToID("_Dissolve");

    protected override string GuiTag => "Polyline";

    // Add Component した時の Line Renderer の初期設定
    private void Reset()
    {
        LineRenderer line = GetComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.positionCount = 0;
        line.widthMultiplier = 0.2f;
        line.widthCurve = new AnimationCurve(new Keyframe(0.0f, 1.0f), new Keyframe(1.0f, 0.0f));
        line.numCapVertices = 2;
        line.numCornerVertices = 2;
        line.alignment = LineAlignment.View;
        line.textureMode = LineTextureMode.Stretch;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        Gradient gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(Color.white, 0.0f), new GradientColorKey(Color.white, 1.0f) },
            new[] { new GradientAlphaKey(1.0f, 0.0f), new GradientAlphaKey(0.0f, 1.0f) });
        line.colorGradient = gradient;
        line.sharedMaterial = null; // 標準の線のマテリアルは HDRP では出ないので空にする(再生中は白い線になる)
    }

    protected override void Awake()
    {
        _line = GetComponent<LineRenderer>();
        _line.useWorldSpace = true;
        _line.positionCount = 0;

        Material mat = _line.sharedMaterial;
        if (mat == null || mat.shader == null || mat.shader.name.StartsWith("Legacy Shaders/", StringComparison.Ordinal))
        {
            Shader shader = Shader.Find("HDRP/Unlit");
            if (shader != null) _line.sharedMaterial = new Material(shader) { name = "Polyline_Default" };
        }

        base.Awake();
    }

    // 頭(今のフレーム) → 尾 の順に Line Renderer に入れる
    protected override void Draw()
    {
        GetStrokeFrames(_frames);
        int count = _frames.Count;
        if (count < 2)
        {
            _line.positionCount = 0;
        }
        else
        {
            if (_positions.Length < count) _positions = new Vector3[Mathf.NextPowerOfTwo(count)];
            for (int i = 0; i < count; i++) _positions[i] = StrokePoint(_frames[i], Vector3.zero);
            _line.positionCount = count;
            _line.SetPositions(_positions); // positionCount より後ろは使われない
        }
        ApplyDissolve();
    }

    // 崩れ具合を、この線(Line Renderer)のマテリアルにだけ入れる
    private void ApplyDissolve()
    {
        if (Mathf.Approximately(Dissolve, _appliedDissolve)) return;
        _appliedDissolve = Dissolve;
        if (_block == null) _block = new MaterialPropertyBlock();
        _line.GetPropertyBlock(_block);
        _block.SetFloat(s_dissolveId, Dissolve);
        _line.SetPropertyBlock(_block);
    }

#if UNITY_EDITOR
    private int _syncDirtyLine = -1;

    // Line Renderer の見た目だけ写す(線の点は写さない)
    protected override void SyncLook(CS_MotionTrailBase source, bool reset)
    {
        if (reset) _syncDirtyLine = -1;
        LineRenderer src = source.GetComponent<LineRenderer>();
        if (src == null || !ConsumeDirty(src, ref _syncDirtyLine)) return;

        _line.enabled = src.enabled;
        if (src.sharedMaterial != null) _line.sharedMaterials = src.sharedMaterials;
        _line.widthMultiplier = src.widthMultiplier;
        _line.widthCurve = src.widthCurve;
        _line.colorGradient = src.colorGradient;
        _line.numCornerVertices = src.numCornerVertices;
        _line.numCapVertices = src.numCapVertices;
        _line.alignment = src.alignment;
        _line.textureMode = src.textureMode;
        _line.textureScale = src.textureScale;
        _line.shadowCastingMode = src.shadowCastingMode;
        _line.receiveShadows = src.receiveShadows;
        _line.sortingOrder = src.sortingOrder;
    }
#endif
}
