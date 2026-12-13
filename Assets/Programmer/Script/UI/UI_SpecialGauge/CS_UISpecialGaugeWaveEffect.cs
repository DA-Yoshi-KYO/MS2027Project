/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-11 | 初回作成
 * ================================================ */

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 必殺技ゲージの上辺が、音楽の波形のように揺れる演出。
///
/// ・細い縦棒をゲージの上辺に並べ、棒ごとに高さをランダムに変える
/// ・ゲージは下から上へ溜まるので、波は赤い部分の上面に乗って、一緒に上がっていく
/// ・何も溜まっていないときは出ない
/// ・溜まっている間は、いつも横幅のどこかに波が出ている
/// ・波が出る範囲(広さと位置)は、ときどきランダムに変わる(変わる間隔はInspectorで設定する)
/// ・棒の色は、何種類かの色からランダムに選ばれる(ブロックと同じ色を使う)
/// ・実際の音には反応せず、ノイズで動かす
/// ・棒の位置は、このオブジェクトの横幅に合わせて自動で並ぶ
/// ・CS_UISpecialGaugeView が、溜まった割合と色を渡す
/// </summary>
public class CS_UISpecialGaugeWaveEffect : MonoBehaviour
{
    // =========================================================
    // Inspector
    // =========================================================

    [Header("範囲")]

    [Tooltip("棒を並べる範囲のRectTransform。ゲージと同じ大きさの親の子にして、横幅をゲージに合わせる。" +
             "未設定ならこのオブジェクト")]
    [SerializeField]
    private RectTransform _barRoot;

    [Tooltip("赤い中身(Fill)のRectTransform。設定すると、赤い部分の上面の位置と幅に、波を自動で合わせる。" +
             "未設定でも、Viewが自動で設定する")]
    [SerializeField]
    private RectTransform _gaugeRect;

    [Tooltip("trueの場合、棒の範囲の下辺を、赤い部分の上面へ動かす(溜まるにつれて上がる)。" +
             "falseの場合は、置いた位置のまま動かさない")]
    [SerializeField]
    private bool _followFillSurface = true;

    [Tooltip("波の左右を、ゲージの端から内側へ狭める量(ピクセル)。" +
             "斜めに切れたゲージの端から、棒がはみ出すときに大きくする")]
    [Min(0f)]
    [SerializeField]
    private float _edgeInset = 0f;

    [Header("棒")]

    [Tooltip("棒の数。多いほど細かい波になる")]
    [Min(1)]
    [SerializeField]
    private int _barCount = 48;

    [Tooltip("棒と棒のすきま(ピクセル)")]
    [Min(0f)]
    [SerializeField]
    private float _gap = 1f;

    [Tooltip("棒の最大の高さ(ピクセル)")]
    [Min(0f)]
    [SerializeField]
    private float _maxHeight = 16f;

    [Tooltip("棒の画像。空なら、色だけの四角になる")]
    [SerializeField]
    private Sprite _sprite;

    [Tooltip("棒の色。何種類でも設定でき、棒ごとにランダムに選ばれる。" +
             "キャラクターごとの色は、Viewから設定される(ブロックと同じ色)")]
    [SerializeField]
    private Color[] _colors =
    {
        new Color(1f, 0.2f, 0.25f, 1f),
        new Color(0.7f, 0.05f, 0.1f, 1f),
        Color.white,
        new Color(1f, 0.55f, 0.6f, 1f),
    };

    [Header("動き")]

    [Tooltip("波が動く速さ。大きいほど、せわしなく動く")]
    [Min(0f)]
    [SerializeField]
    private float _speed = 3f;

    [Tooltip("隣の棒との高さの違い。大きいほど、ギザギザになる")]
    [Min(0f)]
    [SerializeField]
    private float _noiseScale = 0.45f;

    [Tooltip("高さの追従の速さ。大きいほど、すばやく動く")]
    [Min(0.1f)]
    [SerializeField]
    private float _followSpeed = 14f;

    [Header("出る範囲")]

    [Tooltip("trueの場合、横幅の一部だけに波が出て、その範囲がときどき変わる。falseの場合は、全体に出る")]
    [SerializeField]
    private bool _randomRange = true;

    [Tooltip("範囲が変わるまでの時間の最短(秒)")]
    [Min(0.1f)]
    [SerializeField]
    private float _changeIntervalMin = 0.8f;

    [Tooltip("範囲が変わるまでの時間の最長(秒)")]
    [Min(0.1f)]
    [SerializeField]
    private float _changeIntervalMax = 2.5f;

