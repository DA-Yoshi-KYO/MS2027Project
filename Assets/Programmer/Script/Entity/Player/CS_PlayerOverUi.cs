using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.UI;

/*
 * 奇襲の回り込みカメラの間、プレイヤーとプレイヤーのエフェクトを画面のUIより上に出すクラス(自分の画面だけ)
 * ゲーム画面の写しを、プレイヤーの体の形とエフェクトの覆っている範囲で切り抜き、一番上のUIとして貼り直す
 *
 * 制作者：　中出峻輔
 */

// ========================================
/*
 * メモ
 * ・なぜ貼り直すか: HDRPでは、画面のUI(Screen Space - Overlay)はゲーム画面を描き終えた後に上へ重ねて描かれるため、
 *   3Dのプレイヤーを普通に描くだけでは、必ずUIの下になる。そこで、プレイヤーの部分だけを、UIのさらに上へ貼り直す
 * ・やり方(出している間だけ)
 *   1. 後処理の前に、HDRPのカスタムパス(CS_PlayerOverUiPass。EffectCoverage)で、エフェクトだけを透明な下地へ描く(覆っている範囲を決めるため)
 *   2. 後処理の後に、同じクラスのカスタムパス(ScreenCopy)で、ゲーム画面の写しと、体を白一色で描いた「切り抜きの型」を作る
 *   3. 一番上(_sortingOrder)のCanvasに全画面のRawImageを置き、写しを「体の型」と「エフェクトの覆っている範囲」で切り抜いて貼る
 *      (SH_PlayerOverUiComposite。濃さは2つの大きい方)
 * ・見た目は、後処理まで終わったゲーム画面そのまま(露出・トーンマップ・ブルーム・動的解像度もいつもどおり)
 *   エフェクトもゲーム画面に普段どおり描かせ、1の絵は「どこを覆っているか」にだけ使う(色は使わない)
 *   半透明のエフェクトの所は、その下のゲーム画面(背景)ごとUIの上に出る
 * ・エフェクトの覆っている範囲は、エフェクトのアルファと明るさの大きい方 × _effectCoverageGain(加算のエフェクトはアルファを書かないため、明るさでも拾う)
 * ・出すのは、回り込みカメラ(CS_PlayerAmbushOrbitCamera)が回り込んでいる・保っている間。_fadeInTime秒で出し、戻り始めたら_fadeOutTime秒で消す
 *   _debugAlwaysOnがオンなら、奇襲でなくても常に出す(見た目の確認用)
 * ・カスタムパスが実際に描いた時だけ貼る(lastExecutedFrame)。HDRPがカスタムパスを実行しない時(エディタでPrefabを単独で開いている間など)に、
 *   古い絵や真っ黒な絵を貼らないようにする
 * ・集めるRendererは、プレイヤーの子で、自分のカメラに映る層にある物(ミニマップのアイコンなどは除く)。Canvasの下にある物も除く
 *   ・体(型に描く): SkinnedMeshRenderer(半透明のマテリアルが混じっていても)と、マテリアルがすべて不透明(描く順番が2500以下)のMeshRenderer
 *   ・エフェクト: それ以外(パーティクル・トレイル・ライン、半透明のマテリアルのMeshRenderer。斬撃の帯 slash_ribbon など)
 *     VFX Graph(VisualEffect)は描けないので対象外(UIの上には出ない)
 *   出し始めた時と、出している間_rescanInterval秒ごとに集め直す(途中で出たエフェクト・キャラクターの差し替えに付いていく)
 *   プレイヤーの子でないエフェクト(ワールドに出すヒットエフェクトなど)は対象外
 * ・テクスチャは自分のカメラの解像度で作り、解像度が変わったら作り直す
 * ・カスタムパスのVolume・Canvas・テクスチャ・マテリアルは、自分のプレイヤーの時だけ、初めて使う時に作る。消えた時に片付ける
 * ・シェーダーはInspectorで指定する(ビルドに含めるため。Shader.Findは使わない)
 * ・見た目の演出用なので通信はしない
 */
// ========================================

public class CS_PlayerOverUi : MonoBehaviour
{
    [Header("UIの上に出す")]
    [SerializeField] private bool _useOverUi = true;                   // 回り込みカメラの間、プレイヤーをUIの上に出すか
    [SerializeField][Min(0f)] private float _fadeInTime = 0.05f;       // 出す時間(秒。実時間)
    [SerializeField][Min(0f)] private float _fadeOutTime = 0.25f;      // 消す時間(秒。実時間)
    [SerializeField] private int _sortingOrder = 32000;                // 貼り直すCanvasの表示順(ほかのUIより大きく)
    [SerializeField] private bool _debugAlwaysOn = false;              // 確認用: 奇襲でなくても常に出す

