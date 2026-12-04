/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-04 | 初回作成
 * ================================================ */

using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ストリートライトのドローンが地面を照らしている様子を表示するクラス(見た目だけで、照らされたかの判定は変えない)
/// ・ドローンの下のレンズから、照らす円まで広がる光の束
/// ・地面の光の跡。照らされる範囲が分かるように、円の縁を明るくする
/// ・色は、普段は青で、点滅の赤の時は赤。消灯している間は表示しない
/// 光の形は、照らす円の大きさと高さに合わせて作る。マテリアルは、警察の視界の光と同じ(加算の半透明。色と濃さは頂点カラー)
/// 再生中は、床の円盤の見た目を消して、代わりにこの光を表示する(円盤は、編集中に範囲を確かめるために残している)
/// </summary>
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class CS_SecurityLightBeam : MonoBehaviour
{
    // 円を区切る数と、光の束を縦に区切る数
    private const int _segments = 48;
    private const int _beamSteps = 8;

    // 床の光の跡の、内側から外側への輪(半径の割合と、濃さの指定の番号)
    private static readonly float[] _poolRadii = { 0.0f, 0.6f, 0.88f, 0.97f, 1.02f };

    [Header("＝＝＝ 参照 ＝＝＝")]
    [SerializeField]
    private CS_SecurityLight _light = null;

    [SerializeField]
    [Tooltip("赤と青の切り替わりを合わせる、点滅のクラス")]
    private CS_SecurityBlink _blink = null;

    [SerializeField]
    [Tooltip("光が出る所の位置と大きさを合わせる、ドローンのモデル")]
    private Transform _model = null;

    [SerializeField]
    [Tooltip("再生中に消す、床の円盤の見た目")]
    private Renderer _discRenderer = null;

    [Header("＝＝＝ 光が出る所(モデルが元の大きさの時) ＝＝＝")]
    [SerializeField, Min(0f)]
    [Tooltip("モデルの中心から、下のレンズまでの長さ(m)")]
    private float _lensDrop = 0.31f;

    [SerializeField, Min(0f)]
    [Tooltip("レンズの半径(m)")]
    private float _lensRadius = 0.15f;

    [Header("＝＝＝ 色と濃さ ＝＝＝")]
    [SerializeField]
    private Color _normalColor = new Color(0.25f, 0.6f, 1.0f);

    [SerializeField]
    private Color _alertColor = new Color(1.0f, 0.15f, 0.15f);

    [SerializeField, Range(0f, 1f)]
    [Tooltip("光の束の、レンズの近くの濃さ")]
    private float _beamTopAlpha = 0.45f;

    [SerializeField, Range(0f, 1f)]
    [Tooltip("光の束の、地面の近くの濃さ")]
    private float _beamBottomAlpha = 0.07f;

    [SerializeField, Range(0f, 1f)]
    [Tooltip("地面の光の跡の濃さ")]
    private float _poolAlpha = 0.16f;

    [SerializeField, Range(0f, 1f)]
    [Tooltip("地面の光の跡の、縁の濃さ")]
    private float _poolEdgeAlpha = 0.5f;

    private readonly List<Vector3> _vertices = new List<Vector3>();
    private readonly List<Vector3> _normals = new List<Vector3>();
    private readonly List<Color> _colors = new List<Color>();
    private readonly List<Vector2> _softWeights = new List<Vector2>();
    private readonly List<int> _triangles = new List<int>();

    private MeshRenderer _renderer = null;
    private Mesh _mesh = null;

    // 今の形と色を作った時の値(変わった時だけ作り直す)
    private float _builtFloorY = float.MinValue;
    private float _builtDiameter = 0.0f;
    private bool _builtAlert = false;

    private void Awake()
    {
        _renderer = GetComponent<MeshRenderer>();
        _mesh = new Mesh { name = "SecurityLightBeam" };
        _mesh.MarkDynamic();
        GetComponent<MeshFilter>().sharedMesh = _mesh;
        if (_discRenderer != null) _discRenderer.enabled = false;
    }

    private void LateUpdate()
    {
        if (_light == null) return;

        _renderer.enabled = _light.isShining;
        if (!_renderer.enabled) return;

        bool isAlert = _blink != null && _blink.isShowingAlert;
        float floorY = _light.discHeight;
        if (isAlert == _builtAlert && Mathf.Abs(floorY - _builtFloorY) < 0.01f && Mathf.Approximately(_light.diameter, _builtDiameter)) return;

        _builtAlert = isAlert;
        _builtFloorY = floorY;
        _builtDiameter = _light.diameter;
        Rebuild(floorY, _light.diameter * 0.5f, isAlert ? _alertColor : _normalColor);
    }

    private void OnDestroy()
    {
        if (_mesh != null) Destroy(_mesh);
    }

    // 光の形を作り直す(座標は、ライトの位置が原点)
    private void Rebuild(float floorY, float radius, Color color)
    {
        _vertices.Clear();
        _normals.Clear();
        _colors.Clear();
        _softWeights.Clear();
        _triangles.Clear();

        AddBeam(floorY, radius, color);
        AddPool(floorY, radius, color);

        _mesh.Clear();
        _mesh.SetVertices(_vertices);
        _mesh.SetNormals(_normals);
        _mesh.SetColors(_colors);
        _mesh.SetUVs(0, _softWeights);
        _mesh.SetTriangles(_triangles, 0);
        _mesh.RecalculateBounds();
    }

    // レンズから床の円まで広がる、光の束(円すい)を足す。輪郭は、シェーダーでぼかす
    private void AddBeam(float floorY, float radius, Color color)
    {
        float scale = _model != null ? _model.localScale.y : 1.0f;
        float lensY = _model != null ? _model.localPosition.y - _lensDrop * scale : floorY + 3.0f;
        float lensRadius = _lensRadius * scale;
        float height = Mathf.Max(0.1f, lensY - floorY);

        int start = _vertices.Count;
        for (int i = 0; i <= _segments; i++)
        {
            Vector3 direction = GetDirection(i);
            Vector3 normal = (direction * height + Vector3.up * (radius - lensRadius)).normalized;
            for (int k = 0; k <= _beamSteps; k++)
            {
                float rate = (float)k / _beamSteps;
                Vector3 point = direction * Mathf.Lerp(lensRadius, radius, rate);
                point.y = Mathf.Lerp(lensY, floorY, rate);
                AddVertex(point, normal, color, Mathf.Lerp(_beamTopAlpha, _beamBottomAlpha, rate), 1.0f);
            }
        }
        AddGridTriangles(start, _beamSteps + 1);
    }

    // 床の光の跡を足す(中は薄く、縁を明るくして、その外はすぐに消す)
    private void AddPool(float floorY, float radius, Color color)
    {
        float[] alphas = { _poolAlpha, _poolAlpha, _poolAlpha * 1.5f, _poolEdgeAlpha, 0.0f };

        int start = _vertices.Count;
        for (int i = 0; i <= _segments; i++)
        {
            Vector3 direction = GetDirection(i);
            for (int k = 0; k < _poolRadii.Length; k++)
            {
                Vector3 point = direction * (radius * _poolRadii[k]);
                point.y = floorY;
                AddVertex(point, Vector3.up, color, alphas[k], 0.0f);
            }
        }
        AddGridTriangles(start, _poolRadii.Length);
    }

    private static Vector3 GetDirection(int index)
    {
        float angle = (float)index / _segments * Mathf.PI * 2.0f;
        return new Vector3(Mathf.Sin(angle), 0.0f, Mathf.Cos(angle));
    }

    private void AddVertex(Vector3 position, Vector3 normal, Color color, float alpha, float softWeight)
    {
        color.a = alpha;
        _vertices.Add(position);
        _normals.Add(normal);
        _colors.Add(color);
        _softWeights.Add(new Vector2(softWeight, 0.0f));
    }

    // 円周の向き(_segments + 1列)と、rows行に並べて足した頂点を、三角形でつなぐ
    private void AddGridTriangles(int start, int rows)
    {
        for (int c = 0; c < _segments; c++)
        {
            for (int r = 0; r < rows - 1; r++)
            {
                int a = start + c * rows + r;
                int b = a + rows;
                _triangles.Add(a);
                _triangles.Add(a + 1);
                _triangles.Add(b + 1);
                _triangles.Add(a);
                _triangles.Add(b + 1);
                _triangles.Add(b);
            }
        }
    }
}
