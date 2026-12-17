/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-16 | 初回作成
 * 2026-12-17 | 「調整」で選んだ広告の設定を直せるようにした
 * 2026-12-17 | 表示モードと画像の設定欄を、広告ドローンでも使えるようにした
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
    private const float _boardSize = 5.0f;   // 板の一辺(m。根のScaleが1の時)

    private static readonly string[] _modeNames = { "固定(選んだ中からランダムに1つ)", "順番に流す" };
    private static readonly string[] _editModeNames = { "固定", "順番に流す" };
    private static readonly string[] _orderNames = { "番号の若い順", "番号の古い(大きい)順" };
    private static readonly string[] _transitionNames = { "なし", "フェード", "スライド(横)", "スライド(上)", "ワイプ", "フリップ" };

    public static void Draw()
    {
        CSED_PlacementState.hologramSize = Mathf.Max(0.5f, EditorGUILayout.FloatField("大きさ(一辺 m)", CSED_PlacementState.hologramSize));
        CSED_PlacementState.hologramBottomHeight = Mathf.Max(0.0f, EditorGUILayout.FloatField(new GUIContent("床からの高さ(m)", "床・屋上に置く時の、下端の高さ。壁をクリックした時は、クリックした点が中心になる"), CSED_PlacementState.hologramBottomHeight));

        EditorGUILayout.Space();
        DrawContent("1つ以上選んでください(選ばないと置けません)");
    }

    /// <summary>
    /// 表示モードと使う画像の設定欄(ホログラム広告と、広告ドローンで使う)
    /// </summary>
    /// <param name="noImageMessage">画像が1つも選ばれていない時の注意</param>
    public static void DrawContent(string noImageMessage)
    {
        DrawDisplay();
        DrawSymbols(noImageMessage);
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
    private static void DrawSymbols(string noImageMessage)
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

        DrawThumbnails(symbols, CSED_PlacementState.IsHologramUsed, CSED_PlacementState.SetHologramUsed);
        if (CSED_PlacementState.GetHologramNumbers(symbols.Count).Count == 0) EditorGUILayout.HelpBox(noImageMessage, MessageType.Warning);
    }

    // 画像の一覧を、チェックボックス付きで並べる
    private static void DrawThumbnails(IReadOnlyList<Texture2D> symbols, System.Func<int, bool> isUsed, System.Action<int, bool> setUsed)
    {
        for (int row = 0; row * _columns < symbols.Count; row++)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                for (int i = row * _columns; i < Mathf.Min((row + 1) * _columns, symbols.Count); i++) DrawSymbol(symbols[i], i + 1, isUsed, setUsed);
                GUILayout.FlexibleSpace();
            }
        }
    }

    private static void DrawSymbol(Texture2D texture, int number, System.Func<int, bool> isUsed, System.Action<int, bool> setUsed)
    {
        using (new EditorGUILayout.VerticalScope(GUILayout.Width(_thumbnailSize + 8.0f)))
        {
            Rect rect = GUILayoutUtility.GetRect(_thumbnailSize, _thumbnailSize, GUILayout.Width(_thumbnailSize));
            EditorGUI.DrawRect(rect, Color.black);
            if (texture != null) GUI.DrawTexture(rect, texture, ScaleMode.ScaleToFit);

            bool used = isUsed(number);
            bool next = EditorGUILayout.ToggleLeft(number.ToString("00"), used, GUILayout.Width(_thumbnailSize));
            if (GUI.Button(rect, GUIContent.none, GUIStyle.none)) next = !used;
            if (next != used) setUsed(number, next);
        }
    }

    /// <summary>
    /// 「調整」で選んでいる広告の、今の設定を出して、直すメソッド(変えた値は、すぐに広告へ入る)
    /// </summary>
    public static void DrawSelected(CS_HologramSymbol hologram)
    {
        EditorGUILayout.LabelField($"選んでいる広告: {hologram.name}", EditorStyles.boldLabel);

        float size = hologram.transform.localScale.x * _boardSize;
        float newSize = EditorGUILayout.DelayedFloatField("大きさ(一辺 m)", size);
        if (!Mathf.Approximately(size, newSize)) CSED_PlacementHologramEdit.SetScale(hologram.transform, newSize / _boardSize);

        SerializedObject serialized = new SerializedObject(hologram);
        SerializedProperty mode = serialized.FindProperty("_displayMode");
        mode.enumValueIndex = EditorGUILayout.Popup("表示モード", mode.enumValueIndex, _editModeNames);
        bool sequence = mode.enumValueIndex == (int)CSE_HologramDisplayMode.Sequence;
        if (sequence) DrawSelectedSequence(serialized);

        List<int> numbers = ReadNumbers(serialized.FindProperty("_selectedNumbers"), hologram.symbolCount);
        SerializedProperty shown = serialized.FindProperty("_symbolNumber");
        if (!sequence)
        {
            int index = Mathf.Max(0, numbers.IndexOf(shown.intValue));
            index = EditorGUILayout.Popup("表示する画像", index, numbers.ConvertAll(number => "Symbol" + number.ToString("00")).ToArray());
            shown.intValue = numbers[index];
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField($"使う画像({numbers.Count} / {hologram.symbolCount})", EditorStyles.boldLabel);
        if (GUILayout.Button("全部選ぶ"))
        {
            for (int number = 1; number <= hologram.symbolCount; number++)
            {
                if (!numbers.Contains(number)) numbers.Add(number);
            }
        }
        DrawThumbnails(hologram.symbols, numbers.Contains, (number, used) =>
        {
            if (used) numbers.Add(number);
            else if (numbers.Count > 1) numbers.Remove(number);   // 最後の1つは外せない
        });
        WriteNumbers(serialized, numbers);

        if (serialized.ApplyModifiedProperties())
        {
            CSED_PlacementState.RememberEdited(hologram.transform);
            SceneView.RepaintAll();
        }
    }

    private static void DrawSelectedSequence(SerializedObject serialized)
    {
        SerializedProperty order = serialized.FindProperty("_order");
        order.enumValueIndex = EditorGUILayout.Popup("流す順番", order.enumValueIndex, _orderNames);
        SerializedProperty interval = serialized.FindProperty("_switchInterval");
        interval.floatValue = Mathf.Max(0.1f, EditorGUILayout.FloatField("SwitchInterval(秒)", interval.floatValue));
        SerializedProperty transition = serialized.FindProperty("_transition");
        transition.enumValueIndex = EditorGUILayout.Popup("切り替わり方", transition.enumValueIndex, _transitionNames);
        if (transition.enumValueIndex == (int)CSE_HologramTransition.None) return;

        SerializedProperty time = serialized.FindProperty("_transitionTime");
        time.floatValue = Mathf.Max(0.05f, EditorGUILayout.FloatField("切り替わりの時間(秒)", time.floatValue));
    }

    // 広告に入っている画像の番号を返す(空なら全部)
    private static List<int> ReadNumbers(SerializedProperty selected, int count)
    {
        List<int> numbers = new List<int>();
        for (int i = 0; i < selected.arraySize; i++)
        {
            int number = selected.GetArrayElementAtIndex(i).intValue;
            if (number >= 1 && number <= count) numbers.Add(number);
        }
        if (numbers.Count == 0)
        {
            for (int number = 1; number <= count; number++) numbers.Add(number);
        }
        return numbers;
    }

    // 選んだ番号を広告へ書く(変わっていなければ、何もしない)。表示中の画像が外れたら、先頭の画像にする
    private static void WriteNumbers(SerializedObject serialized, List<int> numbers)
    {
        SerializedProperty selected = serialized.FindProperty("_selectedNumbers");
        numbers.Sort();
        List<int> current = ReadNumbers(selected, serialized.FindProperty("_symbols").arraySize);
        current.Sort();
        if (current.Count == numbers.Count && System.Linq.Enumerable.SequenceEqual(current, numbers)) return;

        selected.arraySize = numbers.Count;
        for (int i = 0; i < numbers.Count; i++) selected.GetArrayElementAtIndex(i).intValue = numbers[i];

        SerializedProperty shown = serialized.FindProperty("_symbolNumber");
        if (!numbers.Contains(shown.intValue)) shown.intValue = numbers[0];
    }

    private static void SetAll(int count, bool used)
    {
        for (int number = 1; number <= count; number++) CSED_PlacementState.SetHologramUsed(number, used);
    }

    private static void DrawApplyButton()
    {
        // 選んだ物の中の広告(広告ドローンを選んでいる時は、付いている広告)
        List<CS_HologramSymbol> selected = new List<CS_HologramSymbol>();
        foreach (GameObject target in Selection.gameObjects)
        {
            if (!EditorUtility.IsPersistent(target)) selected.AddRange(target.GetComponentsInChildren<CS_HologramSymbol>(true));
        }
        using (new EditorGUI.DisabledScope(selected.Count == 0))
        {
            if (!GUILayout.Button("選んでいる広告へ、この画像と表示の設定を入れる")) return;

            foreach (CS_HologramSymbol hologram in selected)
            {
                CSED_PlacementBuilder.ApplyHologramValues(hologram);
                CSED_PlacementState.RememberEdited(hologram.transform);
            }
        }
    }
}
