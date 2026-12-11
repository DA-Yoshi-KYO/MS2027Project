using System;
using System.Collections.Generic;
using System.IO;

using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/*
+=====================================
 ファイル名 : CS_MayaPreviewMaterialLibrary
 概要       : Mayaのマテリアル名ごとに、PreviewHost内のMaterialを管理する
              ・初めて見る名前 → HDRP/Lit で自動生成（Mayaのテクスチャ・色を反映）
              ・シェーダーと値は PreviewHost の Inspector で変更する
              ・変更はマテリアル名ごとのJSONに保存（保存先はMayaから SESSION で受け取る）
                → 形やUVを直しても、別のシーンでも、同じ名前なら同じ設定で表示
              ・テクスチャはファイルが上書きされたら自動で読み直す（1秒ごとに更新日時を確認。Substance再書き出し対応）
 作者       : ヨシモト リョウ
 履歴       : 2026/10/10 新規作成 / 自動HDRP/Lit + Inspector編集 + 保存 に変更
              2026/11/22 SDF・ハイトマップはリニアで読む / 書き出したコピーへのパス差し替え
              2026/11/22 トゥーンは特定キャラの調整値ではなくシェーダーの初期値から始める
              2026/11/22 シェーダー内蔵の画像（布の織り目など）を空にしない
              2026/12/09 マスクで塗り分け（色ごとに別シェーダーのレイヤー）。.Mask.cs
              2026/12/10 カラーバリエーション（マスクの色の所だけ色を替えた色違い）。.Variation.cs
              2026/12/11 上書きされた画像を自動で読み直す（入れ直し・exeの開き直しが要らない）
=====================================+
*/

public partial class CS_MayaPreviewMaterialLibrary : IDisposable
{
    // =========================================================
    // 受信データ（Maya → Unity）: Mayaのマテリアルから自動で取れる物だけ
    // =========================================================

    [Serializable]
    public class TextureRef
    {
        // "@base" = ベースカラー、"@normal" = ノーマル
        public string prop;
        public string path;
    }

    [Serializable]
    public class MaterialDef
    {
        public string type;
        public string name;
        public float[] baseColor;
        public TextureRef[] textures;
    }


    // =========================================================
    // 保存データ（PreviewHostで変更した物）
    // =========================================================

    [Serializable]
    private class FloatValue { public string prop; public float value; }

    [Serializable]
    private class VectorValue { public string prop; public Vector4 value; }

    [Serializable]
    private class TextureValue { public string prop; public string path; }

    [Serializable]
    private class SavedMaterial
    {
        public int version = 1;
        public string name;
        public string shader;
        public FloatValue[] floats;
        public VectorValue[] colors;
        public VectorValue[] vectors;
        public TextureValue[] textures;
        public string mask;                   // マスク画像（色ごとにレイヤーを割り当てる）
        public SavedLayer[] layers;           // マスクの色ごとのシェーダーと値
        public SavedVariation[] variations;   // カラーバリエーション（.Variation.cs）
    }


    // =========================================================
    // 内部
    // =========================================================

    public const string DefaultShader = "HDRP/Lit";
    private const float SaveDelay = 0.8f;
    private const string ToonShaderPart = "SHG_NTE_";
    private const string BackThenFrontProp = "_TransparentBackfaceEnable";

    private class ShaderInfo
    {
        public Shader shader;
        public Material defaults;
        public string baseProp;
        public string normalProp;
    }

    private class Record
    {
        public string name;
        public Material material;
        public string shader;                 // null = DefaultShader
        public readonly Dictionary<string, float> floats = new Dictionary<string, float>();
        public readonly Dictionary<string, Color> colors = new Dictionary<string, Color>();
        public readonly Dictionary<string, Vector4> vectors = new Dictionary<string, Vector4>();
        public readonly Dictionary<string, string> textures = new Dictionary<string, string>();
        public float[] mayaColor;
        public string mayaBase;
        public string mayaNormal;
        public bool dirty;

