#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using HoudiniEngineUnity;
using UnityEditor;
using UnityEngine;

/// <summary>
/// HDAのTOP出力をベイクする前に、エリアごとの保存先の名前を決めるウィンドウ。
/// HDAのノード名はどのエリアでも同じになることがあり、そのままだと別のエリアに上書きしてしまうため、ここで名前を付ける。
/// 保存先は、出力先にある既存のエリアから選ぶか、新しい名前を入力する。
/// CSED_HdaTopOutputBaker のベイクのメニューから開く。
/// </summary>
public class CSED_HdaBakeAreaNameWindow : EditorWindow
{
    // プルダウンの先頭に出す、新しく作るときの項目
    private const string newAreaLabel = "(新しく作る)";

    /// <summary>
    /// 1エリア分の入力内容
    /// </summary>
    private class AreaEntry
    {
        public string sourceName;           // 見つかったエリアの名前(HEU_GeoSync の親の名前)
        public List<HEU_GeoSync> syncs;     // このエリアの HEU_GeoSync
        public int selectedIndex;           // プルダウンで選んだ番号(0 = 新しく作る)
        public string newName;              // 新しく作るときの名前
    }

    private List<AreaEntry> _entries = new List<AreaEntry>();
    private List<string> _existingAreaNames = new List<string>();
    private string[] _options;
    private Vector2 _scroll;

    /// <summary>
    /// ウィンドウを開く。
    /// </summary>
    /// <param name="areas">見つかったエリアの名前と、そのエリアの HEU_GeoSync</param>
    public static void Open(Dictionary<string, List<HEU_GeoSync>> areas)
    {
        CSED_HdaBakeAreaNameWindow window = GetWindow<CSED_HdaBakeAreaNameWindow>(true, "HDAベイク: エリア名を入力");
        window.Setup(areas);
        window.minSize = new Vector2(480f, 220f);
        window.ShowUtility();
    }

    /// <summary>
    /// 入力欄を、見つかったエリアの数だけ用意する。名前の初期値は見つかったエリアの名前。
    /// </summary>
    private void Setup(Dictionary<string, List<HEU_GeoSync>> areas)
    {
        _existingAreaNames = CSED_HdaTopOutputBaker.GetAreaFolderNames();
        _options = new[] { newAreaLabel }.Concat(_existingAreaNames).ToArray();
        _entries = areas.Select(area => new AreaEntry
        {
            sourceName = area.Key,
            syncs = area.Value,
            selectedIndex = 0,
            newName = area.Key,
        }).ToList();
    }

    private void OnGUI()
    {
        EditorGUILayout.HelpBox("保存するエリアを選ぶか、新しい名前を入力してください。選んだ名前のフォルダに保存します。", MessageType.Info);

        // スクリプトの再コンパイルなどで中身が消えたときは、開き直してもらう
        if (_entries.Count == 0)
        {
            EditorGUILayout.HelpBox("ベイクするエリアがありません。ウィンドウを閉じて、もう一度メニューから開いてください。", MessageType.Warning);
        }

        _scroll = EditorGUILayout.BeginScrollView(_scroll);
        foreach (AreaEntry entry in _entries)
        {
            DrawEntry(entry);
        }
        EditorGUILayout.EndScrollView();

        DrawButtons();
    }

