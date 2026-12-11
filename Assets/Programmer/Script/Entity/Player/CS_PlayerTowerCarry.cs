using UnityEngine;

/*
 * ソロで、エリアが決着したら、AIガイドがプレイヤーを真ん中のタワー(AEGISタワー)の上へ運ぶクラス
 * 仕様はConfluence「ゲームループ」(エリアクリア後は一度タワー上にAIガイドの手で戻されます)・「名称求(AIガイド)」(役割・活躍シーン)。Issue #538
 *
 * 制作者：　秋野翔太
 */

// ========================================
/*
 * メモ
 * ・ソロだけで動く(エリアの進行CS_SoloAreaProgressionはソロのフィールドにしか無い)。自分のプレイヤー(isLocalPlayer)だけを運ぶ
 *   位置は自分の手元で動かし、NetworkTransform(Owner)が他の人へ伝える(ソロなので他の人はいないが、作りは移動と同じ)
 * ・運ぶ時: エリアが決着して(守れた・守れなかったのどちらも)、次のエリアがある時(CS_SoloAreaProgression.onAreaChanged)
 *   最後のエリアの後は、そのままリザルトへ進むので運ばない
 *   _carryOnlyWhenCleared がオンなら、守れたエリアの後だけ運ぶ
 *   その時に倒れていたら、復活してから運ぶ(エリアの入口は今のエリアしか開かないので、運ばないと次のエリアへ行けない)
 * ・運ぶ先(タワーの上)
 *   _towerTopPointが設定されていればその位置。空なら、エリア分け(CS_CrimeAreaLayout)の中心(= AEGISタワー)の真上から
 *   下へ地面を調べ、当たった所(タワーの屋上)を運ぶ先にする。どちらも無ければ運ばない
 * ・運び方(仮): AIガイドの本体がまだ無いので、プレイヤーが弧を描いてタワーの上へ飛んでいく
 *   高さは、出発と到着の高い方より_arcHeight(m)上を通る。時間は距離 ÷ _carrySpeed を _minDuration〜_maxDuration に収める
 *   AIガイドの本体ができたら、運んでいる間にその本体をプレイヤーの上に付ける(Issue #538の依存)
 * ・運んでいる間(仕様に書かれていないので、決めた内容)
 *   操作できない(CS_Player.SetCarried。canActがfalseになるので、攻撃・スキャンなどもしない)
 *   無敵(CS_PlayerHealth.SetInvincible)。警察に見つからない(CS_PlayerCharacterが、変身中のタグを外す。isCarryingを見る)
 *   Rigidbodyはキネマティックにして、MovePositionで動かす(補間が効いてなめらかに動く)
 * ・着いたら、キネマティックを戻し、速度0で操作できるようにする。無敵もすぐ切る
 * ・暗転(_useFadeがオンの時。CS_ScreenFade)
 *   飛び始めると同時に、_fadeOutTime秒かけて画面を黒くする(いきなり黒くしない)
 *   真っ黒になったら、飛んでいる途中でもタワーの上へ移す(カメラもすぐ追いつかせる)。_blackHoldTime秒そのまま待つ
 *   その後_fadeInTime秒かけて戻し、明るくなりきったら操作できるようにする(暗い間は操作できない・無敵のまま)
 *   _useFadeがオフなら、今までどおり弧を描いてタワーの上まで飛ぶ
 */
// ========================================

[RequireComponent(typeof(CS_Player))]
public class CS_PlayerTowerCarry : MonoBehaviour
{
    [Header("運ぶ先")]
    [SerializeField] private Transform _towerTopPoint;                    // 運ぶ先(空ならタワーの中心の真上から屋上を探す)
    [SerializeField] private LayerMask _groundLayers = ~0;                // 屋上を探す時に地面とみなすレイヤー
    [SerializeField][Min(10f)] private float _searchHeight = 500f;        // 屋上を探す時、タワーの中心のどれだけ上から下へ調べるか(m)

    [Header("いつ運ぶか")]
    [SerializeField] private bool _carryOnlyWhenCleared = false;         // オンなら守れたエリアの後だけ運ぶ(オフなら守れなかった時も運ぶ)
    [SerializeField][Min(0f)] private float _startDelay = 1f;            // エリアが決着してから運び始めるまでの時間(秒。AIガイドのセリフを先に見せるため)

    [Header("運び方")]
    [SerializeField][Min(0f)] private float _arcHeight = 15f;            // 出発と到着の高い方より、どれだけ上を通るか(m)
    [SerializeField][Min(1f)] private float _carrySpeed = 40f;           // 運ぶ速さの目安(m/秒)
    [SerializeField][Min(0.1f)] private float _minDuration = 1.5f;       // 運ぶ時間の最短(秒)
    [SerializeField][Min(0.1f)] private float _maxDuration = 3f;         // 運ぶ時間の最長(秒)
    [SerializeField][Min(0f)] private float _landOffset = 0.1f;          // 屋上からどれだけ浮かせて降ろすか(m。地面にめり込まないように)

