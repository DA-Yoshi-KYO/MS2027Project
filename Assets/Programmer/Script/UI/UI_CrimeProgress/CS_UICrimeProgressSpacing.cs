/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-11-29 | 初回作成
 * ================================================ */

using UnityEngine;

/// <summary>
/// 犯罪完遂ゲージ(3つ)の縦の並びを、見た目のすき間が均等になるように整える。
/// 左端も、拡縮してもずれないように固定できる。
///
/// なぜ必要か
///   ・現在地のゲージは大きく(倍率1)、それ以外は小さく(倍率0.5)なる
///     (CS_UICrimeProgressGaugeView が localScale で拡縮する)
///   ・ゲージの位置(Pos Y)は固定のままなので、大きさが変わると、ゲージとゲージのすき間が不均等になる
///   ・そこで、今の大きさを毎フレーム読み、「上のゲージの下の端 → すき間 → 次のゲージの上の端」の順に、
///     位置(Pos Y)を決め直す
///
/// 「端」は、見た目の範囲で測る
///   ・AreaGauge の RectTransform の枠が、見えているバーより大きいと、枠の透明な余白がすき間に足されてしまう。
///     余白も拡縮で大きさが変わるので、Spacing を 0 にしても広く見え、均等にもならない
///   ・そこで、実際に見えている画像(GaugeBack)の上端と下端を使って並べる。
///     → Spacing がそのまま「見た目のすき間」になる
///   ・どの画像を測るかは、次の順で決まる
///       1. _visualRects に入れたもの(AreaGauge 自身を入れた時は、入れていないのと同じ扱い)
///       2. AreaGauge の子から、_visualChildName(既定は GaugeBack)の名前で、自動で探したもの
///       3. どちらも無ければ、AreaGauge の枠(これまでどおり)
///   ・右上の「⋮」メニューの「測定結果をログに出す」で、どの画像を測っているかと、枠の余白が分かる
///
/// 左端そろえ(任意。_alignLeftEdge)
///   ・AreaGauge は左端(Pivot)を固定して拡縮するが、見えているバー(GaugeBack)の左端が、
///     AreaGauge の Pivot から少し右にあると、拡大するほど、バーの左端が右へずれて見える
///     (ずれの量 = 余白 × 倍率。余白が 0 なら、ずれない)
///   ・そこで、見えているバーの左端を、_leftX に固定する。拡縮の最中も、左端は動かない
///
/// 動き
///   ・一番上のゲージの「上の端」は、_topY に固定する
///   ・その下に、今の大きさのゲージを、すき間 _spacing ずつ空けて、順番に並べる
///   ・拡縮の最中も、毎フレーム並べ直すので、すき間は、いつも同じ
///   ・ゲージの数は、3つに限らない(_gaugeRects に入れた数だけ並べる)
///
/// ・CS_UICrimeProgressGaugeView / Presenter / Model / RootView は変更しない(これを足すだけ)
/// ・3つのゲージの親(例: CrimeProgress)など、常に有効なオブジェクトに付ける
/// ・動かすのは Pos Y と(左端そろえが ON の時は)Pos X だけ。大きさ、Pivot は触らない
/// ・時間は使わない。Time.timeScale の影響を受けない
/// </summary>
[DisallowMultipleComponent]
public sealed class CS_UICrimeProgressSpacing : MonoBehaviour
{
    // =========================================================
    // Inspector
    // =========================================================

    [Header("並べるゲージ(上から順。AreaGauge の RectTransform)")]
    [Tooltip("上に表示するものから順に入れる。順番を入れ替えれば、並びも入れ替わる")]
    [SerializeField]
    private RectTransform[] _gaugeRects;

    [Header("見た目の範囲(任意。Gauge Rects と同じ順番で入れる)")]
    [Tooltip("各ゲージの「実際に見えているバーの画像」(GaugeBack)。入れると、その画像の上端・下端・左端で測る。" +
             "空の要素と、AreaGauge 自身を入れた要素は、入れていない扱いになり、" +
             "下の Visual Child Name の名前で、子から自動で探す")]
    [SerializeField]
    private RectTransform[] _visualRects;

