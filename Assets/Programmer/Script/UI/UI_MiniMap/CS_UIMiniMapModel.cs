/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-09-27 | 初回作成
 * 2026-11-30 | 今いるエリアの外にいる印(entityIsOutOfArea)を追加した(#506。吉田)
 * ================================================ */

using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ミニマップに表示するエンティティの種類。
/// </summary>
public enum CSE_MiniMapEntityType
{
    Player,
    Enemy,
    MultiplayerAlly,
    Police,
    Item,
    RandomEvent,
    Max,
}

/// <summary>
/// ミニマップへ表示するエンティティのデータ。
/// </summary>
public class MiniMapEntityData
{
    public string entityId
    {
        get;
        private set;
    }

    public CSE_MiniMapEntityType entityType
    {
        get;
        private set;
    }

    public Vector3 entityWorldPosition
    {
        get;
        set;
    }

    public float entityRotation
    {
        get;
        set;
    }

    public bool entityIsActive
    {
        get;
        set;
    }

    private bool _entityIsOutOfArea;

    /// <summary>
    /// 自分が今いるエリアの外にいるか。
    /// 位置の更新で表示状態に戻らないように、entityIsActiveとは別に持つ。
    /// </summary>
    public bool entityIsOutOfArea
    {
        get => _entityIsOutOfArea;
        set => _entityIsOutOfArea = value;
    }

    /// <summary>
    /// 悪人の犯罪完遂率。
    /// 0～100で保持する。
    /// </summary>
    public float crimeProgressPercent
    {
        get;
        set;
    }

    public MiniMapEntityData(
        string id,
        CSE_MiniMapEntityType type,
        Vector3 worldPosition,
        float rotation = 0f)
    {
        entityId = id;
        entityType = type;
        entityWorldPosition = worldPosition;
        entityRotation = rotation;
        entityIsActive = true;
        crimeProgressPercent = 0f;
    }
}

/// <summary>
/// ミニマップのModel。
/// </summary>
public class CS_UIMiniMapModel : CS_BaseModel
{
    private MiniMapEntityData _localPlayer;

    private readonly Dictionary<
        string,
        MiniMapEntityData
    > _enemies = new();

    private readonly Dictionary<
        string,
        MiniMapEntityData
    > _multiplayerAllies = new();

    private readonly Dictionary<
        string,
        MiniMapEntityData
    > _polices = new();

    private readonly Dictionary<
        string,
        MiniMapEntityData
    > _items = new();

    private readonly Dictionary<
        string,
        MiniMapEntityData
    > _randomEvents = new();

    public float miniMapRadius
    {
        get;
        private set;
    }

    public float miniMapWorldSize
    {
        get;
        private set;
    }

    public bool rotatePlayer
    {
        get;
        private set;
    }

    public event Action OnDataChanged;

    public CS_UIMiniMapModel(
        float mapRadius = 50f,
        float mapWorldSize = 240f,
        bool rotateWithPlayer = true)
    {
        miniMapRadius =
            Mathf.Max(0.01f, mapRadius);

        miniMapWorldSize =
            Mathf.Max(0.01f, mapWorldSize);

        rotatePlayer = rotateWithPlayer;
    }

    // =========================================================
    // ローカルプレイヤー
    // =========================================================

    public void SetLocalPlayer(
        Vector3 worldPosition,
        float rotation)
    {
        if (_localPlayer == null)
        {
            _localPlayer =
                new MiniMapEntityData(
                    "LocalPlayer",
                    CSE_MiniMapEntityType.Player,
                    worldPosition,
                    rotation
                );
        }
        else
        {
            _localPlayer.entityWorldPosition =
                worldPosition;

            _localPlayer.entityRotation =
                rotation;
        }

        OnDataChanged?.Invoke();
    }

    public MiniMapEntityData GetLocalPlayer()
    {
        return _localPlayer;
    }

    // =========================================================
    // 悪人
    // =========================================================

    public void AddOrUpdateEnemy(
        string id,
        Vector3 worldPosition,
        float rotation = 0f)
    {
        AddOrUpdate(
            _enemies,
            id,
            CSE_MiniMapEntityType.Enemy,
            worldPosition,
            rotation
        );
    }

    public void RemoveEnemy(string id)
    {
        Remove(_enemies, id);
    }

    public void SetEnemyActive(
        string id,
        bool isActive)
    {
        SetActive(
            _enemies,
            id,
            isActive
        );
    }

    /// <summary>
    /// 悪人の犯罪完遂率を設定する。
    /// </summary>
    public void SetEnemyCrimeProgress(
        string id,
        float progressPercent)
    {
        if (!_enemies.TryGetValue(
            id,
            out MiniMapEntityData enemyData))
        {
            return;
        }

        float clampedProgress =
            Mathf.Clamp(
                progressPercent,
                0f,
                100f
            );

        if (Mathf.Approximately(
            enemyData.crimeProgressPercent,
            clampedProgress))
        {
            return;
        }

        enemyData.crimeProgressPercent =
            clampedProgress;

        OnDataChanged?.Invoke();
    }

    public IReadOnlyDictionary<
        string,
        MiniMapEntityData
    > GetEnemies()
    {
        return _enemies;
    }

    // =========================================================
    // 他プレイヤー
    // =========================================================

    public void AddOrUpdateMultiplayerAlly(
        string id,
        Vector3 worldPosition,
        float rotation = 0f)
    {
        AddOrUpdate(
            _multiplayerAllies,
            id,
            CSE_MiniMapEntityType.MultiplayerAlly,
            worldPosition,
            rotation
        );
    }

    public void RemoveMultiplayerAlly(
        string id)
    {
        Remove(
            _multiplayerAllies,
            id
        );
    }

    public IReadOnlyDictionary<
        string,
        MiniMapEntityData
    > GetMultiplayerAllies()
    {
        return _multiplayerAllies;
    }

    // =========================================================
    // 警察
    // =========================================================

    public void AddOrUpdatePolice(
        string id,
        Vector3 worldPosition,
        float rotation = 0f)
    {
        AddOrUpdate(
            _polices,
            id,
            CSE_MiniMapEntityType.Police,
            worldPosition,
            rotation
        );
    }

    public void RemovePolice(string id)
    {
        Remove(_polices, id);
    }

    public void SetPoliceActive(
        string id,
        bool isActive)
    {
        SetActive(
            _polices,
            id,
            isActive
        );
    }

    public IReadOnlyDictionary<
        string,
        MiniMapEntityData
    > GetPolices()
    {
        return _polices;
    }

    // =========================================================
    // アイテム
    // =========================================================

    public void AddOrUpdateItem(
        string id,
        Vector3 worldPosition,
        float rotation = 0f)
    {
        AddOrUpdate(
            _items,
            id,
            CSE_MiniMapEntityType.Item,
            worldPosition,
            rotation
        );
    }

    public void RemoveItem(string id)
    {
        Remove(_items, id);
    }

    public void SetItemActive(
        string id,
        bool isActive)
    {
        SetActive(
            _items,
            id,
            isActive
        );
    }

    public IReadOnlyDictionary<
        string,
        MiniMapEntityData
    > GetItems()
    {
        return _items;
    }

    // =========================================================
    // ランダムイベント
    // =========================================================

    public void AddOrUpdateRandomEvent(
        string id,
        Vector3 worldPosition,
        float rotation = 0f)
    {
        AddOrUpdate(
            _randomEvents,
            id,
            CSE_MiniMapEntityType.RandomEvent,
            worldPosition,
            rotation
        );
    }

    public void RemoveRandomEvent(string id)
    {
        Remove(
            _randomEvents,
            id
        );
    }

    public void SetRandomEventActive(
        string id,
        bool isActive)
    {
        SetActive(
            _randomEvents,
            id,
            isActive
        );
    }

    public IReadOnlyDictionary<
        string,
        MiniMapEntityData
    > GetRandomEvents()
    {
        return _randomEvents;
    }

    // =========================================================
    // エリア
    // =========================================================

    /// <summary>
    /// 自分が今いるエリアの外にいるかを設定する。
    /// </summary>
    public void SetEntityOutOfArea(
        CSE_MiniMapEntityType type,
        string id,
        bool isOutOfArea)
    {
        Dictionary<
            string,
            MiniMapEntityData
        > entities = GetEntities(type);

        if (entities == null ||
            !entities.TryGetValue(
                id,
                out MiniMapEntityData data))
        {
            return;
        }

        if (data.entityIsOutOfArea == isOutOfArea)
            return;

        data.entityIsOutOfArea = isOutOfArea;

        OnDataChanged?.Invoke();
    }

    // =========================================================
    // 共通処理
    // =========================================================

    // 種類に対応する一覧(自分のプレイヤーには一覧が無いのでnull)
    private Dictionary<
        string,
        MiniMapEntityData
    > GetEntities(CSE_MiniMapEntityType type)
    {
        return type switch
        {
            CSE_MiniMapEntityType.Enemy => _enemies,
            CSE_MiniMapEntityType.MultiplayerAlly => _multiplayerAllies,
            CSE_MiniMapEntityType.Police => _polices,
            CSE_MiniMapEntityType.Item => _items,
            CSE_MiniMapEntityType.RandomEvent => _randomEvents,
            _ => null,
        };
    }

    private void AddOrUpdate(
        Dictionary<
            string,
            MiniMapEntityData
        > entities,
        string id,
        CSE_MiniMapEntityType type,
        Vector3 worldPosition,
        float rotation)
    {
        if (string.IsNullOrWhiteSpace(id))
            return;

        if (entities.TryGetValue(
            id,
            out MiniMapEntityData data))
        {
            data.entityWorldPosition =
                worldPosition;

            data.entityRotation =
                rotation;

            data.entityIsActive =
                true;
        }
        else
        {
            entities[id] =
                new MiniMapEntityData(
                    id,
                    type,
                    worldPosition,
                    rotation
                );
        }

        OnDataChanged?.Invoke();
    }

    private void Remove(
        Dictionary<
            string,
            MiniMapEntityData
        > entities,
        string id)
    {
        if (entities.Remove(id))
        {
            OnDataChanged?.Invoke();
        }
    }

    private void SetActive(
        Dictionary<
            string,
            MiniMapEntityData
        > entities,
        string id,
        bool isActive)
    {
        if (!entities.TryGetValue(
            id,
            out MiniMapEntityData data))
        {
            return;
        }

        if (data.entityIsActive == isActive)
            return;

        data.entityIsActive = isActive;

        OnDataChanged?.Invoke();
    }

    public void SetMapRadius(float radius)
    {
        miniMapRadius =
            Mathf.Max(0.01f, radius);

        OnDataChanged?.Invoke();
    }

    public void SetMapWorldSize(float size)
    {
        miniMapWorldSize =
            Mathf.Max(0.01f, size);

        OnDataChanged?.Invoke();
    }

    public void SetRotateWithPlayer(bool rotate)
    {
        rotatePlayer = rotate;
        OnDataChanged?.Invoke();
    }

    public override void Dispose()
    {
        OnDataChanged = null;

        _enemies.Clear();
        _multiplayerAllies.Clear();
        _polices.Clear();
        _items.Clear();
        _randomEvents.Clear();

        _localPlayer = null;
    }
}