    [Tooltip("波が出る範囲の最小の広さ(全体を1とした割合)")]
    [Range(0.05f, 1f)]
    [SerializeField]
    private float _rangeWidthMin = 0.2f;

    [Tooltip("波が出る範囲の最大の広さ(全体を1とした割合)")]
    [Range(0.05f, 1f)]
    [SerializeField]
    private float _rangeWidthMax = 0.6f;

    [Tooltip("範囲の端の、なだらかさ。0なら端でいきなり切れ、1なら中央から端へ向かって低くなる")]
    [Range(0f, 1f)]
    [SerializeField]
    private float _edgeFalloff = 0.5f;

    // =========================================================
    // 内部フィールド
    // =========================================================

    private readonly List<RectTransform> _bars =
        new List<RectTransform>();

    private readonly List<Image> _barImages =
        new List<Image>();

    private float[] _heights;

    private float _fillRatio;

    // ゲージの四隅(ワールド座標)を受け取るための配列
    private readonly Vector3[] _corners =
        new Vector3[4];

    // 次に範囲が変わるまでの残り時間
    private float _changeTimer;

    // 台形のゲージの、下端と上端での、左右の余白(Fillの枠から内側への量)
    private float _shapeBottomInset;
    private float _shapeTopInset;

    // 今の波が出る範囲(0〜1。全体を1とした、中央の位置と、片側の広さ)
    private float _rangeCenter = 0.5f;
    private float _rangeHalfWidth = 0.5f;

    // =========================================================
    // 公開API
    // =========================================================

    /// <summary>
    /// ゲージの左右の斜めの辺の位置を設定する。
    /// 波の左右を、赤い部分の上面の高さでの余白の分だけ、内側へ狭める。
    /// </summary>
    public void SetShapeInsets(
        float bottomInset,
        float topInset)
    {
        _shapeBottomInset = Mathf.Max(0f, bottomInset);
        _shapeTopInset = Mathf.Max(0f, topInset);
    }

    /// <summary>溜まった割合(0〜1)を設定する。</summary>
    public void SetFillRatio(float ratio)
    {
        _fillRatio = Mathf.Clamp01(ratio);
    }

    /// <summary>
    /// 赤い中身(Fill)のRectTransformを設定する。
    /// 波は、この範囲の、赤い部分の上面に合わせて動く。
    /// </summary>
    public void SetGaugeRect(RectTransform gaugeRect)
    {
        _gaugeRect = gaugeRect;
    }

    /// <summary>
    /// 棒の色を、何種類かまとめて設定する。空なら何もしない。
    /// すでにある棒も、新しい色の中から選び直す。
    /// </summary>
    public void SetColors(Color[] colors)
    {
        if (colors == null ||
            colors.Length == 0)
        {
            return;
        }

        _colors = colors;

        for (int i = 0;
             i < _barImages.Count;
             i++)
        {
            _barImages[i].color =
                PickColor();
        }
    }

    /// <summary>
    /// 設定された色の中から、ランダムに1色選ぶ。空なら白にする。
    /// </summary>
    private Color PickColor()
    {
        if (_colors == null ||
            _colors.Length == 0)
        {
            return Color.white;
        }

        return _colors[
            Random.Range(
                0,
                _colors.Length
            )
        ];
    }

    // =========================================================
    // Unityイベント
    // =========================================================

    private void Awake()
    {
        if (_barRoot == null)
        {
            _barRoot =
                transform as RectTransform;
        }

        PrepareBarRoot();

        CreateBars();

        // 最初の範囲を選ぶ。
        PickRange();

        _changeTimer =
            Random.Range(
                _changeIntervalMin,
                Mathf.Max(
                    _changeIntervalMin,
                    _changeIntervalMax
                )
            );
    }

    /// <summary>
    /// 波が出る範囲を、ランダムに選ぶ。
    /// 範囲の広さと位置は、設定した範囲から決める。画面の端からはみ出さない。
    /// </summary>
    private void PickRange()
    {
        if (!_randomRange)
        {
            _rangeCenter = 0.5f;
            _rangeHalfWidth = 0.5f;
            return;
        }

        float width =
            Random.Range(
                _rangeWidthMin,
                Mathf.Max(
                    _rangeWidthMin,
                    _rangeWidthMax
                )
            );

        _rangeHalfWidth =
            width * 0.5f;

        _rangeCenter =
            Random.Range(
                _rangeHalfWidth,
                1f - _rangeHalfWidth
            );
    }

