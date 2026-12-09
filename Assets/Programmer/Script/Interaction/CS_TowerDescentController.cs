using System;
using System.Collections.Generic;
using UnityEngine;

/*
 * ソロで、タワーの屋上から攻略エリアへのSAでの降下を管理するクラス
 * ゲーム開始時と、エリアを攻略した後(次のエリアが始まった時)に、今攻略するエリアの降下用SAポイントだけを有効にする
 * 仕様はConfluence「ゲームループ」の「スタート時の演出(ソロ)」。Issue #647
 *
 * 制作者：　秋野翔太
 */

// ========================================
/*
 * メモ
 * ・置き方(プランナー): ソロのフィールド(Field_Solo1)に1つ置き、子に降下用SAポイント(CS_TowerDescentSAPoint)を置く
 *   _points が空なら、子にある降下用SAポイントを全部使う
 *   _barrier は屋上の端に置く透明の当たり判定(見た目の無いBoxColliderなど)。歩いて落ちられないようにする
 *   (SAで飛んでいる間はプレイヤーの当たり判定が切れるので、降下はこの壁に邪魔されない)
 * ・流れ
 *   1. ゲーム開始時・次のエリアが始まった時(CS_SoloAreaProgression.onAreaChanged)に、そのエリアの降下用SAポイントを降下待ちにする
 *      降下待ちの間、カメラの水平の向きと「プレイヤーから着地点への水平の向き」の差が_facingAngle(度)以内の時だけ、SAポイントを有効にする
 *      (エリアの方を向いた時だけSAのボタンが出る)。ボタンは各SAポイントの_markerPoint(屋上の端からエリアの方へ出た、目線の高さの空中)に出る
 *      SAできる範囲の箱は屋上全体を覆っているので、屋上のどこからでも飛べる
 *   2. 自分のプレイヤーが、そのSAポイントの着地点の_landRadius(m)以内に着いたら着地(降下済み)。SAポイントを無効にし、onLandedを出す
 *      軌道に沿って飛んでいる間(CS_PlayerTowerDescentFlight.isFlying)は判定しない(飛び終わると着地点にいるので、そこで着地になる)
 *      屋上から_fallHeight(m)以上下にいる時も着地とみなす(何かの理由で落ちた時に、降下待ちのまま止まらないように)
 *      どちらも、降下待ちになってからプレイヤーが一度屋上に来た後だけ判定する(エリア攻略の直後は、タワーへ運ばれる(CS_PlayerTowerCarry)まで下のエリアにいるため)
 *   3. 全エリアが決着したら(次のエリアが無い)、全部無効にする
 *   そのエリアの降下用SAポイントが無い時は、降下待ちにしない
 * ・エリアの制限時間は「降下して着地してから」数え始める仕様(Issue #647)
 *   制限時間はCS_SoloAreaProgression(悪人側)が数えていて、isDescentPending の間は数えない(そちらがこのクラスを見ている)
 * ・マルチではソロのフィールドが無効なので、このクラスは動かない
 */
// ========================================

public class CS_TowerDescentController : MonoBehaviour
{
    [SerializeField] private List<CS_TowerDescentSAPoint> _points = new List<CS_TowerDescentSAPoint>();   // 降下用SAポイント(空なら子から集める)
    [SerializeField] private GameObject _barrier;                      // 屋上の端の透明の当たり判定(歩いて落ちられないようにする)
    [SerializeField][Min(0.5f)] private float _landRadius = 3f;       // 着地点からこの距離(m)以内に来たら着地とみなす
    [SerializeField][Min(1f)] private float _fallHeight = 30f;        // 屋上からこの高さ(m)以上下にいたら、着地とみなす(落ちた時の保険)
    [SerializeField][Range(1f, 180f)] private float _facingAngle = 45f;   // カメラの向きと着地点への向きの差がこの角度(度。左右それぞれ)以内なら、降下できる

    private static CS_TowerDescentController _instance;

    private CS_SoloAreaProgression _progression;
    private CS_TowerDescentSAPoint _current;   // 今の降下待ちの降下用SAポイント(降下待ちでなければnull)
    private CS_Player _localPlayer;
    private bool _hasReachedRoof;              // 降下待ちになってから、プレイヤーが屋上に来たか(エリア攻略の直後は、タワーへ運ばれるまで下のエリアにいるため)
    private float _nextFindTime;

