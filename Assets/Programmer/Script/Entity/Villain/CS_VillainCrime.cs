using System.Collections;
using Unity.Netcode;
using UnityEngine;

/*
 * 悪人1人分の、犯罪への参加状態と犯罪完遂後の逃走を管理するクラス
 * 犯罪の進行・完遂の判定はグループ単位でCS_VillainGroupが行う
 *
 * 制作者：　中出峻輔
 */

// ========================================
/*
 * メモ
 * ・isCommittingCrime : 犯罪を進めているか(巡回している間も含む)(CS_VillainGroupが参照)
 *   臨戦態勢中・スポーン位置へ戻っている間・逃走中はfalse
 * ・crimeCompleteTime : CS_VillainStats.crimeCompleteTime(CS_VillainGroupが完遂時間の計算に使う)
 * ・Escape() : グループが犯罪を完遂した時にCS_VillainGroupから呼ばれる(サーバー、またはオフライン)
 *   1. 反撃・当たり判定を止め、fadeDuration秒かけてフェードアウトする(全クライアントで表示)
 *   2. フェードが終わったらDespawn(オフライン時はDestroy)する
 * ・フェードはマテリアルの_BaseColorのアルファ値を下げる
 *   → マテリアルのSurface TypeがTransparentでないと見た目は変わらない(最後に消えるだけになる)
 * ・スポナーを通さずシーンに直接置いた悪人はグループに属さないため、犯罪は進まない
 * ・撃退されて倒れている悪人(isDefeated)は逃走しない(死亡モーションの後に消える)
 * ・groupId / crimeProgress : 所属するグループの番号と、グループの犯罪の進行度(0〜1)
 *   CS_VillainGroupはサーバーにしか無いので、スキャンのUI(クライアント)が使えるよう、グループがここへ書き込んで全員へ同期する
 *   グループに属さない悪人(シーンに直接置いたもの)はgroupIdが-1
 */
// ========================================

[RequireComponent(typeof(CS_VillainStats))]
[RequireComponent(typeof(CS_VillainCombat))]
public class CS_VillainCrime : NetworkBehaviour
{
    private static readonly int _baseColorId = Shader.PropertyToID("_BaseColor");

    [SerializeField, Min(0f)]
    [Tooltip("犯罪完遂後、フェードアウトして消えるまでの時間(秒)")]
    private float _fadeDuration = 1f;

    [Header("SE")]
    [SerializeField]
    [Tooltip("犯罪の動作をしている間、犯罪のSE(VillainCrimeStart)をループで鳴らすか(オフなら、動作を始めた時に1回だけ鳴らす)")]
    private bool _loopCrimeSe = true;

    [SerializeField, Min(0f)]
    [Tooltip("犯罪のSEを、鳴らし始める・止めるのにかける時間(秒)")]
    private float _crimeSeFadeTime = 0.3f;

    private AudioSource _crimeLoopSource;      // 犯罪のSEをループで鳴らすAudioSource(子オブジェクトに作る)
    private float _crimeLoopBaseVolume = 1f;   // データベースの音量
    private float _crimeLoopFade;              // 今の大きさの割合(0〜1)

    private CS_VillainStats _stats;
    private CS_VillainCombat _combat;
    private CS_VillainHealth _health;
    private Renderer[] _renderers;
    private CS_CrimeArea _crimeArea;   // 担当のエリア(ソロ。サーバー・オフラインのみ。無ければnull)

    // 書き込みはサーバーのみ(NetworkVariableのデフォルト)。クライアントはこれを見てフェードを始める
    private readonly NetworkVariable<bool> _isEscaping = new NetworkVariable<bool>();

    // 所属するグループの番号と、犯罪の進行度(0〜1)。書き込みはサーバーのみ(CS_VillainGroupから)
    private readonly NetworkVariable<int> _groupId = new NetworkVariable<int>(-1);
    private readonly NetworkVariable<float> _crimeProgress = new NetworkVariable<float>();

    // 今している犯罪の動作(犯罪実行役。見た目用)。書き込みはサーバーのみ(CS_VillainPatrolから)
    private readonly NetworkVariable<CSE_VillainCrimeAction> _crimeAction = new NetworkVariable<CSE_VillainCrimeAction>();

