using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/*
 * 路地プランナーの陣形を配置する(EditorWindow)
 * 路地プランナー(Tools/AlleyPlanner)の「作業を保存」のファイル(JSON)を読み、悪人の陣形をField.prefabのソロの悪人に反映する
 *
 * 制作者：　中出峻輔
 */

// ========================================
/*
 * メモ
 * ・メニュー: Tools/Villain/路地プランナーの陣形を配置する
 * ・JSONの formations を1つずつ反映する(一覧でチェックした物だけ)
 *   spawnPoint がある: Field_Solo1 の中の同じ名前のスポーン位置を、位置・向きごと合わせ、パターンのアセットを書き換える
 *     そのパターンを他のスポーン位置でも使っている時は、複製してから書き換える(他のスポーン位置を変えないため)
 *   spawnPoint が無い(新規): 一番近いスポーン位置と同じ親に VillainSpawnPoint_(番号) を足し、パターンのアセットを新しく作って付ける
 *     同じ所(0.3m以内)に既にスポーン位置があれば、それを使う(同じファイルを2回読んでも増えないように)
 * ・位置はスポーン位置からの相対(x: 右 / z: 前)。高さは、そのパターンの今の高さ(地面の高さ)を使う
 *   (JSONに height がある物は屋根の上など。そのワールドの高さにする)。ゲーム中にNavMeshの上に合わせる
 * ・Field.prefab は LoadPrefabContents で開いて保存する(Undoは無い。戻す時はgitで戻す)
 * ・マルチのフィールド(Field_Multi)には反映しない。必要ならマルチの配置を作り直す
 * ・候補セット(JSONの spawnClusters。路地プランナーで、近くの悪人グループをまとめた物)
 *   「候補セットを反映する」がオンなら、Field_Solo1 の中の全部のスポーン位置の候補セット(CS_VillainSpawnPoint.spawnCluster)を一度空にしてから、
 *   JSONのとおりに名前を入れる(ゲーム中は、候補セットごとにランダムな1か所、入っていない位置は必ず湧く。CS_VillainSpawner)
 *   メンバーは spawnPoint(スポーン位置の名前)で探す。spawnPoint が無い物(プランナーで新しく作った陣形)は、formation(陣形の名前)で、
 *   同じ読み込みで足した・使ったスポーン位置を探す(その陣形もチェックして配置する必要がある)
 *   陣形が無く、候補セットだけのファイルも読める
 */
// ========================================

public class CSED_VillainPlannerImport : EditorWindow
{
    private const string _fieldPrefabPath = "Assets/Programmer/Prefab/Field/Field.prefab";
    private const string _spawnPrefabPath = "Assets/Programmer/Prefab/Field/FieldElement/Villain/VillainSpawnPoint.prefab";
    private const string _patternFolder = "Assets/Programmer/Database/Villain/Patrol";
    private const string _soloName = "Field_Solo1";
    private const string _spawnPrefix = "VillainSpawnPoint_";
    private const float _samePlaceDistance = 0.3f;    // 新規の陣形を、既にあるスポーン位置と同じ物とみなす距離(m)
    private const float _defaultGroundOffset = -6.35f; // 高さが分からない時の、地面のスポーン位置からの高さ(m)

    // ---- JSONの形(路地プランナーの exportForm と同じ名前) ----
    [Serializable] private class PlannerFile { public string format; public int version; public FormationData[] formations; public ClusterData[] spawnClusters; }
    [Serializable] private class ClusterData { public string name; public ClusterMember[] members; }
    [Serializable] private class ClusterMember { public string spawnPoint; public string formation; }
    [Serializable] private class FormationData { public string name; public string change; public string spawnPoint; public string patternAsset; public string memo; public string[] insideBuildings; public SpawnData spawn; public RouteData[] routes; public ExecutorData[] executors; }
    [Serializable] private class SpawnData { public float x; public float z; public float yaw; }
    [Serializable] private class XZ { public float x; public float z; }
    [Serializable] private class RouteData { public string color; public int loopModeValue; public float speed; public float startAngle; public ShapeData formation; public PointData[] points; }
    [Serializable] private class ShapeData { public int followerCount; public int shapeValue; public float spacing; }
    [Serializable] private class PointData { public XZ localPosition; public float height; public ActionData[] actions; }
    [Serializable] private class ActionData { public int typeValue; public float seconds; public float angle; }
    [Serializable] private class ExecutorData { public XZ localPosition; public float height; public float angle; public int motionValue; public XZ carryLocalPosition; }

