using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/*
 * 指定したモーションの間、「根元」と「先端」の2点が通った間を埋める面(斬撃)を出す
 * 幅・長さ・マテリアルの違う帯(層)を何枚も重ねて、1つの斬撃にする(黒い下地・赤い本体・黄白の線 など)
 * 出すタイミング・形の作り方・プレハブの反映は CS_MotionTrailBase と同じ(メモはそちら)
 * 描くのは SH_SlashTrail(層ごとのマテリアル)
 *
 * 制作者：吉本竜
 */

// ========================================
/*
 * メモ
 * ・武器のメッシュ(例: Mesh_Weapon)か武器のボーンの子に置く。子に「根元(Root)」と「先端(Tip)」の点を置く
 *   根元 → 先端 が、層の幅を決める時の 0 → 1。Root と Tip を離すと、全部の層がまとめて大きくなる
 *   このオブジェクトごと武器のボーンに付いていくので、根元・先端は武器と一緒に動く
 *   「帯の太さ(m)」を入れると、根元を 先端 から その長さの所にする(Root を動かさずに太さを決められる)
 *   「外側へ広げる(m)」を入れると、根元(内側の縁)はそのままで、先端(外側の縁)をその長さだけ外へ伸ばす
 *   (キャラクターとの近さを変えずに斬撃を大きくする。帯の太さ = 根元〜先端(または 帯の太さ) + 外側へ広げる)
 * ・太さの変わり方(出し始め → 止める)
 *   振りの 出し始め(0) → 止める(1) で、帯の太さを変える。帯が伸びている途中もこの太さで出る(形は毎回同じ)
 *   一定 / だんだん太く(終わりが太い) / だんだん細く(終わりがとがる) / 真ん中が太い(両端がとがる) / カーブで決める
 *   細い所の太さ : とがった所の太さ(0 でとがる)。一番太い所 : 「真ん中が太い」の時の一番太い所
 *   細くなり方   : 1 で三日月の角のようにとがる。小さいほど端まで太いまま、大きいほど長く細くなる
 *   細くなる先   : 細くする時に寄せる所(根元 0 〜 先端 1)。全部の層が同じ所へ細くなる
 * ・消え方
 *   尾から順に消す : 止めた後、尾(出し始め)から頭(止める)へ順番に崩れて消える。0 なら全体が同時に崩れる
 *                    層の「消え始め / 消え終わり」の中で順番に消える
 *                    崩れきった所より尾の側は帯ごと出さないので、マテリアルの Dissolve が 0 の層も尾から短くなって消える
 *                    (崩れる見た目は、マテリアルの Dissolve を上げると、消えていく先頭に付く)
 * ・帯の見た目は Mesh Renderer の Materials で決める。Materials 1つ = 1枚の帯(このスクリプトは Materials を変えない)
 *   Element 0, 1, 2 … の帯の 幅・長さ・消え方 は、「層(重ねる帯)」の上から 1つ目, 2つ目, 3つ目 … の設定を使う
 *   層の設定が足りない Element は 根元〜先端 いっぱいの帯になる。マテリアルが空の Element は出さない
 *   (Materials を1つにすれば1枚だけ出る。Element を消すと、その帯は出ない)
 * ・層(1つの層 = 1枚の帯の形)
 *   根元側 / 先端側 : 根元(0)〜先端(1)のどこからどこまでに出すか。0 より小さい・1 より大きいと、根元・先端の外まで出る
 *   頭側 / 尾側     : 帯の長さ(頭 0 = 今の武器の位置 → 尾 1 = 出し始め)のどこからどこまでに出すか。線だけ短くする など
 *   幅(頭→尾)      : 横がこの層の 頭(0)→尾(1)、縦が幅の何倍か。尾を細くしたい時に下げる
 *   細くなる先      : 幅を細くした時に寄せる所。根元側 0 〜 真ん中 0.5 〜 先端側 1
 *   消え始め / 消え終わり : 「消えるまでの時間」のどこからどこまでで崩れて消えるか(0〜1)
 *                          線を先に消して黒い下地を後まで残す、のように層ごとに消え方をずらす
 * ・形を整える(武器が振りの途中で上下に傾いたり、ひねられたりしても、きれいな三日月になるように)
 *   平らにする : 出し始め〜止める の帯全体が一番よく乗る平面を求めて、帯をその平面に押し付ける
 *                (横から見て帯がガタガタ・波打つのを消す。0 なら武器の動きのまま)
 *   幅を円の中心へ向ける : 先端が描く道に円を当てはめて、帯の幅の向きを 先端 → 円の中心 にする
 *                (武器の向きで帯がねじれる・ぐにゃっと曲がるのを消す。幅の長さは 根元〜先端 のまま。0 なら武器の向きのまま)
 *   帯を起こす角度 : 帯は振りの平面に寝ているので、低いカメラ(ゲームのカメラ)からは真横に近くて薄く見える
 *                    内側(根元の側)をキャラクターの上の側へこの角度だけ起こして、太さが見えるようにする(0 で寝たまま)
 *   どちらも振り全体から1回だけ求めるので、伸びている途中で形が変わることはない
 * ・帯の場所は、時間(フレーム)ではなく、先端が通った道の長さで決める
 *   (振り始めがゆっくりでも、太さの変わり方・尾から消える速さ・テクスチャが道に沿って均等になる。帯も道に沿って 3cm ごとに区切る)
 * ・重なる順は、マテリアルの Render Queue で決める(小さい方が先に描かれて下になる)
 *   黒い下地 2997 → 赤い本体・オレンジの本体 2998 → 黄白の線 2999。ポリライン(3000)はその上に出る
 *   ヒエラルキーの並び順では決まらない。Render Queue が同じ帯どうしは、カメラから遠い方が先(下)になるので、
 *   帯が伸びる途中で遠い・近いが入れ替わると上下も入れ替わってチラつく。重ねる帯は Render Queue を必ず変える
 * ・面のメッシュの値(SH_SlashTrail の決まりに合わせてある)
 *   UV.x : その層の 頭 0 → 尾 1     UV.y : その層の 根元側 0 → 先端側 1
 *   頂点カラーの α : 残り(出している間は 1、消え始め〜消え終わりで 0 になる)。シェーダーが崩して消す
 *   UV1 : 振りの平面の向き(w = 1 なら入っている)  UV2 : 振りの円の中心(全部の頂点に同じ値)
 *         シェーダーが「振りの平面を横から見ている時」に、帯を真横から見ている所をうすくするのに使う(Side Fade)
 *   UV3 : 帯を起こす軸の点(先端の道を振りの平面に乗せた所)
 *         シェーダーが、帯をすれすれの角度で見ている所だけ、この点を軸に帯をカメラの方へ少し起こすのに使う(View Raise)
 *         (振りの平面が傾いていて前から見る時など、寝た帯が潰れて小さく見えるのを防ぐ。十分な角度で見えている所は動かさない)
 * ・メッシュはこのオブジェクトから見た位置で毎フレーム作り直す(止めた後もその場に残るように)
 * ・プレハブの変更を実行中に反映する時は、層(マテリアルも)と、根元・先端の位置も写す
 */
