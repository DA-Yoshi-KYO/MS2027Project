using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

using UnityEngine;

/*
+=====================================
 ファイル名 : CS_MayaPreviewMaterialLibrary.Variation
 概要       : カラーバリエーション。マスク画像の色の所だけ、ベースカラーを別の色にした色違い
              ・1行 = 名前 + 色 + マスク画像 + マスクのどの色の所か（+ 許容差）。行ごとに別のマスク画像を使える
              ・同じ名前の行は1つのカラバリ（例: リボンとスカートを一緒に変える）
              ・マスクの色の拾い方は「マスクで塗り分け」と同じ（色の差が許容差の中。アルファ 128 未満の所は無し）
              ・表示中のカラバリは、ベースマップを「色を替えた画像」に差し替えて見せる（1マテリアルに1つ）。
                替えた所は模様（明るさの差）を残したまま、平均がその色になる。
                ベースカラーの色味は画像に焼き込み、ベースカラーは白にする（暗い色のマテリアルでも明るい色にできる）
              ・書き出しでは元のマテリアルはそのまま、カラバリごとに "<マテリアル>_<名前>" を追加で書き出す
                （CS_MayaPreviewExport.AddVariations）。書き出しの間は元の見た目に戻す
              ・保存・Undo は親マテリアルのJSONにまとめる。どれを表示中かは保存しない
              ・マスク画像を描き直して保存すると、1秒以内に読み直す
 作者       : ヨシモト リョウ
 履歴       : 2026/12/10 新規作成
=====================================+
*/

public partial class CS_MayaPreviewMaterialLibrary
{
    // =========================================================
    // 定数・データ
    // =========================================================

    public const int MaxVariations = 16;
    private const float VariationPollInterval = 1f;
    private const float DetailFloor = 16f;     // 暗い所の模様を強くしすぎない: 明るさの比 = (明るさ + 16) / (平均 + 16)

    [Serializable]
    private class SavedVariation
    {
        public string name;
        public Color color = Color.red;
        public string mask;
        public Color maskColor = Color.white;
        public float tolerance = DefaultTolerance;
    }

    private class Variation
    {
        public string name = "";
        public Color color = Color.red;            // 替えた後の色
        public string mask;                        // マスク画像のファイル
        public Color maskColor = Color.white;      // マスクのこの色の所を替える
        public float tolerance = DefaultTolerance;

        // マスクの色分け（マスク画像・色・許容差が変わったら作り直す）
        public Texture2D maskTexture;
        public bool[] region;
        public int width, height;
        public string regionKey;
        public float share = -1f;                  // マスクの中で替わる所の割合
        public List<Color32> palette;              // マスクに使われている色（多い順）
        public Texture2D paletteMask;
        public uint paletteUpdate;
    }

    private class VariationLook
    {
        public Material material;                  // 差し替えたMaterial（作り直されたら、元の値は新しい方から取る）
        public string baseProp, tintProp;
        public Texture original;                   // 差し替える前のベースマップ
        public Color tint = Color.white;           // 差し替える前のベースカラー
        public Color tintSet;                      // 差し替えた後のベースカラー（白 + 元のアルファ）
        public bool applied;
        public Texture2D baked;                    // 色を替えた画像
        public string bakeKey;
        public string problem;                     // 色を替えられない理由（null = 問題なし）
    }

    private float _nextVariationPoll;
    private bool _variationsSuspended;

    private static string GroupName(Variation v) => (v.name ?? "").Trim();

    private static bool SameGroup(Variation a, Variation b) =>
        string.Equals(GroupName(a), GroupName(b), StringComparison.OrdinalIgnoreCase);

    // 表示中の行（-1 = 元の色）
    private static int ShownIndex(Record owner) =>
        owner.shownVariation >= 0 && owner.shownVariation < owner.variations.Count ? owner.shownVariation : -1;

