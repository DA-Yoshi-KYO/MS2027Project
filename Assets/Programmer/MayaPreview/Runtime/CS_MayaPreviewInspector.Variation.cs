using System.Collections.Generic;
using System.IO;
using UnityEngine;

/*
+=====================================
 File   : CS_MayaPreviewInspector.Variation
 Summary: "カラーバリエーション" in the Material panel (Maya materials only), under "マスクで塗り分け":
          colour variations of the material (CS_MayaPreviewMaterialLibrary.Variation).
          - The title bar opens / closes the group (kept in PlayerPrefs).
          - + adds a row (name, colour, mask picture, which colour of the mask). It starts from the picked
            row's mask, so the next colour of the same part is one click; - removes the picked row.
          - A click on a row shows that variation on the model and its settings below; "元の色" shows the
            material as it is. Rows with the same name are one variation (changed together).
          - The colours used in the mask are chips, like "マスクで塗り分け": a click picks that part.
          - Every change is one undo step (the material's whole state). Which row is shown is not saved.
 History: 2026/12/10 New
=====================================+
*/
public partial class CS_MayaPreviewInspector
{
    private const string VariationOpenKey = "MayaPreview.Material.VariationOpen";
    private static readonly Color[] VariationStartColors =
    {
        new Color(0.85f, 0.15f, 0.20f), new Color(0.20f, 0.45f, 0.90f), new Color(0.20f, 0.70f, 0.35f),
        new Color(0.95f, 0.75f, 0.15f), new Color(0.60f, 0.30f, 0.85f), new Color(0.12f, 0.12f, 0.14f),
        new Color(0.95f, 0.95f, 0.95f), new Color(1.00f, 0.50f, 0.10f)
    };

    private int _variationOpen = -1;                // -1 = not read from PlayerPrefs yet
    private float _variationChipWidth = 280f;       // width of the colour chips line (last repaint)

    private bool VariationOpen
    {
        get
        {
            if (_variationOpen < 0) _variationOpen = PlayerPrefs.GetInt(VariationOpenKey, 1);
            return _variationOpen != 0;
        }
        set
        {
            _variationOpen = value ? 1 : 0;
            PlayerPrefs.SetInt(VariationOpenKey, _variationOpen);
        }
    }


    // =========================================================
    // Section
    // =========================================================

    private void DrawVariationSection(MaterialSlot active, CS_MayaPreviewMaterialLibrary library)
    {
        GUILayout.Space(6);
        string scope = _fieldScope;
        _fieldScope = "Variation." + active.key + ".";
        CS_MayaPreviewUndo.WatchMayaMaterial(library, active.key, "Color variation " + active.name, () => DrawVariationContents(active, library));
        _fieldScope = scope;
    }

    private void DrawVariationContents(MaterialSlot active, CS_MayaPreviewMaterialLibrary library)
    {
        string key = active.key;
        int count = library.VariationCount(key);
        int shown = library.ShownVariation(key);
        if (!DrawVariationBar(count, shown >= 0 ? library.VariationName(key, shown) : null)) return;

        // + and -
        GUILayout.BeginHorizontal(GUILayout.Height(RowHeight + 4));
        GUILayout.Space(8);
        GUILayout.Label(count > 0 ? "クリックした行をモデルに表示" : "", _dim);
        GUILayout.FlexibleSpace();
        bool enabled = GUI.enabled;
        GUI.enabled = enabled && count < CS_MayaPreviewMaterialLibrary.MaxVariations;
        if (GUILayout.Button(new GUIContent("+", "カラバリを足す（名前・色・マスク画像・マスクのどの色の所か）"), _button,
                GUILayout.Width(28), GUILayout.Height(RowHeight + 2)))
            AddVariation(active, library);
        GUI.enabled = enabled && count > 0;
        if (GUILayout.Button(new GUIContent("-", "選んでいる行を外す（元の色を選んでいる時は最後の行）"), _button,
                GUILayout.Width(28), GUILayout.Height(RowHeight + 2)))
            RemoveVariation(active, library);
        GUI.enabled = enabled;
        GUILayout.Space(6);
        GUILayout.EndHorizontal();
        string tip = GUI.tooltip;
        if (!string.IsNullOrEmpty(tip)) _tooltip = tip;

        // count / shown stay as they were at the top for this event: + / - show their row from the next frame
        // (the same controls as in the layout pass).
        if (count == 0)
        {
            Note("+ で色違いを足します。マスク画像の選んだ色の所だけ色が替わり、書き出すと「元のマテリアル名_カラバリ名」のマテリアルも作ります。");
            return;
        }

        GUILayout.Space(2);
        DrawVariationRow(library, key, -1, shown);
        for (int i = 0; i < count; i++) DrawVariationRow(library, key, i, shown);
        GUILayout.Space(2);

        if (shown >= 0) DrawVariationSettings(library, key, shown);
        string problem = library.VariationProblem(key);
        if (problem != null) Warning(problem);
    }