    [Tooltip("Visual Rects が空の時に、AreaGauge の子(孫も含む)から探す、見えているバーの名前。" +
             "名前に、この文字が含まれるものを使う(大文字小文字は区別しない)。" +
             "空にすると、探さずに AreaGauge の枠を使う")]
    [SerializeField]
    private string _visualChildName = "GaugeBack";

    [Header("左端そろえ(任意)")]

    [Tooltip("ON: 見えているバーの左端を、Left X に固定する。拡大した時に、左の線が右へずれるのを防ぐ。" +
             "右上の「⋮」メニューの「今の並びから取り込む」で、Left X が入って ON になる")]
    [SerializeField]
    private bool _alignLeftEdge;

    [Tooltip("見えているバーの左端の X 座標(ゲージの Pos X と同じ座標系)。" +
             "線を動かしたい時は、この値を変える(大きいほど右)")]
    [SerializeField]
    private float _leftX;

    [Header("並びの基準")]

    [Tooltip("一番上のゲージの「上の端」の Y 座標(ゲージの Pos Y と同じ座標系)。" +
             "右上の「⋮」メニューの「今の並びから取り込む」で、今の配置から自動で入る")]
    [SerializeField]
    private float _topY;

    [Tooltip("ゲージとゲージの間の、見た目のすき間(ゲージの Pos Y と同じ単位)。" +
             "大きさが変わっても、この幅は変わらない。0 でぴったりくっつく。マイナスにすると重なる")]
    [SerializeField]
    private float _spacing = 20f;

    // =========================================================
    // 内部フィールド
    // =========================================================

    // 範囲の4隅を受け取る入れ物(毎フレーム新しく作らないために、使い回す)
    private readonly Vector3[] _corners = new Vector3[4];

    // ゲージごとに「どの画像を測るか」を決めた結果(毎フレーム探さないために覚えておく)
    private RectTransform[] _resolvedVisualRects;

    // =========================================================
    // Unityイベント
    // =========================================================

    private void OnEnable()
    {
        ResolveVisualRects();
    }

    private void OnValidate()
    {
        // Inspector で設定が変わった時は、次に使う時に、決め直す
        _resolvedVisualRects = null;
    }

    private void LateUpdate()
    {
        // 拡縮のアニメーション(コルーチン)が終わった後に並べ直す。
        // 毎フレーム呼ぶので、大きさが変わっている最中も、すき間と左端が同じまま
        Layout();
    }

    // =========================================================
    // 並べる
    // =========================================================

    /// <summary>
    /// 今の大きさで、ゲージを上から順に並べる。
    /// 各ゲージについて、Pos Y(Pivot の位置)から、見た目の上端・下端までの距離を測り、
    /// 上端が「置きたい位置」に来るように Pos Y を決める。
    /// 左端そろえが ON なら、左端も同じ考え方で、Pos X を決める。
    /// </summary>
    private void Layout()
    {
        if (_gaugeRects == null)
        {
            return;
        }

        // これから置くゲージの「上の端」の Y。最初は一番上の基準
        float top = _topY;

        for (int i = 0;
             i < _gaugeRects.Length;
             i++)
        {
            RectTransform rect =
                _gaugeRects[i];

            if (rect == null)
            {
                continue;
            }

            MeasureVisualEdges(
                i,
                rect,
                out float topOffset,
                out float bottomOffset
            );

            float height =
                topOffset -
                bottomOffset;

            // 上の端が top になる Pos Y
            float positionY =
                top -
                topOffset;

            Vector2 position =
                rect.anchoredPosition;

            bool changed = false;

            // ほとんど同じ値なら、書き込まない(無駄な再描画を避ける)
            if (Mathf.Abs(position.y - positionY) > 0.001f)
            {
                position.y = positionY;
                changed = true;
            }

            // 左端そろえ: 見えているバーの左端が _leftX になる Pos X
            if (_alignLeftEdge)
            {
                float positionX =
                    _leftX -
                    MeasureLeftOffset(
                        GetVisualRect(i, rect),
                        rect
                    );

                if (Mathf.Abs(position.x - positionX) > 0.001f)
                {
                    position.x = positionX;
                    changed = true;
                }
            }

            if (changed)
            {
                rect.anchoredPosition = position;
            }

            // 次のゲージの上の端 = このゲージの下の端 - すき間
            top -= height + _spacing;
        }
    }

