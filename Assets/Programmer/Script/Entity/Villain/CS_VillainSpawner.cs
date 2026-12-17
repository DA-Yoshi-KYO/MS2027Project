using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

/*
 * 悪人をグループ単位でフィールドに生成するクラス
 * フィールド上のグループ数が「プレイヤーの数 + 追加グループ数」を下回らないように維持し、
 * 時間経過でもグループを追加する
 *
 * 制作者：　中出峻輔
 */

// ========================================
/*
 * メモ
 * ・生成の権威はサーバーのみが持つ
 *   オンライン: サーバー/ホスト以外は何もしない(生成したNetworkObjectが同期されてくる)
 *   オフライン(NetworkManagerが動いていないテストシーン): その場で生成する
 * ・スポーン位置はシーン上の有効なCS_VillainSpawnPointを起動時に1回だけ取得する
 *   出現点は遊び方ごとのプレハブ(Field_Multi・Field_Solo1など)に直接置いてあり、
 *   選ばれた遊び方のものだけが有効になっている(CS_GameModeSwitcher)ので、全部使えばよい
 *   使用中(グループが残っている)のスポーン位置には生成しない
 * ・同時にいるグループ数
 *   次の2つの多い方を保つ(倒された・犯罪を完遂して逃げた分は補充する)
 *     1. プレイヤーの数(NPCを含む) + extraGroupCount
 *     2. 湧ける場所の数 × 今の経過時間の段階の spawnPercent(%)を四捨五入した数(データ表「スポーン数」)
 *   湧ける場所が足りなければ、生成できる分だけになる
 * ・ゲームの経過時間による変化(timeScaling)
 *   設定されていれば、生成時の経過時間の段階で、1グループの人数・HP・犯罪完遂時間・攻撃力を決める
 *   (HPなどは生成する悪人のCS_VillainStatsに、Spawnより前に設定する)
 *   段階が変わったら、既にフィールドにいる悪人のHP上限・犯罪完遂時間・攻撃力も変える(グループの人数は変えない)
 *   HP上限が増えた分は現在HPも増やす(受けたダメージはそのまま残る)
 *   経過時間はCS_TimerController(ゲームのタイマー)から取る。シーンに無ければ、スポナーの起動からの時間を使う
 * ・timeScalingが未設定なら、1グループの人数は minMembers ～ maxMembers 人(両端を含む)からランダム
 *   各メンバーの種類は villainPrefabs からランダムに選ぶ
 * ・グループのうち同時に攻撃してくるのは maxAttackersPerGroup 人まで(残りは様子見。CS_VillainGroup参照)
 * ・スポーン位置のグループは、メンバー全員がスポーン位置の巡回ルートを往復する(CS_VillainGroup・CS_VillainPatrol)
 *   メンバーは、自分に割り当てられるルートの今の進み具合の位置に生成する(足元の高さはNavMeshに合わせる)
 *   ランダムイベントのグループ(スポーン位置が無い)は巡回しない
 * ・グループのメンバーが全員いなくなったら(撃退・逃走でDestroyされたら)、そのスポーン位置は空く
 * ・グループがいなくなった(全員撃退された、または犯罪を完遂して逃走した)位置には、respawnCooldown 秒間リスポーンしない
 *   ただし同時にいるグループ数を保てない場合は、待ち中の位置にも生成する(グループ数を優先する)
 *   (待ち中の位置からは、待ちが早く終わる位置を選ぶ)
 * ・ソロのエリア制(CS_SoloAreaProgressionがある時)
 *   今のエリアのスポーン位置だけを使い、エリアごとに最初に1回だけ生成する(倒された悪人は補充しない = 倒しきれる)
 *   完遂ゲージも今のエリアだけ進める
 *   今のエリアの悪人グループが全員いなくなったら(エリアの犯罪が完遂していなければ)、次のエリアへ進める(AdvanceArea)
 *   スポーン位置のつながり(chainSoloSpawn): 次のグループは、直前に湧いたグループから chainSpawnDistance m 以内のスポーン位置から選ぶ
 *   (無ければ、既に湧いたどれかのグループから chainSpawnDistance m 以内。それも無ければどこでも)
 *   → 湧いたグループが鎖のようにつながり、1グループ倒すと次のグループがスキャンの範囲にいやすくなる
 *   マルチ(CS_SoloAreaProgressionが無い)は今まで通り
 * ・候補セット(_useSpawnClusters。ソロのエリア制の時)
 *   エリアの最初の生成では、上の「同時にいるグループ数」の代わりに、スポーン位置の候補セット(CS_VillainSpawnPoint.spawnCluster)で湧く場所を決める
 *   候補セットごとに、その中からランダムな1か所(使用中・リスポーン待ちでない所)に湧かせる。候補セットに入っていないスポーン位置には、必ず湧かせる
 *   → 湧く数 = 候補セットの数 + 候補セットに入っていないスポーン位置の数(場所ごとのバランスを保ちつつ、沸き数を調節する)
 *   候補セットは路地プランナーで決めて、CSED_VillainPlannerImportでスポーン位置に入れる
 * ・ランダムイベント(大量発生)用に、スポーン位置を使わずにグループを生成する SpawnEventGroup がある
 *   イベントのグループは通常のグループ数に数えず、犯罪も進めない(時間経過の段階の反映は通常と同じ)
 * ・エリアの犯罪完遂ゲージ(ソロ。スポーン位置の親のCS_CrimeArea)
 *   毎フレーム、エリアごとに「エリアで生き残っている悪人グループ数 × 特殊倍率(ランダムイベント)」× 経過時間をゲージに足す
 *   エリアの担当のグループは、グループごとの犯罪完遂(完遂時間・スポーン位置の犯罪完遂ゲージ)を使わない
 *   ランダムイベントで生成したグループ(スポーン位置が無い)は数えない
 * ・グループ単位の犯罪の進行は、生成したCS_VillainGroupのTickを毎フレーム呼んで進める
 *   進行度はスポーン位置の犯罪完遂ゲージ(CS_VillainCrimeGauge)にも毎フレーム渡す(付いていなければ何もしない)
 * ・スポーン位置にグループがいる間は、路地裏の入り口に煙を出す(CS_VillainAreaSmoke。付いていなければ何もしない)
 * ・スポーン位置に巡回パターン(CS_VillainPatrolRoute)があれば、湧く人数はパターンの人数(先頭 + 付いてくる人)まで
 *   犯罪実行役 → 先頭 → 付いてくる人の順(CSO_VillainPatrolPattern.GetSlot)に生成する
 *   犯罪実行役は実行役の位置で犯罪モーションをし続け(CS_VillainPatrol.SetExecutor)、巡回役はルートごとの組(CS_VillainPatrolCrew)に入れる
 *   先頭はポイント1にルートの最初の向きで、付いてくる人はポイント1からルートを逆にたどった隊列の位置に、そこの進む向きで生成する
 * ・生成する悪人のプレハブはNetworkPrefabsList(DefaultNetworkPrefabs)に登録し、CS_VillainCrimeを付けておくこと
 */
