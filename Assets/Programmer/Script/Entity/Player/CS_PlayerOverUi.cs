using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.UI;

/*
 * 奇襲の回り込みカメラの間、プレイヤーとプレイヤーのエフェクトを画面のUIより上に出すクラス(自分の画面だけ)
 * 体: ゲーム画面の写しをプレイヤーの形で切り抜き、一番上のUIとして貼り直す
 * エフェクト: エフェクトだけを透明な下地へ描き直し、その上に重ねる(半透明・加算の見え方はそのまま)
 *
 * 制作者：　中出峻輔
 */

// ========================================
/*
 * メモ
 * ・なぜ貼り直すか: HDRPでは、画面のUI(Screen Space - Overlay)はゲーム画面を描き終えた後に上へ重ねて描かれるため、
 *   3Dのプレイヤーを普通に描くだけでは、必ずUIの下になる。そこで、プレイヤーの部分だけを、UIのさらに上へ貼り直す
 * ・やり方(出している間だけ)
 *   1. HDRPのカスタムパス(CS_PlayerOverUiPass。後処理の後に差し込む)で、ゲーム画面の写しをテクスチャへ描く
 *   2. 同じカスタムパスで、プレイヤーの体のメッシュを白一色で描いて「切り抜きの型」を作る(黒い所は透明になる)
 *   3. 同じカスタムパスで、エフェクトだけを透明な黒の上に描く
 *   4. 一番上(_sortingOrder)のCanvasに全画面のRawImageを2枚置く
 *      ・下: 写しを型で切り抜いて貼る(SH_PlayerOverUiComposite)。見た目(光の当たり方・影・画面効果)はゲーム画面そのまま
 *      ・上: エフェクトの絵を乗算済みアルファで重ねる(同じシェーダー。_UseMaskを0、重ね方をOne OneMinusSrcAlphaにしたマテリアル)
 * ・エフェクトの二重描きを防ぐ: 出している間、エフェクトを_effectLayer(カメラに映さない層)へ移し、
 *   自分のカメラの描画からは外して、カスタムパスでだけ描く。消し終わったら元の層・カメラの設定に戻す
 *   → UIが無い所でも、エフェクトはこの重ねた絵で1回だけ見える
 *   弱点: 重ねた絵には後処理がかからないため、出している間はエフェクトのブルーム(光のにじみ)が無くなる
 * ・出すのは、回り込みカメラ(CS_PlayerAmbushOrbitCamera)が回り込んでいる・保っている間。体は_fadeInTime秒で出し、戻り始めたら_fadeOutTime秒で消す
 *   エフェクトは、出している間ずっと重ねた絵で見せる(フェードすると、その間エフェクトが薄くなるため)
 *   _debugAlwaysOnがオンなら、奇襲でなくても常に出す(見た目の確認用)
 * ・集めるRendererは、プレイヤーの子で、自分のカメラに映る層にある物(ミニマップのアイコンなどは除く)。Canvasの下にある物も除く
 *   ・体(型に描く): SkinnedMeshRenderer(半透明のマテリアルが混じっていても)と、マテリアルがすべて不透明(描く順番が2500以下)のMeshRenderer
 *   ・エフェクト: それ以外(パーティクル・トレイル・ライン・VFX、半透明のマテリアルのMeshRenderer。斬撃の帯 slash_ribbon など)
 *   ・層はGameObjectごとなので、体と同じGameObjectに付いているエフェクト(体のメッシュに付いたVFXなど)は移さない(UIの上には出ない)
 *   出し始めた時と、出している間_rescanInterval秒ごとに集め直す(途中で出たエフェクト・キャラクターの差し替えに付いていく)
 *   プレイヤーの子でないエフェクト(ワールドに出すヒットエフェクトなど)は対象外
 * ・テクスチャは自分のカメラの解像度で作り、解像度が変わったら作り直す
 * ・カスタムパスのVolume・Canvas・テクスチャ・マテリアルは、自分のプレイヤーの時だけ、初めて使う時に作る。消えた時に片付ける
 * ・シェーダーはInspectorで指定する(ビルドに含めるため。Shader.Findは使わない)
 * ・見た目の演出用なので通信はしない
 */
// ========================================