    /// <summary>
    /// 棒の位置(0〜1)が、今の範囲のどれくらい内側かを、0〜1で返す。
    /// 範囲の外は0。端のなだらかさは、_edgeFalloffで決める。
    /// </summary>
    private float GetRangeWeight(float position)
    {
        float distance =
            Mathf.Abs(
                position -
                _rangeCenter
            );

        if (distance >= _rangeHalfWidth)
        {
            return 0f;
        }

        // 中央から、この距離までは、高さを下げない。
        float flatHalfWidth =
            _rangeHalfWidth *
            (1f - _edgeFalloff);

        if (distance <= flatHalfWidth)
        {
            return 1f;
        }

        // そこから端へ向かって、なめらかに0へ下げる。
        float fadeWidth =
            _rangeHalfWidth -
            flatHalfWidth;

        float t =
            (distance - flatHalfWidth) /
            fadeWidth;

        return 1f - t * t * (3f - 2f * t);
    }

    /// <summary>
    /// 一定時間ごとに、波が出る範囲を選び直す。
    /// 波は消えず、いつもどこかに出ている。
    /// 棒の高さは少しずつ追従するので、古い範囲から新しい範囲へ、なめらかに移る。
    /// </summary>
    private void UpdateRangeChange(float deltaTime)
    {
        if (!_randomRange)
        {
            return;
        }

        _changeTimer -= deltaTime;

        if (_changeTimer > 0f)
        {
            return;
        }

        PickRange();

        _changeTimer =
            Random.Range(
                _changeIntervalMin,
                Mathf.Max(
                    _changeIntervalMin,
                    _changeIntervalMax
                )
            );
    }

    /// <summary>
    /// 棒の範囲を、赤い部分の上面へ動かせる形にする。
    /// 下辺を基準にし、高さは使わない。
    /// </summary>
    private void PrepareBarRoot()
    {
        if (!_followFillSurface ||
            _barRoot == null)
        {
            return;
        }

        _barRoot.pivot =
            new Vector2(
                _barRoot.pivot.x,
                0f
            );

        _barRoot.sizeDelta =
            new Vector2(
                _barRoot.sizeDelta.x,
                0f
            );
    }

    /// <summary>
    /// 棒の範囲の下辺を、溜まった割合の高さへ動かす。
    /// 親(ゲージと同じ大きさ)に対する、割合の位置で決める。
    /// </summary>
    private void UpdateBarRootPosition()
    {
        if (!_followFillSurface ||
            _barRoot == null)
        {
            return;
        }

        // 赤い中身(Fill)が分かるときは、その位置と幅から直接決める。
        // WaveRootをどこに置いても、赤い部分の上面に合う。
        if (_gaugeRect != null &&
            _barRoot.parent is RectTransform parent)
        {
            _gaugeRect.GetWorldCorners(
                _corners
            );

            // 0=左下、1=左上、2=右上、3=右下。
            // 溜まった割合の高さの、左端と右端を求める。
            Vector3 left =
                Vector3.Lerp(
                    _corners[0],
                    _corners[1],
                    _fillRatio
                );

            Vector3 right =
                Vector3.Lerp(
                    _corners[3],
                    _corners[2],
                    _fillRatio
                );

            // 台形の斜めの辺に合わせて、赤い部分の上面の高さでの余白の分だけ、左右を内側へ狭める。
            // 余白はFillの座標での量なので、ワールドの量へ直して使う。
            float shapeInset =
                Mathf.Lerp(
                    _shapeBottomInset,
                    _shapeTopInset,
                    _fillRatio
                );

            Vector3 insetWorld =
                _gaugeRect.TransformVector(
                    new Vector3(
                        shapeInset,
                        0f,
                        0f
                    )
                );

            left += insetWorld;
            right -= insetWorld;

            Vector3 localLeft =
                parent.InverseTransformPoint(
                    left
                );

            Vector3 localRight =
                parent.InverseTransformPoint(
                    right
                );

            float width =
                Mathf.Max(
                    0f,
                    localRight.x -
                    localLeft.x -
                    _edgeInset * 2f
                );

            _barRoot.anchorMin =
                new Vector2(0.5f, 0.5f);

            _barRoot.anchorMax =
                new Vector2(0.5f, 0.5f);

            _barRoot.pivot =
                new Vector2(0.5f, 0f);

            _barRoot.sizeDelta =
                new Vector2(width, 0f);

            _barRoot.localPosition =
                new Vector3(
                    (localLeft.x + localRight.x) * 0.5f,
                    localLeft.y,
                    _barRoot.localPosition.z
                );

            return;
        }

        Vector2 anchorMin =
            _barRoot.anchorMin;

        Vector2 anchorMax =
            _barRoot.anchorMax;

        anchorMin.y = _fillRatio;
        anchorMax.y = _fillRatio;

        _barRoot.anchorMin = anchorMin;
        _barRoot.anchorMax = anchorMax;

        Vector2 position =
            _barRoot.anchoredPosition;

        position.y = 0f;

        _barRoot.anchoredPosition = position;
    }

