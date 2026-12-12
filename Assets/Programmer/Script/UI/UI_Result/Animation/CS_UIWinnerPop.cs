/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-12 | 初回作成
 * ================================================ */

using System.Collections;
using UnityEngine;

/// <summary>
/// 1位のカードを、少しだけ拡大する演出(勝利演出。拡大のみ)
///
/// ・カードの GameObject(Card)にアタッチする
/// ・始めるのは CS_UIResultView(1位のカードにだけ、Play を呼ぶ)
/// ・大きさは「Pivot」を中心に変わる。その場で膨らませたい時は、Pivot を中央(0.5, 0.5)にする
/// ・登場のスライド(CS_UISlideIn)は、位置を動かす部品。この部品は、大きさだけを動かす。ぶつからない
/// ・同じ Card に付いている、ほかの部品が、大きさを書き換えない前提(CS_UIRankStamp などは、別の子に付ける)
/// ・時間は Time.timeScale の影響を受けない
///
/// 動き
///   ふつうの大きさ → _popScale 倍へ、なめらかに大きくなって、そのまま保つ(戻らない)
///   (最初が速く、最後がゆっくり。EaseOutCubic)
/// </summary>
[DisallowMultipleComponent]
public sealed class CS_UIWinnerPop : MonoBehaviour
{
    // =========================================================
    // Inspector
    // =========================================================

    [Header("大きさ")]

    [Tooltip("拡大する倍率。1.1 なら、10%大きくなる。1以上にする")]
    [Min(1f)]
    [SerializeField]
    private float _popScale = 1.1f;

    [Header("時間")]

    [Tooltip("拡大にかける時間(秒)")]
    [Min(0.01f)]
    [SerializeField]
    private float _duration = 0.4f;

    // =========================================================
    // 内部フィールド
    // =========================================================

    // 最初に置いてあった大きさ(1以外でも崩れないように、これに倍率を掛ける)
    private Vector3 _baseScale = Vector3.one;

    private bool _isInitialized;

    // Play が一度でも呼ばれたか(1回だけ有効)
    private bool _hasPlayed;

    // 今動いているアニメーション(途中で止めるために覚えておく)
    private Coroutine _coroutine;

    // =========================================================
    // 公開
    // =========================================================

    /// <summary>拡大にかかる時間(秒)。演出が全部終わる時刻の計算に使う</summary>
    public float duration => _duration;

    // =========================================================
    // 初期化
    // =========================================================

    private void Awake()
    {
        EnsureInitialized();
    }

    private void EnsureInitialized()
    {
        if (_isInitialized)
        {
            return;
        }

        _isInitialized = true;

        _baseScale = transform.localScale;
    }

    // =========================================================
    // 再生
    // =========================================================

    /// <summary>
    /// 拡大を始める。1回だけ有効。
    /// extraDelay は、動き出すまでの待ち時間(秒)。View が、順番に出すために使う。
    /// 非表示のオブジェクトでは動かせないので、その時は、すぐ拡大した状態にする。
    /// </summary>
    /// <returns>始められたか(すでに Play 済みなら false)</returns>
    public bool Play(float extraDelay = 0f)
    {
        EnsureInitialized();

        if (_hasPlayed)
        {
            return false;
        }

        _hasPlayed = true;

        if (!isActiveAndEnabled)
        {
            ApplyFinal();
            return true;
        }

        StopAnimation();
        _coroutine = StartCoroutine(PlayRoutine(Mathf.Max(0f, extraDelay)));

        return true;
    }

    // =========================================================
    // アニメーション
    // =========================================================

    private IEnumerator PlayRoutine(float delay)
    {
        if (delay > 0f)
        {
            // WaitForSecondsRealtime = timeScale=0 でも進む待ち時間
            yield return new WaitForSecondsRealtime(delay);
        }

        float elapsed = 0f;

        while (elapsed < _duration)
        {
            // unscaledDeltaTime = timeScale=0 でも進む時間
            elapsed += Time.unscaledDeltaTime;

            float rate = Mathf.Clamp01(elapsed / _duration);

            // 最初が速く、最後がゆっくり(EaseOutCubic)
            float inverse = 1f - rate;
            float progress = 1f - inverse * inverse * inverse;

            transform.localScale =
                _baseScale *
                Mathf.LerpUnclamped(1f, _popScale, progress);

            yield return null;
        }

        ApplyFinal();

        _coroutine = null;
    }

    private void StopAnimation()
    {
        if (_coroutine == null)
        {
            return;
        }

        StopCoroutine(_coroutine);
        _coroutine = null;
    }

    private void ApplyFinal()
    {
        transform.localScale = _baseScale * _popScale;
    }

    // =========================================================
    // Unityイベント
    // =========================================================

    private void OnDisable()
    {
        // 途中で非表示になった時は、半分の大きさのまま残らないように、拡大した状態にしておく
        if (_coroutine != null)
        {
            _coroutine = null;
            ApplyFinal();
        }
    }

    // =========================================================
    // Inspector値の補正
    // =========================================================

    private void OnValidate()
    {
        _popScale = Mathf.Max(1f, _popScale);
        _duration = Mathf.Max(0.01f, _duration);
    }
}