[RequireComponent(typeof(CS_Player))]
public class CS_PlayerOverUi : MonoBehaviour
{
    [Header("UIの上に出す")]
    [SerializeField] private bool _useOverUi = true;                   // 回り込みカメラの間、プレイヤーをUIの上に出すか
    [SerializeField][Min(0f)] private float _fadeInTime = 0.05f;       // 体を出す時間(秒。実時間)
    [SerializeField][Min(0f)] private float _fadeOutTime = 0.25f;      // 体を消す時間(秒。実時間)
    [SerializeField] private int _sortingOrder = 32000;                // 貼り直すCanvasの表示順(ほかのUIより大きく)
    [SerializeField] private bool _debugAlwaysOn = false;              // 確認用: 奇襲でなくても常に出す

    [Header("エフェクト")]
    [SerializeField] private bool _includeEffects = true;              // エフェクトもUIの上に出すか
    [SerializeField][Range(0, 31)] private int _effectLayer = 30;      // 出している間エフェクトを移す層(カメラに映さない層。ほかで使っていない番号にする)
    [SerializeField][Min(0.02f)] private float _rescanInterval = 0.1f; // 出している間、Rendererを集め直す間隔(秒。実時間)

    [Header("シェーダー")]
    [SerializeField] private Shader _maskShader;                       // 切り抜きの型を描くシェーダー(SH_PlayerOverUiMask)
    [SerializeField] private Shader _compositeShader;                  // 一番上のUIとして貼るシェーダー(SH_PlayerOverUiComposite。体・エフェクトの両方に使う)

    private const int OpaqueQueueMax = 2500;   // これ以下の描く順番のマテリアルを不透明とみなす

    private static readonly int MaskTexId = Shader.PropertyToID("_MaskTex");
    private static readonly int UseMaskId = Shader.PropertyToID("_UseMask");
    private static readonly int SrcBlendId = Shader.PropertyToID("_SrcBlend");
    private static readonly int DstBlendId = Shader.PropertyToID("_DstBlend");

    private readonly List<Renderer> _renderBuffer = new List<Renderer>();
    private readonly Dictionary<GameObject, int> _movedLayers = new Dictionary<GameObject, int>();   // 層を移したエフェクトと、元の層

    private CS_Player _player;
    private CS_PlayerAmbushOrbitCamera _orbitCamera;   // 回り込みカメラ(付いていなければ_debugAlwaysOnの時だけ出す)
    private Camera _camera;                            // 自分のカメラ
    private GameObject _volumeObject;
    private CS_PlayerOverUiPass _pass;
    private RTHandle _colorHandle;
    private RTHandle _maskHandle;
    private RTHandle _effectHandle;
    private Material _maskMaterial;
    private Material _compositeMaterial;
    private Material _effectMaterial;
    private GameObject _canvasObject;
    private RawImage _image;
    private RawImage _effectImage;
    private float _alpha;                              // 体の出し具合(0〜1)
    private bool _wasShowing;
    private float _rescanTimer;
    private bool _isCameraMaskChanged;                 // カメラからエフェクトの層を外しているか
    private bool _hadEffectLayerInCamera;              // 外す前、カメラにエフェクトの層が入っていたか

    private bool wantsShow => _useOverUi && (_debugAlwaysOn || (_orbitCamera != null && _orbitCamera.enabled && _orbitCamera.isOrbitHolding));
    private bool usesEffects => _includeEffects;

    private void Awake()
    {
        _player = GetComponent<CS_Player>();
        _orbitCamera = GetComponent<CS_PlayerAmbushOrbitCamera>();
    }

    private void OnDisable()
    {
        _alpha = 0f;
        _wasShowing = false;
        RestoreEffects();
        Apply();
    }

    private void OnDestroy()
    {
        RestoreEffects();
        if (_volumeObject != null) Destroy(_volumeObject);
        if (_canvasObject != null) Destroy(_canvasObject);
        ReleaseTextures();
        if (_maskMaterial != null) Destroy(_maskMaterial);
        if (_compositeMaterial != null) Destroy(_compositeMaterial);
        if (_effectMaterial != null) Destroy(_effectMaterial);
    }

    private void LateUpdate()
    {
        if (!_player.isLocalPlayer) return;

        bool show = wantsShow;
        if (!show && _alpha <= 0f)
        {
            _wasShowing = false;
            return;
        }
        if (show && !EnsureResources()) return;

        // 出し始めた時と、出している間一定の間隔で、Rendererを集め直す
        _rescanTimer -= Time.unscaledDeltaTime;
        if (show && (!_wasShowing || _rescanTimer <= 0f))
        {
            CollectRenderers();
            _rescanTimer = _rescanInterval;
        }
        _wasShowing = show;

        float fadeTime = show ? _fadeInTime : _fadeOutTime;
        float step = fadeTime > 0f ? Time.unscaledDeltaTime / fadeTime : 1f;
        _alpha = Mathf.MoveTowards(_alpha, show ? 1f : 0f, step);

        if (_alpha > 0f) EnsureTextureSize();
        if (_alpha <= 0f || !usesEffects) RestoreEffects();   // 消し終わった・エフェクトを出すのをやめた時は、層を元に戻す
        _pass.effectTarget = usesEffects ? _effectHandle : null;
        _pass.effectLayer = _effectLayer;
        Apply();
    }

