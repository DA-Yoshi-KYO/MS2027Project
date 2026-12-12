/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-12 | 初回作成
 * ================================================ */

using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 称号の登場の動きを、1つの形で扱うための、小さな橋渡し
/// ・称号の枠(Image)に付いている部品を調べて、動かす
///     CS_UIRankStamp : その場で、大きい状態から小さくなりながら、フェードインする(スタンプを押すような動き)
///     CS_UISlideIn   : 画面の外から、スライドして入る
/// ・両方付いている時は、CS_UIRankStamp(スタンプ)を優先する
/// ・どちらも付いていない時は、何もしない(すでに表示されている)
/// ・CS_UIRankStamp / CS_UISlideIn は、変更しない(そのまま使う)
/// ・ソロ(CS_UIResultView)と、マルチ(CS_UIPlayerResultItemView)の両方から使う
/// </summary>
public readonly struct CS_UITitleEntrance
{
    private readonly CS_UIRankStamp _stamp;
    private readonly CS_UISlideIn _slide;

    /// <summary>この枠に、動かせる部品が付いているか</summary>
    public bool exists => _stamp != null || _slide != null;

    /// <summary>登場にかかる時間(秒)。部品が無ければ 0</summary>
    public float duration =>
        _stamp != null
            ? _stamp.totalSeconds
            : _slide != null
                ? _slide.duration
                : 0f;

    private CS_UITitleEntrance(
        CS_UIRankStamp stamp,
        CS_UISlideIn slide)
    {
        _stamp = stamp;
        _slide = slide;
    }

    /// <summary>
    /// 称号の枠(Image)から、登場の部品を探す。スタンプ → スライドの順に探す。
    /// 見つからなければ、exists が false のものを返す。
    /// </summary>
    public static CS_UITitleEntrance Find(Image slot)
    {
        if (slot == null)
        {
            return default;
        }

        CS_UIRankStamp stamp = slot.GetComponent<CS_UIRankStamp>();

        if (stamp != null)
        {
            return new CS_UITitleEntrance(stamp, null);
        }

        CS_UISlideIn slide = slot.GetComponent<CS_UISlideIn>();

        if (slide != null)
        {
            return new CS_UITitleEntrance(null, slide);
        }

        return default;
    }

    /// <summary>
    /// 登場を始める。extraDelay は、動き出すまでの待ち時間(秒)。
    /// 部品が無ければ、何もしない。
    /// </summary>
    public void Play(float extraDelay)
    {
        if (_stamp != null)
        {
            _stamp.Play(extraDelay);
        }
        else if (_slide != null)
        {
            _slide.Play(extraDelay);
        }
    }

    /// <summary>
    /// 登場の前に、見えない状態で待たせる(称号の画像が変わった時に呼ぶ)。
    /// スタンプは、透明・大きい状態で待つ。スライドは、自分で待つので、何もしない。
    /// </summary>
    public void PrepareHidden()
    {
        if (_stamp != null)
        {
            _stamp.PrepareHidden();
        }
    }
}
