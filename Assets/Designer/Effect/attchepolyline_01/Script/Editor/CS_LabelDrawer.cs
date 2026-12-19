using UnityEditor;
using UnityEngine;

/*
 * CS_LabelAttribute を付けた項目を、日本語の名前で Inspector に出す
 *
 * 制作者：吉本竜
 */

// ========================================
/*
 * メモ
 * ・最小・最大を入れた CS_Label は、float / int ならスライダーで出す
 * ・Tooltip はそのまま引き継ぐ
 */
// ========================================

[CustomPropertyDrawer(typeof(CS_LabelAttribute))]
public class CS_LabelDrawer : PropertyDrawer
{
    public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
    {
        return EditorGUI.GetPropertyHeight(property, label, true);
    }

    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        CS_LabelAttribute attr = (CS_LabelAttribute)attribute;
        GUIContent content = new GUIContent(attr.label, label.tooltip);

        EditorGUI.BeginProperty(position, content, property);
        if (attr.hasRange && property.propertyType == SerializedPropertyType.Float)
            EditorGUI.Slider(position, property, attr.min, attr.max, content);
        else if (attr.hasRange && property.propertyType == SerializedPropertyType.Integer)
            EditorGUI.IntSlider(position, property, (int)attr.min, (int)attr.max, content);
        else
            EditorGUI.PropertyField(position, property, content, true);
        EditorGUI.EndProperty();
    }
}
