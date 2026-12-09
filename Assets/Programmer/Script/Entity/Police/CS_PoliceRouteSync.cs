/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-07 | 初回作成
 * ================================================ */

using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// クライアントの自分のプレイヤーの行く先(道案内の点線)を、サーバーへ送るクラス
/// 道案内の点線は、自分の画面だけで計算される(CS_PlayerScanGuide)ため、行く先の巡回(CS_PoliceRoutePatrol)を決めるサーバーへ、名前付きメッセージで届ける
/// </summary>
public static class CS_PoliceRouteSync
{
    private const string _messageName = "MS2027.PoliceRoute";

    // 1回に送る点の数の上限
    public const int maxPoints = 32;

    // 受け取りを登録した相手(接続し直すと作り直されるので、変わったら登録し直す)
    private static CustomMessagingManager _registered = null;

    // 受け取った点を入れる、使い回すリスト
    private static readonly List<Vector3> _receivedPoints = new List<Vector3>();

    /// <summary>
    /// 接続していれば、受け取りを登録するメソッド(毎フレーム呼ぶ)
    /// </summary>
    public static void EnsureHandler()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsListening || manager.CustomMessagingManager == _registered) return;

        _registered = manager.CustomMessagingManager;
        _registered.RegisterNamedMessageHandler(_messageName, OnReceived);
    }

    /// <summary>
    /// 自分のプレイヤーの行く先を、サーバーへ送るメソッド(クライアントで呼ぶ)
    /// </summary>
    /// <param name="player">自分のプレイヤー</param>
    /// <param name="velocity">プレイヤーの今の速度(水平)</param>
    /// <param name="points">プレイヤーの今の位置から、行く先へ順に並べた点(maxPointsまで送る)</param>
    public static void Send(CS_Player player, Vector3 velocity, List<Vector3> points)
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsListening || manager.IsServer || player == null || !player.IsSpawned) return;

        int count = Mathf.Min(points.Count, maxPoints);
        int size = sizeof(ulong) + sizeof(float) * 3 + sizeof(int) + sizeof(float) * 3 * count;
        using FastBufferWriter writer = new FastBufferWriter(size, Allocator.Temp);
        writer.WriteValueSafe(player.NetworkObjectId);
        writer.WriteValueSafe(velocity);
        writer.WriteValueSafe(count);
        for (int i = 0; i < count; i++) writer.WriteValueSafe(points[i]);
        manager.CustomMessagingManager.SendNamedMessage(_messageName, NetworkManager.ServerClientId, writer);
    }

    private static void OnReceived(ulong senderId, FastBufferReader reader)
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsServer) return;

        reader.ReadValueSafe(out ulong playerId);
        reader.ReadValueSafe(out Vector3 velocity);
        reader.ReadValueSafe(out int count);
        if (count < 0 || count > maxPoints) return;

        _receivedPoints.Clear();
        for (int i = 0; i < count; i++)
        {
            reader.ReadValueSafe(out Vector3 point);
            _receivedPoints.Add(point);
        }

        // 送った本人のプレイヤーの行く先だけを受け付ける
        if (!manager.SpawnManager.SpawnedObjects.TryGetValue(playerId, out NetworkObject playerObject) || playerObject.OwnerClientId != senderId) return;
        CS_Player player = playerObject.GetComponentInChildren<CS_Player>();
        if (player == null) return;

        CS_PoliceAlertManager.ReceivePlayerRoute(player, velocity, _receivedPoints);
    }
}
