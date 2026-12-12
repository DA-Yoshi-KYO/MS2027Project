using System.Collections.Generic;
using UnityEngine;

/*
 * AIガイド(フクロウ型のアシストAI)の体を、自分のプレイヤーのそばに浮かべて付いてこさせるクラス
 * 仕様はConfluence「名称求(AIガイド)」: 常にプレイヤーの周りにおり、浮いている。画面の邪魔にならないように小さめ
 *
 * 制作者：　秋野翔太
 */

// ========================================
/*
 * メモ
 * ・自分のプレイヤー(人が操作している、isLocalPlayer)の画面にだけ出す。体は自分の手元で生成し、通信はしない
 *   (会話もCS_PlayerAIGuideが自分の画面だけに出しているので、それに合わせる)
 * ・体のプレハブは_bodyPrefab(OwlAssistAI.prefab。モデルと、羽ばたき(Fly_Loop)を流すAnimator)。大きさは_scale倍にする
 *   モデル(FBX)の正面はUnityの-Z向きだったので、プレハブの中でモデルをY軸で180度回して、+Z(プレハブの正面)を向かせている
 * ・付く位置: ニーア オートマタのポッドのように、プレイヤーの右肩の少し上・少し後ろ(_offset)
 *   プレイヤーの体の向きから見た位置なので、体と一緒に回る(カメラを回しても、肩の上にいるまま)
 *   位置は_followTime秒遅れてなめらかに付いてくる。さらに_bobHeight(m)・_bobSpeed(回/秒)でふわふわ上下する
 *   プレイヤーから_teleportDistance(m)以上離れた時(復活・ワープなど)は、すぐそばへ移す
 * ・向き: プレイヤーの体が向いている向き(カメラの向きではない)へ、なめらかに回る。位置は上の通りカメラ基準(画面の右上)
 * ・タワーへ運ぶ間(CS_PlayerTowerCarry.isCarrying)は、プレイヤーの頭の上(_carryOffset)へ来て、運んでいるように見せる
 * ・道案内の点線(CS_PlayerScanGuide.guideDots)が出ている間は、点線に沿ってプレイヤーの先を飛ぶ(Issue #649)
 *   点線の上でプレイヤーに一番近い所から、点線に沿って_leadDistance(m。既定5m)先の、_leadHeight(m)上を目標にする
 *   点線の残りが_leadDistanceより短い時は、点線の終わりで止まる。向きはプレイヤーの方(なので後ろ向きに進む)
 *   点線が消えたら、右肩の上へ戻る。頭上の「！」マークはCS_PlayerAIGuideAlertIconがisLeadingを見て出す
 * ・フィールドや警察などをすり抜けない(タワーへ運ぶ間・遠くへ移す時は除く)
 *   体の大きさ(_bodyRadius)の球で調べる(SphereCast)。_blockMaskのレイヤーの物が対象。自分のプレイヤーの当たり判定は除く
 *   目標: 先を飛ぶ時は「プレイヤー → 点線 → 点線に沿って5m先」を区切りごとに調べ、当たったらその手前を目標にする
 *         (まっすぐ調べると、点線が角を回る時に角の壁で引き戻されるため)。肩の上へ戻る時は「プレイヤーの体の中心 → 肩の上」
 *   動き: 「今の位置 → 次の位置」で当たったら、止まらずに壁に沿って滑る(壁に向かう分の動きと勢いだけ消す)
 * ・倒れている間も付いてくる
 * ・時間はTime.timeScaleの影響を受けない時間で数える(スタート時の演出でゲームの時間を止めている間も、肩の上へ付いてくるように。
 *   止まったままだと、ゲームが始まった時に足元にいて、すぐ出るスキャンの波が足元から出てしまう)
 * ・画面の外にいる時のフクロウのアイコン(#681。CS_UIPoliceDetectionPresenter)へ、先導しているか(isLeading)と体のモデル(modelTransform)を渡す(Issue #700)
 *   変わった時だけ渡す(SetOwlGuiding・SetOwlTransform)。UIはシーンに1つなので、自分のプレイヤーだけが渡す
 *   UIが後から読み込まれることもあるので、見つかるまで_presenterSearchInterval秒ごとに探し直す
 */
