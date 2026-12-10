using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

/*
 * 指定したモーションの間、武器などに置いたポイントが通る道に、線や面を出すエフェクトの共通部分
 * 線は CS_PolylineEmitter、面(斬撃の帯)は CS_SlashRibbonEmitter が、ここで決めた「今出している範囲」を描く
 * 形はモーション(クリップ)そのものから作るので、同じモーションなら毎回同じ形になる
 *
 * 制作者：吉本竜
 */

// ========================================
/*
 * メモ
 * ・ポイント(このスクリプトを付けたオブジェクト)は、武器のボーン(例: Jnt_Root/Jnt_Weapon)の子か、
 *   武器のメッシュ(例: Mesh_Weapon)の子に置く
 *   メッシュ(Skinned Mesh Renderer)のオブジェクトはモーションで動かないので、メッシュの子に置いた時は
 *   開始時のポーズで、ポイントに一番近い所を動かしているボーンを探して、そのボーンに付いていく
 * ・形の作り方
 *   そのモーションを初めて出す時に、キャラクターの骨だけのコピー(見えない)を作って、そのモーションを
 *   1フレームずつ(「1フレームの分割数」で細かく)再生し、キャラクター(Animator)から見たポイントの通り道を作っておく
 *   (実行中のキャラクター本体は触らない)。線・面はその道の「尾」から「頭」までを出す
 *   武器のボーンが Parent Constraint で手などに付いている時は、コピーでも同じ計算をして付ける
 *   (Parent Constraint 以外のコンストレイントや、スクリプトで動かしている骨は再現できない。作った時に Console に出る)
 *   なので、キャラクターの移動・向き・前のモーションとの混ざり・フレームの間隔が違っても、形は毎回同じになる
 *   頭 = 今のモーションのフレーム、尾 = 出し始めのフレーム(「尾の長さ」を入れたら、頭からその分だけ後ろ)
 *   振っている間はキャラクターに付いていき、止めた後はその場に残って、「消えるまでの時間」で消える
 *   HoldInPlace()を呼ぶと、振っている途中でも、その時のキャラクターの位置・向きで止めて、その場に残したまま伸ばす
 *   (奇襲が当たった瞬間に呼ぶ(CS_PlayerAmbushEffect)。連続奇襲のスロー中は当たった後の振りがゆっくり進むため、
 *    その間にキャラクターが動く・向きを変えると、斬撃が一緒に動いてずれて見えるのを防ぐ。次に出し始める時に解除する)
 * ・遅らせる(フレーム)
 *   頭を、武器(今のモーションのフレーム)より その分だけ後ろにして、武器を追いかけるように伸ばす
 *   止めた後も、遅れた分は振っていた時の速さ(攻撃の速さが変わってもそれに合わせる)で伸ばしきってから、消え始める
 *   (止めるのフレームまで全部出してから消えるので、形は 0 の時と同じ)
 * ・消え方
 *   止めてから「消えるまでの時間」で、崩れ具合を 0 → 1 にする(線・面それぞれのマテリアルに渡す)
 *   「消える時に縮める量」を上げると、崩れながら尾が頭の方へ縮んでいく(1 で尾が頭まで追いつく)
 * ・「出すモーション」に入れたステート・モーションを Animator が再生している間だけ出す(1つも無ければ出さない)
 *   ステート名 : Animator のステートの名前(例: Attack1)。同じモーションを使う段(1段目・2段目…)を分けたい時に入れる
 *   モーション : アニメーションクリップ。ステート名と両方入れたら、両方合っている時だけ出す
 *   出し始め(フレーム) / 止める(フレーム) : そのモーションの何フレーム目か(DCC のフレーム番号と同じ。0 が最初)
 *     出し始めのフレームから出して、止めるのフレームになったら止める。止めるが 0 なら最後まで
 *     モーション(クリップ)の中のフレームなので、攻撃の速さ(AttackSpeed など)が変わっても、同じポーズの所で出る
 *     ゲームが重くてフレームが飛び、出し始め〜止めるの間を一気に越えた時も、越えたのが分かれば出し始め〜止めるを全部出す
 *     (出す範囲が短い時に、途中までしか出ない・点になることが無いように)
 * ・段ごとにタイミングや位置を変えたい時は、ポイントを段の数だけ置いて(例: ..._Attch01 / 02 / 03)、
 *   それぞれに 1段目 / 2段目 / 3段目 のステート名と、出し始め / 止める を入れる
 * ・「次のステートに移り始めたら止める」が ON なら、止めるフレームの前でも、出すステートから別のステート(待機など)へ
 *   切り替わり始めた所で止める
 * ・「状態を画面に出す」で、今のステート名・モーション名・フレームと、作った道の長さが画面の左上に出る
 *   (道の長さが 0m なら、モーションでポイントが動いていない)。道を作った時は Console にも長さを出す
 *   (CS_TestTimeControl のスロー・コマ送りと一緒に使うと、出し始め / 止める の値を決めやすい)
 * ・「モーション」を入れた物は、開始時に道を作っておく(初めて振った時に重くならないように)
 * ・Animator は空なら親から探す
 * ・「プレハブの変更を実行中に反映」が ON なら、エディターで実行中に Prefab Mode で開いているプレハブの中から、
 *   キャラクター(Animator)から見て同じ場所にある同じポイントを探し、その値を実行中のこのポイントにすぐ反映する
 *   反映するのは このスクリプトの値・ポイントの位置 / 向き / 大きさ・線や面の見た目(それぞれのスクリプトで決める)
 *   (Prefab Mode で開いていない時や、実行中にポイントを増やした時は反映されない。ポイントを増やしたら実行し直す)
 */