    // The title bar (opens / closes). Returns whether it is open.
    private bool DrawVariationBar(int count, string shownName)
    {
        GUILayout.Space(3);
        Rect bar = GUILayoutUtility.GetRect(10, 21, GUILayout.ExpandWidth(true));
        bool open = VariationOpen;
        if (GUI.Button(bar, GUIContent.none, GUIStyle.none))
        {
            open = !open;
            VariationOpen = open;
            GUI.FocusControl(null);
        }
        Fill(bar, SectionColor);
        Fill(new Rect(bar.x, bar.y, bar.width, 1), BorderColor);
        if (bar.Contains(Event.current.mousePosition))
        {
            Fill(bar, HoverColor);
            _tooltip = "クリックで開く / 閉じる。マスクの色の所だけ色を替えた色違い（書き出すと別のマテリアルになる）";
        }
        DrawTinted(new Rect(bar.x + 6, bar.y + 6, 9, 9), open ? CS_MayaPreviewIcons.ArrowDown : CS_MayaPreviewIcons.ArrowRight, DimColor);
        GUI.Label(new Rect(bar.x + 20, bar.y, bar.width - 120, bar.height), "カラーバリエーション", _section);
        string right = (shownName != null ? "表示中: " + shownName + "   " : "") + (count > 0 ? count + " 件" : "");
        GUI.Label(new Rect(bar.x + 150, bar.y, bar.width - 158, bar.height), Fit(right, _smallRight, bar.width - 158), _smallRight);
        if (open) GUILayout.Space(3);
        return open;
    }


    // =========================================================
    // Rows: 元の色 + one per variation row
    // =========================================================

    private void DrawVariationRow(CS_MayaPreviewMaterialLibrary library, string key, int index, int shown)
    {
        bool on = shown == index;
        bool together = !on && index >= 0 && shown >= 0 && library.SameVariation(key, index, shown);   // same name: changed with it
        Event e = Event.current;
        Rect row = GUILayoutUtility.GetRect(10, RowHeight + 2, GUILayout.ExpandWidth(true));
        if (on) Fill(row, SelectColor);
        else if (together) Fill(row, new Color(SelectColor.r, SelectColor.g, SelectColor.b, 0.45f));
        else if (row.Contains(e.mousePosition)) Fill(row, HoverColor);

        // The new colour (元の色: a dash)
        float x = row.x + 10f;
        var swatch = new Rect(x, row.y + 4, 22, row.height - 8);
        if (e.type == EventType.Repaint)
        {
            Fill(swatch, BorderColor);
            var inner = new Rect(swatch.x + 1, swatch.y + 1, swatch.width - 2, swatch.height - 2);
            if (index < 0)
            {
                Fill(inner, FieldColor);
                Fill(new Rect(inner.x + 2, inner.center.y - 0.5f, inner.width - 4, 1), DimColor);
            }
            else Fill(inner, library.VariationColor(key, index));
        }
        x += 30f;

        // Right end: the colour of the mask it changes and its share of the mask
        float right = row.xMax - 8f;
        Vector2 mouse = e.mousePosition;
        if (index >= 0)
        {
            string share = ShareText(library.VariationShare(key, index));
            if (share != null)
            {
                var shareRect = new Rect(right - 40f, row.y, 40f, row.height);
                GUI.Label(shareRect, share, _dimRight);
                if (shareRect.Contains(mouse)) _tooltip = "マスクの中で色が替わる所の割合";
                right -= 44f;
            }
            Color maskColor = library.VariationMaskColor(key, index);
            var chip = new Rect(right - 12f, row.y + (row.height - 12f) * 0.5f, 12f, 12f);
            Fill(chip, BorderColor);
            Fill(new Rect(chip.x + 1, chip.y + 1, 10, 10), maskColor);
            if (chip.Contains(mouse)) _tooltip = "替える所: マスクの #" + ColorUtility.ToHtmlStringRGB(maskColor) + " の所";
            right -= 18f;
        }

        // Name and mask file
        string title = index < 0 ? "元の色" : library.VariationName(key, index);
        float nameWidth = Mathf.Min(_row.CalcSize(new GUIContent(title)).x + 10f, Mathf.Max(20f, (right - x) * 0.5f));
        GUI.Label(new Rect(x, row.y, nameWidth, row.height), Fit(title, _row, nameWidth - 4f), _row);
        string mask = index < 0 ? "" : library.VariationMask(key, index);
        string file = index < 0 ? "" : mask.Length > 0 ? Path.GetFileName(mask) : "マスク画像なし";
        GUI.Label(new Rect(x + nameWidth, row.y, Mathf.Max(0f, right - x - nameWidth), row.height),
            Fit(file, _dim, Mathf.Max(0f, right - x - nameWidth - 4f)), on ? _row : _dim);

        if (e.type == EventType.MouseDown && e.button == 0 && row.Contains(mouse))
        {
            if (!on) PickVariation(library, key, index);
            e.Use();
        }
        if (row.Contains(mouse) && string.IsNullOrEmpty(_tooltip))
            _tooltip = index < 0 ? "クリックで元の色に戻して見る"
                : "クリックでこのカラバリをモデルに表示して、下で編集" + (together ? "（同じ名前なので一緒に替わっています）" : "")
                  + (mask.Length > 0 ? "  " + mask : "");
        GUILayout.Space(1);
    }

