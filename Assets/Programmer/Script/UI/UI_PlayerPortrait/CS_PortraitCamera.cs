/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-11 | 初回作成
 * ================================================ */

using UnityEngine;

/// <summary>
/// 顔アイコン用のカメラ。プレイヤーPrefabの子に置く。
/// ・通常は無効にしておき、ローカルプレイヤー(IsOwner)のときだけ ActivateAsLocal() で有効にする
///   (他のプレイヤーのカメラまで描画して、負荷を増やさないため)
/// ・顔のメッシュ(Mesh_Nose)の位置を毎フレーム追いかけ、走って顔の高さが変わっても顔が映り続ける
/// ・カメラの向きは、頭の骨の動きを _turnFollow の割合だけ追いかける
///   (全部追うと、アイコンの中で顔が止まって見えるため)
/// ・映像はRenderTextureへ描画し、Model経由で顔アイコンのUIへ渡す
/// ・このカメラのタグは MainCamera にしない(Camera.main がこのカメラになるのを防ぐため)
/// </summary>
[RequireComponent(typeof(Camera))]
public class CS_PortraitCamera : MonoBehaviour
{
    // =========================================================
    // Inspector
    // =========================================================

    [Header("映像の大きさ")]

    [Tooltip("RenderTextureの幅(ピクセル)。UIに表示する大きさより少し大きいくらいで十分")]
    [Min(16)]
    [SerializeField]
    private int _textureWidth = 256;

    [Tooltip("RenderTextureの高さ(ピクセル)")]
    [Min(16)]
    [SerializeField]
    private int _textureHeight = 256;

    [Tooltip("深度バッファのビット数。0 / 16 / 24 のどれか")]
    [SerializeField]
    private int _depthBits = 24;

    [Header("顔の追従")]

    [Tooltip("顔のメッシュを探す範囲。未設定ならプレイヤーのルートを使う")]
    [SerializeField]
    private Transform _searchRoot;

    [Tooltip("追いかける顔のメッシュ(Renderer)の名前")]
    [SerializeField]
    private string _targetName = "Mesh_Nose";

    [Tooltip("体の向きの基準にするTransform。未設定ならプレイヤーのルートを使う。" +
             "このTransformの正面(Z軸)の方向へ、カメラを置く")]
    [SerializeField]
    private Transform _facingRoot;

    [Tooltip("顔の中心からカメラまでの距離と向き(顔の向きから見た位置)。" +
             "Zがプラスなら、顔の正面から映す")]
    [SerializeField]
    private Vector3 _cameraOffset = new Vector3(0f, 0f, 0.8f);

    [Tooltip("映す位置の調整(顔の向きから見た位置)。" +
             "Yをプラスにすると、顔が画面の下寄りになる")]
    [SerializeField]
    private Vector3 _lookOffset = Vector3.zero;

    [Tooltip("頭の向きを追いかける強さ。0なら体の向きのまま、1なら顔がいつも正面から映る。" +
             "小さくすると、アイコンの中で顔の動きが大きく見える")]
    [Range(0f, 1f)]
    [SerializeField]
    private float _turnFollow = 0.5f;

    [Tooltip("追従をなめらかにする時間(秒)。0なら顔にぴったり追従する")]
    [Min(0f)]
    [SerializeField]
    private float _smoothTime = 0f;

    [Tooltip("trueの場合、顔のメッシュが画面外でも、アニメーションを更新し続ける。" +
             "SkinnedMeshRendererの位置が止まって見える場合に有効にする")]
    [SerializeField]
    private bool _updateMeshWhenOffscreen = true;

    // =========================================================
    // 内部フィールド
    // =========================================================

    private Camera _camera;
    private RenderTexture _texture;
    private CS_UIPlayerPortraitModel _model;

    // 追いかける顔のメッシュ
    private Renderer _target;

    // 顔のメッシュを動かしている頭の骨と、骨から顔の向きを求めるためのバインドポーズ
    private Transform _headBone;
    private Matrix4x4 _headBindPose;

    // 顔のメッシュの中心(メッシュから見た位置)
    private Vector3 _faceCenter;

    // なめらかな追従に使う、現在の注視点と速度
    private Vector3 _smoothedLookPoint;
    private Vector3 _lookPointVelocity;

    private bool _hasSmoothedLookPoint;

    // =========================================================
    // Unityイベント
    // =========================================================

    private void Awake()
    {
        _camera = GetComponent<Camera>();

        // ローカルプレイヤーになるまでは描画しない。
        _camera.enabled = false;
    }

    private void LateUpdate()
    {
        if (_model == null)
            return;

        FollowFace();
    }

    private void OnDestroy()
    {
        Deactivate();
    }

    // =========================================================
    // 公開API
    // =========================================================

    /// <summary>
    /// このカメラをローカルプレイヤーの顔アイコン用として有効にする。
    /// IsOwner のプレイヤーが OnNetworkSpawn で呼ぶ。
    /// </summary>
    public void ActivateAsLocal()
    {
        if (_model != null)
            return;

        if (_camera == null)
            _camera = GetComponent<Camera>();

        FindTarget();

        _texture = new RenderTexture(
            _textureWidth,
            _textureHeight,
            _depthBits,
            RenderTextureFormat.ARGB32
        )
        {
            name = "PortraitRenderTexture",
        };

        _texture.Create();

        _camera.targetTexture = _texture;
        _camera.enabled = true;

        _model = new CS_UIPlayerPortraitModel();
        _model.SetTexture(_texture);

        // 最初のフレームから、顔の位置へ置いておく。
        _hasSmoothedLookPoint = false;
        FollowFace();

        _model.BindAsLocal();
    }