    [Header("暗転")]
    [SerializeField] private bool _useFade = true;                       // オンなら、運ぶ間に暗転する(黒くなったらタワーの上へ移す)
    [SerializeField][Min(0f)] private float _fadeOutTime = 0.6f;         // 黒くなるまでの時間(秒)
    [SerializeField][Min(0f)] private float _blackHoldTime = 0.4f;       // 真っ黒のまま待つ時間(秒。タワーの上へ移した後)
    [SerializeField][Min(0f)] private float _fadeInTime = 0.6f;          // 明るく戻るまでの時間(秒)

    // 暗転の段階
    private enum FadePhase
    {
        None,       // 暗転しない(または終わった)
        FadingOut,  // 飛びながら黒くなっている
        Black,      // 真っ黒(タワーの上へ移した後、待っている)
        FadingIn,   // 明るく戻っている
    }

    private CS_Player _player;
    private CS_PlayerHealth _health;
    private CS_PlayerHide _hide;
    private Rigidbody _rigidbody;
    private Collider _collider;
    private CS_SoloAreaProgression _progression;

    private bool _isCarrying;
    private float _waitRemaining = -1f;     // 運び始めるまでの残り時間(待っていなければ負)
    private float _elapsed;
    private float _duration;
    private Vector3 _start;
    private Vector3 _control;
    private Vector3 _end;
    private bool _wasKinematic;
    private bool _lastAreaCleared;          // 直前に決着したエリアを守れたか(onAreaClearedはonAreaChangedより先に呼ばれる)
    private FadePhase _fadePhase = FadePhase.None;
    private float _blackRemaining;          // 真っ黒のまま待つ残り時間(秒)

    public bool isCarrying => _isCarrying;   // 運んでいる間か(待っている間は含まない)

    private void Awake()
    {
        _player = GetComponent<CS_Player>();
        _health = GetComponent<CS_PlayerHealth>();
        _hide = GetComponent<CS_PlayerHide>();
        _rigidbody = GetComponent<Rigidbody>();
        _collider = GetComponent<Collider>();
    }

    private void OnDisable()
    {
        Unsubscribe();
        if (_isCarrying) FinishCarry();
        if (_fadePhase != FadePhase.None)
        {
            _fadePhase = FadePhase.None;
            CS_ScreenFade.FadeIn(0f);   // 暗いまま残らないように、すぐ戻す
        }
    }

    private void Update()
    {
        // エリアの進行はフィールドと一緒に後から出てくることがあるので、見つかるまで探す
        if (_progression == null) Subscribe();

        if (_waitRemaining >= 0f)
        {
            if (_health != null && _health.isDead) return;   // 倒れている間は待ち、復活してから運ぶ

            _waitRemaining -= Time.deltaTime;
            if (_waitRemaining < 0f) StartCarry();
        }

        UpdateFade();
    }

    // 暗転を進める(黒くなったらタワーの上へ移す → 待つ → 明るく戻す → 操作できるようにする)
    private void UpdateFade()
    {
        switch (_fadePhase)
        {
            case FadePhase.FadingOut:
                if (!CS_ScreenFade.isBlack) return;
                WarpToEnd();
                _blackRemaining = _blackHoldTime;
                _fadePhase = FadePhase.Black;
                break;

            case FadePhase.Black:
                _blackRemaining -= Time.unscaledDeltaTime;
                if (_blackRemaining > 0f) return;
                CS_ScreenFade.FadeIn(_fadeInTime);
                _fadePhase = FadePhase.FadingIn;
                break;

            case FadePhase.FadingIn:
                if (!CS_ScreenFade.isClear) return;
                _fadePhase = FadePhase.None;
                if (_isCarrying) FinishCarry();
                break;
        }
    }

    private void FixedUpdate()
    {
        if (!_isCarrying) return;
        if (_fadePhase == FadePhase.Black || _fadePhase == FadePhase.FadingIn) return;   // もうタワーの上にいる(暗転が終わるのを待つ)

        _elapsed += Time.fixedDeltaTime;
        float t = Mathf.Clamp01(_elapsed / _duration);
        _rigidbody.MovePosition(GetArcPoint(Mathf.SmoothStep(0f, 1f, t)));

        // 暗転する時は、着いても暗転が進むまで待つ(操作できるようにするのは明るく戻ってから)
        if (t >= 1f && _fadePhase == FadePhase.None) FinishCarry();
    }