    private void Update()
    {
        if (_bars.Count == 0)
        {
            return;
        }

        UpdateBarRootPosition();

        float deltaTime =
            Time.unscaledDeltaTime;

        UpdateRangeChange(deltaTime);

        float time =
            Time.unscaledTime *
            _speed;

        // 高さを、目標へ少しずつ近づける。
        float follow =
            1f -
            Mathf.Exp(
                -_followSpeed *
                deltaTime
            );

        for (int i = 0;
             i < _bars.Count;
             i++)
        {
            // 何も溜まっていないときは出さない。
            bool isActive =
                _fillRatio > 0.001f;

            // 今回の範囲の外では、高さが0になる。
            float rangeWeight =
                GetRangeWeight(
                    (i + 0.5f) /
                    _bars.Count
                );

            float targetHeight =
                isActive
                    ? _maxHeight *
                      rangeWeight *
                      SampleNoise(
                          i,
                          time
                      )
                    : 0f;

            _heights[i] =
                Mathf.Lerp(
                    _heights[i],
                    targetHeight,
                    follow
                );

            ApplyBar(
                i,
                _heights[i]
            );
        }
    }

    // =========================================================
    // 棒の生成
    // =========================================================

    private void CreateBars()
    {
        if (_barRoot == null)
        {
            return;
        }

        int count =
            Mathf.Max(
                1,
                _barCount
            );

        _heights =
            new float[count];

        for (int i = 0;
             i < count;
             i++)
        {
            var barObject =
                new GameObject(
                    $"WaveBar_{i}",
                    typeof(RectTransform),
                    typeof(Image)
                );

            var rect =
                barObject.GetComponent<
                    RectTransform
                >();

            rect.SetParent(
                _barRoot,
                false
            );

            // 横は、全体の幅を棒の数で等分する。
            // 縦は、下辺(ゲージの上辺)から上へ伸ばす。
            rect.anchorMin =
                new Vector2(
                    (float)i / count,
                    0f
                );

            rect.anchorMax =
                new Vector2(
                    (float)(i + 1) / count,
                    0f
                );

            rect.pivot =
                new Vector2(0.5f, 0f);

            var image =
                barObject.GetComponent<
                    Image
                >();

            image.sprite = _sprite;
            image.color = PickColor();

            // 棒は操作対象ではないため、クリック判定を邪魔しない。
            image.raycastTarget = false;

            _bars.Add(rect);
            _barImages.Add(image);

            ApplyBar(i, 0f);
        }
    }

    // =========================================================
    // 棒の更新
    // =========================================================

    /// <summary>
    /// 棒の高さを反映する。ほぼ0のときは、非表示にする。
    /// </summary>
    private void ApplyBar(
        int index,
        float height)
    {
        RectTransform rect =
            _bars[index];

        float halfGap =
            _gap * 0.5f;

        rect.offsetMin =
            new Vector2(
                halfGap,
                0f
            );

        rect.offsetMax =
            new Vector2(
                -halfGap,
                height
            );

        bool isVisible =
            height > 0.3f;

        if (_barImages[index].enabled !=
            isVisible)
        {
            _barImages[index].enabled =
                isVisible;
        }
    }

    /// <summary>
    /// 棒ごとの高さの割合(0〜1)を、ノイズから求める。
    /// 細かい動きと、ゆるやかな動きを混ぜる。
    /// </summary>
    private float SampleNoise(
        int index,
        float time)
    {
        float slow =
            Mathf.PerlinNoise(
                index * _noiseScale,
                time
            );

        float fast =
            Mathf.PerlinNoise(
                index * _noiseScale * 2.3f +
                50f,
                time * 1.9f
            );

        return Mathf.Clamp01(
            slow * 0.6f +
            fast * 0.4f
        );
    }

    // =========================================================
    // Inspector確認
    // =========================================================

    private void OnValidate()
    {
        _barCount =
            Mathf.Max(
                1,
                _barCount
            );

        _changeIntervalMax =
            Mathf.Max(
                _changeIntervalMin,
                _changeIntervalMax
            );

        _rangeWidthMax =
            Mathf.Max(
                _rangeWidthMin,
                _rangeWidthMax
            );
    }
}