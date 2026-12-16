/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-16 | 初回作成
 * ================================================ */

using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 配置ツールの「ホログラム広告」の設定欄
/// </summary>
public static class CSED_PlacementHologramSettings
{
    private const int _columns = 4;
    private const float _thumbnailSize = 56.0f;

    private static readonly string[] _modeNames = { "固定(選んだ中からランダムに1つ)", "順番に流す" };
    private static readonly string[] _orderNames = { "番号の若い順", "番号の古い(大きい)順" };
    private static readonly string[] _transitionNames = { "なし", "フェード", "スライド(横)", "スライド(上)", "ワイプ", "フリップ" };

    public static void Draw()
    {
        DrawDisplay();
        EditorGUILayout.Space();
        CSED_PlacementState.hologramSize = Mathf.Max(0.5f, EditorGUILayout.FloatField("大きさ(一辺 m)", CSED_PlacementState.hologramSize));
        CSED_PlacementState.hologramBottomHeight = Mathf.Max(0.0f, EditorGUILayout.FloatField(new GUIContent("床からの高さ(m)", "床・屋上に置く時の、下端の高さ。壁をクリックした時は、クリックした点が中心になる"), CSED_PlacementState.hologramBottomHeight));

        DrawSymbols();
        DrawApplyButton();
    }

    private static void DrawDisplay()
    {
        CSED_PlacementState.hologramMode = (CSE_HologramDisplayMode)EditorGUILayout.Popup("表示モード", (int)CSED_PlacementState.hologramMode, _modeNames);
        if (CSED_PlacementState.hologramMode != CSE_HologramDisplayMode.Sequence) return;

        CSED_PlacementState.hologramOrder = (CSE_HologramOrder)EditorGUILayout.Popup("流す順番", (int)CSED_PlacementState.hologramOrder, _orderNames);
        CSED_PlacementState.hologramInterval = Mathf.Max(0.1f, EditorGUILayout.FloatField("SwitchInterval(秒)", CSED_PlacementState.hologramInterval));
        CSED_PlacementState.hologramTransition = (CSE_HologramTransition)EditorGUILayout.Popup("切り替わり方", (int)CSED_PlacementState.hologramTransition, _transitionNames);
        if (CSED_PlacementState.hologramTransition == CSE_HologramTransition.None) return;

        CSED_PlacementState.hologramTransitionTime = Mathf.Max(0.05f, EditorGUILayout.FloatField("切り替わりの時間(秒)", CSED_PlacementState.hologramTransitionTime));
    }

    // 使う画像のチェックボックス(画像の一覧は、プレハブに登録してあるもの)
    private static void DrawSymbols()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(CSED_PlacementBuilder.hologramPrefabPath);
        if (prefab == null)
        {
            EditorGUILayout.HelpBox("プレハブが見つかりません: " + CSED_PlacementBuilder.hologramPrefabPath, MessageType.Error);
            return;
        }

        IReadOnlyList<Texture2D> symbols = prefab.GetComponent<CS_HologramSymbol>().symbols;
        EditorGUILayout.Space();
        EditorGUILayout.LabelField($"使う画像({CSED_PlacementState.GetHologramNumbers(symbols.Count).Count} / {symbols.Count})", EditorStyles.boldLabel);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("全部選ぶ")) SetAll(symbols.Count, true);
            if (GUILayout.Button("全部外す")) SetAll(symbols.Count, false);
        }

        for (int row = 0; row * _columns < symbols.Count; row++)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                for (int i = row * _columns; i < Mathf.Min((row + 1) * _columns, symbols.Count); i++) DrawSymbol(symbols[i], i + 1);
                GUILayout.FlexibleSpace();
            }
        }

        if (CSED_PlacementState.GetHologramNumbers(symbols.Count).Count == 0) EditorGUILayout.HelpBox("1つ以上選んでください(選ばないと置けません)", MessageType.Warning);
    }

    private static void DrawSymbol(Texture2D texture, int number)
    {
        using (new EditorGUILayout.VerticalScope(GUILayout.Width(_thumbnailSize + 8.0f)))
        {
            Rect rect = GUILayoutUtility.GetRect(_thumbnailSize, _thumbnailSize, GUILayout.Width(_thumbnailSize));
            EditorGUI.DrawRect(rect, Color.black);
            if (texture != null) GUI.DrawTexture(rect, texture, ScaleMode.ScaleToFit);

            bool used = CSED_PlacementState.IsHologramUsed(number);
            bool next = EditorGUILayout.ToggleLeft(number.ToString("00"), used, GUILayout.Width(_thumbnailSize));
            if (GUI.Button(rect, GUIContent.none, GUIStyle.none)) next = !used;
            if (next != used) CSED_PlacementState.SetHologramUsed(number, next);
        }
    }

    private static void SetAll(int count, bool used)
    {
        for (int number = 1; number <= count; number++) CSED_PlacementState.SetHologramUsed(number, used);
    }

    private static void DrawApplyButton()
    {
        CS_HologramSymbol[] selected = Selection.GetFiltered<CS_HologramSymbol>(SelectionMode.Editable);
        using (new EditorGUI.DisabledScope(selected.Length == 0))
        {
            if (!GUILayout.Button("選んでいる広告へ、この画像と表示の設定を入れる")) return;

            foreach (CS_HologramSymbol hologram in selected) CSED_PlacementBuilder.ApplyHologramValues(hologram);
        }
    }
}
