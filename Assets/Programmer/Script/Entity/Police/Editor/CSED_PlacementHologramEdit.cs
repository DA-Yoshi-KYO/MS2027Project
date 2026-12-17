/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-17 | 初回作成
 * ================================================ */

using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 配置ツールの「調整」道具の、ホログラム広告の部分。置いてある広告を、Sceneビューでクリックして選び、直す
/// 操作: 矢印 = 移動 / 水色の輪 = 向き(左右) / 右上の四角 = 大きさ。画像と表示モードは、ウィンドウで変える
/// </summary>
public static class CSED_PlacementHologramEdit
{
    private const float _halfSize = 2.5f;     // 板の半分の長さ(m。根のScaleが1の時)
    private const float _minScale = 0.1f;

    private static readonly Color _color = new Color(0.3f, 0.9f, 1.0f, 0.7f);
    private static readonly Color _selectedColor = new Color(1.0f, 0.95f, 0.2f);

    /// <summary>
    /// 今選んでいる広告(選んだ物か、その親)を返すメソッド(無ければnull)
    /// </summary>
    public static CS_HologramSymbol GetSelected()
    {
        GameObject selected = Selection.activeGameObject;
        CS_HologramSymbol hologram = selected != null ? selected.GetComponentInParent<CS_HologramSymbol>() : null;
        return hologram != null && !EditorUtility.IsPersistent(hologram) ? hologram : null;
    }

    /// <summary>
    /// 広告の枠と、選んでいる広告の移動・向き・大きさのハンドルを出すメソッド(Sceneビューのすべての回に呼ぶ)
    /// </summary>
    public static void Handle()
    {
        CS_HologramSymbol selected = GetSelected();
        if (Event.current.type == EventType.Repaint) DrawFrames(selected);
        if (selected != null) DrawHandles(selected.transform);
    }

    /// <summary>
    /// マウスの位置にある広告を選ぶメソッド(重なっている時は、手前の物)
    /// </summary>
    /// <returns>選んだか</returns>
    public static bool Pick(Vector2 mousePosition)
    {
        Ray ray = HandleUtility.GUIPointToWorldRay(mousePosition);
        CS_HologramSymbol nearest = null;
        float nearestDistance = float.MaxValue;
        foreach (CS_HologramSymbol hologram in GetAll())
        {
            Transform board = hologram.transform;
            if (!new Plane(board.forward, board.position).Raycast(ray, out float distance) || distance >= nearestDistance) continue;

            Vector3 local = board.InverseTransformPoint(ray.GetPoint(distance));
            if (Mathf.Abs(local.x) > _halfSize || Mathf.Abs(local.y) > _halfSize) continue;

            nearest = hologram;
            nearestDistance = distance;
        }

        if (nearest == null) return false;

        Selection.activeGameObject = nearest.gameObject;
        return true;
    }

    /// <summary>
    /// 広告の大きさ(板の一辺 m)を変えるメソッド
    /// </summary>
    public static void SetScale(Transform board, float scale)
    {
        Record(board, "ホログラム広告の大きさを変える");
        board.localScale = Vector3.one * Mathf.Max(_minScale, scale);
        PrefabUtility.RecordPrefabInstancePropertyModifications(board);
    }

    /// <summary>
    /// 直した広告の、位置・向き・大きさ・表示の設定を、指定したプレハブへ反映する(Apply)メソッド
    /// </summary>
    public static void ApplyToPrefab(CS_HologramSymbol hologram, string prefabPath, ref int applied, ref int failed)
    {
        GameObject root = PrefabUtility.GetOutermostPrefabInstanceRoot(hologram.gameObject);
        if (root == null) return;

        if (PrefabUtility.IsAddedGameObjectOverride(hologram.gameObject))
        {
            Debug.LogWarning($"CSED_PlacementHologramEdit: {hologram.name} はまだプレハブの中に無いため、反映しませんでした");
            failed++;
            return;
        }

        foreach (ObjectOverride objectOverride in PrefabUtility.GetObjectOverrides(root, false))
        {
            Object target = objectOverride.instanceObject;
            if (target != hologram && target != hologram.transform && target != hologram.gameObject) continue;

            try
            {
                objectOverride.Apply(prefabPath, InteractionMode.UserAction);
                applied++;
            }
            catch (System.Exception exception)
            {
                Debug.LogWarning($"CSED_PlacementHologramEdit: {hologram.name} を反映できませんでした({exception.Message})");
                failed++;
            }
        }
    }

    private static CS_HologramSymbol[] GetAll()
    {
        return StageUtility.GetCurrentStageHandle().FindComponentsOfType<CS_HologramSymbol>();
    }

    private static void DrawFrames(CS_HologramSymbol selected)
    {
        UnityEngine.Rendering.CompareFunction previousZTest = Handles.zTest;
        Handles.zTest = UnityEngine.Rendering.CompareFunction.Always;
        foreach (CS_HologramSymbol hologram in GetAll())
        {
            Transform board = hologram.transform;
            Vector3 a = board.TransformPoint(new Vector3(-_halfSize, -_halfSize, 0.0f));
            Vector3 b = board.TransformPoint(new Vector3(-_halfSize, _halfSize, 0.0f));
            Vector3 c = board.TransformPoint(new Vector3(_halfSize, _halfSize, 0.0f));
            Vector3 d = board.TransformPoint(new Vector3(_halfSize, -_halfSize, 0.0f));
            Handles.color = hologram == selected ? _selectedColor : _color;
            Handles.DrawAAPolyLine(hologram == selected ? 4.0f : 2.0f, a, b, c, d, a);
        }
        Handles.zTest = previousZTest;
    }

    private static void DrawHandles(Transform board)
    {
        Quaternion handleRotation = Tools.pivotRotation == PivotRotation.Local ? board.rotation : Quaternion.identity;

        EditorGUI.BeginChangeCheck();
        Vector3 position = Handles.PositionHandle(board.position, handleRotation);
        if (EditorGUI.EndChangeCheck())
        {
            Record(board, "ホログラム広告を動かす");
            board.position = position;
            PrefabUtility.RecordPrefabInstancePropertyModifications(board);
        }

        Handles.color = _color;
        EditorGUI.BeginChangeCheck();
        Quaternion rotation = Handles.Disc(board.rotation, board.position, Vector3.up, HandleUtility.GetHandleSize(board.position) * 1.3f, false, 0.0f);
        if (EditorGUI.EndChangeCheck())
        {
            Record(board, "ホログラム広告の向きを変える");
            board.rotation = rotation;
            PrefabUtility.RecordPrefabInstancePropertyModifications(board);
        }

        Vector3 corner = board.TransformPoint(new Vector3(_halfSize, _halfSize, 0.0f));
        Handles.color = _selectedColor;
        EditorGUI.BeginChangeCheck();
        float scale = Handles.ScaleValueHandle(board.localScale.x, corner, board.rotation, HandleUtility.GetHandleSize(corner) * 2.0f, Handles.CubeHandleCap, 0.0f);
        if (EditorGUI.EndChangeCheck()) SetScale(board, scale);
    }

    private static void Record(Transform board, string label)
    {
        Undo.RecordObject(board, label);
        CSED_PlacementState.RememberEdited(board);
    }
}