// ========================================

public abstract class CS_MotionTrailBase : MonoBehaviour
{
    [Serializable]
    public class MotionWindow
    {
        [CS_Label("ステート名"), Tooltip("Animator のステートの名前(例: Attack1)。空ならステートは問わない")]
        public string state = "";
        [CS_Label("モーション"), Tooltip("空ならモーションは問わない")]
        public AnimationClip motion;
        [CS_Label("出し始め(フレーム)"), Tooltip("モーションのこのフレームから、出し始める")]
        public int startFrame = 0;
        [CS_Label("止める(フレーム)"), Tooltip("モーションのこのフレームになったら、出すのをやめる。0 なら最後まで")]
        public int endFrame = 0;

        public bool IsSet => !string.IsNullOrEmpty(state) || motion != null;
        public float EndFrame => endFrame > 0 ? endFrame : float.PositiveInfinity;
    }

    [SerializeField, CS_Label("アニメーター"), Tooltip("空なら親から探す")]
    private Animator _animator;

    [Header("出すモーション")]
    [SerializeField, Tooltip("このステート・モーションを再生している間だけ出す")]
    private List<MotionWindow> _motions = new List<MotionWindow>();
    [SerializeField, CS_Label("次のステートに移り始めたら止める"), Tooltip("出すステートから別のステート(待機など)に切り替わっている間は出さない")]
    private bool _stopOnExit = true;

    [Header("出し方")]
    [SerializeField, CS_Label("遅らせる(フレーム)"), Tooltip("武器より何フレーム遅れて伸ばすか(モーションのフレーム)。止めた後も、遅れた分だけ伸びきってから消え始める。0 なら武器にぴったり付いていく")]
    private float _delayFrames = 0.0f;
    [SerializeField, CS_Label("尾の長さ(フレーム)"), Tooltip("頭(今のフレーム)から、何フレーム後ろまで出すか。0 なら出し始めからの全部")]
    private float _tailFrames = 0.0f;
    [SerializeField, CS_Label("消えるまでの時間(秒)"), Tooltip("止めてから、崩れて消えるまでの時間")]
    private float _lifetime = 0.3f;
    [SerializeField, CS_Label("消える時に縮める量", 0.0f, 1.0f), Tooltip("0 なら長さはそのままで崩れて消える。1 なら崩れながら尾が頭まで縮む")]
    private float _fadeShrink = 0.0f;
    [SerializeField, CS_Label("1フレームの分割数", 1, 12), Tooltip("形を作る時に、1フレームをいくつに分けて調べるか。多いほどなめらか")]
    private int _subdivisions = 4;
    [SerializeField, CS_Label("状態を画面に出す")]
    private bool _showGui = true;
    [SerializeField, CS_Label("プレハブの変更を実行中に反映"), Tooltip("エディターで実行中に、Prefab Mode で開いているプレハブの同じポイントの値をすぐ反映する")]
    private bool _livePrefabSync = true;

    // モーション1つ分の、キャラクターから見たアンカー(ポイントを動かすボーン)の位置・向き
    protected class BakedPath
    {
        public int subdivisions;
        public float frameRate;      // モーションのフレームレート(遅らせた分を伸ばす速さの初めの値)
        public float lastFrame;
        public Matrix4x4[] anchor;   // [フレーム × 分割数]
        public float length;         // ポイントが通った道の長さ(m)。確認用
    }

    // 開始時のキャラクターの骨の並び(道を作る時に、骨だけのコピーを作るため)
    private struct BoneSnapshot
    {
        public string name;
        public int parent;           // 親の番号(一番上は -1)
        public Vector3 localPosition;
        public Quaternion localRotation;
        public Vector3 localScale;
    }

    private readonly Dictionary<AnimationClip, BakedPath> _baked = new Dictionary<AnimationClip, BakedPath>();
    private readonly List<AnimatorClipInfo> _clipInfos = new List<AnimatorClipInfo>();

    private Transform _followBone;       // メッシュの子に置いた時に付いていくボーン
    private Matrix4x4 _boneRestInParent; // 開始時のポーズでの、親から見たそのボーン
    private Matrix4x4 _authoredLocal;    // プレハブで置いたポイントの位置・向き・大きさ(親から見た)
    private Transform _anchor;           // ポイントの位置を決めるボーン(付いていくボーン、無ければ親)
    private Matrix4x4 _pointInAnchor;    // アンカーから見たポイント
    private string _pathFromAnimator = "";
    private BoneSnapshot[] _bones;
    private int _anchorIndex = -1;       // _bones の中のアンカーの番号
    private readonly Dictionary<Transform, int> _boneIndex = new Dictionary<Transform, int>();
    private readonly List<KeyValuePair<int, ParentConstraint>> _constraints = new List<KeyValuePair<int, ParentConstraint>>(); // 骨の番号と、その骨に付いている Parent Constraint(親が先)
    private string _unsupportedConstraints = "";

    // 今のフレームで、出すモーションに合っている再生(ステート × 出すモーションの1行 ごと)
    private struct Candidate
    {
        public int key;                  // レイヤーとステート(同じ再生が続いているかを見る)
        public MotionWindow window;
        public AnimationClip clip;
        public float frame;              // モーションの何フレーム目か
        public bool exiting;             // 出すステートから、出さないステートへ切り替わり始めた
    }
    private readonly List<Candidate> _candidates = new List<Candidate>();
    private readonly Dictionary<(int, MotionWindow), float> _lastFrames = new Dictionary<(int, MotionWindow), float>(); // 前のフレームで見た、それぞれの再生のフレーム