// ========================================

[RequireComponent(typeof(CS_Player))]
public class CS_PlayerAIGuideBody : MonoBehaviour
{
    [Header("体")]
    [SerializeField] private GameObject _bodyPrefab;                         // AIガイドの体(OwlAssistAI.prefab。空なら出さない)
    [SerializeField][Min(0.01f)] private float _scale = 0.35f;              // 大きさ(倍。モデルは高さ約1m)

    [Header("付く位置")]
    [SerializeField] private Vector3 _offset = new Vector3(0.5f, 1.6f, -0.35f);   // プレイヤーの体の向きから見た、足元からの位置(右・上・前、m)。右肩の少し上・少し後ろ
    [SerializeField][Min(0f)] private float _followTime = 0.12f;            // 付いてくる遅れ(秒。0でぴったり。肩から離れすぎないよう短め)
    [SerializeField][Min(1f)] private float _teleportDistance = 15f;        // これ以上離れたら、すぐそばへ移す(m)
    [SerializeField][Min(0f)] private float _bobHeight = 0.08f;             // ふわふわ上下する高さ(m)
    [SerializeField][Min(0f)] private float _bobSpeed = 0.8f;               // ふわふわ上下する速さ(回/秒)
    [SerializeField][Min(0f)] private float _turnSpeed = 360f;              // 向きを変える速さ(度/秒)

    [Header("点線に沿って先を飛ぶ")]
    [SerializeField][Min(0f)] private float _leadDistance = 5f;             // 点線に沿って、プレイヤーのどれだけ先を飛ぶか(m)
    [SerializeField] private float _leadHeight = 0.1f;                      // 点線からの高さ(m。点線は体の中心より少し下なので、肩の上にいる時とだいたい同じ高さ)
    [SerializeField][Min(0f)] private float _leadFollowTime = 0.25f;        // 先を飛ぶ間の、付いてくる遅れ(秒)

    [Header("すり抜けない")]
    [SerializeField] private LayerMask _blockMask = Physics.DefaultRaycastLayers;   // すり抜けない物のレイヤー(フィールド・警察など)
    [SerializeField][Min(0.01f)] private float _bodyRadius = 0.25f;         // 当たりを調べる体の大きさ(半径m)

    [Header("タワーへ運ぶ間")]
    [SerializeField] private Vector3 _carryOffset = new Vector3(0f, 2.1f, 0f);   // プレイヤーの足元からの位置(m)

    private const float _presenterSearchInterval = 1f;  // フクロウのアイコンのUIが見つからない時に、探し直す間隔(秒)
    private const float _castSkin = 0.05f;              // 当たった物から離して止める距離(m)
    private const int _slideIterations = 2;             // 壁に沿って滑る時に調べ直す回数(角で2面に当たる時のため)

    private CS_Player _player;
    private CS_PlayerTowerCarry _towerCarry;
    private CS_PlayerScanGuide _scanGuide;
    private Transform _body;
    private Vector3 _velocity;
    private float _bobTime;
    private bool _isLeading;
    private CS_UIPoliceDetectionPresenter _owlIconPresenter;   // 画面の外にいる時のフクロウのアイコンを出すUI
    private float _presenterSearchTimer;                       // 次にUIを探すまでの残り時間(秒)
    private bool _sentOwlGuiding;                              // UIへ最後に渡した、先導しているか
    private Transform _sentOwlTransform;                        // UIへ最後に渡した、体のモデル
    private readonly RaycastHit[] _hits = new RaycastHit[16];

    // 点線に沿って先を飛んでいるか(頭上の「！」マークを出すのに使う)
    public bool isLeading => _isLeading && _body != null && _body.gameObject.activeInHierarchy;

