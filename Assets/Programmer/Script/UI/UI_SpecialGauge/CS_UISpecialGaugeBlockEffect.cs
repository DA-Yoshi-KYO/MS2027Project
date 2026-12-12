/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-11 | 初回作成
 * ================================================ */

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 必殺技ゲージへ、ランダムな大きさの四角いブロックが常に集まっていく演出。
///
/// ・ゲージの周りに現れたブロックが、赤い部分の上面(またはゲージ全体)へ向かって集まる
/// ・ブロックは何種類かの色からランダムに選ばれる(ゲージは下から上へ溜まる)
/// ・集まる間に、だんだん速くなり、小さくなって消える
/// ・ブロックはUIのImageを使い回す(生成は最初だけ)
/// ・CS_UISpecialGaugeView が、溜まった割合と色を渡す
/// </summary>
public class CS_UISpecialGaugeBlockEffect : MonoBehaviour
{
    // =========================================================
    // 型
    // =========================================================

    /// <summary>ブロックが集まる先</summary>
    public enum TargetMode
    {
        // 赤い部分の上面(今溜まっている高さ)の、横一列のどこかへ集まる
        FillTip,

        // 赤い部分の中のランダムな位置へ集まる
        FilledArea,
    }

    // =========================================================
    // Inspector
    // =========================================================

    [Header("範囲")]

    [Tooltip("ゲージの赤い中身と同じ位置・大きさのRectTransform。" +
             "ブロックはこの子として生成される。未設定ならこのオブジェクト")]
    [SerializeField]
    private RectTransform _gaugeRect;

    [Header("集まる先")]

    [SerializeField]
    private TargetMode _targetMode = TargetMode.FillTip;

    [Header("生成")]

    [Tooltip("1秒間に出すブロックの数")]
    [Min(0f)]
    [SerializeField]
    private float _spawnPerSecond = 24f;

    [Tooltip("同時に存在するブロックの最大数")]
    [Min(1)]
    [SerializeField]
    private int _maxBlocks = 48;

    [Tooltip("ブロックの最小サイズ(幅、高さ)")]
    [SerializeField]
    private Vector2 _minSize = new Vector2(4f, 4f);

    [Tooltip("ブロックの最大サイズ(幅、高さ)")]
    [SerializeField]
    private Vector2 _maxSize = new Vector2(28f, 14f);

    [Tooltip("出現位置の左右の広がり。集まる先から、左右にこの距離までずれた位置に出る")]
    [Min(0f)]
    [SerializeField]
    private float _spawnSpreadX = 180f;

    [Tooltip("出現位置の高さの最小値。集まる先から、この距離だけ上に出る")]
    [SerializeField]
    private float _spawnHeightMin = 30f;

    [Tooltip("出現位置の高さの最大値")]
    [SerializeField]
    private float _spawnHeightMax = 140f;

    [Header("動き")]

    [Tooltip("集まりきるまでの最短時間(秒)")]
    [Min(0.05f)]
    [SerializeField]
    private float _minDuration = 0.5f;

    [Tooltip("集まりきるまでの最長時間(秒)")]
    [Min(0.05f)]
    [SerializeField]
    private float _maxDuration = 1f;

    [Tooltip("加速の強さ。1で一定の速さ、大きいほど最初がゆっくりで、最後に吸い込まれるように速くなる")]
    [Range(1f, 5f)]
    [SerializeField]
    private float _easePower = 2.2f;

    [Tooltip("集まりきったときの大きさの倍率")]
    [Range(0f, 1f)]
    [SerializeField]
    private float _endScale = 0.3f;

    [Tooltip("出現してから、完全に見えるようになるまでの割合(0〜1)")]
    [Range(0.01f, 1f)]
    [SerializeField]
    private float _fadeInRate = 0.15f;

    [Header("見た目")]

    [Tooltip("ブロックの色。何種類でも設定でき、ブロックごとにランダムに選ばれる。" +
             "キャラクターごとの色は、Viewから設定される")]
    [SerializeField]
    private Color[] _colors =
    {
        new Color(1f, 0.2f, 0.25f, 1f),
        new Color(0.7f, 0.05f, 0.1f, 1f),
        Color.white,
        new Color(1f, 0.55f, 0.6f, 1f),
    };

    [Tooltip("ブロックの画像。空なら、色だけの四角になる")]
    [SerializeField]
    private Sprite _sprite;

    // =========================================================
    // ブロック1個分の情報
    // =========================================================

    private sealed class Block
    {
        public RectTransform rect;
        public Image image;

        public bool isActive;

        public float elapsed;
        public float duration;

        public Vector2 start;