    // 今出している1本
    private BakedPath _stroke;
    private MotionWindow _strokeWindow;
    private int _strokeKey;
    private float _strokeStart;          // 出し始めのフレーム
    private float _strokeEnd;            // 止めるフレーム
    private float _strokeLastFrame;      // 前のフレームで見た、モーションのフレーム
    private float _motionHead;           // 武器が今いるフレーム(出し始め〜止める の中)
    private float _headFrame;            // 描く頭のフレーム(「遅らせる」の分だけ _motionHead より後ろ)
    private float _tailFrame;
    private float _headRate;             // 頭が進む速さ(フレーム / 秒)。止めた後に遅れた分を伸ばす時に使う
    private float _lastAdvanceTime;
    private bool _emitting;
    private bool _catchingUp;            // 止めた後、遅れた分を伸ばしている途中
    private bool _fading;
    private float _fadeStartTime;
    private float _fadeTailFrom;
    private Matrix4x4 _strokeSpace;      // 線・面を置くキャラクターの位置・向き(止めた後はその時の物のまま)
    private bool _holdSpace;             // その場に残したまま伸ばす(キャラクターに付いていかない。HoldInPlace)
    private int _holdRequestFrame = -1;  // HoldInPlaceを呼んだフレーム(Time.frameCount。同じフレームに出し始めた物にも効かせる)
    private float _dissolve;             // 崩れ具合(0: そのまま 〜 1: 消えた)
    private string _playingText = "";

    private const float c_defaultFrameRate = 30.0f; // クリップが分からない時のフレームレート
    private const float c_restartFrames = 0.5f;     // モーションのフレームがこれより戻ったら、最初から再生し直したとみなす

    private static readonly List<CS_MotionTrailBase> s_guiOrder = new List<CS_MotionTrailBase>(); // 画面に出す時に行をずらす

    // ---- 線・面を描くスクリプトに渡す物 ----

    protected abstract string GuiTag { get; }   // 画面・Console に出す時の名前(例: Polyline)
    protected abstract void Draw();             // 毎フレームの最後に呼ぶ。今出している範囲を描く

    protected bool HasVisibleStroke => _stroke != null && _headFrame - _tailFrame >= 1e-3f;
    protected float HeadFrame => _headFrame;
    protected float TailFrame => _tailFrame;
    protected float StrokeStart => _strokeStart;
    protected float StrokeEnd => _strokeEnd;
    protected float Dissolve => _dissolve;

    // 頭(今のフレーム) → 尾 の順に、描く所のフレームを入れる(記録した道の細かさで区切る)
    protected void GetStrokeFrames(List<float> frames)
    {
        frames.Clear();
        if (!HasVisibleStroke) return;
        float sub = _stroke.subdivisions;
        frames.Add(_headFrame);
        for (int i = Mathf.CeilToInt(_headFrame * sub) - 1; i > _tailFrame * sub; i--) frames.Add(i / sub);
        frames.Add(_tailFrame);
    }

    // 今出している道の、あるフレームでの位置(ワールド)。offset はこのオブジェクトから見た位置(0 ならポイントそのもの)
    protected Vector3 StrokePoint(float frame, Vector3 offset)
    {
        return _strokeSpace.MultiplyPoint3x4(PointAt(_stroke, frame, offset));
    }

    // 同じ位置の、キャラクターから見た値(StrokeSpace を掛けるとワールドになる)。形を整える計算に使う
    protected Vector3 StrokeLocalPoint(float frame, Vector3 offset) => PointAt(_stroke, frame, offset);
    protected Matrix4x4 StrokeSpace => _strokeSpace;
    protected int StrokeSubdivisions => _stroke != null ? _stroke.subdivisions : 1;
    protected object StrokeId => _stroke;   // 出している道(モーション)が変わったかを見る

    // ---- 開始 ----

    protected virtual void Awake()
    {
        if (_animator == null) _animator = GetComponentInParent<Animator>();
        _authoredLocal = Matrix4x4.TRS(transform.localPosition, transform.localRotation, transform.localScale);
        _pathFromAnimator = _animator != null ? MakePath(_animator.transform, transform) : "";
        SetupAnchor();
        TakeBoneSnapshot();
    }

    // 開始時(まだモーションが入る前)のキャラクターの骨の並びと位置を覚える
    private void TakeBoneSnapshot()
    {
        if (_animator == null) return;
        Transform[] all = _animator.transform.GetComponentsInChildren<Transform>(true); // 親が先に並ぶ
        Dictionary<Transform, int> index = _boneIndex;
        index.Clear();
        _constraints.Clear();
        _unsupportedConstraints = "";
        _bones = new BoneSnapshot[all.Length];
        for (int i = 0; i < all.Length; i++)
        {
            Transform t = all[i];
            index[t] = i;
            foreach (Component c in t.GetComponents<Component>())
            {
                if (c is ParentConstraint pc) _constraints.Add(new KeyValuePair<int, ParentConstraint>(i, pc));
                else if (c is IConstraint) _unsupportedConstraints += $" {t.name}({c.GetType().Name})";
            }
            _bones[i] = new BoneSnapshot
            {
                name = t.name,
                parent = i == 0 || t.parent == null || !index.TryGetValue(t.parent, out int p) ? -1 : p,
                localPosition = t.localPosition,
                localRotation = t.localRotation,
                localScale = t.localScale,
            };
        }
        _anchorIndex = _anchor != null && index.TryGetValue(_anchor, out int a) ? a : -1;
    }

