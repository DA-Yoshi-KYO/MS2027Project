/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-19 | 初回作成
 * ================================================ */

using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// SAポイント(CS_SAPoint)の目印(ビルボード)のPresenter。
///
/// ・周囲の一定の距離(30mなど)以内にある、すべてのSAオブジェクトを対象にする
/// ・対象の位置を、UICanvas上の座標へ変換して、Viewへ渡す
/// ・カメラの後ろ・画面の外にあるものは、出さない
/// ・「RTを押せばSAできる状態」のSAオブジェクトは、展開する印を付けて渡す
///   (いまのハイドマーカーが指している位置 = CS_SAPoint.markerTransform と同じものを展開する)
/// ・位置の計算はカメラの位置が確定した後に行う(CS_UIAfterCameraUpdate)
///
/// 既存のハイドマーカー(CS_UIHideMarker...)は、変更しない。読むだけ。
/// </summary>
[RequireComponent(typeof(CS_UIStealthActionMarkerView))]
public sealed class CS_UIStealthActionMarkerPresenter :
    CS_BasePresenter
{
    // =========================================================
    // Inspector
    // =========================================================

    [Header("座標変換")]
    [SerializeField]
    private RectTransform _canvasRect;

    [SerializeField]
    private Canvas _canvas;

    [Tooltip("空ならCamera.mainを使う")]
    [SerializeField]
    private Camera _targetCamera;

    [Header("表示する範囲")]

    [Tooltip("この距離(m)以内のSAオブジェクトに、目印を出す。30か50")]
    [Min(0f)]
    [SerializeField]
    private float _displayRange = 30f;

    [Tooltip("SAオブジェクトの位置から、目印を出す位置までのずれ(m)")]
    [SerializeField]
    private Vector3 _worldOffset = new Vector3(0f, 1.6f, 0f);

    // =========================================================
    // 内部フィールド
    // =========================================================

    private CS_UIStealthActionMarkerView _view;

    private CS_UIAfterCameraUpdate _afterCameraUpdate;

    // 毎フレームnewしないよう、使い回すリスト
    private readonly List<
        CS_UIStealthActionMarkerData
    > _markers = new();

    // =========================================================
    // 初期化
    // =========================================================

    private void Awake()
    {
        _view =
            GetComponent<
                CS_UIStealthActionMarkerView
            >();

        _view.SetPresenter(this);

        _afterCameraUpdate =
            new CS_UIAfterCameraUpdate(
                GetTargetCamera,
                UpdateMarkers
            );

        if (_canvas == null)
        {
            _canvas =
                GetComponentInParent<Canvas>();
        }

        if (_canvasRect == null &&
            _canvas != null)
        {
            _canvasRect =
                _canvas.transform as RectTransform;
        }
    }

    private void OnEnable()
    {
        _afterCameraUpdate.Enable();
    }

    private void OnDisable()
    {
        _afterCameraUpdate.Disable();

        _view.Clear();
    }

    private void LateUpdate()
    {
        // Brainが動いていないシーンでは、ここで計算する
        _afterCameraUpdate.LateUpdateFallback();
    }

    // =========================================================
    // 目印の更新
    // =========================================================

    private Camera GetTargetCamera()
    {
        if (_targetCamera == null)
        {
            _targetCamera = Camera.main;
        }

        return _targetCamera;
    }

    /// <summary>
    /// 範囲内で、画面に見えているSAオブジェクトを集めて、Viewへ渡す。
    /// </summary>
    private void UpdateMarkers()
    {
        _markers.Clear();

        Camera targetCamera =
            GetTargetCamera();

        if (targetCamera == null)
        {
            _view.Render(_markers);
            return;
        }

        Transform hideTarget =
            GetHideMarkerTarget();

        Vector3 cameraPosition =
            targetCamera.transform.position;

        float rangeSqr =
            _displayRange *
            _displayRange;

        IReadOnlyList<CS_SAPoint> points =
            CS_SAPoint.activePoints;

        for (int i = 0;
             i < points.Count;
             i++)
        {
            CS_SAPoint point =
                points[i];

            if (point == null)
            {
                continue;
            }

            // 強調UIと同じ位置(既定は立つ位置、降下は屋上の壁際)
            Transform marker =
                point.markerTransform;

            if (marker == null)
            {
                continue;
            }

            // 範囲外は出さない
            float distanceSqr =
                (marker.position - cameraPosition)
                    .sqrMagnitude;

            if (distanceSqr > rangeSqr)
            {
                continue;
            }

            // カメラの後ろ・画面の外は出さない
            bool isVisible =
                CS_UIWorldToCanvas.TryConvert(
                    targetCamera,
                    _canvas,
                    _canvasRect,
                    marker.position + _worldOffset,
                    out Vector2 localPosition
                );

            if (!isVisible)
            {
                continue;
            }

            // ハイドマーカーが指している位置と同じなら展開する
            _markers.Add(
                new CS_UIStealthActionMarkerData(
                    point.GetInstanceID(),
                    localPosition,
                    hideTarget != null &&
                    hideTarget == marker
                )
            );
        }

        _view.Render(_markers);
    }

    // =========================================================
    // 展開する対象の判定
    // =========================================================

    /// <summary>
    /// いまのハイドマーカーが指している位置(なければnull)。
    /// 既存のModelを読むだけで、変更はしない。
    /// </summary>
    private static Transform GetHideMarkerTarget()
    {
        if (!CS_UIHideMarkerModel.TryGet(
                out CS_UIHideMarkerModel hideModel))
        {
            return null;
        }

        return hideModel.currentTarget;
    }

    // =========================================================
    // Inspector値の補正
    // =========================================================

    private void OnValidate()
    {
        _displayRange =
            Mathf.Max(
                0f,
                _displayRange
            );

    }
}

/// <summary>
/// Viewへ渡す目印1件分のデータ。
/// </summary>
public readonly struct CS_UIStealthActionMarkerData
{
    private readonly int _id;
    private readonly Vector2 _position;
    private readonly bool _isExpanded;

    /// <summary>SAオブジェクトを見分ける番号(目印の使い回しに使う)</summary>
    public int id => _id;

    /// <summary>UICanvas上の位置</summary>
    public Vector2 position => _position;

    /// <summary>RTを押せばSAできる状態か(展開するか)</summary>
    public bool isExpanded => _isExpanded;

    public CS_UIStealthActionMarkerData(
        int id,
        Vector2 position,
        bool isExpanded)
    {
        _id = id;
        _position = position;
        _isExpanded = isExpanded;
    }
}