        // マスクのレイヤー（.Mask.cs）。レイヤーは名前 "<マテリアル>@mask1" で、Mayaの値は parent の物を使う
        public Record parent;                 // レイヤーなら描く先のマテリアル、それ以外 null
        public int index;                     // レイヤーの番号（0から）
        public Color layerColor = Color.red;  // このレイヤーになるマスクの色
        public float tolerance;               // 色の許容差（0〜1）
        public bool hidden;                   // 一時的に描かない（そこはベースになる）
        public readonly List<Record> layers = new List<Record>();
        public string mask;                   // マスク画像のファイル
        public MaskState state;               // 色分け・合成した画像

        // カラーバリエーション（.Variation.cs）。親マテリアルだけが持つ
        public readonly List<Variation> variations = new List<Variation>();
        public int shownVariation = -1;       // 表示中の行（-1 = 元の色）。保存しない
        public VariationLook look;            // 表示中のカラバリで差し替えた画像と元の値
    }

    // Mayaの値（色・ベースマップ・ノーマル）はレイヤーも親マテリアルの物を使う
    private static Record MayaSource(Record record) => record.parent ?? record;

    private class CachedTexture
    {
        public Texture2D texture;
        public DateTime stamp;
        public DateTime pending;          // 上書きを見つけた時の更新日時（次の確認でも同じなら読み直す）
    }

    private const float TexturePollInterval = 1f;
    private float _nextTexturePoll;

