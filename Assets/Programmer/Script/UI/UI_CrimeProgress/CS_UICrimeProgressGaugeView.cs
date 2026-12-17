/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-11-17 | 初回作成
 * ================================================ */

using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// エリア1か所分の犯罪完遂ゲージを表示するView。
///
/// シーン構成:
/// AreaGauge
/// ├─ GaugeBack
/// ├─ Gauge
/// ├─ Gauge50%Back    (1本目の暗い画像)
/// ├─ Gauge50%        (1本目の色付きの画像)
/// ├─ Gauge100%Back   (2本目の暗い画像)
/// ├─ Gauge100%       (2本目の色付きの画像)
/// ├─ Icon
/// └─ Value
///
/// ・現在地では既存の素材サイズ(倍率1)で表示する
/// ・現在地以外では70%のサイズ(倍率0.7)で表示する
/// ・現在地の場合だけValueを表示する
/// ・エリア移動時に拡縮する(イージングは切り替えられる)
/// ・拡縮時は左端を固定し、右方向へ拡大、縮小する
/// ・色付きの三角のゲージは、下から上へ溜まる
/// ・右端の小さなバーは、決めた割合に達すると、色付きの画像が表示されて染まる
/// </summary>
public sealed class CS_UICrimeProgressGaugeView :
    MonoBehaviour
{
    // =========================================================
    // Inspector
    // =========================================================

    [Header("担当するエリア")]
    [SerializeField]
    private CSE_CrimeAreaType _areaType;

    [Header("拡縮するAreaGauge本体")]
    [Tooltip(
        "AreaGauge_0など、" +
        "このスクリプトが付いているRectTransformを設定する"
    )]
    [SerializeField]
    private RectTransform _animationRoot;

    [Header("ゲージ背景")]
    [SerializeField]
    private Image _gaugeBackImage;

    [Header("犯罪完遂ゲージ")]
    [SerializeField]
    private Image _gaugeImage;

    [Header("エリアアイコン")]
    [SerializeField]
    private Image _iconImage;

    [Header("完遂率の数字")]
    [SerializeField]
    private TextMeshProUGUI _valueText;

    [Header("エリアの色")]

    [Tooltip(
        "このエリアの色。三角のゲージと、染まったバーに使う"
    )]
    [SerializeField]
    private Color _areaColor = Color.white;

    [Tooltip(
        "ON: 三角のゲージ(Gauge)の色を、エリアの色にする。" +
        "素材にすでに色が付いていて、そのまま使うときはOFF"
    )]
    [SerializeField]
    private bool _tintGaugeWithAreaColor = true;

    [Header("染まるバー(右端の小さなバー。左から順に入れる)")]

    [Tooltip(
        "完遂率が、各バーのThresholdに達すると、色付きの画像が表示される。" +
        "達していない間は、暗い画像(Back)だけが見える"
    )]
    [SerializeField]
    private StepBar[] _stepBars;

    [Tooltip(
        "ON: 色付きの画像を、エリアの色にする(白い素材のとき)。" +
        "素材にすでに色が付いているときはOFF"
    )]
    [SerializeField]
    private bool _tintStepsWithAreaColor = false;

    [Header("拡縮設定")]

    [Tooltip(
        "現在地ではないゲージの倍率。" +
        "既存の素材サイズを1として、0.7で70%になる"
    )]
    [Range(0.01f, 1f)]
    [SerializeField]
    private float _inactiveScale = 0.7f;

    [Tooltip(
        "現在地のゲージの倍率。" +
        "1で、既存の素材サイズのまま"
    )]
    [Min(0.01f)]
    [SerializeField]
    private float _activeScale = 1f;

    [Tooltip("エリア移動時の拡縮時間")]
    [Min(0.01f)]
    [SerializeField]
    private float _scaleDuration = 0.25f;

    [Tooltip(
        "ON: 拡縮の始まりと終わりを滑らかにする。" +
        "OFF: 一定の速さで拡縮する"
    )]
    [SerializeField]
    private bool _useScaleEasing = true;

    // =========================================================
    // 染まるバー
    // =========================================================

    /// <summary>
    /// 右端の小さなバー1本分の設定。
    /// </summary>
    [System.Serializable]
    private sealed class StepBar
    {
        [Tooltip("暗い画像(Gauge50%Backなど)。いつも表示される")]
        [SerializeField]
        private Image _backImage;

        [Tooltip("色付きの画像(Gauge50%など)。割合に達すると表示される")]
        [SerializeField]
        private Image _fillImage;

        [Tooltip("このバーが染まる完遂率(0〜100)。例: 1本目=50、2本目=100")]
        [Range(0f, 100f)]
        [SerializeField]
        private float _threshold = 50f;

        public Image backImage => _backImage;

        public Image fillImage => _fillImage;

        public float threshold => _threshold;
    }

    // =========================================================
    // 内部フィールド
    // =========================================================

    private Coroutine _scaleCoroutine;

    private Vector3 _initialScale =
        Vector3.one;

    private float _currentProgress;

    private bool _isCurrentArea;

    // =========================================================
    // 公開プロパティ
    // =========================================================

    public CSE_CrimeAreaType areaType =>
        _areaType;

    // =========================================================
    // 初期化
    // =========================================================

    private void Awake()
    {
        if (_animationRoot == null)
        {
            _animationRoot =
                transform as RectTransform;
        }

        if (_animationRoot != null)
        {
            SetLeftCenterTransform(
                _animationRoot
            );

            _initialScale =
                _animationRoot.localScale;
        }

        DisableRaycastTargets();

        _currentProgress = 0f;
        _isCurrentArea = false;

        if (_gaugeImage != null)
        {
            // 三角のゲージを、下から上へ溜まる形にする(マスクをかけたように見える)。
            _gaugeImage.type =
                Image.Type.Filled;

            _gaugeImage.fillMethod =
                Image.FillMethod.Vertical;

            _gaugeImage.fillOrigin =
                (int)Image.OriginVertical.Bottom;

            _gaugeImage.fillAmount = 0f;

            if (_tintGaugeWithAreaColor)
            {
                _gaugeImage.color =
                    GetAreaColor();
            }
        }

        UpdateStepBars();

        if (_valueText != null)
        {
            _valueText.text = "0%";
            _valueText.gameObject.SetActive(false);
        }

        ApplyScaleImmediately(
            _inactiveScale
        );
    }


    /// <summary>
    /// UIがマウスやタッチ入力を遮らないようにする。
    /// </summary>
    private void DisableRaycastTargets()
    {
        if (_gaugeBackImage != null)
        {
            _gaugeBackImage.raycastTarget = false;
        }

        if (_gaugeImage != null)
        {
            _gaugeImage.raycastTarget = false;
        }

        if (_iconImage != null)
        {
            _iconImage.raycastTarget = false;
        }

        if (_valueText != null)
        {
            _valueText.raycastTarget = false;
        }

        if (_stepBars != null)
        {
            for (int i = 0;
                 i < _stepBars.Length;
                 i++)
            {
                if (_stepBars[i] == null)
                {
                    continue;
                }

                if (_stepBars[i].backImage != null)
                {
                    _stepBars[i].backImage.raycastTarget = false;
                }

                if (_stepBars[i].fillImage != null)
                {
                    _stepBars[i].fillImage.raycastTarget = false;
                }
            }
        }
    }

    // =========================================================
    // 色
    // =========================================================

    /// <summary>
    /// エリアの色を返す。透明(Alpha 0)になっていたら、不透明に直す。
    /// </summary>
    private Color GetAreaColor()
    {
        Color color =
            _areaColor;

        if (color.a <= 0f)
        {
            color.a = 1f;
        }

        return color;
    }

    /// <summary>
    /// 完遂率に応じて、右端の小さなバーの、色付きの画像を表示/非表示にする。
    /// </summary>
    private void UpdateStepBars()
    {
        if (_stepBars == null)
        {
            return;
        }

        Color areaColor =
            GetAreaColor();

        for (int i = 0;
             i < _stepBars.Length;
             i++)
        {
            StepBar stepBar =
                _stepBars[i];

            if (stepBar == null ||
                stepBar.fillImage == null)
            {
                continue;
            }

            bool reached =
                _currentProgress >=
                stepBar.threshold - 0.0001f;

            stepBar.fillImage.enabled =
                reached;

            if (_tintStepsWithAreaColor)
            {
                stepBar.fillImage.color =
                    areaColor;
            }
        }
    }

    // =========================================================
    // 完遂率
    // =========================================================

    /// <summary>
    /// 犯罪完遂率を更新する。
    ///
    /// 現在地ではなくValueが非表示の場合も、
    /// テキストの内容は最新値に更新する。
    /// </summary>
    public void SetProgress(float progress)
    {
        _currentProgress =
            Mathf.Clamp(
                progress,
                0f,
                100f
            );

        if (_gaugeImage != null)
        {
            _gaugeImage.fillAmount =
                _currentProgress /
                100f;
        }

        if (_valueText != null)
        {
            int displayValue =
                Mathf.RoundToInt(
                    _currentProgress
                );

            _valueText.text =
                $"{displayValue}%";
        }

        UpdateStepBars();
    }

    // =========================================================
    // 現在地
    // =========================================================

    /// <summary>
    /// このゲージが現在地かどうかを反映する。
    /// </summary>
    public void SetCurrentArea(
        bool isCurrentArea,
        bool useAnimation)
    {
        bool stateChanged =
            _isCurrentArea !=
            isCurrentArea;

        _isCurrentArea =
            isCurrentArea;

        // Valueは現在いるエリアだけ表示する。
        if (_valueText != null)
        {
            _valueText.gameObject.SetActive(
                _isCurrentArea
            );
        }

        float targetScale =
            _isCurrentArea
                ? _activeScale
                : _inactiveScale;

        // 初回反映などではアニメーションせず、
        // 正しい大きさを即座に適用する。
        if (!useAnimation)
        {
            StopScaleAnimation();

            ApplyScaleImmediately(
                targetScale
            );

            return;
        }

        // 現在地の状態が変わっていなければ、
        // 同じアニメーションを再実行しない。
        if (!stateChanged)
        {
            return;
        }

        PlayScaleAnimation(
            targetScale
        );
    }

    // =========================================================
    // 拡縮アニメーション
    // =========================================================

    /// <summary>
    /// 現在の大きさから指定倍率まで拡縮する。
    /// Pivotが左中央なので左端は動かない。
    /// </summary>
    private void PlayScaleAnimation(
        float targetScaleMultiplier)
    {
        StopScaleAnimation();

        _scaleCoroutine =
            StartCoroutine(
                ScaleAnimationCoroutine(
                    targetScaleMultiplier
                )
            );
    }

    private IEnumerator ScaleAnimationCoroutine(
        float targetScaleMultiplier)
    {
        if (_animationRoot == null)
        {
            _scaleCoroutine = null;
            yield break;
        }

        Vector3 startScale =
            _animationRoot.localScale;

        Vector3 targetScale =
            GetScale(
                targetScaleMultiplier
            );

        float elapsed = 0f;

        while (elapsed < _scaleDuration)
        {
            elapsed +=
                Time.unscaledDeltaTime;

            float rate =
                Mathf.Clamp01(
                    elapsed /
                    _scaleDuration
                );

            // イージングONのときは、開始と終了を滑らかにする。
            float smoothRate =
                _useScaleEasing
                    ? rate * rate * (3f - 2f * rate)
                    : rate;

            _animationRoot.localScale =
                Vector3.LerpUnclamped(
                    startScale,
                    targetScale,
                    smoothRate
                );

            yield return null;
        }

        _animationRoot.localScale =
            targetScale;

        _scaleCoroutine = null;
    }

    /// <summary>
    /// アニメーションせずに倍率を反映する。
    /// </summary>
    private void ApplyScaleImmediately(
        float scaleMultiplier)
    {
        if (_animationRoot == null)
        {
            return;
        }

        _animationRoot.localScale =
            GetScale(
                scaleMultiplier
            );
    }

    /// <summary>
    /// Inspector上の基準Scaleに倍率を掛けた値を返す。
    /// </summary>
    private Vector3 GetScale(
        float scaleMultiplier)
    {
        return new Vector3(
            _initialScale.x *
            scaleMultiplier,

            _initialScale.y *
            scaleMultiplier,

            _initialScale.z
        );
    }

    /// <summary>
    /// 再生中の拡縮アニメーションを停止する。
    /// </summary>
    private void StopScaleAnimation()
    {
        if (_scaleCoroutine == null)
        {
            return;
        }

        StopCoroutine(
            _scaleCoroutine
        );

        _scaleCoroutine = null;
    }

    // =========================================================
    // Pivot
    // =========================================================

    /// <summary>
    /// RectTransformの見た目上の位置を維持したまま、
    /// Pivotを変更する。
    ///
    /// 左中央のPivotにすることで、
    /// 左端を固定して右方向へ拡大、縮小できる。
    /// </summary>
    /// <summary>
    /// 親の左中央を基準に配置し、
    /// 拡縮時も左端を固定する。
    ///
    /// anchoredPositionは維持するため、
    /// Inspectorで設定したPos X、Pos Yはそのまま使われる。
    /// </summary>
    private static void SetLeftCenterTransform(
        RectTransform rectTransform)
    {
        if (rectTransform == null)
        {
            return;
        }

        Vector2 currentPosition =
            rectTransform.anchoredPosition;

        rectTransform.anchorMin =
            new Vector2(0f, 0.5f);

        rectTransform.anchorMax =
            new Vector2(0f, 0.5f);

        rectTransform.pivot =
            new Vector2(0f, 0.5f);

        rectTransform.anchoredPosition =
            currentPosition;
    }
    // =========================================================
    // Unityイベント
    // =========================================================

    private void OnDisable()
    {
        StopScaleAnimation();
    }

    private void OnDestroy()
    {
        StopScaleAnimation();
    }

    // =========================================================
    // Inspector値の補正
    // =========================================================

    private void OnValidate()
    {
        _inactiveScale =
            Mathf.Clamp(
                _inactiveScale,
                0.01f,
                1f
            );

        _activeScale =
            Mathf.Max(
                0.01f,
                _activeScale
            );

        _scaleDuration =
            Mathf.Max(
                0.01f,
                _scaleDuration
            );
    }
}