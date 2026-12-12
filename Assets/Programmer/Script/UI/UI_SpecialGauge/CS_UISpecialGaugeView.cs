/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-09-26 | 初回作成
 * ================================================ */

using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 必殺技ゲージのUI表示。
///
/// ・画面中央下の、斜めの横長ゲージ。赤い中身が下から上へ溜まる
/// ・キャラクターごとに、ゲージの画像、縦線の赤い画像、演出の色を切り替える
/// ・「抑圧 解放」の右に、溜まった割合(60% など)を表示する
/// ・左右の縦線は、25% / 50% / 100% など設定した割合で、暗い画像から赤い画像へ入れ替わる(動きなし)
/// ・ブロックがゲージへ集まる演出と、ゲージ上辺の波の演出を、子の部品が担当する
/// ・通常時はキーガイドを出さない。満タンになると「LT 押せ! RT」を表示し、「押せ!」だけが拡縮する
/// </summary>
public class CS_UISpecialGaugeView :
    CS_BaseView<CS_UISpecialGaugePresenter>
{
    // =========================================================
    // キャラクターごとの表示設定
    // =========================================================

    [System.Serializable]
    private sealed class CharacterGaugeSet
    {
        [SerializeField]
        private CSE_CharacterType _characterType;

        [Tooltip("ゲージの赤い中身の画像。空なら、シーン上の画像のままにする")]
        [SerializeField]
        private Sprite _gaugeSprite;

        [Tooltip("ゲージの赤い中身にかける色。画像で色を変える場合は白のままにする")]
        [SerializeField]
        private Color _gaugeTint = Color.white;

        [Tooltip("縦線の赤い画像。Linesの順番(25% / 50% / 100%)に合わせて設定する。空なら、シーン上の画像のままにする")]
        [SerializeField]
        private Sprite[] _redLineSprites;

        [Tooltip("ブロックと波の演出の色。何種類でも設定でき、ブロックや棒ごとにランダムに選ばれる。" +
                 "空なら、演出側の初期の色のままにする")]
        [SerializeField]
        private Color[] _effectColors;

        public CSE_CharacterType characterType =>
            _characterType;

        public Sprite gaugeSprite =>
            _gaugeSprite;

        public Color gaugeTint =>
            _gaugeTint;

        public Sprite[] redLineSprites =>
            _redLineSprites;

        public Color[] effectColors =>
            _effectColors;
    }

    // =========================================================
    // 縦線の設定
    // =========================================================

    /// <summary>
    /// 左右の縦線1組分。
    /// 溜まった割合が threshold 以上になると、暗い画像から赤い画像へ入れ替わる。
    /// </summary>
    [System.Serializable]
    private sealed class LineSet
    {
        [Tooltip("赤い画像へ入れ替わる割合(0〜1)。25%なら0.25、満タンなら1")]
        [Range(0f, 1f)]
        [SerializeField]
        private float _threshold = 0.25f;

        [Tooltip("暗い縦線の画像(SpecialGauge_Empty_1など)")]
        [SerializeField]
        private Image _darkImage;

        [Tooltip("赤い縦線の画像(SpecialGauge_Full_25など)")]
        [SerializeField]
        private Image _redImage;

        // 実行中の状態(保存しない)
        [System.NonSerialized]
        private bool _isReached;

        [System.NonSerialized]
        private bool _hasApplied;

        /// <summary>
        /// 溜まった割合に合わせて、暗い画像と赤い画像を入れ替える。
        /// 状態が変わった時だけ切り替える。
        /// </summary>
        public void Apply(float ratio)
        {
            bool reached =
                ratio >= _threshold - 0.0001f;

            if (_hasApplied &&
                reached == _isReached)
            {
                return;
            }

            _hasApplied = true;
            _isReached = reached;

            if (_darkImage != null)
            {
                _darkImage.gameObject.SetActive(
                    !reached
                );
            }

            if (_redImage != null)
            {
                _redImage.gameObject.SetActive(
                    reached
                );
            }
        }

        /// <summary>
        /// 赤い縦線の画像を差し替える。spriteが空なら何もしない。
        /// </summary>
        public void SetRedSprite(Sprite sprite)
        {
            if (sprite == null ||
                _redImage == null)
            {
                return;
            }

            _redImage.sprite = sprite;
        }
    }

    // =========================================================
    // Inspector
    // =========================================================

    [Header("ゲージ画像(赤い中身)")]
    [Tooltip("縦に溜まっていくImage。実行時に、下から上へ塗りつぶす形式へ切り替える")]
    [SerializeField]
    private Image _gauge;

    [Header("ゲージの形(台形)")]

    [Tooltip("ゲージの下端で、左右の斜めの辺が、Fillの枠から内側へ入っている量(ピクセル)。" +
             "枠いっぱいに広がっているなら0。ブロックと波が、この範囲の内側だけに出る")]
    [Min(0f)]
    [SerializeField]
    private float _bottomInset = 0f;

    [Tooltip("ゲージの上端での、同じ量(ピクセル)。上が狭い台形なら、下より大きくする")]
    [Min(0f)]
    [SerializeField]
    private float _topInset = 0f;

    [Header("割合の数字")]

    [Tooltip("溜まった割合を表示するテキスト。フォントを設定したTextMeshProUGUI")]
    [SerializeField]
    private TextMeshProUGUI _percentText;

    [Tooltip("表示の書式。{0}に割合(0〜100)が入る")]
    [SerializeField]
    private string _percentFormat = "{0}%";

    [Header("縦線(25% / 50% / 100% の順に設定)")]
    [SerializeField]
    private LineSet[] _lines;

    [Header("演出")]

    [Tooltip("ブロックがゲージへ集まる演出。未設定なら表示しない")]
    [SerializeField]
    private CS_UISpecialGaugeBlockEffect _blockEffect;

    [Tooltip("ゲージ上辺の波の演出。未設定なら表示しない")]
    [SerializeField]
    private CS_UISpecialGaugeWaveEffect _waveEffect;

    [Header("キャラクターごとの表示設定")]
    [SerializeField]
    private CharacterGaugeSet[] _characterGaugeSets;

    [Header("キーガイド(LT 押せ! RT)")]

    [Tooltip("満タン時に表示するキーガイド全体。通常時は非表示にする")]
    [SerializeField]
    private RectTransform _keyGuideRoot;

    [Tooltip("拡縮させる「押せ!」のRectTransform。未設定ならキーガイド全体を拡縮する")]
    [SerializeField]
    private RectTransform _keyGuidePushRoot;

    [Tooltip("「押せ!」の最小倍率")]
    [Min(0.01f)]
    [SerializeField]
    private float _keyGuideMinScale = 0.9f;

    [Tooltip("「押せ!」の最大倍率")]
    [Min(0.01f)]
    [SerializeField]
    private float _keyGuideMaxScale = 1.1f;

    [Tooltip("最小から最大へ変化する時間")]
    [Min(0.01f)]
    [SerializeField]
    private float _keyGuideScaleDuration = 0.5f;

    // =========================================================
    // 内部フィールド
    // =========================================================

    private Coroutine
        _keyGuideAnimationCoroutine;

    private bool _isGaugeFull;

    // 拡縮させるRectTransformの、元の大きさ
    private Vector3 _keyGuideInitialScale =
        Vector3.one;

    // 直前に表示した割合(同じ値なら文字を更新しない)
    private int _lastPercent = -1;

    // =========================================================
    // CS_BaseView
    // =========================================================

    public override void SetPresenter(
        CS_UISpecialGaugePresenter presenter)
    {
        base.SetPresenter(presenter);
    }

    // =========================================================
    // 初期化
    // =========================================================

    private void Awake()
    {
        if (_gauge != null)
        {
            // 赤い中身を、下から上へ溜まる形にする。
            _gauge.type =
                Image.Type.Filled;

            _gauge.fillMethod =
                Image.FillMethod.Vertical;

            _gauge.fillOrigin =
                (int)Image.OriginVertical.Bottom;

            _gauge.fillAmount = 0f;
        }

        // 波は、赤い中身(Fill)の上面に合わせて動かす。
        if (_waveEffect != null &&
            _gauge != null)
        {
            _waveEffect.SetGaugeRect(
                _gauge.rectTransform
            );
        }

        // ブロックと波が、台形の斜めの辺からはみ出ないようにする。
        if (_blockEffect != null)
        {
            _blockEffect.SetShapeInsets(
                _bottomInset,
                _topInset
            );
        }

        if (_waveEffect != null)
        {
            _waveEffect.SetShapeInsets(
                _bottomInset,
                _topInset
            );
        }

        RectTransform pulseTarget =
            GetPulseTarget();

        if (pulseTarget != null)
        {
            _keyGuideInitialScale =
                pulseTarget.localScale;
        }

        if (_keyGuideRoot != null)
        {
            _keyGuideRoot.gameObject.SetActive(
                false
            );
        }

        _isGaugeFull = false;

        ApplyRatio(
            0f,
            false
        );
    }

    // =========================================================
    // キャラクター切り替え
    // =========================================================

    /// <summary>
    /// キャラクターに対応するゲージの画像と、演出の色を設定する。
    /// </summary>
    public void SetCharacter(
        CSE_CharacterType characterType)
    {
        CharacterGaugeSet gaugeSet =
            FindCharacterGaugeSet(
                characterType
            );

        if (gaugeSet == null)
        {
            Debug.LogWarning(
                $"{nameof(CS_UISpecialGaugeView)}: " +
                $"必殺技ゲージの設定がありません: " +
                $"{characterType}",
                this
            );

            return;
        }

        if (_gauge != null)
        {
            if (gaugeSet.gaugeSprite != null)
            {
                _gauge.sprite =
                    gaugeSet.gaugeSprite;
            }

            _gauge.color =
                gaugeSet.gaugeTint;
        }

        // 縦線の赤い画像を、キャラクター用へ差し替える。
        Sprite[] redLineSprites =
            gaugeSet.redLineSprites;

        if (_lines != null &&
            redLineSprites != null)
        {
            for (int i = 0;
                 i < _lines.Length &&
                 i < redLineSprites.Length;
                 i++)
            {
                if (_lines[i] == null)
                {
                    continue;
                }

                _lines[i].SetRedSprite(
                    redLineSprites[i]
                );
            }
        }

        Color[] effectColors =
            CreateVisibleColors(
                gaugeSet.effectColors
            );

        if (effectColors != null &&
            effectColors.Length > 0)
        {
            if (_blockEffect != null)
            {
                _blockEffect.SetColors(
                    effectColors
                );
            }

            // 波も、ブロックと同じ色の中から、棒ごとにランダムに選ぶ。
            if (_waveEffect != null)
            {
                _waveEffect.SetColors(
                    effectColors
                );
            }
        }
    }

    /// <summary>
    /// 演出の色のうち、透明度が0の色を、不透明に直した配列を作る。
    /// Inspectorで色を足すと、完全に透明な色になるため、
    /// 設定し忘れても、演出が見えなくならないようにする。
    /// </summary>
    private static Color[] CreateVisibleColors(
        Color[] colors)
    {
        if (colors == null ||
            colors.Length == 0)
        {
            return null;
        }

        var visibleColors =
            new Color[colors.Length];

        for (int i = 0;
             i < colors.Length;
             i++)
        {
            Color color =
                colors[i];

            if (color.a <= 0f)
            {
                color.a = 1f;
            }

            visibleColors[i] = color;
        }

        return visibleColors;
    }

    /// <summary>
    /// キャラクターに対応する設定を探す。
    /// </summary>
    private CharacterGaugeSet FindCharacterGaugeSet(
        CSE_CharacterType characterType)
    {
        if (_characterGaugeSets == null)
        {
            return null;
        }

        for (int i = 0;
             i < _characterGaugeSets.Length;
             i++)
        {
            CharacterGaugeSet gaugeSet =
                _characterGaugeSets[i];

            if (gaugeSet == null)
            {
                continue;
            }

            if (gaugeSet.characterType ==
                characterType)
            {
                return gaugeSet;
            }
        }

        return null;
    }

    // =========================================================
    // ゲージ描画
    // =========================================================

    public void UpdateGauge(
        float current,
        float max)
    {
        float ratio =
            max > 0f
                ? Mathf.Clamp01(
                    current / max
                )
                : 0f;

        bool isFull =
            max > 0f &&
            current >= max;

        ApplyRatio(
            ratio,
            isFull
        );

        SetGaugeFull(isFull);
    }

    /// <summary>
    /// Modelとの接続が外れたときにゲージをリセットする。
    /// </summary>
    public void ResetGauge()
    {
        ApplyRatio(
            0f,
            false
        );

        SetGaugeFull(false);
    }

    /// <summary>
    /// 溜まった割合を、ゲージ、数字、縦線、演出へ反映する。
    /// </summary>
    private void ApplyRatio(
        float ratio,
        bool isFull)
    {
        if (_gauge != null)
        {
            _gauge.fillAmount =
                ratio;
        }

        UpdatePercent(
            ratio,
            isFull
        );

        if (_lines != null)
        {
            for (int i = 0;
                 i < _lines.Length;
                 i++)
            {
                if (_lines[i] == null)
                {
                    continue;
                }

                _lines[i].Apply(ratio);
            }
        }

        if (_blockEffect != null)
        {
            _blockEffect.SetFillRatio(
                ratio
            );
        }

        if (_waveEffect != null)
        {
            _waveEffect.SetFillRatio(
                ratio
            );
        }
    }

    /// <summary>
    /// 割合の数字を更新する。
    /// 満タンのときだけ100にし、それ以外は小数を切り捨てる。
    /// </summary>
    private void UpdatePercent(
        float ratio,
        bool isFull)
    {
        if (_percentText == null)
        {
            return;
        }

        int percent =
            isFull
                ? 100
                : Mathf.Min(
                    99,
                    Mathf.FloorToInt(
                        ratio * 100f
                    )
                );

        if (percent == _lastPercent)
        {
            return;
        }

        _lastPercent = percent;

        _percentText.SetText(
            _percentFormat,
            percent
        );
    }

    // =========================================================
    // 満タン状態
    // =========================================================

    private void SetGaugeFull(bool isFull)
    {
        if (_isGaugeFull == isFull)
        {
            return;
        }

        _isGaugeFull = isFull;

        if (_isGaugeFull)
        {
            ShowKeyGuide();
        }
        else
        {
            HideKeyGuide();
        }
    }

    // =========================================================
    // キーガイド表示
    // =========================================================

    /// <summary>
    /// 拡縮させるRectTransformを取得する。
    /// 「押せ!」が未設定なら、キーガイド全体を使う。
    /// </summary>
    private RectTransform GetPulseTarget()
    {
        return
            _keyGuidePushRoot != null
                ? _keyGuidePushRoot
                : _keyGuideRoot;
    }

    private void ShowKeyGuide()
    {
        if (_keyGuideRoot == null)
        {
            return;
        }

        StopKeyGuideAnimation();

        _keyGuideRoot.gameObject.SetActive(
            true
        );

        RectTransform pulseTarget =
            GetPulseTarget();

        if (pulseTarget != null)
        {
            pulseTarget.localScale =
                GetKeyGuideScale(
                    _keyGuideMinScale
                );
        }

        _keyGuideAnimationCoroutine =
            StartCoroutine(
                PlayKeyGuideAnimation()
            );
    }

    private void HideKeyGuide()
    {
        StopKeyGuideAnimation();

        RectTransform pulseTarget =
            GetPulseTarget();

        if (pulseTarget != null)
        {
            pulseTarget.localScale =
                _keyGuideInitialScale;
        }

        if (_keyGuideRoot != null)
        {
            _keyGuideRoot.gameObject.SetActive(
                false
            );
        }
    }

    // =========================================================
    // キーガイドアニメーション
    // =========================================================

    private IEnumerator PlayKeyGuideAnimation()
    {
        while (_isGaugeFull)
        {
            yield return ScaleKeyGuide(
                fromScale:
                    _keyGuideMinScale,
                toScale:
                    _keyGuideMaxScale
            );

            if (!_isGaugeFull)
            {
                break;
            }

            yield return ScaleKeyGuide(
                fromScale:
                    _keyGuideMaxScale,
                toScale:
                    _keyGuideMinScale
            );
        }

        _keyGuideAnimationCoroutine = null;
    }

    private IEnumerator ScaleKeyGuide(
        float fromScale,
        float toScale)
    {
        RectTransform pulseTarget =
            GetPulseTarget();

        if (pulseTarget == null)
        {
            yield break;
        }

        float elapsed = 0f;

        Vector3 from =
            GetKeyGuideScale(
                fromScale
            );

        Vector3 to =
            GetKeyGuideScale(
                toScale
            );

        while (elapsed <
               _keyGuideScaleDuration)
        {
            if (pulseTarget == null ||
                !_isGaugeFull)
            {
                yield break;
            }

            elapsed +=
                Time.unscaledDeltaTime;

            float rate =
                Mathf.Clamp01(
                    elapsed /
                    _keyGuideScaleDuration
                );

            float easedRate =
                rate *
                rate *
                (3f - 2f * rate);

            pulseTarget.localScale =
                Vector3.LerpUnclamped(
                    from,
                    to,
                    easedRate
                );

            yield return null;
        }

        if (pulseTarget != null &&
            _isGaugeFull)
        {
            pulseTarget.localScale = to;
        }
    }

    private Vector3 GetKeyGuideScale(
        float scaleMultiplier)
    {
        return new Vector3(
            _keyGuideInitialScale.x *
            scaleMultiplier,

            _keyGuideInitialScale.y *
            scaleMultiplier,

            _keyGuideInitialScale.z
        );
    }

    private void StopKeyGuideAnimation()
    {
        if (_keyGuideAnimationCoroutine ==
            null)
        {
            return;
        }

        StopCoroutine(
            _keyGuideAnimationCoroutine
        );

        _keyGuideAnimationCoroutine = null;
    }

    // =========================================================
    // Unityイベント
    // =========================================================

    private void OnDisable()
    {
        StopKeyGuideAnimation();

        RectTransform pulseTarget =
            GetPulseTarget();

        if (pulseTarget != null)
        {
            pulseTarget.localScale =
                _keyGuideInitialScale;
        }

        if (_keyGuideRoot != null)
        {
            _keyGuideRoot.gameObject.SetActive(
                false
            );
        }
    }

    private void OnEnable()
    {
        if (_isGaugeFull)
        {
            ShowKeyGuide();
        }
    }

    private void OnDestroy()
    {
        StopKeyGuideAnimation();
    }

    private void OnValidate()
    {
        _keyGuideMinScale =
            Mathf.Max(
                0.01f,
                _keyGuideMinScale
            );

        _keyGuideMaxScale =
            Mathf.Max(
                _keyGuideMinScale,
                _keyGuideMaxScale
            );

        _keyGuideScaleDuration =
            Mathf.Max(
                0.01f,
                _keyGuideScaleDuration
            );
    }
}