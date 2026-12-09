using Unity.Netcode;
using UnityEngine;

/*
 * 奇襲できる悪人を、ロックオンUI(CS_UILockOnModel)でロックオン表示するクラス
 * CS_PlayerAmbushに今奇襲できる悪人を問い合わせ、UI側のModelに対象を渡すだけ
 * UI側(Model/Presenter/View)はこのクラス・CS_Playerの存在を一切知らない
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・ロックオンUIは自分の画面にだけ出すため、自分(isLocalPlayer)のプレイヤーだけがModelを作ってBindする
 *   (UI側のPresenterがCS_UILockOnModel.localPlayerNumberと一致する番号だけを表示するため、
 *    Bindより先にSetLocalPlayerNumberで番号を登録する)
 * ・_searchInterval秒ごとにCS_PlayerAmbush.FindAmbushTarget()で、奇襲の条件(距離・気づかれていない・背後か上)が
 *   そろっている一番近い悪人を探し、その悪人をロックオンする。いなければロックオンを外す
 * ・マーカーの位置は悪人のTransformの位置 + UICanvas側Presenterの_worldOffset(既定は1m上)
 * ・オフライン(NetworkManagerが動いていない)のテストシーンでも単体で動く(自分のプレイヤー扱い、playerNumberは0)
 * ・探し直す間隔はTime.timeScaleの影響を受けない時間で数える(連続奇襲のスロー中も、表示が遅れないように)
 * ・奇襲を当てた瞬間(CS_PlayerAmbush.onAmbushHitTiming)は、待たずにすぐ探し直す(当てた悪人から、次の対象へすぐ移す)
 * ・ソロのオープニング(CS_PlayerOpening)では、SetOverrideTargetで決めた物(オープニング用の見た目だけの悪人)をロックオンする(探さない)
 *   それ以外のスタート時の演出の間(CS_Player.isPlayingIntro)は、ロックオンしない
 */
// ========================================

[RequireComponent(typeof(CS_Player))]
[RequireComponent(typeof(CS_PlayerAmbush))]
public class CS_PlayerLockOnUI : NetworkBehaviour
{
    [SerializeField][Min(0f)] private float _searchInterval = 0.1f;   // 奇襲できる悪人を探し直す間隔(秒)

    private CS_Player _player;
    private CS_PlayerAmbush _ambush;
    private CS_UILockOnModel _lockOnModel;
    private float _searchTimer;
    private Transform _overrideTarget;   // 探さずにロックオンする物(ソロのオープニング用。nullなら普段どおり探す)

    private void Awake()
    {
        _player = GetComponent<CS_Player>();
        _ambush = GetComponent<CS_PlayerAmbush>();
    }

    // オフライン(NetworkManagerが動いていない)のテストシーン用
    private void Start()
    {
        if (IsSpawned) return;
        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening) return;

        if (!_player.isLocalPlayer) return;   // NPCはロックオンUIに出さない

        BindLockOnUI();
    }

    public override void OnNetworkSpawn()
    {
        if (!_player.isLocalPlayer) return;   // NPCはホストでIsOwnerになるため、isLocalPlayerで判定する

        BindLockOnUI();
    }

    public override void OnNetworkDespawn()
    {
        UnbindLockOnUI();
    }

    public override void OnDestroy()
    {
        UnbindLockOnUI();
        base.OnDestroy();
    }

    private void OnEnable()
    {
        _ambush.onAmbushHitTiming += HandleAmbushHit;
    }

    private void OnDisable()
    {
        _ambush.onAmbushHitTiming -= HandleAmbushHit;
    }

    // 奇襲を当てた瞬間は、待たずにすぐ探し直す(当てた悪人は対象から外れているので、次の対象へ移る)
    private void HandleAmbushHit(CS_VillainHealth villain)
    {
        if (_lockOnModel == null) return;

        _searchTimer = _searchInterval;
        UpdateTarget();
    }

    private void Update()
    {
        if (_lockOnModel == null) return;

        _searchTimer -= Time.unscaledDeltaTime;
        if (_searchTimer > 0f) return;
        _searchTimer = _searchInterval;

        UpdateTarget();
    }

    // ロックオンUIのModelを作り、自分のplayerNumberで公開する
    private void BindLockOnUI()
    {
        // 自分の番号を先に登録しておく(Bindの通知を受けた時点でPresenterが自分の分だと判断できるように)
        CS_UILockOnModel.SetLocalPlayerNumber(_player.playerNumber);

        _lockOnModel = new CS_UILockOnModel();
        _lockOnModel.Bind(_player.playerNumber);
        _searchTimer = 0f;
    }

    private void UnbindLockOnUI()
    {
        if (_lockOnModel == null) return;

        _lockOnModel.Dispose();
        _lockOnModel = null;
    }

    // 探さずに、決めた物をロックオンする(nullで普段どおりに戻す)。CS_PlayerOpeningが使う
    public void SetOverrideTarget(Transform target)
    {
        _overrideTarget = target;
        if (_lockOnModel == null) return;

        _searchTimer = _searchInterval;
        UpdateTarget();
    }

    // 今奇襲できる悪人をロックオンする(いなければ外す)
    private void UpdateTarget()
    {
        if (_overrideTarget != null)
        {
            _lockOnModel.SetTarget(_overrideTarget);
            return;
        }

        // スタート時の演出(オープニング・螺旋)の間は、本物の悪人をロックオンしない(奇襲できないため)
        if (_player.isPlayingIntro)
        {
            _lockOnModel.ClearTarget();
            return;
        }

        CS_VillainHealth villain = _ambush.FindAmbushTarget();
        if (villain == null)
        {
            _lockOnModel.ClearTarget();
            return;
        }

        _lockOnModel.SetTarget(villain.transform);
    }
}
