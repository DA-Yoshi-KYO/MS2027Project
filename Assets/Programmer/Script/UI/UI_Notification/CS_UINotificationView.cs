/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-10-10 | 初回作成
 * ================================================ */

using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 通知スロット1つ分の表示を担当するView。
///
/// ・通知タイプに応じてBackImageを切り替える
/// ・BackImageを中央から横方向へ展開する
/// ・展開後、文字を120%から100%へ拡縮する
/// ・帯の左右の端から、矢印を外側へ、フェードしながら動かす
///   (0.5秒で数個ずつ出す。1秒ほど置いて、もう一度出す)
/// ・表示時間の最後に、開いた時の逆再生で、中央へ閉じる
/// </summary>
public sealed class CS_UINotificationView :
    MonoBehaviour
{
    // =========================================================
    // 通知タイプごとの画像設定
    // =========================================================

    /// <summary>
    /// 通知タイプ1種類分の画像設定。
    /// </summary>
    [System.Serializable]
    private sealed class NotificationVisualSet
    {
        [SerializeField]
        private CSE_NotificationType _notificationType;

        [SerializeField]
        private Sprite _backSprite;

        public CSE_NotificationType notificationType =>
            _notificationType;

        public Sprite backSprite =>
            _backSprite;
    }

    /// <summary>
    /// 帯の画像と、それに合わせる矢印の画像の組み合わせ(1組ぶん)。
    /// 例: 白い帯 → 白い矢印 / 黄色い帯 → 黄色い矢印 / 赤い帯 → 赤い矢印
    /// </summary>
    [System.Serializable]
    private sealed class ArrowSpriteSet
    {
        [Tooltip("帯の画像(通知タイプや、時間通知で使う帯と同じもの)")]
        [SerializeField]
        private Sprite _backSprite;

        [Tooltip("その帯のときに使う矢印の画像")]
        [SerializeField]
        private Sprite _arrowSprite;

        public Sprite backSprite =>
            _backSprite;

        public Sprite arrowSprite =>
            _arrowSprite;
    }

    // =========================================================
    // Inspector
    // =========================================================

    [Header("UIパーツ")]

    [Tooltip("通知タイプごとに切り替える統合背景画像")]
    [SerializeField]
    private Image _backImage;

    [Tooltip("通知メッセージ")]
    [SerializeField]
    private TextMeshProUGUI _text;

    [Header("通知タイプごとの画像設定")]

    [SerializeField]
    private NotificationVisualSet[] _visualSets;

    [Header("表示アニメーション")]

    [Tooltip(
        "中央から横へ展開するBackImageのRectTransform"
    )]
    [SerializeField]
    private RectTransform _backAnimationRoot;

    [Tooltip(
        "120%から100%へ拡縮する文字のRectTransform"
    )]
    [SerializeField]
    private RectTransform _textAnimationRoot;

    [Tooltip("BackImageが展開する時間")]
    [Min(0.01f)]
    [SerializeField]
    private float _expandDuration = 0.25f;

    [Tooltip("文字が120%から100%へ戻る時間")]
    [Min(0.01f)]
    [SerializeField]
    private float _textScaleDuration = 0.18f;

    [Tooltip("文字表示開始時の倍率")]
    [Min(1f)]
    [SerializeField]
    private float _textStartScale = 1.2f;

    [Header("フェードアウト設定")]

    [Header("閉じる動き")]

    [Tooltip(
        "表示時間の最後に、帯が中央へ閉じる時間(開いた時の逆再生)。" +
        "Modelの残り時間がこの値より小さくなると、閉じ始める"
    )]
    [Min(0.01f)]
    [SerializeField]
    private float _closeDuration = 0.5f;

    [Header("矢印の演出")]

    [Tooltip(
        "左側から外へ動く矢印の元画像。帯の左端の位置に置き、" +
        "非表示のままにしておく(実行時に、この画像を複製して使う)"
    )]
    [SerializeField]
    private Image _leftArrowTemplate;

    [Tooltip(
        "右側から外へ動く矢印の元画像。帯の右端の位置に置き、" +
        "非表示のままにしておく"
    )]
    [SerializeField]
    private Image _rightArrowTemplate;

    [Tooltip(
        "帯の色に合わせて、矢印の画像を切り替える。" +
        "帯の画像と、矢印の画像を、1組ずつ入れる(白・黄・赤の3組)。" +
        "一致する組がないときは、元画像の画像のまま使う。" +
        "右側は、元画像のScale Xを-1にして、向きを反転させておく"
    )]
    [SerializeField]
    private ArrowSpriteSet[] _arrowSpriteSets;

    [Tooltip("1回に出す矢印の数(左右それぞれ)")]
    [Min(1)]
    [SerializeField]
    private int _arrowsPerBurst = 4;

    [Tooltip("1回ぶんの矢印を、出し終えるまでの時間(秒)")]
    [Min(0.01f)]
    [SerializeField]
    private float _burstDuration = 0.5f;

    [Tooltip(
        "矢印を出し始める時刻(表示してからの秒数)。" +
        "初期値は、最初に出して、0.5秒+1秒おいた1.5秒後に、もう一度出す"
    )]
    [SerializeField]
    private float[] _burstStartTimes = { 0f, 1.5f };

    [Tooltip("矢印1個が、消えるまでの時間(秒)")]
    [Min(0.01f)]
    [SerializeField]
    private float _arrowLifetime = 0.4f;

    [Tooltip("矢印1個が、外側へ動く距離(ピクセル)")]
    [Min(0f)]
    [SerializeField]
    private float _arrowTravel = 120f;

    // =========================================================
    // 内部フィールド
    // =========================================================

    private CanvasGroup _canvasGroup;

    private Coroutine _showAnimationCoroutine;

    private Vector3 _backInitialScale =
        Vector3.one;

    private Vector3 _textInitialScale =
        Vector3.one;

    private bool _isVisible;

    // 今の帯に合わせて選んだ矢印の画像(なければnull)
    private Sprite _currentArrowSprite;

    // 閉じる動きの最中か
    private bool _isClosing;

    // 表示してからの経過時間(矢印を出す時刻の判定に使う)
    private float _showElapsed;

    // 矢印を出す時刻の一覧(昇順)と、次に出す番号
    private readonly List<float> _emitTimes = new();
    private int _emitCursor;

    // 矢印1個ぶんの、実行中の状態
    private sealed class ArrowInstance
    {
        public Image template;
        public RectTransform rect;
        public Image image;
        public float startX;
        public float direction;
        public float baseAlpha;
        public float age;
        public bool isActive;
    }

    private readonly List<ArrowInstance> _arrows = new();

    // =========================================================
    // 初期化
    // =========================================================

    private void Awake()
    {
        _canvasGroup =
            GetComponent<CanvasGroup>();

        if (_canvasGroup == null)
        {
            _canvasGroup =
                gameObject.AddComponent<CanvasGroup>();
        }

        _canvasGroup.interactable = false;
        _canvasGroup.blocksRaycasts = false;

        if (_backImage != null)
        {
            _backImage.raycastTarget = false;
        }

        if (_text != null)
        {
            _text.raycastTarget = false;
        }

        // 未設定の場合はBackImage自身を使用する。
        if (_backAnimationRoot == null &&
            _backImage != null)
        {
            _backAnimationRoot =
                _backImage.rectTransform;
        }

        // 未設定の場合はText自身を使用する。
        if (_textAnimationRoot == null &&
            _text != null)
        {
            _textAnimationRoot =
                _text.rectTransform;
        }

        if (_backAnimationRoot != null)
        {
            // 中央から左右へ展開させる。
            _backAnimationRoot.pivot =
                new Vector2(0.5f, 0.5f);

            _backInitialScale =
                _backAnimationRoot.localScale;
        }

        if (_textAnimationRoot != null)
        {
            _textInitialScale =
                _textAnimationRoot.localScale;
        }

        PrepareArrowTemplate(_leftArrowTemplate);
        PrepareArrowTemplate(_rightArrowTemplate);

        _isVisible = false;

        SetVisible(false);
        ResetAnimationState();
    }

    /// <summary>矢印の元画像は、いつも非表示にしておく。</summary>
    private static void PrepareArrowTemplate(Image template)
    {
        if (template == null)
        {
            return;
        }

        template.raycastTarget = false;
        template.gameObject.SetActive(false);
    }

    // =========================================================
    // 通知表示
    // =========================================================

    /// <summary>
    /// 通知を表示し、表示アニメーションを再生する。
    /// </summary>
    public void Show(
        CS_NotificationData data)
    {
        if (data == null)
        {
            Hide();
            return;
        }

        ApplyVisual(
            data // 変更: data.type → data
        );

        ApplyMessage(
            data.message
        );

        StopShowAnimation();

        SetVisible(true);

        _isClosing = false;

        ClearArrows();
        BuildEmitSchedule();

        _showAnimationCoroutine =
            StartCoroutine(
                PlayShowAnimation()
            );
    }

    /// <summary>
    /// 表示中の通知内容を更新する。
    ///
    /// キル通知の結合やカウントダウン更新用。
    /// 表示アニメーションは再生せず、
    /// 文字と画像を更新してフェードを戻す。
    /// </summary>
    public void UpdateMessage(
        CS_NotificationData data)
    {
        if (data == null)
        {
            return;
        }

        ApplyVisual(
            data // 変更: data.type → data
        );

        ApplyMessage(
            data.message
        );

        if (_canvasGroup != null)
        {
            _canvasGroup.alpha = 1f;
        }

        if (_text != null)
        {
            _text.gameObject.SetActive(true);
        }
    }

    /// <summary>
    /// 通知を非表示にする。
    /// </summary>
    public void Hide()
    {
        StopShowAnimation();

        _isClosing = false;

        ClearArrows();

        ResetAnimationState();

        SetVisible(false);
    }

    // =========================================================
    // 表示アニメーション
    // =========================================================

    /// <summary>
    /// 通知表示アニメーション。
    ///
    /// 1. BackImageを中央から横へ展開する
    /// 2. 展開後に文字を表示する
    /// 3. 文字を120%から100%へ戻す
    /// </summary>
    private IEnumerator PlayShowAnimation()
    {
        // -----------------------------------------------------
        // 初期状態
        // -----------------------------------------------------

        if (_backAnimationRoot != null)
        {
            _backAnimationRoot.localScale =
                new Vector3(
                    0f,
                    _backInitialScale.y,
                    _backInitialScale.z
                );
        }

        if (_text != null)
        {
            _text.gameObject.SetActive(false);
        }

        if (_textAnimationRoot != null)
        {
            _textAnimationRoot.localScale =
                GetTextScale(
                    _textStartScale
                );
        }

        // -----------------------------------------------------
        // BackImageを中央から展開
        // -----------------------------------------------------

        float elapsed = 0f;

        while (elapsed < _expandDuration)
        {
            if (!_isVisible)
            {
                yield break;
            }

            elapsed +=
                Time.unscaledDeltaTime;

            float rate =
                Mathf.Clamp01(
                    elapsed /
                    _expandDuration
                );

            // EaseInCubic
            // 前半はゆっくり、後半ほど動きを強くする。
            float easedRate =
                rate *
                rate *
                rate;

            if (_backAnimationRoot != null)
            {
                _backAnimationRoot.localScale =
                    new Vector3(
                        _backInitialScale.x *
                        easedRate,

                        _backInitialScale.y,

                        _backInitialScale.z
                    );
            }

            yield return null;
        }

        if (!_isVisible)
        {
            yield break;
        }

        if (_backAnimationRoot != null)
        {
            _backAnimationRoot.localScale =
                _backInitialScale;
        }

        // -----------------------------------------------------
        // 文字を表示
        // -----------------------------------------------------

        if (_text != null)
        {
            _text.gameObject.SetActive(true);
        }

        if (_textAnimationRoot == null)
        {
            _showAnimationCoroutine = null;
            yield break;
        }

        // -----------------------------------------------------
        // 文字を120%から100%へ戻す
        // -----------------------------------------------------

        elapsed = 0f;

        Vector3 startScale =
            GetTextScale(
                _textStartScale
            );

        Vector3 targetScale =
            _textInitialScale;

        while (elapsed < _textScaleDuration)
        {
            if (!_isVisible)
            {
                yield break;
            }

            elapsed +=
                Time.unscaledDeltaTime;

            float rate =
                Mathf.Clamp01(
                    elapsed /
                    _textScaleDuration
                );

            // SmoothStep。
            // 120%から100%へ滑らかに収束させる。
            float easedRate =
                rate *
                rate *
                (3f - 2f * rate);

            _textAnimationRoot.localScale =
                Vector3.LerpUnclamped(
                    startScale,
                    targetScale,
                    easedRate
                );

            yield return null;
        }

        if (_isVisible &&
            _textAnimationRoot != null)
        {
            _textAnimationRoot.localScale =
                targetScale;
        }

        _showAnimationCoroutine = null;
    }

    /// <summary>
    /// 初期Scaleを基準にした文字倍率を取得する。
    /// </summary>
    private Vector3 GetTextScale(
        float scaleMultiplier)
    {
        return new Vector3(
            _textInitialScale.x *
            scaleMultiplier,

            _textInitialScale.y *
            scaleMultiplier,

            _textInitialScale.z
        );
    }

    /// <summary>
    /// 表示アニメーションを停止する。
    /// </summary>
    private void StopShowAnimation()
    {
        if (_showAnimationCoroutine == null)
        {
            return;
        }

        StopCoroutine(
            _showAnimationCoroutine
        );

        _showAnimationCoroutine = null;
    }

    /// <summary>
    /// 背景と文字を通常のScaleへ戻す。
    /// </summary>
    private void ResetAnimationState()
    {
        if (_backAnimationRoot != null)
        {
            _backAnimationRoot.localScale =
                _backInitialScale;
        }

        if (_textAnimationRoot != null)
        {
            _textAnimationRoot.localScale =
                _textInitialScale;
        }
    }

    // =========================================================
    // BackImage切り替え
    // =========================================================

    /// <summary>
    /// 追加: 通知データに対応するBackImageを適用する。
    /// 時間通知で帯画像が指定されていればそれを使い、
    /// 指定がなければ通知タイプごとの画像を使う。
    /// </summary>
    private void ApplyVisual(
        CS_NotificationData data)
    {
        if (data.type == CSE_NotificationType.TimeAlert &&
            data.backSprite != null)
        {
            SetBackSprite(data.backSprite);
            return;
        }

        ApplyVisual(
            data.type
        );
    }

    /// <summary>
    /// 通知タイプに対応するBackImageを適用する。
    /// </summary>
    private void ApplyVisual(
        CSE_NotificationType notificationType)
    {
        NotificationVisualSet visualSet =
            FindVisualSet(
                notificationType
            );

        if (visualSet == null)
        {
            Debug.LogWarning(
                $"{nameof(CS_UINotificationView)}: " +
                "通知画像の設定がありません: " +
                $"{notificationType}",
                this
            );

            SetBackSprite(null);

            return;
        }

        SetBackSprite(
            visualSet.backSprite
        );
    }

    /// <summary>
    /// 通知タイプに対応する画像設定を探す。
    /// </summary>
    private NotificationVisualSet FindVisualSet(
        CSE_NotificationType notificationType)
    {
        if (_visualSets == null)
        {
            return null;
        }

        for (int i = 0;
             i < _visualSets.Length;
             i++)
        {
            NotificationVisualSet visualSet =
                _visualSets[i];

            if (visualSet == null)
            {
                continue;
            }

            if (visualSet.notificationType ==
                notificationType)
            {
                return visualSet;
            }
        }

        return null;
    }

    /// <summary>
    /// BackImageへSpriteを設定する。
    /// </summary>
    private void SetBackSprite(
        Sprite sprite)
    {
        if (_backImage == null)
        {
            return;
        }

        _backImage.sprite = sprite;
        _backImage.enabled = sprite != null;

        // 帯の色に合わせた矢印の画像を選んでおく
        _currentArrowSprite =
            FindArrowSprite(sprite);
    }

    /// <summary>帯の画像に対応する矢印の画像を探す。なければnull。</summary>
    private Sprite FindArrowSprite(
        Sprite backSprite)
    {
        if (backSprite == null ||
            _arrowSpriteSets == null)
        {
            return null;
        }

        for (int i = 0;
             i < _arrowSpriteSets.Length;
             i++)
        {
            ArrowSpriteSet set =
                _arrowSpriteSets[i];

            if (set != null &&
                set.backSprite == backSprite)
            {
                return set.arrowSprite;
            }
        }

        return null;
    }

    // =========================================================
    // テキスト
    // =========================================================

    /// <summary>
    /// 通知メッセージを設定する。
    /// </summary>
    private void ApplyMessage(
        string message)
    {
        if (_text == null)
        {
            return;
        }

        _text.text =
            string.IsNullOrEmpty(message)
                ? string.Empty
                : message;
    }

    // =========================================================
    // 閉じる動き(開いた時の逆再生)
    // =========================================================

    /// <summary>
    /// Modelの残り時間に応じて、帯を中央へ閉じる。
    /// Presenterから毎フレーム呼ばれる(呼び出しの形は、これまでと同じ)。
    ///
    /// ・残り時間が _closeDuration 以上: 開いたまま
    /// ・残り時間が _closeDuration より小さい: 開いた時の逆再生で閉じる
    /// ・残り時間が0以下: 非表示にする
    /// 残り時間が、キルの結合などで増えたときは、閉じかけていても、開いた状態に戻る。
    /// </summary>
    public void UpdateFade(
        float remainTime)
    {
        if (_canvasGroup == null ||
            !_isVisible)
        {
            return;
        }

        if (remainTime <= 0f)
        {
            Hide();
            return;
        }

        if (remainTime < _closeDuration)
        {
            // 開く動きがまだ終わっていないときは、そちらを優先する
            if (_showAnimationCoroutine != null)
            {
                return;
            }

            float closeProgress =
                1f -
                remainTime /
                _closeDuration;

            ApplyClose(closeProgress);

            _isClosing = true;

            return;
        }

        if (_isClosing)
        {
            RestoreOpenState();
            _isClosing = false;
        }

        _canvasGroup.alpha = 1f;
    }

    /// <summary>
    /// 閉じる動きを反映する。
    /// 帯は、開く動き(EaseInCubic)の逆再生で、中央へ縮む。
    /// 文字は、帯と同じ割合で小さくなり、最後に消える。
    /// </summary>
    private void ApplyClose(float closeProgress)
    {
        closeProgress =
            Mathf.Clamp01(closeProgress);

        // 開く動きの rate を、1 から 0 へ戻す
        float rate =
            1f -
            closeProgress;

        float easedRate =
            rate *
            rate *
            rate;

        if (_backAnimationRoot != null)
        {
            _backAnimationRoot.localScale =
                new Vector3(
                    _backInitialScale.x *
                    easedRate,

                    _backInitialScale.y,

                    _backInitialScale.z
                );
        }

        // 文字も、帯と同じ縮み方(easedRate)にそろえる。
        // 違う縮み方だと、帯が閉じたあとも、文字だけが残ってしまう。
        if (_textAnimationRoot != null)
        {
            _textAnimationRoot.localScale =
                GetTextScale(easedRate);
        }

        // 小さくなりすぎた文字は、消す(帯より先に、見えなくなる)
        if (_text != null)
        {
            _text.gameObject.SetActive(
                easedRate > 0.08f
            );
        }
    }

    /// <summary>閉じかけた状態から、開いた状態に戻す。</summary>
    private void RestoreOpenState()
    {
        if (_backAnimationRoot != null)
        {
            _backAnimationRoot.localScale =
                _backInitialScale;
        }

        if (_textAnimationRoot != null)
        {
            _textAnimationRoot.localScale =
                _textInitialScale;
        }

        if (_text != null)
        {
            _text.gameObject.SetActive(true);
        }
    }

    // =========================================================
    // 矢印の演出
    // =========================================================

    private void Update()
    {
        if (!_isVisible)
        {
            return;
        }

        float deltaTime =
            Time.unscaledDeltaTime;

        _showElapsed += deltaTime;

        EmitArrows();
        UpdateArrows(deltaTime);
    }

    /// <summary>
    /// 矢印を出す時刻の一覧を作る。
    /// 「出し始める時刻」ごとに、「1回に出す数」を、「出し終えるまでの時間」で等間隔に並べる。
    /// </summary>
    private void BuildEmitSchedule()
    {
        _emitTimes.Clear();
        _emitCursor = 0;
        _showElapsed = 0f;

        if (_burstStartTimes == null)
        {
            return;
        }

        int perBurst =
            Mathf.Max(
                1,
                _arrowsPerBurst
            );

        float interval =
            _burstDuration /
            perBurst;

        for (int i = 0;
             i < _burstStartTimes.Length;
             i++)
        {
            for (int j = 0;
                 j < perBurst;
                 j++)
            {
                _emitTimes.Add(
                    _burstStartTimes[i] +
                    interval * j
                );
            }
        }

        _emitTimes.Sort();
    }

    /// <summary>出す時刻になった矢印を、左右1個ずつ出す。閉じている最中は出さない。</summary>
    private void EmitArrows()
    {
        while (_emitCursor < _emitTimes.Count &&
               _showElapsed >= _emitTimes[_emitCursor])
        {
            if (!_isClosing)
            {
                SpawnArrow(
                    _leftArrowTemplate,
                    -1f
                );

                SpawnArrow(
                    _rightArrowTemplate,
                    1f
                );
            }

            _emitCursor++;
        }
    }

    /// <summary>
    /// 元画像の位置から、外側へ動く矢印を1個出す。
    /// 使い終わった矢印は、使い回す。
    /// </summary>
    private void SpawnArrow(
        Image template,
        float direction)
    {
        if (template == null)
        {
            return;
        }

        ArrowInstance arrow =
            FindFreeArrow(template);

        if (arrow == null)
        {
            GameObject arrowObject =
                Instantiate(
                    template.gameObject,
                    template.transform.parent
                );

            arrow =
                new ArrowInstance
                {
                    template = template,
                    rect = arrowObject.transform as RectTransform,
                    image = arrowObject.GetComponent<Image>(),
                };

            if (arrow.rect == null ||
                arrow.image == null)
            {
                Destroy(arrowObject);
                return;
            }

            arrow.image.raycastTarget = false;

            // 元画像のすぐ後ろに置く(文字より下になる位置を保つ)
            arrow.rect.SetSiblingIndex(
                template.transform.GetSiblingIndex() + 1
            );

            _arrows.Add(arrow);
        }

        RectTransform templateRect =
            template.rectTransform;

        arrow.startX =
            templateRect.anchoredPosition.x;

        arrow.direction = direction;
        // 帯の色に合わせた画像にする(なければ元画像のまま)
        arrow.image.sprite =
            _currentArrowSprite != null
                ? _currentArrowSprite
                : template.sprite;

        arrow.baseAlpha = template.color.a;
        arrow.age = 0f;
        arrow.isActive = true;

        arrow.rect.anchoredPosition =
            templateRect.anchoredPosition;

        arrow.rect.gameObject.SetActive(true);

        SetArrowAlpha(
            arrow,
            arrow.baseAlpha
        );
    }

    private ArrowInstance FindFreeArrow(Image template)
    {
        for (int i = 0;
             i < _arrows.Count;
             i++)
        {
            if (!_arrows[i].isActive &&
                _arrows[i].template == template)
            {
                return _arrows[i];
            }
        }

        return null;
    }

    /// <summary>矢印を、外側へ動かしながら、フェードアウトさせる。</summary>
    private void UpdateArrows(float deltaTime)
    {
        for (int i = 0;
             i < _arrows.Count;
             i++)
        {
            ArrowInstance arrow =
                _arrows[i];

            if (!arrow.isActive)
            {
                continue;
            }

            arrow.age += deltaTime;

            float rate =
                Mathf.Clamp01(
                    arrow.age /
                    _arrowLifetime
                );

            // 最初は速く、だんだんゆっくり外へ動く
            float easedRate =
                1f -
                (1f - rate) *
                (1f - rate);

            Vector2 position =
                arrow.rect.anchoredPosition;

            position.x =
                arrow.startX +
                arrow.direction *
                _arrowTravel *
                easedRate;

            arrow.rect.anchoredPosition =
                position;

            SetArrowAlpha(
                arrow,
                arrow.baseAlpha *
                (1f - rate)
            );

            if (rate >= 1f)
            {
                arrow.isActive = false;
                arrow.rect.gameObject.SetActive(false);
            }
        }
    }

    private static void SetArrowAlpha(
        ArrowInstance arrow,
        float alpha)
    {
        Color color =
            arrow.image.color;

        color.a =
            Mathf.Clamp01(alpha);

        arrow.image.color = color;
    }

    /// <summary>出ている矢印を、すべて消す。</summary>
    private void ClearArrows()
    {
        for (int i = 0;
             i < _arrows.Count;
             i++)
        {
            ArrowInstance arrow =
                _arrows[i];

            arrow.isActive = false;

            if (arrow.rect != null)
            {
                arrow.rect.gameObject.SetActive(false);
            }
        }

        _emitTimes.Clear();
        _emitCursor = 0;
        _showElapsed = 0f;
    }

    // =========================================================
    // 表示状態
    // =========================================================

    /// <summary>
    /// 通知スロットの表示状態を変更する。
    /// </summary>
    private void SetVisible(bool visible)
    {
        _isVisible = visible;

        if (_canvasGroup == null)
        {
            return;
        }

        _canvasGroup.alpha =
            visible ? 1f : 0f;

        // 通知UIは入力を受け取らない。
        _canvasGroup.interactable = false;
        _canvasGroup.blocksRaycasts = false;
    }

    // =========================================================
    // Unityイベント
    // =========================================================

    private void OnDisable()
    {
        StopShowAnimation();
        ResetAnimationState();
        ClearArrows();

        _isClosing = false;
        _isVisible = false;
    }

    private void OnDestroy()
    {
        StopShowAnimation();
    }

    // =========================================================
    // Inspector値の補正
    // =========================================================

    private void OnValidate()
    {
        _expandDuration =
            Mathf.Max(
                0.01f,
                _expandDuration
            );

        _textScaleDuration =
            Mathf.Max(
                0.01f,
                _textScaleDuration
            );

        _textStartScale =
            Mathf.Max(
                1f,
                _textStartScale
            );

        _closeDuration =
            Mathf.Max(
                0.01f,
                _closeDuration
            );

        _arrowsPerBurst =
            Mathf.Max(
                1,
                _arrowsPerBurst
            );

        _burstDuration =
            Mathf.Max(
                0.01f,
                _burstDuration
            );

        _arrowLifetime =
            Mathf.Max(
                0.01f,
                _arrowLifetime
            );

        _arrowTravel =
            Mathf.Max(
                0f,
                _arrowTravel
            );
    }
}