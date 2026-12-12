using UnityEngine;

/*
 * AIガイドが道案内の点線に沿って先を飛んでいる間、AIガイドの頭上に「！」マークを出すクラス
 * 「！」マークのUI(CS_UIAIGuideAlertModel)に、AIガイドの体を渡すだけ。見た目・位置の計算はUI側で行う
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・仕様はIssue #649、Confluence「ナビフクロウ(AIガイド)」の「敵をスキャンして見つけた時」
 * ・出す条件: AIガイドが点線に沿って先を飛んでいる間(CS_PlayerAIGuideBody.isLeading)
 * ・警察のアイコン(CS_PlayerAIGuidePoliceIcon)を出している間は出さない
 *   (仕様「悪人へのナビ中も頭上にアイコンを出しますが、警察の方が優先度高」)
 * ・自分のプレイヤー(isLocalPlayer)の画面にだけ出す(AIガイドの体も自分の画面にだけいるため)。通信はしない
 */
// ========================================

[RequireComponent(typeof(CS_Player))]
[RequireComponent(typeof(CS_PlayerAIGuideBody))]
public class CS_PlayerAIGuideAlertIcon : MonoBehaviour
{
    private CS_Player _player;
    private CS_PlayerAIGuideBody _body;
    private CS_PlayerAIGuidePoliceIcon _policeIcon;
    private CS_UIAIGuideAlertModel _model;

    private void Awake()
    {
        _player = GetComponent<CS_Player>();
        _body = GetComponent<CS_PlayerAIGuideBody>();
        _policeIcon = GetComponent<CS_PlayerAIGuidePoliceIcon>();
    }

    private void OnDisable()
    {
        UnbindUI();
    }

    private void LateUpdate()
    {
        if (!_player.isLocalPlayer)
        {
            UnbindUI();   // NPC・他人のプレイヤーは出さない
            return;
        }

        if (_model == null)
        {
            _model = new CS_UIAIGuideAlertModel();
            _model.Bind();
        }

        bool isPoliceShowing = _policeIcon != null && _policeIcon.isShowing;
        _model.SetTarget(_body.isLeading && !isPoliceShowing ? _body.modelTransform : null);
    }

    private void UnbindUI()
    {
        if (_model == null) return;

        _model.Dispose();
        _model = null;
    }
}
