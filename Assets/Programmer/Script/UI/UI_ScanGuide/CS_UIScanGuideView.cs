/* ================================================
 * 悪人への道案内(空中の点線)のView
 * ================================================
 * 制作者：吉田京志郎
 * ------------------------------------------------
 * 2026-11-30 | 初回作成(Issue #566。仮の見た目)
 * ================================================ */

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 道案内の点線の View。描画だけを持つ。
/// ・点1つにつき、四角いメッシュ1枚を置く。丸く描くのと、カメラへ向けるのはシェーダー(今は仮の SH_ScanGuideDot)が行う
/// ・壁・建物・プレイヤーの後ろにある点は隠れる(シェーダーが普通に深度を見る)
/// ・点は、シーン直下の「ScanGuideDots」の子に実行時に作って使い回す(Canvasの子にしないので、Canvasの大きさに影響されない)
/// </summary>
public class CS_UIScanGuideView :
    CS_BaseView<CS_UIScanGuidePresenter>
{
    // =========================================================
    // Inspector
    // =========================================================

    [Header("見た目")]
    [Tooltip("点のマテリアル(今は仮の MT_ScanGuideDot = SH_ScanGuideDot。本番の素材ができたら差し替える)")]
    [SerializeField] private Material _material;

    [Tooltip("点の色(悪人の表示と同じ赤系の仮の色)")]
    [SerializeField][ColorUsage(true, true)] private Color _color = new Color(3f, 0.2f, 0.2f, 0.9f);

    [Tooltip("点の大きさ(直径、m)")]
    [SerializeField][Min(0.01f)] private float _size = 0.15f;

    // =========================================================
    // 内部フィールド
    // =========================================================

    private static readonly int s_colorId = Shader.PropertyToID("_Color");
    private static readonly int s_sizeId = Shader.PropertyToID("_Size");

    private Transform _root;                          // 点を置く場所(シーン直下)
    private Mesh _mesh;                               // 点1つ分の四角
    private MaterialPropertyBlock _propertyBlock;     // 色と大きさを渡す(共有マテリアルを書き換えないため)
    private readonly List<MeshRenderer> _dots = new List<MeshRenderer>();

    // =========================================================
    // 初期化
    // =========================================================

    private void Awake()
    {
        _root = new GameObject("ScanGuideDots").transform;
        _propertyBlock = new MaterialPropertyBlock();
        _mesh = CreateQuad();
    }

    private void OnDestroy()
    {
        if (_root != null) Destroy(_root.gameObject);
        if (_mesh != null) Destroy(_mesh);
    }

    // =========================================================
    // 表示
    // =========================================================

    /// <summary>指定した位置に点を出す(余った点は消す)</summary>
    public void Show(IReadOnlyList<Vector3> worldPositions)
    {
        if (_root == null) return;

        while (_dots.Count < worldPositions.Count) _dots.Add(CreateDot(_dots.Count));

        _propertyBlock.SetColor(s_colorId, _color);
        _propertyBlock.SetFloat(s_sizeId, _size);
        for (int i = 0; i < _dots.Count; i++)
        {
            bool isVisible = i < worldPositions.Count;
            _dots[i].enabled = isVisible;
            if (!isVisible) continue;

            _dots[i].transform.position = worldPositions[i];
            _dots[i].SetPropertyBlock(_propertyBlock);   // Inspectorで色・大きさを変えたら、次の更新で反映される
        }
    }

    /// <summary>すべての点を消す</summary>
    public void Clear()
    {
        foreach (MeshRenderer dot in _dots)
        {
            if (dot != null) dot.enabled = false;
        }
    }

    private MeshRenderer CreateDot(int index)
    {
        GameObject dotObject = new GameObject($"ScanGuideDot{index}");
        dotObject.transform.SetParent(_root, false);
        dotObject.AddComponent<MeshFilter>().sharedMesh = _mesh;

        MeshRenderer dot = dotObject.AddComponent<MeshRenderer>();
        dot.sharedMaterial = _material;
        dot.shadowCastingMode = ShadowCastingMode.Off;
        dot.receiveShadows = false;
        dot.enabled = false;
        return dot;
    }

    // 1辺1の四角(中心が原点)。カメラへ向ける向きはシェーダーが決めるので、境界は立方体にする
    private static Mesh CreateQuad()
    {
        Mesh mesh = new Mesh { name = "ScanGuideQuad" };
        mesh.vertices = new[]
        {
            new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f),
            new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f),
        };
        mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
        mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one);
        return mesh;
    }
}
