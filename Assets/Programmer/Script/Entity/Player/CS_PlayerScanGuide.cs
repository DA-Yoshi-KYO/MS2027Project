using System.Collections.Generic;
using UnityEngine;

/*
 * 一番近い悪人グループへの道(空中の点線)を、道案内UI(CS_UIScanGuideModel)へ渡すクラス
 * 出すかどうかを決め、経路(CS_ScanGuideRoute)を計算して点の位置をModelに渡す。UI側はこのクラス・CS_Playerの存在を一切知らない
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・仕様はIssue #566。出す条件はIssue #646の作業で変更(スキャンと関係なく、常に一番近い悪人グループへ出す)
 * ・行き先: 場にいる生きている悪人(逃走中は除く)のうち、一番近い悪人(=そのグループの一番近いメンバー)
 *   選び方はスキャンの「一番近い悪人」と同じ(CS_PlayerScan.FindNearestVillain)。スキャンしたかどうかは見ない
 * ・SAで飛んでいる間・動けない間(倒れている・スタン・タワーへ運ばれている・開始の演出)も消さない(タワーからの降下の間だけは消す)
 *   消えるのは、悪人が1人もいない時と、経路の計算の用意ができる前(最初に操作できるようになるまで)だけ
 * ・_updateInterval秒ごとに、今の位置から行き先を選び直して経路を引き直す(追っていたグループを倒したら、次に近いグループへ移る)
 * ・自分の画面だけのもの。自分(isLocalPlayer)のプレイヤーだけで動き、通信はしない
 * ・SAポイントのつながりは、操作できるようになってから毎フレーム少しずつ調べる
 *   NavMeshの地域分け(別スレッドで計算する)が終わってから、SAポイントを_preparePerFrame個ずつ
 *   調べ終わるまでは、SAポイント経由の道は出ない(歩く道か、歩いて近づける所までの道になる)
 * ・点の大きさ・色はUICanvas側(ScanGuide)のViewで決める
 * ・CS_PlayerScanはこのクラスを知らない(外してもスキャンは動く)
 * ・今の点線(引き直した時の全部の点)の位置はguideDotsで取れる(AIガイドが点線に沿って先を飛ぶのに使う。Issue #649)
 * ・画面に出すのは、点線の上でプレイヤーに一番近い所から、道に沿って_hideDistanceFromPlayerより先の点だけ
 *   毎フレーム調べるので、通り過ぎた点は引き直しを待たずにすぐ消える(点線がプレイヤーに重ならないようにするため)
 * ・ソロでタワーの屋上から降下する時(CS_TowerDescentController)
 *   降下待ちで屋上にいる間は、悪人ではなく、今の降下用SAポイントのSAのボタンの位置(markerTransform)へ、空中をまっすぐの点線を出す
 *   SAのボタンを押してから着地するまで(CS_PlayerTowerDescentFlight.isDescending)は出さない。着地したら悪人への点線に戻る
 */
// ========================================

[RequireComponent(typeof(CS_Player))]
public class CS_PlayerScanGuide : MonoBehaviour
{
    [Header("道案内")]
    [SerializeField] private bool _showGuide = true;                       // 道案内を出すか
    [SerializeField][Min(0.1f)] private float _updateInterval = 0.5f;      // 経路を引き直す間隔(秒)

    [Header("点線")]
    [SerializeField][Min(1f)] private float _forwardLength = 30f;          // 自分の前方に出す長さ(m)
    [SerializeField][Min(0.2f)] private float _dotSpacing = 1f;            // 点の間隔(m)
    [SerializeField][Min(0f)] private float _heightFromGround = 0.9f;      // 地面からの高さ(m。プレイヤーの半分くらい)
    [SerializeField][Min(0f)] private float _hideDistanceFromPlayer = 3f;  // プレイヤーから道に沿ってこれより近い点・通り過ぎた点は出さない(m)

    [Header("SAポイントの下調べ")]
    [SerializeField][Range(1, 32)] private int _preparePerFrame = 4;       // 1フレームで調べるSAポイントの数

    private CS_Player _player;
    private Collider _collider;
    private CS_UIScanGuideModel _guideModel;
    private CS_ScanGuideNavRegions _regions;
    private CS_ScanGuideSAGraph _graph;
    private CS_ScanGuideRoute _route;
    private CS_PlayerTowerDescentFlight _descentFlight;   // タワーからの降下(付いていなければ見ない)
    private float _updateRemaining;     // 次に経路を引き直すまでの時間(秒)

    private readonly List<Vector3> _dots = new List<Vector3>();        // 引き直した点線の全部の点(使い回す)
    private readonly List<Vector3> _shownDots = new List<Vector3>();   // そのうち、Modelへ渡す(画面に出す)点(使い回す)
    private int _shownFirstIndex = -1;  // 画面に出している最初の点の番号(_dotsの中。-1は未設定)

