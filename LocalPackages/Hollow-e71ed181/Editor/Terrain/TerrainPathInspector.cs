using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace TerrainAuthoring.Editor
{
    [CustomEditor(typeof(TerrainPath))]
    public sealed class TerrainPathInspector : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
        {
            var path=(TerrainPath)target;
            var root=new VisualElement();
            // Inspector rebuilding can outlive a selected runtime object on leaving Play Mode.
            if(!path)return root;
            root.Add(new HelpBox("The spline projects onto this terrain. Moving or disabling the path reveals the original ground and grass.",HelpBoxMessageType.Info));
            root.Add(CreateSettings(path,true));
            var edit=new Button(()=>TerrainPathTool.Edit(path)){text="Edit Path Points"};
            root.Add(edit);
            root.Add(new HelpBox("Drag points over the terrain. The Spline component also supports Unity's tangent tools and closed loops. Width and clearance use world units.",HelpBoxMessageType.None));
            root.SetEnabled(!EditorApplication.isPlayingOrWillChangePlaymode);
            root.schedule.Execute(()=>root.SetEnabled(!EditorApplication.isPlayingOrWillChangePlaymode)).Every(200);
            return root;
        }
        // The Inspector and Terrain Authoring panel bind the same serialized settings.
        internal static VisualElement CreateSettings(TerrainPath path,bool includeTerrain=false)
        {
            var root=new VisualElement(){name="path-settings"};
            if(!path)return root;
            var serialized=new SerializedObject(path);
            void Heading(string text){var label=new Label(text);label.style.unityFontStyleAndWeight=FontStyle.Bold;label.style.marginTop=10;label.style.marginBottom=4;root.Add(label);}
            PropertyField Field(VisualElement parent,string name)
            {
                var field=new PropertyField(serialized.FindProperty(name)){name="path-"+name};parent.Add(field);return field;
            }
            if(includeTerrain)Field(root,"terrain");
            Heading("Shape");Field(root,"width");Field(root,"edgeSoftness");
            Field(root,"edgeNoise");var noiseSize=Field(root,"edgeNoiseSize");
            Heading("Ground");Field(root,"paintSurface");
            var ground=new VisualElement();root.Add(ground);
            var names=new System.Collections.Generic.List<string>();
            for(int i=0;i<15;i++)names.Add($"{i+1} · "+(path.terrain&&path.terrain.palette&&i<path.terrain.palette.slots.Length?path.terrain.palette.slots[i].name:"Surface "+(i+1)));
            var surface=new DropdownField("Surface",names,Mathf.Clamp(path.surface,0,14)){name="path-surface",tooltip="Texture from the terrain's palette."};ground.Add(surface);
            surface.RegisterValueChangedCallback(e=>
            {
                if(!path)return;serialized.Update();serialized.FindProperty("surface").intValue=names.IndexOf(e.newValue);serialized.ApplyModifiedProperties();
            });
            Field(ground,"tint");Field(ground,"priority");
            Heading("Vegetation");Field(root,"clearGrass");var border=Field(root,"grassBorder");
            var validation=new HelpBox("",HelpBoxMessageType.Warning);root.Add(validation);
            void Refresh()
            {
                if(!path)return;
                ground.SetEnabled(path.paintSurface);border.SetEnabled(path.clearGrass);
                noiseSize.SetEnabled(path.edgeNoise>0);
                surface.SetValueWithoutNotify(names[Mathf.Clamp(path.surface,0,14)]);
                path.Invalidate();path.Refresh();validation.text=path.ValidationMessage??"";
                validation.style.display=path.ValidationMessage==null?DisplayStyle.None:DisplayStyle.Flex;
                SceneView.RepaintAll();
            }
            root.Bind(serialized);root.TrackSerializedObjectValue(serialized,_=>Refresh());Refresh();
            // The containing Inspector/window owns Play Mode gating. Independently disabling
            // this child would leave it disabled when the parent becomes editable again.
            return root;
        }
    }
}