    public int groupId => _groupId.Value;                // 所属するグループの番号(グループに属さなければ-1)
    public float crimeProgress => _crimeProgress.Value;  // グループの犯罪の進行度(0〜1)。エリアの担当なら、エリアの犯罪完遂率
    public CS_CrimeArea crimeArea => _crimeArea;         // 担当のエリア(ソロ。サーバー・オフラインのみ。無ければnull)
    public CSE_VillainCrimeAction crimeAction => _crimeAction.Value;   // 今している犯罪の動作(全クライアントで参照可。CS_VillainVisualが使う)
    public bool isEscaping => _isEscaping.Value;
    public bool isCommittingCrime => !_isEscaping.Value && _combat.isCommittingCrime;
    public float crimeCompleteTime => _stats.crimeCompleteTime;
    public bool isDefeated => _health != null && _health.isDefeated;   // 撃退されて倒れているか(消えるまでの間も含む)

    private void Awake()
    {
        _stats = GetComponent<CS_VillainStats>();
        _combat = GetComponent<CS_VillainCombat>();
        _health = GetComponent<CS_VillainHealth>();
        _renderers = GetComponentsInChildren<Renderer>();
    }

    public override void OnNetworkSpawn()
    {
        _isEscaping.OnValueChanged += HandleEscapingChanged;
        _crimeAction.OnValueChanged += PlayCrimeStartSe;
    }

    public override void OnNetworkDespawn()
    {
        _isEscaping.OnValueChanged -= HandleEscapingChanged;
        _crimeAction.OnValueChanged -= PlayCrimeStartSe;
    }

    // 所属するグループを設定する(CS_VillainGroup.AddMemberから呼ばれる。サーバー、またはオフライン)
    public void SetGroup(int groupId, float crimeProgress)
    {
        if (IsSpawned && !IsServer) return;

        _groupId.Value = groupId;
        _crimeProgress.Value = crimeProgress;
    }

    // 担当のエリアを設定する(CS_VillainGroup.AddMemberから呼ばれる。サーバー、またはオフライン)
    // ソロは通信せずに遊ぶので同期しない
    public void SetCrimeArea(CS_CrimeArea crimeArea)
    {
        _crimeArea = crimeArea;
    }

    // 今している犯罪の動作を設定する(CS_VillainPatrolから呼ばれる。サーバー、またはオフライン)
    public void SetCrimeAction(CSE_VillainCrimeAction action)
    {
        if (IsSpawned && !IsServer) return;
        if (_crimeAction.Value == action) return;

        CSE_VillainCrimeAction previous = _crimeAction.Value;
        _crimeAction.Value = action;

        // オフラインではOnValueChangedが呼ばれないので、ここで直接鳴らす
        if (!IsSpawned) PlayCrimeStartSe(previous, action);
    }

    // 犯罪の動作を始めた時(None→動作)に、全員の端末でその場で鳴らす
    private void PlayCrimeStartSe(CSE_VillainCrimeAction previous, CSE_VillainCrimeAction current)
    {
        if (_loopCrimeSe) return;   // ループで鳴らす時は、LateUpdateで鳴らす
        if (previous != CSE_VillainCrimeAction.None || current == CSE_VillainCrimeAction.None) return;

        CS_SoundManager.instance?.PlaySe(CSE_SeId.VillainCrimeStart, transform.position);
    }