    private void PickVariation(CS_MayaPreviewMaterialLibrary library, string key, int index)
    {
        library.ShowVariation(key, index);
        ClearFields();
        GUI.FocusControl(null);
    }


    // =========================================================
    // Settings of the picked row
    // =========================================================

    private void DrawVariationSettings(CS_MayaPreviewMaterialLibrary library, string key, int index)
    {
        string id = "v" + index + ".";
        GUILayout.Space(2);

        BeginRow("名前", "書き出すマテリアルの名前の後ろに付きます（例: MT_..._Red）。同じ名前の行は1つのカラバリになります");
        string name = library.VariationName(key, index);
        string typed = TextBox(id + "name", name, 0);
        EndRow();
        if (typed != name && typed.Trim().Length > 0) library.SetVariationName(key, index, typed);

        Color color = library.VariationColor(key, index);
        Color edited = ColorField("色", color, false, id + "color", "替えた後の色（模様の明るさの差は残ります）", alpha: false);
        if (edited != color) library.SetVariationColor(key, index, edited);

        string mask = library.VariationMask(key, index);
        string picked = PathField("マスク画像", mask, library.VariationMaskTexture(key, index), id + "mask",
            "色で塗り分けた画像（ベースマップと同じUV）。行ごとに別の画像を使えます");
        if (picked != null) library.SetVariationMask(key, index, picked);

        IReadOnlyList<Color32> colors = library.VariationMaskColors(key, index);
        if (colors.Count > 0) DrawVariationMaskColors(library, key, index, colors);

        Color maskColor = library.VariationMaskColor(key, index);
        Color editedMask = ColorField("替える所の色", maskColor, false, id + "maskColor", "マスクのこの色の所の色が替わります", alpha: false);
        if (editedMask != maskColor) library.SetVariationMaskColor(key, index, editedMask);

        float tolerance = library.VariationTolerance(key, index);
        float slid = Slider("色の許容差", tolerance, 0f, 0.5f, id + "tolerance", "大きいほど近い色も含めます（縁のにじみ・JPG のズレ）");
        if (!Mathf.Approximately(slid, tolerance)) library.SetVariationTolerance(key, index, slid);

        Note("同じ名前の行は一緒に替わり、1つのマテリアルとして書き出します。");
    }