    // AIガイドの体のモデル(ふわふわ上下も含む)。体を出していない時はnull
    public Transform modelTransform => _body != null && _body.gameObject.activeInHierarchy ? _body.GetChild(0) : null;

    // AIガイドの体が今いる位置(ふわふわ上下も含む)。体を出していない時(自分のプレイヤーでない・体のプレハブが無い)はfalse
    // スキャンの波(CS_PlayerScanEffect)を、AIガイドから出すのに使う
    public bool TryGetBodyPosition(out Vector3 position)
    {
        bool hasBody = _body != null && _body.gameObject.activeInHierarchy;
        position = hasBody ? _body.GetChild(0).position : Vector3.zero;
        return hasBody;
    }

    private void Awake()
    {
        _player = GetComponent<CS_Player>();
        _towerCarry = GetComponent<CS_PlayerTowerCarry>();
        _scanGuide = GetComponent<CS_PlayerScanGuide>();
    }

    private void OnDestroy()
    {
        if (_body != null) Destroy(_body.gameObject);

        // 消える時は、フクロウのアイコンも出さないようにする
        if (_owlIconPresenter != null)
        {
            _owlIconPresenter.SetOwlGuiding(false);
            _owlIconPresenter.SetOwlTransform(null);
        }
    }

    private void LateUpdate()
    {
        if (_bodyPrefab == null) return;

        if (!_player.isLocalPlayer)
        {
            if (_body != null) _body.gameObject.SetActive(false);
            return;
        }

        if (_body == null) CreateBody();
        else if (!_body.gameObject.activeSelf) _body.gameObject.SetActive(true);

        Follow(Time.unscaledDeltaTime);
        SendOwlIconState(Time.unscaledDeltaTime);
    }

    // 画面の外にいる時のフクロウのアイコンのUIへ、先導しているかと体のモデルを渡す(変わった時だけ)
    private void SendOwlIconState(float deltaTime)
    {
        if (_owlIconPresenter == null)
        {
            _presenterSearchTimer -= deltaTime;
            if (_presenterSearchTimer > 0f) return;

            _presenterSearchTimer = _presenterSearchInterval;
            _owlIconPresenter = FindAnyObjectByType<CS_UIPoliceDetectionPresenter>();
            if (_owlIconPresenter == null) return;

            // 見つかったばかりのUIには、今の状態を必ず渡す
            _owlIconPresenter.SetOwlTransform(_sentOwlTransform = modelTransform);
            _owlIconPresenter.SetOwlGuiding(_sentOwlGuiding = isLeading);
            return;
        }

        Transform model = modelTransform;
        if (model != _sentOwlTransform)
        {
            _sentOwlTransform = model;
            _owlIconPresenter.SetOwlTransform(model);
        }

        bool leading = isLeading;
        if (leading != _sentOwlGuiding)
        {
            _sentOwlGuiding = leading;
            _owlIconPresenter.SetOwlGuiding(leading);
        }
    }

    private void CreateBody()
    {
        _body = Instantiate(_bodyPrefab).transform;
        _body.name = "AIGuideBody";
        _body.localScale = Vector3.one * _scale;
        _body.SetPositionAndRotation(GetTargetPosition(), GetTargetRotation());
        _velocity = Vector3.zero;
    }

