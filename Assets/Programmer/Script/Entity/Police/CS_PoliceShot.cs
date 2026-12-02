/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-11-29 | 初回作成
 * ================================================ */

using UnityEngine;

/// <summary>
/// 警察の遠距離攻撃の弾
/// 撃った向きへまっすぐ飛び(追いかけて曲がらない)、攻撃対象のプレイヤーか壁などに当たると消える
/// 弾は各画面(マシン)がそれぞれ作って動かす。ダメージを与えるのは、サーバー(またはオフライン)の弾だけ(他の画面の弾は見た目だけ)
/// 悪人・他の警察・ドローンと、攻撃対象でないプレイヤーは、すり抜ける
/// </summary>
public class CS_PoliceShot : MonoBehaviour
{
    // 一度に調べられる当たりの上限
    private const int _hitBufferSize = 16;

    // 当たりを集める際に使い回すバッファ
    private static readonly RaycastHit[] _hitBuffer = new RaycastHit[_hitBufferSize];

    private Vector3 _direction = Vector3.forward;
    private float _speed = 0.0f;
    private float _radius = 0.0f;
    private float _remainingDistance = 0.0f;
    private float _damage = 0.0f;
    private GameObject _attacker = null;

    // ダメージを与える弾か(サーバー、またはオフラインの弾だけ)
    private bool _canDamage = false;

    // 初期化処理を行わずに飛ぶのを防ぐためのフラグ
    private bool _isInitialized = false;

    /// <summary>
    /// 弾を作って撃ち出すメソッド
    /// </summary>
    /// <param name="visualPrefab">弾の見た目のプレハブ(無ければ見えない弾になる)</param>
    /// <param name="origin">撃ち出す位置</param>
    /// <param name="direction">飛ぶ向き(長さ1)</param>
    /// <param name="speed">速さ(m/秒)</param>
    /// <param name="radius">プレイヤーに当たる判定の半径(m)</param>
    /// <param name="maxDistance">飛ぶ距離の上限(m)</param>
    /// <returns>撃ち出した弾</returns>
    public static CS_PoliceShot Launch(GameObject visualPrefab, Vector3 origin, Vector3 direction, float speed, float radius, float maxDistance)
    {
        GameObject shotObject = new GameObject("PoliceShot");
        shotObject.transform.SetPositionAndRotation(origin, Quaternion.LookRotation(direction));
        if (visualPrefab != null) Instantiate(visualPrefab, shotObject.transform);

        CS_PoliceShot shot = shotObject.AddComponent<CS_PoliceShot>();
        shot._direction = direction;
        shot._speed = speed;
        shot._radius = radius;
        shot._remainingDistance = maxDistance;
        shot._isInitialized = true;
        return shot;
    }

    /// <summary>
    /// この弾でダメージを与えるように設定するメソッド(サーバー、またはオフラインの弾だけに呼ぶ)
    /// </summary>
    /// <param name="damage">与えるダメージ</param>
    /// <param name="attacker">撃った警察(警察本体のGameObject。プレイヤー側が「警察に倒された」と判定するのに使う)</param>
    public void SetDamage(float damage, GameObject attacker)
    {
        _damage = damage;
        _attacker = attacker;
        _canDamage = true;
    }

    private void Update()
    {
        if (!_isInitialized) return;

        float step = Mathf.Min(_speed * Time.deltaTime, _remainingDistance);
        if (TryHit(step)) return;

        transform.position += _direction * step;
        _remainingDistance -= step;
        if (_remainingDistance <= 0.0f) Destroy(gameObject);
    }

    /// <summary>
    /// 今回進む分の中で、プレイヤーか壁などに当たるかを調べ、当たったら消すメソッド
    /// </summary>
    /// <param name="step">今回進む距離</param>
    /// <returns>当たったらtrue</returns>
    private bool TryHit(float step)
    {
        float wallDistance = FindWallDistance(step);
        CS_PlayerHealth player = FindHitPlayer(Mathf.Min(step, wallDistance));
        if (player == null && wallDistance > step) return false;

        // 壁より手前でプレイヤーに当たった時だけ、ダメージを与える
        if (player != null && _canDamage) player.TakeDamage(_damage, _attacker);

        _isInitialized = false;
        Destroy(gameObject);
        return true;
    }

    // 今回進む分の中の、壁などまでの距離(無ければ無限大)。弾が足場の角に引っかかりすぎないよう、太さは持たせない
    private float FindWallDistance(float step)
    {
        float nearest = float.PositiveInfinity;
        int count = Physics.RaycastNonAlloc(transform.position, _direction, _hitBuffer, step, CS_PoliceLayers.obstacleLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            // キャラクター(IDamageableを持つもの)は壁として扱わない
            if (_hitBuffer[i].collider.GetComponentInParent<IDamageable>() != null) continue;

            nearest = Mathf.Min(nearest, _hitBuffer[i].distance);
        }
        return nearest;
    }

    // 今回進む分の中で当たる、一番手前の攻撃対象のプレイヤー(いなければnull)
    private CS_PlayerHealth FindHitPlayer(float distance)
    {
        CS_PlayerHealth nearestPlayer = null;
        float nearest = float.PositiveInfinity;
        int count = Physics.SphereCastNonAlloc(transform.position, _radius, _direction, _hitBuffer, distance, CS_PoliceLayers.entityLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            CS_PlayerHealth player = _hitBuffer[i].collider.GetComponentInParent<CS_PlayerHealth>();
            if (player == null || !CS_PoliceVision.IsPlayerTargetable(player) || _hitBuffer[i].distance >= nearest) continue;

            nearestPlayer = player;
            nearest = _hitBuffer[i].distance;
        }
        return nearestPlayer;
    }
}
