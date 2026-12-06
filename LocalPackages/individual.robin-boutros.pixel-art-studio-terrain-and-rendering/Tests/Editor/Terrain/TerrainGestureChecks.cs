using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace TerrainAuthoring.Editor
{
    [InitializeOnLoad]
    public static class TerrainGestureChecks
    {
        static Scene scene,original;static MeshTerrain terrain;static SceneView view;
        static Vector3 pivot;static Quaternion rotation;static float size;static bool ortho;
        static string brushSettings;
        static TerrainSceneAction previousAction;static MeshTerrain previousTerrain;static Vector2Int previousChunk;
        static TerrainWindow[] windows;static MeshTerrain[] windowTargets;
        public static bool IsRunning=>terrain;
        static UnityEngine.Object selection;static Type previousTool;static double deadline;
        static TerrainGestureChecks(){EditorApplication.update+=Poll;}
        static void Poll()
        {
            if(terrain && EditorApplication.timeSinceStartup>deadline)Finish(new Exception("Scene View gesture check timed out."));
            if(File.Exists("Temp/TerrainGestures.request")&&!EditorApplication.isCompiling&&!EditorApplication.isUpdating){File.Delete("Temp/TerrainGestures.request");Run();}
        }
        [MenuItem("Tools/Terrain Authoring/Run Scene View Gesture Check")]
        public static void Run()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode || terrain)return;
            windows=Resources.FindObjectsOfTypeAll<TerrainWindow>();windowTargets=windows.Select(w=>w.TargetTerrain).ToArray();
            view=SceneView.lastActiveSceneView;if(!view)view=EditorWindow.GetWindow<SceneView>();
            pivot=view.pivot;rotation=view.rotation;size=view.size;ortho=view.orthographic;selection=Selection.activeObject;previousTool=ToolManager.activeToolType;
            previousTerrain=TerrainSceneTool.Current;previousAction=TerrainSceneTool.Action;previousChunk=TerrainSceneTool.SelectedChunk;
            brushSettings=JsonUtility.ToJson(TerrainSceneTool.Settings);TerrainSceneTool.SetAction(TerrainSceneAction.Brush);original=SceneManager.GetActiveScene();scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);SceneManager.SetActiveScene(scene);
            terrain=new GameObject("Gesture fixture").AddComponent<MeshTerrain>();terrain.samplesX=terrain.samplesZ=5;terrain.cellSize=Vector2.one;terrain.AddChunk(Vector2Int.zero);TerrainPersistence.Reconcile(terrain);
            terrain.transform.SetPositionAndRotation(new Vector3(3,2,-1),Quaternion.Euler(10,40,0));terrain.transform.localScale=Vector3.one*2;
            Selection.activeGameObject=terrain.gameObject;TerrainSceneTool.Current=terrain;TerrainSceneTool.Settings.mode=TerrainBrushMode.RaiseLower;TerrainSceneTool.Settings.radius=2;TerrainSceneTool.Settings.strength=1;TerrainSceneTool.Settings.amount=1;TerrainSceneTool.Settings.flatten=false;
            deadline=EditorApplication.timeSinceStartup+45;
            EditorApplication.delayCall+=()=>
            {
                try
                {
                    ToolManager.SetActiveTool<TerrainSceneTool>();view.LookAt(terrain.transform.TransformPoint(new Vector3(2,0,2)),terrain.transform.rotation*Quaternion.Euler(60,0,0),10,true,true);
                    SceneView.duringSceneGui+=Project;view.Show();view.Focus();EditorApplication.QueuePlayerLoopUpdate();view.Repaint();
                }
                catch(Exception error){Finish(error);}
            };
        }
        static void Project(SceneView current)
        {
            if(current!=view||Event.current.type!=EventType.Repaint)return;
            SceneView.duringSceneGui-=Project;Vector2 point=HandleUtility.WorldToGUIPoint(terrain.transform.TransformPoint(new Vector3(2,0,2)));
            Vector2 empty=HandleUtility.WorldToGUIPoint(terrain.transform.TransformPoint(new Vector3(-2,0,2)));
            Vector2 selectA=HandleUtility.WorldToGUIPoint(terrain.transform.TransformPoint(new Vector3(3,0,2)));
            Vector2 selectB=HandleUtility.WorldToGUIPoint(terrain.transform.TransformPoint(new Vector3(4,0,2)));
            EditorApplication.delayCall+=()=>
            {
                try
                {
                    var stale=new GameObject("Previously selected terrain").AddComponent<MeshTerrain>();
                    try
                    {
                        stale.samplesX=stale.samplesZ=5;stale.cellSize=Vector2.one;stale.AddChunk(Vector2Int.zero);
                        stale.transform.SetPositionAndRotation(terrain.transform.position,terrain.transform.rotation);stale.transform.localScale=terrain.transform.localScale;
                        TerrainPersistence.Reconcile(stale);
                        TerrainSceneTool.Current=stale;
                        Click(point);DragHeight(point,point-Vector2.up*40,1);
                        TerrainValidation.Require(stale.chunks[0].heights.All(h=>h==0),"A stale window target must never receive the selected terrain's stroke.");
                    }
                    finally{TerrainSceneTool.Current=terrain;UnityEngine.Object.DestroyImmediate(stale.gameObject);}
                    TerrainValidation.Require(terrain.chunks[0].heights.Any(h=>h>0),"Scene View mouse stroke did not sculpt.");
                    Undo.PerformUndo();TerrainPersistence.Reconcile(terrain);TerrainValidation.Require(terrain.chunks[0].heights.All(h=>h==0),"Scene View stroke was not one Undo action.");
                    CheckAccumulatedSelection(selectA,selectB);
                    CheckLevel(point);
                    CheckSmooth(point);
                    CheckBridge(point,selectA);
                    CheckFrozenQuickPaint(point);
                    CheckGestureOwnership(point);
                    TerrainSceneTool.SetAction(TerrainSceneAction.AddChunk);
                    Click(empty,EventModifiers.Alt);TerrainValidation.Require(terrain.chunks.Count==1,"Alt navigation must not place a chunk.");
                    Click(empty);TerrainValidation.Require(terrain.Find(Vector2Int.left)!=null,"Scene View click did not place the previewed negative chunk.");
                    Click(empty);TerrainValidation.Require(terrain.chunks.Count==2,"Clicking an occupied location must not add a duplicate.");
                    Undo.PerformUndo();TerrainPersistence.Reconcile(terrain);TerrainValidation.Require(terrain.Find(Vector2Int.left)==null,"Scene chunk placement was not one Undo action.");
                    Undo.PerformRedo();TerrainPersistence.Reconcile(terrain);TerrainValidation.Require(terrain.Find(Vector2Int.left)!=null,"Scene chunk placement Redo failed.");
                    TerrainSceneTool.SetAction(TerrainSceneAction.SelectChunk);Click(point);
                    TerrainValidation.Require(TerrainSceneTool.SelectedChunk==Vector2Int.zero,"Scene click did not select the existing chunk.");
                    TerrainSceneTool.SetAction(TerrainSceneAction.RemoveChunk);Click(empty);
                    TerrainValidation.Require(terrain.Find(Vector2Int.left)==null,"Scene click did not remove the hovered chunk.");
                    Undo.PerformUndo();TerrainPersistence.Reconcile(terrain);TerrainValidation.Require(terrain.Find(Vector2Int.left)!=null,"Scene removal Undo did not restore the chunk.");
                    view.SendEvent(new Event{type=EventType.KeyDown,keyCode=KeyCode.Escape});
                    TerrainValidation.Require(ToolManager.activeToolType!=typeof(TerrainSceneTool),"Escape must exit the idle scene tool.");
                    TerrainValidation.Require(GUIUtility.hotControl==0,"Exiting must release the terrain mouse control.");
                    foreach(var action in new[]{TerrainSceneAction.Brush,TerrainSceneAction.AddChunk,TerrainSceneAction.SelectChunk,TerrainSceneAction.RemoveChunk})
                    {
                        TerrainSceneTool.SetAction(action);ToolManager.SetActiveTool<TerrainSceneTool>();
                        view.SendEvent(new Event{type=EventType.Layout,mousePosition=point});
                        view.SendEvent(new Event{type=EventType.MouseDown,button=0,mousePosition=point});
                        TerrainSceneTool.ExitToSelection();
                        TerrainValidation.Require(ToolManager.activeToolType!=typeof(TerrainSceneTool) && GUIUtility.hotControl==0,"Select objects must exit "+action+" mode and release mouse input.");
                    }
                    Finish(null);
                }
                catch(Exception error){Finish(error);}
            };
        }
        static void CheckGestureOwnership(Vector2 point)
        {
            var settings=TerrainSceneTool.Settings;string previous=JsonUtility.ToJson(settings);var other=new GameObject("Other gesture target").AddComponent<MeshTerrain>();EditorWindow sink=null;
            try
            {
                foreach(string reason in new[]{"capture","inactive","disabled","mode","target","focus"})
                {
                    settings.mode=TerrainBrushMode.GroundPaint;settings.radius=50;settings.texture=9;settings.quickPaint=null;TerrainSceneTool.SetAction(TerrainSceneAction.Brush);Selection.activeGameObject=terrain.gameObject;ToolManager.SetActiveTool<TerrainSceneTool>();view.Focus();
                    foreach(var c in terrain.chunks)Array.Clear(c.ground,0,c.ground.Length);TerrainPersistence.Reconcile(terrain);
                    view.SendEvent(new Event{type=EventType.Layout,mousePosition=point});view.SendEvent(new Event{type=EventType.MouseDown,button=0,mousePosition=point});TerrainValidation.Require(terrain.chunks.Any(c=>c.ground.Any(i=>i==9)),"Live paint before "+reason+" loss");
                    var tool=typeof(TerrainSceneTool).GetField("activeInstance",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).GetValue(null) as TerrainSceneTool;
                    switch(reason)
                    {
                        case "capture":GUIUtility.hotControl=0;break;
                        case "inactive":terrain.gameObject.SetActive(false);break;
                        case "disabled":terrain.enabled=false;break;
                        case "mode":settings.mode=TerrainBrushMode.WallPaint;break;
                        case "target":Selection.activeGameObject=other.gameObject;break;
                        case "focus":sink=ScriptableObject.CreateInstance<TerrainGestureFocusSink>();sink.ShowUtility();sink.Focus();break;
                    }
                    if(tool)typeof(TerrainSceneTool).GetMethod("WatchGesture",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(tool,null);
                    if(reason=="target"||reason=="capture")view.SendEvent(new Event{type=EventType.Layout,mousePosition=point});
                    TerrainValidation.Require(terrain.chunks.All(c=>c.ground.All(i=>i==0)),"Lost "+reason+" cancels and restores live paint");TerrainValidation.Require(GUIUtility.hotControl==0,"Lost "+reason+" releases capture");
                    if(sink){sink.Close();sink=null;}terrain.gameObject.SetActive(true);terrain.enabled=true;Selection.activeGameObject=terrain.gameObject;view.Focus();
                }
                settings.mode=TerrainBrushMode.Grass;settings.radius=50;settings.grass=GrassRule.Disabled;settings.quickPaint=null;TerrainSceneTool.SetAction(TerrainSceneAction.Brush);ToolManager.SetActiveTool<TerrainSceneTool>();
                foreach(bool reverse in new[]{false,true})
                {
                    foreach(var c in terrain.chunks)Array.Fill(c.grass,reverse?GrassRule.Disabled:GrassRule.Automatic);TerrainPersistence.Reconcile(terrain);
                    view.SendEvent(new Event{type=EventType.Layout,mousePosition=point});view.SendEvent(new Event{type=EventType.MouseDown,button=0,mousePosition=point,modifiers=reverse?EventModifiers.Shift:EventModifiers.None});
                    view.SendEvent(new Event{type=EventType.MouseDrag,button=0,mousePosition=point+Vector2.right,modifiers=reverse?EventModifiers.None:EventModifiers.Shift});view.SendEvent(new Event{type=EventType.MouseUp,button=0,mousePosition=point+Vector2.right});
                    TerrainValidation.Require(terrain.chunks.All(c=>c.grass.All(rule=>rule==(reverse?GrassRule.Automatic:GrassRule.Disabled))),"Modifier captured at gesture start survives Shift changes");Undo.PerformUndo();TerrainPersistence.Reconcile(terrain);
                }
            }
            finally{if(sink)sink.Close();UnityEngine.Object.DestroyImmediate(other.gameObject);terrain.gameObject.SetActive(true);terrain.enabled=true;Selection.activeGameObject=terrain.gameObject;view.Focus();JsonUtility.FromJsonOverwrite(previous,settings);TerrainSceneTool.SetAction(TerrainSceneAction.Brush);}
        }
        static void CheckAccumulatedSelection(Vector2 first,Vector2 second)
        {
            var settings=TerrainSceneTool.Settings;string previous=JsonUtility.ToJson(settings);
            terrain.AddChunk(Vector2Int.right);TerrainPersistence.Reconcile(terrain);
            try
            {
                settings.radius=1.5f;settings.flatten=false;settings.square=false;
                foreach(bool flatten in new[]{false,true})foreach(bool soft in new[]{true,false})
                foreach(bool lower in new[]{false,true})foreach(var modifier in new[]{EventModifiers.Control,EventModifiers.Command})
                {
                    float[] once=null;
                    foreach(int motions in new[]{1,5})
                    {
                        foreach(var c in terrain.chunks)Array.Clear(c.heights,0,c.heights.Length);
                        TerrainPersistence.Reconcile(terrain);settings.flatten=false;settings.falloff=soft;
                        bool swapped=modifier==EventModifiers.Command;
                        var a=SelectionClick(swapped?second:first,modifier);var b=SelectionClick(swapped?first:second,modifier);
                        TerrainValidation.Require(terrain.chunks.All(c=>c.heights.All(h=>h==0)),"Selecting must not sculpt.");
                        var mask=TerrainBrush.Selection(terrain,a,settings);
                        foreach(var entry in TerrainBrush.Selection(terrain,b,settings))
                            mask[entry.Key]=mask.TryGetValue(entry.Key,out float weight)?Mathf.Max(weight,entry.Value):entry.Value;
                        for(int z=0;z<terrain.samplesZ;z++)for(int x=0;x<=terrain.Stride.x*2;x++)terrain.SetSample(x,z,.05f*x+.02f*z);
                        TerrainPersistence.Reconcile(terrain);settings.flatten=flatten;
                        var before=terrain.chunks.SelectMany(c=>c.heights).ToArray();
                        var end=first+new Vector2(120,lower?40:-40);
                        DragHeight(first,end,motions);
                        var after=terrain.chunks.SelectMany(c=>c.heights).ToArray();
                        var anchor=mask.OrderByDescending(e=>e.Value).First();
                        terrain.TrySample(anchor.Key.x,anchor.Key.y,out var anchorChunk,out int ai);
                        float original=.05f*anchor.Key.x+.02f*anchor.Key.y;
                        float change=(anchorChunk.heights[ai]-original)/anchor.Value;
                        float target=flatten?original+change:change;
                        TerrainValidation.Require(lower?target<-.1f:target>.1f,"Vertical drag must choose the direction and amount of height adjustment.");
                        foreach(var chunk in terrain.chunks)
                        for(int z=0;z<terrain.samplesZ;z++)for(int x=0;x<terrain.samplesX;x++)
                        {
                            var p=chunk.coordinate*terrain.Stride+new Vector2Int(x,z);float h=.05f*p.x+.02f*p.y;
                            float expected=mask.TryGetValue(p,out float weight)?Mathf.Lerp(h,flatten?target:h+target,weight):h;
                            TerrainValidation.Require(Mathf.Abs(chunk.heights[z*terrain.samplesX+x]-expected)<.001f,
                                $"Height drag changed the frozen selection or its influence at {p}. Flatten: {flatten}, soft: {soft}, lower: {lower}.");
                        }
                        if(once==null)once=after;else TerrainValidation.Require(once.Zip(after,(x,y)=>Mathf.Abs(x-y)<.001f).All(x=>x),"Repeated preview events must not accumulate height or flatten influence.");
                        Click(second);TerrainValidation.Require(after.SequenceEqual(terrain.chunks.SelectMany(c=>c.heights)),"After committing, the next click must start a fresh selection without sculpting.");
                        view.SendEvent(new Event{type=EventType.KeyDown,keyCode=KeyCode.Escape});
                        Undo.PerformUndo();TerrainPersistence.Reconcile(terrain);
                        TerrainValidation.Require(before.SequenceEqual(terrain.chunks.SelectMany(c=>c.heights)),"Height drag Undo must restore all selected chunks in one action.");
                        Undo.PerformRedo();TerrainPersistence.Reconcile(terrain);
                        TerrainValidation.Require(after.SequenceEqual(terrain.chunks.SelectMany(c=>c.heights)),"Height drag Redo must restore the committed result.");
                        Undo.PerformUndo();TerrainPersistence.Reconcile(terrain);
                    }
                }
                settings.flatten=false;SelectionClick(first,EventModifiers.Control);
                var unchanged=terrain.chunks.SelectMany(c=>c.heights).ToArray();
                view.SendEvent(new Event{type=EventType.Layout,mousePosition=first});
                view.SendEvent(new Event{type=EventType.MouseDown,button=0,mousePosition=first});
                view.SendEvent(new Event{type=EventType.MouseDrag,button=0,mousePosition=first-Vector2.up*40});
                view.SendEvent(new Event{type=EventType.KeyDown,keyCode=KeyCode.Escape});
                TerrainValidation.Require(GUIUtility.hotControl==0&&unchanged.SequenceEqual(terrain.chunks.SelectMany(c=>c.heights)),"Escape must cancel the height preview without source changes and release input.");
            }
            finally
            {
                foreach(var c in terrain.chunks)Array.Clear(c.heights,0,c.heights.Length);
                terrain.chunks.Remove(terrain.Find(Vector2Int.right));TerrainPersistence.Reconcile(terrain);
                JsonUtility.FromJsonOverwrite(previous,settings);
            }
        }
        static void CheckBridge(Vector2 first,Vector2 second)
        {
            var settings=TerrainSceneTool.Settings;string previous=JsonUtility.ToJson(settings);
            Vector3 a=default,b=default;
            void Capture(SceneView current)
            {
                if(current!=view)return;
                if(Event.current.type==EventType.MouseDown)TerrainSurfacePicker.Raycast(terrain,HandleUtility.GUIPointToWorldRay(Event.current.mousePosition),out a);
                if(Event.current.type==EventType.MouseDrag)TerrainSurfacePicker.Raycast(terrain,HandleUtility.GUIPointToWorldRay(Event.current.mousePosition),out b);
            }
            try
            {
                settings.mode=TerrainBrushMode.Bridge;settings.radius=1.1f;settings.falloff=true;settings.bridgeEase=-1;
                for(int z=0;z<5;z++)for(int x=0;x<5;x++)terrain.SetSample(x,z,x*.1f);TerrainPersistence.Reconcile(terrain);
                var before=terrain.chunks.SelectMany(c=>c.heights).ToArray();
                SceneView.duringSceneGui+=Capture;
                view.SendEvent(new Event{type=EventType.Layout,mousePosition=first});view.SendEvent(new Event{type=EventType.MouseDown,button=0,mousePosition=first});
                view.SendEvent(new Event{type=EventType.MouseDrag,button=0,mousePosition=second});
                SceneView.duringSceneGui-=Capture;
                TerrainValidation.Require(before.SequenceEqual(terrain.chunks.SelectMany(c=>c.heights)),"Bridge must not edit before release.");
                var hard=JsonUtility.FromJson<TerrainBrushSettings>(JsonUtility.ToJson(settings));hard.falloff=false;
                var mask=TerrainBrush.Selection(terrain,a,hard);foreach(var entry in TerrainBrush.Selection(terrain,b,hard))mask[entry.Key]=entry.Value;
                TerrainValidation.Require(mask.Count>=3&&Vector2.Distance(new Vector2(a.x,a.z),new Vector2(b.x,b.z))>=.5f,"Bridge gesture fixture must span valid endpoints.");
                view.SendEvent(new Event{type=EventType.MouseUp,button=0,mousePosition=second});
                var direction=new Vector2(b.x-a.x,b.z-a.z);
                for(int z=0;z<5;z++)for(int x=0;x<5;x++)
                {
                    float expected=mask.ContainsKey(new Vector2Int(x,z))?Mathf.Lerp(a.y,b.y,Mathf.Clamp01(Vector2.Dot(new Vector2(x-a.x,z-a.z),direction)/direction.sqrMagnitude)):x*.1f;
                    TerrainValidation.Require(Mathf.Abs(terrain.chunks[0].heights[z*5+x]-expected)<.0001f,"Bridge must use only observed hard footprints.");
                }
                Undo.PerformUndo();TerrainPersistence.Reconcile(terrain);TerrainValidation.Require(before.SequenceEqual(terrain.chunks.SelectMany(c=>c.heights)),"Bridge single Undo.");
            }
            finally{SceneView.duringSceneGui-=Capture;foreach(var c in terrain.chunks)Array.Clear(c.heights,0,c.heights.Length);TerrainPersistence.Reconcile(terrain);JsonUtility.FromJsonOverwrite(previous,settings);}
        }
        static void CheckFrozenQuickPaint(Vector2 point)
        {
            var settings=TerrainSceneTool.Settings;string previous=JsonUtility.ToJson(settings);var paint=ScriptableObject.CreateInstance<TerrainQuickPaint>();
            try
            {
                foreach(var mode in new[]{TerrainBrushMode.RaiseLower,TerrainBrushMode.Level,TerrainBrushMode.GroundPaint})
                {
                    settings.mode=mode;settings.radius=50;settings.falloff=false;settings.flatten=false;settings.quickPaint=paint;settings.level=3;settings.texture=4;
                    paint.ground=3;paint.wall=7;paint.grass=GrassRule.Forced;
                    if(mode==TerrainBrushMode.RaiseLower)Click(point,EventModifiers.Control);
                    view.SendEvent(new Event{type=EventType.Layout,mousePosition=point});view.SendEvent(new Event{type=EventType.MouseDown,button=0,mousePosition=point});
                    paint.ground=9;paint.wall=10;paint.grass=GrassRule.Disabled;settings.radius=.1f;settings.texture=12;
                    if(mode==TerrainBrushMode.RaiseLower)view.SendEvent(new Event{type=EventType.MouseDrag,button=0,mousePosition=point-Vector2.up*30});
                    view.SendEvent(new Event{type=EventType.MouseUp,button=0,mousePosition=point-Vector2.up*30});
                    TerrainValidation.Require(terrain.chunks[0].ground.All(v=>v==(mode==TerrainBrushMode.GroundPaint?4:3)),mode+" freezes settings and Quick Paint values during gesture");
                    Undo.PerformUndo();TerrainPersistence.Reconcile(terrain);
                }
            }
            finally{UnityEngine.Object.DestroyImmediate(paint);foreach(var c in terrain.chunks){Array.Clear(c.heights,0,c.heights.Length);Array.Clear(c.ground,0,c.ground.Length);Array.Clear(c.grass,0,c.grass.Length);}TerrainPersistence.Reconcile(terrain);JsonUtility.FromJsonOverwrite(previous,settings);}
        }
        static void CheckSmooth(Vector2 point)
        {
            var settings=TerrainSceneTool.Settings;string previous=JsonUtility.ToJson(settings);
            try
            {
                foreach(var c in terrain.chunks)Array.Clear(c.heights,0,c.heights.Length);terrain.SetSample(0,0,9);TerrainPersistence.Reconcile(terrain);
                var before=terrain.chunks.SelectMany(c=>c.heights).ToArray();
                settings.mode=TerrainBrushMode.Smooth;settings.radius=50;settings.falloff=false;settings.strength=1;
                Click(point);TerrainValidation.Require(before.SequenceEqual(terrain.chunks.SelectMany(c=>c.heights)),"Stationary Smooth click must not edit.");
                foreach(bool cancel in new[]{true,false})
                {
                    view.SendEvent(new Event{type=EventType.Layout,mousePosition=point});view.SendEvent(new Event{type=EventType.MouseDown,button=0,mousePosition=point});
                    view.SendEvent(new Event{type=EventType.MouseDrag,button=0,mousePosition=point});
                    TerrainValidation.Require(before.SequenceEqual(terrain.chunks.SelectMany(c=>c.heights)),"Smooth must wait for real motion.");
                    var moved=point+Vector2.right;
                    view.SendEvent(new Event{type=EventType.MouseDrag,button=0,mousePosition=moved});
                    var after=terrain.chunks.SelectMany(c=>c.heights).ToArray();
                    TerrainValidation.Require(after.Any(h=>h>0&&h<1),"Moving Smooth must average the current selected region.");
                    for(int n=0;n<5;n++)view.SendEvent(new Event{type=EventType.MouseDrag,button=0,mousePosition=moved});
                    view.SendEvent(new Event{type=EventType.Layout,mousePosition=moved});
                    TerrainValidation.Require(after.SequenceEqual(terrain.chunks.SelectMany(c=>c.heights)),"Repeated stationary motion/layout must not smooth again.");
                    if(cancel)view.SendEvent(new Event{type=EventType.KeyDown,keyCode=KeyCode.Escape});
                    else
                    {
                        view.SendEvent(new Event{type=EventType.MouseUp,button=0,mousePosition=moved});
                        TerrainValidation.Require(after.SequenceEqual(terrain.chunks.SelectMany(c=>c.heights)),"Smooth release must not apply again.");
                        Undo.PerformUndo();TerrainPersistence.Reconcile(terrain);
                    }
                    TerrainValidation.Require(before.SequenceEqual(terrain.chunks.SelectMany(c=>c.heights))&&GUIUtility.hotControl==0,"Smooth cancellation/single Undo restores baseline and releases capture.");
                }
            }
            finally{foreach(var c in terrain.chunks)Array.Clear(c.heights,0,c.heights.Length);TerrainPersistence.Reconcile(terrain);JsonUtility.FromJsonOverwrite(previous,settings);}
        }
        static void CheckLevel(Vector2 point)
        {
            var settings=TerrainSceneTool.Settings;string previous=JsonUtility.ToJson(settings);
            try
            {
                float[] once=null;
                foreach(int events in new[]{1,5})
                {
                    foreach(var c in terrain.chunks)Array.Clear(c.heights,0,c.heights.Length);TerrainPersistence.Reconcile(terrain);
                    settings.mode=TerrainBrushMode.Level;settings.radius=1.5f;settings.level=10;settings.falloff=false;settings.strength=.5f;
                    view.SendEvent(new Event{type=EventType.Layout,mousePosition=point});
                    view.SendEvent(new Event{type=EventType.MouseDown,button=0,mousePosition=point});
                    settings.level=100;settings.radius=50; // In-flight settings must be frozen.
                    for(int n=0;n<events;n++)view.SendEvent(new Event{type=EventType.MouseDrag,button=0,mousePosition=point});
                    TerrainValidation.Require(terrain.chunks.All(c=>c.heights.All(h=>h==0)),"Level must not edit before release.");
                    view.SendEvent(new Event{type=EventType.MouseUp,button=0,mousePosition=point+new Vector2(300,0)});
                    var after=terrain.chunks.SelectMany(c=>c.heights).ToArray();
                    TerrainValidation.Require(after.Any(h=>Mathf.Abs(h-9.99f)<.0001f)&&after.All(h=>h==0||Mathf.Abs(h-9.99f)<.0001f),"Level must use captured target/influence, including off-terrain release. Actual: "+string.Join(",",after.Distinct())+" capture "+GUIUtility.hotControl);
                    TerrainValidation.Require(GUIUtility.hotControl==0,"Level release must free capture.");
                    if(once==null)once=after;else TerrainValidation.Require(once.SequenceEqual(after),"Level drag count must not accumulate influence.");
                    Undo.PerformUndo();TerrainPersistence.Reconcile(terrain);TerrainValidation.Require(terrain.chunks.All(c=>c.heights.All(h=>h==0)),"Level must undo in one action.");
                    Undo.PerformRedo();TerrainPersistence.Reconcile(terrain);TerrainValidation.Require(after.SequenceEqual(terrain.chunks.SelectMany(c=>c.heights)),"Level Redo.");
                    Undo.PerformUndo();TerrainPersistence.Reconcile(terrain);
                }
                settings.radius=1.5f;settings.level=7;Click(point,EventModifiers.Control);
                TerrainValidation.Require(Mathf.Abs(settings.level)<.0001f&&terrain.chunks.All(c=>c.heights.All(h=>h==0)),"Ctrl Level samples without editing.");
                view.SendEvent(new Event{type=EventType.Layout,mousePosition=point});view.SendEvent(new Event{type=EventType.MouseDown,button=0,mousePosition=point});view.SendEvent(new Event{type=EventType.KeyDown,keyCode=KeyCode.Escape});
                TerrainValidation.Require(GUIUtility.hotControl==0&&terrain.chunks.All(c=>c.heights.All(h=>h==0)),"Cancel Level releases capture without edits.");
            }
            finally{foreach(var c in terrain.chunks)Array.Clear(c.heights,0,c.heights.Length);TerrainPersistence.Reconcile(terrain);JsonUtility.FromJsonOverwrite(previous,settings);}
        }
        static void DragHeight(Vector2 point,Vector2 end,int motions)
        {
            var before=terrain.chunks.SelectMany(c=>c.heights).ToArray();
            view.SendEvent(new Event{type=EventType.Layout,mousePosition=point});
            view.SendEvent(new Event{type=EventType.MouseDown,button=0,mousePosition=point});
            for(int n=0;n<motions;n++)view.SendEvent(new Event{type=EventType.MouseDrag,button=0,mousePosition=end});
            TerrainValidation.Require(before.SequenceEqual(terrain.chunks.SelectMany(c=>c.heights)),"A height preview must not change source data before release.");
            view.SendEvent(new Event{type=EventType.MouseUp,button=0,mousePosition=end});
        }
        static Vector3 SelectionClick(Vector2 point,EventModifiers modifiers)
        {
            Vector3 picked=default;bool hit=false;
            // SceneView.SendEvent adjusts mouse coordinates to its viewport. Capture the
            // actual ray in GUI context so the expected mask is independent of toolbar size.
            void Capture(SceneView current)
            {
                if(current==view&&Event.current.type==EventType.Layout)
                    hit=TerrainSurfacePicker.Raycast(terrain,HandleUtility.GUIPointToWorldRay(Event.current.mousePosition),out picked);
            }
            SceneView.duringSceneGui+=Capture;
            try{Click(point,modifiers);}
            finally{SceneView.duringSceneGui-=Capture;}
            TerrainValidation.Require(hit,"Selection gesture must hit the fixture surface.");return picked;
        }
        static void Click(Vector2 point,EventModifiers modifiers=EventModifiers.None)
        {
            view.SendEvent(new Event{type=EventType.Layout,mousePosition=point,modifiers=modifiers});
            view.SendEvent(new Event{type=EventType.MouseDown,button=0,mousePosition=point,modifiers=modifiers});
            view.SendEvent(new Event{type=EventType.MouseUp,button=0,mousePosition=point,modifiers=modifiers});
        }
        static void Finish(Exception error)
        {
            SceneView.duringSceneGui-=Project;
            try
            {
                ToolManager.RestorePreviousTool();TerrainSceneTool.Current=previousTerrain;if(brushSettings!=null)JsonUtility.FromJsonOverwrite(brushSettings,TerrainSceneTool.Settings);TerrainSceneTool.SetAction(previousAction);TerrainSceneTool.SelectChunk(previousChunk);
                if(terrain)UnityEngine.Object.DestroyImmediate(terrain.gameObject);terrain=null;
                if(scene.IsValid())EditorSceneManager.CloseScene(scene,true);if(original.IsValid())SceneManager.SetActiveScene(original);
                Selection.activeObject=selection;
                for(int i=0;i<windows.Length;i++)if(windows[i])windows[i].SetTerrain(windowTargets[i]);
                TerrainSceneTool.Current=previousTerrain;
                if(previousTool!=null)ToolManager.SetActiveTool(previousTool);if(view)view.LookAt(pivot,rotation,size,ortho,true);
            }
            finally{File.WriteAllText("Temp/TerrainGestureChecks.txt",error==null?"PASS: focus/capture/target/mode/inactive/disabled cancellation and source rollback; frozen Shift modifiers; Level captured region/release/Undo; Smooth real-motion/current-footprint/cancel/Undo; Godot select/preview/release height workflow; frozen mask across chunk seams; relative/flatten modes on uneven source; soft/hard edges; Ctrl/Cmd overlap in either order; up/down; preview-event independence; cancel; selection clearing; Undo/Redo; negative chunk placement; occupied-location protection; add Undo/Redo; click selection; remove and Undo; Alt navigation; Escape releases input; Select objects exits all terrain modes and releases mouse input. Play Mode stopped: "+!EditorApplication.isPlaying:"FAIL "+error);if(error!=null)Debug.LogException(error);}
        }
    }
}

namespace TerrainAuthoring.Editor { internal sealed class TerrainGestureFocusSink : UnityEditor.EditorWindow {} }
