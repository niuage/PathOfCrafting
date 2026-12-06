using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.SceneManagement;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace TerrainAuthoring.Editor
{
    public sealed partial class TerrainWindow : EditorWindow
    {
        [SerializeField] MeshTerrain terrain;
        [SerializeField] int page;
        [SerializeField] int atlasResolution=32;
        [SerializeField] Material bakedMaterial;
        VisualElement workspace, tools, settings, chunkSettings;
        Label summary, status, selectionLabel, threshold;
        HelpBox notice, hint;
        Button activate, selectObjects, applyShape, applyAll;
        ObjectField terrainField;
        EnumField shape;
        Slider radius;
        FloatField level;
        readonly List<Button> pageButtons=new List<Button>();
        readonly List<Button> toolButtons=new List<Button>();
        readonly List<Func<bool>> toolStates=new List<Func<bool>>();
        MeshTerrain displayedTerrain;
        GameObject observedSelection;
        TerrainBrushMode displayedMode;
        TerrainSceneAction displayedAction;
        bool displayedPlaying;

        [MenuItem("Tools/Terrain Authoring/Open Authoring")]
        public static void OpenMenu()=>GetWindow<TerrainWindow>("Terrain Authoring");
        public static void Open(MeshTerrain t)
        {
            var window=GetWindow<TerrainWindow>("Terrain Authoring");
            window.SetTerrain(t);
        }
        void OnEnable()
        {
            minSize=new Vector2(320,420);
            if(!terrain)terrain=SelectedTerrain();
            if(!terrain)
            {
                var candidates=TerrainPersistence.All().Where(t=>t.gameObject.scene==UnityEngine.SceneManagement.SceneManager.GetActiveScene()).ToArray();
                if(candidates.Length==1)terrain=candidates[0];
            }
            observedSelection=Selection.activeGameObject;
            Selection.selectionChanged+=OnSelectionChanged;
            EditorApplication.update+=WatchSelection;
            TerrainSceneTool.Changed+=Refresh;
            WaterPolygonTool.Changed+=OnWaterChanged;
            TerrainPathTool.Changed+=OnPathChanged;
            TerrainScatterTool.Changed+=OnScatterToolChanged;
            TerrainScatterAuthoring.Changed+=OnScatterChanged;
            EditorApplication.hierarchyChanged+=OnAuthoringHierarchyChanged;
            ObjectChangeEvents.changesPublished+=OnAuthoringObjectsChanged;
            Undo.undoRedoPerformed+=OnUndoRedo;
            EditorApplication.playModeStateChanged+=OnPlayModeChanged;
            EditorApplication.projectChanged+=OnProjectChanged;
        }
        void OnDisable()
        {
            Selection.selectionChanged-=OnSelectionChanged;
            EditorApplication.update-=WatchSelection;
            TerrainSceneTool.Changed-=Refresh;
            WaterPolygonTool.Changed-=OnWaterChanged;
            TerrainPathTool.Changed-=OnPathChanged;
            TerrainScatterTool.Changed-=OnScatterToolChanged;
            TerrainScatterAuthoring.Changed-=OnScatterChanged;
            EditorApplication.hierarchyChanged-=OnAuthoringHierarchyChanged;
            ObjectChangeEvents.changesPublished-=OnAuthoringObjectsChanged;
            Undo.undoRedoPerformed-=OnUndoRedo;
            EditorApplication.playModeStateChanged-=OnPlayModeChanged;
            EditorApplication.projectChanged-=OnProjectChanged;
        }
        void OnProjectChanged(){BuildSettings();Refresh();}
        void OnAuthoringHierarchyChanged()
        {
            if((page!=3&&page!=4&&page!=5)||!terrain||EditorApplication.isPlayingOrWillChangePlaymode)return;
            if(page!=5||ScatterRegionListChanged())BuildSettings();
            Refresh();
        }
        void OnAuthoringObjectsChanged(ref ObjectChangeEventStream changes)
        {
            if(page<3||page>5||!terrain||EditorApplication.isPlayingOrWillChangePlaymode)return;
            // Hierarchy notifications can be deferred while the editor is unfocused.
            // React once per structural batch; ignore scene-dirty and component/transform updates.
            for(int i=0;i<changes.length;i++)
            {
                switch(changes.GetEventType(i))
                {
                    case ObjectChangeKind.CreateGameObjectHierarchy:
                    case ObjectChangeKind.DestroyGameObjectHierarchy:
                    case ObjectChangeKind.ChangeGameObjectStructureHierarchy:
                    case ObjectChangeKind.ChangeGameObjectStructure:
                    case ObjectChangeKind.ChangeGameObjectParent:
                        OnAuthoringHierarchyChanged();return;
                    case ObjectChangeKind.ChangeGameObjectOrComponentProperties:
                        changes.GetChangeGameObjectOrComponentPropertiesEvent(i,out var change);
                        if(EditorUtility.EntityIdToObject(change.entityId) is GameObject changed&&changed.transform.IsChildOf(terrain.transform))
                        {OnAuthoringHierarchyChanged();return;}
                        break;
                }
            }
        }
        void OnPlayModeChanged(PlayModeStateChange change)
        {
            Refresh();
            if(change==PlayModeStateChange.EnteredEditMode)EditorApplication.delayCall+=()=>{if(this)OnSelectionChanged();};
        }
        void OnUndoRedo() { BuildTools();Refresh(); }
        static MeshTerrain SelectedTerrain()=>Selection.activeGameObject?Selection.activeGameObject.GetComponentInParent<MeshTerrain>():null;
        void OnFocus()=>OnSelectionChanged();
        void WatchSelection(){if(observedSelection!=Selection.activeGameObject)OnSelectionChanged();}
        void OnSelectionChanged()
        {
            observedSelection=Selection.activeGameObject;
            var selected=SelectedTerrain();
            // Rebind even when the object is unchanged: the panel may still have
            // its empty-state visuals after a play-mode or assembly context change.
            if(selected)SetTerrain(selected);else Refresh();
        }
        internal MeshTerrain TargetTerrain=>terrain;
        internal void SetTerrain(MeshTerrain value)
        {
            if(terrain!=value&&!(TerrainScatterTool.IsActive&&TerrainScatterTool.ActiveTerrain==value))ExitAuthoringTools();
            terrain=value;TerrainSceneTool.Current=value;
            terrainField?.SetValueWithoutNotify(value);
            BuildTools();Refresh();
        }
        public void CreateGUI()
        {
            var root=rootVisualElement;root.Clear();root.AddToClassList("terrain-authoring");
            root.RegisterCallback<GeometryChangedEvent>(e=>
            {
                root.EnableInClassList("narrow",e.newRect.width<420);
                root.EnableInClassList("wide-tabs",e.newRect.width>=600);
            });
            root.RegisterCallback<KeyDownEvent>(e=>
            {
                if(e.keyCode!=KeyCode.Escape)return;
                ExitAuthoringTools();Refresh();e.StopPropagation();
            });
            root.EnableInClassList("light",!EditorGUIUtility.isProSkin);
            // Resolve relative to this script so the package can be moved or installed under Packages/.
            string path=Path.GetDirectoryName(AssetDatabase.GetAssetPath(MonoScript.FromScriptableObject(this)));
            var stylesheet=AssetDatabase.LoadAssetAtPath<StyleSheet>(path+"/TerrainWindow.uss");
            if(stylesheet)root.styleSheets.Add(stylesheet);
            var header=Element(root,"header");
            header.Add(new Label("Terrain Authoring"){name="window-title"});
            terrainField=new ObjectField("Terrain"){objectType=typeof(MeshTerrain),allowSceneObjects=true,name="terrain-target"};
            terrainField.SetValueWithoutNotify(terrain);terrainField.RegisterValueChangedCallback(e=>SetTerrain(e.newValue as MeshTerrain));header.Add(terrainField);
            var targetActions=Element(header,"preset-row");
            Button(targetActions,"Frame terrain",()=>
            {
                if(!terrain)return;
                var bounds=new Bounds(terrain.transform.position,Vector3.one);
                foreach(var renderer in terrain.GetComponentsInChildren<MeshRenderer>())bounds.Encapsulate(renderer.bounds);
                var scene=SceneView.lastActiveSceneView;if(!scene)scene=GetWindow<SceneView>();scene.Frame(bounds,false);scene.Focus();
            });
            Button(targetActions,"Terrain settings",()=>{if(terrain)Selection.activeObject=terrain;});
            summary=new Label();summary.AddToClassList("muted");header.Add(summary);
            notice=new HelpBox("",HelpBoxMessageType.Info);root.Add(notice);
            var emptyActions=Element(root,"empty-actions");
            var create=Button(emptyActions,"Create terrain",()=>EditorApplication.ExecuteMenuItem("GameObject/Terrain Authoring/Terrain"));
            var prefab=Button(emptyActions,"Open Prefab Mode",()=>{if(terrain)PrefabStageUtility.OpenPrefab(AssetDatabase.GetAssetPath(terrain));});
            workspace=Element(root,"workspace");
            var tabs=Element(workspace,"tabs");pageButtons.Clear();
            string[] pages={"Sculpt","Paint","Chunks","Water","Paths","Scatter","Export"};
            for(int i=0;i<pages.Length;i++)
            {
                int index=i;var button=Button(tabs,pages[i],()=>
                {
                    if(page!=index)ExitAuthoringTools();
                    page=index;BuildTools();Refresh();
                });button.name="page-"+pages[i].ToLowerInvariant();pageButtons.Add(button);
            }
            var scroll=new ScrollView(ScrollViewMode.Vertical){name="authoring-scroll"};workspace.Add(scroll);
            scroll.RegisterCallback<FocusInEvent>(e=>{if(e.target is VisualElement element&&scroll.contentContainer.Contains(element))scroll.ScrollTo(element);});
            tools=Element(scroll,"tools");settings=Element(scroll,"settings");
            var footer=Element(workspace,"footer");
            scatterRegenerateRow=Element(footer,"scatter-regenerate-row");scatterRegenerateRow.name="scatter-regenerate-row";
            scatterRegenerate=Button(scatterRegenerateRow,"Regenerate",RegenerateScatter);scatterRegenerate.name="scatter-regenerate";
            scatterRegenerate.tooltip="Recalculate this terrain's scatter placements using the current regions and profiles.";
            scatterAuto=new Toggle("Auto"){name="scatter-auto",value=TerrainScatterAutoRegenerate.Enabled,tooltip="Automatically update after settings edits settle for 0.5 seconds. Finish typing or dragging first. Turn off to regenerate manually."};
            scatterAuto.RegisterValueChangedCallback(e=>{TerrainScatterAutoRegenerate.Enabled=e.newValue;Refresh();});scatterRegenerateRow.Add(scatterAuto);
            scatterUpdateStatus=new Label{name="scatter-update-status"};scatterRegenerateRow.Add(scatterUpdateStatus);
            status=new Label();status.AddToClassList("muted");footer.Add(status);
            var actions=Element(footer,"action-row");
            activate=Button(actions,"Activate in Scene",Activate);activate.AddToClassList("primary");activate.name="activate-scene";
            selectObjects=Button(actions,"Select objects",()=>{ExitAuthoringTools();Refresh();});selectObjects.name="select-objects";
            selectObjects.tooltip="Exit terrain editing and select GameObjects normally in the Scene view. Shortcut: Esc.";
            root.schedule.Execute(()=>
            {
                if(!terrain){var selected=SelectedTerrain();if(selected)SetTerrain(selected);}
                emptyActions.style.display=!terrain||EditorUtility.IsPersistent(terrain)?DisplayStyle.Flex:DisplayStyle.None;
                create.style.display=!terrain?DisplayStyle.Flex:DisplayStyle.None;
                prefab.style.display=terrain&&EditorUtility.IsPersistent(terrain)?DisplayStyle.Flex:DisplayStyle.None;
                Refresh();
            }).Every(200);
            BuildTools();Refresh();
        }
        static VisualElement Element(VisualElement parent,string className)
        {var element=new VisualElement();element.AddToClassList(className);parent.Add(element);return element;}
        static Button Button(VisualElement parent,string text,Action action)
        {var button=new Button(action){text=text};parent.Add(button);return button;}
        static void Title(VisualElement parent,string title,string description)
        {
            var heading=new Label(title);heading.AddToClassList("section-title");parent.Add(heading);
            var caption=new Label(description);caption.AddToClassList("description");parent.Add(caption);
        }
        void BuildTools()
        {
            if(tools==null)return;
            tools.Clear();toolButtons.Clear();toolStates.Clear();
            page=Mathf.Clamp(page,0,6);
            for(int i=0;i<pageButtons.Count;i++)pageButtons[i].EnableInClassList("selected",i==page);
            if(page==0)
            {
                Title(tools,"Sculpt the surface","Choose a tool, then click or drag on the terrain.");
                var grid=Element(tools,"tool-grid");
                BrushButton(grid,"Raise / Lower",TerrainBrushMode.RaiseLower,"Select terrain, then drag the selection up or down.");
                BrushButton(grid,"Level",TerrainBrushMode.Level,"Flatten toward a target height. Ctrl / Cmd-click samples height.");
                BrushButton(grid,"Smooth",TerrainBrushMode.Smooth,"Soften changes in terrain height.");
                BrushButton(grid,"Bridge",TerrainBrushMode.Bridge,"Drag between two points to blend a connection.");
                var advanced=new Foldout{text="Diagnostics",value=false};tools.Add(advanced);
                BrushButton(advanced,"Inspect surface",TerrainBrushMode.Debug,"Inspect world position, surface normal and source sample values.");
            }
            else if(page==1)
            {
                Title(tools,"Paint the landscape","Paint surfaces, control grass, and add decorative plants.");
                var grid=Element(tools,"tool-grid");
                BrushButton(grid,"Ground",TerrainBrushMode.GroundPaint,"Paint the terrain's upward-facing surfaces.");
                BrushButton(grid,"Walls",TerrainBrushMode.WallPaint,"Paint cliff and wall surfaces independently.");
                BrushButton(grid,"Grass",TerrainBrushMode.Grass,"Paint automatic, disabled, or forced grass rules.");
                BrushButton(grid,"Plants",TerrainBrushMode.Plants,"Paint instanced plants, or erase every plant type without changing grass.");
            }
            else if(page==2)
            {
                Title(tools,"Build your terrain","Hover in the Scene view to preview a chunk. Click to place it.");
                var grid=Element(tools,"tool-grid");
                ChunkButton(grid,"Add chunks",TerrainSceneAction.AddChunk,"Click an empty grid location to add a chunk. Existing chunks are protected.");
                ChunkButton(grid,"Select chunk",TerrainSceneAction.SelectChunk,"Click an existing chunk to edit its shape below.");
                ChunkButton(grid,"Remove chunks",TerrainSceneAction.RemoveChunk,"Click an existing chunk to remove it. Undo restores the chunk and its data.");
            }
            else if(page==3)BuildWaterTools();
            else if(page==4)BuildPathTools();
            else if(page==5)BuildScatterTools();
            else Title(tools,"Bake & export","Create static assets from your editable terrain. Unity prefabs include water. Grass is excluded.");
            BuildSettings();UpdateToolStates();
        }
        void BrushButton(VisualElement parent,string text,TerrainBrushMode mode,string tooltip)
        {
            var button=Button(parent,text,()=>{TerrainSceneTool.Settings.mode=mode;TerrainSceneTool.SetAction(TerrainSceneAction.Brush);BuildSettings();Activate();});
            button.tooltip=tooltip;button.name="tool-"+mode;
            toolButtons.Add(button);toolStates.Add(()=>TerrainSceneTool.Action==TerrainSceneAction.Brush&&TerrainSceneTool.Settings.mode==mode);
        }
        void ChunkButton(VisualElement parent,string text,TerrainSceneAction action,string tooltip)
        {
            var button=Button(parent,text,()=>{TerrainSceneTool.SetAction(action);BuildSettings();Activate();});button.tooltip=tooltip;button.name="tool-"+action;
            toolButtons.Add(button);toolStates.Add(()=>TerrainSceneTool.Action==action);
        }
        void UpdateToolStates()
        {
            bool active=ToolManager.activeToolType==typeof(TerrainSceneTool) && TerrainSceneTool.Current==terrain;
            for(int i=0;i<toolButtons.Count;i++){bool chosen=toolStates[i]();toolButtons[i].EnableInClassList("chosen",chosen);toolButtons[i].EnableInClassList("selected",active&&chosen);}
        }
        void Activate()
        {
            if(!CanAuthor())return;
            if(page==3){ActivateWater();return;}
            if(page==5){ActivateScatter();return;}
            if(page==4){if(TerrainPathTool.IsActive)TerrainPathTool.Focus();else TerrainPathTool.BeginDraw(terrain);return;}
            // Entering a section's primary action also works before a tool has been chosen.
            if(page==2 && TerrainSceneTool.Action==TerrainSceneAction.Brush)TerrainSceneTool.SetAction(TerrainSceneAction.AddChunk);
            if(page==0 && (TerrainSceneTool.Action!=TerrainSceneAction.Brush || TerrainSceneTool.Settings.mode>=TerrainBrushMode.GroundPaint && TerrainSceneTool.Settings.mode!=TerrainBrushMode.Debug))
            {TerrainSceneTool.Settings.mode=TerrainBrushMode.RaiseLower;TerrainSceneTool.SetAction(TerrainSceneAction.Brush);}
            if(page==1 && (TerrainSceneTool.Action!=TerrainSceneAction.Brush || TerrainSceneTool.Settings.mode<TerrainBrushMode.GroundPaint || TerrainSceneTool.Settings.mode==TerrainBrushMode.Debug))
            {TerrainSceneTool.Settings.mode=TerrainBrushMode.GroundPaint;TerrainSceneTool.SetAction(TerrainSceneAction.Brush);}
            TerrainSceneTool.Current=terrain;Selection.activeGameObject=terrain.gameObject;
            var selected=terrain;
            EditorApplication.delayCall+=()=>
            {
                if(!selected || selected!=terrain || !CanAuthor() || Selection.activeGameObject!=selected.gameObject)return;
                // Rebuild the component-tool context after changing selection from a UI Toolkit callback.
                ActiveEditorTracker.sharedTracker.ForceRebuild();
                ToolManager.SetActiveTool<TerrainSceneTool>();
                var scene=SceneView.lastActiveSceneView;if(!scene)scene=GetWindow<SceneView>();scene.Show();scene.Focus();Refresh();
            };
        }
        bool CanAuthor()=>terrain && !EditorUtility.IsPersistent(terrain) && terrain.SupportedTransform && !EditorApplication.isPlayingOrWillChangePlaymode;
        void BuildSettings()
        {
            if(settings==null)return;
            settings.Clear();radius=null;level=null;chunkSettings=null;shape=null;
            displayedTerrain=terrain;displayedMode=TerrainSceneTool.Settings.mode;displayedAction=TerrainSceneTool.Action;
            var s=TerrainSceneTool.Settings;
            if(page==6){BuildExport();return;}
            if(page==5){BuildScatterSettings();return;}
            if(page==4){BuildPathSettings();return;}
            if(page==3){BuildWaterSettings();return;}
            if(page==2){BuildChunks();return;}
            bool paint=page==1;
            bool matching=TerrainSceneTool.Action==TerrainSceneAction.Brush && (paint?s.mode>=TerrainBrushMode.GroundPaint&&s.mode!=TerrainBrushMode.Debug:s.mode<TerrainBrushMode.GroundPaint||s.mode==TerrainBrushMode.Debug);
            if(!matching){settings.Add(new HelpBox("Choose a tool above to see its settings.",HelpBoxMessageType.Info));return;}
            var card=Element(settings,"card");Title(card,"Brush settings",BrushDescription(s.mode));
            if(s.mode==TerrainBrushMode.Debug){card.Clear();Title(card,"Inspect surface","World position, surface normal and the nearest source sample.");card.Add(new HelpBox("Hover over terrain to inspect it. Click to log the values in the Console. Esc exits the tool.",HelpBoxMessageType.Info));return;}
            radius=new Slider("Radius",.1f,50){value=s.radius,showInputField=true,name="brush-radius"};radius.tooltip="Brush radius in terrain-local units. Use [ and ] in the Scene view to resize.";radius.RegisterValueChangedCallback(e=>{s.radius=e.newValue;SceneView.RepaintAll();});card.Add(radius);
            if(s.mode==TerrainBrushMode.Smooth)
            {
                var strength=new Slider("Strength",.01f,1){value=s.strength,showInputField=true,name="brush-strength"};strength.RegisterValueChangedCallback(e=>s.strength=e.newValue);card.Add(strength);
            }
            var footprint=new PopupField<string>("Footprint",new List<string>{"Circle","Square"},s.square?1:0);footprint.RegisterValueChangedCallback(e=>{s.square=e.newValue=="Square";SceneView.RepaintAll();});card.Add(footprint);
            if((s.mode<TerrainBrushMode.GroundPaint&&s.mode!=TerrainBrushMode.Bridge)||s.mode==TerrainBrushMode.Plants)
            {var falloff=new Toggle("Soft edges"){value=s.falloff,tooltip="Fade brush and Ctrl / Cmd selection influence toward the edge. Turn off for equal influence on every selected sample."};falloff.RegisterValueChangedCallback(e=>s.falloff=e.newValue);card.Add(falloff);}
            if((s.mode<TerrainBrushMode.GroundPaint&&s.mode!=TerrainBrushMode.Bridge)||s.mode==TerrainBrushMode.Plants)
            {var profile=new CurveField("Falloff profile"){value=s.falloffCurve,tooltip="Influence profile after the original round or square distance mapping."};profile.RegisterValueChangedCallback(e=>{s.falloffCurve=e.newValue;SceneView.RepaintAll();});card.Add(profile);}
            if(s.mode==TerrainBrushMode.RaiseLower)
            {
                var flatten=new Toggle("Flatten"){value=s.flatten,tooltip="Move selected terrain toward a shared height plane. Turn off to preserve the original height differences."};flatten.RegisterValueChangedCallback(e=>s.flatten=e.newValue);card.Add(flatten);
            }
            if(s.mode==TerrainBrushMode.Level)
            {
                level=new FloatField("Target height"){value=s.level,isDelayed=true,tooltip="Ctrl / Cmd-click terrain in the Scene view to sample this height."};level.RegisterValueChangedCallback(e=>s.level=e.newValue);card.Add(level);
            }
            if(s.mode==TerrainBrushMode.Bridge)
            {var ease=new FloatField("Bridge easing"){value=s.bridgeEase,tooltip="Godot ease curve. -1 gives a straight slope; positive values ease one end, negative values ease both ends."};ease.RegisterValueChangedCallback(e=>s.bridgeEase=e.newValue);card.Add(ease);card.Add(new HelpBox("Drag to select the bridge footprint. Release applies endpoint heights directly, with hard edges.",HelpBoxMessageType.Info));}
            if(s.mode==TerrainBrushMode.GroundPaint||s.mode==TerrainBrushMode.WallPaint)
            {
                var names=Enumerable.Range(0,16).Select(i=>i==15?"16 · Void":(i+1)+" · "+(terrain&&terrain.palette&&terrain.palette.slots.Length>i?terrain.palette.slots[i].name:"Surface")).ToList();
                var texture=new PopupField<string>("Surface",names,Mathf.Clamp(s.texture,0,15));texture.RegisterValueChangedCallback(e=>s.texture=names.IndexOf(e.newValue));card.Add(texture);
            }
            if(s.mode==TerrainBrushMode.Grass)
            {var grass=new EnumField("Grass rule",s.grass);grass.RegisterValueChangedCallback(e=>s.grass=(GrassRule)e.newValue);card.Add(grass);}
            if(s.mode==TerrainBrushMode.Plants)BuildPlantSettings();
            if(!paint && s.mode!=TerrainBrushMode.Debug)
            {
                var quick=Element(settings,"card");quick.name="quick-paint-card";Title(quick,"Paint while sculpting","Optionally apply a surface and grass preset with each stroke.");
                var field=new ObjectField("Quick paint"){name="quick-paint",objectType=typeof(TerrainQuickPaint),allowSceneObjects=false,value=s.quickPaint};field.RegisterValueChangedCallback(e=>{s.quickPaint=e.newValue as TerrainQuickPaint;UpdateQuickPaints(quick,s.quickPaint);});quick.Add(field);
                var clear=Button(quick,"No Quick Paint",()=>{field.value=null;});clear.name="clear-quick-paint";clear.tooltip="Sculpt without a Quick Paint preset.";
                var global=AssetDatabase.FindAssets("t:TerrainQuickPaint").Select(AssetDatabase.GUIDToAssetPath).Select(AssetDatabase.LoadAssetAtPath<TerrainQuickPaint>).Where(p=>p&&p.globalPreset).OrderBy(p=>p.name).ToArray();
                AddQuickPaints(quick,"Global presets",global,s,field);
                if(terrain&&terrain.palette)AddQuickPaints(quick,"Palette presets",terrain.palette.quickPaints.Where(p=>p),s,field);
                UpdateQuickPaints(quick,s.quickPaint);
            }
            hint=new HelpBox(BrushHint(s.mode),HelpBoxMessageType.Info);settings.Add(hint);
            var shortcuts=new Label("[ / ]  Resize brush     Alt  Navigate     Esc  Cancel / exit");shortcuts.AddToClassList("shortcuts");settings.Add(shortcuts);
        }
        static void UpdateQuickPaints(VisualElement parent,TerrainQuickPaint selected)
        {parent.Query<Button>().ForEach(button=>button.EnableInClassList("selected",button.userData is TerrainQuickPaint paint?paint==selected:button.name=="clear-quick-paint"&&!selected));}
        void AddQuickPaints(VisualElement parent,string label,IEnumerable<TerrainQuickPaint> source,TerrainBrushSettings settings,ObjectField field)
        {
            var values=source.Distinct().ToArray();if(values.Length==0)return;var heading=new Label(label);heading.AddToClassList("muted");parent.Add(heading);var row=Element(parent,"preset-row");
            foreach(var preset in values){var button=Button(row,preset.name,()=>{field.value=preset;});button.userData=preset;button.tooltip=$"Ground {preset.ground+1}, wall {preset.wall+1}, grass {preset.grass}";}
        }
        void BuildChunks()
        {
            var instruction=new HelpBox("Add: click an empty footprint. Select: click a chunk to edit its shape. Remove: click a chunk to delete it. Every change supports Undo.",HelpBoxMessageType.Info);settings.Add(instruction);
            var defaults=Element(settings,"card");Title(defaults,"New chunks","New chunks inherit this shape and the terrain's initial noise settings.");
            var defaultShape=new EnumField("Default shape",terrain?terrain.defaultShape:TerrainShape.Polyhedron);
            defaultShape.RegisterValueChangedCallback(e=>Change("Change default terrain shape",()=>terrain.defaultShape=(TerrainShape)e.newValue));defaults.Add(defaultShape);
            chunkSettings=Element(settings,"card");Title(chunkSettings,"Selected chunk","Use Select chunk in the Scene view to choose an existing chunk.");
            selectionLabel=new Label();selectionLabel.name="selected-chunk";chunkSettings.Add(selectionLabel);
            shape=new EnumField("Shape",TerrainShape.Polyhedron);chunkSettings.Add(shape);
            applyShape=Button(chunkSettings,"Apply to selected",()=>Change("Change chunk shape",()=>{var c=terrain.Find(TerrainSceneTool.SelectedChunk);if(c!=null)c.shape=(TerrainShape)shape.value;}));
            applyAll=Button(chunkSettings,"Apply to all chunks",()=>Change("Change all chunk shapes",()=>{foreach(var c in terrain.chunks)c.shape=(TerrainShape)shape.value;}));
            threshold=new Label();threshold.AddToClassList("muted");chunkSettings.Add(threshold);
            settings.Add(new HelpBox("Each chunk uses its selected shape independently. Mixed shapes can meet differently at boundaries, as in the original toolkit. Alt navigates. Esc exits.",HelpBoxMessageType.Info));
            UpdateChunks(true);
        }
        Vector2Int displayedChunk;
        TerrainChunkData displayedChunkData;
        void UpdateChunks(bool force=false)
        {
            if(chunkSettings==null||!terrain)return;
            var coordinate=TerrainSceneTool.SelectedChunk;var selected=terrain.Find(coordinate);
            if(force||displayedChunk!=coordinate||!ReferenceEquals(displayedChunkData,selected))
            {shape.SetValueWithoutNotify(selected!=null?selected.shape:terrain.defaultShape);displayedChunk=coordinate;displayedChunkData=selected;}
            selectionLabel.text=selected!=null?$"Chunk {coordinate.x}, {coordinate.y}":"No existing chunk selected";
            applyShape.SetEnabled(selected!=null);applyAll.SetEnabled(terrain.chunks.Count>0);
            threshold.text=selected!=null?"Chunk threshold: "+terrain.EffectiveThreshold(selected).ToString("0.###"):"";
        }
        void BuildExport()
        {
            var card=Element(settings,"card");Title(card,"Output settings","Higher resolution increases atlas size and export time.");
            var resolution=new SliderInt("Pixels per polygon",4,64){value=atlasResolution,showInputField=true};resolution.RegisterValueChangedCallback(e=>atlasResolution=e.newValue);card.Add(resolution);
            var material=new ObjectField("Prefab material"){objectType=typeof(Material),allowSceneObjects=false,value=bakedMaterial,tooltip="Use Terrain Authoring/Baked or Universal Render Pipeline/Lit. A private clone receives the atlas with alpha cutoff 0.5 and backface culling."};material.RegisterValueChangedCallback(e=>bakedMaterial=e.newValue as Material);card.Add(material);
            var output=Element(settings,"card");Title(output,"Create an asset","Your source terrain remains editable after export.");
            bool hasWater=terrain&&TerrainExporter.HasWater(terrain);
            bool hasScatter=terrain&&TerrainExporter.HasScatter(terrain);
            if(hasScatter)output.Add(new HelpBox("Unity prefab includes scattered and detached props. GLB exports terrain only and omits all props.",HelpBoxMessageType.Info));
            if(hasWater)output.Add(new HelpBox("Unity prefab includes water geometry, materials and runtime registration. GLB exports terrain only; it excludes water and grass. Unity water animation and reflections require the Water Renderer Feature.",HelpBoxMessageType.Info));
            Button(output,hasWater||hasScatter?"Export terrain-only GLB…":"Export GLB…",()=>
            {
                string path=EditorUtility.SaveFilePanel("Export terrain GLB","",terrain.name,"glb");
                if(!string.IsNullOrEmpty(path))Export(()=>TerrainExporter.ExportGlb(terrain,path,atlasResolution));
            });
            Button(output,"Bake Unity prefab…",()=>
            {
                string path=EditorUtility.SaveFilePanelInProject("Bake terrain prefab",terrain.name+" Baked","prefab","Choose a destination; generated dependencies go into a unique folder.");
                if(!string.IsNullOrEmpty(path))Export(()=>{string folder=AssetDatabase.GenerateUniqueAssetPath(Path.ChangeExtension(path,null)+" Assets");TerrainExporter.ExportPrefab(terrain,folder,atlasResolution,bakedMaterial);});
            });
        }
        static void Export(Action action)
        {try{action();}catch(OperationCanceledException){}catch(Exception error){Debug.LogException(error);EditorUtility.DisplayDialog("Terrain export failed",error.Message,"Close");}}
        void Change(string label,Action action)
        {
            if(!CanAuthor())return;
            using(var stroke=new TerrainStroke(terrain,label)){action();stroke.Finish();}
            Refresh();SceneView.RepaintAll();
        }
        void Refresh()
        {
            if(workspace==null)return;
            bool playing=EditorApplication.isPlayingOrWillChangePlaymode;
            if(displayedTerrain!=terrain || displayedMode!=TerrainSceneTool.Settings.mode || displayedAction!=TerrainSceneTool.Action || displayedPlaying!=playing)
            {displayedPlaying=playing;BuildTools();}
            bool persistent=terrain&&EditorUtility.IsPersistent(terrain);
            workspace.style.display=terrain&&!persistent?DisplayStyle.Flex:DisplayStyle.None;
            workspace.SetEnabled(CanAuthor());
            string message=!terrain?"Select a terrain in the Hierarchy, assign one above, or create your first terrain.":persistent?"Open this terrain in Prefab Mode to author it.":playing?"Terrain authoring is available in Edit Mode. Stop Play Mode to continue.":!terrain.SupportedTransform?"Use a positive, uniform world scale to author this terrain.":"";
            notice.text=message;notice.messageType=terrain&&!terrain.SupportedTransform?HelpBoxMessageType.Warning:HelpBoxMessageType.Info;notice.style.display=message.Length>0?DisplayStyle.Flex:DisplayStyle.None;
            summary.text=terrain?$"{terrain.chunks.Count} chunk{(terrain.chunks.Count==1?"":"s")}   ·   {terrain.Stride.x} × {terrain.Stride.y} cells / chunk":"SCENE TOOLS  ·  UNDO SUPPORTED";
            bool active=page==5?TerrainScatterTool.IsActive:page==4?TerrainPathTool.IsActive:page==3?WaterPolygonTool.IsActive:ToolManager.activeToolType==typeof(TerrainSceneTool) && TerrainSceneTool.Current==terrain;
            status.text=active?(page==5?"● Scatter editing   ·   Esc to select objects":page==4?"● Path editing   ·   Esc to select objects":page==3?"● Water editing   ·   Esc to select objects":"● Terrain editing   ·   Esc to select objects"):"Object selection   ·   Click objects in the Scene view";
            activate.text=active?"Focus Scene":"Activate in Scene";activate.style.display=page==6?DisplayStyle.None:DisplayStyle.Flex;selectObjects.SetEnabled(active);
            if(scatterRegenerateRow!=null)scatterRegenerateRow.style.display=page==5?DisplayStyle.Flex:DisplayStyle.None;
            if(radius!=null && radius.value!=TerrainSceneTool.Settings.radius)radius.SetValueWithoutNotify(TerrainSceneTool.Settings.radius);
            if(level!=null && level.value!=TerrainSceneTool.Settings.level)level.SetValueWithoutNotify(TerrainSceneTool.Settings.level);
            UpdateToolStates();UpdateChunks();if(page==5)UpdateScatterState();if(page==3)UpdateWaterState();
            if(page==4&&pathFeedback!=null)pathFeedback.text=TerrainPathTool.IsActive?TerrainPathTool.Feedback:"Click Draw Spline Path to start, or select an existing path to edit it.";
        }
        static string BrushDescription(TerrainBrushMode mode)
        {
            switch(mode)
            {
                case TerrainBrushMode.RaiseLower:return "Select a region, then drag it up or down. Preview changes before releasing to apply.";
                case TerrainBrushMode.Level:return "Blend the surface toward a chosen height.";
                case TerrainBrushMode.Smooth:return "Soften height changes without changing your paint.";
                case TerrainBrushMode.Bridge:return "Connect two heights with a continuous landform.";
                case TerrainBrushMode.GroundPaint:return "Paint the top surface using your terrain palette.";
                case TerrainBrushMode.WallPaint:return "Paint cliff faces using your terrain palette.";
                case TerrainBrushMode.Grass:return "Control grass eligibility on the painted surface.";
                case TerrainBrushMode.Plants:return "Add sprite plants independently of grass. Different types can grow together.";
                default:return "Click a terrain sample to inspect its source values.";
            }
        }
        static string BrushHint(TerrainBrushMode mode)
        {
            if(mode==TerrainBrushMode.RaiseLower)return "Drag to select. Ctrl / Cmd-drag or Shift-drag adds to the selection. Then drag vertically to adjust height; release to apply. Esc cancels.";
            if(mode==TerrainBrushMode.Level)return "Drag to select an area; release applies Level once. Ctrl / Cmd-click samples the target height. Esc cancels.";
            if(mode==TerrainBrushMode.Smooth)return "Press, then move to smooth each observed footprint. A stationary click leaves the surface unchanged. Esc cancels the whole stroke.";
            if(mode==TerrainBrushMode.Bridge)return "Press on the starting height, drag to the destination, then release to build the bridge. Esc cancels.";
            if(mode==TerrainBrushMode.Grass)return "Automatic follows the palette. Disabled clears grass. Forced enables it. Hold Shift to restore Automatic.";
            if(mode==TerrainBrushMode.Plants)return "Drag to paint. Shift erases all painted plant types beneath the brush. Erasing clears the full footprint and preserves grass. Each stroke is one Undo; Esc cancels.";
            return "Click and drag to apply. Ctrl / Cmd-drag accumulates samples for the next stroke. Each stroke is one Undo action.";
        }
    }
}