    protected virtual void Start()
    {
        // モーションが分かっている物は、先に道を作っておく(初めて振った時に重くなって、フレームが飛ばないように)
        foreach (MotionWindow w in _motions)
        {
            if (w != null && w.motion != null) GetBakedPath(w.motion);
        }
    }

    protected virtual void OnEnable()
    {
        s_guiOrder.Add(this);
    }

    protected virtual void OnDisable()
    {
        s_guiOrder.Remove(this);
    }

    // root から見た t の場所(例: Mesh_Weapon/polyline_points_Attch01)
    private static string MakePath(Transform root, Transform t)
    {
        string path = t.name;
        for (Transform p = t.parent; p != null && p != root; p = p.parent) path = p.name + "/" + path;
        return path;
    }

    // ポイントの位置を決めるボーン(アンカー)を決める
    // メッシュ(Skinned Mesh Renderer)の子なら、そのメッシュを動かしているボーンとの位置関係を、開始時のポーズで覚える
    private void SetupAnchor()
    {
        _anchor = transform.parent;
        _pointInAnchor = _authoredLocal;
        if (transform.parent == null) return;

        SkinnedMeshRenderer skin = null;
        for (Transform t = transform.parent; t != null; t = t.parent)
        {
            skin = t.GetComponent<SkinnedMeshRenderer>();
            if (skin != null) break;
            if (_animator != null && t == _animator.transform) break;
        }
        if (skin == null) return;

        _followBone = FindNearestBone(skin, transform.position);
        if (_followBone == null) return;
        _boneRestInParent = transform.parent.worldToLocalMatrix * _followBone.localToWorldMatrix;
        _anchor = _followBone;
        _pointInAnchor = _boneRestInParent.inverse * _authoredLocal;
    }

    // プレハブで置いた位置・向き・大きさを入れ直す
    private void SetAuthoredLocal(Vector3 position, Quaternion rotation, Vector3 scale)
    {
        _authoredLocal = Matrix4x4.TRS(position, rotation, scale);
        if (_followBone != null)
        {
            _pointInAnchor = _boneRestInParent.inverse * _authoredLocal;
        }
        else
        {
            _pointInAnchor = _authoredLocal;
            transform.SetLocalPositionAndRotation(position, rotation);
            transform.localScale = scale;
        }
    }

    // ポイントに一番近い頂点を、一番強く動かしているボーン
    private static Transform FindNearestBone(SkinnedMeshRenderer skin, Vector3 worldPos)
    {
        Transform[] bones = skin.bones;
        if (bones == null || bones.Length == 0) return skin.rootBone;
        if (bones.Length == 1) return bones[0] != null ? bones[0] : skin.rootBone;

        Mesh shared = skin.sharedMesh;
        if (shared == null || !shared.isReadable) return skin.rootBone;
        BoneWeight[] weights = shared.boneWeights;

        Mesh baked = new Mesh();
        skin.BakeMesh(baked, true);
        Vector3[] verts = baked.vertices;
        Destroy(baked);
        if (weights.Length != verts.Length) return skin.rootBone;

        Vector3 origin = skin.transform.position;
        Quaternion rot = skin.transform.rotation;
        int best = -1;
        float bestDist = float.MaxValue;
        for (int i = 0; i < verts.Length; i++)
        {
            float d = (origin + rot * verts[i] - worldPos).sqrMagnitude;
            if (d < bestDist) { bestDist = d; best = i; }
        }
        int bone = best >= 0 ? weights[best].boneIndex0 : -1; // boneIndex0 が一番重みの大きいボーン
        return bone >= 0 && bone < bones.Length && bones[bone] != null ? bones[bone] : skin.rootBone;
    }

    private void LateUpdate()
    {
#if UNITY_EDITOR
        if (_livePrefabSync) SyncFromPrefabStage();
#endif
        // メッシュの子に置いたポイントを、ボーンに合わせて動かす(Scene ビューで位置が分かるように)
        if (_followBone != null)
        {
            Matrix4x4 m = _followBone.localToWorldMatrix * _pointInAnchor;
            transform.SetPositionAndRotation(m.GetColumn(3), m.rotation);
        }

        CollectCandidates();
        UpdateStroke(Time.time);
        Draw();
    }

    // ---- 出すかどうか ----