    // =========================================================
    // 測る
    // =========================================================

    /// <summary>
    /// 見た目の範囲の、上端と下端を測る。
    /// ・topOffset    : Pos Y(Pivot の位置)から、見た目の上端までの距離(上が正)
    /// ・bottomOffset : Pos Y から、見た目の下端までの距離(下が負)
    /// 拡縮した後の大きさ(今のscale)で測るので、拡縮の最中も正しい。
    /// 距離は、親の座標系(Pos Y と同じ単位)で測る。
    /// </summary>
    private void MeasureVisualEdges(
        int index,
        RectTransform gaugeRect,
        out float topOffset,
        out float bottomOffset)
    {
        MeasureEdges(
            GetVisualRect(index, gaugeRect),
            gaugeRect,
            out topOffset,
            out bottomOffset
        );
    }

    /// <summary>
    /// 指定した範囲(visualRect)の、上端と下端を測る。
    /// 距離は、gaugeRect の Pos Y(Pivot の位置)からの距離で、gaugeRect の親の座標系(Pos Y と同じ単位)で返す。
    /// </summary>
    private void MeasureEdges(
        RectTransform visualRect,
        RectTransform gaugeRect,
        out float topOffset,
        out float bottomOffset)
    {
        Transform parent =
            gaugeRect.parent;

        float pivotY =
            ToParentY(
                parent,
                gaugeRect.position
            );

        visualRect.GetWorldCorners(_corners);

        float minY = float.MaxValue;
        float maxY = float.MinValue;

        for (int i = 0;
             i < _corners.Length;
             i++)
        {
            float y =
                ToParentY(
                    parent,
                    _corners[i]
                );

            minY = Mathf.Min(minY, y);
            maxY = Mathf.Max(maxY, y);
        }

        topOffset = maxY - pivotY;
        bottomOffset = minY - pivotY;
    }

    /// <summary>
    /// 見た目の範囲(visualRect)の左端が、gaugeRect の Pos X(Pivot の位置)から、右へどれだけ離れているかを測る。
    /// 拡縮した後の大きさで測るので、拡大するほど大きくなる。親の座標系(Pos X と同じ単位)で返す。
    /// </summary>
    private float MeasureLeftOffset(
        RectTransform visualRect,
        RectTransform gaugeRect)
    {
        Transform parent =
            gaugeRect.parent;

        float pivotX =
            ToParentX(
                parent,
                gaugeRect.position
            );

        visualRect.GetWorldCorners(_corners);

        float minX = float.MaxValue;

        for (int i = 0;
             i < _corners.Length;
             i++)
        {
            minX = Mathf.Min(
                minX,
                ToParentX(
                    parent,
                    _corners[i]
                )
            );
        }

        return minX - pivotX;
    }

    /// <summary>ワールド座標の点を、親の座標系にして、Y を返す。親が無ければ、そのまま</summary>
    private static float ToParentY(
        Transform parent,
        Vector3 worldPoint)
    {
        return
            parent != null
                ? parent.InverseTransformPoint(worldPoint).y
                : worldPoint.y;
    }

    /// <summary>ワールド座標の点を、親の座標系にして、X を返す。親が無ければ、そのまま</summary>
    private static float ToParentX(
        Transform parent,
        Vector3 worldPoint)
    {
        return
            parent != null
                ? parent.InverseTransformPoint(worldPoint).x
                : worldPoint.x;
    }

    // =========================================================
    // 測る対象を決める
    // =========================================================

