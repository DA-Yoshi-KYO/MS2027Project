/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-09-30 | 初回作成
 * ================================================ */

using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// マルチ用：1プレイヤー分の結果表示 View
/// ・PlayerResultPrefab にアタッチする
/// ・順位(画像)・キャラのアイコン・称号(画像・複数)・各回数を表示する
/// ・点数は画面に出さない(順位の決定にだけ使う)
/// ・各回数の TMP に CS_UICountUpText を付けると、カウントアップで登場する
/// ・カード(Card)に CS_UISlideIn を付けると、順位の発表で、カードが登場する(CS_UIResultView が動かす)
/// ・カード(Card)に CS_UIWinnerPop を付けると、1位のカードが、少し拡大する
/// ・称号の枠に CS_UIRankStamp を付けると、スタンプを押したように登場する(CS_UISlideIn を付ければ、スライド)
/// </summary>
public class CS_UIPlayerResultItemView : MonoBehaviour
{
    // =========================================================
    // Inspector
    // =========================================================

    [Header("カード(任意。順位の発表の登場に使う)")]
    [Tooltip("カード全体の登場。Card に付けた CS_UISlideIn。Direction を変えると、登場の向きを切り替えられる(下から / 上から / 左から)")]
    [SerializeField] private CS_UISlideIn _cardSlide;

    [Tooltip("1位のカードの拡大。Card に付けた CS_UIWinnerPop(任意)")]
    [SerializeField] private CS_UIWinnerPop _winnerPop;

    [Header("画像")]
    [SerializeField] private Image _rankImage;        // 順位(1〜4位)
    [SerializeField] private Image _characterImage;   // 使ったキャラのアイコン

    [Tooltip("称号の枠。称号は最大4つ(ダークヒーロー + 3つ)。先頭の枠から順に入る。使わない枠は隠れる。各枠に CS_UIRankStamp を付けると、スタンプを押したように登場する")]
    [SerializeField] private Image[] _titleImages;    // 称号(複数)

    [Header("文字(任意)")]
    [SerializeField] private TextMeshProUGUI _playerNumberText;

    [Header("各回数")]
    [SerializeField] private TextMeshProUGUI _foundByPoliceText;   // 警察に見つかった数
    [SerializeField] private TextMeshProUGUI _surpriseAttackText;  // 奇襲の成功回数
    [SerializeField] private TextMeshProUGUI _saUseText;           // SAの使用回数

    // =========================================================
    // 内部フィールド
    // =========================================================

    // 順位(1位=1)。同点は同じ数字になる。登場の順番と、1位の判定に使う
    private int _rank = int.MaxValue;

    // =========================================================
    // 公開
    // =========================================================

    /// <summary>順位(1位=1)。同点は同じ数字。UpdateView が呼ばれる前は、いちばん大きい値(最下位扱い)</summary>
    public int rank => _rank;

    /// <summary>カード全体の登場の部品。付いていなければ null</summary>
    public CS_UISlideIn cardSlide => _cardSlide;

    /// <summary>1位のカードの拡大の部品。付いていなければ null</summary>
    public CS_UIWinnerPop winnerPop => _winnerPop;

    // =========================================================
    // 描画（CS_UIResultView から呼ばれる）
    // =========================================================

    /// <summary>
    /// 1プレイヤー分の結果を表示する
    /// rank はリストの順番（Model でソート済み。同点は同順位）から渡される
    /// titleSettings は称号の条件の回数(null なら初期値で判定する)
    /// </summary>
    public void UpdateView(
        CS_ResultData data,
        int rank,
        CSO_ResultSpriteTable spriteTable,
        CSO_ResultTitleSettings titleSettings)
    {
        if (data == null) return;

        // 順位を覚える(登場の順番と、1位の判定に使う)
        _rank = rank;

        var s = data.score;

        // 順位(画像)
        CS_ResultImageUtility.SetSprite(
            _rankImage,
            spriteTable != null
                ? spriteTable.GetPlacementSprite(rank)
                : null
        );

        // キャラのアイコン
        CS_ResultImageUtility.SetSprite(
            _characterImage,
            spriteTable != null
                ? spriteTable.GetCharacterSprite(data.characterType)
                : null
        );

        // 称号(複数。条件を満たしたものを全部)。マテリアルと、スタンプの待機(CS_UIRankStamp)も、この中で設定される
        CS_ResultImageUtility.SetTitleSprites(
            _titleImages,
            data.GetResultTitles(titleSettings),
            spriteTable
        );

        // プレイヤー番号
        if (_playerNumberText != null)
            _playerNumberText.text = $"Player{data.playerNumber}";

        // 各回数。カウントアップの準備(部品が付いていなければ、すぐ表示する)
        CS_ResultNumberUtility.SetCount(_foundByPoliceText, s.foundByPoliceCount, "");
        CS_ResultNumberUtility.SetCount(_surpriseAttackText, s.surpriseAttackCount, "");
        CS_ResultNumberUtility.SetCount(_saUseText, s.saUseCount, "");
    }

    // =========================================================
    // 称号の登場
    // =========================================================

    /// <summary>
    /// 使われている称号の枠のうち、登場の部品(CS_UIRankStamp か CS_UISlideIn)が付いているものを、上の枠から順に集めて返す。
    /// 使わない枠は、非表示になっている(SetTitleSprites)ので、含めない。
    /// </summary>
    public List<CS_UITitleEntrance> CollectTitleEntrances()
    {
        var list = new List<CS_UITitleEntrance>();

        if (_titleImages == null)
        {
            return list;
        }

        foreach (Image slot in _titleImages)
        {
            if (slot == null ||
                !slot.gameObject.activeInHierarchy)
            {
                continue;
            }

            CS_UITitleEntrance entrance = CS_UITitleEntrance.Find(slot);

            if (entrance.exists)
            {
                list.Add(entrance);
            }
        }

        return list;
    }

    // =========================================================
    // カウントアップ
    // =========================================================

    /// <summary>
    /// 各回数のカウントアップする数字を、段ごとの一覧に足す。
    /// 段ごとに分けて渡す。始めるのは CS_UIResultView が、全員分をまとめて、段の順番に行う。
    ///   found    : 警察に見つかった回数(1段目)
    ///   surprise : 奇襲の成功回数(2段目)
    ///   sa       : SAの使用回数(3段目)
    /// </summary>
    public void CollectCountUps(
        List<CS_UICountUpText> found,
        List<CS_UICountUpText> surprise,
        List<CS_UICountUpText> sa)
    {
        AddIfExists(found, _foundByPoliceText);
        AddIfExists(surprise, _surpriseAttackText);
        AddIfExists(sa, _saUseText);
    }

    private static void AddIfExists(
        List<CS_UICountUpText> list,
        TMP_Text text)
    {
        CS_UICountUpText countUp = CS_ResultNumberUtility.GetCountUp(text);

        if (countUp != null)
        {
            list.Add(countUp);
        }
    }
}
