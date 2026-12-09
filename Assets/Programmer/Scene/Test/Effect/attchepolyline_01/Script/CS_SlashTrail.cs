using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/*
 * 武器を振った跡に帯(ポリライン)のメッシュを作って、斬撃の軌跡を描く
 * 描くのは SH_SlashTrail(MT_SlashTrail)
 *
 * 制作者：吉本竜
 */

// ========================================
/*
 * メモ
 * ・キャラクターの一番上に付ける。Begin() で出し始め、End() で出すのをやめる(出た帯は Lifetime 秒で消える)
 *   Play(秒) は、その秒数だけ出す
 * ・帯は「根元(Base)」と「刃先(Tip)」の2点を毎フレーム記録してつなぐ
 *   - Base / Tip を入れていれば、それを使う
 *   - 空なら、名前に「武器メッシュの名前」を含むメッシュ(「除外する名前」を含む物は除く)の形から自動で決める
 *     メッシュの一番長い向きを武器の向きとし、両端のうち横に張り出している方(刃のある方)を刃先にする
 *     (端から長さの「刃を探す範囲」以内の頂点が、武器の中ほどの芯からどれだけ離れているかで比べる)
 *     逆になったら「刃先を反対にする」を ON にする
 *   - 刃が柄と直角に大きく張り出している武器(鎌など。張り出しが長さの「横向きの刃とみなす張り出し」以上)は、
 *     柄の端(刃の付け根)→ 刃の一番張り出した点 を帯にする。根元は「根元の位置(横向きの刃)」
 *     そうでない武器(剣など)は、柄の向きのまま 持ち手側の端 → 刃先 を帯にする。根元は「根元の位置(まっすぐの刃)」
 *   - 刃先は「刃先を延ばす倍率」の分だけ延ばせる(1 で武器の長さどおり。大きくすると帯が大きくなる)
 * ・帯の位置(刃先そのものではなく、刃の周り・前に出す)
 *   キャラクターの中心(足元から「中心の高さ」)から見て、記録した点を「外へ広げる倍率」倍に外へ広げ、
 *   キャラクターの前へ「前へずらす距離」だけずらす。倍率 1 / 距離 0 で刃の位置そのまま
 * ・記録した点の間は Catmull-Rom でなめらかにつなぐ(Subdivisions)。速く振っても角ばらない
 * ・「状態を画面に出す」が ON なら、画面左上に状態(武器・記録中か・点の数)を出し、根元〜刃先を線で描く(Scene ビュー)
 * ・帯のメッシュはワールド座標で作る(キャラクターの子にはしない。動いても帯がついてこないように)
 */
// ========================================

[DefaultExecutionOrder(100)] // 武器の位置が決まった後(LateUpdate)に記録する
public class CS_SlashTrail : MonoBehaviour
{
    [Header("武器(空なら自動)")]
    [SerializeField, CS_Label("帯の根元"), Tooltip("帯の内側の端。空なら武器メッシュの形から自動で作る")]
    private Transform _base;
    [SerializeField, CS_Label("帯の刃先"), Tooltip("帯の外側の端。空なら武器メッシュの形から自動で作る")]
    private Transform _tip;
    [SerializeField, CS_Label("武器メッシュの名前"), Tooltip("名前にこの文字を含むメッシュを武器として探す")]
    private string _weaponKeyword = "Weapon";
    [SerializeField, CS_Label("除外する名前(,区切り)"), Tooltip("名前にこの文字を含むメッシュは武器として使わない(アウトラインなど)")]
    private string _excludeNameList = "Outline";
    [SerializeField, CS_Label("根元の位置(まっすぐの刃)", 0.0f, 1.0f), Tooltip("持ち手側の端(0)〜刃先(1)のどこから帯を出すか")]
    private float _baseRatio = 0.3f;
    [SerializeField, CS_Label("刃先を延ばす倍率"), Tooltip("根元→刃先 の長さを何倍にするか。1 で武器の長さどおり")]
    private float _tipExtend = 1.15f;
    [SerializeField, CS_Label("刃を探す範囲", 0.05f, 0.5f), Tooltip("両端から武器の長さのこの割合までを見て、どちらに刃があるか決める")]
    private float _bladeSearchRatio = 0.2f;
    [SerializeField, CS_Label("刃先を反対にする"), Tooltip("自動で決めた刃先と持ち手が逆だった時に ON")]
    private bool _flipTip = false;
    [SerializeField, CS_Label("横向きの刃とみなす張り出し", 0.0f, 1.0f), Tooltip("刃が柄から武器の長さのこの割合以上 張り出していたら、鎌のような横向きの刃として扱う")]
    private float _sideBladeThreshold = 0.15f;
    [SerializeField, CS_Label("根元の位置(横向きの刃)", 0.0f, 1.0f), Tooltip("刃の付け根(0)〜刃の先(1)のどこから帯を出すか")]
    private float _sideBladeBaseRatio = 0.0f;