    /// <summary>
    /// 測る対象を返す(決めた結果を使う)。決まっていなければ、AreaGauge 自身の枠。
    /// </summary>
    private RectTransform GetVisualRect(
        int index,
        RectTransform gaugeRect)
    {
        if (_resolvedVisualRects == null ||
            _gaugeRects == null ||
            _resolvedVisualRects.Length != _gaugeRects.Length)
        {
            ResolveVisualRects();
        }

        if (_resolvedVisualRects != null &&
            index >= 0 &&
            index < _resolvedVisualRects.Length &&
            _resolvedVisualRects[index] != null)
        {
            return _resolvedVisualRects[index];
        }

        return gaugeRect;
    }

    /// <summary>ゲージごとに、測る画像を決めて覚える</summary>
    private void ResolveVisualRects()
    {
        int count =
            _gaugeRects != null
                ? _gaugeRects.Length
                : 0;

        _resolvedVisualRects = new RectTransform[count];

        for (int i = 0;
             i < count;
             i++)
        {
            if (_gaugeRects[i] == null)
            {
                continue;
            }

            _resolvedVisualRects[i] =
                ChooseVisualRect(
                    i,
                    _gaugeRects[i]
                );
        }
    }

    /// <summary>
    /// 測る画像を、次の順で選ぶ。
    ///   1. _visualRects に入れたもの(AreaGauge 自身は、入れていない扱い)
    ///   2. AreaGauge の子から、_visualChildName の名前で探したもの
    ///   3. どちらも無ければ、AreaGauge の枠
    /// </summary>
    private RectTransform ChooseVisualRect(
        int index,
        RectTransform gaugeRect)
    {
        if (_visualRects != null &&
            index < _visualRects.Length)
        {
            RectTransform assigned =
                _visualRects[index];

            if (assigned != null &&
                assigned != gaugeRect)
            {
                return assigned;
            }
        }

        if (!string.IsNullOrEmpty(_visualChildName))
        {
            RectTransform child =
                FindChildByName(
                    gaugeRect,
                    _visualChildName
                );

            if (child != null)
            {
                return child;
            }
        }

        return gaugeRect;
    }

