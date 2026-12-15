using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

using UnityEngine;

/*
+=====================================
 ファイル名 : CS_MayaPreviewMaterialLibrary.Mask
 概要       : マスクで塗り分け。1つのマテリアルの上に、マスク画像の色ごとに別のシェーダーを重ねる
              （例: 足の肌 + 網タイツ、服の布 + 金属のボタン）
              ・マスク画像はマテリアルごとに1枚。レイヤー = マスクの色 + 許容差 + シェーダー + 値
              ・マスクの各ピクセルは、許容差の中で一番近い色のレイヤーになる。どれでもなければベース（マテリアル自身）
              ・同じメッシュをレイヤーの数だけ重ねて描く（CS_MayaPreviewMaskLayers）。
                それぞれのベースマップを「元の画像の色 + 自分の部分だけ不透明なアルファ」の合成画像に差し替え、
                アルファで切り抜く（_AlphaCutoffEnable）。どのピクセルも1つだけが描くので、重なってチラつかない
              ・ベースマップのアルファで切り抜けるシェーダー（トゥーン各種、HDRP/Lit、半透明）で使える。
                切り抜けないシェーダーは Material パネルに理由を出す
              ・レイヤーの名前は "<マテリアル>@mask1"。Mayaの色・テクスチャは親マテリアルの物を使い、
                保存・Undo は親マテリアルのJSONにまとめる
              ・マスク画像・元の画像を描き直して保存すると、1秒以内に読み直す
              ・書き出しでは、ベースは切り抜かずに元の画像で書き出す（IsWrittenWhole）。レイヤーだけ切り抜いて上に描く。
                ベースのマテリアルだけを別のメッシュに付けても穴が開かない
 作者       : ヨシモト リョウ
 履歴       : 2026/12/09 新規作成
              2026/12/12 書き出しのベースを切り抜かないように変更（別のメッシュに付けると穴になっていた）
=====================================+
*/

public partial class CS_MayaPreviewMaterialLibrary
{
    // =========================================================
    // 定数
    // =========================================================

    public const string LayerMark = "@mask";      // Mayaの名前には @ が使えないので、マテリアル名と混ざらない
    public const int MaxLayers = 8;
    public const float DefaultTolerance = 0.12f;  // 色の差（0〜1）。アンチエイリアスの縁や JPG の色ズレを拾う程度
    private const float MaskPollInterval = 1f;
    private const string CutEnableProp = "_AlphaCutoffEnable";
    private const string CutProp = "_AlphaCutoff";
    private const string CutKeyword = "_ALPHATEST_ON";
    private const string SurfaceProp = "_SurfaceType";
    private const int PaletteSize = 12;
    private const float PaletteShare = 0.002f;    // マスクの 0.2% 未満の色は出さない（縁の中間色）


    // =========================================================
    // 保存データ
    // =========================================================

    [Serializable]
    private class SavedLayer
    {
        public Color color = Color.red;
        public float tolerance = DefaultTolerance;
        public bool hidden;
        public string shader;
        public FloatValue[] floats;
        public VectorValue[] colors;
        public VectorValue[] vectors;
        public TextureValue[] textures;
    }


    // =========================================================
    // 色分け・合成画像
    // =========================================================

    private class MaskState
    {
        // 親マテリアル: マスクの各ピクセルの番号（0 = ベース、n = レイヤーn）
        public byte[] classes;
        public int width, height;
        public string key;              // マスクのパス + 各レイヤーの色・許容差・非表示
        public DateTime stamp;          // マスク画像の更新日時
        public int version;             // 色分けし直すたびに変わる
        public float[] share;           // 番号ごとの割合
        public List<Color32> palette;   // マスクに使われている色（多い順）
        public Texture2D mask;          // 読み込んだマスク画像（Inspectorの小さい絵）

        // 各マテリアル・レイヤー: 自分の部分だけ不透明にしたベースマップ
        public Texture2D composite;
        public Texture2D picture;       // 元の画像（null = 無し → 白）
        public string source = "";      // 元の画像のファイル
        public DateTime pictureStamp;
        public int compositeVersion = -1;
        public Material preview;        // マテリアル球用: 切り抜く前の見た目
        public string problem;          // 切り抜けない理由（null = 問題なし）
    }

