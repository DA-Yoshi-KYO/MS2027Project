/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-08 | 初回作成
 * ================================================ */

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// タイトルの選択ボタン1つ分の表示を制御するView。
/// 選択時は、明るい文字と下敷き(Select)の透明度を上げながら左へ動かし、グリッチをかける。
/// 非選択時は、右へ戻しながら透明度を下げる。
/// 暗い文字と下敷き(NotSelect)は透明度を変えず、明るい側と同じ動き(位置・イージング・遅れ)をする。
/// 切り替えの途中で位置がずれて見えないようにするため。
/// 選択の動きが終わって明るい側が完全に不透明になったら隠し、選択が外れたら直ちに再表示する。
/// </summary>
public class CS_TitleSelectButtonView : MonoBehaviour
{
    // =========================================================
    // Inspector
    // =========================================================

    [Header("選択時の見た目(明るい文字と下敷き)")]

    [Tooltip("Select配下のImageを登録する(BackImage、SoloTextImage、BackBlackImage、BackRedImageなど)。" +
             "遅れて動かしたいImageは、Delayに秒数を設定する")]
    [SerializeField]
    private List<LayerSetting> _layers = new();

    [Header("非選択時の見た目(暗い文字と下敷き)")]

    [Tooltip("NotSelectのGameObject。選択の動きが終わったら非表示にし、選択が外れたら直ちに表示する")]
    [SerializeField]
    private GameObject _notSelectRoot;

    [Tooltip("NotSelect配下のImageを登録する。明るい側と同じ動きをするが、透明度は変えない。" +
             "Delayは、明るい側の対応するImageと同じ値にする")]
    [SerializeField]
    private List<LayerSetting> _notSelectLayers = new();

    [Header("動き")]

    [Tooltip("選択時にImageが動く距離。Xがマイナスなら左へ出る。非選択のときはエディタ上の位置に戻る")]
    [SerializeField]
    private Vector2 _selectedOffset = new Vector2(-40f, 0f);

    [Tooltip("1回の動きにかかる時間(秒)")]
    [Min(0.01f)]
    [SerializeField]
    private float _duration = 0.25f;

    [Tooltip("イージングの強さ。大きいほど、動き始めの勢いが強くなる")]
    [Range(1f, 6f)]
    [SerializeField]
    private float _easePower = 4f;

    [Header("グリッチ")]

    [Tooltip("選択中だけ適用するグリッチのマテリアル")]
    [SerializeField]
    private Material _glitchMaterial;

    [Tooltip("グリッチをかけるImage。通常はSelect側の文字のImageを登録する")]
    [SerializeField]
    private List<Image> _glitchImages = new();

    // =========================================================
    // 内部フィールド
    // =========================================================

    private readonly List<LayerState> _layerStates = new();
    private readonly List<Material> _originalMaterials = new();

    private bool _isSelected;
    private bool _isAnimating;
    private bool _isInitialized;

    public bool isSelected => _isSelected;

    // =========================================================
    // Unityイベント
    // =========================================================

    private void Awake()
    {
        EnsureInitialized();
    }

    /// <summary>
    /// 初期状態を保持する。1回だけ実行する。
    /// 親のViewのAwakeから先にSetSelectedが呼ばれても動くように、
    /// AwakeとSetSelectedの両方から呼ぶ。
    /// </summary>
    private void EnsureInitialized()
    {
        if (_isInitialized)
            return;

        _isInitialized = true;

        // 初期状態は非選択。暗い側を表示しておく。
        SetNotSelectVisible(true);

        if (_layers.Count == 0)
        {
            Debug.LogError(
                "[CS_TitleSelectButtonView] Layersが登録されていません。",
                this
            );
        }

        // 動かすImageの初期状態(位置と透明度)を保持する。
        foreach (LayerSetting layer in _layers)
        {
            if (layer == null || layer.image == null)
                continue;

            var state = new LayerState(layer.image, layer.delay, true);

            _layerStates.Add(state);

            // 初期状態は非選択。明るい側は透明にしておく。
            ApplyLayer(state);
        }

        // 暗い側のImageも、同じ動きをするように登録する。透明度は変えない。
        foreach (LayerSetting layer in _notSelectLayers)
        {
            if (layer == null || layer.image == null)
                continue;

            _layerStates.Add(
                new LayerState(layer.image, layer.delay, false)
            );
        }

        // グリッチを外すときに戻す、元のマテリアルを保持する。
        foreach (Image image in _glitchImages)
        {
            _originalMaterials.Add(
                image != null ? image.material : null
            );
        }
    }

    private void Update()
    {
        if (!_isAnimating)
            return;

        // タイトルはTime.timeScaleが0でも動かすため、unscaledを使う。
        float deltaTime = Time.unscaledDeltaTime;
        float targetValue = _isSelected ? 1f : 0f;
        bool allFinished = true;

        foreach (LayerState layer in _layerStates)
        {
            // 遅れて追従するImageは、開始まで待つ。
            if (layer.wait > 0f)
            {
                layer.wait -= deltaTime;
                allFinished = false;

                if (layer.wait > 0f)
                    continue;
            }

            layer.elapsed += deltaTime;

            float t = Mathf.Clamp01(layer.elapsed / _duration);

            // 動き始めに勢いがあるイージングで、現在値から目標値へ向かう。
            layer.value = Mathf.Lerp(
                layer.from,
                targetValue,
                EaseOut(t)
            );

            ApplyLayer(layer);

            if (t < 1f)
                allFinished = false;
        }

        if (!allFinished)
            return;

        _isAnimating = false;

        if (_isSelected)
        {
            // 明るい側が完全に不透明になったので、暗い側を隠す。
            SetNotSelectVisible(false);
            return;
        }

        // 非選択へ戻りきったら、グリッチを外す。
        SetGlitch(false);
    }

