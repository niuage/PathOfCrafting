using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace TerrainAuthoring.Editor
{
    public sealed partial class TerrainWindow
    {
        HelpBox pathFeedback;
        [SerializeField] TerrainPath settingsPath;
        void OnPathChanged(){if(page==4)BuildSettings();Refresh();}
        void BuildPathTools()
        {
            Title(tools,"Draw a path","Click a centerline on the ground, then choose its width, texture and grass clearance. Moving a path restores the original terrain.");
            var draw=Button(tools,"Draw Spline Path",()=>{TerrainPathTool.BeginDraw(terrain);Refresh();});draw.AddToClassList("primary");draw.name="draw-spline-path";
        }
        void BuildPathSettings()
        {
            if(!terrain)return;
            var card=Element(settings,"card");
            pathFeedback=new HelpBox(TerrainPathTool.IsActive?TerrainPathTool.Feedback:"Click points on the terrain. Enter finishes an open path; Esc cancels.",HelpBoxMessageType.Info);card.Add(pathFeedback);
            var paths=TerrainPath.ActivePaths.Where(p=>p&&p.terrain==terrain).OrderBy(p=>p.name,System.Collections.Generic.Comparer<string>.Create(EditorUtility.NaturalCompare)).ToArray();
            if(paths.Length==0){card.Add(new HelpBox("Draw your first path, then select it to change width, edge softness, palette surface, tint and grass clearance.",HelpBoxMessageType.None));return;}
            var list=Element(settings,"card");Title(list,"Paths in this terrain","Edit points in Scene View, or open settings here to adjust the path.");
            foreach(var path in paths)
            {
                var item=Element(list,"water-item");item.AddToClassList("path-item");var label=new Label(path.name);label.AddToClassList("section-title");item.Add(label);
                var summary=new Label();item.Add(summary);
                void UpdateSummary(){if(path)summary.text=$"Width {path.width:0.##} · {(path.clearGrass?"Clears grass":"Keeps grass")}";}
                item.TrackSerializedObjectValue(new SerializedObject(path),_=>UpdateSummary());UpdateSummary();
                var row=Element(item,"preset-row");
                Button(row,"Select",()=>{if(path)Selection.activeGameObject=path.gameObject;});
                Button(row,"Frame",()=>{if(!path)return;Selection.activeGameObject=path.gameObject;var scene=SceneView.lastActiveSceneView;if(scene){var line=path.Centerline;var bounds=new UnityEngine.Bounds(path.transform.position,UnityEngine.Vector3.one);foreach(var point in line)bounds.Encapsulate(point);bounds.Expand(path.width+(path.edgeSoftness+path.edgeNoise)*2);scene.Frame(bounds,false);scene.Focus();}});
                Button(row,"Edit Points",()=>{if(path)TerrainPathTool.Edit(path);});
                var edit=Button(row,settingsPath==path?"Hide Settings":"Edit Settings",()=>
                {if(!path)return;settingsPath=settingsPath==path?null:path;BuildSettings();});edit.name="path-settings-"+path.GetEntityId();
                edit.EnableInClassList("chosen",settingsPath==path);
                if(settingsPath==path)
                {
                    var panel=TerrainPathInspector.CreateSettings(path);panel.AddToClassList("path-settings");item.Add(panel);
                }
            }
        }
    }
}
