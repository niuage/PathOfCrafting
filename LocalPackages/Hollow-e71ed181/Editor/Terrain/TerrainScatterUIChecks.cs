using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TerrainAuthoring.Editor
{
    /// <summary>Real Scene View input checks. Run through the project's Unity CLI after saving open scenes.</summary>
    public static class TerrainScatterUIChecks
    {
        static Scene scene,original;
        static SceneView view;
        static MeshTerrain terrain;
        static TerrainScatterProfile profile;
        static UnityEngine.Object[] selection;
        static Vector3 pivot;
        static Quaternion rotation;
        static float size,brushRadius,brushStrength,brushFalloff;
        static bool orthographic,running;
        static int group,assertions;
        static double deadline;
        static Vector2 offset,last;
        static string trace="";
        public static void Run()
        {
            if(running||EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Stop Play Mode and existing checks first.");
            for(int i=0;i<SceneManager.sceneCount;i++)if(SceneManager.GetSceneAt(i).isDirty)throw new InvalidOperationException("Save modified scenes before scatter UI checks.");
            var palette=TerrainPersistence.All().Select(t=>t.palette).FirstOrDefault(p=>p&&p.albedoArray);if(!palette)throw new InvalidOperationException("Load a terrain with a built palette before scatter UI checks.");
            running=true;assertions=0;trace="";brushRadius=TerrainScatterTool.Radius;brushStrength=TerrainScatterTool.Strength;brushFalloff=TerrainScatterTool.Falloff;original=SceneManager.GetActiveScene();selection=Selection.objects;view=SceneView.lastActiveSceneView;if(!view)view=EditorWindow.GetWindow<SceneView>();pivot=view.pivot;rotation=view.rotation;size=view.size;orthographic=view.orthographic;
            Undo.IncrementCurrentGroup();group=Undo.GetCurrentGroup();scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);SceneManager.SetActiveScene(scene);
            var go=new GameObject("Scatter UI validation terrain");go.transform.position=new Vector3(200,0,200);terrain=go.AddComponent<MeshTerrain>();terrain.samplesX=terrain.samplesZ=9;terrain.cellSize=Vector2.one;terrain.palette=palette;terrain.AddChunk(Vector2Int.zero);terrain.RebuildAll();profile=ScriptableObject.CreateInstance<TerrainScatterProfile>();
            deadline=EditorApplication.timeSinceStartup+60;EditorApplication.update+=Watch;view.LookAt(new Vector3(204,0,204),Quaternion.Euler(90,0,0),7,true,true);TerrainScatterTool.Begin(terrain,null,profile,TerrainScatterTool.Action.Corridor);SceneView.duringSceneGui+=Project;view.Repaint();
        }
        static void Watch(){if(running&&EditorApplication.timeSinceStartup>deadline)Finish(new Exception("Scatter UI checks timed out."));}
        static void Project(SceneView current)
        {
            if(current!=view||Event.current.type!=EventType.Repaint)return;SceneView.duringSceneGui-=Project;
            var gui=new[]{new Vector3(201,0,202),new Vector3(204,0,205),new Vector3(207,0,202)}.Select(HandleUtility.WorldToGUIPoint).ToArray();
            EditorApplication.delayCall+=()=>{try{Execute(gui);}catch(Exception error){Finish(error);}};
        }
        static void Execute(Vector2[] gui)
        {
            void Probe(SceneView s){if(s==view&&Event.current.type==EventType.Layout)offset=Event.current.mousePosition;}
            SceneView.duringSceneGui+=Probe;view.SendEvent(new Event{type=EventType.Layout,mousePosition=Vector2.zero});SceneView.duringSceneGui-=Probe;
            Click(gui[0]);Click(gui[1]);Require(Regions().Length==0,"Draft corridor creates no scene source.");Key(KeyCode.Backspace);Click(gui[1]);Click(gui[2]);Key(KeyCode.Return);
            Require(Regions().Length==1,"Completing the draft creates exactly one corridor.");var corridor=Regions().Single();Require(corridor.Mode==TerrainScatterMode.Corridor&&corridor.Container.Spline.Count==3&&!corridor.Container.Spline.Closed,"Enter creates an editable three-knot open corridor.");Require(corridor.Owner.Status==TerrainScatterStatus.Current,"Curve commit runs the authoritative solve.");
            trace+=$"\nBefore curve Undo group={Undo.GetCurrentGroup()} name={Undo.GetCurrentGroupName()} regions={Regions().Length} owner={terrain.GetComponent<TerrainScatterOwner>()?.Status}";Undo.PerformUndo();trace+=$"\nAfter curve Undo group={Undo.GetCurrentGroup()} name={Undo.GetCurrentGroupName()} regions={Regions().Length} owner={terrain.GetComponent<TerrainScatterOwner>()?.Status}";Require(Regions().Length==0,"Curve source and owner creation are one Undo.");Undo.PerformRedo();Require(Regions().Single().Container.Spline.Count==3,"Redo restores authored curve.");
            TerrainScatterTool.Begin(terrain,null,profile,TerrainScatterTool.Action.Loop);Click(gui[0]);Click(gui[1]);Key(KeyCode.Escape);Require(Regions().Length==1&&!TerrainScatterTool.IsActive,"Escape cancels a loop draft without source mutation.");
            TerrainScatterTool.Begin(terrain,null,profile,TerrainScatterTool.Action.Loop);foreach(var point in gui)Click(point);Key(KeyCode.Return);var loop=Regions().Single(r=>r.Mode==TerrainScatterMode.FilledLoop);Require(loop.Container.Spline.Closed&&TerrainScatterGeometry.TryCreate(loop,out _,out _),"Loop completion closes a valid filled spline.");
            TerrainScatterTool.Radius=1;TerrainScatterTool.Strength=.6f;TerrainScatterTool.Falloff=.5f;
            TerrainScatterTool.Begin(terrain,null,profile,TerrainScatterTool.Action.Paint);Press(gui[0]);Drag(gui[1]);Key(KeyCode.Escape);Require(!Regions().Any(r=>r.Mode==TerrainScatterMode.Brush)&&GUIUtility.hotControl==0,"Escape discards brush preview and releases capture.");
            Press(gui[0]);Drag(gui[1]);Release(gui[1]);var brush=Regions().Single(r=>r.Mode==TerrainScatterMode.Brush);Require(brush.Mask.TryGetBounds(out _)&&Selection.activeGameObject==brush.gameObject,"Painting commits a persistent mask and selects its region.");
            var before=brush.Mask.Clone();TerrainScatterTool.Begin(terrain,brush,profile,TerrainScatterTool.Action.Paint);Press(gui[2]);Drag(gui[1]);Key(KeyCode.Escape);Require(Equal(before,brush.Mask),"Canceled painting preserves the existing source byte samples.");
            TerrainScatterTool.Begin(terrain,null,profile,TerrainScatterTool.Action.Paint);Press(gui[0]);for(int i=1;i<=12;i++)Drag(Vector2.Lerp(gui[0],gui[1],i/12f));Release(gui[1]);var dense=Regions().Where(r=>r.Mode==TerrainScatterMode.Brush&&r!=brush).Single();Require(Equal(before,dense.Mask),"Straight strokes at different event rates produce the same density mask.");
            TerrainScatterTool.Begin(terrain,brush,profile,TerrainScatterTool.Action.Exclude);Click(gui[1]);var owner=terrain.GetComponent<TerrainScatterOwner>();Require(owner.ExclusionMask.TryGetBounds(out _)&&owner.Status==TerrainScatterStatus.Current,"Exclusion source persists and regenerates on release.");
            var exclusions=owner.ExclusionMask.Clone();Undo.PerformUndo();Require(!Equal(exclusions,owner.ExclusionMask),"Exclusion source is recorded by Undo.");Undo.PerformRedo();Require(Equal(exclusions,owner.ExclusionMask),"Redo restores the persistent exclusion.");
            TerrainScatterTool.Begin(terrain,brush,profile,TerrainScatterTool.Action.Paint);Selection.activeObject=profile;
            // Unity publishes selectionChanged after the current GUI/selection transaction.
            EditorApplication.delayCall+=()=>{if(!running)return;try{Require(!TerrainScatterTool.IsActive,"Selecting outside the terrain exits the Scene tool after selection notification.");Finish(null);}catch(Exception error){Finish(error);}};
        }
        static bool Equal(TerrainScatterMask a,TerrainScatterMask b)
        {for(float z=0;z<=8;z+=.25f)for(float x=0;x<=8;x+=.25f)if(Mathf.Abs(a.Sample(new Vector2(x,z))-b.Sample(new Vector2(x,z)))>1.1f/255)return false;return true;}
        static TerrainScatterRegion[] Regions()=>scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<TerrainScatterRegion>()).ToArray();
        static void Require(bool condition,string text){assertions++;if(!condition)throw new Exception(text+" Tool: "+TerrainScatterTool.Feedback);}
        static void Send(EventType type,Vector2 point)
        {view.SendEvent(new Event{type=type,button=0,mousePosition=point-offset,delta=type==EventType.MouseDrag?point-last:Vector2.zero});last=point;trace+=$"\n{type} {point} offset={offset}: active={TerrainScatterTool.IsActive} {TerrainScatterTool.Feedback}";}
        static void Press(Vector2 point){Send(EventType.Layout,point);Send(EventType.MouseDown,point);}
        static void Drag(Vector2 point)=>Send(EventType.MouseDrag,point);
        static void Release(Vector2 point)=>Send(EventType.MouseUp,point);
        static void Click(Vector2 point){Press(point);Release(point);}
        static void Key(KeyCode key){view.SendEvent(new Event{type=EventType.KeyDown,keyCode=key});trace+=$"\nKey {key}: active={TerrainScatterTool.IsActive} {TerrainScatterTool.Feedback}";}
        static void Finish(Exception error)
        {
            if(!running)return;running=false;EditorApplication.update-=Watch;SceneView.duringSceneGui-=Project;
            try{TerrainScatterTool.Exit();TerrainScatterTool.Radius=brushRadius;TerrainScatterTool.Strength=brushStrength;TerrainScatterTool.Falloff=brushFalloff;Undo.RevertAllDownToGroup(group);if(scene.IsValid()&&scene.isLoaded)EditorSceneManager.CloseScene(scene,true);if(original.IsValid()&&original.isLoaded)SceneManager.SetActiveScene(original);Selection.objects=selection;if(profile)UnityEngine.Object.DestroyImmediate(profile);if(view)view.LookAt(pivot,rotation,size,orthographic,true);}
            finally{Directory.CreateDirectory("Temp/ScatterValidation");File.WriteAllText("Temp/ScatterValidation/UI.txt",error==null?$"PASS {assertions} actual Scene View assertions: corridor, loop, brush, event rate, cancellation, exclusion, Undo/Redo, selection cleanup; stopped={!EditorApplication.isPlaying}":"FAIL after "+assertions+": "+error+trace);}
        }
    }
}
