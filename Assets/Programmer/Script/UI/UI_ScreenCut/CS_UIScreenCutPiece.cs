/* ================================================
 *
 * ================================================
 * 制作者：吉田京志郎
 * ------------------------------------------------
 * 2026-12-13 | 初回作成
 * ================================================ */

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 画面を2つに切る表示(ScreenCut)の、切れた絵の片方。
///
/// ・画面いっぱいの四角を線で切り、片側だけを描く(絵の位置は画面と同じなので、動かさなければ元の画面と同じに見える)
/// ・動かすのはCS_UIScreenCutView
/// </summary>
[RequireComponent(typeof(CanvasRenderer))]
public class CS_UIScreenCutPiece : MaskableGraphic
{
    private Texture _picture;
    private Vector2 _point;     // 切る線が通る点(四角の真ん中を(0,0)とした位置)
    private Vector2 _normal;    // 描く側を向く向き
    private readonly List<Vector2> _corners = new List<Vector2>();

    public override Texture mainTexture => _picture != null ? _picture : s_WhiteTexture;

    /// <summary>
    /// 絵と、切る線を決める(normalの側だけを描く)
    /// </summary>
    public void SetPicture(Texture picture, Vector2 point, Vector2 normal)
    {
        _picture = picture;
        _point = point;
        _normal = normal;
        SetAllDirty();
    }

    /// <summary>
    /// 絵を放す(使う側が絵を消す前に呼ぶ)
    /// </summary>
    public void ClearPicture()
    {
        _picture = null;
        SetAllDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vertexHelper)
    {
        vertexHelper.Clear();
        if (_picture == null) return;

        Rect rect = GetPixelAdjustedRect();
        BuildCorners(rect);
        foreach (Vector2 corner in _corners)
        {
            Vector2 uv = new Vector2((corner.x - rect.xMin) / rect.width, (corner.y - rect.yMin) / rect.height);
            vertexHelper.AddVert(corner, color, uv);
        }
        for (int i = 2; i < _corners.Count; i++) vertexHelper.AddTriangle(0, i - 1, i);
    }

    // 四角を線で切った、normalの側の形の角を求める
    private void BuildCorners(Rect rect)
    {
        _corners.Clear();
        Vector2[] source =
        {
            new Vector2(rect.xMin, rect.yMin), new Vector2(rect.xMin, rect.yMax),
            new Vector2(rect.xMax, rect.yMax), new Vector2(rect.xMax, rect.yMin),
        };
        for (int i = 0; i < source.Length; i++)
        {
            Vector2 current = source[i];
            Vector2 next = source[(i + 1) % source.Length];
            float currentSide = Vector2.Dot(current - rect.center - _point, _normal);
            float nextSide = Vector2.Dot(next - rect.center - _point, _normal);

            if (currentSide >= 0f) _corners.Add(current);
            if (currentSide >= 0f != nextSide >= 0f) _corners.Add(Vector2.Lerp(current, next, currentSide / (currentSide - nextSide)));
        }
    }
}