    // The colours used in the mask: a click makes the picked row change that colour of the mask.
    private void DrawVariationMaskColors(CS_MayaPreviewMaterialLibrary library, string key, int index, IReadOnlyList<Color32> colors)
    {
        Color32 current = library.VariationMaskColor(key, index);
        GUILayout.BeginHorizontal();
        GUILayout.Space(10);
        GUILayout.Label(new GUIContent("マスクの色", "クリックで、その色の所を替える"), _skin.label, GUILayout.Width(_labelWidth));
        // Chips flow over as many lines as the width needs (width of the last repaint).
        int perLine = Mathf.Max(1, Mathf.FloorToInt((_variationChipWidth + ChipGap) / (ChipSize + ChipGap)));
        int lines = (colors.Count + perLine - 1) / perLine;
        Rect area = GUILayoutUtility.GetRect(10, lines * (ChipSize + ChipGap), GUILayout.ExpandWidth(true));
        if (Event.current.type == EventType.Repaint && area.width > 1f) _variationChipWidth = area.width;
        GUILayout.Space(6);
        GUILayout.EndHorizontal();

        for (int i = 0; i < colors.Count; i++)
        {
            Color32 c = colors[i];
            var chip = new Rect(area.x + (i % perLine) * (ChipSize + ChipGap), area.y + 2 + (i / perLine) * (ChipSize + ChipGap), ChipSize, ChipSize);
            bool same = c.r == current.r && c.g == current.g && c.b == current.b;
            if (Event.current.type == EventType.Repaint)
            {
                Fill(chip, same ? Color.white : BorderColor);
                Fill(new Rect(chip.x + 1, chip.y + 1, chip.width - 2, chip.height - 2), (Color)c);
            }
            if (chip.Contains(Event.current.mousePosition)) _tooltip = "#" + ColorUtility.ToHtmlStringRGB(c) + "  （クリックで、この色の所を替える）";
            if (!GUI.Button(chip, GUIContent.none, GUIStyle.none)) continue;
            GUI.FocusControl(null);
            library.SetVariationMaskColor(key, index, c);
            ClearFields();
        }
    }


    // =========================================================
    // + / -
    // =========================================================

    // A new row from the picked one (or the last one): same mask and part, the next colour and a new name.
    // The first row starts from the mask of "マスクで塗り分け" when there is one.
    private void AddVariation(MaterialSlot active, CS_MayaPreviewMaterialLibrary library)
    {
        string key = active.key;
        int count = library.VariationCount(key);
        int from = library.ShownVariation(key);
        if (from < 0) from = count - 1;
        string mask;
        Color maskColor;
        float tolerance;
        if (from >= 0)
        {
            mask = library.VariationMask(key, from);
            maskColor = library.VariationMaskColor(key, from);
            tolerance = library.VariationTolerance(key, from);
        }
        else
        {
            mask = library.MaskPath(key);
            IReadOnlyList<Color32> colors = mask.Length > 0 ? library.MaskColors(key) : null;
            maskColor = colors != null && colors.Count > 0 ? (Color)colors[0] : Color.white;
            tolerance = CS_MayaPreviewMaterialLibrary.DefaultTolerance;
        }
        Color color = VariationStartColors[count % VariationStartColors.Length];
        int index = library.AddVariation(key, NewVariationName(library, key), color, mask, maskColor, tolerance);
        if (index >= 0) PickVariation(library, key, index);
    }

    // "Color1", "Color2" ...: the first one no row has.
    private static string NewVariationName(CS_MayaPreviewMaterialLibrary library, string key)
    {
        int count = library.VariationCount(key);
        var used = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < count; i++) used.Add(library.VariationName(key, i).Trim());
        for (int n = 1; ; n++)
            if (!used.Contains("Color" + n)) return "Color" + n;
    }

    // Removes the picked row (元の色 picked: the last row) and shows the next one.
    private void RemoveVariation(MaterialSlot active, CS_MayaPreviewMaterialLibrary library)
    {
        string key = active.key;
        int count = library.VariationCount(key);
        int shown = library.ShownVariation(key);
        int index = shown >= 0 ? shown : count - 1;
        if (index < 0) return;
        library.RemoveVariation(key, index);
        if (shown >= 0 && count - 1 > 0) library.ShowVariation(key, Mathf.Min(index, count - 2));
        ClearFields();
        GUI.FocusControl(null);
    }
}