    private readonly Dictionary<string, ShaderInfo> _shaders =
        new Dictionary<string, ShaderInfo>(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _shaderNames = new List<string>();
    private readonly Dictionary<string, Record> _records =
        new Dictionary<string, Record>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Material, Record> _byMaterial = new Dictionary<Material, Record>();
    private readonly Dictionary<string, CachedTexture> _textures =
        new Dictionary<string, CachedTexture>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _warned = new HashSet<string>();
    private string _folder;
    private float _saveAt = -1f;
    private bool _sceneSync;              // mbを開いた / 接続した直後の受信中

    // 現在のライブラリ（Inspectorから使う）
    public static CS_MayaPreviewMaterialLibrary Current { get; private set; }

    // Materialが作り直された（シェーダー変更・リセット・保存先変更）。引数 = マテリアル名
    public event Action<string> MaterialReplaced;

    public IReadOnlyList<string> ShaderNames => _shaderNames;
    public string Folder => _folder;


    // =========================================================
    // 構築
    // =========================================================

    public CS_MayaPreviewMaterialLibrary(CS_MayaPreviewMaterialCatalog catalog)
    {
        AddShader(Shader.Find(DefaultShader), null);

        if (catalog != null)
        {
            foreach (var entry in catalog.entries)
            {
                if (entry != null && entry.material != null)
                {
                    AddShader(entry.material.shader, entry.material);
                }
            }
        }

        _shaderNames.Sort((a, b) => a == DefaultShader ? -1 : b == DefaultShader ? 1 : string.CompareOrdinal(a, b));
        Current = this;
    }

    private void AddShader(Shader shader, Material defaults)
    {
        if (shader == null || _shaders.ContainsKey(shader.name))
        {
            return;
        }

        var info = new ShaderInfo { shader = shader, defaults = defaults };
        int count = shader.GetPropertyCount();

        for (int i = 0; i < count; i++)
        {
            if (shader.GetPropertyType(i) != ShaderPropertyType.Texture) continue;
            ShaderPropertyFlags flags = shader.GetPropertyFlags(i);
            if (info.baseProp == null && (flags & ShaderPropertyFlags.MainTexture) != 0) info.baseProp = shader.GetPropertyName(i);
            if (info.normalProp == null && (flags & ShaderPropertyFlags.Normal) != 0) info.normalProp = shader.GetPropertyName(i);
        }

        info.baseProp = info.baseProp ?? FirstExisting(shader, "_BaseMap", "_BaseColorMap", "_MainTex");
        info.normalProp = info.normalProp ?? FirstExisting(shader, "_NormalMap", "_BumpMap");
        _shaders.Add(shader.name, info);
        _shaderNames.Add(shader.name);
    }

    private static string FirstExisting(Shader shader, params string[] names)
    {
        foreach (string name in names)
        {
            if (shader.FindPropertyIndex(name) >= 0) return name;
        }
        return null;
    }


    // =========================================================
    // 取得
    // =========================================================

    public Material GetOrCreate(string materialName)
    {
        if (string.IsNullOrEmpty(materialName))
        {
            return null;
        }

        // レイヤーは親マテリアルが作る（名前だけで作らない）
        if (IsLayerKey(materialName))
        {
            return TryFind(materialName, out Record layer) ? layer.material : null;
        }

        if (!_records.TryGetValue(materialName, out Record record))
        {
            record = new Record { name = materialName };
            _records.Add(materialName, record);
            LoadSaved(record);
            Rebuild(record, false);
            foreach (Record layer in record.layers) Rebuild(layer, false);
        }

        return record.material;
    }

    public bool Owns(Material material, out string materialName)
    {
        if (material != null && _byMaterial.TryGetValue(material, out Record record))
        {
            materialName = record.name;
            return true;
        }

        materialName = null;
        return false;
    }

    public bool IsOverridden(string materialName, string prop)
    {
        return TryFind(materialName, out Record r) &&
            (r.floats.ContainsKey(prop) || r.colors.ContainsKey(prop) || r.vectors.ContainsKey(prop) || r.textures.ContainsKey(prop));
    }

    // Inspectorに出すテクスチャパス（変更した物 → Mayaの物 → なし）
    public string TexturePath(string materialName, string prop)
    {
        if (!TryFind(materialName, out Record r)) return "";
        if (r.textures.TryGetValue(prop, out string path)) return path;
        ShaderInfo info = InfoOf(r);
        Record maya = MayaSource(r);
        if (prop == info.baseProp && !string.IsNullOrEmpty(maya.mayaBase)) return maya.mayaBase;
        if (prop == info.normalProp && !string.IsNullOrEmpty(maya.mayaNormal)) return maya.mayaNormal;
        return "";
    }


    // =========================================================
    // Mayaからの更新（色・ベースマップ・ノーマル）。Materialは作り直さない
    // =========================================================

    public void SetMayaData(MaterialDef def)
    {
        if (def == null || string.IsNullOrEmpty(def.name) || IsLayerKey(def.name))
        {
            return;
        }

        GetOrCreate(def.name);
        Record record = _records[def.name];
        // mbを開いた直後に届く値は基準。前のmbと違っても、保存した設定は消さない
        float[] previousColor = _sceneSync ? null : record.mayaColor;
        string previousBase = record.mayaBase, previousNormal = record.mayaNormal;
        record.mayaColor = def.baseColor;
        record.mayaBase = null;
        record.mayaNormal = null;

        if (def.textures != null)
        {
            foreach (TextureRef reference in def.textures)
            {
                if (reference == null || string.IsNullOrEmpty(reference.path)) continue;
                if (reference.prop == "@base") record.mayaBase = reference.path;
                else if (reference.prop == "@normal") record.mayaNormal = reference.path;
            }
        }

        // 後から変えた方が勝つ: Mayaで色・テクスチャを変えたら、exeのInspectorで上書きしていた値より優先する
        // （最初の受信では変更扱いにしない。保存した設定はそのまま）
        ShaderInfo info = InfoOf(record);
        bool changed = false;
        if (previousColor != null && !SameColor(previousColor, record.mayaColor))
            foreach (string prop in new[] { "_BaseColor", "_Color" }) changed |= record.colors.Remove(prop);
        if (previousColor != null && info != null && !string.IsNullOrEmpty(info.baseProp) && previousBase != record.mayaBase)
            changed |= record.textures.Remove(info.baseProp);
        if (previousColor != null && info != null && !string.IsNullOrEmpty(info.normalProp) && previousNormal != record.mayaNormal)
            changed |= record.textures.Remove(info.normalProp);
        if (changed)
        {
            RebuildAll(record);     // レイヤーもMayaの値を使う
            MarkDirty(record);
            return;
        }

        foreach (Record target in WithLayers(record))
        {
            ShaderInfo targetInfo = InfoOf(target);
            ApplyMaya(target, target.material, targetInfo);
            ApplyLook(target, target.material, targetInfo, true);   // 画像が書き直されたかもしれない
            Validate(target.material);
        }
    }


    private static bool SameColor(float[] a, float[] b)
    {
        if (a == null || b == null || a.Length != b.Length) return a == b;
        for (int i = 0; i < a.Length; i++) if (Mathf.Abs(a[i] - b[i]) > 1e-4f) return false;
        return true;
    }


    // =========================================================
    // Inspectorからの変更（記録して保存）
    // =========================================================

    public void SetShader(string materialName, string shaderName)
    {
        if (!TryFind(materialName, out Record record)) return;
        record.shader = string.Equals(shaderName, DefaultShader, StringComparison.OrdinalIgnoreCase) ? null : shaderName;
        Rebuild(record, true);
        MarkDirty(record);
    }

    public void SetFloat(string materialName, string prop, float value)
    {
        if (!TryFind(materialName, out Record record)) return;
        record.floats[prop] = value;
        SetNumber(record.material, prop, value);
        AfterEdit(record);
    }

    public void SetColor(string materialName, string prop, Color value)
    {
        if (!TryFind(materialName, out Record record)) return;
        record.colors[prop] = value;
        record.material.SetColor(prop, value);
        AfterEdit(record);
    }

    public void SetVector(string materialName, string prop, Vector4 value)
    {
        if (!TryFind(materialName, out Record record)) return;
        record.vectors[prop] = value;
        record.material.SetVector(prop, value);
        AfterEdit(record);
    }

    // path が空 = 変更を取り消す（Mayaのテクスチャ / なし に戻る）
    public void SetTexture(string materialName, string prop, string path)
    {
        if (!TryFind(materialName, out Record record)) return;

        if (string.IsNullOrEmpty(path))
        {
            record.textures.Remove(prop);
            record.material.SetTexture(prop, null);
            ApplyMaya(record, record.material, InfoOf(record));
        }
        else
        {
            Texture2D texture = LoadTexture(path, IsLinear(prop, InfoOf(record)));
            if (texture == null) return;
            record.textures[prop] = path;
            record.material.SetTexture(prop, texture);
        }

        AfterEdit(record);
    }

    // 値を変えた後: マスクで切り抜く設定を保ち（ベースマップを変えたら合成し直す）、キーワードを合わせて保存
    private void AfterEdit(Record record)
    {
        ApplyLook(record, record.material, InfoOf(record), false);
        Validate(record.material);
        MarkDirty(record);
    }

    // =========================================================
    // Undo / 書き出し用: シェーダーと変更値をJSONで取り出す / 戻す
    // =========================================================

    // レイヤーの名前でも、親マテリアル（マスクとレイヤー全部を含む）の状態を返す
    public string Snapshot(string materialName)
    {
        if (!TryFind(materialName, out Record record)) return "";
        return JsonUtility.ToJson(ToSaved(MayaSource(record)));
    }

    public void Restore(string materialName, string json)
    {
        if (string.IsNullOrEmpty(materialName)) return;
        materialName = OwnerOf(materialName);
        GetOrCreate(materialName);
        if (!_records.TryGetValue(materialName, out Record record)) return;
        ClearValues(record);
        if (!string.IsNullOrEmpty(json))
        {
            var saved = JsonUtility.FromJson<SavedMaterial>(json);
            if (saved != null) ReadSaved(record, saved);
        }
        RebuildAll(record);
        MarkDirty(record);
    }

    // Snapshot の中のテクスチャのパスを差し替える（書き出したコピーを使うとき）
    public static string Relocate(string json, IDictionary<string, string> paths)
    {
        if (string.IsNullOrEmpty(json)) return json;
        var saved = JsonUtility.FromJson<SavedMaterial>(json);
        if (saved == null) return json;
        var textures = new Dictionary<string, string>();
        if (saved.textures != null) foreach (var v in saved.textures) textures[v.prop] = v.path;
        foreach (var pair in paths) textures[pair.Key] = pair.Value;
        saved.textures = ToArray(textures, (k, v) => new TextureValue { prop = k, path = v });
        return JsonUtility.ToJson(saved);
    }

    public IEnumerable<string> MaterialNames => _records.Keys;

    public Material MaterialOf(string materialName) =>
        TryFind(materialName, out Record record) ? record.material : null;

    // テクスチャのファイルパス（変更した物 → Mayaの物）。無ければ ""
    public string SourcePath(string materialName, string prop) => TexturePath(materialName, prop);

    public bool IsNormalProp(string materialName, string prop) =>
        TryFind(materialName, out Record record) && InfoOf(record)?.normalProp == prop;

    public bool IsLinearProp(string materialName, string prop) =>
        TryFind(materialName, out Record record) && IsLinear(prop, InfoOf(record));


    // SESSION から最初のメッシュまで = そのmbの今の状態（編集ではない）
    public void BeginSceneSync() => _sceneSync = true;
    public void EndSceneSync() => _sceneSync = false;

    // シェーダーと値の変更を捨てて HDRP/Lit + Maya の状態に戻す（マスクとレイヤーは残す。レイヤーはそのレイヤーだけ）
    public void ResetMaterial(string materialName)
    {
        if (!TryFind(materialName, out Record record)) return;
        record.shader = null;
        record.floats.Clear(); record.colors.Clear(); record.vectors.Clear(); record.textures.Clear();
        Rebuild(record, true);
        MarkDirty(record);
    }


    // =========================================================
    // 保存先（Mayaのプロジェクトごと）
    // =========================================================

    public void SetFolder(string folder)
    {
        folder = string.IsNullOrEmpty(folder) ? null : folder.Replace('\\', '/');
        if (string.Equals(folder, _folder, StringComparison.OrdinalIgnoreCase)) return;

        SaveDirty();
        _folder = folder;

        foreach (Record record in new List<Record>(_records.Values))
        {
            ClearValues(record);
            LoadSaved(record);
            RebuildAll(record);
        }

        Debug.Log("Maya Preview Material : 保存先 " + (_folder ?? "(なし)"));
    }

    // 毎フレーム呼ぶ。変更から少し待ってまとめて保存。画像・マスク画像が描き直されたら読み直す
    public void Tick(float time)
    {
        if (_saveAt >= 0f && time >= _saveAt)
        {
            SaveDirty();
        }
        PollTextures(time);
        PollMasks(time);
        PollVariations(time);
    }

    // レイヤーの変更は親マテリアルのファイルに保存する
    private void MarkDirty(Record record)
    {
        MayaSource(record).dirty = true;
        _saveAt = Time.unscaledTime + SaveDelay;
    }

    public void SaveDirty()
    {
        _saveAt = -1f;
        if (_folder == null) return;

        foreach (Record record in _records.Values)
        {
            if (!record.dirty) continue;
            record.dirty = false;
            string path = PathOf(record.name);

            try
            {
                bool empty = record.shader == null && record.floats.Count == 0 && record.colors.Count == 0 &&
                    record.vectors.Count == 0 && record.textures.Count == 0 &&
                    string.IsNullOrEmpty(record.mask) && record.layers.Count == 0 && record.variations.Count == 0;
                if (empty)
                {
                    if (File.Exists(path)) File.Delete(path);
                    continue;
                }

                Directory.CreateDirectory(_folder);
                File.WriteAllText(path, JsonUtility.ToJson(ToSaved(record), true));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("Maya Preview Material : 保存失敗 " + path + "\n" + exception.Message);
            }
        }
    }

    private void LoadSaved(Record record)
    {
        if (_folder == null) return;
        string path = PathOf(record.name);
        if (!File.Exists(path)) return;

        try
        {
            var saved = JsonUtility.FromJson<SavedMaterial>(File.ReadAllText(path));
            if (saved == null) return;
            ReadSaved(record, saved);
        }
        catch (Exception exception)
        {
            Debug.LogWarning("Maya Preview Material : 読み込み失敗 " + path + "\n" + exception.Message);
        }
    }

    private string PathOf(string materialName)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) materialName = materialName.Replace(c, '_');
        return _folder + "/" + materialName + ".json";
    }

    private static T[] ToArray<TValue, T>(Dictionary<string, TValue> source, Func<string, TValue, T> make)
    {
        var result = new T[source.Count];
        int i = 0;
        foreach (var pair in source) result[i++] = make(pair.Key, pair.Value);
        return result;
    }


    // =========================================================
    // Material生成・反映
    // =========================================================

    private ShaderInfo InfoOf(Record record)
    {
        if (record.shader != null && _shaders.TryGetValue(record.shader, out ShaderInfo info)) return info;
        if (record.shader != null) Warn("shader:" + record.shader, "Maya Preview Material : シェーダー \"" + record.shader + "\" がビルドにありません。" + DefaultShader + " を使います。");
        return _shaders.TryGetValue(DefaultShader, out info) ? info : null;
    }

    private void Rebuild(Record record, bool notify)
    {
        ShaderInfo info = InfoOf(record);
        if (info == null) return;

        Material material = info.defaults != null ? new Material(info.defaults) : new Material(info.shader);
        material.name = record.name;

        // テンプレート元のテクスチャは持ち込まない
        int count = info.shader.GetPropertyCount();
        for (int i = 0; i < count; i++)
        {
            if (info.shader.GetPropertyType(i) == ShaderPropertyType.Texture && IsSlot(info.shader, i))
            {
                material.SetTexture(info.shader.GetPropertyName(i), null);
            }
        }

        if (info.shader.name.Contains(ToonShaderPart)) StartFromShaderDefaults(material, info.shader);
        ApplyMaya(record, material, info);

        foreach (var pair in record.floats) if (material.HasProperty(pair.Key)) SetNumber(material, pair.Key, pair.Value);
        foreach (var pair in record.colors) if (material.HasProperty(pair.Key)) material.SetColor(pair.Key, pair.Value);
        foreach (var pair in record.vectors) if (material.HasProperty(pair.Key)) material.SetVector(pair.Key, pair.Value);
        foreach (var pair in record.textures)
        {
            if (!material.HasProperty(pair.Key)) continue;
            Texture2D texture = LoadTexture(pair.Value, IsLinear(pair.Key, info));
            if (texture != null) material.SetTexture(pair.Key, texture);
        }

        ApplyLook(record, material, info, false);   // マスクで切り抜き、カラバリを表示中なら色を替える
        Validate(material);

        Material previous = record.material;
        if (previous != null) _byMaterial.Remove(previous);
        record.material = material;
        _byMaterial[material] = record;

        // レイヤーは親マテリアルの名前で知らせる（そのマテリアルを使うメッシュが描き直す）
        if (notify) MaterialReplaced?.Invoke(MayaSource(record).name);
        if (previous != null) UnityEngine.Object.Destroy(previous);
    }

    // テンプレートのMaterialは描画設定（キュー・キーワード）のために複製しているだけ。
    // そのMaterialのキャラ用に調整された値は使わず、シェーダーの初期値に戻す。
    private static void StartFromShaderDefaults(Material material, Shader shader)
    {
        int count = shader.GetPropertyCount();
        for (int i = 0; i < count; i++)
        {
            if ((shader.GetPropertyFlags(i) & ShaderPropertyFlags.HideInInspector) != 0) continue;
            string prop = shader.GetPropertyName(i);
            switch (shader.GetPropertyType(i))
            {
                case ShaderPropertyType.Float:
                case ShaderPropertyType.Range:
                    material.SetFloat(prop, shader.GetPropertyDefaultFloatValue(i));
                    break;
                case ShaderPropertyType.Color:
                    material.SetColor(prop, shader.GetPropertyDefaultVectorValue(i));
                    break;
                case ShaderPropertyType.Vector:
                    material.SetVector(prop, shader.GetPropertyDefaultVectorValue(i));
                    break;
            }
        }
        // Mayaは +Z が正面。受信時にZを反転するので、Unity側では -Z が正面、+X が画像の右。
        // 違う向きのモデルは「顔の向き」「SDFの左右を反転」で合わせる。
        if (material.HasProperty("_FaceFront")) material.SetVector("_FaceFront", new Vector4(0f, 0f, -1f, 0f));
        if (material.HasProperty("_FaceRight")) material.SetVector("_FaceRight", new Vector4(1f, 0f, 0f, 0f));
        // 目は半透明・両面で奥行きを書かない。閉じた眼球でも裏面が表に重ならないよう、裏→表の順に描く
        if (shader.name == CS_MayaPreviewMeshData.EyeShader && material.HasProperty(BackThenFrontProp))
            material.SetFloat(BackThenFrontProp, 1f);
    }

    // Mayaの色・テクスチャ（Inspectorで変更したプロパティは上書きしない）
    private void ApplyMaya(Record record, Material material, ShaderInfo info)
    {
        if (material == null || info == null) return;
        Record maya = MayaSource(record);

        if (maya.mayaColor != null && maya.mayaColor.Length >= 3)
        {
            // Maya stores colours scene-linear (colour management on); SetColor expects sRGB.
            Color color = new Color(maya.mayaColor[0], maya.mayaColor[1], maya.mayaColor[2],
                maya.mayaColor.Length > 3 ? maya.mayaColor[3] : 1f).gamma;
            string colorProp = material.HasProperty("_BaseColor") ? "_BaseColor" : material.HasProperty("_Color") ? "_Color" : null;
            if (colorProp != null && !record.colors.ContainsKey(colorProp)) material.SetColor(colorProp, color);
        }

        SetMayaTexture(record, material, info.baseProp, maya.mayaBase, false);
        SetMayaTexture(record, material, info.normalProp, maya.mayaNormal, true);
    }

    private void SetMayaTexture(Record record, Material material, string prop, string path, bool linear)
    {
        if (string.IsNullOrEmpty(prop) || !material.HasProperty(prop) || record.textures.ContainsKey(prop)) return;
        material.SetTexture(prop, string.IsNullOrEmpty(path) ? null : LoadTexture(path, linear));
    }

    // 人が画像を入れる枠か。シェーダー内蔵の画像（NonModifiableTextureData）には非表示の印が付かないので別に見る。
    public static bool IsSlot(Shader shader, int index) =>
        (shader.GetPropertyFlags(index) & (ShaderPropertyFlags.HideInInspector | ShaderPropertyFlags.NonModifiableTextureData)) == 0;

    private static void SetNumber(Material material, string prop, float value)
    {
        Shader shader = material.shader;
        int index = shader.FindPropertyIndex(prop);
        if (index >= 0 && shader.GetPropertyType(index) == ShaderPropertyType.Int) material.SetInteger(prop, Mathf.RoundToInt(value));
        else material.SetFloat(prop, value);
    }

    private void Validate(Material material)
    {
        if (material == null) return;
        try
        {
            // HDRPのキーワード（_NORMALMAP 等）をプロパティに合わせる
            HDMaterial.ValidateMaterial(material);
        }
        catch (Exception exception)
        {
            Warn("validate:" + material.shader.name, "Maya Preview Material : ValidateMaterial 失敗\n" + exception.Message);
        }
    }

    private static bool IsLinear(string prop, ShaderInfo info)
    {
        if (info != null && prop == info.normalProp) return true;
        if (info != null && prop == info.baseProp) return false;
        if (CS_MayaPreviewExport.IsDataMap(prop)) return true;
        string lower = prop.ToLowerInvariant();
        return !(lower.Contains("color") || lower.Contains("albedo") || lower.Contains("emiss") || lower.Contains("base"));
    }


    // =========================================================
    // テクスチャ読み込み（PNG / JPG）
    // =========================================================

    private Texture2D LoadTexture(string path, bool linear)
    {
        if (!File.Exists(path))
        {
            Warn("missing:" + path, "Maya Preview Material : テクスチャが見つかりません " + path);
            return null;
        }

        string key = path + (linear ? "|linear" : "|srgb");
        DateTime stamp = File.GetLastWriteTimeUtc(path);

        if (_textures.TryGetValue(key, out CachedTexture cached) && cached.texture != null && cached.stamp == stamp)
        {
            return cached.texture;
        }

        // 同じオブジェクトを読み直すので、使っているMaterialも自動で更新される
        Texture2D texture = cached != null && cached.texture != null
            ? cached.texture
            : new Texture2D(2, 2, TextureFormat.RGBA32, true, linear);

        try
        {
            if (!texture.LoadImage(File.ReadAllBytes(path), false))
            {
                Warn("format:" + path, "Maya Preview Material : PNG / JPG 以外は読み込めません " + path);
                return null;
            }
        }
        catch (IOException exception)
        {
            Debug.LogWarning("Maya Preview Material : 読み込み失敗 " + path + "\n" + exception.Message);
            return cached?.texture;
        }

        texture.name = Path.GetFileName(path);
        texture.wrapMode = TextureWrapMode.Repeat;
        texture.filterMode = FilterMode.Trilinear;
        texture.anisoLevel = 4;
        _textures[key] = new CachedTexture { texture = texture, stamp = stamp };
        return texture;
    }

    // 読み込んだ画像のファイルが上書きされたら読み直す。同じTexture2Dに読み直すので、使っているMaterialはそのまま変わる。
    // 書き込み途中を読まないよう、更新日時が1回の確認の間変わらず、ファイルの終わりまで書けている時だけ読む
    private void PollTextures(float time)
    {
        if (time < _nextTexturePoll) return;
        _nextTexturePoll = time + TexturePollInterval;

        List<string> changed = null;
        foreach (KeyValuePair<string, CachedTexture> pair in _textures)
        {
            CachedTexture cached = pair.Value;
            if (cached.texture == null) continue;
            string path = pair.Key.Substring(0, pair.Key.LastIndexOf('|'));
            DateTime stamp;
            try
            {
                if (!File.Exists(path)) continue;
                stamp = File.GetLastWriteTimeUtc(path);
            }
            catch (Exception)
            {
                continue;
            }
            if (stamp == cached.stamp) { cached.pending = default; continue; }
            if (stamp != cached.pending) { cached.pending = stamp; continue; }
            (changed ??= new List<string>()).Add(pair.Key);
        }
        if (changed == null) return;

        foreach (string key in changed)
        {
            int bar = key.LastIndexOf('|');
            string path = key.Substring(0, bar);
            if (!IsWhole(path)) continue;
            LoadTexture(path, key.Substring(bar + 1) == "linear");
            Debug.Log("Maya Preview Material : 画像を読み直しました " + path);
        }
    }

    // PNG は IEND、JPG は FFD9 で終わっているか（書き込み途中のファイルを読まない）
    private static bool IsWhole(string path)
    {
        try
        {
            byte[] data = File.ReadAllBytes(path);
            int n = data.Length;
            if (n > 12 && data[0] == 0x89 && data[1] == 0x50)
                return data[n - 8] == 0x49 && data[n - 7] == 0x45 && data[n - 6] == 0x4E && data[n - 5] == 0x44;
            if (n > 4 && data[0] == 0xFF && data[1] == 0xD8)
                return data[n - 2] == 0xFF && data[n - 1] == 0xD9;
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private void Warn(string key, string message)
    {
        if (_warned.Add(key)) Debug.LogWarning(message);
    }


    // =========================================================
    // 破棄
    // =========================================================

    public void Dispose()
    {
        SaveDirty();
        foreach (Record record in _records.Values)
        {
            foreach (Record layer in record.layers) Forget(layer);
            DropMaskState(record);
            DropVariationLook(record);
            if (record.material != null) UnityEngine.Object.Destroy(record.material);
        }
        if (_gapMaterial != null) UnityEngine.Object.Destroy(_gapMaterial);
        foreach (CachedTexture cached in _textures.Values)
        {
            if (cached.texture != null) UnityEngine.Object.Destroy(cached.texture);
        }
        _records.Clear();
        _byMaterial.Clear();
        _textures.Clear();
        if (Current == this) Current = null;
    }
}