    // =========================================================
    // 公開API
    // =========================================================

    /// <summary>
    /// 選択状態を切り替える。
    /// </summary>
    /// <param name="selected">trueで選択、falseで非選択。</param>
    /// <param name="immediate">trueの場合、動きをつけずに即座に切り替える。</param>
    public void SetSelected(
        bool selected,
        bool immediate = false)
    {
        EnsureInitialized();

        if (!immediate && _isSelected == selected)
            return;

        _isSelected = selected;

        // 動きの間は、暗い側を表示したままにする。
        // 明るい側が透明から出てくる間に、何も見えない時間をつくらないため。
        SetNotSelectVisible(true);

        // グリッチは、選択された瞬間からかける。
        if (selected)
            SetGlitch(true);

        float targetValue = selected ? 1f : 0f;

        foreach (LayerState layer in _layerStates)
        {
            // 動きの途中で切り替わっても、今の値から滑らかにつなぐ。
            layer.from = layer.value;
            layer.elapsed = 0f;
            // 遅れて動き出すのは、選択するときだけ。外すときは全Imageが同時に戻る。
            layer.wait = (immediate || !selected) ? 0f : layer.delay;

            if (!immediate)
                continue;

            layer.value = targetValue;
            ApplyLayer(layer);
        }

        if (immediate)
        {
            _isAnimating = false;

            // 動きがないので、すぐに暗い側の表示を決める。
            if (selected)
                SetNotSelectVisible(false);
            else
                SetGlitch(false);

            return;
        }

        _isAnimating = true;
    }

    // =========================================================
    // 見た目
    // =========================================================

    /// <summary>
    /// 値(0=非選択、1=選択)に合わせて、位置と透明度を反映する。
    /// 暗い側のImageは、位置だけを反映し、透明度は変えない。
    /// </summary>
    private void ApplyLayer(LayerState layer)
    {
        layer.rect.anchoredPosition =
            layer.basePosition + _selectedOffset * layer.value;

        if (!layer.changesAlpha)
            return;

        Color color = layer.image.color;
        color.a = layer.baseAlpha * layer.value;
        layer.image.color = color;
    }

    /// <summary>
    /// 暗い文字と下敷き(NotSelect)の表示/非表示を切り替える。
    /// 透明度は変えない。
    /// </summary>
    private void SetNotSelectVisible(bool visible)
    {
        if (_notSelectRoot == null)
            return;

        if (_notSelectRoot.activeSelf != visible)
            _notSelectRoot.SetActive(visible);
    }

    /// <summary>
    /// グリッチのマテリアルを適用する、または元のマテリアルへ戻す。
    /// </summary>
    private void SetGlitch(bool enabled)
    {
        if (_glitchMaterial == null)
            return;

        for (int i = 0; i < _glitchImages.Count; i++)
        {
            Image image = _glitchImages[i];

            if (image == null)
                continue;

            image.material =
                enabled
                    ? _glitchMaterial
                    : _originalMaterials[i];
        }
    }

    // =========================================================
    // イージング
    // =========================================================

    /// <summary>
    /// 動き始めが速く、終わりに向かってゆっくりになるイージング。
    /// </summary>
    private float EaseOut(float t)
    {
        return 1f - Mathf.Pow(1f - t, _easePower);
    }

    // =========================================================
    // 設定・状態
    // =========================================================

    /// <summary>
    /// Inspectorで登録する、動かすImage1つ分の設定。
    /// </summary>
    [Serializable]
    public sealed class LayerSetting
    {
        [Tooltip("動かすImage")]
        public Image image;

        [Tooltip("選択するときに、動き始めるまでの遅れ(秒)。選択を外すときは遅れない。" +
                 "例: BackBlackImageは1、BackRedImageは2。" +
                 "NotSelect側は、対応するSelect側のImageと同じ値にする")]
        [Min(0f)]
        public float delay;
    }

    /// <summary>
    /// 実行中に、Image1つ分の状態を保持する。
    /// </summary>
    private sealed class LayerState
    {
        public Image image { get; }
        public RectTransform rect { get; }
        public Vector2 basePosition { get; }
        public float baseAlpha { get; }
        public float delay { get; }

        /// <summary>trueなら透明度も動かす(明るい側)。falseなら位置だけ(暗い側)。</summary>
        public bool changesAlpha { get; }

        /// <summary>現在の値。0=非選択、1=選択。</summary>
        public float value { get; set; }

        /// <summary>動き始めたときの値。</summary>
        public float from { get; set; }

        public float elapsed { get; set; }
        public float wait { get; set; }

        public LayerState(
            Image image,
            float delay,
            bool changesAlpha)
        {
            this.image = image;
            this.delay = delay;
            this.changesAlpha = changesAlpha;

            rect = image.rectTransform;
            basePosition = rect.anchoredPosition;
            baseAlpha = image.color.a;
        }
    }
}