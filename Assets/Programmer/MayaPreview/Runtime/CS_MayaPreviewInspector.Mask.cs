using System.Collections.Generic;
using UnityEngine;

/*
+=====================================
 File   : CS_MayaPreviewInspector.Mask
 Summary: "マスクで塗り分け" in the Material panel (Maya materials only): a mask picture and layers on
          top of the material. A layer = a colour of the mask + its own shader and values
          (CS_MayaPreviewMaterialLibrary.Mask), e.g. a fishnet over leg skin, metal buttons on cloth.
          - + adds a layer (colour: the next colour of the mask no layer has yet) and opens the shader
            list for it; - removes the picked layer.
          - The list (base + layers) picks what the rest of the panel shows: ball, shader button,
            Reset and the properties are those of the picked row.
          - The colours used in the mask are chips: a click gives the picked layer that colour
            (with the base picked: adds a layer of that colour).
          - A layer can be hidden (its part shows the base) to compare.
          - Every change is one undo step (the material's whole state, layers included).
 History: 2026/12/09 New
=====================================+
*/
public partial class CS_MayaPreviewInspector
{
    private const float ChipSize = 16f;
    private const float ChipGap = 4f;
    private static readonly Color WarnColor = new Color(1f, 0.72f, 0.25f, 1f);
    private static readonly Color[] FallbackLayerColors =
    {
        Color.red, Color.green, Color.blue, Color.yellow, Color.magenta, Color.cyan,
        new Color(1f, 0.5f, 0f), new Color(0.5f, 0f, 1f)
    };

    private int _activeLayer;               // 0 = the material itself (base), n = mask layer n
    private float _chipAreaWidth = 280f;    // width of the colour chips line (last repaint)


    // =========================================================
    // Which material the panel shows
    // =========================================================

    // The picked mask layer of active, or active itself.
    private MaterialSlot EditedSlot(MaterialSlot active, CS_MayaPreviewMaterialLibrary library)
    {
        if (active == null || !active.maya || library == null || _activeLayer <= 0) return active;
        string key = library.LayerKeyAt(active.key, _activeLayer - 1);
        Material material = key != null ? library.MaterialOf(key) : null;
        if (material == null)
        {
            _activeLayer = 0;
            return active;
        }
        return new MaterialSlot
        {
            key = key,
            name = active.name + "  /  " + CS_MayaPreviewMaterialLibrary.LayerTitle(key),
            material = material,
            maya = true,
            users = active.users
        };
    }

    private void PickLayer(int number)
    {
        _activeLayer = number;
        _shaderPickerOpen = false;
        ClearFields();
        GUI.FocusControl(null);
    }


    // =========================================================
    // Section
    // =========================================================

    private void DrawMaskSection(MaterialSlot active, CS_MayaPreviewMaterialLibrary library)
    {
        GUILayout.Space(6);
        Fill(GUILayoutUtility.GetRect(10, 1, GUILayout.ExpandWidth(true)), BorderColor);
        string scope = _fieldScope;
        _fieldScope = "Mask." + active.key + ".";
        CS_MayaPreviewUndo.WatchMayaMaterial(library, active.key, "Mask " + active.name, () => DrawMaskContents(active, library));
        _fieldScope = scope;
    }

