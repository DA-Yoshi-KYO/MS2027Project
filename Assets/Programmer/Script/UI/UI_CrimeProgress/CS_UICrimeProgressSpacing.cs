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
///
/// なぜ必要か
///   ・現在地のゲージは大きく(倍率1)、それ以外は小さく(倍率0.5)なる
///     (CS_UICrimeProgressGaugeView が localScale で拡縮する)
///   ・ゲージの位置(Pos Y)は固定のままなので、大きさが変わると、ゲージとゲージのすき間が不均等になる
///   ・そこで、今の大きさを毎フレーム読み、「上のゲージの下の端 → すき間 → 次のゲージの上の端」の順に、
///     位置(Pos Y)を決め直す
///
/// 「端」は、見た目の範囲(_visualRects)で測る
///   ・AreaGauge の RectTransform の枠が、見えているバーより大きいと、枠の透明な余白がすき間に足されてしまう。
///     余白も拡縮で大きさが変わるので、Spacing を 0 にしても広く見え、均等にもならない
///   ・そこで、実際に見えている画像(例: GaugeBack)を _visualRects に入れると、
///     その画像の上端と下端を使って並べる。→ Spacing がそのまま「見た目のすき間」になる
///   ・_visualRects を入れなかったゲージは、AreaGauge の枠をそのまま使う(これまでどおり)
///
/// 動き
///   ・一番上のゲージの「上の端」は、_topY に固定する
///   ・その下に、今の大きさのゲージを、すき間 _spacing ずつ空けて、順番に並べる
///   ・拡縮の最中も、毎フレーム並べ直すので、すき間は、いつも同じ
///   ・ゲージの数は、3つに限らない(_gaugeRects に入れた数だけ並べる)
///
/// ・CS_UICrimeProgressGaugeView / Presenter / Model / RootView は変更しない(これを足すだけ)
/// ・3つのゲージの親(例: CrimeProgress)など、常に有効なオブジェクトに付ける
/// ・動かすのは Pos Y だけ。Pos X、大きさ、Pivot は触らない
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
    [Tooltip("各ゲージの「実際に見えているバーの画像」(例: GaugeBack)。" +
             "入れると、その画像の上端・下端で並べる。空の要素は、AreaGauge の枠を使う。" +
             "Spacing を 0 にしても広い時は、これを入れる")]
    [SerializeField]
    private RectTransform[] _visualRects;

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

    // =========================================================
    // 並べる
    // =========================================================

    private void LateUpdate()
    {
        // 拡縮のアニメーション(コルーチン)が終わった後に並べ直す。
        // 毎フレーム呼ぶので、大きさが変わっている最中も、すき間が均等のまま
        Layout();
    }

    /// <summary>
    /// 今の大きさで、ゲージを上から順に並べる。
    /// 各ゲージについて、Pos Y(Pivot の位置)から、見た目の上端・下端までの距離を測り、
    /// 上端が「置きたい位置」に来るように Pos Y を決める。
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

            // ほとんど同じ値なら、書き込まない(無駄な再描画を避ける)
            if (Mathf.Abs(position.y - positionY) > 0.001f)
            {
                position.y = positionY;
                rect.anchoredPosition = position;
            }

            // 次のゲージの上の端 = このゲージの下の端 - すき間
            top -= height + _spacing;
        }
    }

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
        RectTransform visualRect =
            GetVisualRect(
                index,
                gaugeRect
            );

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
    /// 測る対象を返す。_visualRects に入っていればそれ、無ければ AreaGauge 自身の枠。
    /// </summary>
    private RectTransform GetVisualRect(
        int index,
        RectTransform gaugeRect)
    {
        if (_visualRects != null &&
            index < _visualRects.Length &&
            _visualRects[index] != null)
        {
            return _visualRects[index];
        }

        return gaugeRect;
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

#if UNITY_EDITOR
    // =========================================================
    // 取り込み(エディタ専用)
    // =========================================================

    /// <summary>
    /// 今の配置から、_topY と _spacing を取り込む(再生していない状態で実行する)。
    /// ・_topY    : 一番上のゲージの、見た目の上端の Y
    /// ・_spacing : 隣り合うゲージの、見た目のすき間の平均
    /// 今の見た目を、そのまま「均等」の基準にしたい時に使う。
    /// 狭めたい時は、取り込んだ後に Spacing を小さくする。
    /// </summary>
    [ContextMenu("今の並びから Top Y と Spacing を取り込む")]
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

        UnityEditor.EditorUtility.SetDirty(this);

        Debug.Log(
            $"{nameof(CS_UICrimeProgressSpacing)}: " +
            $"取り込みました。Top Y = {_topY}、Spacing = {_spacing}",
            this
        );
    }
#endif
}
