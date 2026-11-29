/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-11-29 | 初回作成
 * ================================================ */

using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 警察の遠距離攻撃の弾を撃つクラス(撃つかどうかはCS_PoliceAttackが決める)
/// 撃つのはサーバー(またはオフライン)で、参加している側の画面にはRPCで同じ弾を出す
/// </summary>
public class CS_PoliceShooter : NetworkBehaviour
{
    [Header("＝＝＝ 撃ち出す位置 ＝＝＝")]
    [SerializeField]
    [Tooltip("警察の中心から、撃ち出す高さ(m)。ここから標的まで視線が通れば撃てる")]
    private float _muzzleHeight = 0.5f;

    [SerializeField, Min(0f)]
    [Tooltip("弾が出る位置を、標的の方向へ前に出す距離(m)")]
    private float _muzzleForward = 0.7f;

    [Header("＝＝＝ 弾 ＝＝＝")]
    [SerializeField, Min(1f)]
    [Tooltip("弾の速さ(m/秒)。遅いほど、動いてよけやすい")]
    private float _shotSpeed = 25.0f;

    [SerializeField, Min(0.01f)]
    [Tooltip("プレイヤーに当たる判定の半径(m)")]
    private float _shotRadius = 0.25f;

    [SerializeField, Min(1f)]
    [Tooltip("弾が飛ぶ距離の上限(m)")]
    private float _shotMaxDistance = 25.0f;

    [SerializeField]
    [Tooltip("弾の見た目のプレハブ(当たり判定は付けない)")]
    private GameObject _shotPrefab = null;

    /// <summary>
    /// 指定した位置に立った時の、狙いを付ける位置(視線を調べる始点)を取得するメソッド
    /// </summary>
    /// <param name="bodyPosition">警察の中心の位置</param>
    /// <returns>狙いを付ける位置</returns>
    public Vector3 GetAimOrigin(Vector3 bodyPosition)
    {
        return bodyPosition + Vector3.up * _muzzleHeight;
    }

    /// <summary>
    /// 弾を撃つメソッド(サーバー、またはオフラインで呼ぶ)
    /// </summary>
    /// <param name="aimPoint">狙う位置</param>
    /// <param name="damage">与えるダメージ</param>
    /// <returns>弾が出た位置</returns>
    public Vector3 Fire(Vector3 aimPoint, float damage)
    {
        Vector3 muzzle = GetMuzzlePosition(aimPoint);
        Vector3 direction = aimPoint - muzzle;
        direction = direction.sqrMagnitude > 0.0001f ? direction.normalized : transform.forward;

        CS_PoliceShot.Launch(_shotPrefab, muzzle, direction, _shotSpeed, _shotRadius, _shotMaxDistance).SetDamage(damage, gameObject);
        if (IsSpawned && IsServer) ShowShotRpc(muzzle, direction);
        return muzzle;
    }

    // 弾が出る位置。前に出すと壁の中・向こう側になる場合は、前に出さない
    private Vector3 GetMuzzlePosition(Vector3 aimPoint)
    {
        Vector3 origin = GetAimOrigin(transform.position);
        Vector3 flat = aimPoint - origin;
        flat.y = 0.0f;
        if (flat.sqrMagnitude < 0.0001f) return origin;

        Vector3 muzzle = origin + flat.normalized * _muzzleForward;
        return CS_PoliceLineOfSight.IsClear(origin, muzzle, transform) ? muzzle : origin;
    }

    // 参加している側の画面にも、同じ弾を出す(見た目だけ。ダメージはサーバーの弾が与える)
    [Rpc(SendTo.NotServer)]
    private void ShowShotRpc(Vector3 muzzle, Vector3 direction)
    {
        CS_PoliceShot.Launch(_shotPrefab, muzzle, direction, _shotSpeed, _shotRadius, _shotMaxDistance);
    }
}
