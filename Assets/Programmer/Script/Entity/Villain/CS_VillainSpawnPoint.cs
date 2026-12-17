using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;

/*
 * 悪人グループのスポーン位置
 * プランナーがフィールド(路地裏など、警察が巡回しないエリア)に配置する
 *
 * 制作者：　中出峻輔
 */

// ========================================
/*
 * メモ
 * ・グループのメンバーは、この位置を中心に半径groupRadiusの円周上に並べて生成される
 * ・生成されたグループが1人でも残っている間は使用中になり、次のグループは生成されない
 *   (使用中かどうかの管理はCS_VillainSpawnerが行う)
 * ・グループがいなくなる(全滅・犯罪完遂の逃走)と、しばらくリスポーンを待つ状態(isCoolingDown)になる
 *   待ち時間の開始と、待ち中でも生成してよいかの判断はCS_VillainSpawnerが行う
 * ・エリア(crimeArea)
 *   エリア分け(CS_CrimeAreaLayout)の扇形のうち、この位置が入るエリアの担当になる(ソロ。エリアの犯罪完遂ゲージを進める)
 *   → スポーン位置を動かすだけで担当が変わる。選ぶとSceneビューにエリア分けの扇形が出る
 * ・巡回
 *   巡回パターン(CS_VillainPatrolRoute + CSO_VillainPatrolPattern)があれば、悪人ごとにパターンのルートを回る
 *   (割り当て・動きはCS_VillainSpawner・CS_VillainPatrolが行う。CreatePatrolPathsは空を返す)
 *   パターンが無ければ、路地裏の両端を往復するルート(GetPatrolEnds)を全員で使う(CreatePatrolPaths)
 *   端で見回す時間(lookAroundTime)と、同じルートを回る人同士の間隔(patrolSpacing)は、この両端の往復で使う
 * ・路地裏の両端(GetPatrolEnds)
 *   路地裏の範囲(Patrol Area)の、
 *   長い方向の両端(端から patrolEndMargin 内側)を巡回の端とする
 *   → 路地裏の範囲が無い時は、この位置から前後(Z方向)に fallbackPatrolDistance 離れた2点
 *   → 端はNavMeshの上に合わせる(見つからない時はそのままの位置)
 *   Patrol Areaが空なら、親のNavMeshModifierVolume、無ければこの位置を真上から見て含む路地裏
 *   (BackAlleyのNavMeshModifierVolume)を探して使う
 *   出現点はField_Multi・Field_Solo1などに直接置き、路地裏(Field_Common)とは別のプレハブになるため
 * ・候補セット(spawnCluster)
 *   近くの複数のスポーン位置に同じ名前を付けると、1つの候補セットになる。エリアの悪人を生成する時、候補セットごとに、その中からランダムな1か所だけに湧く
 *   名前が空のスポーン位置は、必ず湧く(生成の仕方はCS_VillainSpawner。名前は路地プランナーで決めて、CSED_VillainPlannerImportで入れる)
 * ・Sceneビューで選択すると、生成範囲が赤い円、巡回パターンが無ければ路地裏の両端が黄色い線で表示される
 *   (巡回パターンは巡回エディタが表示する)
 */
// ========================================

public class CS_VillainSpawnPoint : MonoBehaviour
{
    private const float _navMeshSampleRadius = 2f;   // 巡回の端をNavMeshの上に合わせる時に探す半径(m)

    [SerializeField, Min(0f)]
    [Tooltip("グループのメンバーを並べる円の半径(m)")]
    private float _groupRadius = 1.5f;

    [SerializeField]
    [Tooltip("候補セットの名前。同じ名前のスポーン位置の中から、ランダムな1か所だけに湧く(空なら必ず湧く)")]
    private string _spawnCluster = "";

    [Header("巡回(巡回パターンが無い時)")]
    [SerializeField, Min(0f)]
    [Tooltip("巡回ルートの端に着いてから、グループ全員で見回す時間(秒)")]
    private float _lookAroundTime = 3f;