    [Header("帯の位置")]
    [SerializeField, CS_Label("中心の高さ(m)"), Tooltip("帯を広げる中心。足元からの高さ")]
    private float _pivotHeight = 1.0f;
    [SerializeField, CS_Label("外へ広げる倍率"), Tooltip("中心から見て、刃の位置を何倍外へ広げるか。1 で刃の位置そのまま")]
    private float _radiusScale = 1.35f;
    [SerializeField, CS_Label("前へずらす距離(m)"), Tooltip("キャラクターの前へ帯をずらす距離")]
    private float _forwardOffset = 0.3f;

    [Header("帯")]
    [SerializeField, CS_Label("マテリアル"), Tooltip("空ならエディタでは MT_SlashTrail を探して使う")]
    private Material _material;
    [SerializeField, CS_Label("残る時間(秒)"), Tooltip("記録した点が消えるまでの時間。長いほど帯が長く残る")]
    private float _lifetime = 0.25f;
    [SerializeField, CS_Label("なめらかさ(分割数)", 1, 12), Tooltip("記録した点の間を何分割して曲線でつなぐか")]
    private int _subdivisions = 6;
    [SerializeField, CS_Label("記録する最小の移動(m)"), Tooltip("刃先がこれ以上動いたフレームだけ点を記録する")]
    private float _minSampleDistance = 0.01f;
    [SerializeField, CS_Label("記録する点の最大数"), Tooltip("これを超えたら古い点から捨てる")]
    private int _maxSamples = 64;

    [Header("確認用")]
    [SerializeField, CS_Label("状態を画面に出す"), Tooltip("画面左上に状態を出し、Scene ビューに 根元〜刃先 の線を描く")]
    private bool _showDebug = true;

    private struct Sample
    {
        public Vector3 basePos;
        public Vector3 tipPos;
        public float time;
        public bool strokeStart;   // ここから新しい帯(1つ古い点とはつながない)
    }

    private readonly List<Sample> _samples = new List<Sample>();
    private readonly List<Vector3> _vertices = new List<Vector3>();
    private readonly List<Vector2> _uvs = new List<Vector2>();
    private readonly List<Color> _colors = new List<Color>();
    private readonly List<int> _indices = new List<int>();

    private GameObject _meshObject;
    private Mesh _mesh;
    private MeshRenderer _meshRenderer;
    private bool _emitting;
    private bool _nextIsStrokeStart;
    private float _stopTime = -1.0f;   // Play(秒) で止める時刻(-1 は止めない)
    private string _setupInfo = "未設定";
    private const string DefaultShaderName = "MS2027/Effect/SH_SlashTrail";
    private int _beginCount;

    public bool IsEmitting => _emitting;

    public void Begin()
    {
        _beginCount++;
        if (!_emitting) _nextIsStrokeStart = true;   // 前に出した帯(消えかけ)とはつながない
        _emitting = true;
        _stopTime = -1.0f;
    }

    public void End()
    {
        _emitting = false;
    }

    public void Play(float duration)
    {
        Begin();
        _stopTime = Time.time + duration;
    }

