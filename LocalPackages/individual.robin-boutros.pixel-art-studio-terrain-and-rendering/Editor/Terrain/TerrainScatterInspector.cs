using UnityEditor;
using UnityEditor.UIElements;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.UIElements;

namespace TerrainAuthoring.Editor
{
    [CustomEditor(typeof(TerrainScatterProfile))]
    public sealed class TerrainScatterProfileInspector : UnityEditor.Editor
    {
        ReorderableList entries;
        void OnEnable()
        {
            var property=serializedObject.FindProperty("Entries");
            entries=new ReorderableList(serializedObject,property,true,true,true,true);
            entries.drawHeaderCallback=rect=>EditorGUI.LabelField(rect,"Prefab entries");
            entries.elementHeightCallback=index=>EditorGUI.GetPropertyHeight(property.GetArrayElementAtIndex(index),true)+6;
            entries.drawElementCallback=(rect,index,active,focused)=>
            {
                var entry=property.GetArrayElementAtIndex(index);rect.y+=3;rect.height=EditorGUI.GetPropertyHeight(entry,true);
                EditorGUI.PropertyField(rect,entry,new GUIContent("Prefab "+(index+1)),true);
            };
            entries.onAddCallback=list=>
            {
                int index=property.arraySize;property.arraySize++;
                var entry=property.GetArrayElementAtIndex(index);
                // Native array insertion zeroes a first element or clones the previous one.
                // Explicit construction applies every intended default and a fresh entry ID.
                entry.boxedValue=new TerrainScatterEntry();entry.isExpanded=true;list.index=index;
            };
        }
        public override void OnInspectorGUI()
        {
            if(entries==null)OnEnable();
            serializedObject.Update();
            EditorGUILayout.HelpBox("Candidate density controls attempted placement. Relative frequency chooses a prefab; filters and clearance determine the achieved population. Shared profile changes mark dependent terrains stale.",MessageType.Info);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("Density"),new GUIContent("Candidate density","Attempts per projected square terrain-local unit. This is not a target object count."));
            entries.DoLayoutList();
            if(serializedObject.ApplyModifiedProperties())TerrainScatterAutoRegenerate.ProfileChanged((TerrainScatterProfile)target);
        }
    }
    [CustomPropertyDrawer(typeof(TerrainScatterEntry))]
    public sealed class TerrainScatterEntryDrawer : PropertyDrawer
    {
        const float Gap=2;
        static readonly string[] Fields={"Prefab","Enabled","Weight","Radius","Scale","Yaw","Tilt","Alignment","GroundOffset","Slope","LimitHeight","Height","MaterialSlots","OverrideVerticalBounds","VerticalBounds"};
        static readonly string[] Labels={"Prefab asset","Enabled","Relative frequency","Clearance radius","Uniform scale","Yaw range","Tilt range","Surface alignment","Ground offset","Slope range","Limit height","Height range","Ground slots","Override height bounds","Vertical bounds"};
        public override float GetPropertyHeight(SerializedProperty property,GUIContent label)
        {float height=EditorGUIUtility.singleLineHeight;if(property.isExpanded)for(int i=0;i<Fields.Length;i++)if(Visible(property,Fields[i]))height+=EditorGUI.GetPropertyHeight(property.FindPropertyRelative(Fields[i]),true)+Gap;return height+4;}
        static bool Visible(SerializedProperty p,string name)
        {if(name=="Height")return p.FindPropertyRelative("LimitHeight").boolValue;if(name=="VerticalBounds")return p.FindPropertyRelative("OverrideVerticalBounds").boolValue;return true;}
        public override void OnGUI(Rect position,SerializedProperty property,GUIContent label)
        {
            EditorGUI.BeginProperty(position,label,property);var prefab=property.FindPropertyRelative("Prefab").objectReferenceValue;
            position.height=EditorGUIUtility.singleLineHeight;property.isExpanded=EditorGUI.Foldout(position,property.isExpanded,prefab?prefab.name:label.text,true);
            if(property.isExpanded)
            {
                EditorGUI.indentLevel++;
                for(int i=0;i<Fields.Length;i++)
                {
                    string name=Fields[i];if(!Visible(property,name))continue;var child=property.FindPropertyRelative(name);position.y+=position.height+Gap;position.height=EditorGUI.GetPropertyHeight(child,true);
                    if(name=="Prefab")child.objectReferenceValue=EditorGUI.ObjectField(position,new GUIContent(Labels[i],"Choose a prefab asset from the Project window."),child.objectReferenceValue,typeof(GameObject),false);
                    else if(name=="MaterialSlots")child.intValue=EditorGUI.MaskField(position,new GUIContent(Labels[i],"Allowed authored ground-material slots, excluding Void. This follows terrain classification rather than final shader color."),child.intValue,new[]{"1","2","3","4","5","6","7","8","9","10","11","12","13","14","15"});
                    else EditorGUI.PropertyField(position,child,new GUIContent(Labels[i],name=="Weight"?"Relative candidate prefab frequency. Rejected candidates are not retried with another species.":name=="Radius"?"Circular inter-instance clearance in terrain-local units, multiplied by sampled uniform scale.":name=="Scale"?"Positive uniform multiplier composed with the prefab's authored transform.":name=="VerticalBounds"?"Minimum and maximum local height relative to the prefab root, before sampled scaling.":""),true);
                }
                EditorGUI.indentLevel--;
            }
            EditorGUI.EndProperty();
        }
    }
    [CustomEditor(typeof(TerrainScatterRegion))]
    public sealed class TerrainScatterRegionInspector : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
        {
            var region=(TerrainScatterRegion)target;var root=new VisualElement();if(!region)return root;
            root.Add(new HelpBox("Persistent scatter source. Regenerate applies your source edits. Managed prop root transforms are overwritten; use Detach before hand editing.",HelpBoxMessageType.Info));root.Add(CreateSettings(region));
            if(region.Mode!=TerrainScatterMode.Brush)root.Add(new Button(()=>TerrainScatterTool.Edit(region)){text="Edit Points in Scene"});
            else root.Add(new Button(()=>TerrainScatterTool.Begin(region.Owner.Terrain,region,region.Profile,TerrainScatterTool.Action.Paint)){text="Paint in Scene"});
            root.Add(new Button(()=>{if(region.Owner)TerrainScatterAuthoring.Regenerate(region.Owner);}){text="Regenerate Terrain"});
            root.Add(new Button(()=>{if(region.Owner)TerrainWindow.OpenScatter(region.Owner.Terrain,region);}){text="Open Terrain Scatter"});
            root.schedule.Execute(()=>root.SetEnabled(!EditorApplication.isPlayingOrWillChangePlaymode&&region&&region.Owner)).Every(200);return root;
        }
        internal static VisualElement CreateSettings(TerrainScatterRegion region)
        {
            var root=new VisualElement();if(!region)return root;var serialized=new SerializedObject(region);
            void Field(string name,string label,string tip=""){var f=new PropertyField(serialized.FindProperty(name),label){tooltip=tip};root.Add(f);}
            Field("Profile","Profile");Field("Seed","Layout seed","Stable layout seed; changing it redistributes candidate locations.");Field("DensityMultiplier","Density multiplier","Multiplies profile candidate density. Filters and clearance reduce achieved placement.");
            if(region.Mode!=TerrainScatterMode.Brush){if(region.Mode==TerrainScatterMode.Corridor)Field("Width","Full width","Full width across the corridor, in terrain-local units. Includes round end caps.");Field("EdgeFalloff","Edge falloff","Fade influence inward from the boundary, in terrain-local units.");}
            var mode=new Label("Source: "+ObjectNames.NicifyVariableName(region.Mode.ToString()));mode.style.marginTop=4;root.Add(mode);
            var previous=(region.Profile,region.Seed,region.DensityMultiplier,region.Width,region.EdgeFalloff);
            root.Bind(serialized);root.RegisterCallback<SerializedPropertyChangeEvent>(_=>
            {
                if(!region||!region.Owner)return;
                // Binding a PropertyField also publishes its initial value. It is not an edit:
                // notifying here would rebuild the Scatter page and bind another fresh field forever.
                var current=(region.Profile,region.Seed,region.DensityMultiplier,region.Width,region.EdgeFalloff);
                if(current.Equals(previous))return;
                previous=current;
                EditorUtility.SetDirty(region);PrefabUtility.RecordPrefabInstancePropertyModifications(region);TerrainScatterAuthoring.NotifyChanged(region.Owner);SceneView.RepaintAll();
            });return root;
        }
    }
    [CustomEditor(typeof(TerrainScatterOwner))]
    public sealed class TerrainScatterOwnerInspector : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
        {
            var owner=(TerrainScatterOwner)target;var root=new VisualElement();if(!owner)return root;
            var status=new HelpBox("",HelpBoxMessageType.Info);root.Add(status);root.Add(CreateSettings(owner));
            root.Add(new Button(()=>TerrainScatterAuthoring.Regenerate(owner)){text="Regenerate"});root.Add(new Button(()=>TerrainWindow.OpenScatter(owner.Terrain,null)){text="Open Terrain Scatter"});
            root.schedule.Execute(()=>{if(!owner)return;status.text=$"{owner.Status} · {owner.PlacementCount:N0} placed / {owner.CandidateCount:N0} candidates\n{owner.StatusMessage}";status.messageType=owner.Status==TerrainScatterStatus.Error?HelpBoxMessageType.Error:owner.Status==TerrainScatterStatus.Stale?HelpBoxMessageType.Warning:HelpBoxMessageType.Info;root.SetEnabled(!EditorApplication.isPlayingOrWillChangePlaymode);}).Every(200);return root;
        }
        internal static VisualElement CreateSettings(TerrainScatterOwner owner)
        {
            var root=new VisualElement();var serialized=new SerializedObject(owner);
            foreach(string name in new[]{"ObstacleLayers","CandidateBudget","InstanceBudget","ComparisonBudget"})root.Add(new PropertyField(serialized.FindProperty(name)));
            root.Add(new HelpBox("Budgets are safety limits. Exceeding a limit preserves the previous complete result. Reduce density or region area before raising limits.",HelpBoxMessageType.None));
            var previous=(owner.ObstacleLayers.value,owner.CandidateBudget,owner.InstanceBudget,owner.ComparisonBudget);
            root.Bind(serialized);root.RegisterCallback<SerializedPropertyChangeEvent>(_=>
            {
                if(!owner)return;
                var current=(owner.ObstacleLayers.value,owner.CandidateBudget,owner.InstanceBudget,owner.ComparisonBudget);
                if(current.Equals(previous))return;
                previous=current;TerrainScatterAuthoring.NotifyChanged(owner);
            });return root;
        }
    }
    [CustomEditor(typeof(TerrainScatterInstance))]
    [CanEditMultipleObjects]
    public sealed class TerrainScatterInstanceInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            EditorGUILayout.HelpBox("Managed prop: regeneration controls the root transform and prefab choice. Detach to preserve this instance for hand editing; an obstacle keeps future placement clear.",MessageType.Info);
            using(new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))if(GUILayout.Button("Detach Selected Props"))foreach(var value in targets)if(value is TerrainScatterInstance instance&&instance)TerrainScatterAuthoring.Detach(instance);
        }
        [DrawGizmo(GizmoType.Selected)]
        static void DrawClearance(TerrainScatterInstance instance,GizmoType flags)
        {if(!instance.Owner)return;var old=Gizmos.matrix;Gizmos.matrix=instance.Owner.transform.localToWorldMatrix;Gizmos.color=new Color(1,.7f,.2f,.8f);Gizmos.DrawWireCube(instance.ClearanceBounds.center,instance.ClearanceBounds.size);Gizmos.matrix=old;}
    }
    [CustomEditor(typeof(ScatterObstacle))]
    public sealed class ScatterObstacleInspector : UnityEditor.Editor
    {
        readonly UnityEditor.IMGUI.Controls.BoxBoundsHandle box=new UnityEditor.IMGUI.Controls.BoxBoundsHandle();
        public override void OnInspectorGUI()
        {EditorGUILayout.HelpBox("Explicit clearance volume. The outermost active marker replaces collider checks in its subtree. The GameObject layer controls owner filtering.",MessageType.Info);DrawDefaultInspector();}
        void OnSceneGUI()
        {
            var obstacle=(ScatterObstacle)target;using(new Handles.DrawingScope(new Color(1,.55f,.2f),obstacle.transform.localToWorldMatrix))
            {box.center=obstacle.LocalBounds.center;box.size=obstacle.LocalBounds.size;EditorGUI.BeginChangeCheck();box.DrawHandle();if(EditorGUI.EndChangeCheck()){Undo.RecordObject(obstacle,"Resize scatter obstacle");obstacle.LocalBounds=new Bounds(box.center,box.size);EditorUtility.SetDirty(obstacle);PrefabUtility.RecordPrefabInstancePropertyModifications(obstacle);}}
        }
    }
}