    [SerializeField, Min(0f)]
    [Tooltip("同じルートを回る人同士の間隔(m)")]
    private float _patrolSpacing = 2f;

    [Header("巡回ルートが無い時(路地裏の両端を往復)")]
    [SerializeField]
    [Tooltip("巡回する路地裏の範囲。空なら親、無ければこの位置を含む路地裏から探す")]
    private NavMeshModifierVolume _patrolArea;

    [SerializeField, Min(0f)]
    [Tooltip("路地裏の端から、どれだけ内側を巡回の端にするか(m)")]
    private float _patrolEndMargin = 1f;

    [SerializeField, Min(0f)]
    [Tooltip("路地裏の範囲が無い時に、この位置から前後へ巡回する距離(m)")]
    private float _fallbackPatrolDistance = 5f;

    private NavMeshModifierVolume _foundPatrolArea;   // 自動で探した路地裏の範囲(一度見つけたら使い回す)
    private bool _isOccupied;
    private float _cooldownEndTime;   // リスポーンの待ちが終わる時刻(Time.time)

    public float groupRadius => _groupRadius;
    public string spawnCluster => _spawnCluster;   // 候補セットの名前(空なら候補セットに入っていない)
    public float lookAroundTime => _lookAroundTime;
    public float patrolSpacing => _patrolSpacing;

    // グループが生成されていて、まだ残っているか
    public bool isOccupied
    {
        get => _isOccupied;
        set => _isOccupied = value;
    }

    // グループがいなくなった後、リスポーンを待っている間か
    public bool isCoolingDown => Time.time < _cooldownEndTime;
    public float cooldownEndTime => _cooldownEndTime;

    // 路地裏の範囲(Patrol Area。空なら自動で探したもの)。無ければnull。巡回エディタの「路地裏」基準の位置にも使う
    public NavMeshModifierVolume patrolArea
    {
        get
        {
            if (_patrolArea != null) return _patrolArea;
            if (_foundPatrolArea == null) _foundPatrolArea = FindPatrolArea();
            return _foundPatrolArea;
        }
    }

    // グループがいなくなったので、duration秒間リスポーンを待つ
    public void StartCooldown(float duration)
    {
        _cooldownEndTime = Time.time + duration;
    }

    // グループのi人目(0始まり)を置く位置を返す
    public Vector3 GetMemberPosition(int index, int memberCount)
    {
        float angle = 360f / memberCount * index;
        Vector3 offset = Quaternion.Euler(0f, angle, 0f) * Vector3.forward * _groupRadius;
        return transform.position + offset;
    }

    // 巡回パターン(CS_VillainPatrolRoute)。付いていなければnull
    public CS_VillainPatrolRoute patrolRoute => GetComponent<CS_VillainPatrolRoute>();

    // 担当のエリア(ソロ)。エリア分け(CS_CrimeAreaLayout)の扇形のうち、この位置が入るエリア
    // エリア分けが無い(マルチ)時は、親のCS_CrimeArea(無ければnull)
    public CS_CrimeArea crimeArea
    {
        get
        {
            CS_CrimeArea area = CS_CrimeAreaLayout.FindArea(transform.position);
            return area != null ? area : GetComponentInParent<CS_CrimeArea>();
        }
    }

    // 全員で往復する巡回ルートの形(グループが共有する)
    // 巡回パターンがあれば空(悪人ごとにパターンのルートを回る)。無ければ、路地裏の両端を往復するルート1本
    public List<CS_VillainPatrolPath> CreatePatrolPaths()
    {
        List<CS_VillainPatrolPath> paths = new List<CS_VillainPatrolPath>();
        CS_VillainPatrolRoute route = patrolRoute;
        if (route != null && route.hasPattern) return paths;

        GetPatrolEnds(out Vector3 endA, out Vector3 endB);
        paths.Add(new CS_VillainPatrolPath(new[] { endA, endB }));
        return paths;
    }