    // 出し始める・伸ばす・止める
    private void UpdateStroke(float now)
    {
        // 出している物を、モーションのフレームに合わせて伸ばす
        if (_emitting)
        {
            bool continued = false;
            foreach (Candidate c in _candidates)
            {
                if (c.key != _strokeKey || c.window != _strokeWindow) continue;
                // 出さないステートへ切り替わり始めた・最初から再生し直した時は止める
                continued = !c.exiting && c.frame >= _strokeLastFrame - c_restartFrames;
                if (continued) Advance(c.frame, now);
                break;
            }
            if (!continued) Finish(now);
        }

        // 出し始めのフレームを今回越えた再生があれば、新しく出す
        // (フレームが飛んで止めるフレームまで越えていたら、出し始め〜止めるを出して、すぐ止める)
        foreach (Candidate c in _candidates)
        {
            if (c.exiting) continue;
            if (_emitting && c.key == _strokeKey && c.window == _strokeWindow) continue;
            bool seen = _lastFrames.TryGetValue((c.key, c.window), out float prev) && c.frame >= prev - c_restartFrames;
            if (!seen) prev = float.NegativeInfinity;   // 今回から見え始めた再生(最初から再生し直した時も)
            if (prev >= c.window.startFrame || c.frame < c.window.startFrame) continue;

            BakedPath path = GetBakedPath(c.clip);
            if (path == null) continue;
            _stroke = path;
            _strokeWindow = c.window;
            _strokeKey = c.key;
            _strokeEnd = Mathf.Min(c.window.EndFrame, path.lastFrame);
            _strokeStart = Mathf.Min(c.window.startFrame, _strokeEnd);
            _motionHead = _strokeStart;
            _headRate = path.frameRate > 0.0f ? path.frameRate : c_defaultFrameRate;
            _lastAdvanceTime = now;
            _emitting = true;
            _catchingUp = false;
            _fading = false;
            _dissolve = 0.0f;
            _strokeSpace = _animator.transform.localToWorldMatrix;
            _holdSpace = _holdRequestFrame == Time.frameCount;   // 同じフレームにHoldInPlaceを呼ばれていたら、出し始めからその場に残す
            Advance(c.frame, now);
        }

        _lastFrames.Clear();
        foreach (Candidate c in _candidates) _lastFrames[(c.key, c.window)] = c.frame;

        // 止めた後、遅らせた分を、振っていた時の速さで伸ばしきってから消え始める
        if (!_emitting && _catchingUp)
        {
            float dt = Mathf.Max(0.0f, now - _lastAdvanceTime);
            _lastAdvanceTime = now;
            _headFrame = Mathf.Min(_motionHead, _headFrame + _headRate * dt);
            UpdateTail();
            if (_headFrame >= _motionHead - 1e-4f)
            {
                _catchingUp = false;
                StartFade(now);
            }
        }

        // 止めた物は、その場に残して崩して消す(「消える時に縮める量」の分だけ、尾を頭の方へ縮める)
        if (!_emitting && _fading)
        {
            float k = _lifetime > 0.0f ? (now - _fadeStartTime) / _lifetime : 1.0f;
            _dissolve = Mathf.Clamp01(k);
            _tailFrame = Mathf.Lerp(_fadeTailFrom, _headFrame, _dissolve * Mathf.Clamp01(_fadeShrink));
            if (k >= 1.0f)
            {
                _fading = false;
                _stroke = null;
            }
        }
    }

    // 頭をモーションのフレームまで伸ばす(「遅らせる」の分だけ後ろ)。止めるフレームを越えていたら、止めるフレームまで伸ばして止める
    private void Advance(float frame, float now)
    {
        _strokeLastFrame = frame;
        float head = Mathf.Clamp(frame, _strokeStart, _strokeEnd);

        // 頭が進む速さ(攻撃の速さが変わっても、止めた後に同じ速さで伸ばせるように)
        float dt = now - _lastAdvanceTime;
        if (dt > 1e-5f && head > _motionHead)
        {
            float rate = (head - _motionHead) / dt;
            _headRate = Mathf.Lerp(_headRate, rate, 0.5f);
        }
        if (dt > 1e-5f) _lastAdvanceTime = now;
        _motionHead = head;

        _headFrame = Mathf.Max(_strokeStart, _motionHead - Mathf.Max(0.0f, _delayFrames));
        UpdateTail();
        if (!_holdSpace) _strokeSpace = _animator.transform.localToWorldMatrix;   // 出している間はキャラクターに付いていく(HoldInPlaceの後は、その場に残す)
        if (frame >= _strokeEnd) Finish(now);
    }

    // 今出している物(このフレームに出し始める物も)を、今のキャラクターの位置・向きで止めて、その場に残したまま伸ばす
    public void HoldInPlace()
    {
        _holdRequestFrame = Time.frameCount;
        if (_emitting) _holdSpace = true;
    }

    private void UpdateTail()
    {
        _tailFrame = _tailFrames > 0.0f ? Mathf.Max(_strokeStart, _headFrame - _tailFrames) : _strokeStart;
    }

    // 出すのをやめる。遅らせた分が残っていれば、伸ばしきってから消え始める
    private void Finish(float now)
    {
        if (!_emitting) return;
        _emitting = false;
        _lastAdvanceTime = now;
        if (_headFrame < _motionHead - 1e-4f)
        {
            if (_headRate <= 0.0f) _headRate = _stroke != null && _stroke.frameRate > 0.0f ? _stroke.frameRate : c_defaultFrameRate;
            _catchingUp = true;
        }
        else
        {
            StartFade(now);
        }
    }

    private void StartFade(float now)
    {
        _fading = true;
        _fadeStartTime = now;
        _fadeTailFrom = _tailFrame;
    }