    // 出し具合を、カスタムパスと貼り直すUIへ反映する
    private void Apply()
    {
        bool isVisible = _alpha > 0f;
        if (_pass != null) _pass.isActive = isVisible;
        if (_canvasObject != null && _canvasObject.activeSelf != isVisible) _canvasObject.SetActive(isVisible);
        if (_image != null) _image.color = new Color(1f, 1f, 1f, _alpha);
        if (_effectImage != null) _effectImage.enabled = isVisible && usesEffects;
    }

    // ========================================
    // 用意
    // ========================================

    // カスタムパス・マテリアル・貼り直すCanvasを用意する(初めて使う時に1回だけ)。使えない時はfalse
    private bool EnsureResources()
    {
        if (_pass != null) return true;
        if (_maskShader == null || _compositeShader == null) return false;

        CinemachineBrain brain = GetComponentInChildren<CinemachineBrain>(true);
        _camera = brain != null ? brain.GetComponent<Camera>() : null;
        if (_camera == null) return false;

        _maskMaterial = new Material(_maskShader) { hideFlags = HideFlags.HideAndDontSave };
        _compositeMaterial = new Material(_compositeShader) { hideFlags = HideFlags.HideAndDontSave };
        _effectMaterial = new Material(_compositeShader) { hideFlags = HideFlags.HideAndDontSave };
        _effectMaterial.SetFloat(UseMaskId, 0f);                                   // エフェクト: 型を使わず、乗算済みアルファで重ねる
        _effectMaterial.SetFloat(SrcBlendId, (float)BlendMode.One);
        _effectMaterial.SetFloat(DstBlendId, (float)BlendMode.OneMinusSrcAlpha);

        // カスタムパス(後処理の後に、自分のカメラの描画にだけ差し込む)。プレイヤーの子にはしない
        _volumeObject = new GameObject("PlayerOverUiPassVolume");
        CustomPassVolume volume = _volumeObject.AddComponent<CustomPassVolume>();
        volume.isGlobal = true;
        volume.injectionPoint = CustomPassInjectionPoint.AfterPostProcess;
        _pass = new CS_PlayerOverUiPass { name = "PlayerOverUi" };
        _pass.renderCamera = _camera;
        _pass.maskMaterial = _maskMaterial;
        volume.customPasses.Add(_pass);

        // 貼り直すCanvas(一番上)。クリックなどは受けない。体の上にエフェクトを重ねる
        _canvasObject = new GameObject("PlayerOverUiCanvas");
        Canvas canvas = _canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = _sortingOrder;
        _image = CreateFullScreenImage("Body", _compositeMaterial);
        _effectImage = CreateFullScreenImage("Effect", _effectMaterial);
        _canvasObject.SetActive(false);
        return true;
    }

    private RawImage CreateFullScreenImage(string imageName, Material material)
    {
        RawImage image = new GameObject(imageName, typeof(RectTransform)).AddComponent<RawImage>();
        image.rectTransform.SetParent(_canvasObject.transform, false);
        image.rectTransform.anchorMin = Vector2.zero;
        image.rectTransform.anchorMax = Vector2.one;
        image.rectTransform.offsetMin = Vector2.zero;
        image.rectTransform.offsetMax = Vector2.zero;
        image.raycastTarget = false;
        image.material = material;
        return image;
    }

