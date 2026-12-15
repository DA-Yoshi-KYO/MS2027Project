/* ================================================
 *
 * ================================================
 * 制作者：吉田京志郎
 * ------------------------------------------------
 * 2026-12-10 | 初回作成(仮の見た目。左上に文字を2行出すだけ)
 * ================================================ */

using TMPro;
using UnityEngine;

/// <summary>
/// 監視カメラの映像に出す文字(カメラ番号・日時)を表示するView。
///
/// ・_root の表示・非表示で出し入れする(Presenterが付いているGameObjectは消さない。消すと購読が止まるため)
/// ・文字の色・位置はプレハブ側で決める(ホログラムの効果と同じ青緑)
///   上下の黒い帯(Letterbox)に隠れないよう、帯より内側に置く
/// </summary>
public class CS_UICameraHudView :
    CS_BaseView<CS_UICameraHudPresenter>
{
    // =========================================================
    // Inspector
    // =========================================================

    [Tooltip("出し入れする親(文字をまとめた物)")]
    [SerializeField] private GameObject _root;

    [Tooltip("カメラ番号の文字")]
    [SerializeField] private TextMeshProUGUI _cameraNameText;

    [Tooltip("日時の文字")]
    [SerializeField] private TextMeshProUGUI _dateText;

    // =========================================================
    // 表示
    // =========================================================

    /// <summary>
    /// 文字を出す・消す
    /// </summary>
    public void SetShown(bool isShown)
    {
        if (_root != null && _root.activeSelf != isShown) _root.SetActive(isShown);
    }

    /// <summary>
    /// カメラ番号の文字を変える
    /// </summary>
    public void SetCameraName(string cameraName)
    {
        if (_cameraNameText != null) _cameraNameText.text = cameraName;
    }

    /// <summary>
    /// 日時の文字を変える
    /// </summary>
    public void SetDateText(string dateText)
    {
        if (_dateText != null) _dateText.text = dateText;
    }
}
