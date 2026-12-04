/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-04 | 初回作成
 * 2026-12-04 | ライトが大きいほど、遅く追いかけるようにした
 * ================================================ */

using UnityEngine;

/// <summary>
/// ストリートライトが、照らしたプレイヤーを追いかける処理のクラス(CS_SecurityLightが使う)
/// ・メインストリートにいる限り、決められた速さで追いかける(大きいライトほど遅い)
/// ・次のどれかで見失う: 裏路地や屋上などに入った / SAを使った / 倒れた / 警察に見つからない効果が出ている
/// メインストリートかどうかは、プレイヤーの足元の床の名前で判定する
/// </summary>
public class CS_SecurityLightChase
{
    // 床を調べる時の、足元からの始点の高さと、足元より下を調べる距離(m。ジャンプ中も、下の道路が見つかる長さ)
    private const float _floorRayStart = 0.5f;
    private const float _floorRayDepth = 3.0f;

    private readonly CSO_SecurityLightData _data;
    private readonly float _speedMultiplier;
    private readonly CS_PoliceSAChase _saCheck = new CS_PoliceSAChase();

    // ライトを置いた場所の床の名前(ここも、メインストリートとみなす)と、床からライトの位置までの高さ
    private string _homeFloorName = null;
    private float _heightFromFloor = 0.0f;

    private CS_PlayerHealth _player = null;
    private Collider _playerCollider = null;
    private float _speed = 0.0f;

    // メインストリートから外れている時間と、最後に追いかけたメインストリートの高さ
    private float _offStreetTime = 0.0f;
    private float _streetY = 0.0f;

    // 追跡中か
    public bool isChasing { get; private set; }

    // 追いかけているプレイヤー(追跡していない時や、いなくなった時はnull)
    public CS_PlayerHealth player => _player;

    // 追いかける速さ(m/秒。追跡をやめた後も、元の位置へ戻る速さに使う)
    public float speed => _speed;

    /// <param name="data">ストリートライトのデータ</param>
    /// <param name="diameter">ライトの直径(m。大きいほど、遅く追いかける)</param>
    public CS_SecurityLightChase(CSO_SecurityLightData data, float diameter)
    {
        _data = data;
        _speedMultiplier = data.GetChaseSpeedMultiplier(diameter);
    }

    /// <summary>
    /// ライトを置いた場所の床を覚えるメソッド
    /// </summary>
    /// <param name="origin">ライトを置いた位置</param>
    public void RememberHome(Vector3 origin)
    {
        if (!TryGetFloor(origin, out RaycastHit hit)) return;

        _homeFloorName = hit.collider.name;
        _heightFromFloor = origin.y - hit.point.y;
    }

    /// <summary>
    /// 追跡できるプレイヤー(メインストリートにいる)かを判定するメソッド
    /// </summary>
    public bool CanChase(CS_PlayerHealth target)
    {
        return target != null && IsOnMainStreet(target.GetComponent<Collider>(), target.transform.position, out _);
    }

    /// <summary>
    /// 追跡を始めるメソッド
    /// </summary>
    /// <param name="target">追いかけるプレイヤー</param>
    /// <param name="fallbackDashSpeed">プレイヤーのステータスが無い時に使う、ダッシュ速度</param>
    public void Begin(CS_PlayerHealth target, float fallbackDashSpeed)
    {
        _player = target;
        _playerCollider = target.GetComponent<Collider>();
        CS_PlayerStats stats = target.GetComponent<CS_PlayerStats>();
        float dashSpeed = stats != null && stats.dashSpeed > 0.0f ? stats.dashSpeed : fallbackDashSpeed;

        _speed = dashSpeed * _speedMultiplier;
        _offStreetTime = 0.0f;
        _streetY = target.transform.position.y;
        _saCheck.Watch(null);
        isChasing = true;
    }

    /// <summary>
    /// 追跡をやめるメソッド
    /// </summary>
    public void End()
    {
        _player = null;
        _playerCollider = null;
        _saCheck.Watch(null);
        isChasing = false;
    }

    /// <summary>
    /// 追いかけているプレイヤーを見失ったかを判定するメソッド(サーバー、またはオフラインで、毎フレーム呼ぶ)
    /// </summary>
    public bool IsLost(float deltaTime)
    {
        if (_player == null || _player.isDead) return true;
        if (CS_PoliceVision.IsRespawnInvincible(_player) || CS_PoliceVision.IsHiddenFromPolice(_player)) return true;

        _saCheck.Watch(_player.transform);
        if (_saCheck.IsTracking(_player.transform)) return true;

        bool isOnStreet = IsOnMainStreet(_playerCollider, _player.transform.position, out _);
        _offStreetTime = isOnStreet ? 0.0f : _offStreetTime + deltaTime;
        return _offStreetTime > _data.loseDelay;
    }

    /// <summary>
    /// プレイヤーを追って動いた後の、ライトの位置を求めるメソッド(高さは、プレイヤーがいる道路に合わせる)
    /// </summary>
    /// <param name="current">今のライトの位置</param>
    public Vector3 Follow(Vector3 current, float deltaTime)
    {
        if (_player == null) return current;

        Vector3 target = _player.transform.position;
        if (IsOnMainStreet(_playerCollider, target, out float floorY)) _streetY = floorY + _heightFromFloor;
        target.y = _streetY;
        return Vector3.MoveTowards(current, target, _speed * deltaTime);
    }

    // プレイヤーの足元の床が、メインストリートかを調べる
    private bool IsOnMainStreet(Collider body, Vector3 position, out float floorY)
    {
        if (body != null) position.y = body.bounds.min.y;
        floorY = position.y;
        if (!TryGetFloor(position, out RaycastHit hit)) return false;

        floorY = hit.point.y;
        return IsMainStreetName(hit.collider.name);
    }

    private bool IsMainStreetName(string floorName)
    {
        if (floorName == _homeFloorName) return true;

        foreach (string streetName in _data.mainStreetNames)
        {
            if (!string.IsNullOrEmpty(streetName) && floorName.StartsWith(streetName, System.StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private static bool TryGetFloor(Vector3 feet, out RaycastHit hit)
    {
        return Physics.Raycast(feet + Vector3.up * _floorRayStart, Vector3.down, out hit, _floorRayStart + _floorRayDepth,
            CS_PoliceLayers.obstacleLayers, QueryTriggerInteraction.Ignore);
    }
}