    private int _maskVersion;
    private float _nextMaskPoll;
    private Material _gapMaterial;

    private static MaskState StateOf(Record record) => record.state ?? (record.state = new MaskState());

    private static bool IsCut(Record owner) => owner.state != null && owner.state.classes != null;


    // =========================================================
    // 名前（"<マテリアル>@mask1" = マテリアルのレイヤー1）
    // =========================================================

    public static bool IsLayerKey(string key) => LayerNumber(key) > 0;

    // レイヤーの番号（1から）。レイヤーでなければ 0
    public static int LayerNumber(string key)
    {
        if (string.IsNullOrEmpty(key)) return 0;
        int mark = key.LastIndexOf(LayerMark, StringComparison.Ordinal);
        if (mark <= 0) return 0;
        return int.TryParse(key.Substring(mark + LayerMark.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number > 0
            ? number : 0;
    }

    // レイヤーなら親マテリアルの名前、それ以外はそのまま
    public static string OwnerOf(string key) =>
        LayerNumber(key) > 0 ? key.Substring(0, key.LastIndexOf(LayerMark, StringComparison.Ordinal)) : key;

    // 画面に出す名前（"ベース" / "マスク1"）
    public static string LayerTitle(string key)
    {
        int number = LayerNumber(key);
        return number > 0 ? "マスク" + number : "ベース";
    }

    private static string LayerName(Record owner, int index) => owner.name + LayerMark + (index + 1);

    private bool TryFind(string key, out Record record)
    {
        record = null;
        if (string.IsNullOrEmpty(key)) return false;
        int number = LayerNumber(key);
        if (number == 0) return _records.TryGetValue(key, out record);
        if (!_records.TryGetValue(OwnerOf(key), out Record owner) || number > owner.layers.Count) return false;
        record = owner.layers[number - 1];
        return true;
    }

    private static IEnumerable<Record> WithLayers(Record owner)
    {
        yield return owner;
        foreach (Record layer in owner.layers) yield return layer;
    }


    // =========================================================
    // Inspector から読む
    // =========================================================

    public string MaskPath(string key) => TryFind(key, out Record r) ? MayaSource(r).mask ?? "" : "";

    // 読み込んだマスク画像（まだなら null）。毎フレーム呼んでもファイルは見ない
    public Texture2D MaskTexture(string key) => TryFind(key, out Record r) ? MayaSource(r).state?.mask : null;

    public int LayerCount(string key) => TryFind(key, out Record r) ? MayaSource(r).layers.Count : 0;

    // 親マテリアルの index 番目（0から）のレイヤーの名前。無ければ null
    public string LayerKeyAt(string key, int index)
    {
        if (!TryFind(key, out Record r)) return null;
        Record owner = MayaSource(r);
        return index >= 0 && index < owner.layers.Count ? owner.layers[index].name : null;
    }

    public Color LayerColor(string key) => TryFind(key, out Record r) && r.parent != null ? r.layerColor : Color.clear;

    public float LayerTolerance(string key) => TryFind(key, out Record r) && r.parent != null ? r.tolerance : 0f;

    public bool LayerHidden(string key) => TryFind(key, out Record r) && r.parent != null && r.hidden;

    // マスク画像があり、レイヤーが1つ以上あって、切り抜いて描いているか
    public bool IsMasked(string key) => TryFind(key, out Record r) && IsCut(MayaSource(r));

    // マスクの中で、このマテリアル（ベース）/ レイヤーが描く割合（0〜1）。切り抜いていなければ -1
    public float Share(string key)
    {
        if (!TryFind(key, out Record r)) return -1f;
        MaskState mask = MayaSource(r).state;
        if (mask == null || mask.classes == null || mask.share == null) return -1f;
        int region = r.parent != null ? r.index + 1 : 0;
        return region < mask.share.Length ? mask.share[region] : -1f;
    }

    // このシェーダーではマスクで切り抜けない理由。問題なければ null
    public string MaskProblem(string key) => TryFind(key, out Record r) ? r.state?.problem : null;

    // マスクに使われている色（多い順、最大 PaletteSize）。マスクが無ければ空
    public IReadOnlyList<Color32> MaskColors(string key)
    {
        if (!TryFind(key, out Record r)) return Array.Empty<Color32>();
        Record owner = MayaSource(r);
        if (string.IsNullOrEmpty(owner.mask)) return Array.Empty<Color32>();
        MaskState state = StateOf(owner);
        if (state.palette != null) return state.palette;
        state.palette = new List<Color32>();
        Texture2D mask = LoadTexture(owner.mask, true);
        state.mask = mask;
        if (mask != null) FillPalette(mask.GetPixels32(), state.palette);
        return state.palette;
    }

    // 色を 4bit ずつの箱に分けて数え、多い箱の平均色を出す（平らに塗った色はそのままの値になる）
    private static void FillPalette(Color32[] pixels, List<Color32> palette)
    {
        var counts = new int[4096];
        var sums = new long[4096 * 3];
        foreach (Color32 c in pixels)
        {
            if (c.a < 128) continue;
            int box = ((c.r >> 4) << 8) | ((c.g >> 4) << 4) | (c.b >> 4);
            counts[box]++;
            sums[box * 3] += c.r;
            sums[box * 3 + 1] += c.g;
            sums[box * 3 + 2] += c.b;
        }
        var boxes = new List<int>();
        int least = Mathf.Max(1, Mathf.CeilToInt(pixels.Length * PaletteShare));
        for (int box = 0; box < counts.Length; box++) if (counts[box] >= least) boxes.Add(box);
        boxes.Sort((a, b) => counts[b].CompareTo(counts[a]));
        for (int i = 0; i < boxes.Count && i < PaletteSize; i++)
        {
            int box = boxes[i], n = counts[box];
            palette.Add(new Color32((byte)(sums[box * 3] / n), (byte)(sums[box * 3 + 1] / n), (byte)(sums[box * 3 + 2] / n), 255));
        }
    }


    // =========================================================
    // Inspector から変える
    // =========================================================

    // path が空 = マスクを外す（レイヤーは残るが描かれない）
    public void SetMask(string key, string path)
    {
        if (!TryFind(key, out Record r)) return;
        Record owner = MayaSource(r);
        path = string.IsNullOrEmpty(path) ? null : path;
        if (path == owner.mask) return;
        owner.mask = path;
        if (owner.state != null)
        {
            owner.state.palette = null;
            owner.state.mask = null;
        }
        UpdateMask(owner, true);
        MarkDirty(owner);
    }

    // レイヤーを足す（シェーダーは今のマテリアルと同じで始める）。足したレイヤーの名前、足せなければ null
    public string AddLayer(string key, Color color)
    {
        if (!TryFind(key, out Record r)) return null;
        Record owner = MayaSource(r);
        if (owner.layers.Count >= MaxLayers) return null;
        var layer = new Record
        {
            parent = owner,
            index = owner.layers.Count,
            layerColor = color,
            tolerance = DefaultTolerance,
            shader = owner.shader
        };
        layer.name = LayerName(owner, layer.index);
        owner.layers.Add(layer);
        RebuildAll(owner);
        MarkDirty(owner);
        return layer.name;
    }

    public void RemoveLayer(string key)
    {
        if (!TryFind(key, out Record layer) || layer.parent == null) return;
        Record owner = layer.parent;
        owner.layers.RemoveAt(layer.index);
        Forget(layer);
        for (int i = 0; i < owner.layers.Count; i++)
        {
            owner.layers[i].index = i;
            owner.layers[i].name = LayerName(owner, i);
        }
        RebuildAll(owner);
        MarkDirty(owner);
    }

    public void SetLayerColor(string key, Color color)
    {
        if (!TryFind(key, out Record layer) || layer.parent == null || layer.layerColor == color) return;
        layer.layerColor = color;
        UpdateMask(layer.parent, false);
        MarkDirty(layer);
    }

    public void SetLayerTolerance(string key, float tolerance)
    {
        tolerance = Mathf.Clamp01(tolerance);
        if (!TryFind(key, out Record layer) || layer.parent == null || Mathf.Approximately(layer.tolerance, tolerance)) return;
        layer.tolerance = tolerance;
        UpdateMask(layer.parent, false);
        MarkDirty(layer);
    }

    // 非表示のレイヤーの部分はベースになる
    public void SetLayerHidden(string key, bool hidden)
    {
        if (!TryFind(key, out Record layer) || layer.parent == null || layer.hidden == hidden) return;
        layer.hidden = hidden;
        UpdateMask(layer.parent, false);
        MarkDirty(layer);
    }


    // =========================================================
    // 描画・アウトライン・書き出しから使う
    // =========================================================

    // material の上に重ねて描くレイヤーのMaterialを、順番どおりに result へ足す（非表示は null）。
    // マスクで切り抜いていなければ何も足さない
    public void AddLayerMaterials(Material material, List<Material> result)
    {
        if (material == null || !_byMaterial.TryGetValue(material, out Record owner) || owner.parent != null) return;
        if (!IsCut(owner)) return;
        foreach (Record layer in owner.layers) result.Add(layer.hidden ? null : layer.material);
    }

    // 何も描かないMaterial（重ねて描くメッシュのうち、そのレイヤーが無い部分）
    public Material GapMaterial
    {
        get
        {
            if (_gapMaterial != null) return _gapMaterial;
            if (!_shaders.TryGetValue(DefaultShader, out ShaderInfo info)) return null;
            _gapMaterial = new Material(info.shader) { name = "MT_MayaPreview_MaskGap", hideFlags = HideFlags.DontSave };
            Cut(_gapMaterial);
            if (_gapMaterial.HasProperty(CutProp)) _gapMaterial.SetFloat(CutProp, 1f);   // アルファ 0 < 1 → 全て切り抜く
            if (_gapMaterial.HasProperty("_BaseColor")) _gapMaterial.SetColor("_BaseColor", new Color(1f, 1f, 1f, 0f));
            Validate(_gapMaterial);
            return _gapMaterial;
        }
    }

    // 切り抜いたベースマップなら元の画像、それ以外はそのまま（アウトラインの色・切り抜き用）
    public Texture UnmaskedTexture(Material material, string prop)
    {
        Texture texture = material != null && material.HasProperty(prop) ? material.GetTexture(prop) : null;
        if (texture == null || !_byMaterial.TryGetValue(material, out Record r) || r.state == null || texture != r.state.composite) return texture;
        return r.state.picture;
    }

    // マテリアル球用: 切り抜く前の見た目のコピー（切り抜いていなければ material そのもの）
    public Material Unmasked(Material material)
    {
        if (material == null || !_byMaterial.TryGetValue(material, out Record r) || r.state == null || r.state.composite == null) return material;
        ShaderInfo info = InfoOf(r);
        MaskState state = r.state;
        if (state.preview == null) state.preview = new Material(material) { hideFlags = HideFlags.DontSave };
        else
        {
            if (state.preview.shader != material.shader) state.preview.shader = material.shader;
            state.preview.CopyPropertiesFromMaterial(material);
        }
        state.preview.name = material.name;
        if (info != null && !string.IsNullOrEmpty(info.baseProp) && state.preview.HasProperty(info.baseProp))
            state.preview.SetTexture(info.baseProp, state.picture);
        return state.preview;
    }

    // 書き出し用: 切り抜いたベースマップと、そのファイル名（拡張子なし）。切り抜いた画像を書き出さないなら false。
    // レイヤーは自分の部分だけに切り抜いた画像。ベースは元の画像のまま書き出す（IsWrittenWhole）。
    // ただし元の画像に透明な所があり、ベースにも切り抜きが要るときは、前と同じくレイヤーの部分を抜いた画像
    public bool MaskedTexture(Material material, string prop, out Texture2D texture, out string fileName)
    {
        texture = null;
        fileName = null;
        if (material == null || !_byMaterial.TryGetValue(material, out Record r) || r.state == null || r.state.composite == null) return false;
        if (!material.HasProperty(prop) || material.GetTexture(prop) != r.state.composite) return false;
        if (r.parent == null && WrittenWhole(r)) return false;
        texture = r.state.composite;
        string picture = string.IsNullOrEmpty(r.state.source) ? "Mask" : Path.GetFileNameWithoutExtension(r.state.source);
        fileName = picture + "_" + (r.parent == null ? r.name + "_MaskBase" : r.name.Replace(LayerMark, "_Mask"));
        return true;
    }

    // 書き出し用: マスクで切り抜いているベース（親マテリアル）を、切り抜かずに書き出すか。
    // ゲームではベースを元の画像のまま描き、切り抜いたレイヤーをその上に描く。ベースだけを別のメッシュに付けても穴が開かない。
    // 同じ奥行きは後から描いた方が残るので、ベースは切り抜きをオフにしてレイヤー（切り抜き）より前のキューにする
    public bool IsWrittenWhole(Material material) =>
        material != null && _byMaterial.TryGetValue(material, out Record r) && r.parent == null && WrittenWhole(r);

    // 元の画像に透明な所（アルファ 0.5 未満）が無ければ、切り抜きをオフにしても見た目が変わらない
    private static bool WrittenWhole(Record owner)
    {
        if (!IsCut(owner)) return false;
        Texture2D picture = owner.state.picture;
        if (picture == null || !picture.isReadable) return true;   // 画像なし（白）: 合成と同じく不透明
        Color32[] pixels = picture.GetPixels32();
        for (int i = 0; i < pixels.Length; i++)
            if (pixels[i].a < 128) return false;
        return true;
    }

    public static string CutEnableProperty => CutEnableProp;
    public static string CutKeywordName => CutKeyword;


    // =========================================================
    // 切り抜き
    // =========================================================

    // マスクがあれば、material のベースマップをこのマテリアル / レイヤーの部分だけに切り抜く
    // reload = 画像ファイルが書き直されていないか見る
    private void ApplyMask(Record record, Material material, ShaderInfo info, bool reload)
    {
        if (material == null || info == null) return;
        Record owner = MayaSource(record);
        if (!Classify(owner, reload))
        {
            if (record.state != null) record.state.problem = null;
            return;
        }

        MaskState state = StateOf(record);
        state.problem = null;
        if (string.IsNullOrEmpty(info.baseProp) || !material.HasProperty(info.baseProp))
        {
            state.problem = "このシェーダーにはベースマップ（基本の画像）が無いので、マスクで切り抜けません。全体に描かれます。";
            return;
        }
        if (!Cut(material)) state.problem = "このシェーダーは画像の透明な所を切り抜かないので、マスクの外にも描かれます。";
        Texture2D composite = Composite(record, owner, info, reload);
        if (composite != null) material.SetTexture(info.baseProp, composite);
    }

    // ベースマップのアルファ 0.5 で切り抜くようにする。切り抜けるシェーダーなら true
    private static bool Cut(Material material)
    {
        if (material.HasProperty(CutEnableProp)) material.SetFloat(CutEnableProp, 1f);
        if (material.HasProperty(CutProp)) material.SetFloat(CutProp, 0.5f);
        bool transparent = material.HasProperty(SurfaceProp) && material.GetFloat(SurfaceProp) > 0.5f;
        return transparent || material.shader.keywordSpace.FindKeyword(CutKeyword).isValid;
    }

    // マスクの各ピクセルをレイヤーに振り分ける。切り抜くなら true
    private bool Classify(Record owner, bool reload)
    {
        if (owner.layers.Count == 0 || string.IsNullOrEmpty(owner.mask))
        {
            if (owner.state != null) owner.state.classes = null;
            return false;
        }

        MaskState state = StateOf(owner);
        string key = ClassKey(owner);
        if (!reload && state.classes != null && state.key == key) return true;

        Texture2D mask = LoadTexture(owner.mask, true);
        state.mask = mask;
        if (mask == null)
        {
            state.classes = null;
            return false;
        }
        DateTime stamp = StampOf(owner.mask, true);
        if (state.classes != null && state.key == key && state.stamp == stamp) return true;
        if (state.stamp != stamp) state.palette = null;

        int count = owner.layers.Count;
        var colors = new Color32[count];
        var limits = new int[count];     // 色の差の2乗の上限（各色 0〜255）。-1 = 使わない
        for (int i = 0; i < count; i++)
        {
            Record layer = owner.layers[i];
            colors[i] = layer.layerColor;
            float limit = Mathf.Clamp01(layer.tolerance) * 255f * Mathf.Sqrt(3f);
            limits[i] = layer.hidden ? -1 : Mathf.CeilToInt(limit * limit);
        }

        Color32[] pixels = mask.GetPixels32();
        var classes = new byte[pixels.Length];
        var counts = new int[count + 1];
        int lastColor = -1;
        byte lastClass = 0;
        for (int p = 0; p < pixels.Length; p++)
        {
            // マスクは平らに塗るので、同じ色が続く間は前の答えを使う
            Color32 c = pixels[p];
            int packed = c.a < 128 ? -2 : (c.r << 16) | (c.g << 8) | c.b;
            if (packed != lastColor)
            {
                lastColor = packed;
                lastClass = packed == -2 ? (byte)0 : Nearest(c, colors, limits);
            }
            classes[p] = lastClass;
            counts[lastClass]++;
        }

        state.classes = classes;
        state.width = mask.width;
        state.height = mask.height;
        state.key = key;
        state.stamp = stamp;
        state.version = ++_maskVersion;
        state.share = new float[count + 1];
        for (int i = 0; i <= count; i++) state.share[i] = pixels.Length > 0 ? counts[i] / (float)pixels.Length : 0f;
        return true;
    }

    private static string ClassKey(Record owner)
    {
        var key = new StringBuilder(owner.mask);
        foreach (Record layer in owner.layers)
        {
            Color32 c = layer.layerColor;
            key.Append('|');
            if (layer.hidden) key.Append('-');
            else key.Append(c.r).Append(',').Append(c.g).Append(',').Append(c.b).Append(',')
                    .Append(layer.tolerance.ToString("R", CultureInfo.InvariantCulture));
        }
        return key.ToString();
    }

    // 許容差の中で一番近い色のレイヤー（1から）。どれでもなければ 0 = ベース
    private static byte Nearest(Color32 c, Color32[] colors, int[] limits)
    {
        int best = 0, bestDistance = int.MaxValue;
        for (int i = 0; i < colors.Length; i++)
        {
            if (limits[i] < 0) continue;
            int r = c.r - colors[i].r, g = c.g - colors[i].g, b = c.b - colors[i].b;
            int distance = r * r + g * g + b * b;
            if (distance <= limits[i] && distance < bestDistance)
            {
                best = i + 1;
                bestDistance = distance;
            }
        }
        return (byte)best;
    }

    // 元の画像の色はそのまま、アルファだけ「自分の部分 = 元のアルファ、それ以外 = 0」にした画像。
    // 色は全ピクセル残すので、縁でにじんでも黒くならない。同じTexture2Dを書き直すので、Materialはそのまま
    private Texture2D Composite(Record record, Record owner, ShaderInfo info, bool reload)
    {
        MaskState state = StateOf(record);
        MaskState mask = owner.state;
        string source = record.textures.TryGetValue(info.baseProp, out string own) ? own : owner.mayaBase;
        source = source ?? "";
        if (!reload && state.composite != null && state.source == source && state.compositeVersion == mask.version) return state.composite;

        Texture2D picture = source.Length > 0 ? LoadTexture(source, false) : null;
        DateTime pictureStamp = picture != null ? StampOf(source, false) : default;
        if (state.composite != null && state.source == source && state.compositeVersion == mask.version &&
            state.picture == picture && state.pictureStamp == pictureStamp) return state.composite;

        bool readable = picture != null && picture.isReadable;
        int width = readable ? picture.width : mask.width;
        int height = readable ? picture.height : mask.height;
        Color32[] pixels = readable ? picture.GetPixels32() : White(width * height);
        byte region = (byte)(record.parent != null ? record.index + 1 : 0);
        for (int y = 0; y < height; y++)
        {
            int row = (int)((long)y * mask.height / height) * mask.width;
            int line = y * width;
            for (int x = 0; x < width; x++)
            {
                if (mask.classes[row + (int)((long)x * mask.width / width)] != region) pixels[line + x].a = 0;
            }
        }

        Texture2D composite = state.composite;
        if (composite == null) composite = new Texture2D(width, height, TextureFormat.RGBA32, true, false) { hideFlags = HideFlags.DontSave };
        else if (composite.width != width || composite.height != height) composite.Reinitialize(width, height, TextureFormat.RGBA32, true);
        composite.name = (picture != null ? picture.name : "Mask") + " (" + LayerTitle(record.name) + ")";
        composite.wrapMode = TextureWrapMode.Repeat;
        composite.filterMode = FilterMode.Trilinear;
        composite.anisoLevel = 4;
        composite.SetPixels32(pixels);
        composite.Apply(true, false);     // 書き出しで PNG にするので読める状態で残す

        state.composite = composite;
        state.picture = picture;
        state.source = source;
        state.pictureStamp = pictureStamp;
        state.compositeVersion = mask.version;
        return composite;
    }

    private static Color32[] White(int count)
    {
        var pixels = new Color32[count];
        var white = new Color32(255, 255, 255, 255);
        for (int i = 0; i < count; i++) pixels[i] = white;
        return pixels;
    }

    private DateTime StampOf(string path, bool linear) =>
        _textures.TryGetValue(path + (linear ? "|linear" : "|srgb"), out CachedTexture cached) ? cached.stamp : default;

    // 色・許容差・マスク画像を変えた後: 色分けし直して合成し直す。
    // 切り抜きが始まる / 終わるときは、Materialを作り直す（切り抜きの設定を元に戻すため）
    private void UpdateMask(Record owner, bool reload)
    {
        bool before = IsCut(owner);
        bool after = Classify(owner, reload);
        if (before != after)
        {
            RebuildAll(owner);
            return;
        }
        if (!after) return;
        foreach (Record target in WithLayers(owner))
        {
            ApplyLook(target, target.material, InfoOf(target), reload);
            Validate(target.material);
        }
    }

    // マテリアルとレイヤーを全て作り直して、1回だけ知らせる
    private void RebuildAll(Record owner)
    {
        foreach (Record target in WithLayers(owner)) Rebuild(target, false);
        if (!IsCut(owner))
            foreach (Record target in WithLayers(owner)) FreeComposite(target);
        MaterialReplaced?.Invoke(owner.name);
    }

    // マスク画像・元の画像が描き直されたら読み直す（Photoshop / Substance で保存したとき）
    private void PollMasks(float time)
    {
        if (time < _nextMaskPoll) return;
        _nextMaskPoll = time + MaskPollInterval;
        foreach (Record owner in _records.Values)
            if (IsCut(owner)) UpdateMask(owner, true);
    }


    // =========================================================
    // 保存・後始末
    // =========================================================

    // 1つのマテリアル（とそのマスク・レイヤー）を保存用のデータにする
    private SavedMaterial ToSaved(Record record)
    {
        var saved = new SavedMaterial
        {
            name = record.name,
            shader = record.shader ?? DefaultShader,
            floats = ToArray(record.floats, (k, v) => new FloatValue { prop = k, value = v }),
            colors = ToArray(record.colors, (k, v) => new VectorValue { prop = k, value = v }),
            vectors = ToArray(record.vectors, (k, v) => new VectorValue { prop = k, value = v }),
            textures = ToArray(record.textures, (k, v) => new TextureValue { prop = k, path = v }),
            mask = record.mask ?? ""
        };
        saved.layers = new SavedLayer[record.layers.Count];
        for (int i = 0; i < record.layers.Count; i++) saved.layers[i] = ToSavedLayer(record.layers[i]);
        saved.variations = ToSavedVariations(record);
        return saved;
    }

    private void ReadSaved(Record record, SavedMaterial saved)
    {
        record.shader = ShaderOf(saved.shader);
        ReadValues(record, saved.floats, saved.colors, saved.vectors, saved.textures);
        record.mask = string.IsNullOrEmpty(saved.mask) ? null : saved.mask;
        ReadSavedVariations(record, saved.variations);
        if (saved.layers == null) return;
        foreach (SavedLayer layer in saved.layers)
            if (layer != null && record.layers.Count < MaxLayers) ReadSavedLayer(record, layer);
    }

    private static string ShaderOf(string saved) =>
        string.IsNullOrEmpty(saved) || saved == DefaultShader ? null : saved;

    private static void ReadValues(Record record, FloatValue[] floats, VectorValue[] colors, VectorValue[] vectors, TextureValue[] textures)
    {
        if (floats != null) foreach (var v in floats) record.floats[v.prop] = v.value;
        if (colors != null) foreach (var v in colors) record.colors[v.prop] = v.value;
        if (vectors != null) foreach (var v in vectors) record.vectors[v.prop] = v.value;
        if (textures != null) foreach (var v in textures) record.textures[v.prop] = v.path;
    }

    // 値・マスク・レイヤーを全て消す（レイヤーのMaterialも捨てる）
    private void ClearValues(Record record)
    {
        record.shader = null;
        record.floats.Clear(); record.colors.Clear(); record.vectors.Clear(); record.textures.Clear();
        record.mask = null;
        foreach (Record layer in record.layers) Forget(layer);
        record.layers.Clear();
        record.variations.Clear();      // 表示中の行（shownVariation）は残す（Undo で戻した後も同じカラバリを見せる）
    }

    private static SavedLayer ToSavedLayer(Record layer) => new SavedLayer
    {
        color = layer.layerColor,
        tolerance = layer.tolerance,
        hidden = layer.hidden,
        shader = layer.shader ?? DefaultShader,
        floats = ToArray(layer.floats, (k, v) => new FloatValue { prop = k, value = v }),
        colors = ToArray(layer.colors, (k, v) => new VectorValue { prop = k, value = v }),
        vectors = ToArray(layer.vectors, (k, v) => new VectorValue { prop = k, value = v }),
        textures = ToArray(layer.textures, (k, v) => new TextureValue { prop = k, path = v })
    };

    private static void ReadSavedLayer(Record owner, SavedLayer saved)
    {
        var layer = new Record
        {
            parent = owner,
            index = owner.layers.Count,
            layerColor = saved.color,
            tolerance = Mathf.Clamp01(saved.tolerance),
            hidden = saved.hidden,
            shader = ShaderOf(saved.shader)
        };
        layer.name = LayerName(owner, layer.index);
        ReadValues(layer, saved.floats, saved.colors, saved.vectors, saved.textures);
        owner.layers.Add(layer);
    }

    // 外したレイヤーのMaterialと画像を捨てる
    private void Forget(Record layer)
    {
        if (layer.material != null)
        {
            _byMaterial.Remove(layer.material);
            UnityEngine.Object.Destroy(layer.material);
            layer.material = null;
        }
        DropMaskState(layer);
    }

    private static void FreeComposite(Record record)
    {
        MaskState state = record.state;
        if (state == null) return;
        if (state.composite != null) UnityEngine.Object.Destroy(state.composite);
        if (state.preview != null) UnityEngine.Object.Destroy(state.preview);
        state.composite = null;
        state.preview = null;
        state.picture = null;
        state.source = "";
        state.compositeVersion = -1;
        state.problem = null;
    }

    private static void DropMaskState(Record record)
    {
        FreeComposite(record);
        record.state = null;
    }
}
