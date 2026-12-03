using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/*
 * 必殺技のチャージエフェクト(体が光り、炎のオーラが立ち上る)の再生・停止
 * キャラクターの体に重ねる「オーラの殻」(SH_ChargeAura)と、周りのパーティクルをまとめて動かす
 *
 * 制作者：吉本竜
 */

// ========================================
/*
 * メモ
 * ・Play()でチャージ開始 → Charge Time 秒かけて強くなる → 満タンで Full Burst を1回出し、満タンの状態を続ける
 *   Stop()でオーラを止める(殻は Fade Out Time 秒で消え、パーティクルは出ている分が自然に消える)
 * ・殻: 対象(Target。空ならこのエフェクトの親)の MeshRenderer / SkinnedMeshRenderer を複製し、
 *   全部のサブメッシュに Aura Material を付けたもの。キャラクターのマテリアルは変えない
 *   名前が Exclude Names に入っている物(アウトライン用の複製など)と、このエフェクトの中の物は使わない
 *   殻は最初の Play() の時に1回だけ作り、止まっている間は非表示にする
 * ・殻の強さはマテリアルの _Charge、色は _AuraColor(Aura Material を複製した物を変えるので、元のマテリアルは変わらない)
 * ・ループのパーティクル(Loop Particles)は、チャージの進み具合で発生量(Rate over Time)を Rate At Start 倍 → 1倍に上げる
 *   満タン中は Full Rate Boost 倍
 * ・CS_EffectManagerから IEffectPlayable として再生・停止もできる
 * ・Play On Enable(初期値ON): 有効になった時に自動で再生(パーティクルの Play On Awake と同じ感覚)
 *   Test Loop なら満タンから Test Hold Time 秒後に止めて、また最初から
 */
// ========================================

public class CS_SpecialMoveCharge : MonoBehaviour, IEffectPlayable
{
    private const string ChargeProperty = "_Charge";
    private const string ColorProperty = "_AuraColor";

    private enum State { Idle, Charging, Full, Release }

    [Header("対象")]
    [SerializeField] private Transform _target;                                    // オーラを付けるキャラクター(空ならこのエフェクトの親)
    [SerializeField] private string[] _excludeNames = { "Outline" };               // 殻を作らない Renderer の名前(含まれていたら除外)
    [SerializeField] private Material _auraMaterial;                               // 殻のマテリアル(SH_ChargeAura)

    [Header("時間")]
    [SerializeField][Min(0.01f)] private float _chargeTime = 1.5f;                 // 満タンになるまでの時間(秒)
    [SerializeField][Min(0.01f)] private float _fadeOutTime = 0.35f;               // 止めた後、殻が消えるまでの時間(秒)
    [SerializeField] private AnimationCurve _chargeCurve = AnimationCurve.EaseInOut(0, 0.15f, 1, 1); // 進み具合 → 殻の強さ

    [Header("満タン")]
    [SerializeField][Min(0f)] private float _fullCharge = 1.25f;                   // 満タン中の殻の強さ
    [SerializeField][Min(0f)] private float _fullRateBoost = 1.4f;                 // 満タン中のパーティクル発生量の倍率

    [Header("パーティクル")]
    [SerializeField] private ParticleSystem[] _loopParticles;                      // チャージ中ずっと出すもの
    [SerializeField] private ParticleSystem _fullBurst;                            // 満タンになった瞬間に1回出すもの
    [SerializeField][Range(0f, 1f)] private float _rateAtStart = 0.3f;             // チャージ開始時の発生量の倍率

    [Header("色")]
    [SerializeField][ColorUsage(true, true)] private Color _auraColor = new Color(2.4f, 0.9f, 0.15f, 1f); // 殻の色(_AuraColor)

    [Header("テスト")]
    [SerializeField] private bool _playOnEnable = true;                            // 有効になった時に自動で再生(Play中にONにしても再生する)
    [SerializeField] private bool _testLoop = false;                               // 止めて、また再生するのを繰り返す
    [SerializeField][Min(0f)] private float _testHoldTime = 2f;                    // 満タンから止めるまでの時間(秒)