// ========================================

public class CS_VillainSpawner : MonoBehaviour
{
    private const float _checkInterval = 0.5f;   // グループ数を確認する間隔(秒)
    private const float _navMeshSampleRadius = 2f;   // イベントの生成位置の近くでNavMeshを探す半径(m)
    private const float _bodyCenterHeight = 1f;      // 足元から悪人の体の中心(transform.position)までの高さ(m)

    [Header("生成する悪人")]
    [SerializeField]
    [Tooltip("生成する悪人の種類。メンバーごとにランダムで選ばれる")]
    private NetworkObject[] _villainPrefabs;

    [Header("時間経過による変化")]
    [SerializeField]
    [Tooltip("経過時間ごとの人数・HP・犯罪完遂時間(DB_VillainTimeScaling)。未設定なら下の最少・最多人数を使う")]
    private CSO_VillainTimeScaling _timeScaling;

    [Header("グループ")]
    [SerializeField, Min(1)]
    [Tooltip("1グループの最少人数(Time Scalingが未設定の時だけ使う)")]
    private int _minMembers = 5;

    [SerializeField, Min(1)]
    [Tooltip("1グループの最多人数(Time Scalingが未設定の時だけ使う)")]
    private int _maxMembers = 6;

    [SerializeField, Min(1)]
    [Tooltip("グループのうち、同時に攻撃してくる人数。残りのメンバーは距離を取って様子を見る")]
    private int _maxAttackersPerGroup = 2;

    [SerializeField, Min(0)]
    [Tooltip("プレイヤーの数に加えて、常に存在させるグループ数")]
    private int _extraGroupCount = 1;

    [SerializeField, Min(0f)]
    [Tooltip("グループがいなくなった(全滅・犯罪完遂)位置に、次のグループを生成しない時間(秒)。同時にいるグループ数を保てない場合は例外")]
    private float _respawnCooldown = 20f;

    [Header("ソロ: 候補セット")]
    [SerializeField]
    [Tooltip("ソロのエリアで、スポーン位置の候補セットごとにランダムな1か所、候補セットに入っていない位置には必ず湧かせるか(オフなら、湧ける場所の数 × スポーン数(%)だけ湧かせる)")]
    private bool _useSpawnClusters = true;

    [Header("ソロ: グループのつながり")]
    [SerializeField]
    [Tooltip("ソロのエリアで、次のグループを直前に湧いたグループの近くに湧かせるか(1グループ倒すと、次のグループがスキャンの範囲にいやすくなる)")]
    private bool _chainSoloSpawn = true;