    private void DrawMaskContents(MaterialSlot active, CS_MayaPreviewMaterialLibrary library)
    {
        int count = library.LayerCount(active.key);
        if (_activeLayer > count) _activeLayer = count;
        string mask = library.MaskPath(active.key);

        // Title, + and -
        GUILayout.BeginHorizontal(GUILayout.Height(RowHeight + 4));
        GUILayout.Space(8);
        GUILayout.Label("マスクで塗り分け" + (count > 0 ? "  (" + count + ")" : ""), _bold);
        GUILayout.FlexibleSpace();
        bool enabled = GUI.enabled;
        GUI.enabled = enabled && count < CS_MayaPreviewMaterialLibrary.MaxLayers;
        if (GUILayout.Button(new GUIContent("+", "レイヤーを足す（マスクのある色の所に、別のシェーダーを使う）"), _button,
                GUILayout.Width(28), GUILayout.Height(RowHeight + 2)))
            AddMaskLayer(active, library, NextLayerColor(active, library));
        GUI.enabled = enabled && count > 0;
        if (GUILayout.Button(new GUIContent("-", "選んでいるレイヤーを外す（ベースを選んでいる時は最後のレイヤー）"), _button,
                GUILayout.Width(28), GUILayout.Height(RowHeight + 2)))
            RemoveMaskLayer(active, library);
        GUI.enabled = enabled;
        GUILayout.Space(6);
        GUILayout.EndHorizontal();
        string tip = GUI.tooltip;
        if (!string.IsNullOrEmpty(tip)) _tooltip = tip;

        if (count == 0 && string.IsNullOrEmpty(mask))
        {
            Note("+ でレイヤーを足すと、マスク画像の色ごとに別のシェーダーを重ねられます（例: 足の肌の上に網タイツ、布の服に金属のボタン）。");
            return;
        }

        string picked = PathField("マスク画像", mask, library.MaskTexture(active.key), "mask",
            "色で塗り分けた画像（ベースマップと同じUV）。色ごとにレイヤーを割り当てます");
        if (picked != null) library.SetMask(active.key, picked);

        IReadOnlyList<Color32> colors = library.MaskColors(active.key);
        if (colors.Count > 0) DrawMaskColors(active, library, colors);

        GUILayout.Space(2);
        DrawLayerRow(active, library, 0, null);
        for (int n = 1; n <= count; n++) DrawLayerRow(active, library, n, library.LayerKeyAt(active.key, n - 1));
        GUILayout.Space(2);

        if (count > 0 && !library.IsMasked(active.key))
            Note(string.IsNullOrEmpty(mask) ? "マスク画像を選ぶと、色の所にレイヤーが描かれます。"
                                            : "マスク画像を読み込めません（PNG / JPG）。");

        if (_activeLayer > 0) DrawLayerSettings(library.LayerKeyAt(active.key, _activeLayer - 1), library);

        string problem = library.MaskProblem(_activeLayer > 0 ? library.LayerKeyAt(active.key, _activeLayer - 1) : active.key);
        if (problem != null) Warning(problem);
    }

    // Colour and tolerance of the picked layer.
    private void DrawLayerSettings(string key, CS_MayaPreviewMaterialLibrary library)
    {
        if (key == null) return;
        Color color = library.LayerColor(key);
        Color edited = ColorField("色", color, false, key + ".color", "マスクのこの色の所が、このレイヤーになります", alpha: false);
        if (edited != color) library.SetLayerColor(key, edited);
        float tolerance = library.LayerTolerance(key);
        float slid = Slider("色の許容差", tolerance, 0f, 0.5f, key + ".tolerance",
            "大きいほど近い色も含めます（縁のにじみ・JPG のズレ）。2つのレイヤーに入る色は、近い方になります");
        if (!Mathf.Approximately(slid, tolerance)) library.SetLayerTolerance(key, slid);
    }