    private string _path;
    private PlannerFile _file;
    private bool[] _checked;
    private bool _applyClusters;   // 候補セットを反映するか(ファイルに候補セットが入っている時だけ)
    private readonly List<string> _log = new List<string>();
    private Vector2 _scroll;

    [MenuItem("Tools/Villain/路地プランナーの陣形を配置する")]
    private static void Open() => GetWindow<CSED_VillainPlannerImport>("陣形の配置");

    private void OnGUI()
    {
        EditorGUILayout.HelpBox("路地プランナーの「作業を保存」で作ったファイル(JSON)の陣形を、Field.prefab のソロの悪人に反映します。", MessageType.Info);
        if (GUILayout.Button("作業ファイル(JSON)を開く", GUILayout.Height(28))) Load(EditorUtility.OpenFilePanel("路地プランナーの作業ファイル", "", "json"));
        if (_file == null) return;

        EditorGUILayout.LabelField(Path.GetFileName(_path), EditorStyles.boldLabel);
        _scroll = EditorGUILayout.BeginScrollView(_scroll);
        for (int i = 0; i < _file.formations.Length; i++) DrawFormation(i);
        DrawClusters();
        DrawLog();
        EditorGUILayout.EndScrollView();

        using (new EditorGUI.DisabledScope(Array.IndexOf(_checked, true) < 0 && !_applyClusters))
        {
            if (GUILayout.Button("チェックした陣形・候補セットを Field.prefab に反映する", GUILayout.Height(32))) ConfirmAndApply();
        }
    }

    // 作業ファイルを読む
    private void Load(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        PlannerFile file = null;
        try { file = JsonUtility.FromJson<PlannerFile>(File.ReadAllText(path)); }
        catch (Exception e) { Debug.LogError("路地プランナーの作業ファイルを読めませんでした: " + e.Message); }
        bool hasFormations = file != null && file.formations != null && file.formations.Length > 0;
        bool hasClusters = file != null && file.spawnClusters != null;
        if (file == null || file.format != "alley-planner" || (!hasFormations && !hasClusters))
        {
            EditorUtility.DisplayDialog("陣形の配置", "陣形も候補セットも入っていないファイルです。路地プランナーで陣形・候補セットを作ってから「作業を保存」したファイルを選んでください。", "OK");
            return;
        }
        if (file.formations == null) file.formations = new FormationData[0];
        _path = path;
        _file = file;
        _checked = new bool[file.formations.Length];
        for (int i = 0; i < _checked.Length; i++) _checked[i] = true;
        _applyClusters = hasClusters;
        _log.Clear();
    }

    // 一覧の1行(チェック・名前・人数・メモ・建物の中の警告)
    private void DrawFormation(int i)
    {
        FormationData f = _file.formations[i];
        int executors = f.executors?.Length ?? 0, leaders = f.routes?.Length ?? 0, followers = 0;
        if (f.routes != null) foreach (RouteData r in f.routes) followers += r.formation?.followerCount ?? 0;

        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        string title = string.IsNullOrEmpty(f.spawnPoint) ? $"{f.name}(新しいスポーン位置)" : $"{f.spawnPoint}(パターンを変更)";
        _checked[i] = EditorGUILayout.ToggleLeft(title, _checked[i], EditorStyles.boldLabel);
        EditorGUILayout.LabelField($"実行役・見張り {executors} / 巡回 {leaders} / 付いてくる {followers} ・ 位置 x {f.spawn.x:0.0}, z {f.spawn.z:0.0} ・ 向き {f.spawn.yaw:0}°");
        if (!string.IsNullOrEmpty(f.memo)) EditorGUILayout.LabelField("メモ: " + f.memo, EditorStyles.wordWrappedLabel);
        if (f.insideBuildings != null && f.insideBuildings.Length > 0) EditorGUILayout.HelpBox("建物の中にある: " + string.Join("・", f.insideBuildings), MessageType.Warning);
        EditorGUILayout.EndVertical();
    }