    [SerializeField, Min(0f)]
    [Tooltip("つなげて湧かせる時の、前のグループのスポーン位置からの距離の上限(m。水平。スキャンの範囲より少し短く)")]
    private float _chainSpawnDistance = 55f;

    [Header("SE")]
    [SerializeField]
    [Tooltip("悪人が出現した時のSE(VillainSpawn)を鳴らすか(保留で既定オフ)")]
    private bool _playSpawnSe = false;

    [Header("オフライン用")]
    [SerializeField, Min(1)]
    [Tooltip("NetworkManagerが動いていないテストシーンで、プレイヤーがまだ出現していない間に想定するプレイヤーの数")]
    private int _offlinePlayerCount = 1;

    [SerializeField, Min(0f)]
    [Tooltip("テスト用: 0より大きければ、犯罪完遂までの時間をこの秒数にする(SoundTestなどで逃走をすぐ確かめる用。オンラインでは効かない)")]
    private float _testCrimeCompleteTime = 0f;

    private CS_VillainSpawnPoint[] _spawnPoints;
    private readonly List<CS_CrimeArea> _crimeAreas = new List<CS_CrimeArea>();   // スポーン位置の担当のエリア(ソロ)
    private readonly List<CS_VillainGroup> _groups = new List<CS_VillainGroup>();
    private readonly List<CS_VillainGroup> _eventGroups = new List<CS_VillainGroup>();   // ランダムイベントで生成したグループ
    private float _checkTimer;
    private bool _isRunning;
    private bool _hasWarnedNoPoint;   // 空きポイント不足の警告を毎回出さないためのフラグ
    private CS_TimerController _timer;   // ゲームのタイマー(経過時間の取得用)。テストシーンなどで無ければnull
    private float _startTime;            // スポナーが動き始めた時刻(タイマーが無い時の経過時間に使う)
    private CSO_VillainTimeScaling.Stage _currentStage;   // 今の経過時間の段階(変わったら既にいる悪人にも反映する)
    private CS_SoloAreaProgression _progression;   // ソロのエリアの攻略順(マルチはnull)
    private CS_CrimeArea _filledArea;              // ソロで、最初の生成を済ませたエリア(エリアごとに1回だけ生成する)
    private CS_VillainSpawnPoint _lastChainPoint;  // ソロで、直前にグループを湧かせたスポーン位置(つなげて湧かせる時の基準)
    private readonly Dictionary<CS_CrimeArea, int> _spawnedCounts = new Dictionary<CS_CrimeArea, int>();   // ソロで、エリアごとに出した悪人の数

    public int groupCount => _groups.Count;

    // このマシンが生成の権威を持つか(オフライン、またはサーバー/ホスト)
    private static bool hasAuthority =>
        NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening || NetworkManager.Singleton.IsServer;

    // 同時に存在させるグループ数(「プレイヤーの数 + 追加グループ数」と「湧ける場所の数 × スポーン数(%)」の多い方)
    private int requiredGroupCount => Mathf.Max(GetPlayerCount() + _extraGroupCount, GetPercentGroupCount());

    private void Start()
    {
        // クライアントはサーバーが生成したものが同期されてくるのを待つだけでよい
        if (!hasAuthority) return;

        if (!HasValidPrefabs()) return;

        // シーンの有効なスポーン位置を全部使う
        _spawnPoints = FindObjectsByType<CS_VillainSpawnPoint>(FindObjectsSortMode.None);
        if (_spawnPoints.Length == 0)
        {
            Debug.LogError("CS_VillainSpawner: 使えるCS_VillainSpawnPointがありません", this);
            return;
        }

        // スポーン位置の担当のエリア(ソロ。親のCS_CrimeArea)を集める
        foreach (CS_VillainSpawnPoint point in _spawnPoints)
        {
            CS_CrimeArea area = point.crimeArea;
            if (area != null && !_crimeAreas.Contains(area)) _crimeAreas.Add(area);
        }

        _progression = CS_SoloAreaProgression.instance;
        _timer = FindAnyObjectByType<CS_TimerController>();
        _startTime = Time.time;

        _isRunning = true;
        FillRequiredGroups();
    }

    private void Update()
    {
        if (!_isRunning) return;
        if (CS_GameStartGate.isHeld) return;   // ゲームが始まるまで(オープニングの間)は、犯罪も出現も進めない

        // 犯罪の進行は毎フレーム行う
        TickCrimeAreas(Time.deltaTime);
        foreach (CS_VillainGroup group in _groups)
        {
            group.Tick(Time.deltaTime);

            // グループの進行度を、スポーン位置の犯罪完遂ゲージへ渡す(完遂したらゲージは消す)
            // エリアの担当(ソロ)はグループごとのゲージを出さない(エリアの完遂率に置き換えたため)
            SetGauge(group.spawnPoint, group.crimeProgress, !group.usesAreaCrime && !group.isCrimeCompleted);
        }

        _checkTimer += Time.deltaTime;
        if (_checkTimer < _checkInterval) return;
        _checkTimer = 0f;

        RemoveDeadGroups();
        UpdateStage();
        FillRequiredGroups();
        CheckAreaCleared();
    }

