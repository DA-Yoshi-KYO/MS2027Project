using UnityEngine;
using UnityEngine.Rendering;

/*
 * ハイドポイントに張り付いて隠れている間、画面の端を少し暗くするクラス
 * CS_PlayerHideの状態を見て、CS_PlayerScreenEffectへ効果のオン・オフを伝えるだけ
 * (ゲームロジック側はこのクラスの存在を知らない。外してもハイドは動く)
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・かける条件は、見つからない状態(CS_PlayerHide.isHidden。サーバーが決めて同期する)の間
 *   飛んでいる間(まだ見つかる)はかけない
 * ・効果はVolume Profile(_hideEffect。既定はVO_HideScreenEffect)にまとめる
 *   画面の端を暗くする: Vignette(HDRPの標準)
 *   出し入れの速さ: CSV_ScreenEffectTimingのFade In Time / Fade Out Time
 * ・_matchBgmがオンなら、強さをBGMのこもり具合(CS_PlayerHide.hiddenAmount)に合わせる(CS_PlayerScreenEffect.SetHeldScale)
 *   隠れている間はBGMと同じカーブで少しずつ濃くなり、やめるとBGMと同じ速さで戻る(SAポイントを次々に移る間も、BGMと一緒になめらかにつながる)
 *   こもり具合が0より大きい間はかけ続け、0になったら外す(この時はもう強さ0なので、Fade Out Timeは見た目に効かない)
 *   こもる時間・カーブ・戻る速さは、CS_PlayerHideのBGMの設定(Muffle Bgm Time / Muffle Bgm Curve / Unmuffle Bgm Speed)で変える
 * ・自分の画面のプレイヤーかどうかの判定はCS_PlayerScreenEffect側で行う
 */
// ========================================

[RequireComponent(typeof(CS_PlayerHide))]
[RequireComponent(typeof(CS_PlayerScreenEffect))]
public class CS_PlayerHideScreenEffect : MonoBehaviour
{
    [Header("かける効果")]
    [SerializeField] private VolumeProfile _hideEffect;   // 隠れている間にかける効果(画面の端を暗くする)
    [SerializeField] private bool _matchBgm = true;        // 強さをBGMのこもり具合に合わせるか(オフなら、隠れている間だけProfileの出し入れの時間でかける)

    private CS_PlayerHide _hide;
    private CS_PlayerScreenEffect _screenEffect;

    private void Awake()
    {
        _hide = GetComponent<CS_PlayerHide>();
        _screenEffect = GetComponent<CS_PlayerScreenEffect>();
    }

    private void LateUpdate()
    {
        if (!_matchBgm)
        {
            _screenEffect.SetHeld(_hideEffect, _hide.isHidden);
            _screenEffect.SetHeldScale(_hideEffect, 1f);
            return;
        }

        float amount = _hide.hiddenAmount;
        _screenEffect.SetHeld(_hideEffect, amount > 0f);
        _screenEffect.SetHeldScale(_hideEffect, amount);   // SetHeldで効果が用意されてから倍率を入れる
    }

    private void OnDisable()
    {
        if (_screenEffect == null) return;
        _screenEffect.SetHeld(_hideEffect, false);
    }
}
