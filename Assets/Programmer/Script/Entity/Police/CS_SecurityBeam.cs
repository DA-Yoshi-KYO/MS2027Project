/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-04 | 初回作成
 * 2026-12-04 | 防犯カメラの斜めの光でも使えるようにし、名前をCS_SecurityLightBeamから変えた
 * ================================================ */

using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 防犯装置(ストリートライト・防犯カメラ)が地面を照らしている様子を表示するクラス(見た目だけで、見つけたかの判定は変えない)
/// ・光が出る所から、照らす円まで広がる光の束(真下でなく、斜めに照らす時も使える)
/// ・地面の光の跡。照らされる範囲が分かるように、円の縁を明るくする
/// ・色は、普段は青で、点滅の赤の時は赤。光を表示しない間(消灯中など)は消す
/// 形に必要な値は、親の防犯装置(ISecurityBeamSource)から受け取る。マテリアルは、警察の視界の光と同じ(加算の半透明。色と濃さは頂点カラー)
/// </summary>
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class CS_SecurityBeam : MonoBehaviour
{
    // 円を区切る数と、光の束を縦に区切る数
    private const int _segments = 48;
    private const int _beamSteps = 8;

    // 床の光の跡の、内側から外側への輪(半径の割合)
    private static readonly float[] _poolRadii = { 0.0f, 0.6f, 0.88f, 0.97f, 1.02f };

    // この距離(m)より動いたら、形を作り直す
    private const float _rebuildDistance = 0.01f;

    [Header("＝＝＝ 参照 ＝＝＝")]
    [SerializeField]
    [Tooltip("赤と青の切り替わりを合わせる、点滅のクラス")]
    private CS_SecurityBlink _blink = null;

    [SerializeField]
    [Tooltip("再生中に消す、床の円盤の見た目(無ければ空)")]
    private Renderer _discRenderer = null;

    [Header("＝＝＝ 色と濃さ ＝＝＝")]
    [SerializeField]
    private Color _normalColor = new Color(0.25f, 0.6f, 1.0f);

    [SerializeField]
    private Color _alertColor = new Color(1.0f, 0.15f, 0.15f);

    [SerializeField, Range(0f, 1f)]
    [Tooltip("光の束の、光が出る所の近くの濃さ")]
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

    private ISecurityBeamSource _source = null;
    private MeshRenderer _renderer = null;
    private Mesh _mesh = null;

    // 今の形と色を作った時の値(変わった時だけ作り直す。座標は、このオブジェクト基準)
    private Vector3 _builtLens = Vector3.positiveInfinity;
    private Vector3 _builtCenter = Vector3.positiveInfinity;
    private float _builtDiameter = 0.0f;
    private bool _builtAlert = false;

    private void Awake()
    {
        _source = GetComponentInParent<ISecurityBeamSource>();
        _renderer = GetComponent<MeshRenderer>();
        _mesh = new Mesh { name = "SecurityBeam" };
        _mesh.MarkDynamic();
        GetComponent<MeshFilter>().sharedMesh = _mesh;
        if (_discRenderer != null) _discRenderer.enabled = false;
    }

    private void LateUpdate()
    {
        _renderer.enabled = _source != null && _source.isShining;
        if (!_renderer.enabled) return;

        bool isAlert = _blink != null && _blink.isShowingAlert;
        Vector3 lens = transform.InverseTransformPoint(_source.beamLensPosition);
        Vector3 center = transform.InverseTransformPoint(_source.beamFloorCenter);
        float diameter = _source.beamDiameter;
        float limit = _rebuildDistance * _rebuildDistance;
        if (isAlert == _builtAlert && Mathf.Approximately(diameter, _builtDiameter)
            && (lens - _builtLens).sqrMagnitude < limit && (center - _builtCenter).sqrMagnitude < limit) return;

        _builtAlert = isAlert;
        _builtLens = lens;
        _builtCenter = center;
        _builtDiameter = diameter;
        Rebuild(isAlert ? _alertColor : _normalColor);
    }

    private void OnDestroy()
    {
        if (_mesh != null) Destroy(_mesh);
    }

    // 光の形を作り直す
    private void Rebuild(Color color)
    {
        _vertices.Clear();
        _normals.Clear();
        _colors.Clear();
        _softWeights.Clear();
        _triangles.Clear();

        AddBeam(color);
        AddPool(color);

        _mesh.Clear();
        _mesh.SetVertices(_vertices);
        _mesh.SetNormals(_normals);
        _mesh.SetColors(_colors);
        _mesh.SetUVs(0, _softWeights);
        _mesh.SetTriangles(_triangles, 0);
        _mesh.RecalculateBounds();
    }

    // 光が出る所から床の円まで広がる、光の束(円すい)を足す。輪郭は、シェーダーでぼかす
    private void AddBeam(Color color)
    {
        float radius = _source.beamDiameter * 0.5f;
        float lensRadius = _source.beamLensRadius;
        Vector3 lens = _source.beamLensPosition;
        Vector3 center = _source.beamFloorCenter;

        int start = _vertices.Count;
        for (int i = 0; i <= _segments; i++)
        {
            Vector3 direction = GetDirection(i);
            Vector3 top = lens + direction * lensRadius;
            Vector3 bottom = center + direction * radius;

            // 面の向き: 円の接線と、束に沿った向きの、両方に直角な向き
            Vector3 tangent = Vector3.Cross(Vector3.up, direction);
            Vector3 normal = Vector3.Cross(tangent, bottom - top).normalized;
            if (Vector3.Dot(normal, direction) < 0.0f) normal = -normal;

            for (int k = 0; k <= _beamSteps; k++)
            {
                float rate = (float)k / _beamSteps;
                AddVertex(Vector3.Lerp(top, bottom, rate), normal, color, Mathf.Lerp(_beamTopAlpha, _beamBottomAlpha, rate), 1.0f);
            }
        }
        AddGridTriangles(start, _beamSteps + 1);
    }

    // 床の光の跡を足す(中は薄く、縁を明るくして、その外はすぐに消す)
    private void AddPool(Color color)
    {
        float[] alphas = { _poolAlpha, _poolAlpha, _poolAlpha * 1.5f, _poolEdgeAlpha, 0.0f };
        float radius = _source.beamDiameter * 0.5f;
        Vector3 center = _source.beamFloorCenter;

        int start = _vertices.Count;
        for (int i = 0; i <= _segments; i++)
        {
            Vector3 direction = GetDirection(i);
            for (int k = 0; k < _poolRadii.Length; k++)
            {
                AddVertex(center + direction * (radius * _poolRadii[k]), Vector3.up, color, alphas[k], 0.0f);
            }
        }
        AddGridTriangles(start, _poolRadii.Length);
    }

    private static Vector3 GetDirection(int index)
    {
        float angle = (float)index / _segments * Mathf.PI * 2.0f;
        return new Vector3(Mathf.Sin(angle), 0.0f, Mathf.Cos(angle));
    }

    // 頂点を足す(位置と面の向きはワールドで受け取り、このオブジェクト基準にして入れる)
    private void AddVertex(Vector3 position, Vector3 normal, Color color, float alpha, float softWeight)
    {
        color.a = alpha;
        _vertices.Add(transform.InverseTransformPoint(position));
        _normals.Add(transform.InverseTransformDirection(normal));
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