    private readonly List<Renderer> _shells = new List<Renderer>();
    private Transform _shellRoot;          // 殻を作った時の対象
    private Material _materialInstance;
    private float[] _baseRates;
    private State _state = State.Idle;
    private float _progress;               // チャージの進み具合(0〜1)
    private float _strength;               // 今の殻の強さ
    private float _releaseFrom;            // 止めた時の殻の強さ
    private float _timer;
    private bool _hasPlayed;               // 有効になってから一度でも再生したか

    public bool isAlive
    {
        get
        {
            if (_state != State.Idle) return true;
            if (_loopParticles != null)
                foreach (var ps in _loopParticles) if (ps != null && ps.IsAlive(true)) return true;
            return _fullBurst != null && _fullBurst.IsAlive(true);
        }
    }

    // チャージの進み具合(0〜1)
    public float progress => _progress;

    // 満タンになっているか
    public bool isFull => _state == State.Full;

    private void OnEnable()
    {
        if (_playOnEnable) Play();
    }

    private void OnDisable()
    {
        // プールに戻った時など: すぐ全部消す
        _state = State.Idle;
        _hasPlayed = false;
        SetShellsVisible(false);
        if (_loopParticles != null)
            foreach (var ps in _loopParticles) if (ps != null) ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        if (_fullBurst != null) _fullBurst.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
    }

    private void OnDestroy()
    {
        foreach (var r in _shells) if (r != null) Destroy(r.gameObject);
        _shells.Clear();
        if (_materialInstance != null) Destroy(_materialInstance);
    }

    [ContextMenu("Play")]
    public void Play()
    {
        _hasPlayed = true;
        BuildShells();
        CacheRates();
        _state = State.Charging;
        _progress = 0f;
        _timer = 0f;
        ApplyColor();
        SetShellsVisible(true);
        if (_fullBurst != null) _fullBurst.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        if (_loopParticles != null)
            foreach (var ps in _loopParticles) if (ps != null) ps.Play(true);
        UpdateEffect();
    }

    [ContextMenu("Stop")]
    public void Stop()
    {
        if (_state == State.Idle || _state == State.Release) return;
        _state = State.Release;
        _releaseFrom = _strength;
        _timer = 0f;
        if (_loopParticles != null)
            foreach (var ps in _loopParticles) if (ps != null) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
    }

    public void SetColor(Color color)
    {
        _auraColor = color;
        ApplyColor();
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        switch (_state)
        {
            case State.Charging:
                _progress = Mathf.Clamp01(_progress + dt / _chargeTime);
                if (_progress >= 1f)
                {
                    _state = State.Full;
                    _timer = 0f;
                    if (_fullBurst != null) _fullBurst.Play(true);
                }
                break;

            case State.Full:
                _timer += dt;
                if (_testLoop && _timer >= _testHoldTime) Stop();
                break;

            case State.Release:
                _timer += dt;
                if (_timer >= _fadeOutTime)
                {
                    _state = State.Idle;
                    SetShellsVisible(false);
                    _timer = 0f;
                }
                break;

            case State.Idle:
                // Play On Enable: まだ再生していなければ再生(Play中にONにした時も)。Test Loop ならパーティクルが消えたらもう一度
                if (_playOnEnable && (!_hasPlayed || (_testLoop && !isAlive))) Play();
                break;
        }
        UpdateEffect();
    }

    // 殻の強さとパーティクルの発生量を、今の状態に合わせる
    private void UpdateEffect()
    {
        float rate = 1f;
        switch (_state)
        {
            case State.Charging:
                _strength = _chargeCurve.Evaluate(_progress);
                rate = Mathf.Lerp(_rateAtStart, 1f, _progress);
                break;
            case State.Full:
                // 満タンになった瞬間に一度強く光って、Full Charge に落ち着く
                _strength = _fullCharge + Mathf.Max(0f, 1f - _timer / 0.25f) * 0.8f;
                rate = _fullRateBoost;
                break;
            case State.Release:
                _strength = _releaseFrom * (1f - Mathf.Clamp01(_timer / _fadeOutTime));
                break;
            default:
                _strength = 0f;
                break;
        }

        if (_materialInstance != null) _materialInstance.SetFloat(ChargeProperty, _strength);

        if (_loopParticles == null || _baseRates == null) return;
        for (int i = 0; i < _loopParticles.Length; i++)
        {
            if (_loopParticles[i] == null) continue;
            var emission = _loopParticles[i].emission;
            emission.rateOverTimeMultiplier = _baseRates[i] * rate;
        }
    }