    /// <summary>
    /// 1エリア分の、保存先のプルダウン・名前の入力欄・保存先の見本・注意を描く。
    /// </summary>
    private void DrawEntry(AreaEntry entry)
    {
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            EditorGUILayout.LabelField("見つかったエリア", $"{entry.sourceName}(地区 {entry.syncs.Count} 個)");
            entry.selectedIndex = EditorGUILayout.Popup("保存先", entry.selectedIndex, _options);

            // 既存のエリアを選んだときは、名前はそのフォルダ名に決まるので入力できなくする
            using (new EditorGUI.DisabledScope(entry.selectedIndex != 0))
            {
                string shownName = entry.selectedIndex == 0 ? entry.newName : GetTargetName(entry);
                string inputName = EditorGUILayout.TextField("エリア名", shownName);
                if (entry.selectedIndex == 0) entry.newName = inputName;
            }

            string targetName = GetTargetName(entry);
            if (!CSED_HdaTopOutputBaker.IsValidAreaName(targetName))
            {
                EditorGUILayout.HelpBox("名前が空か、フォルダ名に使えない文字(/ \\ : * ? \" < > | など)があります。", MessageType.Error);
                return;
            }

            if (IsDuplicated(targetName))
            {
                EditorGUILayout.HelpBox("ほかのエリアと同じ名前になっています。", MessageType.Error);
                return;
            }

            string areaFolder = CSED_HdaTopOutputBaker.baseFolder + "/" + targetName;
            EditorGUILayout.LabelField(
                "保存先:\n" + areaFolder + "/" + targetName + ".prefab\n" +
                areaFolder + "/" + targetName + CSED_HdaTopOutputBaker.districtFolderSuffix + "/(地区Prefab)",
                EditorStyles.wordWrappedMiniLabel);

            if (_existingAreaNames.Contains(targetName))
            {
                EditorGUILayout.HelpBox("既にあるエリアです。ベイクすると、中の地区Prefabを作り直します。", MessageType.Warning);
            }
        }
    }

    /// <summary>
    /// キャンセルとベイクのボタンを描く。入力に問題があるときはベイクを押せなくする。
    /// </summary>
    private void DrawButtons()
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("キャンセル", GUILayout.Width(100f))) Close();

            using (new EditorGUI.DisabledScope(!CanBake()))
            {
                if (GUILayout.Button("ベイク", GUILayout.Width(100f))) Bake();
            }
        }
    }

    /// <summary>
    /// 既存のエリアへ上書きするときは確認してから、ウィンドウを閉じてベイクする。
    /// </summary>
    private void Bake()
    {
        List<string> overwriteNames = _entries.Select(GetTargetName).Where(_existingAreaNames.Contains).ToList();
        if (overwriteNames.Count > 0)
        {
            string message = string.Join("\n", overwriteNames.Select(name => CSED_HdaTopOutputBaker.baseFolder + "/" + name)) +
                             "\n\nは既にあります。中の地区Prefabを消して、作り直しますか?";
            if (!EditorUtility.DisplayDialog("上書きの確認", message, "上書きする", "やめる")) return;
        }

        // ウィンドウを開いている間にシーンが変わって、消えた HEU_GeoSync は除く
        List<KeyValuePair<string, List<HEU_GeoSync>>> areas = _entries
            .Select(entry => new KeyValuePair<string, List<HEU_GeoSync>>(GetTargetName(entry), entry.syncs.Where(sync => sync != null).ToList()))
            .Where(area => area.Value.Count > 0)
            .ToList();

        Close();
        if (areas.Count == 0)
        {
            Debug.LogWarning("[HdaTopOutputBaker] ベイクする HEU_GeoSync が見つかりません。もう一度「〇〇_OUTPUTS」を選んでやり直してください。");
            return;
        }

        CSED_HdaTopOutputBaker.BakeAreas(areas);
    }

    /// <summary>
    /// すべてのエリアの名前が、フォルダ名として使えて、ほかと重なっていないかを返す。
    /// </summary>
    private bool CanBake()
    {
        if (_entries.Count == 0) return false;
        return _entries.Select(GetTargetName).All(name => CSED_HdaTopOutputBaker.IsValidAreaName(name) && !IsDuplicated(name));
    }

    /// <summary>
    /// 同じ保存先の名前が、2つ以上のエリアで使われているかを返す。
    /// </summary>
    private bool IsDuplicated(string targetName)
    {
        return _entries.Count(entry => GetTargetName(entry) == targetName) > 1;
    }

    /// <summary>
    /// 保存先の名前を返す。既存のエリアを選んでいればそのフォルダ名、新しく作るなら入力した名前。
    /// </summary>
    private string GetTargetName(AreaEntry entry)
    {
        return entry.selectedIndex == 0 ? entry.newName : _existingAreaNames[entry.selectedIndex - 1];
    }
}
#endif
