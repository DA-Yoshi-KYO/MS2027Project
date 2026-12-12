/* ================================================
 * Hpの描画の処理
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-09-24 | 初回作成
 * ================================================ */

using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// プレイヤーHPの描画を担当するView。
///
/// ・キャラクターごとに満タンハートと黒ハートを持つ
/// ・HP減少時、満タンハートの赤が上から下へ減っていき、背面の黒ハートが見えるようになる
/// ・複数のハートが減る場合は、右(後ろ)のハートから順に少しずつ遅らせて減らす
/// ・上下の振動は任意(初期は無効)。有効にすると、減り始める前に振動する
/// ・HP回復時、満タンハートを即時表示する
/// ・HeartSlotは実行時に自動生成する
/// </summary>
public class CS_UIPlayerHpView :
    CS_BaseView<CS_UIPlayerHpPresenter>
{
    // =========================================================
    // キャラクターごとのハート設定
    // =========================================================

    [System.Serializable]
    public sealed class HeartSet
    {
        [SerializeField]
        private CSE_CharacterType _characterType;

        [SerializeField]
        private GameObject _fullHeartPrefab;

        [SerializeField]
        private GameObject _emptyHeartPrefab;

        public CSE_CharacterType characterType =>
            _characterType;

        public GameObject fullHeartPrefab =>
            _fullHeartPrefab;

        public GameObject emptyHeartPrefab =>
            _emptyHeartPrefab;
    }

    // =========================================================
    // Inspector
    // =========================================================

    [Header("ハートアイコンの親")]
    [SerializeField]
    private Transform _heartsRoot;

    [Header("キャラクターごとのハートPrefab")]
    [SerializeField]
    private HeartSet[] _heartSets;

    [Header("被弾アニメーション(赤が上から下へ減る)")]

    [Tooltip("赤が上から下へ減りきるまでの時間(秒)")]
    [Min(0.01f)]
    [SerializeField]
    private float _drainDuration = 0.5f;

    [Tooltip("減り方の強さ。1で一定の速さ、大きいほど最初に速く減り、終わりがゆっくりになる")]
    [Range(1f, 4f)]
    [SerializeField]
    private float _drainEasePower = 2f;

    [Tooltip("複数のハートが減るとき、次のハートが減り始めるまでの遅れ(秒)。0なら同時")]
    [Min(0f)]
    [SerializeField]
    private float _drainStagger = 0.08f;

    [Header("被弾時の振動(任意)")]

    [Tooltip("trueの場合、減り始める前に上下へ振動する")]
    [SerializeField]
    private bool _useShake = false;

    [Tooltip("上下に揺れる時間")]
    [Min(0.01f)]
    [SerializeField]
    private float _shakeDuration = 0.18f;

    [Tooltip("上下に動く最大距離")]
    [Min(0f)]
    [SerializeField]
    private float _shakeDistance = 10f;

    [Tooltip("1秒間に上下へ振動する回数")]
    [Min(0f)]
    [SerializeField]
    private float _shakeFrequency = 35f;

    // =========================================================
    // ハート1個分の情報
    // =========================================================

    private sealed class HeartInstance
    {
        private readonly GameObject _slotObject;

        private readonly GameObject _fullObject;

        private readonly GameObject _emptyObject;

        private readonly RectTransform _fullRect;

        private readonly CanvasGroup _fullCanvasGroup;

        // 赤が減る表示に使うImage。fillAmountを1から0へ動かす。
        private readonly List<Image> _fillImages;

        private readonly Vector2 _initialPosition;

        private Coroutine _damageCoroutine;

        public GameObject slotObject =>
            _slotObject;

        public GameObject fullObject =>
            _fullObject;

        public GameObject emptyObject =>
            _emptyObject;

        public RectTransform fullRect =>
            _fullRect;

        public CanvasGroup fullCanvasGroup =>
            _fullCanvasGroup;

        public List<Image> fillImages =>
            _fillImages;

        public Vector2 initialPosition =>
            _initialPosition;

        public Coroutine damageCoroutine
        {
            get => _damageCoroutine;
            set => _damageCoroutine = value;
        }

        public HeartInstance(
            GameObject slotObject,
            GameObject fullObject,
            GameObject emptyObject,
            RectTransform fullRect,
            CanvasGroup fullCanvasGroup,
            List<Image> fillImages,
            Vector2 initialPosition)
        {
            _slotObject = slotObject;
            _fullObject = fullObject;
            _emptyObject = emptyObject;

            _fullRect = fullRect;
            _fullCanvasGroup = fullCanvasGroup;
            _fillImages = fillImages;

            _initialPosition = initialPosition;
            _damageCoroutine = null;
        }
    }

    // =========================================================
    // 内部フィールド
    // =========================================================

    private readonly List<HeartInstance> _hearts =
        new List<HeartInstance>();

    private HeartSet _currentHeartSet;

    private int _currentMaxHp = -1;

    private int _previousHp = -1;

    // =========================================================
    // CS_BaseView
    // =========================================================

    public override void SetPresenter(
        CS_UIPlayerHpPresenter presenter)
    {
        base.SetPresenter(presenter);
    }

    // =========================================================
    // キャラクター切り替え
    // =========================================================

    /// <summary>
    /// 表示するキャラクターを設定する。
    /// キャラクターが変化した場合はハートを作り直す。
    /// </summary>
    public void SetCharacter(
        CSE_CharacterType characterType)
    {
        HeartSet heartSet =
            FindHeartSet(characterType);

        if (heartSet == _currentHeartSet)
        {
            return;
        }

        _currentHeartSet = heartSet;

        ClearHearts();

        _currentMaxHp = -1;
        _previousHp = -1;
    }

    /// <summary>
    /// キャラクターに対応するハート設定を取得する。
    /// </summary>
    private HeartSet FindHeartSet(
        CSE_CharacterType characterType)
    {
        if (_heartSets == null)
        {
            Debug.LogWarning(
                $"{nameof(CS_UIPlayerHpView)}: " +
                "HeartSetsが設定されていません。",
                this
            );

            return null;
        }

        for (int i = 0;
             i < _heartSets.Length;
             i++)
        {
            HeartSet heartSet =
                _heartSets[i];

            if (heartSet == null)
            {
                continue;
            }

            if (heartSet.characterType ==
                characterType)
            {
                return heartSet;
            }
        }

        Debug.LogWarning(
            $"{nameof(CS_UIPlayerHpView)}: " +
            $"ハート設定がありません: {characterType}",
            this
        );

        return null;
    }

    // =========================================================
    // HP描画
    // =========================================================

    /// <summary>
    /// HP表示を更新する。
    /// HPが減少した場合は被弾アニメーションを再生する。
    /// </summary>
    public void UpdateHp(
        int hp,
        int max)
    {
        if (_currentHeartSet == null)
        {
            return;
        }

        max = Mathf.Max(0, max);
        hp = Mathf.Clamp(hp, 0, max);

        // 初回表示、または最大HPが変わった場合。
        if (max != _currentMaxHp)
        {
            RebuildHearts(max);

            _currentMaxHp = max;
            _previousHp = hp;

            ApplyHpImmediately(hp);

            return;
        }

        if (_previousHp < 0)
        {
            _previousHp = hp;

            ApplyHpImmediately(hp);

            return;
        }

        if (hp < _previousHp)
        {
            PlayDamageAnimations(
                previousHp: _previousHp,
                currentHp: hp
            );
        }
        else if (hp > _previousHp)
        {
            ApplyRecovery(
                previousHp: _previousHp,
                currentHp: hp
            );
        }

        _previousHp = hp;
    }

    // =========================================================
    // 被弾アニメーション
    // =========================================================

    /// <summary>
    /// HP減少分のハートに被弾アニメーションを再生する。
    ///
    /// 5から4の場合はindex 4、
    /// 5から3の場合はindex 4とindex 3が対象になる。
    /// 右(後ろ)のハートから順に、_drainStagger秒ずつ遅らせて減らす。
    /// </summary>
    private void PlayDamageAnimations(
        int previousHp,
        int currentHp)
    {
        int order = 0;

        for (int i = previousHp - 1;
             i >= currentHp;
             i--, order++)
        {
            if (i < 0 ||
                i >= _hearts.Count)
            {
                continue;
            }

            HeartInstance heart =
                _hearts[i];

            StopHeartAnimation(heart);

            heart.damageCoroutine =
                StartCoroutine(
                    PlayDamageAnimation(
                        heart,
                        order * _drainStagger
                    )
                );
        }
    }

    /// <summary>
    /// ハート1個分の被弾アニメーション。
    ///
    /// 1. 順番待ち(複数のハートが減る場合のみ)
    /// 2. 上下に振動する(_useShakeがtrueの場合のみ)
    /// 3. 通常ハートの赤が、上から下へ減っていく
    /// 4. 背面の黒ハートだけを残す
    /// </summary>
    private IEnumerator PlayDamageAnimation(
        HeartInstance heart,
        float startDelay)
    {
        if (!IsHeartValid(heart))
        {
            if (heart != null)
            {
                heart.damageCoroutine = null;
            }

            yield break;
        }

        // 黒Verを背面に表示しておく。
        heart.emptyObject.SetActive(true);

        // 通常Verを前面に、満タンの状態で表示する。
        heart.fullObject.SetActive(true);

        heart.fullCanvasGroup.alpha = 1f;

        SetFill(heart, 1f);

        heart.fullRect.anchoredPosition =
            heart.initialPosition;

        // -----------------------------------------------------
        // 順番待ち
        // -----------------------------------------------------

        float elapsed = 0f;

        while (elapsed < startDelay)
        {
            if (!IsHeartValid(heart))
            {
                yield break;
            }

            elapsed +=
                Time.unscaledDeltaTime;

            yield return null;
        }

        // -----------------------------------------------------
        // 上下振動(任意)
        // -----------------------------------------------------

        if (_useShake)
        {
            elapsed = 0f;

            while (elapsed < _shakeDuration)
            {
                if (!IsHeartValid(heart))
                {
                    yield break;
                }

                elapsed +=
                    Time.unscaledDeltaTime;

                float shakeRate =
                    Mathf.Clamp01(
                        elapsed /
                        _shakeDuration
                    );

                // 時間経過に合わせて、
                // 振動の強さを徐々に小さくする。
                float strength =
                    1f - shakeRate;

                float offsetY =
                    Mathf.Sin(
                        elapsed *
                        _shakeFrequency *
                        Mathf.PI *
                        2f
                    ) *
                    _shakeDistance *
                    strength;

                // X座標は変えず、
                // Y座標だけを上下へ動かす。
                heart.fullRect.anchoredPosition =
                    heart.initialPosition +
                    new Vector2(
                        0f,
                        offsetY
                    );

                yield return null;
            }

            if (!IsHeartValid(heart))
            {
                yield break;
            }

            // 振動終了後は元の位置へ戻す。
            heart.fullRect.anchoredPosition =
                heart.initialPosition;
        }

        // -----------------------------------------------------
        // 赤が上から下へ減る
        // -----------------------------------------------------

        elapsed = 0f;

        while (elapsed < _drainDuration)
        {
            if (!IsHeartValid(heart))
            {
                yield break;
            }

            elapsed +=
                Time.unscaledDeltaTime;

            float rate =
                Mathf.Clamp01(
                    elapsed /
                    _drainDuration
                );

            // 最初に速く減り、終わりに向かってゆっくりになる。
            float easedRate =
                1f -
                Mathf.Pow(
                    1f - rate,
                    _drainEasePower
                );

            // 下を基準に塗りつぶしているので、
            // fillAmountが減ると、上から赤が消えていく。
            SetFill(
                heart,
                1f - easedRate
            );

            yield return null;
        }

        if (!IsHeartValid(heart))
        {
            yield break;
        }

        heart.fullRect.anchoredPosition =
            heart.initialPosition;

        SetFill(heart, 0f);

        heart.fullObject.SetActive(false);

        // 最後は黒Verだけを残す。
        heart.emptyObject.SetActive(true);

        heart.damageCoroutine = null;
    }

    /// <summary>
    /// 通常ハートの赤い部分の残り具合を設定する。
    /// 1で満タン、0で空。
    /// </summary>
    private static void SetFill(
        HeartInstance heart,
        float amount)
    {
        if (heart == null ||
            heart.fillImages == null)
        {
            return;
        }

        for (int i = 0;
             i < heart.fillImages.Count;
             i++)
        {
            Image image =
                heart.fillImages[i];

            if (image == null)
            {
                continue;
            }

            image.fillAmount = amount;
        }
    }

    /// <summary>
    /// 通常ハート内のImageを、下から上へ塗りつぶす形式にする。
    /// 設定した順に、赤が上から下へ減るようになる。
    /// 画像(Sprite)が設定されていないImageは対象外。
    /// </summary>
    private static List<Image> PrepareFillImages(
        GameObject fullObject)
    {
        var fillImages =
            new List<Image>();

        Image[] images =
            fullObject.GetComponentsInChildren<
                Image
            >(true);

        for (int i = 0;
             i < images.Length;
             i++)
        {
            Image image =
                images[i];

            if (image == null ||
                image.sprite == null)
            {
                continue;
            }

            image.type =
                Image.Type.Filled;

            image.fillMethod =
                Image.FillMethod.Vertical;

            image.fillOrigin =
                (int)Image.OriginVertical.Bottom;

            image.fillAmount = 1f;

            fillImages.Add(image);
        }

        return fillImages;
    }

    // =========================================================
    // HP回復
    // =========================================================

    /// <summary>
    /// 回復したHPに対応するハートを即時復元する。
    /// </summary>
    private void ApplyRecovery(
        int previousHp,
        int currentHp)
    {
        for (int i = previousHp;
             i < currentHp;
             i++)
        {
            if (i < 0 ||
                i >= _hearts.Count)
            {
                continue;
            }

            HeartInstance heart =
                _hearts[i];

            if (!IsHeartValid(heart))
            {
                continue;
            }

            StopHeartAnimation(heart);

            heart.fullRect.anchoredPosition =
                heart.initialPosition;

            heart.fullCanvasGroup.alpha = 1f;

            SetFill(heart, 1f);

            heart.fullObject.SetActive(true);
            heart.emptyObject.SetActive(false);
        }
    }

    // =========================================================
    // HP即時反映
    // =========================================================

    /// <summary>
    /// アニメーションを使用せず現在HPを反映する。
    /// 初回表示や最大HP変更時に使用する。
    /// </summary>
    private void ApplyHpImmediately(int hp)
    {
        for (int i = 0;
             i < _hearts.Count;
             i++)
        {
            HeartInstance heart =
                _hearts[i];

            if (!IsHeartValid(heart))
            {
                continue;
            }

            StopHeartAnimation(heart);

            bool isFull =
                i < hp;

            heart.fullRect.anchoredPosition =
                heart.initialPosition;

            heart.fullCanvasGroup.alpha = 1f;

            SetFill(heart, 1f);

            heart.fullObject.SetActive(isFull);

            heart.emptyObject.SetActive(
                !isFull
            );
        }
    }

    // =========================================================
    // ハート生成
    // =========================================================

    /// <summary>
    /// 最大HPの数だけHeartSlotを生成する。
    /// 各スロット内に黒ハートと通常ハートを重ねる。
    /// </summary>
    private void RebuildHearts(int max)
    {
        ClearHearts();

        if (_heartsRoot == null)
        {
            Debug.LogError(
                $"{nameof(CS_UIPlayerHpView)}: " +
                "HeartsRootが設定されていません。",
                this
            );

            return;
        }

        if (_currentHeartSet == null)
        {
            return;
        }

        GameObject fullHeartPrefab =
            _currentHeartSet.fullHeartPrefab;

        GameObject emptyHeartPrefab =
            _currentHeartSet.emptyHeartPrefab;

        if (fullHeartPrefab == null ||
            emptyHeartPrefab == null)
        {
            Debug.LogError(
                $"{nameof(CS_UIPlayerHpView)}: " +
                "通常ハートまたは黒ハートPrefabが" +
                "設定されていません。",
                this
            );

            return;
        }

        RectTransform fullPrefabRect =
            fullHeartPrefab
                .GetComponent<RectTransform>();

        RectTransform emptyPrefabRect =
            emptyHeartPrefab
                .GetComponent<RectTransform>();

        if (fullPrefabRect == null ||
            emptyPrefabRect == null)
        {
            Debug.LogError(
                $"{nameof(CS_UIPlayerHpView)}: " +
                "ハートPrefabのルートに" +
                "RectTransformが必要です。",
                this
            );

            return;
        }

        Vector2 slotSize =
            fullPrefabRect.rect.size;

        if (slotSize.x <= 0f ||
            slotSize.y <= 0f)
        {
            slotSize =
                fullPrefabRect.sizeDelta;
        }

        max = Mathf.Max(0, max);

        for (int i = 0;
             i < max;
             i++)
        {
            GameObject slotObject =
                new GameObject(
                    $"HeartSlot_{i}",
                    typeof(RectTransform),
                    typeof(LayoutElement)
                );

            RectTransform slotRect =
                slotObject
                    .GetComponent<RectTransform>();

            LayoutElement layoutElement =
                slotObject
                    .GetComponent<LayoutElement>();

            slotRect.SetParent(
                _heartsRoot,
                false
            );

            slotRect.localScale =
                Vector3.one;

            slotRect.sizeDelta =
                slotSize;

            layoutElement.minWidth =
                slotSize.x;

            layoutElement.minHeight =
                slotSize.y;

            layoutElement.preferredWidth =
                slotSize.x;

            layoutElement.preferredHeight =
                slotSize.y;

            layoutElement.flexibleWidth = 0f;
            layoutElement.flexibleHeight = 0f;

            // 黒Verを先に生成して背面へ置く。
            GameObject emptyObject =
                Instantiate(
                    emptyHeartPrefab,
                    slotRect
                );

            // 通常Verを後に生成して前面へ置く。
            GameObject fullObject =
                Instantiate(
                    fullHeartPrefab,
                    slotRect
                );

            RectTransform emptyRect =
                emptyObject
                    .GetComponent<RectTransform>();

            RectTransform fullRect =
                fullObject
                    .GetComponent<RectTransform>();

            if (emptyRect == null ||
                fullRect == null)
            {
                Debug.LogError(
                    $"{nameof(CS_UIPlayerHpView)}: " +
                    "生成されたハートに" +
                    "RectTransformがありません。",
                    this
                );

                Destroy(slotObject);

                continue;
            }

            SetHeartRect(emptyRect);
            SetHeartRect(fullRect);

            CanvasGroup canvasGroup =
                fullObject
                    .GetComponent<CanvasGroup>();

            if (canvasGroup == null)
            {
                canvasGroup =
                    fullObject
                        .AddComponent<CanvasGroup>();
            }

            canvasGroup.alpha = 1f;
            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = false;

            // 赤が上から下へ減る表示の準備をする。
            List<Image> fillImages =
                PrepareFillImages(fullObject);

            HeartInstance heart =
                new HeartInstance(
                    slotObject: slotObject,
                    fullObject: fullObject,
                    emptyObject: emptyObject,
                    fullRect: fullRect,
                    fullCanvasGroup: canvasGroup,
                    fillImages: fillImages,
                    initialPosition: Vector2.zero
                );

            _hearts.Add(heart);
        }
    }

    /// <summary>
    /// ハートをHeartSlotの中央に配置する。
    /// </summary>
    private static void SetHeartRect(
        RectTransform rectTransform)
    {
        if (rectTransform == null)
        {
            return;
        }

        rectTransform.anchorMin =
            new Vector2(0.5f, 0.5f);

        rectTransform.anchorMax =
            new Vector2(0.5f, 0.5f);

        rectTransform.pivot =
            new Vector2(0.5f, 0.5f);

        rectTransform.anchoredPosition =
            Vector2.zero;

        rectTransform.localRotation =
            Quaternion.identity;

        rectTransform.localScale =
            Vector3.one;
    }

    // =========================================================
    // 有効性確認
    // =========================================================

    private static bool IsHeartValid(
        HeartInstance heart)
    {
        return
            heart != null &&
            heart.slotObject != null &&
            heart.fullObject != null &&
            heart.emptyObject != null &&
            heart.fullRect != null &&
            heart.fullCanvasGroup != null;
    }

    // =========================================================
    // アニメーション停止
    // =========================================================

    private void StopHeartAnimation(
        HeartInstance heart)
    {
        if (heart == null)
        {
            return;
        }

        if (heart.damageCoroutine != null)
        {
            StopCoroutine(
                heart.damageCoroutine
            );

            heart.damageCoroutine = null;
        }

        if (heart.fullRect != null)
        {
            heart.fullRect.anchoredPosition =
                heart.initialPosition;
        }
    }

    // =========================================================
    // ハート削除
    // =========================================================

    private void ClearHearts()
    {
        for (int i = 0;
             i < _hearts.Count;
             i++)
        {
            HeartInstance heart =
                _hearts[i];

            if (heart == null)
            {
                continue;
            }

            StopHeartAnimation(heart);

            if (heart.slotObject != null)
            {
                Destroy(
                    heart.slotObject
                );
            }
        }

        _hearts.Clear();
    }

    // =========================================================
    // Unityイベント
    // =========================================================

    private void OnDisable()
    {
        for (int i = 0;
             i < _hearts.Count;
             i++)
        {
            StopHeartAnimation(
                _hearts[i]
            );
        }

        if (_previousHp >= 0)
        {
            ApplyHpImmediately(
                _previousHp
            );
        }
    }

    private void OnDestroy()
    {
        ClearHearts();
    }

    private void OnValidate()
    {
        _shakeDuration =
            Mathf.Max(
                0.01f,
                _shakeDuration
            );

        _shakeDistance =
            Mathf.Max(
                0f,
                _shakeDistance
            );

        _shakeFrequency =
            Mathf.Max(
                0f,
                _shakeFrequency
            );

        _drainDuration =
            Mathf.Max(
                0.01f,
                _drainDuration
            );

        _drainStagger =
            Mathf.Max(
                0f,
                _drainStagger
            );
    }
}