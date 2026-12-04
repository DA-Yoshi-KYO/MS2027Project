/* ================================================
 * AIガイドの頭上の「！」マークのView
 * ================================================
 * 制作者：吉田京志郎
 * ------------------------------------------------
 * 2026-12-04 | 初回作成(Issue #649)
 * ================================================ */

using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// UICanvas上に、AIガイドの頭上の「！」マークを表示するView。
///
/// ・見た目は_markRectの子の画像で決める(悪人のアイコンと同じ素材。赤い三角の上に白いマーク)
/// ・表示・位置の変更だけを行う
/// </summary>
public class CS_UIAIGuideAlertView : CS_BaseView<CS_UIAIGuideAlertPresenter>
{
    [Header("位置・表示を管理するマーク")]
    [SerializeField] private RectTransform _markRect;

    private void Awake()
    {
        if (_markRect == null) return;

        // マークでクリックを止めない
        foreach (Graphic graphic in _markRect.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
        _markRect.gameObject.SetActive(false);
    }

    /// <summary>マークの表示・非表示を変える</summary>
    public void SetVisible(bool isVisible)
    {
        if (_markRect == null || _markRect.gameObject.activeSelf == isVisible) return;

        _markRect.gameObject.SetActive(isVisible);
    }

    /// <summary>マークのCanvas上の位置を設定する</summary>
    public void SetPosition(Vector2 anchoredPosition)
    {
        if (_markRect == null) return;

        _markRect.anchoredPosition = anchoredPosition;
    }
}