    [Header("エフェクト")]
    [SerializeField] private bool _includeEffects = true;              // エフェクトもUIの上に出すか
    [SerializeField][Min(0.01f)] private float _effectCoverageGain = 2f;   // エフェクトの覆っている範囲の濃さの倍率(大きいほど、薄いエフェクトの所もはっきりUIの上に出る)
    [SerializeField][Min(0.02f)] private float _rescanInterval = 0.1f; // 出している間、Rendererを集め直す間隔(秒。実時間)

    [Header("シェーダー")]
    [SerializeField] private Shader _maskShader;                       // 切り抜きの型を描くシェーダー(SH_PlayerOverUiMask)
    [SerializeField] private Shader _compositeShader;                  // 一番上のUIとして貼るシェーダー(SH_PlayerOverUiComposite)

    private const int OpaqueQueueMax = 2500;   // これ以下の描く順番のマテリアルを不透明とみなす

    private static readonly int MaskTexId = Shader.PropertyToID("_MaskTex");
    private static readonly int EffectTexId = Shader.PropertyToID("_EffectTex");
    private static readonly int UseEffectId = Shader.PropertyToID("_UseEffect");
    private static readonly int EffectGainId = Shader.PropertyToID("_EffectGain");

    private readonly List<Renderer> _renderBuffer = new List<Renderer>();

    private CS_Player _player;
    private CS_PlayerAmbushOrbitCamera _orbitCamera;   // 回り込みカメラ(付いていなければ_debugAlwaysOnの時だけ出す)
    private Camera _camera;                            // 自分のカメラ
    private GameObject _volumeObject;
    private CS_PlayerOverUiPass _coveragePass;         // 後処理の前: エフェクトの覆っている範囲
    private CS_PlayerOverUiPass _copyPass;             // 後処理の後: ゲーム画面の写しと体の型
    private RTHandle _colorHandle;
    private RTHandle _maskHandle;
    private RTHandle _effectHandle;
    private Material _maskMaterial;
    private Material _compositeMaterial;
    private GameObject _canvasObject;
    private RawImage _image;
    private float _alpha;                              // 出し具合(0〜1)
    private bool _wasShowing;
    private float _rescanTimer;

    private bool wantsShow => _useOverUi && (_debugAlwaysOn || (_orbitCamera != null && _orbitCamera.enabled && _orbitCamera.isOrbitHolding));

    private void Awake()
    {
        _player = GetComponent<CS_Player>();
        _orbitCamera = GetComponent<CS_PlayerAmbushOrbitCamera>();
    }

    private void OnDisable()
    {
        _alpha = 0f;
        _wasShowing = false;
        Apply();
    }

    private void OnDestroy()
    {
        if (_volumeObject != null) Destroy(_volumeObject);
        if (_canvasObject != null) Destroy(_canvasObject);
        ReleaseTextures();
        if (_maskMaterial != null) Destroy(_maskMaterial);
        if (_compositeMaterial != null) Destroy(_compositeMaterial);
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
        Apply();
    }

    // 出し具合を、カスタムパスと貼り直すUIへ反映する
    private void Apply()
    {
        bool isActive = _alpha > 0f;
        if (_coveragePass != null) _coveragePass.isActive = isActive && _includeEffects;
        if (_copyPass != null) _copyPass.isActive = isActive;

        // カスタムパスが描いた時だけ貼る(描かれていない時に、古い絵・真っ黒な絵を貼らない)
        // 描くのはこのフレームの後なので、前のフレームまでに描いていれば貼る
        bool isDrawn = _copyPass != null && _copyPass.lastExecutedFrame >= Time.frameCount - 2;
        bool isVisible = isActive && isDrawn;
        if (_canvasObject != null && _canvasObject.activeSelf != isVisible) _canvasObject.SetActive(isVisible);
        if (_image != null) _image.color = new Color(1f, 1f, 1f, _alpha);

        if (_compositeMaterial != null)
        {
            bool usesEffects = _includeEffects && _coveragePass != null && _coveragePass.lastExecutedFrame >= Time.frameCount - 2;
            _compositeMaterial.SetFloat(UseEffectId, usesEffects ? 1f : 0f);
            _compositeMaterial.SetFloat(EffectGainId, _effectCoverageGain);
        }
    }

