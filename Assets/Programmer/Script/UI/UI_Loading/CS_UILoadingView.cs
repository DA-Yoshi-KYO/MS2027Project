/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-04 | 初回作成
 * ================================================ */

using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ローディング画面の描画を担当するView
/// ・ゲージ(Image の fillAmount)を進める
/// ・時間の文字を「進んだ時間 / 全体の時間」の形にする(例: 0:03 / 0:09)
///     「進んだ時間」 = 進み具合(0〜1) × _displayTotalSeconds。ゲージと一緒に増えていく
///     「全体の時間」 = _displayTotalSeconds(見せるための数字。実際の読み込み時間ではない)
///     ゲージが満タンになった時だけ、両方が同じ数字になる(0:09 / 0:09)
/// ・「いつ進めるか」は判断しない(Presenter の仕事)
/// ・Presenter と同じ GameObject にアタッチする
/// </summary>
public sealed class CS_UILoadingView :
    CS_BaseView<CS_UILoadingPresenter>
{
    // =========================================================
    // Inspector
    // =========================================================

    [Header("ゲージ(進んだ部分の画像)")]
    [Tooltip("Image Type を Filled、Fill Method を Horizontal にする。Source Image が必要(単色なら白い四角のスプライト)")]
    [SerializeField]
    private Image _gaugeFill;

    [Header("時間の文字(例: 0:03 / 0:09)")]
    [SerializeField]
    private TMP_Text _timeText;

    [Header("表示する全体の時間")]
    [Tooltip("「/ 0:09」の部分に出す秒数。見せるだけの数字で、実際の読み込み時間とは関係ない。" +
             "ゲージが満タンになった時に、「進んだ時間」がこの数字になる")]
    [Min(1f)]
    [SerializeField]
    private float _displayTotalSeconds = 9f;

    // =========================================================
    // 初期化
    // =========================================================

    private void Awake()
    {
        if (_gaugeFill == null)
        {
            Debug.LogError(
                $"{nameof(CS_UILoadingView)}: " +
                "Gauge Fill が未設定です。ゲージは進みません。",
                this
            );
        }
        else
        {
            _gaugeFill.raycastTarget = false;
            _gaugeFill.fillAmount = 0f;

            // Source Image が空だと、Filled にしても fillAmount が効かず、ゲージが全部見えたままになる
            if (_gaugeFill.sprite == null)
            {
                Debug.LogWarning(
                    $"{nameof(CS_UILoadingView)}: " +
                    "ゲージの Image に Source Image(スプライト)がありません。fillAmount が効きません。",
                    this
                );
            }

            // Filled でないと、fillAmount を変えても何も起きない。気づけるように警告を出す
            if (_gaugeFill.type != Image.Type.Filled)
            {
                Debug.LogWarning(
                    $"{nameof(CS_UILoadingView)}: " +
                    "ゲージの Image Type が Filled ではありません。ゲージが進みません。",
                    this
                );
            }
        }

        if (_timeText == null)
        {
            Debug.LogError(
                $"{nameof(CS_UILoadingView)}: " +
                "Time Text が未設定です。時間の文字は更新されません。",
                this
            );
        }
        else
        {
            _timeText.raycastTarget = false;
        }

        // 最初の文字を、ここで決める。Controller の Start まで、シーンに置いた仮の文字(例: ??)が見えないように
        SetProgress(0f);
    }

    // =========================================================
    // CS_BaseView
    // =========================================================

    public override void SetPresenter(
        CS_UILoadingPresenter presenter)
    {
        base.SetPresenter(presenter);
    }

    // =========================================================
    // 描画
    // =========================================================

    /// <summary>
    /// ゲージと時間の文字を更新する。
    /// progress : 進み具合(0〜1)
    /// </summary>
    public void SetProgress(float progress)
    {
        float rate = Mathf.Clamp01(progress);

        if (_gaugeFill != null)
        {
            _gaugeFill.fillAmount = rate;
        }

        if (_timeText != null)
        {
            _timeText.text =
                $"{FormatTime(rate * _displayTotalSeconds)} / {FormatTime(_displayTotalSeconds)}";
        }
    }

    /// <summary>
    /// 秒を「分:秒」の形にする。秒は2桁。小数は切り捨てる。
    /// 例: 3秒 → "0:03"、9秒 → "0:09"、65秒 → "1:05"
    /// (増えていく数字なので、切り捨てる。9秒に届くまでは 0:09 と出ない)
    /// </summary>
    private static string FormatTime(float seconds)
    {
        // 計算で出る小さな誤差(0.0001秒未満)で、1秒ぶん足りなく見えないようにする
        int wholeSeconds =
            Mathf.Max(
                0,
                Mathf.FloorToInt(seconds + 0.0001f)
            );

        return $"{wholeSeconds / 60}:{wholeSeconds % 60:00}";
    }

    // =========================================================
    // Inspector値の補正
    // =========================================================

    private void OnValidate()
    {
        _displayTotalSeconds =
            Mathf.Max(
                1f,
                _displayTotalSeconds
            );
    }
}
