using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.Serialization;

/*
 * キャラクターにオーラをまとわせる(シルエットのまわりに光を描く)
 * 描くのは CS_AuraPass(カスタムパス)と SH_Aura
 *
 * 制作者：吉本竜
 */

// ========================================
/*
 * メモ
 * ・キャラクターの一番上(例: Chara_Test_UNLIT)に付ける。子の MeshRenderer / SkinnedMeshRenderer の形を使う
 *   名前に Exclude Names の文字が入っている物(アウトラインなど)は使わない
 * ・Play() で再生、Stop() で停止(初期状態は停止)
 *   - オーラ: Play() で Fade Time 秒かけて明るくなる(マテリアルの Intensity の 0 → 設定値)
 *             Stop() で Fade Time 秒かけて消える(設定値 → 0)。マテリアル自体の値は変えない
 *   - Particles に入れた ParticleSystem: Play() で再生、Stop() で新しく出すのをやめる(出ている粒は自然に消える)
 *     ParticleSystem 側の Play On Awake は ON のままでもよい(Play の開始時に、ここで止める)
 *   - Project のプレハブを入れた場合は、Play 開始時にこのオブジェクトの子として自動で出す
 *     (シーンに置いた ParticleSystem を入れてもよい。その時はそれをそのまま使う)
 *   - 出す形(Shape)のメッシュは Play 開始時に自動で決める。Particles に入れるだけでよい
 *     1) パーティクルの名前の最後の「_」より後ろ(例: ..._Weapon → Weapon)を名前に含む、キャラクターのメッシュ
 *     2) 見つからなければ、キャラクターの一番大きいメッシュ(体)
 *     SkinnedMeshRenderer なら Skinned Mesh Renderer、MeshRenderer なら Mesh Renderer になる
 *     子の ParticleSystem も、Shape がメッシュ系(Mesh / Mesh Renderer / Skinned Mesh Renderer)なら同じメッシュにする
 * ・Play 中にプレハブを開いた時、その中ではパーティクルを出さない(出すと、プレハブを保存した時に一緒に残ってしまうため)
 * ・右クリックメニュー(︙)の Play / Stop でも試せる。デバッグ用に Enter で切り替えるなら CS_AuraDebugKey を付ける
 * ・色・幅・揺らめきは Material(初期値 MT_Aura)で変える。キャラクターごとに別のマテリアルを使える
 * ・オーラの幅は、カメラから1mの距離の時に、マテリアルの Width になる。遠いほど細くなる
 * ・描くための CustomPassVolume(全体適用)は、最初に有効になった時に作る(シーンには保存しない・ヒエラルキーに出さない)
 */
// ========================================

[ExecuteAlways]
public class CS_Aura : MonoBehaviour
{
    private const string VolumeName = "AuraPassVolume";

    [SerializeField][FormerlySerializedAs("_auraMaterial")] private Material _material;                          // オーラのマテリアル(SH_Aura)
    [SerializeField] private string[] _excludeNames = { "Outline" };      // 形に使わない Renderer の名前(含まれていたら除外)

    [Header("再生・停止")]
    [SerializeField, Min(0f)] private float _fadeTime = 0.5f;            // 再生・停止で、オーラの強さが変わりきるまでの秒数(0ですぐ)

    [Header("パーティクル")]
    [SerializeField] private ParticleSystem[] _particles;                 // 再生中に一緒に出すパーティクル(プレハブでもシーンの物でもよい)

    private readonly List<ParticleSystem> _activeParticles = new List<ParticleSystem>();   // 実際に動かす物(プレハブは出した物)
    private bool _particlesPrepared;

    private readonly List<Renderer> _renderers = new List<Renderer>();
    private static CustomPassVolume _volume;

    public Material material => _material;
    // カメラから1mの時に、マテリアルの Width の幅になる(遠いほど細くなる)
    public float referenceDistance => 1f;
    public IReadOnlyList<Renderer> renderers => _renderers;

    private bool _isPlaying;
    private float _fade;   // 0〜1。マテリアルの Intensity に掛ける

    // 再生中か
    public bool isPlaying => _isPlaying;

    // オーラの強さの倍率(0〜1。Play / Stop で Fade Time 秒かけて変わる)。CS_AuraPass が使う
    public float fade => _fade;

    private void Update()
    {
        float target = _isPlaying ? 1f : 0f;
        if (_fade == target) return;
        _fade = _fadeTime <= 0f ? target : Mathf.MoveTowards(_fade, target, Time.deltaTime / _fadeTime);
    }

    private void OnEnable()
    {
        Collect();
        if (!CS_AuraPass.auras.Contains(this)) CS_AuraPass.auras.Add(this);
        EnsureVolume();

        if (Application.IsPlaying(gameObject))   // Play 中に開いたプレハブの中では false になる(メモ参照)
        {
            PrepareParticles();
            ApplyStartState();
        }
    }

    // 他のオブジェクトの OnEnable(パーティクルの Play On Awake)より後でも、もう一度そろえる
    private void Start()
    {
        if (Application.IsPlaying(gameObject)) ApplyStartState();
    }

    // 開始時は停止(パーティクルも消す)
    private void ApplyStartState()
    {
        if (_isPlaying) return;
        StopParticles(ParticleSystemStopBehavior.StopEmittingAndClear);   // Play On Awake で出始めた分も止める
    }