    // ソロ: 今のエリアの悪人の数を報告し、エリアが決着したら次のエリアへ進める
    //   ・悪人を全員倒した → 守れた
    //   ・制限時間が切れた → 倒した率が基準以上なら守れた(一旦クリア)、未満なら守れなかった。どちらも残った悪人は消して次へ
    private void CheckAreaCleared()
    {
        if (_progression == null) return;

        CS_CrimeArea current = _progression.currentArea;
        if (current == null || _filledArea != current) return;

        int spawned = _spawnedCounts.TryGetValue(current, out int count) ? count : 0;
        int alive = CountAliveMembers(current);
        _progression.SetAreaCounts(current, spawned, spawned - alive);

        if (alive == 0)
        {
            _progression.AdvanceArea(true);
            return;
        }
        if (!_progression.isAreaTimeUp) return;

        bool isProtected = _progression.GetDefeatedRate(current) >= _progression.clearRate;
        RemoveAreaVillains(current);
        _progression.AdvanceArea(isProtected);
    }

    // エリアで生き残っている悪人の数(撃退・逃走でDestroyされたメンバーは数えない)
    private int CountAliveMembers(CS_CrimeArea area)
    {
        int alive = 0;
        foreach (CS_VillainGroup group in _groups)
        {
            if (group.crimeArea != area) continue;

            foreach (CS_VillainCrime member in group.members)
            {
                if (member != null) alive++;
            }
        }
        return alive;
    }

    // エリアに残った悪人を消す(時間切れでエリアが決着した時)
    private void RemoveAreaVillains(CS_CrimeArea area)
    {
        foreach (CS_VillainGroup group in _groups)
        {
            if (group.crimeArea != area) continue;

            foreach (CS_VillainCrime member in group.members)
            {
                if (member == null) continue;

                if (member.TryGetComponent(out NetworkObject networkObject) && networkObject.IsSpawned) networkObject.Despawn(true);
                else Destroy(member.gameObject);
            }
        }
    }

    // エリアの犯罪完遂ゲージ(ソロ)を進める。毎秒「エリアで生き残っている悪人グループ数 × 特殊倍率」を足す
    private void TickCrimeAreas(float deltaTime)
    {
        // ソロのエリア制では、時間でたまる犯罪完遂ゲージは使わない(エリアごとの制限時間に置き換えたため)
        if (_progression != null || _crimeAreas.Count == 0) return;

        float multiplier = CS_RandomEventManager.GetCrimeRateMultiplier();
        foreach (CS_CrimeArea area in _crimeAreas)
        {
            // ソロは、今のエリアだけ進める
            if (_progression != null && area != _progression.currentArea) continue;

            int activeGroupCount = 0;
            foreach (CS_VillainGroup group in _groups)
            {
                if (group.crimeArea == area && group.isAlive) activeGroupCount++;
            }
            area.Tick(activeGroupCount, multiplier, deltaTime);
        }
    }

    // 経過時間の段階が変わったら、既にフィールドにいる悪人のステータスを新しい段階の値にする
    private void UpdateStage()
    {
        if (_timeScaling == null) return;

        CSO_VillainTimeScaling.Stage stage = _timeScaling.GetStage(GetElapsedTime());
        if (stage == _currentStage) return;

        _currentStage = stage;
        ApplyStageToGroups(_groups, stage);
        ApplyStageToGroups(_eventGroups, stage);
    }

    private void ApplyStageToGroups(List<CS_VillainGroup> groups, CSO_VillainTimeScaling.Stage stage)
    {
        foreach (CS_VillainGroup group in groups)
        {
            if (!group.usesTimeScaling) continue;   // レイドのボスなど、固定のステータスのグループ

            foreach (CS_VillainCrime member in group.members)
            {
                if (member != null) ApplyStage(member, stage);
            }
        }
    }

    private void ApplyStage(CS_VillainCrime member, CSO_VillainTimeScaling.Stage stage)   // テスト用の犯罪完遂時間を見るため、staticにしない
    {
        if (!member.TryGetComponent(out CS_VillainStats stats)) return;

        float previousMaxHp = stats.maxHp;
        stats.UpdateSpawnOverrides(stage.maxHp, stage.attackPower, GetCrimeCompleteTime(stage));

        // HP上限が増えた分だけ現在HPも増やす(受けたダメージはそのまま残す)
        if (member.TryGetComponent(out CS_VillainHealth health)) health.ApplyMaxHpChange(previousMaxHp);
    }

