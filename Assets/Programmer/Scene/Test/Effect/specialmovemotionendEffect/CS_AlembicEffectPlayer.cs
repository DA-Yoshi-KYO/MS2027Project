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
    [SerializeField, CS_Label("再生速度", 0.1f, 10.0f), Tooltip("1 = Houdini と同じ速さ。2 = 2倍速")]
    private float _speed = 5.0f;
    [SerializeField, CS_Label("フェードイン(秒)", 0.0f, 1.0f), Tooltip("出始めに、この秒数で濃くなりきる。0 = フェードインしない")]
    private float _fadeInTime = 0.03f;
    [SerializeField, CS_Label("フェードアウト(秒)", 0.0f, 1.0f), Tooltip("終わりの、この秒数で薄くなって消える。0 = フェードアウトしない")]
    private float _fadeOutTime = 0.12f;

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

        // 実際の秒(再生速度で割った時間)で、最初の フェードイン秒 で濃くなり、最後の フェードアウト秒 で消える
        // その間はずっと濃いまま
        float speed = Mathf.Max(_speed, 0.01f);
        float elapsed = t / speed;                      // 再生してから実際に何秒たったか
        float remain = (alembic.Duration - t) / speed;  // 終わりまで実際にあと何秒か
        float fadeIn = _fadeInTime <= 0f ? 1f : Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / _fadeInTime));
        float fadeOut = _fadeOutTime <= 0f ? 1f : Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(remain / _fadeOutTime));

        foreach (Renderer r in renderers)
        {
            r.enabled = visible;
            r.GetPropertyBlock(block);
            block.SetFloat(FadeId, fadeIn * fadeOut);
            r.SetPropertyBlock(block);
        }
    }
}
