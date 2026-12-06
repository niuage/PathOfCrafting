using System.Linq;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;
using UnityEngine.UIElements;

namespace TerrainAuthoring.Editor
{
    public sealed partial class TerrainWindow
    {
        HelpBox waterFeedback;
        [SerializeField] WaterProfile drawWaterProfile;
        static void ExitAuthoringTools(){if(TerrainScatterTool.IsActive)TerrainScatterTool.Exit();else if(TerrainPathTool.IsActive)TerrainPathTool.Exit();else if(WaterPolygonTool.IsActive)WaterPolygonTool.Exit();else TerrainSceneTool.ExitToSelection();}
        void OnWaterChanged(){if(page==3)BuildSettings();Refresh();}
        void BuildWaterTools()
        {
            Title(tools,"Draw water","Draw an outline, then edit its points. Move the water object vertically to set its height. Terrain is unchanged.");
            var draw=Button(tools,"Draw Water Polygon",()=>{WaterPolygonTool.BeginDraw(terrain,drawWaterProfile);Refresh();});draw.AddToClassList("primary");draw.name="draw-water-polygon";
        }
        void ActivateWater(){WaterPolygonTool.BeginDraw(terrain,drawWaterProfile);Refresh();}
        void BuildWaterSettings()
        {
            // Project changes can rebuild the panel after its scene target was destroyed.
            if(!terrain)return;
            var card=Element(settings,"card");
            var profile=new UnityEditor.UIElements.ObjectField("Water Profile"){objectType=typeof(WaterProfile),allowSceneObjects=false,value=drawWaterProfile};
            profile.RegisterValueChangedCallback(e=>drawWaterProfile=e.newValue as WaterProfile);card.Add(profile);
            Button(card,"Create Water Profile…",()=>{var created=WaterPolygonAuthoring.CreateProfile();if(created){drawWaterProfile=created;profile.SetValueWithoutNotify(created);}});
            waterFeedback=new HelpBox(WaterPolygonTool.IsActive?WaterPolygonTool.Feedback:"Click outline points in Scene View. Close on the first point or press Enter. Esc cancels.",HelpBoxMessageType.Info);card.Add(waterFeedback);
            var surfaces=WaterSurface.ActiveSurfaces.Where(s=>s&&(s.ownerTerrain==terrain||s.transform.IsChildOf(terrain.transform))).OrderBy(s=>s.name,System.Collections.Generic.Comparer<string>.Create(EditorUtility.NaturalCompare)).ThenBy(s=>s.GetEntityId()).ToArray();
            if(surfaces.Length>0)
            {
                var list=Element(settings,"card");Title(list,"Water in this terrain","Rename a pond below; press Enter or click away to apply. Frame locates it in Scene View.");
                foreach(var surface in surfaces)
                {
                    var item=Element(list,"water-item");
                    var name=new TextField{value=surface.name,isDelayed=true,name="pond-name",tooltip="Scene object name, shared with the Hierarchy and Inspector. Press Enter or click away to apply."};item.Add(name);
                    var error=new HelpBox("",HelpBoxMessageType.Warning);error.style.display=DisplayStyle.None;
                    name.RegisterValueChangedCallback(e=>
                    {
                        bool renamed=WaterPolygonAuthoring.Rename(surface,e.newValue,out var message);
                        name.SetValueWithoutNotify(surface?surface.name:"");error.text=message;error.style.display=renamed?DisplayStyle.None:DisplayStyle.Flex;
                    });
                    var position=surface.transform.position;
                    var location=new Label($"X {position.x:0.##} · Z {position.z:0.##} · Height {position.y:0.##}");location.AddToClassList("water-location");location.tooltip=$"World position: {position.ToString("F3")}\nProfile: {(surface.profile?surface.profile.name:"Shader defaults")}";item.Add(location);
                    var row=Element(item,"preset-row");
                    Button(row,"Select",()=>{if(surface)Selection.activeGameObject=surface.gameObject;}).tooltip="Select this pond to change its height or appearance in the Inspector.";
                    Button(row,"Frame",()=>
                    {
                        if(!surface)return;Selection.activeGameObject=surface.gameObject;
                        var view=SceneView.lastActiveSceneView;if(!view)view=GetWindow<SceneView>();view.Show();view.Focus();view.FrameSelected();
                    }).tooltip="Select this pond and center Scene View on its outline.";
                    var polygon=surface.GetComponent<WaterPolygon>();if(polygon)Button(row,"Edit Points",()=>{if(polygon)WaterPolygonTool.Edit(polygon);});
                    item.Add(error);
                }
            }
            var setup=WaterRendererSetup.ReadStatus();var rendering=new Foldout{text=setup.Ready?"Rendering · Ready":"Rendering · Setup needed",value=!setup.Ready};settings.Add(rendering);
            rendering.Add(new HelpBox(setup.Message,setup.Ready?HelpBoxMessageType.Info:HelpBoxMessageType.Warning));
            if(!setup.Ready){var enable=Button(rendering,"Enable Water Rendering",()=>{WaterRendererSetup.Configure(WaterRendererSetup.ActivePipeline,out _);BuildSettings();});enable.SetEnabled(setup.CanConfigure);enable.tooltip=setup.SetupReason;}
        }
        void UpdateWaterState(){if(waterFeedback!=null)waterFeedback.text=WaterPolygonTool.IsActive?WaterPolygonTool.Feedback:"Click Draw Water Polygon to start. Terrain is unchanged.";}
    }
}