    // 路地裏の範囲の両端(NavMeshの上に合わせた位置)。巡回ルートが無い時に往復する
    public void GetPatrolEnds(out Vector3 endA, out Vector3 endB)
    {
        GetRawPatrolEnds(out endA, out endB);
        endA = SnapToNavMesh(endA);
        endB = SnapToNavMesh(endB);
    }

    // 路地裏の範囲の長い方向の両端(高さはこの位置に合わせる)
    private void GetRawPatrolEnds(out Vector3 endA, out Vector3 endB)
    {
        NavMeshModifierVolume area = patrolArea;
        if (area == null)
        {
            Vector3 forward = transform.forward;
            forward.y = 0f;
            forward = forward.sqrMagnitude > 0f ? forward.normalized : Vector3.forward;
            endA = transform.position + forward * _fallbackPatrolDistance;
            endB = transform.position - forward * _fallbackPatrolDistance;
            return;
        }

        // 範囲の中心と、X・Z方向の半分の長さ(ワールド座標。路地裏のScale・回転込み)
        Transform areaTransform = area.transform;
        Vector3 center = areaTransform.TransformPoint(area.center);
        Vector3 halfX = Flat(areaTransform.TransformVector(Vector3.right * area.size.x * 0.5f));
        Vector3 halfZ = Flat(areaTransform.TransformVector(Vector3.forward * area.size.z * 0.5f));
        Vector3 half = halfX.sqrMagnitude >= halfZ.sqrMagnitude ? halfX : halfZ;

        float length = Mathf.Max(0f, half.magnitude - _patrolEndMargin);
        Vector3 direction = half.sqrMagnitude > 0f ? half.normalized : Vector3.forward;
        center.y = transform.position.y;
        endA = center + direction * length;
        endB = center - direction * length;
    }

    // 親の路地裏、無ければこの位置を真上から見て含む路地裏のうち、高さが一番近いものを返す
    private NavMeshModifierVolume FindPatrolArea()
    {
        NavMeshModifierVolume parentArea = GetComponentInParent<NavMeshModifierVolume>();
        if (parentArea != null) return parentArea;

        NavMeshModifierVolume nearest = null;
        float nearestHeight = float.MaxValue;
        foreach (NavMeshModifierVolume area in FindObjectsByType<NavMeshModifierVolume>(FindObjectsSortMode.None))
        {
            Vector3 local = area.transform.InverseTransformPoint(transform.position) - area.center;
            if (Mathf.Abs(local.x) > area.size.x * 0.5f || Mathf.Abs(local.z) > area.size.z * 0.5f) continue;

            float height = Mathf.Abs(area.transform.TransformPoint(area.center).y - transform.position.y);
            if (height >= nearestHeight) continue;
            nearest = area;
            nearestHeight = height;
        }
        return nearest;
    }

    private static Vector3 Flat(Vector3 vector)
    {
        vector.y = 0f;
        return vector;
    }

    private static Vector3 SnapToNavMesh(Vector3 position)
    {
        return NavMesh.SamplePosition(position, out NavMeshHit hit, _navMeshSampleRadius, NavMesh.AllAreas) ? hit.position : position;
    }

    private void OnDrawGizmosSelected()
    {
#if UNITY_EDITOR
        // スポーン位置を選んだ時も、エリア分けの扇形を出す(複数選んでいる時は、最後に選んだ1つの分だけ描く)
        if (UnityEditor.Selection.activeGameObject == gameObject)
        {
            CS_CrimeAreaLayout layout = CS_CrimeAreaLayout.FindForEditor();
            if (layout != null) layout.DrawGizmos();
        }
#endif

        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, _groupRadius);

        // 巡回パターンがあれば巡回エディタが表示するので、無い時だけ路地裏の両端を表示する
        CS_VillainPatrolRoute route = patrolRoute;
        if (route != null && route.hasPattern) return;

        GetRawPatrolEnds(out Vector3 endA, out Vector3 endB);
        Gizmos.color = Color.yellow;
        Gizmos.DrawLine(endA, endB);
        Gizmos.DrawWireSphere(endA, 0.3f);
        Gizmos.DrawWireSphere(endB, 0.3f);
    }
}
