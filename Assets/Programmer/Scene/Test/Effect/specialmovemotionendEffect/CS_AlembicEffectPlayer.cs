/* ================================================
 * Alembic エフェクトの再生
 * ================================================
 * 制作者：吉本竜
 * ------------------------------------------------
 * 2026-12-14 | 初回作成
 * ================================================ */

using UnityEngine;
using UnityEngine.Formats.Alembic.Importer;

/// <summary>
/// Alembic(Houdini から書き出した .abc)のエフェクトを再生する
/// Play() で最初から再生。再生していない間は見えない
/// 再生の速さ・フェードイン・フェードアウトはここで決める(フェードはマテリアルの _Fade を動かす)
/// </summary>
[RequireComponent(typeof(AlembicStreamPlayer))]
public class CS_AlembicEffectPlayer : MonoBehaviour
{
    [SerializeField, CS_Label("再生速度", 0.1f, 5.0f), Tooltip("1 = Houdini と同じ速さ。2 = 2倍速")]
    private float _speed = 2.0f;
    [SerializeField, CS_Label("フェードイン終わり", 0.0f, 1.0f), Tooltip("再生の何割の所までで濃くなりきるか。0 = フェードインしない")]
    private float _fadeInEnd = 0.2f;
    [SerializeField, CS_Label("フェードアウト開始", 0.0f, 1.0f), Tooltip("再生の何割の所から薄くし始めるか。1 = フェードアウトしない")]
    private float _fadeOutStart = 0.5f;

    private static readonly int FadeId = Shader.PropertyToID("_Fade");

    private AlembicStreamPlayer alembic;
    private Renderer[] renderers;
    private MaterialPropertyBlock block;
    private float time;
    private bool playing;

    public bool IsPlaying => playing;

    // 最初から再生する
    public void Play()
    {
        time = 0f;
        playing = true;
    }

    // 止めて見えなくする
    public void Stop()
    {
        playing = false;
        Show(0f, false);
    }

    private void Awake()
    {
        alembic = GetComponent<AlembicStreamPlayer>();
        renderers = GetComponentsInChildren<Renderer>(true);
        block = new MaterialPropertyBlock();
    }

    private void Start()
    {
        if (!playing) Show(0f, false);
    }

    private void Update()
    {
        if (!playing) return;
        time += Time.deltaTime * _speed;
        playing = time < alembic.Duration;
        Show(time, playing);
    }

    // t 秒の形・濃さにして、見える / 見えないを切り替える
    private void Show(float t, bool visible)
    {
        alembic.UpdateImmediately(t);

        float rate = alembic.Duration > 0f ? t / alembic.Duration : 0f;
        float fadeIn = _fadeInEnd <= 0f ? 1f : Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(rate / _fadeInEnd));
        float fadeOut = _fadeOutStart >= 1f ? 1f : 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(_fadeOutStart, 1f, rate));

        foreach (Renderer r in renderers)
        {
            r.enabled = visible;
            r.GetPropertyBlock(block);
            block.SetFloat(FadeId, fadeIn * fadeOut);
            r.SetPropertyBlock(block);
        }
    }
}