    // 今再生しているステートのうち、「出すモーション」に合っている物を集める(フレームの範囲はここでは見ない)
    private void CollectCandidates()
    {
        _candidates.Clear();
        _playingText = "";
        if (_animator == null || !_animator.isActiveAndEnabled || _animator.runtimeAnimatorController == null) return;

        for (int layer = 0; layer < _animator.layerCount; layer++)
        {
            if (layer > 0 && _animator.GetLayerWeight(layer) <= 0.0f) continue;

            AnimatorStateInfo cur = _animator.GetCurrentAnimatorStateInfo(layer);
            _animator.GetCurrentAnimatorClipInfo(layer, _clipInfos);
            if (layer == 0) _playingText = MakePlayingText(cur);
            int curFrom = _candidates.Count;
            AddCandidates(layer, cur);
            if (!_animator.IsInTransition(layer)) continue;

            AnimatorStateInfo next = _animator.GetNextAnimatorStateInfo(layer);
            _animator.GetNextAnimatorClipInfo(layer, _clipInfos);
            if (layer == 0) _playingText += " → " + MakePlayingText(next);
            int nextFrom = _candidates.Count;
            AddCandidates(layer, next);

            if (next.fullPathHash == cur.fullPathHash)
            {
                // 同じステートを最初から再生し直している。新しい方だけを見る
                _candidates.RemoveRange(curFrom, nextFrom - curFrom);
            }
            else if (_stopOnExit && _candidates.Count == nextFrom)
            {
                // 出すステートから、出さないステート(待機など)へ切り替わり始めた
                for (int i = curFrom; i < nextFrom; i++)
                {
                    Candidate c = _candidates[i];
                    c.exiting = true;
                    _candidates[i] = c;
                }
            }
        }
    }

    // このステートに合う「出すモーション」の行を加える。_clipInfos はそのステートの物を入れておく
    private void AddCandidates(int layer, AnimatorStateInfo state)
    {
        if (_clipInfos.Count == 0) return;
        if (Mathf.Approximately(state.speed * state.speedMultiplier, 0.0f)) return; // 止めてあるステート(ポーズ待ちなど)では出さない

        AnimationClip main = MainClip();
        int key = unchecked(state.fullPathHash * 31 + layer);
        foreach (MotionWindow w in _motions)
        {
            if (w == null || !w.IsSet) continue;
            if (!string.IsNullOrEmpty(w.state) && !state.IsName(w.state)) continue;
            if (w.motion != null && !IsPlayingClip(w.motion)) continue;
            AnimationClip clip = w.motion != null ? w.motion : main;
            if (clip == null) continue;
            _candidates.Add(new Candidate { key = key, window = w, clip = clip, frame = StateFrame(state, clip) });
        }
    }

    private bool IsPlayingClip(AnimationClip clip)
    {
        foreach (AnimatorClipInfo info in _clipInfos)
        {
            if (info.clip == clip && info.weight > 0.0f) return true;
        }
        return false;
    }

    // 一番強く再生しているクリップ
    private AnimationClip MainClip()
    {
        AnimationClip clip = null;
        float weight = -1.0f;
        foreach (AnimatorClipInfo info in _clipInfos)
        {
            if (info.clip != null && info.weight > weight) { clip = info.clip; weight = info.weight; }
        }
        return clip;
    }

    // ステートが、モーション(クリップ)の何フレーム目を再生しているか(小数あり)
    private static float StateFrame(AnimatorStateInfo state, AnimationClip clip)
    {
        float normalized = state.loop ? Mathf.Repeat(state.normalizedTime, 1.0f) : state.normalizedTime;
        if (clip == null) return normalized * state.length * c_defaultFrameRate;
        return normalized * clip.length * clip.frameRate;
    }

    // 例: 「Attack1 / Take 001  16F / 80F」。ステート名は「出すモーション」に入れた名前と合った時だけ分かる
    private string MakePlayingText(AnimatorStateInfo state)
    {
        string stateName = "?";
        foreach (MotionWindow w in _motions)
        {
            if (w != null && !string.IsNullOrEmpty(w.state) && state.IsName(w.state)) { stateName = w.state; break; }
        }
        AnimationClip clip = MainClip();
        int frame = Mathf.FloorToInt(StateFrame(state, clip));
        if (clip == null) return $"{stateName} / (なし)  {frame}F";
        int last = Mathf.RoundToInt(clip.length * clip.frameRate);
        return $"{stateName} / {clip.name}  {frame}F / {last}F";
    }

    // ---- 形(モーションから作る) ----

    private BakedPath GetBakedPath(AnimationClip clip)
    {
        if (clip == null) return null;
        int sub = Mathf.Clamp(_subdivisions, 1, 12);
        if (_baked.TryGetValue(clip, out BakedPath path) && path != null && path.subdivisions == sub) return path;
        path = BakePath(clip, sub);
        _baked[clip] = path;
        return path;
    }