// ========================================

[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class CS_SlashRibbonEmitter : CS_MotionTrailBase
{
    [Serializable]
    public class Layer
    {
        [CS_Label("名前"), Tooltip("分かりやすい名前(例: 黒い下地)。一覧の行の名前になる")]
        public string name = "";
        [CS_Label("根元側"), Tooltip("根元(0)〜先端(1)のどこから出すか。0 より小さいと根元より内側まで出る")]
        public float inner = 0.0f;
        [CS_Label("先端側"), Tooltip("根元(0)〜先端(1)のどこまで出すか。1 より大きいと先端より外まで出る")]
        public float outer = 1.0f;
        [CS_Label("頭側", 0.0f, 1.0f), Tooltip("帯の長さ(頭 0 = 今の武器の位置 → 尾 1 = 出し始め)のどこから出すか")]
        public float head = 0.0f;
        [CS_Label("尾側", 0.0f, 1.0f), Tooltip("帯の長さのどこまで出すか。小さくすると短い層になる")]
        public float tail = 1.0f;
        [CS_Label("幅(頭→尾)"), Tooltip("横がこの層の 頭(0)→尾(1)、縦が幅の何倍か。1 で 根元側〜先端側 のまま")]
        public AnimationCurve width = AnimationCurve.Constant(0.0f, 1.0f, 1.0f);
        [CS_Label("細くなる先", 0.0f, 1.0f), Tooltip("幅を細くした時に寄せる所。根元側 0 〜 真ん中 0.5 〜 先端側 1")]
        public float pivot = 1.0f;
        [CS_Label("消え始め", 0.0f, 1.0f), Tooltip("「消えるまでの時間」のどこから崩れ始めるか")]
        public float fadeFrom = 0.0f;
        [CS_Label("消え終わり", 0.0f, 1.0f), Tooltip("「消えるまでの時間」のどこで消えきるか。1 より前にすると、他の層より先に消える")]
        public float fadeTo = 1.0f;
    }

    [Header("面")]
    [SerializeField, CS_Label("根元"), Tooltip("層の幅の 0 になる点(このオブジェクトの子)。空なら子の Root")]
    private Transform _rootPoint;
    [SerializeField, CS_Label("先端"), Tooltip("層の幅の 1 になる点(このオブジェクトの子)。空なら子の Tip")]
    private Transform _tipPoint;

    // 出し始め → 止める で、帯の太さをどう変えるか
    public enum WidthProfile
    {
        [InspectorName("一定")] Constant,
        [InspectorName("だんだん太く(終わりが太い)")] Thicken,
        [InspectorName("だんだん細く(終わりがとがる)")] Thin,
        [InspectorName("真ん中が太い(両端がとがる)")] Middle,
        [InspectorName("カーブで決める")] Curve,
    }

    [SerializeField, CS_Label("帯の太さ(m)"), Tooltip("帯の太さ(先端から根元までの長さ)。0 なら置いた 根元〜先端 の長さのまま")]
    private float _bandWidth = 0.0f;
    [SerializeField, CS_Label("外側へ広げる(m)"), Tooltip("帯の外側の縁(先端の側)を、この長さだけ外へ広げる。内側の縁(根元の側)はそのままなので、キャラクターとの近さを変えずに斬撃を大きくできる。マイナスで縮める")]
    private float _extendOutward = 0.0f;

    [Header("形を整える")]
    [SerializeField, CS_Label("平らにする", 0.0f, 1.0f), Tooltip("振り全体が通る平面に、帯を押し付ける。1 で真っ平ら。横から見て帯がガタガタ・波打つ時に上げる")]
    private float _flatten = 1.0f;
    [SerializeField, CS_Label("幅を円の中心へ向ける", 0.0f, 1.0f), Tooltip("帯の幅の向きを、武器の向き(根元→先端)ではなく、先端が描く円の中心へ向ける。1 できれいな三日月。帯がねじれる・ぐにゃっと曲がる時に上げる")]
    private float _alignToCenter = 1.0f;
    [SerializeField, CS_Label("帯を起こす角度", -90.0f, 90.0f), Tooltip("0 なら帯は振りの平面に寝たまま(斜めにならない。低いカメラからは薄く見える)。上げると内側(根元の側)を上へ起こして、低いカメラからも太さが見えるようにする。ただし横から見ると斜めの板に見える。マイナスで下へ。「幅を円の中心へ向ける」が 1 の時に効く")]
    private float _raiseAngle = 0.0f;

    [Header("太さの変わり方(出し始め → 止める)")]
    [SerializeField, CS_Label("変わり方"), Tooltip("振りの 出し始め → 止める で、帯の太さをどう変えるか。全部の層に効く")]
    private WidthProfile _widthProfile = WidthProfile.Middle;
    [SerializeField, CS_Label("細い所の太さ", 0.0f, 1.0f), Tooltip("一番細い所の太さ(一番太い所を 1 として)。0 でとがる")]
    private float _thinWidth = 0.0f;
    [SerializeField, CS_Label("一番太い所", 0.05f, 0.95f), Tooltip("「真ん中が太い」の時の、一番太い所(出し始め 0 〜 止める 1)")]
    private float _peak = 0.35f;
    [SerializeField, CS_Label("細くなり方", 0.2f, 3.0f), Tooltip("1 で三日月の角のようにとがる。小さいほど端の近くまで太いまま、大きいほど長くなだらかに細くなる")]
    private float _taperPower = 1.0f;
    [SerializeField, CS_Label("カーブ"), Tooltip("「カーブで決める」の時の太さ。横が 出し始め 0 → 止める 1、縦が太さ(1 が一番太い)")]
    private AnimationCurve _widthOverSwing = new AnimationCurve(new Keyframe(0.0f, 0.0f), new Keyframe(0.35f, 1.0f), new Keyframe(1.0f, 0.0f));
    [SerializeField, CS_Label("細くなる先", 0.0f, 1.0f), Tooltip("細くした時に寄せる所。根元 0 〜 真ん中 0.5 〜 先端 1。1 なら外側の縁(先端の道)に沿ってとがる")]
    private float _swingPivot = 1.0f;

    [Header("消え方")]
    [SerializeField, CS_Label("尾から順に消す", 0.0f, 0.95f), Tooltip("0 なら全体が同時に崩れて消える。上げるほど、尾(出し始め)から頭(止める)へ順番に崩れて消える")]
    private float _tailFirst = 0.75f;

    [Header("層(重ねる帯)")]
    [SerializeField, Tooltip("Mesh Renderer の Materials の Element 0, 1, 2 … の帯の、幅・長さ・消え方。上から順に Element 0, 1, 2 … に使う。足りない分は 根元〜先端 いっぱいの帯になる")]
    private List<Layer> _layers = new List<Layer>();

    private readonly List<float> _frames = new List<float>();
    private readonly List<Vector3> _vertices = new List<Vector3>();
    private readonly List<Vector2> _uvs = new List<Vector2>();
    private readonly List<Color> _colors = new List<Color>();
    private readonly List<Vector4> _planeUVs = new List<Vector4>();    // UV1: 振りの平面の向き(w = 1 なら入っている)
    private readonly List<Vector3> _centerUVs = new List<Vector3>();   // UV2: 振りの円の中心
    private readonly List<Vector3> _hingeUVs = new List<Vector3>();    // UV3: 帯を起こす軸の点(浅く見える所をカメラへ起こす軸)
    private readonly List<List<int>> _layerTriangles = new List<List<int>>();
    private readonly List<Material> _materials = new List<Material>();       // Mesh Renderer の Materials(1つ = 1枚の帯)
    private readonly List<Material> _checkMaterials = new List<Material>();  // 変わったかを見る用
    private readonly Layer _defaultLayer = new Layer();                      // 層の設定が足りない帯に使う(根元〜先端 いっぱい)
    private MeshRenderer _renderer;
    private bool _meshEmpty;
    private Mesh _mesh;

    // Draw の間だけ使う
    private Matrix4x4 _strokeToLocal;   // キャラクターから見た位置 → このオブジェクトから見た位置
    private Vector3 _rootOffset;
    private Vector3 _tipOffset;

    // 振り全体の形(出し始め〜止める の道から、1回だけ求める。キャラクターから見た値)
    private object _shapeStroke;
    private float _shapeStart = float.NaN;
    private float _shapeEnd = float.NaN;
    private Vector3 _shapeRootOffset;
    private Vector3 _shapeTipOffset;
    private bool _hasPlane;
    private Vector3 _planePoint;
    private Vector3 _planeNormal = Vector3.up;
    private bool _hasCenter;
    private Vector3 _center;
    private float _centerSide = 1.0f;   // 根元が円の内側なら 1、外側なら -1
    private Vector3 _upNormal = Vector3.up;   // 平面の上側(帯を起こす向き)
    private readonly List<Vector3> _fitRoots = new List<Vector3>();
    private readonly List<Vector3> _fitTips = new List<Vector3>();
    private readonly List<float> _lenCum = new List<float>();   // 出し始めから先端が通った道の長さ([出し始め〜止める を細かく区切った所])
    private float _swingLength;                                 // 出し始め〜止める で先端が通った道の長さ

    private const float c_segmentLength = 0.03f;   // 帯を区切る長さ(m)。道に沿って均等に区切る
    private const int c_maxSegments = 512;

    protected override string GuiTag => "Slash";

    // Add Component した時の Mesh Renderer の初期設定
    private void Reset()
    {
        MeshRenderer meshRenderer = GetComponent<MeshRenderer>();
        meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
        meshRenderer.receiveShadows = false;
        meshRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.Camera;
    }

    protected override void Awake()
    {
        _renderer = GetComponent<MeshRenderer>();
        _mesh = new Mesh { name = "SlashRibbon" };
        _mesh.hideFlags = HideFlags.DontSave;
        _mesh.MarkDynamic();
        GetComponent<MeshFilter>().sharedMesh = _mesh;
        if (_rootPoint == null) _rootPoint = transform.Find("Root");
        if (_tipPoint == null) _tipPoint = transform.Find("Tip");
        if (_rootPoint == null || _tipPoint == null) Debug.LogWarning($"[Slash] {name}: 根元・先端が入っていない(子に Root / Tip を置く)", this);
        RefreshMaterials();

        base.Awake();
    }

    private void OnDestroy()
    {
        if (_mesh != null) Destroy(_mesh);
    }

    // Mesh Renderer の Materials を読み直す(Materials はこのスクリプトでは変えない。入っている物をそのまま使う)
    private void RefreshMaterials()
    {
        _renderer.GetSharedMaterials(_materials);
        while (_layerTriangles.Count < _materials.Count) _layerTriangles.Add(new List<int>());
        _meshEmpty = false;   // サブメッシュの数を合わせ直す
    }

    // Mesh Renderer の Materials が変わったか(実行中に Inspector で変えた時など)
    private bool MaterialsChanged()
    {
        _renderer.GetSharedMaterials(_checkMaterials);
        if (_checkMaterials.Count != _materials.Count) return true;
        for (int i = 0; i < _materials.Count; i++)
        {
            if (_checkMaterials[i] != _materials[i]) return true;
        }
        return false;
    }

    // Materials の Element i に使う層の設定
    private Layer LayerAt(int index)
    {
        return index < _layers.Count && _layers[index] != null ? _layers[index] : _defaultLayer;
    }

    // 層ごとに、頭 → 尾 の順に 根元側・先端側 の2点ずつ並べて帯にする(Materials の Element i = サブメッシュ i)
    protected override void Draw()
    {
        if (MaterialsChanged()) RefreshMaterials();

        GetStrokeFrames(_frames);
        bool visible = _frames.Count >= 2 && _rootPoint != null && _tipPoint != null && _materials.Count > 0;
        if (!visible && _meshEmpty) return;

        _vertices.Clear();
        _uvs.Clear();
        _colors.Clear();
        _hingeUVs.Clear();
        for (int i = 0; i < _materials.Count; i++) _layerTriangles[i].Clear();

        if (visible)
        {
            Matrix4x4 toLocal = transform.worldToLocalMatrix;
            _rootOffset = toLocal.MultiplyPoint3x4(_rootPoint.position);   // このオブジェクトから見た根元・先端
            _tipOffset = toLocal.MultiplyPoint3x4(_tipPoint.position);
            _strokeToLocal = toLocal * StrokeSpace;
            UpdateSwingShape();
            for (int i = 0; i < _materials.Count; i++)
            {
                if (_materials[i] != null) BuildLayer(LayerAt(i), _layerTriangles[i]);   // マテリアルが空の Element は出さない
            }
        }

        // 振りの平面の向きと円の中心(シェーダーが、横から見た時にうすくするのに使う。全部の頂点に同じ値)
        Vector4 plane = Vector4.zero;
        Vector3 center = Vector3.zero;
        if (visible && _hasPlane)
        {
            Vector3 normal = _strokeToLocal.inverse.transpose.MultiplyVector(_planeNormal);
            if (normal.sqrMagnitude > 1e-12f)
            {
                normal.Normalize();
                plane = new Vector4(normal.x, normal.y, normal.z, 1.0f);
                center = _strokeToLocal.MultiplyPoint3x4(_hasCenter ? _center : _planePoint);
            }
        }
        _planeUVs.Clear();
        _centerUVs.Clear();
        for (int i = 0; i < _vertices.Count; i++)
        {
            _planeUVs.Add(plane);
            _centerUVs.Add(center);
        }

        _mesh.Clear();
        _mesh.SetVertices(_vertices);
        _mesh.SetUVs(0, _uvs);
        _mesh.SetUVs(1, _planeUVs);
        _mesh.SetUVs(2, _centerUVs);
        _mesh.SetUVs(3, _hingeUVs);
        _mesh.SetColors(_colors);
        _mesh.subMeshCount = _materials.Count;
        for (int i = 0; i < _materials.Count; i++) _mesh.SetTriangles(_layerTriangles[i], i, false);
        _mesh.RecalculateBounds();
        if (plane.w > 0.5f) _mesh.bounds = BoundsWithRaise(_mesh.bounds);
        _meshEmpty = _vertices.Count == 0;
    }

    // シェーダーが帯をカメラの方へ起こしても画面の外と判定されないように、軸の点の周りで回した形も入る大きさにする
    private Bounds BoundsWithRaise(Bounds bounds)
    {
        Vector3 min = bounds.min;
        Vector3 max = bounds.max;
        for (int i = 0; i < _vertices.Count; i++)
        {
            Vector3 hinge = _hingeUVs[i];
            float radius = (_vertices[i] - hinge).magnitude;
            min = Vector3.Min(min, hinge - Vector3.one * radius);
            max = Vector3.Max(max, hinge + Vector3.one * radius);
        }
        bounds.SetMinMax(min, max);
        return bounds;
    }

    // 帯の場所は、時間(フレーム)ではなく、先端が通った道の長さで決める
    // (振り始めはゆっくり・途中は速い、のような振りでも、太さの変わり方・消える順・テクスチャが道に沿って均等になる)
    private void BuildLayer(Layer layer, List<int> triangles)
    {
        float lenHead = LengthAt(HeadFrame);
        float lenTail = LengthAt(TailFrame);
        float span = lenHead - lenTail;
        if (span < 1e-4f) return;
        float layerHead = lenHead - Mathf.Clamp01(layer.head) * span;
        float layerTail = lenHead - Mathf.Clamp01(layer.tail) * span;
        if (layerHead - layerTail < 1e-4f) return;

        // この層の消え具合(0: そのまま 〜 1: 消えた)。点ごとの残りは AddEdge で、尾から順になるように決める
        float fade = Mathf.Clamp01((Dissolve - layer.fadeFrom) / Mathf.Max(1e-4f, layer.fadeTo - layer.fadeFrom));
        if (fade >= 1.0f) return;

        // 尾から順に消す: 崩れきった所(残り 0)より尾の側は、帯ごと出さない(マテリアルの Dissolve が 0 でも、尾から短くなって消える)
        float order = Mathf.Clamp(_tailFirst, 0.0f, 0.95f);
        float keep = order > 1e-3f ? Mathf.Clamp01(1.0f - (fade - (1.0f - order)) / order) : 1.0f;   // 残っている所(頭 0 → 尾 1 のどこまで)
        layerTail = Mathf.Max(layerTail, lenHead - keep * span);
        if (layerHead - layerTail < 1e-4f) return;

        float total = Mathf.Max(1e-4f, _swingLength);
        int segments = Mathf.Clamp(Mathf.CeilToInt((layerHead - layerTail) / c_segmentLength), 1, c_maxSegments);
        int first = _vertices.Count;
        for (int i = 0; i <= segments; i++)   // 頭 → 尾 の順
        {
            float u = i / (float)segments;
            float len = Mathf.Lerp(layerHead, layerTail, u);
            AddEdge(layer, FrameAtLength(len), u, len / total, (lenHead - len) / span, fade);
        }

        int edges = (_vertices.Count - first) / 2;
        for (int i = 1; i < edges; i++)
        {
            int v = first + i * 2;
            triangles.Add(v - 2);
            triangles.Add(v - 1);
            triangles.Add(v);
            triangles.Add(v - 1);
            triangles.Add(v + 1);
            triangles.Add(v);
        }
    }

    // あるフレームでの、この層の 根元側・先端側 の2点
    //   u : この層の 頭 0 → 尾 1     swingPos : 振り全体の 出し始め 0 → 止める 1     q : 今出している帯の 頭 0 → 尾 1
    private void AddEdge(Layer layer, float frame, float u, float swingPos, float q, float fade)
    {
        Vector3 root = StrokeLocalPoint(frame, _rootOffset);
        Vector3 tip = StrokeLocalPoint(frame, _tipOffset);
        ShapeEdge(ref root, ref tip, out Vector3 hinge);

        // 出し始め → 止める の太さの変わり方(全部の層が同じ所へ細くなるように、根元・先端の段階で縮める)
        float swingWidth = SwingWidth(Mathf.Clamp01(swingPos));
        if (swingWidth < 1.0f)
        {
            Vector3 swingPivot = Vector3.LerpUnclamped(root, tip, _swingPivot);
            root = Vector3.LerpUnclamped(swingPivot, root, swingWidth);
            tip = Vector3.LerpUnclamped(swingPivot, tip, swingWidth);
        }

        // 尾から順に消す: 帯全体の 頭 0 → 尾 1 の位置で、崩れ始める時間をずらす(尾が先、頭が最後)
        q = Mathf.Clamp01(q);
        float order = Mathf.Clamp(_tailFirst, 0.0f, 0.95f);
        float life = 1.0f - Mathf.Clamp01((fade - (1.0f - q) * order) / (1.0f - order));

        Vector3 inner = Vector3.LerpUnclamped(root, tip, layer.inner);
        Vector3 outer = Vector3.LerpUnclamped(root, tip, layer.outer);
        float w = layer.width != null && layer.width.length > 0 ? layer.width.Evaluate(u) : 1.0f;
        Vector3 pivot = Vector3.LerpUnclamped(inner, outer, layer.pivot);
        inner = Vector3.LerpUnclamped(pivot, inner, w);
        outer = Vector3.LerpUnclamped(pivot, outer, w);

        Color color = new Color(1.0f, 1.0f, 1.0f, life);   // α = 残り
        _vertices.Add(_strokeToLocal.MultiplyPoint3x4(inner));
        _vertices.Add(_strokeToLocal.MultiplyPoint3x4(outer));
        _uvs.Add(new Vector2(u, 0.0f));
        _uvs.Add(new Vector2(u, 1.0f));
        _colors.Add(color);
        _colors.Add(color);
        Vector3 hingeLocal = _strokeToLocal.MultiplyPoint3x4(hinge);
        _hingeUVs.Add(hingeLocal);
        _hingeUVs.Add(hingeLocal);
    }

    // 武器の傾き・ひねりで帯が波打たないように、根元・先端を整える(キャラクターから見た値)
    //   平らにする       : 振りの平面に押し付ける
    //   幅を円の中心へ向ける : 根元を、先端から円の中心へ向かって幅の分だけ進んだ所にする
    //   hinge : 帯を起こす時の軸の点(先端の道を振りの平面に乗せた所)。シェーダーが浅く見える所を起こす時の軸にする
    private void ShapeEdge(ref Vector3 root, ref Vector3 tip, out Vector3 hinge)
    {
        float width = _bandWidth > 0.0f ? _bandWidth : Vector3.Distance(root, tip);
        ShapeEdgeInner(ref root, ref tip, width);
        hinge = _hasPlane ? tip - _planeNormal * Vector3.Dot(tip - _planePoint, _planeNormal) : tip;
        // 太さを入れた時は、先端から根元までをその長さにする(向きはそのまま)
        if (_bandWidth > 0.0f)
        {
            Vector3 toRoot = root - tip;
            if (toRoot.sqrMagnitude > 1e-10f) root = tip + toRoot.normalized * _bandWidth;
        }
        // 外側へ広げる: 根元(内側の縁)はそのままで、先端を 根元 → 先端 の向きに伸ばす
        if (_extendOutward != 0.0f)
        {
            Vector3 toTip = tip - root;
            float length = toTip.magnitude;
            if (length > 1e-5f) tip += toTip * (Mathf.Max(_extendOutward, -length * 0.95f) / length);
        }
    }

    // 出し始め → 止める の位置(0 〜 1。先端が通った道の長さの割合)での太さの倍率
    private float SwingWidth(float p)
    {
        if (_widthProfile == WidthProfile.Constant) return 1.0f;
        float w;
        switch (_widthProfile)
        {
            case WidthProfile.Thicken:
                w = Rise(p);
                break;
            case WidthProfile.Thin:
                w = Rise(1.0f - p);
                break;
            case WidthProfile.Middle:
                float peak = Mathf.Clamp(_peak, 0.01f, 0.99f);
                w = p < peak ? Rise(p / peak) : Rise((1.0f - p) / (1.0f - peak));
                break;
            default:
                w = _widthOverSwing != null && _widthOverSwing.length > 0 ? Mathf.Clamp01(_widthOverSwing.Evaluate(p)) : 1.0f;
                break;
        }
        return Mathf.Lerp(_thinWidth, 1.0f, w);
    }

    // 細い(0) → 太い(1)。三日月の角のように、端はとがって、中は丸く太い
    private float Rise(float x)
    {
        return Mathf.Pow(Mathf.Sin(Mathf.Clamp01(x) * Mathf.PI * 0.5f), Mathf.Max(0.01f, _taperPower));
    }

    private void ShapeEdgeInner(ref Vector3 root, ref Vector3 tip, float width)
    {
        if (_hasPlane && _flatten > 0.0f)
        {
            root -= _planeNormal * (Vector3.Dot(root - _planePoint, _planeNormal) * _flatten);
            tip -= _planeNormal * (Vector3.Dot(tip - _planePoint, _planeNormal) * _flatten);
        }
        if (_hasCenter && _alignToCenter > 0.0f)
        {
            Vector3 toCenter = _center - tip;
            toCenter -= _planeNormal * Vector3.Dot(toCenter, _planeNormal);   // 平面に沿った向きだけ
            if (toCenter.sqrMagnitude > 1e-8f)
            {
                // 帯を起こす: 中心への向きを、平面の上側(キャラクターの上の側)へ傾ける
                Vector3 dir = toCenter.normalized * _centerSide;
                if (Mathf.Abs(_raiseAngle) > 1e-3f)
                {
                    float a = _raiseAngle * Mathf.Deg2Rad;
                    dir = dir * Mathf.Cos(a) + _upNormal * Mathf.Sin(a);
                }
                Vector3 aligned = tip + dir * width;
                root = Vector3.LerpUnclamped(root, aligned, _alignToCenter);
            }
        }
    }

    // 出し始め〜止める の道全体から、振りの平面と、先端が描く円の中心を求める(道・範囲・根元・先端が変わった時だけ)
    private void UpdateSwingShape()
    {
        if (ReferenceEquals(_shapeStroke, StrokeId) && _shapeStart == StrokeStart && _shapeEnd == StrokeEnd
            && _shapeRootOffset == _rootOffset && _shapeTipOffset == _tipOffset) return;
        _shapeStroke = StrokeId;
        _shapeStart = StrokeStart;
        _shapeEnd = StrokeEnd;
        _shapeRootOffset = _rootOffset;
        _shapeTipOffset = _tipOffset;

        _fitRoots.Clear();
        _fitTips.Clear();
        int steps = Mathf.Clamp(Mathf.CeilToInt((StrokeEnd - StrokeStart) * StrokeSubdivisions), 1, 2048);
        for (int i = 0; i <= steps; i++)
        {
            float frame = Mathf.Lerp(StrokeStart, StrokeEnd, i / (float)steps);
            _fitRoots.Add(StrokeLocalPoint(frame, _rootOffset));
            _fitTips.Add(StrokeLocalPoint(frame, _tipOffset));
        }
        int count = _fitTips.Count;

        // 先端が通った道の長さ(出し始めから)。帯の場所はこの長さで決める
        _lenCum.Clear();
        _lenCum.Add(0.0f);
        for (int i = 1; i < count; i++) _lenCum.Add(_lenCum[i - 1] + Vector3.Distance(_fitTips[i - 1], _fitTips[i]));
        _swingLength = _lenCum[count - 1];

        // 平面: 先端が描く道(円弧)が乗る平面。先端の道を囲む広さの向きで求める(上下の波打ちは平均される)
        //       道がまっすぐに近くて平面が決まらない時は、帯の1マスごとの面の向きを広さで平均した物
        //       (ねじれて裏返った所は打ち消し合う)
        Vector3 bandNormal = Vector3.zero;
        Vector3 tipNormal = Vector3.zero;
        Vector3 rootMean = Vector3.zero;
        Vector3 tipMean = Vector3.zero;
        float extentSq = 0.0f;
        for (int i = 0; i < count; i++)
        {
            rootMean += _fitRoots[i];
            tipMean += _fitTips[i];
            extentSq = Mathf.Max(extentSq, (_fitTips[i] - _fitTips[0]).sqrMagnitude);
            if (i > 0) bandNormal += Vector3.Cross(_fitTips[i] - _fitRoots[i - 1], _fitRoots[i] - _fitTips[i - 1]);
            if (i > 1) tipNormal += Vector3.Cross(_fitTips[i - 1] - _fitTips[0], _fitTips[i] - _fitTips[0]);
        }
        rootMean /= count;
        tipMean /= count;
        if (tipNormal.magnitude > 0.15f * extentSq && extentSq > 1e-8f)   // 50° くらいより浅い振りは、先端の道だけでは平面が決まらない
        {
            _planeNormal = Vector3.Dot(tipNormal, bandNormal) < 0.0f ? -tipNormal.normalized : tipNormal.normalized;
            _planePoint = tipMean;   // 先端が平均して通った所(先端が武器から離れすぎないように)
            _hasPlane = true;
        }
        else
        {
            _hasPlane = bandNormal.sqrMagnitude > 1e-12f;
            _planeNormal = _hasPlane ? bandNormal.normalized : Vector3.up;
            _planePoint = (rootMean + tipMean) * 0.5f;
        }

        // 平面の上側(帯を起こす向き)。キャラクターの上の側。縦振りで決まらない時はキャラクターの前の側
        float upDot = Vector3.Dot(_planeNormal, Vector3.up);
        if (Mathf.Abs(upDot) < 0.05f) upDot = Vector3.Dot(_planeNormal, Vector3.forward);
        _upNormal = upDot < 0.0f ? -_planeNormal : _planeNormal;

        // 円の中心: 平面に写した先端の道に、円を当てはめる(最小二乗。x² + y² + Dx + Ey + F = 0)
        Vector3 axisX = Vector3.Cross(_planeNormal, Mathf.Abs(_planeNormal.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        Vector3 axisY = Vector3.Cross(_planeNormal, axisX);
        Vector3 origin = tipMean - _planeNormal * Vector3.Dot(tipMean - _planePoint, _planeNormal);
        double sxx = 0, sxy = 0, syy = 0, sx = 0, sy = 0, sz = 0, sxz = 0, syz = 0, extent = 0;
        for (int i = 0; i < count; i++)
        {
            Vector3 p = _fitTips[i] - origin;
            double x = Vector3.Dot(p, axisX);
            double y = Vector3.Dot(p, axisY);
            double z = x * x + y * y;
            sxx += x * x; sxy += x * y; syy += y * y; sx += x; sy += y; sz += z; sxz += x * z; syz += y * z;
            extent = Math.Max(extent, Math.Sqrt(z));
        }
        double n = count;
        double det = Det3(sxx, sxy, sx, sxy, syy, sy, sx, sy, n);
        double scale = Math.Abs(sxx * syy * n) + 1e-20;
        _hasCenter = false;
        if (count >= 3 && Math.Abs(det) > scale * 1e-6)
        {
            double d = Det3(-sxz, sxy, sx, -syz, syy, sy, -sz, sy, n) / det;
            double e = Det3(sxx, -sxz, sx, sxy, -syz, sy, sx, -sz, n) / det;
            double cx = -d * 0.5, cy = -e * 0.5;
            if (!double.IsNaN(cx) && !double.IsNaN(cy) && Math.Sqrt(cx * cx + cy * cy) < extent * 100.0 + 1.0)
            {
                _center = origin + axisX * (float)cx + axisY * (float)cy;
                _hasCenter = true;
            }
        }
        if (!_hasCenter && extent > 1e-4)
        {
            // まっすぐに近い振り: 根元の側のずっと遠くを中心にする(幅の向きがそろう)
            Vector3 toRoot = rootMean - tipMean;
            toRoot -= _planeNormal * Vector3.Dot(toRoot, _planeNormal);
            if (toRoot.sqrMagnitude > 1e-8f)
            {
                _center = origin + toRoot.normalized * (float)(extent * 100.0);
                _hasCenter = true;
            }
        }

        // 根元が円の内側か外側か(外側の時は、幅を中心から外へ向ける)
        float side = 0.0f;
        for (int i = 0; i < count; i++) side += Vector3.Dot(_center - _fitTips[i], _fitRoots[i] - _fitTips[i]);
        _centerSide = side >= 0.0f ? 1.0f : -1.0f;
    }

    // 出し始めから、そのフレームまでに先端が通った道の長さ
    private float LengthAt(float frame)
    {
        int last = _lenCum.Count - 1;
        if (last <= 0 || StrokeEnd - StrokeStart < 1e-4f) return 0.0f;
        float s = Mathf.Clamp((frame - StrokeStart) / (StrokeEnd - StrokeStart) * last, 0.0f, last);
        int i0 = Mathf.Min(Mathf.FloorToInt(s), last - 1);
        return Mathf.Lerp(_lenCum[i0], _lenCum[i0 + 1], s - i0);
    }

    // 先端が通った道の長さが len になるフレーム
    private float FrameAtLength(float len)
    {
        int last = _lenCum.Count - 1;
        if (last <= 0) return StrokeStart;
        if (len <= 0.0f) return StrokeStart;
        if (len >= _lenCum[last]) return StrokeEnd;
        int lo = 0, hi = last;   // _lenCum[lo] <= len < _lenCum[hi]
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >> 1;
            if (_lenCum[mid] <= len) lo = mid; else hi = mid;
        }
        float seg = _lenCum[hi] - _lenCum[lo];
        float t = seg > 1e-6f ? (len - _lenCum[lo]) / seg : 0.0f;
        return Mathf.Lerp(StrokeStart, StrokeEnd, (lo + t) / last);
    }

    private static double Det3(double a, double b, double c, double d, double e, double f, double g, double h, double i)
    {
        return a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
    }

#if UNITY_EDITOR
    private Transform _keepRoot;
    private Transform _keepTip;
    private int _syncDirtyRenderer = -1;
    private int _syncDirtyRoot = -1;
    private int _syncDirtyTip = -1;

    // 根元・先端は、実行中のこのオブジェクトの子のまま(プレハブの中の物を指さないように)
    protected override void OnBeforeSyncValues()
    {
        _keepRoot = _rootPoint;
        _keepTip = _tipPoint;
    }

    protected override void OnAfterSyncValues()
    {
        _rootPoint = _keepRoot;
        _tipPoint = _keepTip;
    }

    // Mesh Renderer の ON / OFF・Materials と、根元・先端の位置を写す
    protected override void SyncLook(CS_MotionTrailBase source, bool reset)
    {
        if (reset) _syncDirtyRenderer = _syncDirtyRoot = _syncDirtyTip = -1;
        CS_SlashRibbonEmitter src = (CS_SlashRibbonEmitter)source;

        MeshRenderer srcRenderer = src.GetComponent<MeshRenderer>();
        if (srcRenderer != null && ConsumeDirty(srcRenderer, ref _syncDirtyRenderer))
        {
            _renderer.enabled = srcRenderer.enabled;
            _renderer.sharedMaterials = srcRenderer.sharedMaterials;   // 次の Draw で読み直す
        }
        CopyLocal(src._rootPoint, _rootPoint, ref _syncDirtyRoot);
        CopyLocal(src._tipPoint, _tipPoint, ref _syncDirtyTip);
    }

    private static void CopyLocal(Transform src, Transform dst, ref int last)
    {
        if (src == null || dst == null || !ConsumeDirty(src, ref last)) return;
        dst.SetLocalPositionAndRotation(src.localPosition, src.localRotation);
        dst.localScale = src.localScale;
    }
#endif
}