    // ========================================
    // 用意
    // ========================================

    // カスタムパス・マテリアル・貼り直すCanvasを用意する(初めて使う時に1回だけ)。使えない時はfalse
    private bool EnsureResources()
    {
        if (_copyPass != null) return true;
        if (_maskShader == null || _compositeShader == null) return false;

        CinemachineBrain brain = GetComponentInChildren<CinemachineBrain>(true);
        _camera = brain != null ? brain.GetComponent<Camera>() : null;
        if (_camera == null) return false;

        _maskMaterial = new Material(_maskShader) { hideFlags = HideFlags.HideAndDontSave };
        _compositeMaterial = new Material(_compositeShader) { hideFlags = HideFlags.HideAndDontSave };

        // カスタムパス(自分のカメラの描画にだけ差し込む)。後処理の前と後で1つずつ。プレイヤーの子にはしない
        _volumeObject = new GameObject("PlayerOverUiPassVolume");
        _coveragePass = CreatePass(CustomPassInjectionPoint.BeforePostProcess, CS_PlayerOverUiPass.Stage.EffectCoverage, "PlayerOverUiEffectCoverage");
        _copyPass = CreatePass(CustomPassInjectionPoint.AfterPostProcess, CS_PlayerOverUiPass.Stage.ScreenCopy, "PlayerOverUiScreenCopy");
        _copyPass.maskMaterial = _maskMaterial;

        // 貼り直すCanvas(一番上)。クリックなどは受けない
        _canvasObject = new GameObject("PlayerOverUiCanvas");
        Canvas canvas = _canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = _sortingOrder;
        _image = new GameObject("Image", typeof(RectTransform)).AddComponent<RawImage>();
        _image.rectTransform.SetParent(_canvasObject.transform, false);
        _image.rectTransform.anchorMin = Vector2.zero;
        _image.rectTransform.anchorMax = Vector2.one;
        _image.rectTransform.offsetMin = Vector2.zero;
        _image.rectTransform.offsetMax = Vector2.zero;
        _image.raycastTarget = false;
        _image.material = _compositeMaterial;
        _canvasObject.SetActive(false);
        return true;
    }

    private CS_PlayerOverUiPass CreatePass(CustomPassInjectionPoint injectionPoint, CS_PlayerOverUiPass.Stage stage, string passName)
    {
        CustomPassVolume volume = _volumeObject.AddComponent<CustomPassVolume>();
        volume.isGlobal = true;
        volume.injectionPoint = injectionPoint;
        CS_PlayerOverUiPass pass = new CS_PlayerOverUiPass { name = passName, stage = stage, renderCamera = _camera };
        volume.customPasses.Add(pass);
        return pass;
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

        _copyPass.colorTarget = _colorHandle;
        _copyPass.maskTarget = _maskHandle;
        _coveragePass.effectTarget = _effectHandle;
        _image.texture = _colorHandle.rt;
        _compositeMaterial.SetTexture(MaskTexId, _maskHandle.rt);
        _compositeMaterial.SetTexture(EffectTexId, _effectHandle.rt);
    }

    private void ReleaseTextures()
    {
        if (_copyPass != null)
        {
            _copyPass.colorTarget = null;
            _copyPass.maskTarget = null;
        }
        if (_coveragePass != null) _coveragePass.effectTarget = null;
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

    // プレイヤーの子のRendererを、体(型に描く)とエフェクト(覆っている範囲を描く)に分けて集める
    private void CollectRenderers()
    {
        _copyPass.bodyRenderers.Clear();
        _coveragePass.effectRenderers.Clear();

        GetComponentsInChildren(true, _renderBuffer);
        foreach (Renderer target in _renderBuffer)
        {
            if ((_camera.cullingMask & (1 << target.gameObject.layer)) == 0) continue;   // 自分のカメラに映らない物(ミニマップのアイコンなど)
            if (target.GetComponentInParent<Canvas>(true) != null) continue;
            if (target is UnityEngine.VFX.VFXRenderer) continue;   // VFX Graphは描けない

            if (IsBody(target)) _copyPass.bodyRenderers.Add(target);
            else _coveragePass.effectRenderers.Add(target);
        }
        _renderBuffer.Clear();
    }

    // 体か。SkinnedMeshRendererは常に体(目・髪などに半透明のマテリアルがあっても)。
    // MeshRendererは、マテリアルがすべて不透明なら体、半透明が混じればエフェクト(斬撃の帯など)。それ以外(パーティクル・トレイルなど)はエフェクト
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
}