    private void OnValidate()
    {
        _maxMembers = Mathf.Max(_minMembers, _maxMembers);
    }

    // 全員いなくなったグループを外し、スポーン位置を空ける
    // いなくなった(全滅・犯罪完遂の逃走)グループの位置は、しばらくリスポーンを待たせる
    private void RemoveDeadGroups()
    {
        for (int i = _groups.Count - 1; i >= 0; i--)
        {
            CS_VillainGroup group = _groups[i];
            if (group.isAlive) continue;

            group.spawnPoint.isOccupied = false;
            group.spawnPoint.StartCooldown(_respawnCooldown);
            SetGauge(group.spawnPoint, 0f, false);   // ゲージを隠して0に戻す
            SetSmoke(group.spawnPoint, false);
            SetAlleyLight(group.spawnPoint, false);
            _groups.RemoveAt(i);
        }

        // イベントのグループはスポーン位置を持たないので、一覧から外すだけ
        _eventGroups.RemoveAll(group => !group.isAlive);
    }

    // ランダムイベントから呼ぶ(サーバー、またはオフライン)。スポーン位置を使わずに、centerの周りにグループを生成する
    // 通常のグループ数(プレイヤーの数 + 追加グループ数)には数えず、犯罪も進めない(完遂はイベント側でCompleteCrimeを呼ぶ)
    // memberCount: 1グループの人数。0以下なら、経過時間の段階の人数(段階が無ければ minMembers 〜 maxMembers)
    // prefab: 生成する悪人のプレハブ(nullなら villainPrefabs からランダム。レイドのボスなどは専用のプレハブを渡す)
    // usesTimeScaling: 時間経過の段階で人数・ステータスを変えるか(falseならプレハブのBase Statsのまま)
    public CS_VillainGroup SpawnEventGroup(Vector3 center, float memberRadius, int memberCount,
        NetworkObject prefab = null, bool usesTimeScaling = true)
    {
        if (!hasAuthority) return null;
        if (prefab == null && !HasValidPrefabs()) return null;

        CS_VillainGroup group = new CS_VillainGroup(null, _maxAttackersPerGroup, usesTimeScaling);
        CSO_VillainTimeScaling.Stage stage = usesTimeScaling && _timeScaling != null ? _timeScaling.GetStage(GetElapsedTime()) : null;
        if (memberCount <= 0) memberCount = stage != null ? stage.memberCount : Random.Range(_minMembers, _maxMembers + 1);

        for (int i = 0; i < memberCount; i++)
        {
            Vector3 position = center;
            if (memberCount > 1)
            {
                float angle = 360f / memberCount * i;
                position += Quaternion.Euler(0f, angle, 0f) * Vector3.forward * memberRadius;
            }
            NetworkObject villain = SpawnVillain(SnapToNavMesh(position), center, stage, prefab);
            group.AddMember(villain.GetComponent<CS_VillainCrime>());
        }

        _eventGroups.Add(group);
        return group;
    }

    // 生成位置をNavMeshの上(悪人の体の中心の高さ)に合わせる。近くにNavMeshが無ければそのまま
    private static Vector3 SnapToNavMesh(Vector3 position)
    {
        if (!NavMesh.SamplePosition(position, out NavMeshHit hit, _navMeshSampleRadius, NavMesh.AllAreas)) return position;

        return hit.position + Vector3.up * _bodyCenterHeight;
    }

    // スポーン位置に犯罪完遂ゲージ(CS_VillainCrimeGauge)が付いていれば、値と表示を設定する
    private static void SetGauge(CS_VillainSpawnPoint point, float progress, bool isVisible)
    {
        if (point.TryGetComponent(out CS_VillainCrimeGauge gauge)) gauge.SetProgress(progress, isVisible);
    }

    // スポーン位置に路地裏の入り口の煙(CS_VillainAreaSmoke)が付いていれば、出す・止める
    private static void SetSmoke(CS_VillainSpawnPoint point, bool isActive)
    {
        if (point.TryGetComponent(out CS_VillainAreaSmoke smoke)) smoke.SetActive(isActive);
    }

    // スポーン位置に路地裏の赤い光(CS_VillainAlleyLight)が付いていれば、光らせる・消す
    private static void SetAlleyLight(CS_VillainSpawnPoint point, bool isActive)
    {
        if (point.TryGetComponent(out CS_VillainAlleyLight alleyLight)) alleyLight.SetActive(isActive);
    }