    // 付く位置(点線が出ている間は点線の先)へなめらかに動き、ふわふわ上下し、向きを変える
    private void Follow(float deltaTime)
    {
        bool isCarrying = _towerCarry != null && _towerCarry.isCarrying;
        bool hasLead = TryGetLeadPosition(out Vector3 leadPosition);
        _isLeading = hasLead && !isCarrying;   // タワーへ運ぶ間は、運ぶ方を優先する
        Vector3 target = _isLeading ? leadPosition : GetTargetPosition();
        if (!isCarrying && !_isLeading) target = ClampByObstacles(GetShoulderPosition(), target);   // プレイヤーから見て、物の向こうへは行かない(先を飛ぶ時は点線に沿って調べ済み)

        Vector3 current = _body.position;
        if ((target - current).sqrMagnitude > _teleportDistance * _teleportDistance)
        {
            current = target;
            _velocity = Vector3.zero;
        }
        else
        {
            current = MoveTowardsTarget(current, target, isCarrying, deltaTime);
        }

        _bobTime += deltaTime * _bobSpeed;
        Vector3 bob = Vector3.up * (Mathf.Sin(_bobTime * Mathf.PI * 2f) * _bobHeight);
        _body.position = current;
        _body.GetChild(0).localPosition = bob / Mathf.Max(0.01f, _scale);   // ふわふわは子(モデル)だけに付け、付いてくる動きと分ける

        Quaternion targetRotation = _isLeading ? GetFacePlayerRotation(current) : GetTargetRotation();
        _body.rotation = Quaternion.RotateTowards(_body.rotation, targetRotation, _turnSpeed * deltaTime);
    }

    // 今の位置から目標へ、遅れを付けて1フレーム分進めた位置(途中に物があれば、壁に沿って滑る)
    private Vector3 MoveTowardsTarget(Vector3 current, Vector3 target, bool isCarrying, float deltaTime)
    {
        // 運ぶ間はプレイヤーが速く動くので、遅れを小さくする
        float followTime = isCarrying ? _followTime * 0.2f : (_isLeading ? _leadFollowTime : _followTime);
        Vector3 next = followTime > 0f ? Vector3.SmoothDamp(current, target, ref _velocity, followTime, Mathf.Infinity, deltaTime) : target;
        if (isCarrying) return next;

        return SlideByObstacles(current, next);
    }

    // currentからnextへ動かす。物に当たったら、壁に向かう分の動きと勢いを消し、残りで壁に沿って滑る(角で2回まで)
    private Vector3 SlideByObstacles(Vector3 current, Vector3 next)
    {
        Vector3 move = next - current;
        for (int i = 0; i < _slideIterations; i++)
        {
            float length = move.magnitude;
            if (length < 0.001f) break;

            if (!TryCast(current, move / length, length, out float hitDistance, out Vector3 normal)) return current + move;

            float travel = Mathf.Max(0f, hitDistance - _castSkin);
            current += move / length * travel;
            move = Vector3.ProjectOnPlane(move * (1f - travel / length), normal);
            _velocity = Vector3.ProjectOnPlane(_velocity, normal);
        }
        return current;
    }

    // 点線に沿ってプレイヤーの先を飛ぶ時の目標。点線が出ていなければfalse
    // 点線の上でプレイヤーに一番近い所から、点線に沿って_leadDistance先(点線の残りが短ければ点線の終わり)
    private bool TryGetLeadPosition(out Vector3 position)
    {
        position = Vector3.zero;
        if (_scanGuide == null) return false;

        IReadOnlyList<Vector3> dots = _scanGuide.guideDots;
        if (dots.Count == 0) return false;

        // 点線の上でプレイヤーに一番近い所(どの区間の、どこか)
        Vector3 reference = transform.position;   // プレイヤーの体の中心(点線とだいたい同じ高さ)
        int nearestIndex = 0;
        Vector3 from = dots[0];
        float nearestSqr = (dots[0] - reference).sqrMagnitude;
        for (int i = 0; i < dots.Count - 1; i++)
        {
            Vector3 point = ClosestPointOnSegment(dots[i], dots[i + 1], reference);
            float sqr = (point - reference).sqrMagnitude;
            if (sqr >= nearestSqr) continue;

            nearestSqr = sqr;
            nearestIndex = i;
            from = point;
        }

        // プレイヤーから点線へ、そこから点線に沿って_leadDistance進める
        // 区切りごとに物が無いか調べ、当たったらその手前を目標にする(まっすぐ調べると、角を回る時に角の壁で引き戻されるため)
        Vector3 lift = Vector3.up * _leadHeight;
        position = from + lift;
        if (IsBlocked(GetShoulderPosition(), ref position)) return true;

        float remaining = _leadDistance;
        for (int i = nearestIndex + 1; i < dots.Count && remaining > 0f; i++)
        {
            float length = Vector3.Distance(from, dots[i]);
            Vector3 next = length >= remaining ? Vector3.MoveTowards(from, dots[i], remaining) : dots[i];
            remaining -= length;

            Vector3 start = from + lift;
            position = next + lift;
            if (IsBlocked(start, ref position)) return true;

            from = next;
        }
        return true;
    }