        // このブロックの色(出現するたびに、ランダムに選び直す)
        public Color color;

        // 集まる先の、横の位置(0〜1)。FilledAreaのときは、赤い部分の中の高さ(0〜1)も使う
        public float areaX01;
        public float areaY01;
    }

    // =========================================================
    // 内部フィールド
    // =========================================================

    private readonly List<Block> _blocks =
        new List<Block>();

    private float _fillRatio;

    private float _spawnAccumulator;

    // 台形のゲージの、下端と上端での、左右の余白(Fillの枠から内側への量)
    private float _shapeBottomInset;
    private float _shapeTopInset;

    // =========================================================
    // 公開API
    // =========================================================

    /// <summary>
    /// ゲージの左右の斜めの辺の位置を設定する。
    /// ブロックが集まる横の範囲を、下端と上端での余白の分だけ、内側へ狭める。
    /// </summary>
    public void SetShapeInsets(
        float bottomInset,
        float topInset)
    {
        _shapeBottomInset = Mathf.Max(0f, bottomInset);
        _shapeTopInset = Mathf.Max(0f, topInset);
    }

    /// <summary>溜まった割合(0〜1)を設定する。</summary>
    public void SetFillRatio(float ratio)
    {
        _fillRatio = Mathf.Clamp01(ratio);
    }

    /// <summary>ブロックの色を、何種類かまとめて設定する。空なら何もしない。</summary>
    public void SetColors(Color[] colors)
    {
        if (colors == null ||
            colors.Length == 0)
        {
            return;
        }

        _colors = colors;
    }

    // =========================================================
    // Unityイベント
    // =========================================================

    private void Awake()
    {
        if (_gaugeRect == null)
        {
            _gaugeRect =
                transform as RectTransform;
        }
    }

    private void OnDisable()
    {
        // 無効化されたときは、残っているブロックを全て消す。
        for (int i = 0;
             i < _blocks.Count;
             i++)
        {
            DeactivateBlock(_blocks[i]);
        }

        _spawnAccumulator = 0f;
    }

    private void Update()
    {
        if (_gaugeRect == null)
        {
            return;
        }

        // 長いフレームの後に、まとめて大量に出ないようにする。
        float deltaTime =
            Mathf.Min(
                Time.unscaledDeltaTime,
                0.1f
            );

        Rect rect =
            _gaugeRect.rect;

        // ゲージが満タンのときは、ブロックを出さない。残っているブロックは、集まって消えるまで動かす。
        if (_fillRatio < 1.0f)
        {
            // 生成
            _spawnAccumulator +=
                _spawnPerSecond *
                deltaTime;

            while (_spawnAccumulator >= 1f)
            {
                _spawnAccumulator -= 1f;

                SpawnBlock(rect);
            }
        }

        // 移動
        for (int i = 0;
             i < _blocks.Count;
             i++)
        {
            Block block =
                _blocks[i];

            if (!block.isActive)
            {
                continue;
            }

            UpdateBlock(
                block,
                rect,
                deltaTime
            );
        }
    }

    // =========================================================
    // 生成
    // =========================================================

    private void SpawnBlock(Rect rect)
    {
        Block block =
            FindInactiveBlock();

        if (block == null)
        {
            return;
        }

        block.areaX01 = Random.value;
        block.areaY01 = Random.value;

        block.color = PickColor();

        block.elapsed = 0f;

        block.duration =
            Random.Range(
                Mathf.Min(
                    _minDuration,
                    _maxDuration
                ),
                Mathf.Max(
                    _minDuration,
                    _maxDuration
                )
            );

        // 集まる先から、上方向へずれた位置に出す。
        Vector2 target =
            GetTarget(
                block,
                rect
            );

        block.start =
            target +
            new Vector2(
                Random.Range(
                    -_spawnSpreadX,
                    _spawnSpreadX
                ),
                Random.Range(
                    _spawnHeightMin,
                    _spawnHeightMax
                )
            );

        // ブロックごとに、幅と高さをバラバラにする。
        block.rect.sizeDelta =
            new Vector2(
                Random.Range(
                    _minSize.x,
                    _maxSize.x
                ),
                Random.Range(
                    _minSize.y,
                    _maxSize.y
                )
            );

        block.rect.localPosition =
            block.start;

        block.rect.localScale =
            Vector3.one;

        block.image.sprite =
            _sprite;

        block.image.color =
            new Color(
                block.color.r,
                block.color.g,
                block.color.b,
                0f
            );

        block.isActive = true;

        block.rect.gameObject.SetActive(
            true
        );
    }