    private void CacheRates()
    {
        if (_loopParticles == null || (_baseRates != null && _baseRates.Length == _loopParticles.Length)) return;
        _baseRates = new float[_loopParticles.Length];
        for (int i = 0; i < _loopParticles.Length; i++)
            _baseRates[i] = _loopParticles[i] != null ? _loopParticles[i].emission.rateOverTimeMultiplier : 0f;
    }

    private void ApplyColor()
    {
        if (_materialInstance != null) _materialInstance.SetColor(ColorProperty, _auraColor);
    }

    private void SetShellsVisible(bool visible)
    {
        foreach (var r in _shells) if (r != null) r.enabled = visible;
    }

    // 対象の体の Renderer を複製して、殻を作る(対象が変わった時だけ作り直す)
    private void BuildShells()
    {
        if (_auraMaterial == null) return;
        Transform root = _target != null ? _target : (transform.parent != null ? transform.parent : transform);
        if (root == _shellRoot && _shells.Count > 0) return;

        foreach (var r in _shells) if (r != null) Destroy(r.gameObject);
        _shells.Clear();
        _shellRoot = root;
        if (root == transform) return;   // 対象のキャラクターがいない(エフェクト単体で置かれている)

        if (_materialInstance == null)
        {
            _materialInstance = new Material(_auraMaterial);
            _materialInstance.name = _auraMaterial.name + " (Instance)";
        }

        foreach (var source in root.GetComponentsInChildren<Renderer>())
        {
            if (source.transform.IsChildOf(transform) || IsExcluded(source.name)) continue;
            if (source.name.EndsWith("_ChargeAura")) continue;   // 他のチャージエフェクトが作った殻
            if (source is SkinnedMeshRenderer skinned) CreateSkinnedShell(skinned);
            else if (source is MeshRenderer mesh) CreateMeshShell(mesh);
        }
    }

    private bool IsExcluded(string name)
    {
        if (_excludeNames == null) return false;
        foreach (var word in _excludeNames)
            if (!string.IsNullOrEmpty(word) && name.Contains(word)) return true;
        return false;
    }

    private GameObject CreateShellObject(Renderer source)
    {
        var go = new GameObject(source.name + "_ChargeAura");
        go.layer = source.gameObject.layer;
        go.transform.SetParent(source.transform, false);
        return go;
    }

    private void SetupShellRenderer(Renderer shell, int subMeshCount)
    {
        var materials = new Material[Mathf.Max(1, subMeshCount)];
        for (int i = 0; i < materials.Length; i++) materials[i] = _materialInstance;
        shell.sharedMaterials = materials;
        shell.shadowCastingMode = ShadowCastingMode.Off;
        shell.receiveShadows = false;
        shell.lightProbeUsage = LightProbeUsage.Off;
        shell.reflectionProbeUsage = ReflectionProbeUsage.Off;
        shell.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        shell.enabled = false;
        _shells.Add(shell);
    }

    private void CreateMeshShell(MeshRenderer source)
    {
        var filter = source.GetComponent<MeshFilter>();
        if (filter == null || filter.sharedMesh == null) return;
        var go = CreateShellObject(source);
        go.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
        SetupShellRenderer(go.AddComponent<MeshRenderer>(), filter.sharedMesh.subMeshCount);
    }

    private void CreateSkinnedShell(SkinnedMeshRenderer source)
    {
        if (source.sharedMesh == null) return;
        var go = CreateShellObject(source);
        var shell = go.AddComponent<SkinnedMeshRenderer>();
        shell.sharedMesh = source.sharedMesh;
        shell.bones = source.bones;
        shell.rootBone = source.rootBone;
        shell.localBounds = source.localBounds;
        shell.updateWhenOffscreen = source.updateWhenOffscreen;
        shell.quality = source.quality;
        for (int i = 0; i < source.sharedMesh.blendShapeCount; i++)
            shell.SetBlendShapeWeight(i, source.GetBlendShapeWeight(i));
        SetupShellRenderer(shell, source.sharedMesh.subMeshCount);
    }
}