    // 候補セットの一覧と、反映するかのチェック
    private void DrawClusters()
    {
        if (_file.spawnClusters == null) return;

        EditorGUILayout.Space();
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        _applyClusters = EditorGUILayout.ToggleLeft($"候補セットを反映する({_file.spawnClusters.Length}個。今の候補セットは全部消してから入れ直す)", _applyClusters, EditorStyles.boldLabel);
        foreach (ClusterData c in _file.spawnClusters)
        {
            List<string> names = new List<string>();
            if (c.members != null) foreach (ClusterMember m in c.members) names.Add(string.IsNullOrEmpty(m.spawnPoint) ? $"{m.formation}(新しい陣形)" : m.spawnPoint);
            EditorGUILayout.LabelField($"{c.name}: {names.Count}か所の中から1つ … {string.Join("・", names)}", EditorStyles.wordWrappedLabel);
        }
        EditorGUILayout.EndVertical();
    }

    private void DrawLog()
    {
        if (_log.Count == 0) return;
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("結果", EditorStyles.boldLabel);
        foreach (string line in _log) EditorGUILayout.LabelField(line, EditorStyles.wordWrappedLabel);
    }

    private void ConfirmAndApply()
    {
        int count = 0;
        foreach (bool c in _checked) if (c) count++;
        string clusters = _applyClusters ? $"\n候補セット {_file.spawnClusters.Length}個も反映します(今の候補セットは全部消してから入れ直します)。" : "";
        string message = $"{count}個の陣形を Field.prefab(ソロ)とパターンのアセットに反映します。{clusters}\n\nUndoはできません(戻す時はgitで戻してください)。マルチのフィールドには反映しません。";
        if (!EditorUtility.DisplayDialog("陣形の配置", message, "配置する", "やめる")) return;
        Apply();
    }