    public static CS_TowerDescentController instance => _instance;
    public bool isDescentPending => _current != null;              // 降下して着地するのを待っている間か(この間はエリアの制限時間を数えない)
    public CS_TowerDescentSAPoint currentPoint => _current;         // 今の降下待ちの降下用SAポイント(降下待ちでなければnull)
    public bool isWaitingOnRoof => _current != null && _hasReachedRoof;   // 降下待ちで、プレイヤーが屋上に来ているか(道案内の点線をSAのボタンへ向ける)
    public event Action<CS_CrimeArea> onDescentStarted;             // 降下待ちが始まった時(そのエリア)
    public event Action<CS_CrimeArea> onLanded;                     // 降下して着地した時(そのエリア)

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        _instance = null;
    }

    private void Awake()
    {
        _instance = this;
        if (_points.Count == 0) GetComponentsInChildren(true, _points);
        CS_Player.onLocalPlayerSet += HandleLocalPlayerSet;
    }

    private void OnDestroy()
    {
        if (_instance == this) _instance = null;
        CS_Player.onLocalPlayerSet -= HandleLocalPlayerSet;
        if (_progression != null) _progression.onAreaChanged -= HandleAreaChanged;
    }

    private void Start()
    {
        _progression = CS_SoloAreaProgression.instance;
        if (_progression == null) return;   // ソロのエリア進行が無い(マルチ・テストシーン)

        _progression.onAreaChanged += HandleAreaChanged;
        BeginDescent(_progression.currentArea);   // ゲーム開始時も降下する
    }

    private void Update()
    {
        if (_current == null) return;
        if (CS_GameStartGate.isHeld) return;   // ゲームが始まるまで(オープニングで地上へ移す間)は判定しない(落ちたとみなして着地にしないように)
        if (_localPlayer == null && Time.unscaledTime >= _nextFindTime) FindLocalPlayer();
        if (_localPlayer == null || !_localPlayer.isLocalPlayer) return;

        Vector3 position = _localPlayer.transform.position;
        float roofY = _current.transform.position.y;   // 降下用SAポイントは屋上の高さに置いてある(強調UIの位置は屋上より少し上の空中なので使わない)

        // 一度屋上に来てから判定する(エリア攻略の直後は、タワーへ運ばれるまで下のエリアにいるので、そこで着地とみなさないように)
        if (!_hasReachedRoof) _hasReachedRoof = position.y >= roofY - 5f;
        if (!_hasReachedRoof) return;
        if (IsFlyingDown()) return;   // 助走・軌道に沿って飛んでいる間は判定しない(着いた後に、着地点にいるかで着地にする)

        bool isAtLanding = (position - _current.standPosition).sqrMagnitude <= _landRadius * _landRadius && !_localPlayer.isHiding;
        bool hasFallen = position.y < roofY - _fallHeight && !_localPlayer.isHiding;
        if (isAtLanding || hasFallen)
        {
            Land();
            return;
        }

        UpdateFacing(position);
    }

    // エリアの方を向いている時だけ降下用SAポイントを有効にする
    private void UpdateFacing(Vector3 playerPosition)
    {
        if (_localPlayer.isHiding) return;   // 降下中(SAで飛んでいる間)は切り替えない

        Camera viewCamera = _localPlayer.playerCamera;
        if (viewCamera == null) return;

        Vector3 cameraForward = Vector3.ProjectOnPlane(viewCamera.transform.forward, Vector3.up);
        Vector3 toLanding = Vector3.ProjectOnPlane(_current.standPosition - playerPosition, Vector3.up);
        bool isFacing = cameraForward.sqrMagnitude > 0.0001f && toLanding.sqrMagnitude > 0.0001f
            && Vector3.Angle(cameraForward, toLanding) <= _facingAngle;

        _current.enabled = isFacing;
    }

    // 自分のプレイヤーが、降下の助走・軌道に沿って飛んでいる間か(CS_PlayerTowerDescentFlight)
    private bool IsFlyingDown()
    {
        return _localPlayer.TryGetComponent(out CS_PlayerTowerDescentFlight flight) && flight.isDescending;
    }

    private void HandleLocalPlayerSet(CS_Player player)
    {
        _localPlayer = player;
    }

    // 自分のプレイヤーを探す(onLocalPlayerSetをこのクラスより先に出された時のため。1秒おき)
    private void FindLocalPlayer()
    {
        _nextFindTime = Time.unscaledTime + 1f;
        foreach (CS_Player player in FindObjectsByType<CS_Player>(FindObjectsSortMode.None))
        {
            if (player.isLocalPlayer) _localPlayer = player;
        }
    }

    // 次のエリアが始まった時(nextがnullなら全エリアが決着した)
    private void HandleAreaChanged(CS_CrimeArea next)
    {
        BeginDescent(next);
    }

    // areaの降下用SAポイントを降下待ちにする(無ければ降下待ちにしない)
    // ここでは全部無効にしておき、エリアの方を向いた時にUpdateFacingで有効にする
    private void BeginDescent(CS_CrimeArea area)
    {
        _current = null;
        _hasReachedRoof = false;
        foreach (CS_TowerDescentSAPoint point in _points)
        {
            if (point == null) continue;

            bool isCurrent = area != null && point.area == area && _current == null;
            point.enabled = false;
            if (isCurrent) _current = point;
        }

        if (_current != null) onDescentStarted?.Invoke(area);
    }

    // 降下して着地した: 降下用SAポイントを無効にし、知らせる
    private void Land()
    {
        CS_TowerDescentSAPoint landed = _current;
        _current = null;
        landed.enabled = false;
        onLanded?.Invoke(landed.area);
    }
}