    // startからendの間に物があれば、endをその手前にしてtrueを返す
    private bool IsBlocked(Vector3 start, ref Vector3 end)
    {
        Vector3 clamped = ClampByObstacles(start, end);
        if (clamped == end) return false;

        end = clamped;
        return true;
    }

    private static Vector3 ClosestPointOnSegment(Vector3 start, Vector3 end, Vector3 point)
    {
        Vector3 segment = end - start;
        float sqrLength = segment.sqrMagnitude;
        if (sqrLength < 0.0001f) return start;

        float t = Mathf.Clamp01(Vector3.Dot(point - start, segment) / sqrLength);
        return start + segment * t;
    }

    // fromからtoへ体の大きさの球を動かし、物に当たったらその手前の位置を返す(当たらなければto)
    private Vector3 ClampByObstacles(Vector3 from, Vector3 to)
    {
        Vector3 delta = to - from;
        float distance = delta.magnitude;
        if (distance < 0.001f) return to;

        Vector3 direction = delta / distance;
        if (!TryCast(from, direction, distance, out float hitDistance, out _)) return to;

        return from + direction * Mathf.Max(0f, hitDistance - _castSkin);
    }

    // fromからdirectionへdistanceだけ体の大きさの球を動かし、一番近く当たった物までの距離と面の向きを返す(当たらなければfalse)
    // 始めから重なっている物は数えない(重なったまま動けなくなるのを防ぐ)。自分のプレイヤー・AIガイドの体は除く
    private bool TryCast(Vector3 from, Vector3 direction, float distance, out float hitDistance, out Vector3 normal)
    {
        int count = Physics.SphereCastNonAlloc(from, _bodyRadius, direction, _hits, distance, _blockMask, QueryTriggerInteraction.Ignore);
        hitDistance = distance;
        normal = Vector3.zero;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = _hits[i];
            if (hit.distance <= 0f || hit.distance >= hitDistance || IsOwnCollider(hit.collider)) continue;

            hitDistance = hit.distance;
            normal = hit.normal;
        }
        return normal != Vector3.zero;
    }

    private bool IsOwnCollider(Collider other)
    {
        Transform otherTransform = other.transform;
        return otherTransform.IsChildOf(transform) || (_body != null && otherTransform.IsChildOf(_body));
    }

    // プレイヤーの体の中心から、肩の上にいる時と同じ高さ。すり抜けを調べる時の、プレイヤー側の始点(自分の当たり判定の中なので当たらない)
    private Vector3 GetShoulderPosition()
    {
        return transform.position + Vector3.up * _offset.y;
    }

    // 体の位置からプレイヤーの肩の方を向く向き(水平のみ)
    private Quaternion GetFacePlayerRotation(Vector3 bodyPosition)
    {
        Vector3 toPlayer = GetShoulderPosition() - bodyPosition;
        toPlayer.y = 0f;
        if (toPlayer.sqrMagnitude < 0.0001f) return GetTargetRotation();

        return Quaternion.LookRotation(toPlayer, Vector3.up);
    }

    private Vector3 GetTargetPosition()
    {
        Vector3 feet = transform.position;
        if (_towerCarry != null && _towerCarry.isCarrying) return feet + _carryOffset;

        return feet + GetTargetRotation() * _offset;
    }

    // プレイヤーの体が向いている向き(カメラの向きではない)
    private Quaternion GetTargetRotation()
    {
        return Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
    }
}