    private void Warning(string text)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Space(8);
        Color before = GUI.contentColor;
        GUI.contentColor = WarnColor;
        GUILayout.Label("⚠ " + text, _wrapDim);
        GUI.contentColor = before;
        GUILayout.Space(6);
        GUILayout.EndHorizontal();
    }


    // =========================================================
    // Colour chips (the colours used in the mask)
    // =========================================================

    private void DrawMaskColors(MaterialSlot active, CS_MayaPreviewMaterialLibrary library, IReadOnlyList<Color32> colors)
    {
        string layerKey = _activeLayer > 0 ? library.LayerKeyAt(active.key, _activeLayer - 1) : null;
        Color32 current = layerKey != null ? (Color32)library.LayerColor(layerKey) : default;

        GUILayout.BeginHorizontal();
        GUILayout.Space(10);
        GUILayout.Label(new GUIContent("マスクの色", layerKey != null ? "クリックで、選んでいるレイヤーをその色にする" : "クリックで、その色のレイヤーを足す"),
            _skin.label, GUILayout.Width(_labelWidth));
        // Chips flow over as many lines as the width needs (width of the last repaint).
        int perLine = Mathf.Max(1, Mathf.FloorToInt((_chipAreaWidth + ChipGap) / (ChipSize + ChipGap)));
        int lines = (colors.Count + perLine - 1) / perLine;
        Rect area = GUILayoutUtility.GetRect(10, lines * (ChipSize + ChipGap), GUILayout.ExpandWidth(true));
        if (Event.current.type == EventType.Repaint && area.width > 1f) _chipAreaWidth = area.width;
        GUILayout.Space(6);
        GUILayout.EndHorizontal();

        for (int i = 0; i < colors.Count; i++)
        {
            Color32 c = colors[i];
            var chip = new Rect(area.x + (i % perLine) * (ChipSize + ChipGap), area.y + 2 + (i / perLine) * (ChipSize + ChipGap), ChipSize, ChipSize);
            bool same = layerKey != null && c.r == current.r && c.g == current.g && c.b == current.b;
            if (Event.current.type == EventType.Repaint)
            {
                Fill(chip, same ? Color.white : BorderColor);
                Fill(new Rect(chip.x + 1, chip.y + 1, chip.width - 2, chip.height - 2), (Color)c);
            }
            string hex = "#" + ColorUtility.ToHtmlStringRGB(c);
            if (chip.Contains(Event.current.mousePosition))
                _tooltip = hex + (layerKey != null ? "  （クリックで、選んでいるレイヤーをこの色に）" : "  （クリックで、この色のレイヤーを足す）");
            if (!GUI.Button(chip, GUIContent.none, GUIStyle.none)) continue;
            GUI.FocusControl(null);
            if (layerKey != null) library.SetLayerColor(layerKey, c);
            else if (library.LayerCount(active.key) < CS_MayaPreviewMaterialLibrary.MaxLayers) AddMaskLayer(active, library, c);
            ClearFields();
        }
    }


    // =========================================================
    // Rows: base + layers
    // =========================================================

    private void DrawLayerRow(MaterialSlot active, CS_MayaPreviewMaterialLibrary library, int number, string key)
    {
        string target = key ?? active.key;
        Material material = library.MaterialOf(target);
        bool on = _activeLayer == number;
        Event e = Event.current;
        Rect row = GUILayoutUtility.GetRect(10, RowHeight + 2, GUILayout.ExpandWidth(true));
        if (on) Fill(row, SelectColor);
        else if (row.Contains(e.mousePosition)) Fill(row, HoverColor);

        float x = row.x + 10f;
        bool hidden = key != null && DrawShowBox(new Rect(x, row.y + 4, 12, 12), key, library);
        x += 18f;
        DrawLayerSwatch(new Rect(x, row.y + 4, 22, row.height - 8), key, hidden, library);
        x += 30f;
        float right = DrawRowInfo(row, target, library);

        // Name and shader
        string title = key != null ? CS_MayaPreviewMaterialLibrary.LayerTitle(key) : "ベース（残り）";
        float nameWidth = Mathf.Min(_row.CalcSize(new GUIContent(title)).x + 10f, Mathf.Max(20f, (right - x) * 0.5f));
        GUIStyle style = !on && hidden ? _dim : _row;
        GUI.Label(new Rect(x, row.y, nameWidth, row.height), Fit(title, style, nameWidth - 4f), style);
        string shader = material != null ? ShaderTitle(material) : "";
        GUI.Label(new Rect(x + nameWidth, row.y, Mathf.Max(0f, right - x - nameWidth), row.height),
            Fit(shader, _dim, Mathf.Max(0f, right - x - nameWidth - 4f)), on ? _row : _dim);

        if (e.type == EventType.MouseDown && e.button == 0 && row.Contains(e.mousePosition))
        {
            if (number != _activeLayer) PickLayer(number);
            e.Use();
        }
        if (row.Contains(e.mousePosition) && string.IsNullOrEmpty(_tooltip))
            _tooltip = (key != null ? "クリックでこのレイヤーのシェーダー・値を下に出す" : "クリックでベース（マスクのどの色でもない所）を下に出す")
                       + (material != null ? "  (" + material.shader.name + ")" : "");
        GUILayout.Space(1);
    }

    // Show / hide box of a layer. Returns whether the layer is hidden now.
    private bool DrawShowBox(Rect box, string key, CS_MayaPreviewMaterialLibrary library)
    {
        bool hidden = library.LayerHidden(key);
        if (GUI.Button(box, GUIContent.none, GUIStyle.none))
        {
            library.SetLayerHidden(key, !hidden);
            hidden = !hidden;
            GUI.FocusControl(null);
        }
        if (Event.current.type == EventType.Repaint)
        {
            Fill(box, BorderColor);
            Fill(new Rect(box.x + 1, box.y + 1, 10, 10), FieldColor);
            if (!hidden) Fill(new Rect(box.x + 3, box.y + 3, 6, 6), AccentColor);
        }
        if (box.Contains(Event.current.mousePosition))
            _tooltip = hidden ? "非表示（この部分はベースで描く）: クリックで表示" : "表示中: クリックで非表示（比べる時に）";
        return hidden;
    }

    // The layer's mask colour; the base (key null) gets a dash: it takes the rest of the mask.
    private void DrawLayerSwatch(Rect swatch, string key, bool hidden, CS_MayaPreviewMaterialLibrary library)
    {
        if (Event.current.type != EventType.Repaint) return;
        Fill(swatch, BorderColor);
        var inner = new Rect(swatch.x + 1, swatch.y + 1, swatch.width - 2, swatch.height - 2);
        if (key == null)
        {
            Fill(inner, FieldColor);
            Fill(new Rect(inner.x + 2, inner.center.y - 0.5f, inner.width - 4, 1), DimColor);
            return;
        }
        Color shown = library.LayerColor(key);
        shown.a = 1f;
        Fill(inner, hidden ? Color.Lerp(shown, PanelColor, 0.65f) : shown);
    }

    // Right end of a row: share of the mask and a warning when the shader cannot be cut.
    // Returns where the name / shader text has to stop.
    private float DrawRowInfo(Rect row, string target, CS_MayaPreviewMaterialLibrary library)
    {
        Vector2 mouse = Event.current.mousePosition;
        float right = row.xMax - 8f;
        string problem = library.MaskProblem(target);
        if (problem != null)
        {
            var warn = new Rect(right - 14f, row.y, 14f, row.height);
            Color before = GUI.contentColor;
            GUI.contentColor = WarnColor;
            GUI.Label(warn, "⚠", _row);
            GUI.contentColor = before;
            if (warn.Contains(mouse)) _tooltip = problem;
            right -= 18f;
        }
        string share = ShareText(library.Share(target));
        if (share == null) return right;
        var shareRect = new Rect(right - 40f, row.y, 40f, row.height);
        GUI.Label(shareRect, share, _dimRight);
        if (shareRect.Contains(mouse)) _tooltip = "マスクの中でこの部分が占める割合";
        return right - 44f;
    }

    private static string ShareText(float share)
    {
        if (share < 0f) return null;
        if (share > 0f && share < 0.01f) return "<1%";
        return Mathf.RoundToInt(share * 100f) + "%";
    }


    // =========================================================
    // + / -
    // =========================================================

    // The first colour of the mask no layer has yet, else one of a few clear colours.
    private static Color NextLayerColor(MaterialSlot active, CS_MayaPreviewMaterialLibrary library)
    {
        int count = library.LayerCount(active.key);
        var used = new List<Color>();
        for (int i = 0; i < count; i++) used.Add(library.LayerColor(library.LayerKeyAt(active.key, i)));
        foreach (Color32 c in library.MaskColors(active.key))
            if (!IsUsed(c, used)) return c;
        foreach (Color c in FallbackLayerColors)
            if (!IsUsed(c, used)) return c;
        return Color.red;
    }

    private static bool IsUsed(Color color, List<Color> used)
    {
        foreach (Color u in used)
            if (Mathf.Abs(u.r - color.r) + Mathf.Abs(u.g - color.g) + Mathf.Abs(u.b - color.b) < 0.06f) return true;
        return false;
    }

    // Adds a layer and opens the shader list for it (next steps: shader, then its values).
    private void AddMaskLayer(MaterialSlot active, CS_MayaPreviewMaterialLibrary library, Color color)
    {
        string key = library.AddLayer(active.key, color);
        if (key == null) return;
        PickLayer(CS_MayaPreviewMaterialLibrary.LayerNumber(key));
        _shaderPickerOpen = true;
    }

    private void RemoveMaskLayer(MaterialSlot active, CS_MayaPreviewMaterialLibrary library)
    {
        int count = library.LayerCount(active.key);
        int number = _activeLayer > 0 ? _activeLayer : count;
        string key = library.LayerKeyAt(active.key, number - 1);
        if (key == null) return;
        library.RemoveLayer(key);
        PickLayer(Mathf.Min(number, count - 1));
    }
}
