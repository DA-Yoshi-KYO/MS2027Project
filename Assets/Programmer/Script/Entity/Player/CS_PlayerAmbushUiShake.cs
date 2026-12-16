using System.Collections.Generic;
using UnityEngine;

/*
 * 奇襲が当たった瞬間に、画面のUIを揺らすクラス(自分の画面だけ)
 * CS_PlayerAmbushのイベントを見て、画面のCanvasの中身を少しの間ずらすだけ
 * (ゲームロジック側はこのクラスの存在を知らない。外しても奇襲は動く)
 *
 * 制作者：　中出峻輔
 */

// ========================================
/*
 * メモ
 * ・揺らすきっかけ: 奇襲が当たる瞬間(CS_PlayerAmbush.onAmbushHitTiming。本人の手元のみ)。自分のプレイヤー(CS_Player.isLocalPlayer)の時だけ
 * ・揺らす物: 画面のCanvas(Screen Space - Overlay / Camera)のうち、一番上のCanvasの直下の子(RectTransform)
 *   ワールド空間のCanvas(頭の上のHPなど)は揺らさない。_keepCanvasNamesに名前があるCanvasも揺らさない
 *   Canvasそのもの(画面いっぱいの大きさはCanvasが決める)は動かせないので、中身を動かす
 * ・ずらし方: 毎フレーム、前のフレームにずらした分を戻してから、新しくずらす(ほかの処理が子の位置を動かしていても、その動きを消さない)
 *   揺れ終わったら、ずらした分をすべて戻す
 * ・揺れ: 幅は_amplitude(Canvasの単位。基準の解像度での画素)から、_shakeTimeの間に0へ減らす。向きはパーリンノイズで、_frequency回/秒くらいで変わる
 *   連続奇襲では、連続数(CS_PlayerAmbush.chainCount)1あたり_growPerChainずつ大きくする(_maxGrow倍まで)
 *   揺れている途中に次が当たったら、強い方で始めからやり直す
 * ・時間はTime.timeScaleの影響を受けない時間で数える(連続奇襲のスロー中も同じ速さで揺れる)
 * ・見た目の演出用なので通信はしない
 */
// ========================================

[RequireComponent(typeof(CS_Player))]
[RequireComponent(typeof(CS_PlayerAmbush))]
public class CS_PlayerAmbushUiShake : MonoBehaviour
{
    [Header("UIを揺らす")]
    [SerializeField] private bool _useUiShake = true;                  // 奇襲が当たった時にUIを揺らすか
    [SerializeField][Min(0f)] private float _amplitude = 18f;          // 揺れの幅(Canvasの単位。基準の解像度での画素)
    [SerializeField][Min(0.01f)] private float _shakeTime = 0.25f;     // 揺れている時間(秒。実時間)
    [SerializeField][Min(0.1f)] private float _frequency = 30f;        // 揺れの細かさ(1秒あたりに向きが変わる回数の目安)
    [SerializeField] private AnimationCurve _decayCurve = AnimationCurve.EaseInOut(0f, 1f, 1f, 0f);   // 揺れの幅の減り方(横: 時間の割合0〜1、縦: 幅の割合)

    [Header("連続奇襲")]
    [SerializeField][Min(0f)] private float _growPerChain = 0.15f;     // 連続数1あたりに揺れを大きくする割合(倍)
    [SerializeField][Min(1f)] private float _maxGrow = 2f;             // 大きくする上限(倍)

    [Header("揺らさないCanvas")]
    [SerializeField] private string[] _keepCanvasNames = new string[0];   // 揺らさないCanvasの名前(GameObjectの名前)

    private readonly Dictionary<RectTransform, Vector2> _offsets = new Dictionary<RectTransform, Vector2>();   // ずらしている物と、ずらしている量
    private readonly List<RectTransform> _targets = new List<RectTransform>();
    private readonly List<RectTransform> _removeBuffer = new List<RectTransform>();