    // 同時に存在させるグループ数を下回っていたら、空きがある限り生成する(足りなければリスポーン待ちの位置も使う)
    private void FillRequiredGroups()
    {
        if (_progression != null)
        {
            // ソロは、今のエリアに最初の1回だけ生成する(補充しない)
            CS_CrimeArea current = _progression.currentArea;
            if (current == null || _filledArea == current) return;

            _filledArea = current;
            _lastChainPoint = null;   // エリアが変わったら、つながりの基準を最初から

            if (_useSpawnClusters)
            {
                SpawnByClusters();
                return;
            }
        }

        while (_groups.Count < requiredGroupCount)
        {
            if (!TrySpawnGroup()) return;
        }
    }

    // 湧ける場所の数 × 今の経過時間の段階のスポーン数(%)。四捨五入する(Time Scalingが未設定なら0)
    private int GetPercentGroupCount()
    {
        if (_timeScaling == null) return 0;

        CSO_VillainTimeScaling.Stage stage = _timeScaling.GetStage(GetElapsedTime());
        if (stage == null) return 0;

        // Mathf.RoundToIntは x.5 を偶数側へ丸める(14.5 → 14)ので、0.5を足して切り捨てる
        return Mathf.FloorToInt(CountUsablePoints() * stage.spawnPercent / 100f + 0.5f);
    }

    // ソロ: エリアごとに出した悪人の数を数える(倒した率の分母)
    private void AddSpawnedCount(CS_VillainGroup group)
    {
        if (_progression == null || group.crimeArea == null) return;

        _spawnedCounts.TryGetValue(group.crimeArea, out int count);
        _spawnedCounts[group.crimeArea] = count + group.members.Count;
    }

    // 今使えるスポーン位置か(ソロは今のエリアの位置だけ)
    private bool IsUsablePoint(CS_VillainSpawnPoint point)
    {
        return _progression == null || point.crimeArea == _progression.currentArea;
    }

    private int CountUsablePoints()
    {
        int count = 0;
        foreach (CS_VillainSpawnPoint point in _spawnPoints)
        {
            if (point != null && IsUsablePoint(point)) count++;
        }
        return count;
    }

    // 空いているスポーン位置から1つ選び、グループを生成する
    private bool TrySpawnGroup()
    {
        CS_VillainSpawnPoint point = GetFreePoint();
        if (point == null)
        {
            if (!_hasWarnedNoPoint)
            {
                Debug.LogWarning("CS_VillainSpawner: 空いているスポーン位置が足りないため、グループを生成できません", this);
                _hasWarnedNoPoint = true;
            }
            return false;
        }

        _hasWarnedNoPoint = false;
        SpawnAt(point);
        return true;
    }

    // 候補セットで湧く場所を決めて、今のエリアに生成する(ソロのエリアの最初の生成)
    // 候補セットごとにランダムな1か所、候補セットに入っていない位置は全部に湧かせる
    private void SpawnByClusters()
    {
        Dictionary<string, List<CS_VillainSpawnPoint>> clusters = new Dictionary<string, List<CS_VillainSpawnPoint>>();
        foreach (CS_VillainSpawnPoint point in _spawnPoints)
        {
            if (point == null || point.isOccupied || point.isCoolingDown || !IsUsablePoint(point)) continue;

            if (string.IsNullOrEmpty(point.spawnCluster))
            {
                SpawnAt(point);
                continue;
            }

            if (!clusters.TryGetValue(point.spawnCluster, out List<CS_VillainSpawnPoint> members))
            {
                members = new List<CS_VillainSpawnPoint>();
                clusters.Add(point.spawnCluster, members);
            }
            members.Add(point);
        }

        foreach (List<CS_VillainSpawnPoint> members in clusters.Values)
        {
            SpawnAt(members[Random.Range(0, members.Count)]);
        }
    }

    // スポーン位置にグループを生成し、湧いている間の煙・路地裏の光を付ける
    private void SpawnAt(CS_VillainSpawnPoint point)
    {
        _lastChainPoint = point;
        CS_VillainGroup spawned = SpawnGroup(point);
        _groups.Add(spawned);
        AddSpawnedCount(spawned);
        SetSmoke(point, true);
        SetAlleyLight(point, true);
    }

    private CS_VillainGroup SpawnGroup(CS_VillainSpawnPoint point)
    {
        CS_VillainGroup group = new CS_VillainGroup(point, _maxAttackersPerGroup);

        // 経過時間の段階があれば、その人数・ステータスで生成する
        CSO_VillainTimeScaling.Stage stage = _timeScaling != null ? _timeScaling.GetStage(GetElapsedTime()) : null;
        int memberCount = stage != null ? stage.memberCount : Random.Range(_minMembers, _maxMembers + 1);

        // 巡回パターンがあれば、パターンの人数までを、先頭・付いてくる人として生成する
        CS_VillainPatrolRoute patrolRoute = point.patrolRoute;
        if (patrolRoute != null && patrolRoute.hasPattern)
        {
            SpawnPatternMembers(group, patrolRoute, Mathf.Min(memberCount, patrolRoute.pattern.slotCount), stage);
            point.isOccupied = true;
            return group;
        }

        // 加わる順番が決まるので、生成する前に全員の位置を決めておく(1人ずつ加えると、同じルートの人数が数え直されるため)
        Vector3[] positions = new Vector3[memberCount];
        for (int i = 0; i < memberCount; i++)
        {
            positions[i] = group.hasPatrol
                ? SnapToNavMesh(group.GetPatrolPositionForNewMember(i, memberCount))
                : point.GetMemberPosition(i, memberCount);
        }

        for (int i = 0; i < memberCount; i++)
        {
            NetworkObject villain = SpawnVillain(positions[i], point.transform.position, stage);
            group.AddMember(villain.GetComponent<CS_VillainCrime>());
        }

        point.isOccupied = true;
        return group;
    }