    private void OnDisable()
    {
        CS_AuraPass.auras.Remove(this);
        _isPlaying = false;
        _fade = 0f;
    }

    // 動かすパーティクルをそろえる(プレハブは子として出す。Shape に体のメッシュを入れる)。Play 中に1回だけ
    private void PrepareParticles()
    {
        if (_particlesPrepared) return;
        _particlesPrepared = true;
        _activeParticles.Clear();
        if (_particles == null) return;

        foreach (var source in _particles)
        {
            if (source == null) continue;
            ParticleSystem ps = source;
            if (!ps.gameObject.scene.IsValid()) ps = Instantiate(ps, transform, false);   // プレハブ(Project の物)なら出す
            SetEmitFrom(ps, FindEmitFrom(source.name));
            _activeParticles.Add(ps);
        }
    }

    // パーティクルの名前から、出すメッシュを探す(メモ参照)
    private Renderer FindEmitFrom(string particleName)
    {
        int index = particleName.LastIndexOf('_');
        string key = index >= 0 ? particleName.Substring(index + 1) : "";
        if (key.Length > 0)
        {
            foreach (var r in _renderers)
                if (r != null && r.name.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0) return r;
        }

        Renderer largest = null;
        float largestSize = -1f;
        foreach (var r in _renderers)
        {
            if (r == null) continue;
            float size = r.bounds.size.sqrMagnitude;
            if (size > largestSize) { largest = r; largestSize = size; }
        }
        return largest;
    }

    // 親の ParticleSystem と、子のうち Shape がメッシュ系(Mesh / Mesh Renderer / Skinned Mesh Renderer)の物に入れる
    private static void SetEmitFrom(ParticleSystem ps, Renderer renderer)
    {
        if (renderer == null) return;
        foreach (var child in ps.GetComponentsInChildren<ParticleSystem>(true))
        {
            var type = child.shape.shapeType;
            if (child == ps || type == ParticleSystemShapeType.Mesh || type == ParticleSystemShapeType.MeshRenderer
                || type == ParticleSystemShapeType.SkinnedMeshRenderer)
                SetEmitFromOne(child, renderer);
        }
    }

    private static void SetEmitFromOne(ParticleSystem ps, Renderer renderer)
    {
        var shape = ps.shape;
        if (renderer is SkinnedMeshRenderer skinned)
        {
            shape.shapeType = ParticleSystemShapeType.SkinnedMeshRenderer;
            shape.skinnedMeshRenderer = skinned;
        }
        else if (renderer is MeshRenderer mesh)
        {
            shape.shapeType = ParticleSystemShapeType.MeshRenderer;
            shape.meshRenderer = mesh;
        }
    }

    // 再生(オーラを出し、パーティクルを再生する)
    [ContextMenu("Play")]
    public void Play()
    {
        _isPlaying = true;
        if (!Application.IsPlaying(gameObject)) return;   // パーティクルは Play 中だけ
        PrepareParticles();
        foreach (var ps in _activeParticles) if (ps != null) ps.Play(true);
    }

    // 停止(オーラを消し、パーティクルは新しく出すのをやめる)
    [ContextMenu("Stop")]
    public void Stop()
    {
        _isPlaying = false;
        StopParticles(ParticleSystemStopBehavior.StopEmitting);
    }

    private void StopParticles(ParticleSystemStopBehavior behavior)
    {
        foreach (var ps in _activeParticles) if (ps != null) ps.Stop(true, behavior);
    }

    private void OnValidate()
    {
        if (isActiveAndEnabled) Collect();
    }

    // 子の Renderer を集め直す(キャラクターの見た目を差し替えた時に呼ぶ)
    public void Collect()
    {
        _renderers.Clear();
        foreach (var r in GetComponentsInChildren<Renderer>())
        {
            if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
            if (IsExcluded(r.name)) continue;
            _renderers.Add(r);
        }
    }

    private bool IsExcluded(string name)
    {
        if (_excludeNames == null) return false;
        foreach (var word in _excludeNames)
            if (!string.IsNullOrEmpty(word) && name.Contains(word)) return true;
        return false;
    }

    // キャラクター全体を囲む箱(ワールド座標)
    public bool TryGetBounds(out Bounds bounds)
    {
        bounds = default;
        bool found = false;
        foreach (var r in _renderers)
        {
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
            if (!found) { bounds = r.bounds; found = true; }
            else bounds.Encapsulate(r.bounds);
        }
        return found;
    }

    // 描くための CustomPassVolume を1つだけ作る
    private static void EnsureVolume()
    {
        if (_volume != null) return;
        foreach (var v in Resources.FindObjectsOfTypeAll<CustomPassVolume>())
        {
            if (v != null && v.gameObject.name == VolumeName && (v.gameObject.hideFlags & HideFlags.DontSave) != 0) { _volume = v; return; }
        }

        var go = new GameObject(VolumeName);
        go.hideFlags = HideFlags.HideAndDontSave;
        _volume = go.AddComponent<CustomPassVolume>();
        _volume.isGlobal = true;
        _volume.injectionPoint = CustomPassInjectionPoint.BeforePostProcess;
        _volume.AddPassOfType<CS_AuraPass>();
    }
}