    private CS_Player _player;
    private CS_PlayerAmbush _ambush;
    private float _startTime = float.NegativeInfinity;   // 揺れ始めた時刻(Time.unscaledTime)
    private float _strength;                             // 今の揺れの幅(連続数で大きくした後)
    private float _seed;                                 // パーリンノイズの読み始めの位置(揺れごとに変える)

    private bool isShaking => Time.unscaledTime - _startTime < _shakeTime;

    private void Awake()
    {
        _player = GetComponent<CS_Player>();
        _ambush = GetComponent<CS_PlayerAmbush>();
    }

    private void OnEnable()
    {
        _ambush.onAmbushHitTiming += HandleHitTiming;
    }

    private void OnDisable()
    {
        _ambush.onAmbushHitTiming -= HandleHitTiming;
        _startTime = float.NegativeInfinity;
        RestoreAll();
    }

    private void HandleHitTiming(CS_VillainHealth villain)
    {
        if (!_useUiShake || !_player.isLocalPlayer || _amplitude <= 0f) return;

        float grow = Mathf.Min(_maxGrow, 1f + _growPerChain * Mathf.Max(0, _ambush.chainCount - 1));
        float strength = _amplitude * grow;

        // 揺れている途中なら、強い方で始めからやり直す
        _strength = isShaking ? Mathf.Max(strength, CurrentAmplitude()) : strength;
        _startTime = Time.unscaledTime;
        _seed = Random.Range(0f, 100f);
        CollectTargets();
    }

    private void LateUpdate()
    {
        if (_offsets.Count == 0 && !isShaking) return;
        if (!isShaking)
        {
            RestoreAll();
            return;
        }

        float amplitude = CurrentAmplitude();
        float time = (Time.unscaledTime - _startTime) * _frequency;
        Vector2 offset = new Vector2(Mathf.PerlinNoise(_seed, time) * 2f - 1f, Mathf.PerlinNoise(_seed + 37f, time) * 2f - 1f) * amplitude;

        _removeBuffer.Clear();
        foreach (RectTransform target in _targets)
        {
            if (target == null)
            {
                _removeBuffer.Add(target);
                continue;
            }

            // 前のフレームにずらした分を戻してから、新しくずらす
            _offsets.TryGetValue(target, out Vector2 previous);
            target.anchoredPosition += offset - previous;
            _offsets[target] = offset;
        }
        foreach (RectTransform target in _removeBuffer)
        {
            _targets.Remove(target);
            if (target != null) _offsets.Remove(target);
        }
    }

    // 今の揺れの幅(時間とともに減らす)
    private float CurrentAmplitude()
    {
        float rate = Mathf.Clamp01((Time.unscaledTime - _startTime) / _shakeTime);
        float decay = _decayCurve != null && _decayCurve.length > 0 ? Mathf.Clamp01(_decayCurve.Evaluate(rate)) : 1f - rate;
        return _strength * decay;
    }

    // 揺らす物(画面のCanvasのうち、一番上のCanvasの直下の子)を集める。ずらしている途中の物は、そのまま続ける
    private void CollectTargets()
    {
        foreach (Canvas canvas in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
        {
            if (!canvas.isRootCanvas || canvas.renderMode == RenderMode.WorldSpace) continue;
            if (System.Array.IndexOf(_keepCanvasNames, canvas.gameObject.name) >= 0) continue;

            foreach (Transform child in canvas.transform)
            {
                if (child is RectTransform rect && !_targets.Contains(rect)) _targets.Add(rect);
            }
        }
    }

    // ずらした分をすべて戻す
    private void RestoreAll()
    {
        foreach (KeyValuePair<RectTransform, Vector2> pair in _offsets)
        {
            if (pair.Key != null) pair.Key.anchoredPosition -= pair.Value;
        }
        _offsets.Clear();
        _targets.Clear();
    }
}
