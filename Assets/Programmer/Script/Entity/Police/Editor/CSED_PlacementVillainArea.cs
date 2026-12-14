/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-14 | 初回作成
 * ================================================ */

using UnityEditor;
using UnityEngine;

/// <summary>
/// 配置ツールの、区域(生活・エネルギー・インフラ)の扱い。区域の分け方は、ゲームと同じ CS_CrimeAreaLayout(中心からの扇形)を使う
/// 区域の番号は、1=生活区域 / 2=エネルギー区域 / 3=インフラ区域(0は、区域が分からない)
/// </summary>
public static class CSED_PlacementVillainArea
{
    public const int count = 3;

    private static readonly string[] _names = { "区域なし", "生活区域", "エネルギー区域", "インフラ区域" };

    public static string GetName(int area)
    {
        return _names[Mathf.Clamp(area, 0, count)];
    }

    /// <summary>
    /// 区域の名前を、番号の順(1から)に並べて返すメソッド(選択欄に使う)
    /// </summary>
    public static string[] GetChoiceNames()
    {
        return new[] { _names[1], _names[2], _names[3] };
    }

    /// <summary>
    /// 犯罪完遂エリアの番号を返すメソッド(無ければ0)
    /// </summary>
    public static int GetNumber(CS_CrimeArea area)
    {
        if (area == null) return 0;

        switch (area.areaType)
        {
            case CSE_CrimeAreaType.Downtown: return 1;
            case CSE_CrimeAreaType.Energy: return 2;
            case CSE_CrimeAreaType.Infrastructure: return 3;
            default: return 0;
        }
    }

    /// <summary>
    /// ワールドの位置が入る区域の番号を返すメソッド(区域分けが無ければ0)
    /// </summary>
    public static int GetArea(Vector3 world)
    {
        CS_CrimeAreaLayout layout = CS_CrimeAreaLayout.FindForEditor();
        return layout != null ? GetNumber(layout.GetArea(world)) : 0;
    }

    /// <summary>
    /// 区域の境界線(中心から伸びる線)と、区域ごとのラベルをSceneビューに描くメソッド
    /// </summary>
    /// <param name="colors">区域の番号ごとの色</param>
    /// <param name="getLabel">区域の番号から、ラベルの文を作る</param>
    public static void DrawBorders(Color[] colors, System.Func<int, string> getLabel)
    {
        CS_CrimeAreaLayout layout = CS_CrimeAreaLayout.FindForEditor();
        if (layout == null) return;

        Vector3 center = layout.transform.position + Vector3.up * 2.0f;
        float radius = layout.displayRadius;
        foreach (CS_CrimeAreaLayout.Sector sector in layout.sectors)
        {
            int area = GetNumber(sector.area);
            float start = sector.startAngle;
            Handles.color = colors[area];
            Handles.DrawAAPolyLine(4.0f, center, center + CS_CrimeAreaLayout.GetDirection(start) * radius);

            // ラベルは、次の扇形の始まりまでの、真ん中の向きに置く
            float sweep = 360.0f;
            foreach (CS_CrimeAreaLayout.Sector other in layout.sectors)
            {
                float difference = Mathf.Repeat(other.startAngle - start, 360.0f);
                if (difference > 0.0f) sweep = Mathf.Min(sweep, difference);
            }
            Vector3 position = center + CS_CrimeAreaLayout.GetDirection(start + sweep * 0.5f) * (radius * 0.5f) + Vector3.up * 12.0f;
            Handles.Label(position, getLabel(area), EditorStyles.boldLabel);
        }
    }
}