    // キャラクターの骨だけのコピー(見えない)を作って、そのモーションを1フレームずつ再生し、
    // キャラクターから見たアンカーの位置・向きを記録する。実行中のキャラクター本体は触らない
    private BakedPath BakePath(AnimationClip clip, int sub)
    {
        if (_animator == null || _bones == null || _anchorIndex < 0) return null;

        float frameRate = clip.frameRate > 0.0f ? clip.frameRate : c_defaultFrameRate;
        float lastFrame = clip.length * frameRate;
        int count = Mathf.CeilToInt(lastFrame * sub) + 1;
        BakedPath path = new BakedPath
        {
            subdivisions = sub,
            frameRate = frameRate,
            lastFrame = lastFrame,
            anchor = new Matrix4x4[count],
        };

        // 骨だけのコピーを作る(名前・親子・開始時の位置を同じにする。アニメーションは名前と並びで骨を探すため)
        Transform[] rig = new Transform[_bones.Length];
        for (int i = 0; i < _bones.Length; i++)
        {
            GameObject go = new GameObject(_bones[i].name);
            go.hideFlags = HideFlags.HideAndDontSave;
            Transform t = go.transform;
            if (_bones[i].parent >= 0) t.SetParent(rig[_bones[i].parent], false);
            if (i == 0)
            {
                t.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            }
            else
            {
                t.SetLocalPositionAndRotation(_bones[i].localPosition, _bones[i].localRotation);
            }
            t.localScale = _bones[i].localScale;
            rig[i] = t;
        }

        Transform root = rig[0];
        Transform anchor = rig[_anchorIndex];
        Animator rigAnimator = root.gameObject.AddComponent<Animator>();
        rigAnimator.avatar = _animator.avatar;
        rigAnimator.applyRootMotion = _animator.applyRootMotion;
        rigAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        rigAnimator.Rebind();

        PlayableGraph graph = PlayableGraph.Create($"{name}_TrailBake");
        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
        try
        {
            AnimationPlayableOutput output = AnimationPlayableOutput.Create(graph, "Bake", rigAnimator);
            AnimationClipPlayable playable = AnimationClipPlayable.Create(graph, clip);
            playable.SetApplyFootIK(false);
            output.SetSourcePlayable(playable);

            Vector3 prev = Vector3.zero;
            for (int i = 0; i < count; i++)
            {
                double time = Math.Min(i / (double)(sub * frameRate), clip.length);
                playable.SetTime(time);
                graph.Evaluate(0.0f);
                foreach (KeyValuePair<int, ParentConstraint> pair in _constraints) ApplyParentConstraint(pair.Value, rig[pair.Key], rig);
                path.anchor[i] = root.worldToLocalMatrix * anchor.localToWorldMatrix;

                Vector3 point = (path.anchor[i] * _pointInAnchor).GetColumn(3);
                if (i > 0) path.length += Vector3.Distance(prev, point);
                prev = point;
            }
        }
        finally
        {
            graph.Destroy();
            Destroy(root.gameObject);
        }

        string note = path.length < 0.001f ? "  ※ポイントがモーションで動いていない" : "";
        if (_unsupportedConstraints.Length > 0) note += $"  ※再現できないコンストレイント:{_unsupportedConstraints}";
        string message = $"[{GuiTag}] {name}: {clip.name} の道を作った  長さ {path.length:F2}m  ボーン {_bones[_anchorIndex].name}  Parent Constraint {_constraints.Count}個{note}";
        if (note.Length > 0) Debug.LogWarning(message, this);
        else Debug.Log(message, this);
        return path;
    }

    // Parent Constraint と同じ計算で、骨だけのコピーの骨を付ける(実行中は Unity が計算するが、コピーでは自分で計算する)
    // 位置 = ソース × 位置のオフセット(ソースから見た位置)、向き = ソースの向き × 回転のオフセット
    // 複数のソースは重みで混ぜる。コンストレイントの Weight や、効かせない軸は「At Rest」の値を使う
    private void ApplyParentConstraint(ParentConstraint pc, Transform target, Transform[] rig)
    {
        if (pc == null || !pc.enabled || !pc.constraintActive || pc.weight <= 0.0f) return;

        Vector3 pos = Vector3.zero;
        Quaternion rot = Quaternion.identity;
        float total = 0.0f;
        for (int s = 0; s < pc.sourceCount; s++)
        {
            ConstraintSource source = pc.GetSource(s);
            if (source.sourceTransform == null || source.weight <= 0.0f) continue;
            if (!_boneIndex.TryGetValue(source.sourceTransform, out int si)) continue; // キャラクターの外のソースは再現できない
            Transform src = rig[si];
            Quaternion q = src.rotation * Quaternion.Euler(pc.GetRotationOffset(s));
            total += source.weight;
            pos += src.TransformPoint(pc.GetTranslationOffset(s)) * source.weight;
            rot = Mathf.Approximately(total, source.weight) ? q : Quaternion.Slerp(rot, q, source.weight / total);
        }
        if (total <= 0.0f) return;
        pos /= total;

        Transform parent = target.parent;
        Vector3 localPos = parent != null ? parent.InverseTransformPoint(pos) : pos;
        Quaternion localRot = parent != null ? Quaternion.Inverse(parent.rotation) * rot : rot;

        Vector3 restPos = pc.translationAtRest;
        Axis tAxis = pc.translationAxis;
        localPos = new Vector3(
            (tAxis & Axis.X) != 0 ? Mathf.Lerp(restPos.x, localPos.x, pc.weight) : restPos.x,
            (tAxis & Axis.Y) != 0 ? Mathf.Lerp(restPos.y, localPos.y, pc.weight) : restPos.y,
            (tAxis & Axis.Z) != 0 ? Mathf.Lerp(restPos.z, localPos.z, pc.weight) : restPos.z);

        Quaternion restRot = Quaternion.Euler(pc.rotationAtRest);
        Axis rAxis = pc.rotationAxis;
        if (rAxis != (Axis.X | Axis.Y | Axis.Z))
        {
            Vector3 e = localRot.eulerAngles;
            Vector3 r = pc.rotationAtRest;
            localRot = Quaternion.Euler(
                (rAxis & Axis.X) != 0 ? e.x : r.x,
                (rAxis & Axis.Y) != 0 ? e.y : r.y,
                (rAxis & Axis.Z) != 0 ? e.z : r.z);
        }
        localRot = Quaternion.Slerp(restRot, localRot, pc.weight);

        target.SetLocalPositionAndRotation(localPos, localRot);
    }

