/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-04 | 初回作成
 * ================================================ */

using R3;
using UnityEngine;

/// <summary>
/// ローディング画面の状態を管理するModel
/// ・「読み込みの進み具合(目標)」を受け取り、ゲージ(表示する進み具合)をそこへ向けて少しずつ動かす
///     目標がいきなり 0 → 1 に飛んでも、ゲージは決まった速さで動く(ゲージが瞬間移動しないように)
/// ・Presenter / View のことは知らない
/// ・MonoBehaviourではないので、使用者(CS_LoadingController)が new して生成し、Dispose する
/// </summary>
public class CS_UILoadingModel : CS_BaseModel
{
    // =========================================================
    // 状態
    // =========================================================

    // ゲージが1秒に進む最大の量(1 なら、0 から満タンまで最低でも1秒かかる)
    private readonly float _fillSpeed;

    // 読み込みの進み具合(目標。0〜1)。ゲージは、この値へ向かって動く
    private float _targetProgress;

    // 表示する進み具合(0〜1)。値が変わった時に Presenter へ自動で知らせる
    private readonly ReactiveProperty<float> _progress = new ReactiveProperty<float>(0f);

    /// <summary>表示する進み具合(0〜1)。外には読み取り専用で公開</summary>
    public ReadOnlyReactiveProperty<float> progress => _progress;

    /// <summary>今の進み具合(0〜1)。購読せずに、その場の値を読みたい時に使う(診断ログ用)</summary>
    public float currentProgress => _progress.Value;

    /// <summary>ゲージが満タンになったか</summary>
    public bool isFull => _progress.Value >= 1f;

    // =========================================================
    // 生成
    // =========================================================

    /// <param name="fillSpeed">ゲージが1秒に進む最大の量。1 なら、0 から満タンまで最低でも1秒。0 以下にならない</param>
    public CS_UILoadingModel(float fillSpeed)
    {
        // 0 で止まらないように、下限を決めておく
        _fillSpeed = Mathf.Max(0.01f, fillSpeed);
    }

    // =========================================================
    // 操作
    // =========================================================

    /// <summary>読み込みの進み具合(目標)をセットする。0〜1 の範囲に収める</summary>
    public void SetTarget(float targetProgress)
    {
        _targetProgress = Mathf.Clamp01(targetProgress);
    }

    /// <summary>
    /// ゲージを、目標へ向けて動かす。毎フレーム呼ぶ。
    /// 1回に動く量は 速さ × 経過時間 まで。目標を行き過ぎない
    /// </summary>
    public void Advance(float deltaSeconds)
    {
        _progress.Value =
            Mathf.MoveTowards(
                _progress.Value,
                _targetProgress,
                _fillSpeed * Mathf.Max(0f, deltaSeconds)
            );
    }

    // =========================================================
    // 破棄
    // =========================================================

    public override void Dispose()
    {
        _progress.Dispose();
    }
}