    private void Awake()
    {
        if (_base == null || _tip == null) SetupFromWeaponMesh();
        else _setupInfo = "Base / Tip 手動";
        if (_material == null)
        {
#if UNITY_EDITOR
            // マテリアルが空なら、エディタでは MT_SlashTrail を探して使う
            foreach (string guid in UnityEditor.AssetDatabase.FindAssets("MT_SlashTrail t:Material"))
            {
                _material = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid));
                if (_material != null) { _setupInfo += " / マテリアル自動(MT_SlashTrail)"; break; }
            }
#endif
        }
        if (_material == null)
        {
            // 見つからなければシェーダーから作る(テクスチャが無いので白い帯になる)
            Shader shader = Shader.Find(DefaultShaderName);
            if (shader != null)
            {
                _material = new Material(shader) { name = "SlashTrail (自動)" };
                _setupInfo += " / マテリアル自動";
            }
            else _setupInfo += " / マテリアルが空(シェーダーも見つからない)";
        }
        Debug.Log($"[CS_SlashTrail] {_setupInfo}", this);

        _mesh = new Mesh { name = "SlashTrail" };
        _mesh.MarkDynamic();

        _meshObject = new GameObject(name + "_SlashTrail");
        _meshObject.hideFlags = HideFlags.DontSave;
        _meshObject.AddComponent<MeshFilter>().sharedMesh = _mesh;
        _meshRenderer = _meshObject.AddComponent<MeshRenderer>();
        _meshRenderer.sharedMaterial = _material;
        _meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
        _meshRenderer.receiveShadows = false;
        _meshRenderer.lightProbeUsage = LightProbeUsage.Off;
        _meshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        _meshRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
    }

    private void OnDisable()
    {
        _samples.Clear();
        _emitting = false;
        if (_mesh != null) _mesh.Clear();
    }

    private void OnDestroy()
    {
        if (_meshObject != null) Destroy(_meshObject);
        if (_mesh != null) Destroy(_mesh);
    }

    // ボーンの更新が終わった後に記録する
    private void LateUpdate()
    {
        float now = Time.time;
        if (_stopTime >= 0.0f && now >= _stopTime) End();

        // 古い点を捨てる
        while (_samples.Count > 0 && now - _samples[0].time > _lifetime) _samples.RemoveAt(0);

        if (_emitting && _base != null && _tip != null)
        {
            Vector3 b = _base.position;
            Vector3 t = b + (_tip.position - b) * _tipExtend;
            b = Spread(b);
            t = Spread(t);
            bool moved = _samples.Count == 0
                || (_samples[_samples.Count - 1].tipPos - t).sqrMagnitude > _minSampleDistance * _minSampleDistance;
            if (moved)
            {
                _samples.Add(new Sample { basePos = b, tipPos = t, time = now, strokeStart = _nextIsStrokeStart });
                _nextIsStrokeStart = false;
                if (_samples.Count > _maxSamples) _samples.RemoveAt(0);
            }
        }

        BuildMesh(now);

        if (_showDebug && _base != null && _tip != null)
            Debug.DrawLine(_base.position, _base.position + (_tip.position - _base.position) * _tipExtend, _emitting ? Color.red : Color.yellow);
    }

    // キャラクターの中心から外へ広げ、前へずらす
    private Vector3 Spread(Vector3 p)
    {
        Vector3 pivot = transform.position + Vector3.up * _pivotHeight;
        return pivot + (p - pivot) * _radiusScale + transform.forward * _forwardOffset;
    }

    private void OnGUI()
    {
        if (!_showDebug) return;
        GUI.Label(new Rect(10, 10, 900, 22), $"[SlashTrail] {_setupInfo}");
        GUI.Label(new Rect(10, 30, 900, 22), $"記録中: {_emitting}   Begin回数: {_beginCount}   点の数: {_samples.Count}   頂点: {(_mesh != null ? _mesh.vertexCount : 0)}");
        if (_base != null && _tip != null)
            GUI.Label(new Rect(10, 50, 900, 22), $"刃先の位置: {_tip.position:F2}   根元〜刃先: {Vector3.Distance(_base.position, _tip.position):F2}m");
    }

    private void BuildMesh(float now)
    {
        _mesh.Clear();
        if (_samples.Count < 2) return;

        _vertices.Clear();
        _uvs.Clear();
        _colors.Clear();
        _indices.Clear();

        // 新しい点(先頭)から古い点(尾)の順に並べる
        int count = _samples.Count;
        int segments = (count - 1) * _subdivisions;
        for (int k = 0; k <= segments; k++)
        {
            // k=0 が一番新しい点
            float f = (float)k / _subdivisions;
            int seg = Mathf.Min((int)f, count - 2);
            float t = f - seg;

            // 新しい順のインデックスを、リストのインデックスに直す
            int i1 = count - 1 - seg;
            int i2 = i1 - 1;
            int i0 = Mathf.Min(i1 + 1, count - 1);
            int i3 = Mathf.Max(i2 - 1, 0);
            // 帯の切れ目の向こうの点は、曲線の計算に使わない
            if (_samples[i0].strokeStart && i0 != i1) i0 = i1;
            if (_samples[i2].strokeStart) i3 = i2;
            // 1つ前の頂点とこの頂点の間が、切れ目をまたぐ区間か
            int midSeg = Mathf.Min((int)((k - 0.5f) / _subdivisions), count - 2);
            bool gap = k > 0 && _samples[count - 1 - midSeg].strokeStart;

            Vector3 bp = CatmullRom(_samples[i0].basePos, _samples[i1].basePos, _samples[i2].basePos, _samples[i3].basePos, t);
            Vector3 tp = CatmullRom(_samples[i0].tipPos, _samples[i1].tipPos, _samples[i2].tipPos, _samples[i3].tipPos, t);
            float time = Mathf.Lerp(_samples[i1].time, _samples[i2].time, t);

            float u = (float)k / segments;
            float life = 1.0f - Mathf.Clamp01((now - time) / _lifetime);
            Color c = new Color(1, 1, 1, life);

            _vertices.Add(bp);
            _vertices.Add(tp);
            _uvs.Add(new Vector2(u, 0));
            _uvs.Add(new Vector2(u, 1));
            _colors.Add(c);
            _colors.Add(c);

            if (k > 0 && !gap)
            {
                int v = k * 2;
                _indices.Add(v - 2); _indices.Add(v - 1); _indices.Add(v);
                _indices.Add(v - 1); _indices.Add(v + 1); _indices.Add(v);
            }
        }

        _mesh.SetVertices(_vertices);
        _mesh.SetUVs(0, _uvs);
        _mesh.SetColors(_colors);
        _mesh.SetTriangles(_indices, 0);
        _mesh.RecalculateBounds();
    }

    private static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float t2 = t * t;
        float t3 = t2 * t;
        return 0.5f * ((2.0f * p1) + (-p0 + p2) * t + (2.0f * p0 - 5.0f * p1 + 4.0f * p2 - p3) * t2 + (-p0 + 3.0f * p1 - 3.0f * p2 + p3) * t3);
    }

    // 武器メッシュの形から Base / Tip を作る
    private void SetupFromWeaponMesh()
    {
        Renderer weapon = FindWeaponRenderer();
        if (weapon == null)
        {
            _setupInfo = $"名前に「{_weaponKeyword}」を含むメッシュが見つからない";
            Debug.LogWarning($"[CS_SlashTrail] 名前に「{_weaponKeyword}」を含むメッシュが見つかりません。Base / Tip を入れてください", this);
            return;
        }

        // 武器の頂点をワールド座標で取る
        Vector3[] worldVerts;
        Transform holder;
        if (weapon is SkinnedMeshRenderer smr)
        {
            Mesh baked = new Mesh();
            smr.BakeMesh(baked, true);
            Vector3[] local = baked.vertices;
            Destroy(baked);
            worldVerts = new Vector3[local.Length];
            Transform tr = smr.transform;
            for (int i = 0; i < local.Length; i++) worldVerts[i] = tr.position + tr.rotation * local[i];
            holder = smr.rootBone != null ? smr.rootBone : smr.transform;
        }
        else
        {
            MeshFilter mf = weapon.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable)
            {
                _setupInfo = "武器メッシュの頂点が読めない(Read/Write)";
                Debug.LogWarning("[CS_SlashTrail] 武器メッシュの頂点が読めません(Read/Write)。Base / Tip を入れてください", this);
                return;
            }
            Vector3[] local = mf.sharedMesh.vertices;
            worldVerts = new Vector3[local.Length];
            for (int i = 0; i < local.Length; i++) worldVerts[i] = weapon.transform.TransformPoint(local[i]);
            holder = weapon.transform;
        }
        if (worldVerts.Length == 0) return;

        // 持ち手(ボーン)の空間で、一番長い向きを探す
        Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
        Vector3[] holderVerts = new Vector3[worldVerts.Length];
        for (int i = 0; i < worldVerts.Length; i++)
        {
            Vector3 p = holder.InverseTransformPoint(worldVerts[i]);
            holderVerts[i] = p;
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        Vector3 size = max - min;
        int axis = size.x >= size.y && size.x >= size.z ? 0 : (size.y >= size.z ? 1 : 2);

        // 横に張り出している端(刃のある方)を刃先にする
        Vector3 core = AverageNear(holderVerts, axis, (min[axis] + max[axis]) * 0.5f, size[axis] * 0.1f); // 中ほどの芯
        float searchBand = size[axis] * _bladeSearchRatio;
        float spreadMax = SpreadNear(holderVerts, axis, max[axis], searchBand, core);
        float spreadMin = SpreadNear(holderVerts, axis, min[axis], searchBand, core);
        bool tipIsMax = spreadMax >= spreadMin;
        if (_flipTip) tipIsMax = !tipIsMax;
        float tipValue = tipIsMax ? max[axis] : min[axis];
        float gripValue = tipIsMax ? min[axis] : max[axis];

        // 両端の断面の中心(端から長さの5%以内の頂点の平均)
        float band = size[axis] * 0.05f;
        Vector3 tipCenter = AverageNear(holderVerts, axis, tipValue, band);
        Vector3 gripCenter = AverageNear(holderVerts, axis, gripValue, band);

        // 刃のある側の半分で、芯から一番張り出した点(横向きの刃の先)
        Vector3 bladeTip = tipCenter;
        float bladeReach = 0.0f;
        foreach (Vector3 v in holderVerts)
        {
            if (Mathf.Abs(v[axis] - tipValue) > size[axis] * 0.5f) continue;
            Vector3 d = v - core;
            d[axis] = 0.0f;
            if (d.magnitude > bladeReach) { bladeReach = d.magnitude; bladeTip = v; }
        }

        string mode;
        if (bladeReach >= size[axis] * _sideBladeThreshold)
        {
            // 横向きの刃: 柄の端(芯の延長)→ 刃の先
            Vector3 bladeRoot = core;
            bladeRoot[axis] = tipValue;
            _base = CreatePoint(holder, "SlashTrail_Base", Vector3.Lerp(bladeRoot, bladeTip, _sideBladeBaseRatio));
            _tip = CreatePoint(holder, "SlashTrail_Tip", bladeTip);
            mode = "横向きの刃";
        }
        else
        {
            _base = CreatePoint(holder, "SlashTrail_Base", Vector3.Lerp(gripCenter, tipCenter, _baseRatio));
            _tip = CreatePoint(holder, "SlashTrail_Tip", tipCenter);
            mode = "まっすぐの刃";
        }
        _setupInfo = $"自動: {weapon.name} / ボーン: {holder.name} / {mode} / 長さ {size[axis]:F2} / 刃の張り出し {bladeReach:F2} / 端 {spreadMin:F2} : {spreadMax:F2}{(_flipTip ? " (反転)" : "")}";
    }

    private Renderer FindWeaponRenderer()
    {
        Renderer best = null;
        float bestSize = 0.0f;
        foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
        {
            if (!(r is SkinnedMeshRenderer) && !(r is MeshRenderer)) continue;
            if (r.name.IndexOf(_weaponKeyword, System.StringComparison.OrdinalIgnoreCase) < 0) continue;
            bool excluded = false;
            foreach (string raw in _excludeNameList.Split(','))
            {
                string ex = raw.Trim();
                if (ex.Length > 0 && r.name.IndexOf(ex, System.StringComparison.OrdinalIgnoreCase) >= 0) { excluded = true; break; }
            }
            if (excluded) continue;
            float s = r.bounds.size.sqrMagnitude;
            if (best == null || s > bestSize) { best = r; bestSize = s; }
        }
        return best;
    }

    // value の端から band 以内の頂点が、芯(core)から武器の向きと直角にどれだけ離れているか(一番遠い距離)
    private static float SpreadNear(Vector3[] verts, int axis, float value, float band, Vector3 core)
    {
        float spread = 0.0f;
        foreach (Vector3 p in verts)
        {
            if (Mathf.Abs(p[axis] - value) > band) continue;
            Vector3 d = p - core;
            d[axis] = 0.0f;
            spread = Mathf.Max(spread, d.magnitude);
        }
        return spread;
    }

    private static Vector3 AverageNear(Vector3[] verts, int axis, float value, float band)
    {
        Vector3 sum = Vector3.zero;
        int n = 0;
        foreach (Vector3 p in verts)
        {
            if (Mathf.Abs(p[axis] - value) <= band) { sum += p; n++; }
        }
        return n > 0 ? sum / n : Vector3.zero;
    }

    private static Transform CreatePoint(Transform parent, string pointName, Vector3 localPos)
    {
        Transform t = new GameObject(pointName).transform;
        t.SetParent(parent, false);
        t.localPosition = localPos;
        return t;
    }
}