    private void Subscribe()
    {
        _progression = CS_SoloAreaProgression.instance;
        if (_progression != null) _progression.onAreaChanged += HandleAreaChanged;
        if (_progression != null) _progression.onAreaCleared += HandleAreaCleared;
    }

    private void Unsubscribe()
    {
        if (_progression == null) return;

        _progression.onAreaChanged -= HandleAreaChanged;
        _progression.onAreaCleared -= HandleAreaCleared;
        _progression = null;
    }

    private void HandleAreaCleared(CS_CrimeArea area)
    {
        _lastAreaCleared = true;
    }

    // エリアが決着して、次のエリアが始まった時(nextがnullなら全エリアが決着した)
    private void HandleAreaChanged(CS_CrimeArea next)
    {
        bool wasCleared = _lastAreaCleared;
        _lastAreaCleared = false;

        if (next == null) return;                              // 最後のエリアの後はリザルトへ進むので運ばない
        if (_carryOnlyWhenCleared && !wasCleared) return;
        if (!_player.isLocalPlayer || _isCarrying) return;

        _waitRemaining = _startDelay;
    }

    // ========================================
    // 運ぶ
    // ========================================

    private void StartCarry()
    {
        if (!TryGetTowerTop(out Vector3 towerTop)) return;

        if (_hide != null) _hide.ExitHide();   // SAで飛んでいる途中ならやめる

        _start = _rigidbody.position;
        _end = towerTop + Vector3.up * (GetFootOffset() + _landOffset);
        float topY = Mathf.Max(_start.y, _end.y) + _arcHeight;
        _control = new Vector3((_start.x + _end.x) * 0.5f, topY, (_start.z + _end.z) * 0.5f);

        float distance = Vector3.Distance(_start, _control) + Vector3.Distance(_control, _end);
        _duration = Mathf.Clamp(distance / _carrySpeed, _minDuration, Mathf.Max(_minDuration, _maxDuration));
        _elapsed = 0f;

        _player.SetCarried(true);
        if (_health != null) _health.SetInvincible(this, true);
        _rigidbody.linearVelocity = Vector3.zero;
        _wasKinematic = _rigidbody.isKinematic;
        _rigidbody.isKinematic = true;
        _isCarrying = true;

        if (_useFade)
        {
            CS_ScreenFade.FadeOut(_fadeOutTime);
            _fadePhase = FadePhase.FadingOut;
        }
    }

    // 暗転している間に、タワーの上へ移す(カメラもすぐ追いつかせる)
    private void WarpToEnd()
    {
        _elapsed = _duration;
        _rigidbody.position = _end;
        transform.position = _end;
        _player.SetCarried(true);   // カメラを今の位置からすぐ追わせる
    }

    private void FinishCarry()
    {
        _isCarrying = false;
        _rigidbody.isKinematic = _wasKinematic;
        if (!_rigidbody.isKinematic) _rigidbody.linearVelocity = Vector3.zero;
        if (_health != null) _health.SetInvincible(this, false);
        _player.SetCarried(false);
    }

    // 2次ベジェ曲線(出発 → 高い所 → タワーの上)の点
    private Vector3 GetArcPoint(float t)
    {
        float u = 1f - t;
        return u * u * _start + 2f * u * t * _control + t * t * _end;
    }

    // 運ぶ先(タワーの屋上)。_towerTopPointが無ければ、エリア分けの中心の真上から下へ調べる
    private bool TryGetTowerTop(out Vector3 position)
    {
        if (_towerTopPoint != null)
        {
            position = _towerTopPoint.position;
            return true;
        }

        CS_CrimeAreaLayout layout = FindAnyObjectByType<CS_CrimeAreaLayout>();
        if (layout == null)
        {
            position = Vector3.zero;
            return false;
        }

        Vector3 origin = layout.transform.position + Vector3.up * _searchHeight;
        RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, _searchHeight * 2f, _groundLayers, QueryTriggerInteraction.Ignore);
        float nearest = float.MaxValue;
        position = layout.transform.position;
        foreach (RaycastHit hit in hits)
        {
            if (hit.collider.transform.IsChildOf(transform)) continue;   // 自分の当たり判定は除く
            if (hit.distance >= nearest) continue;

            nearest = hit.distance;
            position = hit.point;
        }

        if (nearest == float.MaxValue) Debug.LogWarning("CS_PlayerTowerCarry: タワーの屋上が見つかりませんでした。Tower Top Pointを設定してください", this);
        return nearest != float.MaxValue;
    }

    // プレイヤーの位置(Rigidbodyの位置)から足元までの高さ
    private float GetFootOffset()
    {
        return _collider != null ? _rigidbody.position.y - _collider.bounds.min.y : 0f;
    }

    private void OnValidate()
    {
        _maxDuration = Mathf.Max(_minDuration, _maxDuration);
    }
}
