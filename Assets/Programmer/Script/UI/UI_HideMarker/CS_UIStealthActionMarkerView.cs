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
/// SAオブジェクトの目印(ビルボード)をまとめて表示するView。
///
/// ・目印は、Prefabから作って、使い回す(プール)
/// ・Presenterから渡された一覧に合わせて、位置と展開の状態を反映する
/// ・渡されなかった目印は、非表示にする
/// ・入力方式(キーボード/コントローラー)を、各目印へ伝える
/// </summary>
public sealed class CS_UIStealthActionMarkerView :
    CS_BaseView<CS_UIStealthActionMarkerPresenter>
{
    // =========================================================
    // Inspector
    // =========================================================

    [Header("目印")]

    [Tooltip("目印1つ分のPrefab(CS_UIStealthActionMarkerItem付き)")]
    [SerializeField]
    private CS_UIStealthActionMarkerItem _itemPrefab;

    [Tooltip(
        "目印を並べる親。画面いっぱいに広げた、UICanvas直下のRectTransformにする。" +
        "空なら、このオブジェクト自身を使う"
    )]
    [SerializeField]
    private RectTransform _itemsRoot;

    // =========================================================
    // 内部フィールド
    // =========================================================

    private readonly Dictionary<
        int,
        CS_UIStealthActionMarkerItem
    > _items = new();

    private readonly HashSet<int> _activeIds = new();

    private bool _isKeyboardMouse = true;

    // =========================================================
    // 初期化
    // =========================================================

    private void Awake()
    {
        if (_itemsRoot == null)
        {
            _itemsRoot =
                transform as RectTransform;
        }
    }

    private void OnEnable()
    {
        if (CS_CustomInputActionManager.instance == null)
        {
            return;
        }

        CS_CustomInputActionManager.instance
            .onInputTypeChanged +=
            HandleInputTypeChanged;

        ApplyInputType(
            CS_CustomInputActionManager.instance
                .currentInputType
        );
    }

    private void OnDisable()
    {
        if (CS_CustomInputActionManager.instance != null)
        {
            CS_CustomInputActionManager.instance
                .onInputTypeChanged -=
                HandleInputTypeChanged;
        }
    }

    public override void SetPresenter(
        CS_UIStealthActionMarkerPresenter presenter)
    {
        base.SetPresenter(presenter);
    }

    // =========================================================
    // 描画
    // =========================================================

    /// <summary>
    /// 渡された目印の一覧を表示する。一覧に無い目印は、非表示にする。
    /// </summary>
    public void Render(
        IReadOnlyList<CS_UIStealthActionMarkerData> markers)
    {
        _activeIds.Clear();

        // foreachだと列挙子がGCを出すため、forで回す
        for (int i = 0;
             i < markers.Count;
             i++)
        {
            CS_UIStealthActionMarkerData marker =
                markers[i];

            CS_UIStealthActionMarkerItem item =
                GetOrCreateItem(marker.id);

            if (item == null)
            {
                continue;
            }

            _activeIds.Add(marker.id);

            if (!item.gameObject.activeSelf)
            {
                item.gameObject.SetActive(true);
            }

            item.SetPosition(marker.position);
            item.SetExpanded(marker.isExpanded);
        }

        foreach (var pair in _items)
        {
            bool isActive =
                _activeIds.Contains(pair.Key);

            CS_UIStealthActionMarkerItem item =
                pair.Value;

            if (item == null ||
                item.gameObject.activeSelf == isActive)
            {
                continue;
            }

            if (!isActive)
            {
                // 次に出る時は、通常の状態から始める
                item.ResetState();
            }

            item.gameObject.SetActive(isActive);
        }
    }

    /// <summary>
    /// すべての目印を非表示にする。
    /// </summary>
    public void Clear()
    {
        foreach (var pair in _items)
        {
            CS_UIStealthActionMarkerItem item =
                pair.Value;

            if (item == null)
            {
                continue;
            }

            item.ResetState();
            item.gameObject.SetActive(false);
        }
    }

    // =========================================================
    // 目印の生成
    // =========================================================

    private CS_UIStealthActionMarkerItem GetOrCreateItem(
        int id)
    {
        if (_items.TryGetValue(
                id,
                out CS_UIStealthActionMarkerItem existing))
        {
            return existing;
        }

        if (_itemPrefab == null ||
            _itemsRoot == null)
        {
            return null;
        }

        CS_UIStealthActionMarkerItem item =
            Instantiate(
                _itemPrefab,
                _itemsRoot
            );

        item.SetInputType(_isKeyboardMouse);

        _items[id] = item;

        return item;
    }

    // =========================================================
    // 入力方式
    // =========================================================

    private void HandleInputTypeChanged(
        CS_CustomInputActionManager.InputType inputType)
    {
        ApplyInputType(inputType);
    }

    private void ApplyInputType(
        CS_CustomInputActionManager.InputType inputType)
    {
        _isKeyboardMouse =
            inputType ==
            CS_CustomInputActionManager.InputType
                .KeyboardMouse;

        foreach (var pair in _items)
        {
            if (pair.Value != null)
            {
                pair.Value.SetInputType(
                    _isKeyboardMouse
                );
            }
        }
    }

    // =========================================================
    // 終了処理
    // =========================================================

    private void OnDestroy()
    {
        foreach (var pair in _items)
        {
            if (pair.Value != null)
            {
                Destroy(pair.Value.gameObject);
            }
        }

        _items.Clear();
        _activeIds.Clear();
    }
}