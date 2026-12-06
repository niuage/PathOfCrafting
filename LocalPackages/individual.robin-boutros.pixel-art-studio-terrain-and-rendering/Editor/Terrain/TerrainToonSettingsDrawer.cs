using UnityEditor;
using UnityEngine;
namespace TerrainAuthoring.Editor
{
    [CustomPropertyDrawer(typeof(TerrainToonSettings))]
    public sealed class TerrainToonSettingsDrawer : PropertyDrawer
    {
        static float RowHeight=>EditorGUIUtility.singleLineHeight+EditorGUIUtility.standardVerticalSpacing;
        public override float GetPropertyHeight(SerializedProperty property,GUIContent label)
            =>EditorGUIUtility.singleLineHeight+(property.isExpanded?6*RowHeight:0);
        public override void OnGUI(Rect position,SerializedProperty property,GUIContent label)
        {
            EditorGUI.BeginProperty(position,label,property);
            int indent=EditorGUI.indentLevel;
            try
            {
                position.height=EditorGUIUtility.singleLineHeight;
                property.isExpanded=EditorGUI.Foldout(position,property.isExpanded,label,true);
                if(!property.isExpanded)return;
                EditorGUI.indentLevel++;
                position.y+=RowHeight;EditorGUI.PropertyField(position,property.FindPropertyRelative("bands"));
                position.y+=RowHeight;EditorGUI.PropertyField(position,property.FindPropertyRelative("bandSoftness"));
                position.y+=RowHeight;
                var strength=property.FindPropertyRelative("lightStrengthOffset");
                EditorGUI.BeginProperty(position,GUIContent.none,strength);
                EditorGUI.showMixedValue=strength.hasMultipleDifferentValues;
                EditorGUI.BeginChangeCheck();
                float value=EditorGUI.Slider(position,new GUIContent("Lit strength","Direct-light contribution on fully lit surfaces. 0.3 preserves the original look; 1 uses full direct light. Surface and grass strengths are independent."),.3f+strength.floatValue,0,2);
                if(EditorGUI.EndChangeCheck())strength.floatValue=value-.3f;
                EditorGUI.showMixedValue=false;EditorGUI.EndProperty();
                position.y+=RowHeight;EditorGUI.PropertyField(position,property.FindPropertyRelative("shadowColor"));
                position.y+=RowHeight;EditorGUI.PropertyField(position,property.FindPropertyRelative("shadowIntensity"));
                position.y+=RowHeight;EditorGUI.PropertyField(position,property.FindPropertyRelative("ambientStrength"));
            }
            finally{EditorGUI.indentLevel=indent;EditorGUI.EndProperty();}
        }
    }
}