    // 記録した道の、あるフレームでの位置(キャラクターから見た位置)。offset はポイントから見た位置
    private Vector3 PointAt(BakedPath path, float frame, Vector3 offset)
    {
        float s = Mathf.Clamp(frame * path.subdivisions, 0.0f, path.anchor.Length - 1);
        int i0 = Mathf.FloorToInt(s);
        int i1 = Mathf.Min(i0 + 1, path.anchor.Length - 1);
        Vector3 p0 = (path.anchor[i0] * _pointInAnchor).MultiplyPoint3x4(offset);
        Vector3 p1 = (path.anchor[i1] * _pointInAnchor).MultiplyPoint3x4(offset);
        return Vector3.Lerp(p0, p1, s - i0);
    }

#if UNITY_EDITOR
    // ---- Prefab Mode で開いているプレハブの値を、実行中のこのポイントに反映する(エディターのみ) ----
    private UnityEditor.SceneManagement.PrefabStage _syncStage;
    private CS_MotionTrailBase _syncSource;
    private float _syncRetryTime;
    private int _syncDirtyEmitter = -1;
    private int _syncDirtyTransform = -1;

    private void SyncFromPrefabStage()
    {
        UnityEditor.SceneManagement.PrefabStage stage = UnityEditor.SceneManagement.PrefabStageUtility.GetCurrentPrefabStage();
        if (stage == null)
        {
            _syncStage = null;
            _syncSource = null;
            return;
        }

        // 開いているプレハブが変わった・まだ見つかっていない時に探す(見つからない時は 0.5 秒ごと)
        bool reset = false;
        if (stage != _syncStage || (_syncSource == null && Time.unscaledTime >= _syncRetryTime))
        {
            _syncStage = stage;
            _syncSource = FindSameInStage(stage.prefabContentsRoot);
            _syncRetryTime = Time.unscaledTime + 0.5f;
            _syncDirtyEmitter = _syncDirtyTransform = -1;
            reset = true;
        }
        if (_syncSource == null) return;

        if (ConsumeDirty(_syncSource, ref _syncDirtyEmitter))
        {
            Animator keepAnimator = _animator; // Animator は実行中のキャラクターの物のまま
            OnBeforeSyncValues();
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(_syncSource), this);
            OnAfterSyncValues();
            _animator = keepAnimator;
        }

        SyncLook(_syncSource, reset);

        Transform srcTransform = _syncSource.transform;
        if (ConsumeDirty(srcTransform, ref _syncDirtyTransform))
        {
            SetAuthoredLocal(srcTransform.localPosition, srcTransform.localRotation, srcTransform.localScale);
        }
    }

    // 開いているプレハブの中の、キャラクター(Animator)から見て同じ場所にある同じ種類のポイント
    private CS_MotionTrailBase FindSameInStage(GameObject root)
    {
        if (root == null || string.IsNullOrEmpty(_pathFromAnimator)) return null;
        foreach (Animator animator in root.GetComponentsInChildren<Animator>(true))
        {
            Transform t = animator.transform.Find(_pathFromAnimator);
            if (t != null && t.GetComponent(GetType()) is CS_MotionTrailBase emitter && emitter != this) return emitter;
        }
        return null;
    }

    // 変更されていたら true(前に見た時から、エディターで値が変わったか)
    protected static bool ConsumeDirty(UnityEngine.Object obj, ref int last)
    {
        int dirty = UnityEditor.EditorUtility.GetDirtyCount(obj);
        if (dirty == last) return false;
        last = dirty;
        return true;
    }

    // このスクリプトの値を写す前後。実行中の物を指しているオブジェクトの参照は、写した後に戻す
    protected virtual void OnBeforeSyncValues() { }
    protected virtual void OnAfterSyncValues() { }

    // 線・面の見た目を写す。reset はプレハブを見つけ直した時(全部写し直す)
    protected virtual void SyncLook(CS_MotionTrailBase source, bool reset) { }
#endif

    private void OnGUI()
    {
        if (!_showGui) return;
        float y = 120.0f + Mathf.Max(0, s_guiOrder.IndexOf(this)) * 42.0f;
        string anim = _animator == null ? "Animator が見つからない" : _playingText;
        string emit = _emitting ? $"出している({_tailFrame:F0}F〜{_headFrame:F0}F)"
            : _catchingUp ? $"遅れた分を伸ばしている({_tailFrame:F0}F〜{_headFrame:F0}F / {_motionHead:F0}F)"
            : _fading ? "消えている途中" : "止めている";
        GUI.Label(new Rect(10, y, 1400, 22), $"[{GuiTag}] {name}   {emit}   再生中: {anim}");

        string windows = "";
        foreach (MotionWindow w in _motions)
        {
            if (w == null || !w.IsSet) continue;
            string target = !string.IsNullOrEmpty(w.state) ? w.state : w.motion.name;
            string end = w.endFrame > 0 ? $"{w.endFrame}F" : "最後";
            windows += $"{target} {w.startFrame}F〜{end}  ";
        }
        if (windows.Length == 0) windows = "(無し: 出さない)";
        string follow = _followBone != null ? $"   付いていくボーン: {_followBone.name}" : "";
        foreach (KeyValuePair<AnimationClip, BakedPath> pair in _baked)
        {
            if (pair.Key != null) follow += pair.Value != null ? $"   道({pair.Key.name}): {pair.Value.length:F2}m" : $"   道({pair.Key.name}): 作れなかった";
        }
#if UNITY_EDITOR
        if (_livePrefabSync && _syncSource != null && _syncStage != null) follow += $"   プレハブ({_syncStage.prefabContentsRoot.name})から反映中";
#endif
        GUI.Label(new Rect(10, y + 18.0f, 1400, 22), $"      出す範囲: {windows}{follow}");
    }
}