    // 巡回パターンの役割(先頭を全員先に、次に付いてくる人)の順に生成し、ルートごとの組(CS_VillainPatrolCrew)に入れる
    // 先頭はポイント1に、付いてくる人はポイント1からルートを逆にたどった隊列の位置に生成する
    private void SpawnPatternMembers(CS_VillainGroup group, CS_VillainPatrolRoute patrolRoute, int memberCount, CSO_VillainTimeScaling.Stage stage)
    {
        CSO_VillainPatrolPattern pattern = patrolRoute.pattern;
        CS_VillainPatrolCrew[] crews = new CS_VillainPatrolCrew[pattern.routes.Count];
        for (int i = 0; i < memberCount; i++)
        {
            if (!pattern.GetSlot(i, out int executorIndex, out int routeIndex, out int followerIndex)) break;

            // 犯罪実行役は、実行役の位置に実行役の向きで生成する
            if (executorIndex >= 0)
            {
                Vector3 executorPosition = patrolRoute.GetExecutorPosition(executorIndex);
                Quaternion executorRotation = patrolRoute.GetExecutorRotation(executorIndex);
                NetworkObject executor = SpawnVillain(executorPosition + Vector3.up * _bodyCenterHeight, executorRotation, stage);
                group.AddMember(executor.GetComponent<CS_VillainCrime>());
                if (executor.TryGetComponent(out CS_VillainPatrol executorPatrol))
                {
                    executorPatrol.SetExecutor(executorPosition, patrolRoute.GetExecutorCarryPosition(executorIndex),
                        executorRotation, patrolRoute.GetExecutorMotion(executorIndex));
                }
                continue;
            }

            if (crews[routeIndex] == null) crews[routeIndex] = new CS_VillainPatrolCrew(patrolRoute, routeIndex);

            // 先頭はポイント1に最初の向きで、付いてくる人はルートを逆にたどった所に、そこの進む向きで生成する
            Vector3 position;
            Quaternion rotation;
            if (followerIndex < 0)
            {
                position = patrolRoute.GetStartPosition(routeIndex);
                rotation = patrolRoute.GetStartRotation(pattern.routes[routeIndex]);
            }
            else
            {
                position = crews[routeIndex].GetSpawnPosition(followerIndex, out rotation);
            }

            NetworkObject villain = SpawnVillain(position + Vector3.up * _bodyCenterHeight, rotation, stage);
            group.AddMember(villain.GetComponent<CS_VillainCrime>());

            if (villain.TryGetComponent(out CS_VillainPatrol patrol)) patrol.SetCrew(crews[routeIndex]);
        }
    }

    // 悪人を1人生成する。グループの中心(犯罪を行う場所)を向かせる
    // prefabがnullなら villainPrefabs からランダムに選ぶ
    private NetworkObject SpawnVillain(Vector3 position, Vector3 center, CSO_VillainTimeScaling.Stage stage, NetworkObject prefab = null)
    {
        Vector3 lookDirection = center - position;
        lookDirection.y = 0f;
        Quaternion rotation = lookDirection.sqrMagnitude > 0f ? Quaternion.LookRotation(lookDirection) : Quaternion.identity;
        return SpawnVillain(position, rotation, stage, prefab);
    }

    // 悪人を1人、指定した向きで生成する
    private NetworkObject SpawnVillain(Vector3 position, Quaternion rotation, CSO_VillainTimeScaling.Stage stage, NetworkObject prefab = null)
    {
        if (prefab == null) prefab = _villainPrefabs[Random.Range(0, _villainPrefabs.Length)];

        NetworkObject villain = Instantiate(prefab, position, rotation);

        // ステータスの初期化(Spawn時、オフラインはStart時)より前に、経過時間の段階の値を設定する
        if (villain.TryGetComponent(out CS_VillainStats stats))
        {
            if (stage != null) stats.SetSpawnOverrides(stage.maxHp, stage.attackPower, GetCrimeCompleteTime(stage));
            else if (IsTestCrimeTimeActive()) stats.SetSpawnOverrides(0f, 0f, _testCrimeCompleteTime);
        }

        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
        {
            villain.Spawn(true);
        }

        if (_playSpawnSe) CS_NetworkSoundPlayer.instance?.PlaySeForEveryone(CSE_SeId.VillainSpawn, position);
        return villain;
    }