    /// <summary>root の子(孫も含む)から、名前に childName が含まれる RectTransform を探す。無ければ null</summary>
    private static RectTransform FindChildByName(
        Transform root,
        string childName)
    {
        for (int i = 0;
             i < root.childCount;
             i++)
        {
            Transform child =
                root.GetChild(i);

            RectTransform childRect =
                child as RectTransform;

            if (childRect != null &&
                child.name.IndexOf(
                    childName,
                    System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return childRect;
            }

            RectTransform found =
                FindChildByName(
                    child,
                    childName
                );

            if (found != null)
            {
                return found;
            }
        }

        return null;
    }

    // =========================================================
    // 診断
    // =========================================================

    /// <summary>
    /// ゲージごとに、「どの画像を測っているか」と、AreaGauge の枠の余白をログに出す。
    /// Spacing を 0 にしても広い時や、拡大した時に左の線がずれる時に、原因を見つけるために使う。
    /// ・枠の上/下の余白 = 枠の端と、見えているバーの端のずれ。これが大きいほど、すき間が広く見える
    /// ・左の余白 = AreaGauge の左端(Pivot)から、見えているバーの左端までの距離。
    ///   0 より大きいと、拡大した時に、バーの左端が右へずれる(ずれの量 = 余白 × 倍率)
    /// ・「測っている対象」が AreaGauge の枠になっている時は、バーの画像が見つかっていない
    /// </summary>
    [ContextMenu("測定結果をログに出す")]
    private void LogMeasurements()
    {
        if (_gaugeRects == null ||
            _gaugeRects.Length == 0)
        {
            Debug.LogWarning(
                $"{nameof(CS_UICrimeProgressSpacing)}: Gauge Rects が空です。",
                this
            );

            return;
        }

        ResolveVisualRects();

        for (int i = 0;
             i < _gaugeRects.Length;
             i++)
        {
            RectTransform gaugeRect =
                _gaugeRects[i];

            if (gaugeRect == null)
            {
                continue;
            }

            RectTransform visualRect =
                GetVisualRect(
                    i,
                    gaugeRect
                );

            MeasureEdges(
                gaugeRect,
                gaugeRect,
                out float frameTop,
                out float frameBottom
            );

            MeasureEdges(
                visualRect,
                gaugeRect,
                out float visualTop,
                out float visualBottom
            );

            string targetName =
                visualRect == gaugeRect
                    ? "AreaGauge の枠(バーの画像が見つかっていない)"
                    : visualRect.name;

            float leftMargin =
                MeasureLeftOffset(
                    visualRect,
                    gaugeRect
                );

            Debug.Log(
                $"[{i}] {gaugeRect.name}: " +
                $"枠の高さ={frameTop - frameBottom:F1} / " +
                $"測っている対象={targetName}(高さ={visualTop - visualBottom:F1}) / " +
                $"枠の余白 上={frameTop - visualTop:F1} 下={visualBottom - frameBottom:F1} / " +
                $"左の余白(この時の倍率で)={leftMargin:F1} / " +
                $"バーの左端 X={gaugeRect.anchoredPosition.x + leftMargin:F1}",
                gaugeRect
            );
        }
    }

#if UNITY_EDITOR
    // =========================================================
    // 取り込み(エディタ専用)
    // =========================================================

    /// <summary>
    /// 今の配置から、_topY と _spacing と _leftX を取り込む(再生していない状態で実行する)。
    /// ・_topY    : 一番上のゲージの、見た目の上端の Y
    /// ・_spacing : 隣り合うゲージの、見た目のすき間の平均
    /// ・_leftX   : 見えているバーの左端のうち、いちばん左のもの。取り込むと、左端そろえが ON になる
    /// 今の見た目を、そのまま「均等」の基準にしたい時に使う。
    /// 狭めたい時は、取り込んだ後に Spacing を小さくする。
    /// </summary>
    [ContextMenu("今の並びから取り込む")]
    private void CaptureFromCurrentLayout()
    {
        if (_gaugeRects == null ||
            _gaugeRects.Length == 0 ||
            _gaugeRects[0] == null)
        {
            Debug.LogWarning(
                $"{nameof(CS_UICrimeProgressSpacing)}: " +
                "Gauge Rects が空です。先に、ゲージを上から順に入れてください。",
                this
            );

            return;
        }

        ResolveVisualRects();

        UnityEditor.Undo.RecordObject(
            this,
            "Capture Crime Gauge Layout"
        );

        MeasureVisualEdges(
            0,
            _gaugeRects[0],
            out float firstTopOffset,
            out _
        );

        _topY =
            _gaugeRects[0].anchoredPosition.y +
            firstTopOffset;

        float gapSum = 0f;
        int gapCount = 0;

        for (int i = 0;
             i < _gaugeRects.Length - 1;
             i++)
        {
            RectTransform upper = _gaugeRects[i];
            RectTransform lower = _gaugeRects[i + 1];

            if (upper == null ||
                lower == null)
            {
                continue;
            }

            MeasureVisualEdges(
                i,
                upper,
                out _,
                out float upperBottomOffset
            );

            MeasureVisualEdges(
                i + 1,
                lower,
                out float lowerTopOffset,
                out _
            );

            // 上のゲージの下の端 と 下のゲージの上の端 の差 = 見た目のすき間
            float upperBottom =
                upper.anchoredPosition.y +
                upperBottomOffset;

            float lowerTop =
                lower.anchoredPosition.y +
                lowerTopOffset;

            gapSum += upperBottom - lowerTop;
            gapCount++;
        }

        if (gapCount > 0)
        {
            _spacing = gapSum / gapCount;
        }

        // 左端: 見えているバーの左端のうち、いちばん左のものを取り込む
        float leftest = float.MaxValue;

        for (int i = 0;
             i < _gaugeRects.Length;
             i++)
        {
            if (_gaugeRects[i] == null)
            {
                continue;
            }

            float left =
                _gaugeRects[i].anchoredPosition.x +
                MeasureLeftOffset(
                    GetVisualRect(i, _gaugeRects[i]),
                    _gaugeRects[i]
                );

            leftest = Mathf.Min(leftest, left);
        }

        if (leftest != float.MaxValue)
        {
            _leftX = leftest;
            _alignLeftEdge = true;
        }

        UnityEditor.EditorUtility.SetDirty(this);
    }
#endif
}
