/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-10-28 | 初回作成
 * ================================================ */

using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// STEALTH BONUS(LIMITBREAK)の表示を担当するView。
///
/// ・右向きの矢印(シェブロン)5本で、ボーナスの量を表示する
/// ・ボーナスが付いたら表示し、0%に戻ったら(フェードが終わってから)非表示にする
/// ・値が上がったら、増えた分の矢印が、左から順に、すぐに赤く変わる(動きなし)
/// ・値が下がったら、右の矢印から順に、1本ずつフェードアウトする
///   (1本0.5秒。5本ぜんぶなら2.5秒かけて、真っ黒の初期状態になる)
///
/// 矢印の本数と、1本あたりのパーセントは、Inspectorで変えられる
/// (初期値は、5本で、1本=20%)。
///
/// シーン構成の例:
/// LimitBreak(このViewとPresenterを付ける。常に有効にしておく)
/// └─ Display(_displayRoot。表示・非表示を切り替える)
///    ├─ Frame...(枠、STEALTH BONUSの文字、目のアイコンなど)
///    ├─ Chevron_0_Back ... Chevron_4_Back(暗い矢印。いつも見える)
///    └─ Chevron_0_Fill ... Chevron_4_Fill(赤い矢印。Segment Fillsに左から順に入れる)
/// </summary>
public sealed class CS_UILimitBreakView :
    CS_BaseView<CS_UILimitBreakPresenter>
{
    // =========================================================
    // Inspector
    // =========================================================

    [Header("表示・非表示を切り替えるルート")]
    [Tooltip(
        "このViewを付けたオブジェクトの子にする。" +
        "このViewを付けたオブジェクト自身は、常に有効にしておく"
    )]
    [SerializeField]
    private GameObject _displayRoot;

    [Header("矢印(左から順)")]

    [Tooltip(
        "赤い矢印の画像を、左から順に入れる。" +
        "暗い矢印(Back)は、その後ろに、いつも表示しておく"
    )]
    [SerializeField]
    private Image[] _segmentFills;

    [Tooltip("矢印1本ぶんのパーセント。20なら、20%ごとに1本赤くなる")]
    [Min(1)]
    [SerializeField]
    private int _percentPerSegment = 20;

    [Header("フェードアウト")]

    [Tooltip(
        "矢印1本が消えるまでの秒数。" +
        "右の矢印から順に、1本ずつ消える(5本なら、5倍の時間がかかる)"
    )]
    [Min(0f)]
    [SerializeField]
    private float _fadeDurationPerSegment = 0.5f;

    [Tooltip(
        "ON: 0%になって、フェードアウトが終わったら、全体を非表示にする。" +
        "OFF: 0%でも、暗い状態で表示したままにする"
    )]
    [SerializeField]
    private bool _hideWhenEmpty = true;

    [Header("数値の表示(任意。新しいデザインでは数字なし)")]

    [Tooltip("使わなければ、空のままにする。入れると、値が変わったらすぐ反映する")]
    [SerializeField]
    private TextMeshProUGUI _outerWhiteValueText;

    [SerializeField]
    private TextMeshProUGUI _blackOutlineValueText;

    [SerializeField]
    private TextMeshProUGUI _innerRedValueText;

    // =========================================================
    // 内部フィールド
    // =========================================================

    // 矢印ごとの、今の不透明度(0〜1)
    private float[] _alphas;

    // 矢印ごとの、フェードを始める時刻(Time.unscaledTime)。-1なら、フェード予定なし
    private float[] _fadeStartTimes;

    // 今、赤く表示すると決まっている本数
    private int _targetCount;

    private int _displayedPercent;

    private bool _hasFading;

    private const float NoFade = -1f;

    // =========================================================
    // 公開プロパティ
    // =========================================================

    public int displayedPercent =>
        _displayedPercent;

    // =========================================================
    // 初期化
    // =========================================================

    private void Awake()
    {
        int count =
            _segmentFills != null
                ? _segmentFills.Length
                : 0;

        _alphas = new float[count];
        _fadeStartTimes = new float[count];

        for (int i = 0;
             i < count;
             i++)
        {
            _fadeStartTimes[i] = NoFade;

            if (_segmentFills[i] != null)
            {
                _segmentFills[i].raycastTarget = false;
            }
        }

        DisableRaycastTarget(
            _outerWhiteValueText
        );

        DisableRaycastTarget(
            _blackOutlineValueText
        );

        DisableRaycastTarget(
            _innerRedValueText
        );

        SetImmediate(0);
    }

    public override void SetPresenter(
        CS_UILimitBreakPresenter presenter)
    {
        base.SetPresenter(presenter);
    }

    // =========================================================
    // 表示更新
    // =========================================================

    /// <summary>
    /// 値の変化を表示へ反映する。
    /// 上がったときは、増えた矢印がすぐ赤くなる。
    /// 下がったときは、右の矢印から順に、1本ずつフェードアウトする。
    /// (Presenterから、変化のたびに呼ばれる)
    /// </summary>
    public void AnimateTo(int targetPercent)
    {
        targetPercent =
            Mathf.Max(
                0,
                targetPercent
            );

        int newCount =
            PercentToCount(targetPercent);

        int oldCount =
            _targetCount;

        _displayedPercent =
            targetPercent;

        _targetCount =
            newCount;

        ApplyValueText(
            _displayedPercent
        );

        if (newCount > oldCount)
        {
            // 増えた分は、すぐ赤くする(動きなし)。
            // フェード中の矢印が含まれていたら、フェードを取り消して、赤に戻す。
            RaiseTo(newCount);
        }
        else if (newCount < oldCount)
        {
            ScheduleFadeOut(newCount);
        }

        UpdateVisibility();
    }

    /// <summary>
    /// アニメーションせず、値を即時反映する。
    /// </summary>
    public void SetImmediate(int percent)
    {
        percent =
            Mathf.Max(
                0,
                percent
            );

        _displayedPercent =
            percent;

        _targetCount =
            PercentToCount(percent);

        _hasFading = false;

        for (int i = 0;
             i < _alphas.Length;
             i++)
        {
            _fadeStartTimes[i] = NoFade;

            _alphas[i] =
                i < _targetCount
                    ? 1f
                    : 0f;

            ApplyAlpha(i);
        }

        ApplyValueText(percent);

        UpdateVisibility();
    }

    // =========================================================
    // 矢印の状態
    // =========================================================

    /// <summary>パーセントを、赤くする本数にする(端数は切り捨て)。</summary>
    private int PercentToCount(int percent)
    {
        int perSegment =
            Mathf.Max(
                1,
                _percentPerSegment
            );

        return Mathf.Clamp(
            percent / perSegment,
            0,
            _alphas.Length
        );
    }

    /// <summary>左から count 本を、すぐ赤くする。フェードの予定は取り消す。</summary>
    private void RaiseTo(int count)
    {
        for (int i = 0;
             i < count &&
             i < _alphas.Length;
             i++)
        {
            _fadeStartTimes[i] = NoFade;
            _alphas[i] = 1f;

            ApplyAlpha(i);
        }
    }

    /// <summary>
    /// 右の矢印から順に、1本ずつフェードアウトする予定を決める。
    /// すでにフェードの予定がある矢印は、そのまま続ける。
    /// 新しく消す矢印は、その後ろに、順番に並べる。
    /// </summary>
    private void ScheduleFadeOut(int keepCount)
    {
        float now =
            Time.unscaledTime;

        // 次の矢印がフェードを始められる時刻
        float cursor = now;

        for (int i = _alphas.Length - 1;
             i >= keepCount;
             i--)
        {
            // もう見えていない矢印は、対象外
            if (_alphas[i] <= 0f)
            {
                continue;
            }

            if (_fadeStartTimes[i] != NoFade)
            {
                // すでに予定のある矢印。その終わりの後ろに、次を並べる
                cursor =
                    Mathf.Max(
                        cursor,
                        _fadeStartTimes[i] +
                        _fadeDurationPerSegment
                    );

                continue;
            }

            _fadeStartTimes[i] = cursor;

            cursor +=
                _fadeDurationPerSegment;
        }

        _hasFading = true;
    }

    private void Update()
    {
        if (!_hasFading)
        {
            return;
        }

        float now =
            Time.unscaledTime;

        bool stillFading = false;

        for (int i = 0;
             i < _alphas.Length;
             i++)
        {
            if (_fadeStartTimes[i] == NoFade)
            {
                continue;
            }

            float elapsed =
                now -
                _fadeStartTimes[i];

            // まだ、順番が来ていない
            if (elapsed < 0f)
            {
                stillFading = true;
                continue;
            }

            float rate =
                _fadeDurationPerSegment > 0f
                    ? Mathf.Clamp01(
                        elapsed /
                        _fadeDurationPerSegment
                    )
                    : 1f;

            _alphas[i] =
                1f - rate;

            ApplyAlpha(i);

            if (rate >= 1f)
            {
                _alphas[i] = 0f;
                _fadeStartTimes[i] = NoFade;

                ApplyAlpha(i);
            }
            else
            {
                stillFading = true;
            }
        }

        _hasFading = stillFading;

        UpdateVisibility();
    }

    /// <summary>矢印の画像の不透明度を、今の値にする(色は変えない)。</summary>
    private void ApplyAlpha(int index)
    {
        Image image =
            _segmentFills[index];

        if (image == null)
        {
            return;
        }

        Color color =
            image.color;

        color.a =
            _alphas[index];

        image.color = color;
    }

    // =========================================================
    // 表示・非表示
    // =========================================================

    /// <summary>
    /// 赤い矢印が1本でもある間と、フェード中は表示する。
    /// 0%でフェードも終わったら、非表示にする。
    /// </summary>
    private void UpdateVisibility()
    {
        bool visible =
            !_hideWhenEmpty ||
            _targetCount > 0 ||
            _hasFading;

        SetVisible(visible);
    }

    private void SetVisible(bool isVisible)
    {
        if (_displayRoot == null)
        {
            return;
        }

        if (_displayRoot.activeSelf !=
            isVisible)
        {
            _displayRoot.SetActive(
                isVisible
            );
        }
    }

    // =========================================================
    // Text更新(任意)
    // =========================================================

    private void ApplyValueText(int percent)
    {
        string valueText =
            $"{percent}%";

        SetText(
            _outerWhiteValueText,
            valueText
        );

        SetText(
            _blackOutlineValueText,
            valueText
        );

        SetText(
            _innerRedValueText,
            valueText
        );
    }

    private static void SetText(
        TextMeshProUGUI text,
        string value)
    {
        if (text == null)
        {
            return;
        }

        text.text = value;
    }

    private static void DisableRaycastTarget(
        TextMeshProUGUI text)
    {
        if (text == null)
        {
            return;
        }

        text.raycastTarget = false;
    }

    // =========================================================
    // Inspector値の補正
    // =========================================================

    private void OnValidate()
    {
        _percentPerSegment =
            Mathf.Max(
                1,
                _percentPerSegment
            );

        _fadeDurationPerSegment =
            Mathf.Max(
                0f,
                _fadeDurationPerSegment
            );
    }
}