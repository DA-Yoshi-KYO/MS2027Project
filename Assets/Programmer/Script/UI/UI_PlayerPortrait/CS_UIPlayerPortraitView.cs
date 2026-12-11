/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-11 | 初回作成
 * ================================================ */

using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 顔アイコンの描画を担当するView。
///
/// ・RenderTextureの映像を RawImage に表示する
/// ・映像がない間は、RawImage を非表示にする(白い四角が出るのを防ぐ)
/// ・「どのプレイヤーの映像か」は判断しない(Presenter の仕事)
/// </summary>
public class CS_UIPlayerPortraitView :
    CS_BaseView<CS_UIPlayerPortraitPresenter>
{
    // =========================================================
    // Inspector
    // =========================================================

    [Header("顔アイコン")]

    [Tooltip("映像を表示するRawImage。大きさと位置は、このRectTransformで決める")]
    [SerializeField]
    private RawImage _portraitImage;

    // =========================================================
    // CS_BaseView
    // =========================================================

    public override void SetPresenter(
        CS_UIPlayerPortraitPresenter presenter)
    {
        base.SetPresenter(presenter);
    }

    // =========================================================
    // 描画
    // =========================================================

    /// <summary>
    /// 映像を設定する。nullなら非表示にする。
    /// </summary>
    public void SetTexture(Texture texture)
    {
        if (_portraitImage == null)
        {
            return;
        }

        _portraitImage.texture = texture;

        // アイコンは操作対象ではないため、クリック判定を邪魔しない。
        _portraitImage.raycastTarget = false;

        _portraitImage.enabled =
            texture != null;
    }
}