    // 犯罪の動作をしている間だけ、犯罪のSEをループで鳴らす(動作は全員に同期されるので、各端末がその場で鳴らす。通信しない)
    private void LateUpdate()
    {
        if (!_loopCrimeSe) return;

        bool shouldPlay = crimeAction != CSE_VillainCrimeAction.None && !isEscaping && !isDefeated;
        if (_crimeLoopSource == null)
        {
            if (!shouldPlay) return;   // 鳴らす時になってから作る

            CS_SoundManager manager = CS_SoundManager.instance;
            if (manager == null) return;

            GameObject sourceObject = new GameObject("CrimeLoopSe");
            sourceObject.transform.SetParent(transform, false);
            AudioSource source = sourceObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            if (!manager.TrySetupLoopSe(CSE_SeId.VillainCrimeStart, source))
            {
                Destroy(sourceObject);
                _loopCrimeSe = false;   // データベースに無い・音が無い時は、1回だけ鳴らす形に戻す
                return;
            }

            _crimeLoopSource = source;
            _crimeLoopBaseVolume = source.volume;
            _crimeLoopFade = 0f;
            source.volume = 0f;
            // 何人かが同時に犯罪をしても音が揃って聞こえないよう、始める位置をずらす
            if (source.clip != null && source.clip.length > 0f) source.time = Random.Range(0f, source.clip.length * 0.99f);
        }

        float step = _crimeSeFadeTime > 0f ? Time.deltaTime / _crimeSeFadeTime : 1f;
        _crimeLoopFade = Mathf.MoveTowards(_crimeLoopFade, shouldPlay ? 1f : 0f, step);
        _crimeLoopSource.volume = _crimeLoopBaseVolume * _crimeLoopFade;

        if (_crimeLoopFade > 0f && !_crimeLoopSource.isPlaying) _crimeLoopSource.Play();
        else if (_crimeLoopFade <= 0f && _crimeLoopSource.isPlaying) _crimeLoopSource.Pause();
    }

    // グループの犯罪の進行度を設定する(CS_VillainGroupから呼ばれる。サーバー、またはオフライン)
    public void SetCrimeProgress(float crimeProgress)
    {
        if (IsSpawned && !IsServer) return;

        _crimeProgress.Value = crimeProgress;
    }

    // 犯罪を完遂したので逃走する(サーバー、またはオフライン)
    public void Escape()
    {
        if (IsSpawned && !IsServer) return;
        if (_isEscaping.Value) return;
        if (isDefeated) return;   // 倒れている悪人は逃走しない

        _isEscaping.Value = true;

        // オフラインではOnValueChangedが呼ばれないので、ここで直接始める
        if (!IsSpawned) StartEscape();

        StartCoroutine(DespawnAfterFade());
    }

    private void HandleEscapingChanged(bool previous, bool current)
    {
        if (current) StartEscape();
    }

    // 反撃・当たり判定を止めてフェードを始める(全クライアント)
    private void StartEscape()
    {
        CS_SoundManager.instance?.PlaySe(CSE_SeId.VillainEscape, transform.position);

        _combat.enabled = false;

        foreach (Collider col in GetComponentsInChildren<Collider>())
        {
            col.enabled = false;
        }

        if (TryGetComponent(out Rigidbody body))
        {
            body.linearVelocity = Vector3.zero;
            body.isKinematic = true;
        }

        StartCoroutine(FadeOut());
    }

    private IEnumerator FadeOut()
    {
        MaterialPropertyBlock block = new MaterialPropertyBlock();
        Color[] baseColors = GetBaseColors();

        for (float t = 0f; t < _fadeDuration; t += Time.deltaTime)
        {
            SetAlpha(block, baseColors, 1f - t / _fadeDuration);
            yield return null;
        }

        SetAlpha(block, baseColors, 0f);
    }

    // フェードが終わるのを待ってから消す(サーバー、またはオフライン)
    private IEnumerator DespawnAfterFade()
    {
        yield return new WaitForSeconds(_fadeDuration);

        if (IsSpawned)
        {
            NetworkObject.Despawn(true);
        }
        else
        {
            Destroy(gameObject);
        }
    }

    private Color[] GetBaseColors()
    {
        Color[] colors = new Color[_renderers.Length];
        for (int i = 0; i < _renderers.Length; i++)
        {
            Material material = _renderers[i].sharedMaterial;
            colors[i] = material != null && material.HasProperty(_baseColorId) ? material.GetColor(_baseColorId) : Color.white;
        }
        return colors;
    }

    private void SetAlpha(MaterialPropertyBlock block, Color[] baseColors, float alpha)
    {
        for (int i = 0; i < _renderers.Length; i++)
        {
            Color color = baseColors[i];
            color.a *= alpha;

            _renderers[i].GetPropertyBlock(block);
            block.SetColor(_baseColorId, color);
            _renderers[i].SetPropertyBlock(block);
        }
    }
}