    private bool TryOwner(string key, out Record owner)
    {
        owner = null;
        if (!TryFind(key, out Record r)) return false;
        owner = MayaSource(r);
        return true;
    }

    private bool TryVariation(string key, int index, out Record owner, out Variation variation)
    {
        variation = null;
        if (!TryOwner(key, out owner) || index < 0 || index >= owner.variations.Count) return false;
        variation = owner.variations[index];
        return true;
    }


    // =========================================================
    // Inspector から読む
    // =========================================================

    public int VariationCount(string key) => TryOwner(key, out Record o) ? o.variations.Count : 0;

    public string VariationName(string key, int index) => TryVariation(key, index, out _, out Variation v) ? v.name : "";

    public Color VariationColor(string key, int index) => TryVariation(key, index, out _, out Variation v) ? v.color : Color.clear;

    public string VariationMask(string key, int index) => TryVariation(key, index, out _, out Variation v) ? v.mask ?? "" : "";

    // 読み込んだマスク画像（まだなら null）。毎フレーム呼んでもファイルは見ない
    public Texture2D VariationMaskTexture(string key, int index) => TryVariation(key, index, out _, out Variation v) ? v.maskTexture : null;

    public Color VariationMaskColor(string key, int index) => TryVariation(key, index, out _, out Variation v) ? v.maskColor : Color.clear;

    public float VariationTolerance(string key, int index) => TryVariation(key, index, out _, out Variation v) ? v.tolerance : 0f;

    // マスクの中で替わる所の割合（0〜1）。まだ色分けしていなければ -1
    public float VariationShare(string key, int index) => TryVariation(key, index, out _, out Variation v) && v.region != null ? v.share : -1f;

    // 表示中の行（-1 = 元の色）
    public int ShownVariation(string key) => TryOwner(key, out Record o) ? ShownIndex(o) : -1;

    // a と b が同じ名前（一緒に替わる1つのカラバリ）か
    public bool SameVariation(string key, int a, int b) =>
        TryVariation(key, a, out Record owner, out Variation va) && b >= 0 && b < owner.variations.Count && SameGroup(va, owner.variations[b]);

    // 表示中のカラバリで色を替えられない理由。問題なければ null
    public string VariationProblem(string key) => TryOwner(key, out Record o) && ShownIndex(o) >= 0 ? o.look?.problem : null;

    // Inspector に出す色: カラバリを表示中はベースカラーを白にしているので、元の値を返す
    public Color ShownColor(string key, string prop, Color live)
    {
        if (!TryFind(key, out Record r)) return live;
        VariationLook look = r.look;
        return look != null && look.applied && look.tintProp == prop && look.material == r.material ? look.tint : live;
    }

    // マスクに使われている色（多い順、最大 PaletteSize）。マスクが無ければ空
    public IReadOnlyList<Color32> VariationMaskColors(string key, int index)
    {
        if (!TryVariation(key, index, out _, out Variation v) || string.IsNullOrEmpty(v.mask)) return Array.Empty<Color32>();
        if (v.palette != null) return v.palette;
        v.palette = new List<Color32>();
        Texture2D mask = LoadTexture(v.mask, true);
        v.maskTexture = mask;
        v.paletteMask = mask;
        if (mask != null)
        {
            FillPalette(mask.GetPixels32(), v.palette);
            v.paletteUpdate = mask.updateCount;
        }
        return v.palette;
    }


    // =========================================================
    // Inspector から変える
    // =========================================================

    // 行を足す。足した行の番号、足せなければ -1
    public int AddVariation(string key, string name, Color color, string mask, Color maskColor, float tolerance)
    {
        if (!TryOwner(key, out Record owner) || owner.variations.Count >= MaxVariations) return -1;
        owner.variations.Add(new Variation
        {
            name = string.IsNullOrWhiteSpace(name) ? "Color" + (owner.variations.Count + 1) : name.Trim(),
            color = Opaque(color),
            mask = string.IsNullOrEmpty(mask) ? null : mask,
            maskColor = Opaque(maskColor),
            tolerance = Mathf.Clamp01(tolerance)
        });
        MarkDirty(owner);
        return owner.variations.Count - 1;
    }

