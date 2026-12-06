using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace TerrainAuthoring.Editor
{
    public sealed partial class TerrainWindow
    {
        [SerializeField] TerrainScatterProfile scatterProfile;
        [SerializeField] TerrainScatterRegion scatterRegion;
        HelpBox scatterFeedback, scatterStatus;
        Button scatterRegenerate;
        VisualElement scatterRegenerateRow;
        Label scatterUpdateStatus;
        Toggle scatterAuto;
        TerrainScatterProfile displayedScatterProfile;
        TerrainScatterOwner displayedScatterOwner;
        (TerrainScatterRegion region,string name)[] displayedScatterRegions;
        internal static void OpenScatter(MeshTerrain terrain,TerrainScatterRegion region)
        {var window=GetWindow<TerrainWindow>("Terrain Authoring");window.page=5;window.scatterRegion=region;window.SetTerrain(terrain);}
        Label scatterCounts;
        void OnScatterToolChanged(){UpdateScatterState();Refresh();}
        void OnScatterChanged()
        {
            var active=TerrainScatterTool.ActiveRegion;bool selectionChanged=false;
            if(active&&active.Owner&&active.Owner.Terrain==terrain&&scatterRegion!=active){scatterRegion=active;selectionChanged=true;}
            var profile=scatterRegion?scatterRegion.Profile:scatterProfile;
            // Status and numeric edits must not replace the field the user is typing into.
            if(page==5&&(selectionChanged||profile!=displayedScatterProfile))BuildSettings();
            Refresh();
        }
        bool ScatterRegionListChanged()
        {
            var owner=terrain?terrain.GetComponent<TerrainScatterOwner>():null;
            if(owner!=displayedScatterOwner||displayedScatterRegions==null)return true;
            int index=0;
            if(owner)foreach(var region in owner.Regions)
            {
                if(!region)continue;
                if(index>=displayedScatterRegions.Length||displayedScatterRegions[index].region!=region||displayedScatterRegions[index].name!=region.name)return true;
                index++;
            }
            return index!=displayedScatterRegions.Length;
        }
        void BuildScatterTools()
        {
            Title(tools,"Scatter props","Paint persistent regions, draw spline corridors or fill closed loops. Every gesture supports Undo.");
            var grid=Element(tools,"tool-grid");
            void Tool(string label,TerrainScatterTool.Action action,string tip)
            {var b=Button(grid,label,()=>{if(action==TerrainScatterTool.Action.Corridor||action==TerrainScatterTool.Action.Loop)scatterRegion=null;TerrainScatterTool.Begin(terrain,scatterRegion,scatterProfile,action);BuildSettings();Refresh();});b.tooltip=tip;}
            Tool("Paint",TerrainScatterTool.Action.Paint,"Paint density into the selected brush region; creates a brush region when needed.");
            var newBrush=Button(grid,"New Brush",()=>{scatterRegion=null;TerrainScatterTool.Begin(terrain,null,scatterProfile,TerrainScatterTool.Action.Paint);BuildSettings();});newBrush.tooltip="Start an independent brush mask using the chosen profile.";
            Tool("Erase",TerrainScatterTool.Action.Erase,"Erase the selected brush region's density mask.");
            Tool("Exclude",TerrainScatterTool.Action.Exclude,"Paint an owner-wide exclusion. Hold Shift to restore placement.");
            Tool("Draw Corridor",TerrainScatterTool.Action.Corridor,"Click a centerline. Enter completes a full-width corridor with round ends.");
            Tool("Draw Loop",TerrainScatterTool.Action.Loop,"Click the boundary. Enter closes and fills the loop.");
        }
        void ActivateScatter(){if(TerrainScatterTool.IsActive)TerrainScatterTool.Focus();else TerrainScatterTool.Begin(terrain,scatterRegion,scatterProfile,TerrainScatterTool.Action.Paint);}
        void RegenerateScatter()
        {
            if(!CanAuthor())return;
            var owner=terrain.GetComponent<TerrainScatterOwner>();
            if(!owner)owner=TerrainScatterAuthoring.GetOrCreateOwner(terrain);
            TerrainScatterAuthoring.Regenerate(owner);BuildSettings();Refresh();
        }
        void BuildScatterSettings()
        {
            if(!terrain)return;
            var owner=terrain.GetComponent<TerrainScatterOwner>();
            if(scatterRegion&&scatterRegion.Owner!=owner)scatterRegion=null;
            var selection=Selection.activeGameObject?Selection.activeGameObject.GetComponent<TerrainScatterRegion>():null;
            if(selection&&selection.Owner==owner)scatterRegion=selection;
            if(scatterRegion)scatterProfile=scatterRegion.Profile;
            displayedScatterProfile=scatterRegion?scatterRegion.Profile:scatterProfile;
            displayedScatterOwner=owner;
            displayedScatterRegions=owner?owner.Regions.Where(r=>r).Select(r=>(r,r.name)).ToArray():System.Array.Empty<(TerrainScatterRegion,string)>();
            var card=Element(settings,"card");
            scatterFeedback=new HelpBox("",HelpBoxMessageType.Info);card.Add(scatterFeedback);
            var field=new ObjectField("Profile"){objectType=typeof(TerrainScatterProfile),allowSceneObjects=false,value=scatterRegion?scatterRegion.Profile:scatterProfile,tooltip="Shared prefab rules. Duplicate the profile before making independent changes."};card.Add(field);
            field.RegisterValueChangedCallback(e=>
            {
                scatterProfile=e.newValue as TerrainScatterProfile;TerrainScatterTool.UpdateProfile(terrain,scatterProfile);
                if(scatterRegion){Undo.RecordObject(scatterRegion,"Change scatter profile");scatterRegion.Profile=scatterProfile;EditorUtility.SetDirty(scatterRegion);TerrainScatterAuthoring.NotifyChanged(scatterRegion.Owner);}
            });
            var profileActions=Element(card,"preset-row");
            Button(profileActions,"Create Profile…",()=>CreateScatterProfile(false));
            var duplicate=Button(profileActions,"Duplicate Profile…",()=>CreateScatterProfile(true));duplicate.SetEnabled(field.value);
            if(field.value)Button(profileActions,"Edit Profile",()=>{Selection.activeObject=field.value;});
            var brush=Element(settings,"card");Title(brush,"Scene brush","Distances use terrain-local units. Shift erases exclusions; [ / ] resize the brush.");
            var radiusField=new Slider("Radius",.5f,50){value=TerrainScatterTool.Radius,showInputField=true,tooltip="Terrain-local radius. Persistent masks use a 0.5-unit sample grid; minimum radius is 0.5."};radiusField.RegisterValueChangedCallback(e=>{TerrainScatterTool.Radius=e.newValue;SceneView.RepaintAll();});brush.Add(radiusField);
            var strength=new Slider("Strength",.01f,1){value=TerrainScatterTool.Strength,showInputField=true};strength.RegisterValueChangedCallback(e=>TerrainScatterTool.Strength=e.newValue);brush.Add(strength);
            var falloff=new Slider("Edge falloff",0,1){value=TerrainScatterTool.Falloff,showInputField=true};falloff.RegisterValueChangedCallback(e=>TerrainScatterTool.Falloff=e.newValue);brush.Add(falloff);
            if(owner)
            {
                var list=Element(settings,"card");Title(list,"Regions","Overlapping regions share clearance and owner-wide exclusions.");
                foreach(var region in owner.Regions.Where(r=>r))
                {
                    var item=Element(list,"water-item");var row=Element(item,"preset-row");
                    var choose=Button(row,(region==scatterRegion?"● ":"")+region.name,()=>{scatterRegion=region;scatterProfile=region.Profile;Selection.activeGameObject=region.gameObject;BuildSettings();});choose.EnableInClassList("chosen",region==scatterRegion);
                    if(region.Mode!=TerrainScatterMode.Brush)Button(row,"Edit Points",()=>TerrainScatterTool.Edit(region));
                    Button(row,"Frame",()=>{Selection.activeGameObject=region.gameObject;SceneView.lastActiveSceneView?.FrameSelected();});
                    if(region==scatterRegion)item.Add(TerrainScatterRegionInspector.CreateSettings(region));
                }
                var ownerOptions=new Foldout{text="Owner settings",value=false};settings.Add(ownerOptions);ownerOptions.Add(TerrainScatterOwnerInspector.CreateSettings(owner));
            }
            settings.Add(new HelpBox("Managed root transforms are restored by regeneration. Detach a prop before refining it by hand. Erase edits region density; Exclude keeps an area empty across every region.",HelpBoxMessageType.None));
            var results=Element(settings,"card");results.name="scatter-population";
            Title(results,"Managed population","Candidate density is an attempt rate. Filters, obstacles and clearance reduce the achieved count.");
            scatterStatus=new HelpBox("",HelpBoxMessageType.Info);results.Add(scatterStatus);scatterCounts=new Label();scatterCounts.AddToClassList("description");results.Add(scatterCounts);
            var actions=Element(results,"preset-row");
            var detach=Button(actions,"Detach Selected",()=>{foreach(var item in Selection.gameObjects.Select(g=>g.GetComponentInParent<TerrainScatterInstance>()).Where(i=>i&&i.Owner==owner).Distinct().ToArray())TerrainScatterAuthoring.Detach(item);BuildSettings();});
            detach.tooltip="Preserve selected props and their prefab connections, remove generation ownership and add an obstacle for future placement.";
            detach.SetEnabled(owner&&Selection.gameObjects.Any(g=>{var i=g.GetComponentInParent<TerrainScatterInstance>();return i&&i.Owner==owner;}));
            UpdateScatterState();
        }
        void CreateScatterProfile(bool duplicate)
        {
            var source=scatterRegion?scatterRegion.Profile:scatterProfile;if(duplicate&&!source)return;
            string path=EditorUtility.SaveFilePanelInProject(duplicate?"Duplicate scatter profile":"Create scatter profile",source?source.name+" Copy":"Scatter Profile","asset","Choose a reusable scatter profile asset.");if(string.IsNullOrEmpty(path))return;
            var profile=source&&duplicate?Instantiate(source):CreateInstance<TerrainScatterProfile>();profile.name=System.IO.Path.GetFileNameWithoutExtension(path);AssetDatabase.CreateAsset(profile,AssetDatabase.GenerateUniqueAssetPath(path));AssetDatabase.SaveAssets();scatterProfile=profile;
            if(scatterRegion){Undo.RecordObject(scatterRegion,"Assign scatter profile");scatterRegion.Profile=profile;EditorUtility.SetDirty(scatterRegion);TerrainScatterAuthoring.NotifyChanged(scatterRegion.Owner);}TerrainScatterTool.UpdateProfile(terrain,profile);BuildSettings();EditorGUIUtility.PingObject(profile);
        }
        void UpdateScatterState()
        {
            if(scatterFeedback!=null)scatterFeedback.text=TerrainScatterTool.IsActive?TerrainScatterTool.Feedback:"Choose a profile, then Paint, Draw Corridor or Draw Loop. Enter finishes a curve; Esc cancels.";
            var owner=terrain?terrain.GetComponent<TerrainScatterOwner>():null;
            if(scatterAuto!=null)scatterAuto.SetValueWithoutNotify(TerrainScatterAutoRegenerate.Enabled);
            if(scatterUpdateStatus!=null)
            {
                bool pending=TerrainScatterAutoRegenerate.IsPending(owner);
                scatterUpdateStatus.text=!owner?"● No regions":pending?"● Pending…":owner.Status==TerrainScatterStatus.Current?"● Up to date":owner.Status==TerrainScatterStatus.Error?"● Fix settings":"● Needs update";
                scatterUpdateStatus.tooltip=pending?"Waiting for settings edits to finish, then updating automatically.":owner?owner.StatusMessage:"Paint or draw a region to create a population.";
                scatterUpdateStatus.EnableInClassList("is-current",!pending&&owner&&owner.Status==TerrainScatterStatus.Current);
                scatterUpdateStatus.EnableInClassList("is-stale",!pending&&owner&&owner.Status==TerrainScatterStatus.Stale);
                scatterUpdateStatus.EnableInClassList("is-error",!pending&&owner&&owner.Status==TerrainScatterStatus.Error);
            }
            if(scatterStatus!=null){scatterStatus.text=owner?$"{owner.Status} · {owner.StatusMessage}":"No scatter owner yet. Painting or drawing creates one automatically.";scatterStatus.messageType=owner&&owner.Status==TerrainScatterStatus.Error?HelpBoxMessageType.Error:owner&&owner.Status==TerrainScatterStatus.Stale?HelpBoxMessageType.Warning:HelpBoxMessageType.Info;}
            if(scatterCounts!=null)scatterCounts.text=owner?$"{owner.PlacementCount:N0} placed / {owner.CandidateCount:N0} candidates\nRejected: surface {owner.SurfaceRejected:N0} · filters {owner.FilterRejected:N0} · obstacles {owner.ObstacleRejected:N0} · spacing {owner.SpacingRejected:N0}":"0 managed props";
        }
    }
}
