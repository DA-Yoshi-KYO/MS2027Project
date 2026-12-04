/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-04 | 初回作成
 * ================================================ */

using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// ストリートライトの追跡の開始・終了を、サーバーから全員へ知らせるクラス
/// ストリートライトはNetworkObjectを持たないため、名前付きメッセージで、どのライトが誰を追っているかを送る
/// ライトは、置いた位置から作る番号で見分ける(全員が同じステージを読み込むので、同じ番号になる)
/// </summary>
public static class CS_SecurityLightSync
{
    private const string _messageName = "MS2027.SecurityLightChase";
    private const int _messageSize = sizeof(int) + sizeof(ulong) + sizeof(bool);

    private static readonly Dictionary<int, CS_SecurityLight> _lights = new Dictionary<int, CS_SecurityLight>();

    // 受け取りを登録した相手(接続し直すと作り直されるので、変わったら登録し直す)
    private static CustomMessagingManager _registered = null;

    /// <summary>
    /// ライトを置いた位置から、番号を作るメソッド
    /// </summary>
    public static int GetId(Vector3 origin)
    {
        Vector3Int centimeter = Vector3Int.RoundToInt(origin * 100.0f);
        unchecked
        {
            return (centimeter.x * 73856093) ^ (centimeter.y * 19349663) ^ (centimeter.z * 83492791);
        }
    }

    public static void Register(int id, CS_SecurityLight light)
    {
        _lights[id] = light;
    }

    public static void Unregister(int id, CS_SecurityLight light)
    {
        if (_lights.TryGetValue(id, out CS_SecurityLight current) && current == light) _lights.Remove(id);
    }

    /// <summary>
    /// 接続していれば、受け取りを登録するメソッド(ライトが毎フレーム呼ぶ)
    /// </summary>
    public static void EnsureHandler()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsListening || manager.CustomMessagingManager == _registered) return;

        _registered = manager.CustomMessagingManager;
        _registered.RegisterNamedMessageHandler(_messageName, OnReceived);
    }

    /// <summary>
    /// 追跡の開始・終了を、全員へ知らせるメソッド(サーバー以外では何もしない)
    /// </summary>
    /// <param name="id">ライトの番号</param>
    /// <param name="player">追いかけている(いた)プレイヤー</param>
    /// <param name="isChasing">追跡を始めたならtrue、やめたならfalse</param>
    public static void Send(int id, CS_PlayerHealth player, bool isChasing)
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsListening || !manager.IsServer) return;

        NetworkObject target = player != null ? player.GetComponentInParent<NetworkObject>() : null;
        using FastBufferWriter writer = new FastBufferWriter(_messageSize, Allocator.Temp);
        writer.WriteValueSafe(id);
        writer.WriteValueSafe(target != null ? target.NetworkObjectId : 0UL);
        writer.WriteValueSafe(isChasing);
        manager.CustomMessagingManager.SendNamedMessageToAll(_messageName, writer);
    }

    private static void OnReceived(ulong senderId, FastBufferReader reader)
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || manager.IsServer) return;

        reader.ReadValueSafe(out int id);
        reader.ReadValueSafe(out ulong targetId);
        reader.ReadValueSafe(out bool isChasing);
        if (!_lights.TryGetValue(id, out CS_SecurityLight light) || light == null) return;

        CS_PlayerHealth player = manager.SpawnManager.SpawnedObjects.TryGetValue(targetId, out NetworkObject target)
            ? target.GetComponentInChildren<CS_PlayerHealth>()
            : null;
        light.ApplyChase(player, isChasing);
    }
}