    /// <summary>
    /// 描画を止めて、映像とModelを破棄する。
    /// プレイヤーが消える時は自動で呼ばれる。
    /// </summary>
    public void Deactivate()
    {
        if (_model != null)
        {
            _model.Dispose();
            _model = null;
        }

        if (_camera != null)
        {
            _camera.enabled = false;
            _camera.targetTexture = null;
        }

        if (_texture != null)
        {
            _texture.Release();
            Destroy(_texture);
            _texture = null;
        }

        _target = null;
        _headBone = null;
        _hasSmoothedLookPoint = false;
    }

    // =========================================================
    // 顔の追従
    // =========================================================

    /// <summary>
    /// 顔のメッシュ(Mesh_Nose)を探す。
    /// プレイヤーPrefabの子から、名前が一致するRendererを探して覚える。
    /// </summary>
    private void FindTarget()
    {
        _target = null;
        _headBone = null;

        Transform root =
            _searchRoot != null
                ? _searchRoot
                : transform.root;

        Renderer[] renderers =
            root.GetComponentsInChildren<
                Renderer
            >(true);

        for (int i = 0;
             i < renderers.Length;
             i++)
        {
            Renderer candidate =
                renderers[i];

            if (candidate == null ||
                candidate.name != _targetName)
            {
                continue;
            }

            _target = candidate;
            break;
        }

        if (_target == null)
        {
            Debug.LogWarning(
                $"[{nameof(CS_PortraitCamera)}] " +
                $"顔のメッシュが見つかりません: {_targetName}。" +
                "カメラは追従せず、置いた位置のままになります。",
                this
            );

            return;
        }

        // アニメーションで動く顔(SkinnedMeshRenderer)は、
        // 画面外だと位置が更新されないことがあるため、更新し続ける設定にする。
        if (_updateMeshWhenOffscreen &&
            _target is SkinnedMeshRenderer skinned)
        {
            skinned.updateWhenOffscreen = true;
        }

        FindHeadBone();
    }

    /// <summary>
    /// 顔のメッシュを動かしている頭の骨と、そのバインドポーズを覚える。
    /// 見つからない時は、向きの基準に _facingRoot を使う。
    /// </summary>
    private void FindHeadBone()
    {
        if (_target is not SkinnedMeshRenderer skinned ||
            skinned.sharedMesh == null ||
            skinned.rootBone == null)
        {
            return;
        }

        int index =
            System.Array.IndexOf(
                skinned.bones,
                skinned.rootBone
            );

        Matrix4x4[] bindPoses =
            skinned.sharedMesh.bindposes;

        if (index < 0 ||
            index >= bindPoses.Length)
        {
            return;
        }

        _headBone = skinned.rootBone;
        _headBindPose = bindPoses[index];
        _faceCenter = skinned.sharedMesh.bounds.center;
    }

    /// <summary>
    /// 今の顔の中心と向きを求める。
    /// 頭の骨があれば、体の向きから頭の向きへ _turnFollow の割合だけ回す。
    /// なければ基準Transformの向きを使う。
    /// </summary>
    private void GetFacePose(
        out Vector3 center,
        out Quaternion rotation)
    {
        Transform facing =
            _facingRoot != null
                ? _facingRoot
                : transform.root;

        if (_headBone != null)
        {
            // バインドポーズを掛けると、骨の軸の向きに関係なく、顔の正面がZ軸になる。
            Matrix4x4 faceToWorld =
                _headBone.localToWorldMatrix *
                _headBindPose;

            center = faceToWorld.MultiplyPoint3x4(_faceCenter);
            rotation =
                Quaternion.Slerp(
                    facing.rotation,
                    faceToWorld.rotation,
                    _turnFollow
                );
            return;
        }

        center = _target.bounds.center;
        rotation = facing.rotation;
    }

    /// <summary>
    /// カメラを、顔の中心を映す位置へ動かす。
    /// 位置は顔の中心に、向きは頭の骨の動きに合わせる。
    /// </summary>
    private void FollowFace()
    {
        if (_target == null)
            return;

        // 走ると顔の高さや向きが変わるので、毎フレーム取り直す。
        GetFacePose(
            out Vector3 faceCenter,
            out Quaternion facingRotation
        );

        Vector3 lookPoint =
            faceCenter +
            facingRotation * _lookOffset;

        if (_smoothTime > 0f &&
            _hasSmoothedLookPoint)
        {
            _smoothedLookPoint =
                Vector3.SmoothDamp(
                    _smoothedLookPoint,
                    lookPoint,
                    ref _lookPointVelocity,
                    _smoothTime,
                    Mathf.Infinity,
                    Time.unscaledDeltaTime
                );
        }
        else
        {
            _smoothedLookPoint = lookPoint;
            _lookPointVelocity = Vector3.zero;
            _hasSmoothedLookPoint = true;
        }

        Vector3 cameraPosition =
            _smoothedLookPoint +
            facingRotation * _cameraOffset;

        Vector3 toLook =
            _smoothedLookPoint - cameraPosition;

        // カメラと注視点が重なると向きが決まらないため、動かさない。
        if (toLook.sqrMagnitude <= 0.0001f)
            return;

        transform.SetPositionAndRotation(
            cameraPosition,
            Quaternion.LookRotation(
                toLook,
                facingRotation * Vector3.up
            )
        );
    }
}