    // テクスチャを、カメラの解像度で用意する(解像度が変わったら作り直す)
    private void EnsureTextureSize()
    {
        int width = Mathf.Max(1, _camera.pixelWidth);
        int height = Mathf.Max(1, _camera.pixelHeight);
        if (_colorHandle != null && _colorHandle.rt != null && _colorHandle.rt.width == width && _colorHandle.rt.height == height) return;

        ReleaseTextures();
        _colorHandle = RTHandles.Alloc(width, height, colorFormat: GraphicsFormat.R16G16B16A16_SFloat, filterMode: FilterMode.Bilinear, wrapMode: TextureWrapMode.Clamp, name: "PlayerOverUiColor");
        _maskHandle = RTHandles.Alloc(width, height, colorFormat: GraphicsFormat.R8_UNorm, filterMode: FilterMode.Bilinear, wrapMode: TextureWrapMode.Clamp, name: "PlayerOverUiMask");
        _effectHandle = RTHandles.Alloc(width, height, colorFormat: GraphicsFormat.R16G16B16A16_SFloat, filterMode: FilterMode.Bilinear, wrapMode: TextureWrapMode.Clamp, name: "PlayerOverUiEffect");

        _pass.colorTarget = _colorHandle;
        _pass.maskTarget = _maskHandle;
        _pass.effectTarget = usesEffects ? _effectHandle : null;
        _pass.effectLayer = _effectLayer;
        _image.texture = _colorHandle.rt;
        _effectImage.texture = _effectHandle.rt;
        _compositeMaterial.SetTexture(MaskTexId, _maskHandle.rt);
    }

    private void ReleaseTextures()
    {
        if (_pass != null)
        {
            _pass.colorTarget = null;
            _pass.maskTarget = null;
            _pass.effectTarget = null;
        }
        if (_colorHandle != null) RTHandles.Release(_colorHandle);
        if (_maskHandle != null) RTHandles.Release(_maskHandle);
        if (_effectHandle != null) RTHandles.Release(_effectHandle);
        _colorHandle = null;
        _maskHandle = null;
        _effectHandle = null;
    }

    // ========================================
    // Rendererを集める
    // ========================================

    // プレイヤーの子のRendererを、体(型に描く)とエフェクト(層を移す)に分けて集める
    private void CollectRenderers()
    {
        _pass.renderers.Clear();
        int cameraMask = _camera.cullingMask | (_isCameraMaskChanged && _hadEffectLayerInCamera ? 1 << _effectLayer : 0);

        GetComponentsInChildren(true, _renderBuffer);
        foreach (Renderer target in _renderBuffer)
        {
            GameObject owner = target.gameObject;
            bool isMoved = _movedLayers.ContainsKey(owner);
            if (!isMoved && (cameraMask & (1 << owner.layer)) == 0) continue;   // 自分のカメラに映らない物(ミニマップのアイコンなど)
            if (target.GetComponentInParent<Canvas>(true) != null) continue;

            if (IsBody(target))
            {
                _pass.renderers.Add(target);
                continue;
            }

            // 層はGameObjectごとなので、体と同じGameObjectに付いているエフェクト(体のメッシュのVFXなど)は移さない
            if (usesEffects && !isMoved && !HasBodyRenderer(owner)) MoveEffectLayer(owner);
        }
        _renderBuffer.Clear();
    }

    // 体か。SkinnedMeshRendererは常に体(目・髪などに半透明のマテリアルがあっても)。
    // MeshRendererは、マテリアルがすべて不透明なら体、半透明が混じればエフェクト(斬撃の帯など)。それ以外(パーティクル・トレイル・VFXなど)はエフェクト
    private static bool IsBody(Renderer target)
    {
        if (target is SkinnedMeshRenderer) return true;
        if (!(target is MeshRenderer)) return false;

        foreach (Material material in target.sharedMaterials)
        {
            if (material != null && material.renderQueue > OpaqueQueueMax) return false;
        }
        return true;
    }

    private static bool HasBodyRenderer(GameObject owner)
    {
        foreach (Renderer target in owner.GetComponents<Renderer>())
        {
            if (IsBody(target)) return true;
        }
        return false;
    }

    // エフェクトを、カメラに映さない層へ移す(カスタムパスでだけ描くため)
    private void MoveEffectLayer(GameObject target)
    {
        if (!_isCameraMaskChanged)
        {
            _hadEffectLayerInCamera = (_camera.cullingMask & (1 << _effectLayer)) != 0;
            _camera.cullingMask &= ~(1 << _effectLayer);
            _isCameraMaskChanged = true;
        }

        _movedLayers[target] = target.layer;
        target.layer = _effectLayer;
    }

    // 移したエフェクトの層と、カメラの設定を元に戻す
    private void RestoreEffects()
    {
        foreach (KeyValuePair<GameObject, int> pair in _movedLayers)
        {
            if (pair.Key != null && pair.Key.layer == _effectLayer) pair.Key.layer = pair.Value;
        }
        _movedLayers.Clear();

        if (_isCameraMaskChanged && _camera != null && _hadEffectLayerInCamera) _camera.cullingMask |= 1 << _effectLayer;
        _isCameraMaskChanged = false;
    }
}