    /// <summary>
    /// 使っていないブロックを探す。
    /// なければ、最大数まで新しく作る。最大数に達していればnullを返す。
    /// </summary>
    private Block FindInactiveBlock()
    {
        for (int i = 0;
             i < _blocks.Count;
             i++)
        {
            if (!_blocks[i].isActive)
            {
                return _blocks[i];
            }
        }

        if (_blocks.Count >= _maxBlocks)
        {
            return null;
        }

        Block block =
            CreateBlock();

        _blocks.Add(block);

        return block;
    }

    private Block CreateBlock()
    {
        var blockObject =
            new GameObject(
                "Block",
                typeof(RectTransform),
                typeof(Image)
            );

        var rect =
            blockObject.GetComponent<
                RectTransform
            >();

        rect.SetParent(
            _gaugeRect,
            false
        );

        rect.anchorMin =
            new Vector2(0.5f, 0.5f);

        rect.anchorMax =
            new Vector2(0.5f, 0.5f);

        rect.pivot =
            new Vector2(0.5f, 0.5f);

        var image =
            blockObject.GetComponent<
                Image
            >();

        // ブロックは操作対象ではないため、クリック判定を邪魔しない。
        image.raycastTarget = false;

        blockObject.SetActive(false);

        return new Block
        {
            rect = rect,
            image = image,
            isActive = false,
        };
    }

    // =========================================================
    // 移動
    // =========================================================

    private void UpdateBlock(
        Block block,
        Rect rect,
        float deltaTime)
    {
        block.elapsed += deltaTime;

        float rate =
            Mathf.Clamp01(
                block.elapsed /
                block.duration
            );

        // だんだん速くなり、最後に吸い込まれるように集まる。
        float easedRate =
            Mathf.Pow(
                rate,
                _easePower
            );

        // 赤い部分の先端は動くので、毎フレーム取り直す。
        Vector2 target =
            GetTarget(
                block,
                rect
            );

        block.rect.localPosition =
            Vector2.LerpUnclamped(
                block.start,
                target,
                easedRate
            );

        float scale =
            Mathf.Lerp(
                1f,
                _endScale,
                easedRate
            );

        block.rect.localScale =
            new Vector3(
                scale,
                scale,
                1f
            );

        // 出現直後に、ふわっと見えるようにする。
        float alpha =
            Mathf.Clamp01(
                rate /
                _fadeInRate
            ) *
            block.color.a;

        block.image.color =
            new Color(
                block.color.r,
                block.color.g,
                block.color.b,
                alpha
            );

        if (rate >= 1f)
        {
            DeactivateBlock(block);
        }
    }

    /// <summary>
    /// ブロックが集まる先(ゲージの子としての位置)を求める。
    /// </summary>
    private Vector2 GetTarget(
        Block block,
        Rect rect)
    {
        // ゲージは下から上へ溜まるので、赤い部分の上面は、溜まった割合の高さにある。
        // 横は、ブロックごとにバラバラな位置にする。
        float x01 = block.areaX01;
        float y01 = _fillRatio;

        if (_targetMode ==
            TargetMode.FilledArea)
        {
            // 赤い部分の中の、ランダムな高さへ集まる。
            y01 = _fillRatio * block.areaY01;
        }

        // その高さでの、斜めの辺の内側だけを、横の範囲にする。
        float inset =
            Mathf.Lerp(
                _shapeBottomInset,
                _shapeTopInset,
                y01
            );

        float minX =
            rect.xMin + inset;

        float maxX =
            Mathf.Max(
                minX,
                rect.xMax - inset
            );

        return new Vector2(
            Mathf.Lerp(
                minX,
                maxX,
                x01
            ),
            Mathf.Lerp(
                rect.yMin,
                rect.yMax,
                y01
            )
        );
    }

    /// <summary>
    /// 設定された色の中から、ランダムに1色選ぶ。空なら白にする。
    /// </summary>
    private Color PickColor()
    {
        if (_colors == null ||
            _colors.Length == 0)
        {
            return Color.white;
        }

        return _colors[
            Random.Range(
                0,
                _colors.Length
            )
        ];
    }

    private static void DeactivateBlock(Block block)
    {
        if (block == null)
        {
            return;
        }

        block.isActive = false;

        if (block.rect != null)
        {
            block.rect.gameObject.SetActive(
                false
            );
        }
    }

    // =========================================================
    // Inspector確認
    // =========================================================

    private void OnValidate()
    {
        _maxBlocks =
            Mathf.Max(
                1,
                _maxBlocks
            );

        _minDuration =
            Mathf.Max(
                0.05f,
                _minDuration
            );

        _maxDuration =
            Mathf.Max(
                _minDuration,
                _maxDuration
            );
    }
}