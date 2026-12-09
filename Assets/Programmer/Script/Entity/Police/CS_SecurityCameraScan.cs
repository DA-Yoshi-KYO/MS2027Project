/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-06 | 初回作成
 * ================================================ */

using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 防犯カメラの視線が、動かせる範囲(扇形)を塗りつぶすように動く経路を作るクラス
/// ・視線の円が範囲からはみ出さないように、横に往復する列を、手前から奥へ並べる
/// ・奥まで行ったら、列と列の間を通って手前へ戻り、最後は最初へ戻る(閉じた経路)
/// 経路は、カメラの位置・向き・範囲・円の大きさだけで決まるので、どのマシンでも同じになる
/// </summary>
public static class CS_SecurityCameraScan
{
    // 列と列の間隔を、円の直径の何倍にするか(1より小さいと、円が重なって、隙間なく塗れる)
    private const float _rowSpacingRate = 0.85f;

    // 列を置ける奥行きを探す時の刻み(m)と、横の端を探す二分探索の回数
    private const float _depthStep = 0.1f;
    private const int _searchCount = 20;

    // この角度(度)以上は、範囲を全周とみなす(扇形の縁を考えない)
    private const float _fullAngle = 359.0f;

    /// <summary>
    /// 範囲を塗りつぶす経路(ワールド座標の点を順に結んだ線。最後の点は最初の点と同じ)を作るメソッド
    /// 範囲を作れなければ、空の経路を返す
    /// </summary>
    /// <param name="origin">カメラの位置(経路の高さもこの高さ)</param>
    /// <param name="forward">カメラの正面(水平にして使う)</param>
    /// <param name="radius">視線を動かせる、水平の距離(m)</param>
    /// <param name="angle">視線を動かせる、正面を中心にした左右の角度(度)</param>
    /// <param name="diameter">視線の円の直径(m)</param>
    public static List<Vector3> Build(Vector3 origin, Vector3 forward, float radius, float angle, float diameter)
    {
        List<Vector3> path = new List<Vector3>();
        forward.y = 0.0f;
        if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
        forward.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, forward);

        // 円が範囲からはみ出さない位置に置く。置ける所が無いほど狭い時は、円の大きさを無視して範囲の中全体を使う
        float inset = diameter * 0.5f;
        if (!TryFindDepthRange(radius, angle, inset, out float nearest, out float farthest))
        {
            inset = 0.0f;
            if (!TryFindDepthRange(radius, angle, inset, out nearest, out farthest)) return path;
        }

        List<float> depths = GetRowDepths(nearest, farthest, diameter);
        float side = -1.0f;
        foreach (float depth in depths)
        {
            if (!IsInside(0.0f, depth, radius, angle, inset)) continue;

            float half = GetHalfWidth(depth, radius, angle, inset);
            path.Add(origin + right * (side * half) + forward * depth);
            if (half > 0.001f) path.Add(origin + right * (-side * half) + forward * depth);
            side = -side;
        }

        if (path.Count > 1) path.Add(path[0]);
        return path;
    }

    // 列の奥行きを、手前から奥へ並べ、続けて、奥から手前へ戻る(列と列の間を通る)順に並べる
    private static List<float> GetRowDepths(float nearest, float farthest, float diameter)
    {
        float span = Mathf.Max(0.0f, farthest - nearest);
        int rowCount = Mathf.Max(1, Mathf.CeilToInt(span / (diameter * _rowSpacingRate)) + 1);
        float spacing = rowCount > 1 ? span / (rowCount - 1) : 0.0f;

        List<float> depths = new List<float>();
        for (int i = 0; i < rowCount; i++) depths.Add(nearest + spacing * i);
        for (int i = rowCount - 2; i >= 0; i--) depths.Add(nearest + spacing * (i + 0.5f));
        return depths;
    }

    // 正面から奥行きdepthの位置で、円の中心を置ける、横(片側)の限界を求める(二分探索)
    private static float GetHalfWidth(float depth, float radius, float angle, float inset)
    {
        float low = 0.0f;
        float high = radius;
        if (IsInside(high, depth, radius, angle, inset)) return high;

        for (int i = 0; i < _searchCount; i++)
        {
            float middle = (low + high) * 0.5f;
            if (IsInside(middle, depth, radius, angle, inset)) low = middle;
            else high = middle;
        }
        return low;
    }

    // 正面の線の上で、円の中心を置ける、一番手前と一番奥の奥行きを探す
    private static bool TryFindDepthRange(float radius, float angle, float inset, out float nearest, out float farthest)
    {
        nearest = 0.0f;
        farthest = 0.0f;
        bool found = false;
        for (float depth = -radius; depth <= radius; depth += _depthStep)
        {
            if (!IsInside(0.0f, depth, radius, angle, inset)) continue;

            if (!found) nearest = depth;
            farthest = depth;
            found = true;
        }
        return found;
    }

    // 円の中心(横x・奥行きdepth。カメラが原点)を置いても、円が範囲(距離と扇形の角度)からはみ出さないか
    private static bool IsInside(float x, float depth, float radius, float angle, float inset)
    {
        float distance = Mathf.Sqrt(x * x + depth * depth);
        if (distance > radius - inset) return false;
        if (angle >= _fullAngle) return distance >= inset;

        // 扇形の縁までの距離が、円の半径以上あること(縁より外側にいる時は、範囲の外)
        float margin = angle * 0.5f - Mathf.Atan2(Mathf.Abs(x), depth) * Mathf.Rad2Deg;
        if (margin < 0.0f) return false;

        float edgeDistance = margin >= 90.0f ? distance : distance * Mathf.Sin(margin * Mathf.Deg2Rad);
        return edgeDistance >= inset;
    }
}