    // チェックした陣形を反映する
    private void Apply()
    {
        _log.Clear();
        GameObject spawnPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(_spawnPrefabPath);
        GameObject root = PrefabUtility.LoadPrefabContents(_fieldPrefabPath);
        try
        {
            Transform solo = FindChild(root.transform, _soloName);
            if (solo == null) { _log.Add($"Field.prefab の中に {_soloName} が見つかりません"); return; }

            List<CS_VillainSpawnPoint> spawns = new List<CS_VillainSpawnPoint>(solo.GetComponentsInChildren<CS_VillainSpawnPoint>(true));
            Dictionary<string, CS_VillainSpawnPoint> byFormation = new Dictionary<string, CS_VillainSpawnPoint>();   // 陣形の名前 → 反映したスポーン位置
            for (int i = 0; i < _file.formations.Length; i++)
            {
                if (!_checked[i]) continue;
                FormationData f = _file.formations[i];
                CS_VillainSpawnPoint spawn = string.IsNullOrEmpty(f.spawnPoint) ? FindOrCreateSpawn(f, spawns, spawnPrefab) : spawns.Find(s => s.name == f.spawnPoint);
                if (spawn == null) { _log.Add($"× {f.name}: スポーン位置 {f.spawnPoint} が {_soloName} の中に見つかりません"); continue; }
                ApplyFormation(f, spawn, spawns);
                if (!string.IsNullOrEmpty(f.name)) byFormation[f.name] = spawn;
            }
            if (_applyClusters) ApplyClusters(spawns, byFormation);
            PrefabUtility.SaveAsPrefabAsset(root, _fieldPrefabPath);
            AssetDatabase.SaveAssets();
        }
        catch (Exception e)
        {
            _log.Add("× 途中で止まりました: " + e.Message);
            Debug.LogException(e);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // 候補セットを反映する(全部のスポーン位置を一度空にしてから、JSONのとおりに名前を入れる)
    private void ApplyClusters(List<CS_VillainSpawnPoint> spawns, Dictionary<string, CS_VillainSpawnPoint> byFormation)
    {
        foreach (CS_VillainSpawnPoint s in spawns) SetCluster(s, "");

        int assigned = 0;
        foreach (ClusterData c in _file.spawnClusters)
        {
            if (c.members == null) continue;
            int count = 0;
            foreach (ClusterMember m in c.members)
            {
                CS_VillainSpawnPoint spawn = !string.IsNullOrEmpty(m.spawnPoint) ? spawns.Find(s => s.name == m.spawnPoint)
                    : !string.IsNullOrEmpty(m.formation) && byFormation.TryGetValue(m.formation, out CS_VillainSpawnPoint found) ? found : null;
                if (spawn == null)
                {
                    _log.Add($"× 候補セット {c.name}: {(string.IsNullOrEmpty(m.spawnPoint) ? m.formation + "(新しい陣形。陣形もチェックして配置してください)" : m.spawnPoint)} が見つかりません");
                    continue;
                }
                SetCluster(spawn, c.name);
                count++;
            }
            assigned += count;
            _log.Add($"○ 候補セット {c.name}: {count}か所(ゲーム中はこの中から1つ湧く)");
        }
        _log.Add($"○ 候補セット {_file.spawnClusters.Length}個・{assigned}か所を入れました(ほかの {spawns.Count - assigned}か所は必ず湧く)");
    }

    private static void SetCluster(CS_VillainSpawnPoint spawn, string clusterName)
    {
        SerializedObject serialized = new SerializedObject(spawn);
        SerializedProperty property = serialized.FindProperty("_spawnCluster");
        if (property.stringValue == clusterName) return;

        property.stringValue = clusterName;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    // 1つの陣形を反映する(スポーン位置の位置・向きと、パターン)
    private void ApplyFormation(FormationData f, CS_VillainSpawnPoint spawn, List<CS_VillainSpawnPoint> spawns)
    {
        CS_VillainPatrolRoute route = spawn.GetComponent<CS_VillainPatrolRoute>();
        if (route == null) { _log.Add($"× {spawn.name}: 巡回(CS_VillainPatrolRoute)がありません"); return; }

        Transform t = spawn.transform;
        t.position = new Vector3(f.spawn.x, t.position.y, f.spawn.z);
        t.rotation = Quaternion.Euler(0f, f.spawn.yaw, 0f);

        CSO_VillainPatrolPattern pattern = GetWritablePattern(route, spawn.name, spawns, out string note);
        float groundOffset = GroundOffset(pattern, spawns, spawn);
        WritePattern(pattern, f, t.position.y, groundOffset);
        _log.Add($"○ {spawn.name}: 位置・向きと {pattern.name} を書き換えました{note}");
    }

    // ---- スポーン位置 ----
    // 新規の陣形のスポーン位置: 同じ所にあればそれ、無ければ一番近いスポーン位置と同じ親に足す
    private CS_VillainSpawnPoint FindOrCreateSpawn(FormationData f, List<CS_VillainSpawnPoint> spawns, GameObject prefab)
    {
        Vector2 at = new Vector2(f.spawn.x, f.spawn.z);
        CS_VillainSpawnPoint nearest = null;
        float best = float.MaxValue;
        foreach (CS_VillainSpawnPoint s in spawns)
        {
            float d = Vector2.Distance(at, new Vector2(s.transform.position.x, s.transform.position.z));
            if (d < best) { best = d; nearest = s; }
        }
        if (nearest != null && best <= _samePlaceDistance)
        {
            _log.Add($"・{f.name}: 同じ所にある {nearest.name} を使います");
            return nearest;
        }
        if (prefab == null || nearest == null) { _log.Add($"× {f.name}: スポーン位置のプレハブが見つかりません"); return null; }

        GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, nearest.transform.parent);
        go.name = _spawnPrefix + NextSpawnNumber(spawns);
        go.transform.position = new Vector3(f.spawn.x, nearest.transform.position.y, f.spawn.z);
        CS_VillainSpawnPoint spawn = go.GetComponent<CS_VillainSpawnPoint>();
        spawns.Add(spawn);
        _log.Add($"・{f.name}: {go.name} を足しました({nearest.transform.parent.name} の中)");
        return spawn;
    }

    // スポーン位置の番号の次(VillainSpawnPoint_(番号) の一番大きい番号 + 1)
    private static int NextSpawnNumber(List<CS_VillainSpawnPoint> spawns)
    {
        int max = 0;
        foreach (CS_VillainSpawnPoint s in spawns)
        {
            if (!s.name.StartsWith(_spawnPrefix)) continue;
            string digits = s.name.Substring(_spawnPrefix.Length).Split(' ')[0];
            if (int.TryParse(digits, out int n)) max = Mathf.Max(max, n);
        }
        return max + 1;
    }

    // ---- パターン ----
    // 書き換えてよいパターン(無ければ作る。他のスポーン位置でも使っていれば複製する)
    private CSO_VillainPatrolPattern GetWritablePattern(CS_VillainPatrolRoute route, string spawnName, List<CS_VillainSpawnPoint> spawns, out string note)
    {
        note = "";
        CSO_VillainPatrolPattern current = route.pattern;
        if (current != null && CountUsers(current, spawns) <= 1) return current;

        string path = AssetDatabase.GenerateUniqueAssetPath($"{_patternFolder}/DB_VillainPatrol_{spawnName}.asset");
        CSO_VillainPatrolPattern created = current != null ? Instantiate(current) : CreateInstance<CSO_VillainPatrolPattern>();
        AssetDatabase.CreateAsset(created, path);
        route.pattern = created;
        note = current != null ? $"(他のスポーン位置と共有していたので {current.name} を複製しました)" : "(パターンを新しく作りました)";
        return created;
    }

    private static int CountUsers(CSO_VillainPatrolPattern pattern, List<CS_VillainSpawnPoint> spawns)
    {
        int n = 0;
        foreach (CS_VillainSpawnPoint s in spawns)
        {
            CS_VillainPatrolRoute r = s.GetComponent<CS_VillainPatrolRoute>();
            if (r != null && r.pattern == pattern) n++;
        }
        return n;
    }

    // 地面の高さ(スポーン位置からの相対)。今のパターンの位置の高さ、無ければ一番近いスポーン位置のパターンから
    private static float GroundOffset(CSO_VillainPatrolPattern pattern, List<CS_VillainSpawnPoint> spawns, CS_VillainSpawnPoint self)
    {
        if (TryLowestY(pattern, out float y)) return y;
        float best = float.MaxValue;
        float found = _defaultGroundOffset;
        foreach (CS_VillainSpawnPoint s in spawns)
        {
            if (s == self) continue;
            CS_VillainPatrolRoute r = s.GetComponent<CS_VillainPatrolRoute>();
            if (r == null || !TryLowestY(r.pattern, out float other)) continue;
            float d = Vector3.Distance(s.transform.position, self.transform.position);
            if (d < best) { best = d; found = other + s.transform.position.y - self.transform.position.y; }
        }
        return found;
    }

    // パターンの中で一番低い位置の高さ(屋根の上の物を地面とみなさないため)
    private static bool TryLowestY(CSO_VillainPatrolPattern pattern, out float y)
    {
        y = float.MaxValue;
        if (pattern == null) return false;
        SerializedObject so = new SerializedObject(pattern);
        foreach (string list in new[] { "_executors", "_routes" })
        {
            SerializedProperty items = so.FindProperty(list);
            for (int i = 0; i < items.arraySize; i++)
            {
                SerializedProperty item = items.GetArrayElementAtIndex(i);
                if (list == "_executors") { y = Mathf.Min(y, item.FindPropertyRelative("_localPosition").vector3Value.y); continue; }
                SerializedProperty points = item.FindPropertyRelative("_points");
                for (int k = 0; k < points.arraySize; k++) y = Mathf.Min(y, points.GetArrayElementAtIndex(k).FindPropertyRelative("_localPosition").vector3Value.y);
            }
        }
        return y < float.MaxValue;
    }

    // パターンの中身を、陣形の内容で書き換える
    private static void WritePattern(CSO_VillainPatrolPattern pattern, FormationData f, float spawnY, float groundOffset)
    {
        SerializedObject so = new SerializedObject(pattern);
        Vector3 Local(XZ p, float height) => new Vector3(p?.x ?? 0f, height > 0f ? height - spawnY : groundOffset, p?.z ?? 0f);

        RouteData[] routes = f.routes ?? new RouteData[0];
        SerializedProperty routeList = so.FindProperty("_routes");
        routeList.arraySize = routes.Length;
        for (int i = 0; i < routes.Length; i++) WriteRoute(routeList.GetArrayElementAtIndex(i), routes[i], i, Local);

        ExecutorData[] executors = f.executors ?? new ExecutorData[0];
        SerializedProperty execList = so.FindProperty("_executors");
        execList.arraySize = executors.Length;
        for (int i = 0; i < executors.Length; i++)
        {
            SerializedProperty e = execList.GetArrayElementAtIndex(i);
            ExecutorData data = executors[i];
            Vector3 position = Local(data.localPosition, data.height);
            e.FindPropertyRelative("_localPosition").vector3Value = position;
            e.FindPropertyRelative("_angle").floatValue = data.angle;
            e.FindPropertyRelative("_motion").intValue = data.motionValue;
            // JsonUtilityは無い項目も空のクラスで作るので、車の位置は「運ぶ」の時だけ使う
            bool carry = data.motionValue == (int)CSE_VillainCrimeMotion.Carry && data.carryLocalPosition != null;
            e.FindPropertyRelative("_carryLocalPosition").vector3Value = carry ? new Vector3(data.carryLocalPosition.x, position.y, data.carryLocalPosition.z) : position;
        }
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(pattern);
    }

    private static void WriteRoute(SerializedProperty r, RouteData data, int index, Func<XZ, float, Vector3> local)
    {
        Color color = CSO_VillainPatrolPattern.palette[index % CSO_VillainPatrolPattern.palette.Length];
        if (!string.IsNullOrEmpty(data.color) && ColorUtility.TryParseHtmlString(data.color, out Color parsed)) color = parsed;
        r.FindPropertyRelative("_color").colorValue = color;
        r.FindPropertyRelative("_loopMode").intValue = data.loopModeValue;
        r.FindPropertyRelative("_speed").floatValue = Mathf.Max(CSO_VillainPatrolPattern.minSpeed, data.speed);
        r.FindPropertyRelative("_startAngle").floatValue = data.startAngle;

        SerializedProperty formation = r.FindPropertyRelative("_formation");
        formation.FindPropertyRelative("_followerCount").intValue = Mathf.Max(0, data.formation?.followerCount ?? 0);
        formation.FindPropertyRelative("_shape").intValue = data.formation?.shapeValue ?? 1;
        formation.FindPropertyRelative("_spacing").floatValue = Mathf.Max(0.5f, data.formation?.spacing ?? 1.5f);

        PointData[] points = data.points ?? new PointData[0];
        SerializedProperty pointList = r.FindPropertyRelative("_points");
        pointList.arraySize = points.Length;
        for (int k = 0; k < points.Length; k++)
        {
            SerializedProperty p = pointList.GetArrayElementAtIndex(k);
            p.FindPropertyRelative("_localPosition").vector3Value = local(points[k].localPosition, points[k].height);
            ActionData[] actions = points[k].actions ?? new ActionData[0];
            SerializedProperty actionList = p.FindPropertyRelative("_actions");
            actionList.arraySize = actions.Length;
            for (int a = 0; a < actions.Length; a++)
            {
                SerializedProperty act = actionList.GetArrayElementAtIndex(a);
                act.FindPropertyRelative("_type").intValue = actions[a].typeValue;
                act.FindPropertyRelative("_seconds").floatValue = Mathf.Max(0f, actions[a].seconds);
                act.FindPropertyRelative("_angle").floatValue = actions[a].angle;
            }
        }
    }

    private static Transform FindChild(Transform parent, string name)
    {
        foreach (Transform child in parent)
        {
            if (child.name == name) return child;
            Transform found = FindChild(child, name);
            if (found != null) return found;
        }
        return null;
    }
}
