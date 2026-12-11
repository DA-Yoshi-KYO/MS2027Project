using UnityEngine;

/*
 * 広告ドローンのSAポイント(SAポイントの1つ。街の上を飛び回り、飛び乗るとプレイヤーを乗せて運ぶ)
 * 動かすのはCS_PathFollower(動くSAポイント)。このクラスは、向き・プロペラの見た目と、SAの飛べる条件だけを持つ
 * 置き方は配置ツール(Tools/配置/配置ツールを開く)の「動くSAポイント」で、動かすSAポイントを「広告ドローン」にする
 *
 * 制作者：　秋野翔太
 */

// ========================================
/*
 * メモ
 * ・仕様はConfluence「ゲームループ」の各エリア報酬(エネルギー区域: 広告ドローン(SA持ち)が街を飛び始める)と、
 *   「作業リスト」の【レベルデザイン/マップ】(SAしたら自動でプレイヤーを運ぶドローンのSA。移動速め)
 * ・プレハブ(AdDrone.prefab)の作り
 *     AdDrone (このクラス。CS_PathFollowerに動かされる)
 *       ├ Model       (AEGIS_Drone.fbx。見た目だけ。当たり判定は持たない)
 *       ├ Colliders   (本体の上面・手すり・広告パネルの当たり判定)
 *       ├ StandPoint  (デッキの床。ここへ飛ぶ)
 *       └ SAReachBox  (ドローンの下に広がる箱。幅50m・高さ60m。足元がこの中にある時だけ飛べる。飛ぶ高さに合わせて大きさを変えてよい)
 * ・乗っている間は、CS_PlayerRideSAPoint(Player.prefab)が足場の速度を足して運ぶ(水平だけ。上下は足場との接触で運ばれる)
 *   上下に動くと、下がる時に足が離れて置いていかれやすいので、パスの点は同じ高さにそろえる(配置ツールは最初の点の高さにそろえる)
 *   デッキの周りの手すり(高さ0.4m)にも当たり判定があるので、運ばれている間に滑り落ちにくい。降りる時はジャンプで越えられる
 * ・真下からはデッキが本体に隠れて見えないので、立つ位置が見えているかは見ない(needsSightToStandPoint = false)
 *   強調UIの位置(立つ位置)が画面に映っていれば飛べる
 * ・飛んでいて狙いにくいので、見ている先とみなす角度・距離を、ふつうのSAポイント(20度・40m。CS_PlayerHide)より広くする(_lookAngle・_lookDistance)
 *   SAReachBox(飛べる範囲の箱)も、ドローンの下に広く取る(幅50m・高さ60m)。プレイヤーがこの箱の中にいて、ドローンが_lookDistance以内にいる時に飛べる
 * ・向き: 進む方向へ、_turnSpeed(度/秒)でゆっくり向きを変える(止まっている間は向きを変えない)
 *   CS_PathFollowerは位置だけを動かすので、向きはこのクラスが変える。立つ位置・当たり判定も一緒に回る
 *   向きは各クライアントの見た目のずれ程度なので、同期しない(位置はCS_PathFollowerが全員でそろえる)
 * ・プロペラ: 画面に映っている間だけ、ローカルのY軸まわりに回す
 */
// ========================================

public class CS_AdDroneSAPoint : CS_SAPoint
{
    [Header("見た目")]
    [SerializeField] private Transform[] _propellers = new Transform[0];   // 回すプロペラ(原点が回転軸。ローカルのY軸まわりに回す)
    [SerializeField] private float _propellerSpeed = 1440f;                 // プロペラの回る速さ(度/秒)
    [SerializeField] private Renderer _bodyRenderer;                        // 画面に映っているかを調べる見た目(空ならプロペラを毎フレーム回す)
    [SerializeField][Min(0f)] private float _turnSpeed = 90f;               // 進む方向へ向きを変える速さ(度/秒。0なら向きを変えない)

    [Header("飛び乗りやすさ")]
    [SerializeField][Range(1f, 90f)] private float _lookAngle = 35f;        // 見ている先とみなす、画面の真ん中からの角度(度。ふつうのSAポイントは20度)
    [SerializeField][Min(1f)] private float _lookDistance = 70f;            // 見ている先とみなす、プレイヤーからの距離(m。ふつうのSAポイントは40m)

    private const float _minTurnVelocity = 0.5f;    // これより遅い時(止まっている・折り返し)は、向きを変えない(m/秒)

    private CS_PathFollower _follower;

    // 真下からはデッキが見えないので、見えているかは調べない
    public override bool needsSightToStandPoint => false;

    // 飛んでいて狙いにくいので、ふつうのSAポイントより広い角度・距離で候補にする
    public override float lookAngle => _lookAngle;
    public override float lookDistance => _lookDistance;

    private void Awake()
    {
        _follower = GetComponentInParent<CS_PathFollower>();
    }

    private void LateUpdate()
    {
        TurnToVelocity();
        SpinPropellers();
    }

    // 進む方向へ、ゆっくり向きを変える(水平の向きだけ)
    private void TurnToVelocity()
    {
        if (_follower == null || !_follower.enabled || _turnSpeed <= 0f) return;

        Vector3 velocity = _follower.worldVelocity;
        velocity.y = 0f;
        if (velocity.sqrMagnitude < _minTurnVelocity * _minTurnVelocity) return;

        Quaternion target = Quaternion.LookRotation(velocity, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, target, _turnSpeed * Time.deltaTime);
    }

    // プロペラを回す(画面に映っていない間は回さない)
    private void SpinPropellers()
    {
        if (_bodyRenderer != null && !_bodyRenderer.isVisible) return;

        float angle = _propellerSpeed * Time.deltaTime;
        for (int i = 0; i < _propellers.Length; i++)
        {
            if (_propellers[i] != null) _propellers[i].Rotate(0f, angle, 0f, Space.Self);
        }
    }
}