    public void RemoveVariation(string key, int index)
    {
        if (!TryVariation(key, index, out Record owner, out _)) return;
        owner.variations.RemoveAt(index);
        if (owner.shownVariation == index) owner.shownVariation = -1;
        else if (owner.shownVariation > index) owner.shownVariation--;
        MarkDirty(owner);
        RefreshVariation(owner);
    }

    // index = -1: 元の色を見せる
    public void ShowVariation(string key, int index)
    {
        if (!TryOwner(key, out Record owner)) return;
        if (index < 0 || index >= owner.variations.Count) index = -1;
        if (ShownIndex(owner) == index) return;
        owner.shownVariation = index;
        RefreshVariation(owner);
    }

    public void SetVariationName(string key, int index, string name)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0 || !TryVariation(key, index, out Record owner, out Variation v) || v.name == name) return;
        v.name = name;
        MarkDirty(owner);
        RefreshVariation(owner);     // 同じ名前の行が変わるかもしれない
    }

    public void SetVariationColor(string key, int index, Color color)
    {
        color = Opaque(color);
        if (!TryVariation(key, index, out Record owner, out Variation v) || v.color == color) return;
        v.color = color;
        MarkDirty(owner);
        RefreshVariation(owner);
    }

    // path が空 = マスクを外す（その行は何も替えない）
    public void SetVariationMask(string key, int index, string path)
    {
        path = string.IsNullOrEmpty(path) ? null : path;
        if (!TryVariation(key, index, out Record owner, out Variation v) || v.mask == path) return;
        v.mask = path;
        v.maskTexture = null;
        v.palette = null;
        v.paletteMask = null;
        v.region = null;
        v.regionKey = null;
        v.share = -1f;
        MarkDirty(owner);
        RefreshVariation(owner);
    }

    public void SetVariationMaskColor(string key, int index, Color color)
    {
        color = Opaque(color);
        if (!TryVariation(key, index, out Record owner, out Variation v) || v.maskColor == color) return;
        v.maskColor = color;
        MarkDirty(owner);
        RefreshVariation(owner);
    }

    public void SetVariationTolerance(string key, int index, float tolerance)
    {
        tolerance = Mathf.Clamp01(tolerance);
        if (!TryVariation(key, index, out Record owner, out Variation v) || Mathf.Approximately(v.tolerance, tolerance)) return;
        v.tolerance = tolerance;
        MarkDirty(owner);
        RefreshVariation(owner);
    }

    private static Color Opaque(Color color) => new Color(color.r, color.g, color.b, 1f);

    // 表示中のカラバリを今のMaterialに当て直す（元の色にしたら、色を替えた画像は捨てる）
    private void RefreshVariation(Record owner)
    {
        if (owner.material == null) return;
        ApplyVariation(owner, owner.material, InfoOf(owner), false);
        if (ShownIndex(owner) < 0) DropVariationLook(owner);
        Validate(owner.material);
    }


    // =========================================================
    // 描画
    // =========================================================

    // マスクで切り抜いてから、表示中のカラバリの色に替える
    private void ApplyLook(Record record, Material material, ShaderInfo info, bool reload)
    {
        ApplyMask(record, material, info, reload);
        ApplyVariation(record, material, info, reload);
    }

    // 表示中のカラバリがあれば、material のベースマップを色を替えた画像に、ベースカラーを白にする。
    // 無ければ（または書き出し中は）差し替えた物を元に戻す
    private void ApplyVariation(Record record, Material material, ShaderInfo info, bool reload)
    {
        if (record.parent != null || material == null) return;
        VariationLook look = record.look;
        if (look != null && look.material != material)
        {
            // 作り直されたMaterial: 前のMaterialには戻さない（捨てられる）。元の値は新しい方から取る
            look.material = null;
            look.applied = false;
        }
        int shown = _variationsSuspended ? -1 : ShownIndex(record);
        if (shown < 0)
        {
            Unapply(record);
            if (look != null) look.problem = null;
            return;
        }

        if (look == null) look = record.look = new VariationLook();
        look.material = material;
        look.problem = null;
        look.baseProp = info?.baseProp;
        if (string.IsNullOrEmpty(look.baseProp) || !material.HasProperty(look.baseProp))
        {
            Unapply(record);
            look.problem = "このシェーダーにはベースマップ（基本の画像）が無いので、色を替えられません。";
            return;
        }

        // 差し替える前の値（差し替えた物のままなら、前に取った値）
        Texture current = material.GetTexture(look.baseProp);
        if (!look.applied || current != look.baked) look.original = current;
        look.tintProp = material.HasProperty("_BaseColor") ? "_BaseColor" : material.HasProperty("_Color") ? "_Color" : null;
        if (look.tintProp != null)
        {
            Color now = material.GetColor(look.tintProp);
            if (!look.applied || now != look.tintSet) look.tint = now;
        }
        else look.tint = Color.white;

        Texture2D baked = BakeShown(record, shown, look);
        if (baked == null)
        {
            string problem = look.problem;
            Unapply(record);
            look.problem = problem;
            return;
        }
        material.SetTexture(look.baseProp, baked);
        if (look.tintProp != null)
        {
            look.tintSet = new Color(1f, 1f, 1f, look.tint.a);
            material.SetColor(look.tintProp, look.tintSet);
        }
        look.applied = true;
    }

    // 差し替えたベースマップとベースカラーを元に戻す（他の値で上書きされていればそのまま）
    private static void Unapply(Record record)
    {
        VariationLook look = record.look;
        if (look == null || !look.applied) return;
        look.applied = false;
        Material material = look.material;
        if (material == null) return;
        if (!string.IsNullOrEmpty(look.baseProp) && material.HasProperty(look.baseProp) && material.GetTexture(look.baseProp) == look.baked)
            material.SetTexture(look.baseProp, look.original);
        if (look.tintProp != null && material.HasProperty(look.tintProp) && material.GetColor(look.tintProp) == look.tintSet)
            material.SetColor(look.tintProp, look.tint);
    }

    // 表示中のカラバリの、色を替えた画像（入力が同じなら作り直さない）。替える所が無ければ null
    private Texture2D BakeShown(Record owner, int shown, VariationLook look)
    {
        string key = BakeKey(owner, shown, look.original, look.tint, out string problem);
        look.problem = problem;
        if (key == null) return null;
        if (look.baked != null && look.bakeKey == key) return look.baked;
        Color32[] pixels = BakePixels(owner, shown, look.original, look.tint, out int width, out int height, out problem);
        look.problem = problem;
        if (pixels == null) return null;
        look.baked = ToTexture(look.baked, pixels, width, height, BakedName(look.original, owner.variations[shown]));
        look.bakeKey = key;
        return look.baked;
    }

    // 同じ名前の行（行の順）
    private static IEnumerable<Variation> GroupOf(Record owner, int index)
    {
        Variation first = owner.variations[index];
        foreach (Variation v in owner.variations)
            if (SameGroup(v, first)) yield return v;
    }

    // 色を替えた画像の入力（元の画像・ベースカラー・各行の色分けと色）。替える所が1つも無ければ null
    private string BakeKey(Record owner, int shown, Texture source, Color tint, out string problem)
    {
        problem = null;
        var key = new StringBuilder();
        key.Append(source != null ? source.GetInstanceID() + ":" + source.updateCount : "white").Append('|').Append(ColorKey(tint));
        int usable = 0;
        bool noMask = false;
        foreach (Variation v in GroupOf(owner, shown))
        {
            if (string.IsNullOrEmpty(v.mask)) { noMask = true; continue; }
            if (!Region(v)) continue;
            usable++;
            key.Append('|').Append(v.regionKey).Append(':').Append(ColorKey(v.color));
        }
        if (usable > 0) return key.ToString();
        problem = noMask ? "マスク画像を選ぶと、マスクの色の所の色が替わります。" : "マスク画像を読み込めません（PNG / JPG）。";
        return null;
    }

    private static string ColorKey(Color c) =>
        c.r.ToString("R", CultureInfo.InvariantCulture) + "," + c.g.ToString("R", CultureInfo.InvariantCulture) + "," +
        c.b.ToString("R", CultureInfo.InvariantCulture) + "," + c.a.ToString("R", CultureInfo.InvariantCulture);

    // マスクの各ピクセルが替える所か（色の差が許容差の中。アルファ 128 未満は無し）。色分けできたら true
    private bool Region(Variation v)
    {
        Texture2D mask = string.IsNullOrEmpty(v.mask) ? null : LoadTexture(v.mask, true);   // 描き直されていたら読み直す
        v.maskTexture = mask;
        if (mask == null)
        {
            v.region = null;
            v.share = -1f;
            return false;
        }
        if (v.paletteMask != null && (v.paletteMask != mask || v.paletteUpdate != mask.updateCount)) v.palette = null;   // 色の一覧も読み直す

        Color32 c = v.maskColor;
        string key = mask.GetInstanceID() + ":" + mask.updateCount + ":" + StampOf(v.mask, true).Ticks + ":" +
                     c.r + "," + c.g + "," + c.b + ":" + v.tolerance.ToString("R", CultureInfo.InvariantCulture);
        if (v.region != null && v.regionKey == key) return true;

        Color32[] pixels = mask.GetPixels32();
        float limit = Mathf.Clamp01(v.tolerance) * 255f * Mathf.Sqrt(3f);
        int limitSquared = Mathf.CeilToInt(limit * limit);
        var region = new bool[pixels.Length];
        int count = 0;
        for (int i = 0; i < pixels.Length; i++)
        {
            Color32 p = pixels[i];
            if (p.a < 128) continue;
            int r = p.r - c.r, g = p.g - c.g, b = p.b - c.b;
            if (r * r + g * g + b * b > limitSquared) continue;
            region[i] = true;
            count++;
        }
        v.region = region;
        v.width = mask.width;
        v.height = mask.height;
        v.regionKey = key;
        v.share = pixels.Length > 0 ? count / (float)pixels.Length : 0f;
        return true;
    }

    // 元の画像（null = 白）にベースカラーの色味を焼き込み、各行の替える所をその色にする。
    // 替えた所は「明るさの比」で模様を残す（平らに塗った所はその色ちょうどになる）。アルファはそのまま
    private static Color32[] BakePixels(Record owner, int shown, Texture source, Color tint, out int width, out int height, out string problem)
    {
        width = height = 0;
        problem = null;
        var picture = source as Texture2D;
        if (source != null && (picture == null || !picture.isReadable))
        {
            problem = "ベースマップの画像を読めないので、色を替えられません。";
            return null;
        }
        var group = new List<Variation>();
        foreach (Variation v in GroupOf(owner, shown))
            if (v.region != null && v.width > 0 && v.height > 0) group.Add(v);
        if (group.Count == 0) return null;

        width = picture != null ? picture.width : group[0].width;
        height = picture != null ? picture.height : group[0].height;
        Color32[] pixels = picture != null ? picture.GetPixels32() : White(width * height);

        // ベースカラーの色味を画像に焼き込む（ベースカラーは白にする）
        int tr = Mathf.RoundToInt(Mathf.Clamp01(tint.r) * 255f);
        int tg = Mathf.RoundToInt(Mathf.Clamp01(tint.g) * 255f);
        int tb = Mathf.RoundToInt(Mathf.Clamp01(tint.b) * 255f);
        if (tr != 255 || tg != 255 || tb != 255)
        {
            for (int i = 0; i < pixels.Length; i++)
            {
                Color32 p = pixels[i];
                pixels[i] = new Color32((byte)((p.r * tr + 127) / 255), (byte)((p.g * tg + 127) / 255), (byte)((p.b * tb + 127) / 255), p.a);
            }
        }

        foreach (Variation v in group)
        {
            // 替える所の平均の明るさ（透明な所は数えない）。マスクと画像の大きさが違えば近いピクセルを見る
            long sum = 0;
            int count = 0;
            for (int y = 0; y < height; y++)
            {
                int row = (int)((long)y * v.height / height) * v.width;
                int line = y * width;
                for (int x = 0; x < width; x++)
                {
                    if (!v.region[row + (int)((long)x * v.width / width)]) continue;
                    Color32 p = pixels[line + x];
                    if (p.a < 8) continue;
                    sum += Luma(p);
                    count++;
                }
            }
            float average = (count > 0 ? sum / (float)count : 255f) + DetailFloor;
            float cr = Mathf.Clamp01(v.color.r) * 255f, cg = Mathf.Clamp01(v.color.g) * 255f, cb = Mathf.Clamp01(v.color.b) * 255f;
            for (int y = 0; y < height; y++)
            {
                int row = (int)((long)y * v.height / height) * v.width;
                int line = y * width;
                for (int x = 0; x < width; x++)
                {
                    if (!v.region[row + (int)((long)x * v.width / width)]) continue;
                    Color32 p = pixels[line + x];
                    float k = (Luma(p) + DetailFloor) / average;
                    pixels[line + x] = new Color32(ToByte(cr * k), ToByte(cg * k), ToByte(cb * k), p.a);
                }
            }
        }
        return pixels;
    }

    private static int Luma(Color32 c) => (c.r * 77 + c.g * 150 + c.b * 29) >> 8;

    private static byte ToByte(float value) => (byte)Mathf.Clamp(Mathf.RoundToInt(value), 0, 255);

    private static string BakedName(Texture source, Variation v) =>
        (source != null ? source.name : "White") + " (" + GroupName(v) + ")";

    // 同じTexture2Dを書き直すので、Materialはそのまま
    private static Texture2D ToTexture(Texture2D texture, Color32[] pixels, int width, int height, string name)
    {
        if (texture == null) texture = new Texture2D(width, height, TextureFormat.RGBA32, true, false) { hideFlags = HideFlags.DontSave };
        else if (texture.width != width || texture.height != height) texture.Reinitialize(width, height, TextureFormat.RGBA32, true);
        texture.name = name;
        texture.wrapMode = TextureWrapMode.Repeat;
        texture.filterMode = FilterMode.Trilinear;
        texture.anisoLevel = 4;
        texture.SetPixels32(pixels);
        texture.Apply(true, false);     // 書き出しで PNG にするので読める状態で残す
        return texture;
    }

    // マスク画像・元の画像が描き直されたら作り直す（表示中のカラバリだけ）
    private void PollVariations(float time)
    {
        if (time < _nextVariationPoll || _variationsSuspended) return;
        _nextVariationPoll = time + VariationPollInterval;
        foreach (Record owner in _records.Values)
            if (ShownIndex(owner) >= 0 && owner.material != null) ApplyVariation(owner, owner.material, InfoOf(owner), true);
    }

    // 色を替えた画像を捨てる（元に戻してから）
    private static void DropVariationLook(Record record)
    {
        VariationLook look = record.look;
        if (look == null) return;
        Unapply(record);
        if (look.baked != null) UnityEngine.Object.Destroy(look.baked);
        record.look = null;
    }


    // =========================================================
    // 書き出し（CS_MayaPreviewExport.AddVariations）
    // =========================================================

    // 書き出しの間は、表示中のカラバリを外して元の見た目に戻す（元のマテリアルを書き出すため）
    public void SuspendVariations()
    {
        if (_variationsSuspended) return;
        _variationsSuspended = true;
        foreach (Record owner in _records.Values)
        {
            if (owner.look == null || !owner.look.applied) continue;
            Unapply(owner);
            Validate(owner.material);
        }
    }

    public void ResumeVariations()
    {
        if (!_variationsSuspended) return;
        _variationsSuspended = false;
        foreach (Record owner in _records.Values)
        {
            if (ShownIndex(owner) < 0 || owner.material == null) continue;
            ApplyVariation(owner, owner.material, InfoOf(owner), false);
            Validate(owner.material);
        }
    }

    // material（Mayaのマテリアル。マスクのレイヤーは無し）のカラバリの名前。同じ名前は1つ、行の順
    public List<string> VariationNames(Material material)
    {
        var names = new List<string>();
        if (material == null || !_byMaterial.TryGetValue(material, out Record owner) || owner.parent != null) return names;
        foreach (Variation v in owner.variations)
        {
            string name = GroupName(v);
            if (name.Length > 0 && !names.Exists(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase))) names.Add(name);
        }
        return names;
    }

    // 書き出し用: カラバリ name の色を替えたベースマップ（新しいTexture2D。使い終わったら捨てる）。
    // 今の material の値（元の見た目）から作る。baseProp = 差し替えるプロパティ、tintProp = 白にするベースカラー
    // （null = 無し）、tint = 元のベースカラー、fileName = 書き出す画像の名前（拡張子なし）。作れなければ null（problem に理由）
    public Texture2D BakeVariation(Material material, string name, out string baseProp, out string tintProp, out Color tint,
        out string fileName, out string problem)
    {
        baseProp = tintProp = fileName = problem = null;
        tint = Color.white;
        if (material == null || !_byMaterial.TryGetValue(material, out Record owner) || owner.parent != null) return null;
        int index = owner.variations.FindIndex(v => string.Equals(GroupName(v), (name ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
        if (index < 0) return null;
        baseProp = InfoOf(owner)?.baseProp;
        if (string.IsNullOrEmpty(baseProp) || !material.HasProperty(baseProp))
        {
            problem = "ベースマップが無いシェーダー";
            return null;
        }
        tintProp = material.HasProperty("_BaseColor") ? "_BaseColor" : material.HasProperty("_Color") ? "_Color" : null;
        if (tintProp != null) tint = material.GetColor(tintProp);
        Texture source = material.GetTexture(baseProp);
        if (BakeKey(owner, index, source, tint, out problem) == null) return null;
        Color32[] pixels = BakePixels(owner, index, source, tint, out int width, out int height, out problem);
        if (pixels == null) return null;
        string picture = source != null ? Path.GetFileNameWithoutExtension(source.name) : "White";
        fileName = picture + "_" + owner.name + "_" + GroupName(owner.variations[index]);
        return ToTexture(null, pixels, width, height, fileName);
    }


    // =========================================================
    // 保存
    // =========================================================

    private static SavedVariation[] ToSavedVariations(Record record)
    {
        var saved = new SavedVariation[record.variations.Count];
        for (int i = 0; i < saved.Length; i++)
        {
            Variation v = record.variations[i];
            saved[i] = new SavedVariation { name = v.name, color = v.color, mask = v.mask ?? "", maskColor = v.maskColor, tolerance = v.tolerance };
        }
        return saved;
    }

    private static void ReadSavedVariations(Record record, SavedVariation[] saved)
    {
        if (saved == null) return;
        foreach (SavedVariation s in saved)
        {
            if (s == null || record.variations.Count >= MaxVariations) continue;
            record.variations.Add(new Variation
            {
                name = string.IsNullOrWhiteSpace(s.name) ? "Color" + (record.variations.Count + 1) : s.name.Trim(),
                color = Opaque(s.color),
                mask = string.IsNullOrEmpty(s.mask) ? null : s.mask,
                maskColor = Opaque(s.maskColor),
                tolerance = Mathf.Clamp01(s.tolerance)
            });
        }
    }
}