    // 空いていてリスポーン待ちでない位置からランダムに選ぶ
    // 無ければ、リスポーン待ちの位置のうち待ちが一番早く終わる位置を選ぶ(グループ数を保つことを優先する)
    private CS_VillainSpawnPoint GetFreePoint()
    {
        List<CS_VillainSpawnPoint> readyPoints = new List<CS_VillainSpawnPoint>();
        CS_VillainSpawnPoint earliestCoolingPoint = null;
        foreach (CS_VillainSpawnPoint point in _spawnPoints)
        {
            if (point == null || point.isOccupied || !IsUsablePoint(point)) continue;

            if (!point.isCoolingDown)
            {
                readyPoints.Add(point);
                continue;
            }

            if (earliestCoolingPoint == null || point.cooldownEndTime < earliestCoolingPoint.cooldownEndTime)
            {
                earliestCoolingPoint = point;
            }
        }

        if (readyPoints.Count > 0)
        {
            List<CS_VillainSpawnPoint> candidates = GetChainCandidates(readyPoints);
            return candidates[Random.Range(0, candidates.Count)];
        }
        return earliestCoolingPoint;
    }

    // ソロ: 直前に湧いたグループの近くの位置にしぼる(無ければ、湧いているどれかのグループの近く。それも無ければそのまま)
    private List<CS_VillainSpawnPoint> GetChainCandidates(List<CS_VillainSpawnPoint> points)
    {
        if (_progression == null || !_chainSoloSpawn) return points;

        if (_lastChainPoint != null)
        {
            List<CS_VillainSpawnPoint> nearLast = points.FindAll(point => IsWithinChainDistance(point, _lastChainPoint));
            if (nearLast.Count > 0) return nearLast;
        }

        List<CS_VillainSpawnPoint> nearAny = points.FindAll(point =>
            _groups.Exists(group => group.spawnPoint != null && IsWithinChainDistance(point, group.spawnPoint)));
        return nearAny.Count > 0 ? nearAny : points;
    }

    private bool IsWithinChainDistance(CS_VillainSpawnPoint a, CS_VillainSpawnPoint b)
    {
        Vector3 delta = a.transform.position - b.transform.position;
        delta.y = 0f;
        return delta.sqrMagnitude <= _chainSpawnDistance * _chainSpawnDistance;
    }

    // プレハブが設定されていて、全てにCS_VillainCrimeが付いているか
    // (付いていないとグループの生存判定ができず、生成し続けてしまうため)
    private bool HasValidPrefabs()
    {
        if (_villainPrefabs == null || _villainPrefabs.Length == 0)
        {
            Debug.LogError("CS_VillainSpawner: Villain Prefabs が未設定です", this);
            return false;
        }

        foreach (NetworkObject prefab in _villainPrefabs)
        {
            if (prefab != null && prefab.GetComponent<CS_VillainCrime>() != null) continue;

            Debug.LogError("CS_VillainSpawner: Villain Prefabs に空の要素、またはCS_VillainCrimeが付いていないプレハブがあります", this);
            return false;
        }
        return true;
    }

    // テスト用の犯罪完遂時間を使うか(0より大きく、オフラインの時だけ)
    private bool IsTestCrimeTimeActive()
    {
        return _testCrimeCompleteTime > 0f && (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening);
    }

    // 犯罪完遂までの時間(テスト用の時間が有効ならそれ、無ければ経過時間の段階の値)
    private float GetCrimeCompleteTime(CSO_VillainTimeScaling.Stage stage)
    {
        return IsTestCrimeTimeActive() ? _testCrimeCompleteTime : stage.crimeCompleteTime;
    }

    // プレイヤーの数(NPCを含む)。出現中のプレイヤーで数える
    // まだ誰も出現していない間(開始直後)は、オンラインなら接続している人の数、オフラインなら offlinePlayerCount を使う
    private int GetPlayerCount()
    {
        if (CS_Player.activePlayers.Count > 0) return CS_Player.activePlayers.Count;
        if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening) return _offlinePlayerCount;

        return NetworkManager.Singleton.ConnectedClientsIds.Count;
    }

    // ゲームの経過時間(秒)。タイマーが無いシーンでは、スポナーが動き始めてからの時間
    // オンラインでタイマーがまだSpawnされていない間は、終了時刻が未設定で正しい値が取れないので使わない
    private float GetElapsedTime()
    {
        bool isOnline = NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening;
        if (_timer != null && (_timer.IsSpawned || !isOnline)) return _timer.GetElapsedTime();

        return Time.time - _startTime;
    }
}