    public IReadOnlyList<Vector3> guideDots => _dots;   // 今の点線の全部の点の位置(ワールド。自分のプレイヤーから行き先へ順に並ぶ。消えている時は空。通り過ぎた点も含む)

    private void Awake()
    {
        _player = GetComponent<CS_Player>();
        _collider = GetComponent<Collider>();
        _descentFlight = GetComponent<CS_PlayerTowerDescentFlight>();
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
        if (_route == null || (_descentFlight != null && _descentFlight.isDescending))
        {
            HideGuide();   // 経路の計算の用意ができるまでは出せない。タワーからの降下の間(助走から着地まで)は出さない
            return;
        }

        _updateRemaining -= Time.deltaTime;
        if (_updateRemaining <= 0f)
        {
            _updateRemaining = _updateInterval;
            if (!RebuildRoute())
            {
                HideGuide();   // 悪人が1人もいない
                return;
            }
            _shownFirstIndex = -1;   // 点線が変わったので、出す点を必ず渡し直す
        }

        ShowDotsAhead();
    }

    // 今の位置から行き先への点線を引き直す。行き先が無ければfalse
    private bool RebuildRoute()
    {
        // タワーの屋上で降下待ちの間は、降下のSAのボタンへ案内する
        CS_TowerDescentController descent = CS_TowerDescentController.instance;
        if (descent != null && descent.isWaitingOnRoof)
        {
            _route.BuildStraight(GetFeetPosition(), descent.currentPoint.markerTransform.position, _dotSpacing, _forwardLength, _heightFromGround, _dots);
            return true;
        }

        CS_VillainHealth target = CS_PlayerScan.FindNearestVillain(transform.position);
        if (target == null) return false;

        _route.Build(GetFeetPosition(), target.transform.position, _dotSpacing, _forwardLength, _heightFromGround, _dots);
        return true;
    }

    // プレイヤーより先の点だけを画面に出す(出す点が変わった時だけModelへ渡す)
    private void ShowDotsAhead()
    {
        int first = FindFirstDotAhead();
        if (first == _shownFirstIndex) return;

        _shownFirstIndex = first;
        _shownDots.Clear();
        for (int i = first; i < _dots.Count; i++) _shownDots.Add(_dots[i]);

        if (_shownDots.Count == 0) _guideModel.Hide();
        else _guideModel.SetDots(_shownDots);
    }

    // 点線の上でプレイヤーに一番近い所から、道に沿って_hideDistanceFromPlayer以上先にある最初の点の番号(無ければ点の数)
    private int FindFirstDotAhead()
    {
        if (_dots.Count == 0) return 0;

        // 点線の上でプレイヤーに一番近い所が、最初の点から道に沿って何m先か
        // 最初の区間だけは、最初の点より手前(マイナス)も数える(引き直した直後は、プレイヤーが最初の点より手前にいるため)
        Vector3 reference = transform.position;   // プレイヤーの体の中心(点線とだいたい同じ高さ)
        float nearestAlong = -Vector3.Distance(reference, _dots[0]);
        float nearestSqr = float.MaxValue;
        float walked = 0f;
        for (int i = 0; i < _dots.Count - 1; i++)
        {
            Vector3 a = _dots[i];
            Vector3 ab = _dots[i + 1] - a;
            float length = ab.magnitude;
            if (length <= Mathf.Epsilon) continue;

            float t = Vector3.Dot(reference - a, ab) / (length * length);
            t = i == 0 ? Mathf.Min(t, 1f) : Mathf.Clamp01(t);
            float sqr = (a + ab * t - reference).sqrMagnitude;
            if (sqr < nearestSqr)
            {
                nearestSqr = sqr;
                nearestAlong = walked + length * t;
            }
            walked += length;
        }

        // そこから_hideDistanceFromPlayer以上先の、最初の点
        float threshold = nearestAlong + _hideDistanceFromPlayer;
        float along = 0f;
        for (int i = 0; i < _dots.Count; i++)
        {
            if (i > 0) along += Vector3.Distance(_dots[i - 1], _dots[i]);
            if (along >= threshold) return i;
        }
        return _dots.Count;
    }

    // 道案内UIのModelを作って公開する
    private void BindGuideUI()
    {
        _guideModel = new CS_UIScanGuideModel();
        _guideModel.Bind();
    }

    private void UnbindGuideUI()
    {
        _dots.Clear();
        _shownDots.Clear();
        _shownFirstIndex = -1;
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

        // 地域分けは時間がかかるので、別スレッドで計算する(出来るまでは、歩く道だけで案内する)
        if (!_regions.CheckReady()) return;

        _graph.Prepare(_preparePerFrame);
    }

    // 点線を消し、次に出す時はすぐ経路を引くようにする
    private void HideGuide()
    {
        _updateRemaining = 0f;
        _dots.Clear();
        _shownDots.Clear();
        _shownFirstIndex = -1;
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
