using System.Collections.Generic;
using UnityEngine;

/*
 * スキャンで最寄りの悪人グループを感知した時に、そこへの道(空中の点線)を道案内UI(CS_UIScanGuideModel)へ渡すクラス
 * 出すかどうかを決め、経路(CS_ScanGuideRoute)を計算して点の位置をModelに渡す。UI側はこのクラス・CS_Playerの存在を一切知らない
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・仕様はIssue #566。感知はスキャンの「範囲内に悪人がいない時は、最寄りの悪人を感知する」(Issue #564)を使う
 * ・出す条件: CS_PlayerScanの見えている悪人グループに、範囲の外から見つけたもの(foundOutOfRange)がある間
 *   感知が切れる(見える時間が過ぎる)か、グループが全員倒されると消える。範囲内で感知した悪人には出さない
 *   行き先は、そのグループ(複数あれば全部の中)で一番近いメンバー
 * ・出さない時: SAで飛んでいる間と、飛び終わって着地するまで。動けない間(倒れている・スタン・タワーへ運ばれている・開始の演出)
 * ・_updateInterval秒ごとに、今の位置から経路を引き直す
 * ・自分の画面だけのもの。自分(isLocalPlayer)のプレイヤーだけで動き、通信はしない
 * ・SAポイントのつながりは、操作できるようになってから毎フレーム少しずつ調べる
 *   NavMeshの地域分け(1フレーム_buildMsPerFrameミリ秒まで)が終わってから、SAポイントを_preparePerFrame個ずつ
 *   調べ終わるまでは、SAポイント経由の道は出ない(歩く道か、歩いて近づける所までの道になる)
 * ・点の大きさ・色はUICanvas側(ScanGuide)のViewで決める
 * ・CS_PlayerScan・CS_PlayerHideはこのクラスを知らない(外してもスキャン・SAは動く)
 */
// ========================================

[RequireComponent(typeof(CS_Player))]
[RequireComponent(typeof(CS_PlayerScan))]
public class CS_PlayerScanGuide : MonoBehaviour
{
    [Header("道案内")]
    [SerializeField] private bool _showGuide = true;                       // 道案内を出すか
    [SerializeField][Min(0.1f)] private float _updateInterval = 0.5f;      // 経路を引き直す間隔(秒)

    [Header("点線")]
    [SerializeField][Min(1f)] private float _forwardLength = 30f;          // 自分の前方に出す長さ(m)
    [SerializeField][Min(0.2f)] private float _dotSpacing = 1f;            // 点の間隔(m)
    [SerializeField][Min(0f)] private float _heightFromGround = 0.9f;      // 地面からの高さ(m。プレイヤーの半分くらい)

    [Header("SAポイントの下調べ")]
    [SerializeField][Range(1, 32)] private int _preparePerFrame = 4;       // 1フレームで調べるSAポイントの数
    [SerializeField][Range(0.5f, 10f)] private float _buildMsPerFrame = 2f; // NavMeshの地域分けに、1フレームで使う時間(ミリ秒)

    private const float _landingTimeout = 5f;   // SAの後、この時間着地しなければ、着地を待つのをやめる(秒)

    private CS_Player _player;
    private CS_PlayerScan _scan;
    private CS_PlayerHide _hide;        // SA。付いていなければSAの間の判定をしない
    private Collider _collider;
    private CS_UIScanGuideModel _guideModel;
    private CS_ScanGuideNavRegions _regions;
    private CS_ScanGuideSAGraph _graph;
    private CS_ScanGuideRoute _route;
    private float _updateRemaining;     // 次に経路を引き直すまでの時間(秒)
    private float _landingRemaining;    // SAの後、着地を待つ残り時間(秒。0なら待っていない)

    private readonly List<Vector3> _dots = new List<Vector3>();   // Modelへ渡す点(使い回す)

    private void Awake()
    {
        _player = GetComponent<CS_Player>();
        _scan = GetComponent<CS_PlayerScan>();
        _hide = GetComponent<CS_PlayerHide>();
        _collider = GetComponent<Collider>();
    }

    private void OnDisable()
    {
        UnbindGuideUI();
    }

    private void Update()
    {
        if (!_player.isLocalPlayer)
        {
            UnbindGuideUI();   // NPC・他人のプレイヤーは道案内を出さない
            return;
        }

        if (_guideModel == null) BindGuideUI();
        if (!_showGuide)
        {
            HideGuide();
            return;
        }

        PrepareRoute();
        UpdateLandingWait(Time.deltaTime);

        if (_landingRemaining > 0f || !_player.canAct || !TryFindTarget(out Vector3 target))
        {
            HideGuide();
            return;
        }

        _updateRemaining -= Time.deltaTime;
        if (_updateRemaining > 0f) return;

        _updateRemaining = _updateInterval;
        _route.Build(GetFeetPosition(), target, _dotSpacing, _forwardLength, _heightFromGround, _dots);
        _guideModel.SetDots(_dots);
    }

    // 道案内UIのModelを作って公開する
    private void BindGuideUI()
    {
        _guideModel = new CS_UIScanGuideModel();
        _guideModel.Bind();
    }

    private void UnbindGuideUI()
    {
        if (_guideModel == null) return;

        _guideModel.Dispose();
        _guideModel = null;
    }

    // 経路の計算に使う物を最初に作り、SAポイントを少しずつ調べる
    private void PrepareRoute()
    {
        if (_route == null)
        {
            if (!_player.canAct) return;   // フィールドの用意ができてから作る

            _regions = new CS_ScanGuideNavRegions();
            _regions.BeginBuild();
            _graph = new CS_ScanGuideSAGraph(_regions);
            _route = new CS_ScanGuideRoute(_regions, _graph);
        }

        // 地域分けは数秒かかるので、毎フレーム少しずつ進める(出来るまでは、歩く道だけで案内する)
        if (!_regions.Step(_buildMsPerFrame * 0.001f)) return;

        _graph.Prepare(_preparePerFrame);
    }

    // SAで飛んでいる間と、その後着地するまでは、着地待ちにする
    private void UpdateLandingWait(float deltaTime)
    {
        if (_hide != null && _hide.isHiding)
        {
            _landingRemaining = _landingTimeout;
            return;
        }

        if (_landingRemaining <= 0f) return;

        _landingRemaining -= deltaTime;
        if (_player.isGrounded) _landingRemaining = 0f;
    }

    // 範囲の外から見つけた悪人グループのうち、一番近いメンバーの位置(無ければfalse)
    private bool TryFindTarget(out Vector3 target)
    {
        target = Vector3.zero;
        float nearestSqrDistance = float.MaxValue;
        Vector3 origin = transform.position;

        foreach (CS_PlayerScan.RevealedVillainGroup group in _scan.revealedVillainGroups)
        {
            if (!group.foundOutOfRange) continue;

            foreach (CS_VillainHealth member in group.members)
            {
                if (member == null) continue;

                float sqrDistance = (member.transform.position - origin).sqrMagnitude;
                if (sqrDistance >= nearestSqrDistance) continue;

                nearestSqrDistance = sqrDistance;
                target = member.transform.position;
            }
        }
        return nearestSqrDistance < float.MaxValue;
    }

    // 点線を消し、次に出す時はすぐ経路を引くようにする
    private void HideGuide()
    {
        _updateRemaining = 0f;
        _guideModel.Hide();
    }

    // 足元の位置(当たり判定の底)
    private Vector3 GetFeetPosition()
    {
        if (_collider == null) return transform.position;

        Bounds bounds = _collider.bounds;
        return new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
    }
}
