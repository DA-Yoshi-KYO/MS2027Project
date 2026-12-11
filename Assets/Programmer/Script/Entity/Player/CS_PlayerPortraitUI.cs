/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-11 | 初回作成
 * ================================================ */

using Unity.Netcode;
using UnityEngine;

/// <summary>
/// プレイヤーの顔アイコン(RenderTexture)を、UIへつなぎ込む
/// ・ローカルプレイヤーのときだけ、子の CS_PortraitCamera を有効にする
/// ・他のプレイヤー(NPCを含む)では何もしない(カメラの描画負荷を増やさないため)
/// ・プレイヤーが消える時に、カメラを止めて映像を破棄する
/// </summary>
[RequireComponent(typeof(CS_Player))]
public class CS_PlayerPortraitUI : NetworkBehaviour
{
    // =========================================================
    // 内部フィールド
    // =========================================================

    private CS_Player _player;
    private CS_PortraitCamera _portraitCamera;

    // =========================================================
    // 初期化
    // =========================================================

    private void Awake()
    {
        _player = GetComponent<CS_Player>();

        // プレイヤーPrefabの子にある顔アイコン用カメラを探す
        _portraitCamera = GetComponentInChildren<CS_PortraitCamera>(true);
    }

    // オフライン(NetworkManagerが動いていない)のテストシーン用
    private void Start()
    {
        if (IsSpawned) return;
        if (CS_PlayerNetwork.isOnline) return;

        ActivatePortrait(_player.isLocalPlayer);
    }

    public override void OnNetworkSpawn()
    {
        ActivatePortrait(_player.isLocalPlayer);   // NPCはホストでIsOwnerになるため、isLocalPlayerで判定する
    }

    public override void OnNetworkDespawn()
    {
        DeactivatePortrait();
    }

    public override void OnDestroy()
    {
        DeactivatePortrait();
        base.OnDestroy();
    }

    // =========================================================
    // 顔アイコン
    // =========================================================

    // ローカルプレイヤーのときだけ、顔アイコン用のカメラを有効にする
    private void ActivatePortrait(bool isLocalPlayer)
    {
        if (!isLocalPlayer) return;

        if (_portraitCamera == null)
        {
            Debug.LogWarning(
                $"[{nameof(CS_PlayerPortraitUI)}] " +
                "プレイヤーの子にCS_PortraitCameraがありません。",
                this
            );
            return;
        }

        _portraitCamera.ActivateAsLocal();
    }

    private void DeactivatePortrait()
    {
        if (_portraitCamera == null) return;

        _portraitCamera.Deactivate();
    }
}