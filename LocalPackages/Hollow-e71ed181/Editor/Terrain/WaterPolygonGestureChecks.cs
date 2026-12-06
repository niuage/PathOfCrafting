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
    /// <summary>Runs actual Scene View events against the polygon tool, then restores the user's view and selection.</summary>
    public static class WaterPolygonGestureChecks
    {
        static Scene scene,original;
        static SceneView view;
        static Vector3 pivot;
        static Quaternion rotation;
        static float size;
        static bool ortho,running;
        static UnityEngine.Object[] selection;
        static int group,assertions;
        static double deadline;
        static Vector2 offset,last;
        static string toolException;
        public static void Run()
        {
            if(running||EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Stop Play Mode / existing checks first.");
            for(int i=0;i<SceneManager.sceneCount;i++)if(SceneManager.GetSceneAt(i).isDirty)throw new InvalidOperationException("Save modified scenes first.");
            running=true;assertions=0;toolException=null;Application.logMessageReceived+=OnLog;original=SceneManager.GetActiveScene();selection=Selection.objects;view=SceneView.lastActiveSceneView;if(!view)view=EditorWindow.GetWindow<SceneView>();
            pivot=view.pivot;rotation=view.rotation;size=view.size;ortho=view.orthographic;
            Undo.IncrementCurrentGroup();group=Undo.GetCurrentGroup();scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);SceneManager.SetActiveScene(scene);
            deadline=EditorApplication.timeSinceStartup+45;EditorApplication.update+=Watch;
            view.LookAt(new Vector3(200,2,200),Quaternion.Euler(90,0,0),8,true,true);WaterPolygonTool.BeginDraw();SceneView.duringSceneGui+=Project;view.Repaint();
        }
        static void Watch(){if(running&&EditorApplication.timeSinceStartup>deadline)Finish(new Exception("Polygon gesture checks timed out."));}
        static void Project(SceneView current)
        {
            if(current!=view||Event.current.type!=EventType.Repaint)return;SceneView.duringSceneGui-=Project;
            var world=new[]{new Vector3(197,2,197),new Vector3(203,2,197),new Vector3(203,2,203),new Vector3(197,2,203)};
            var gui=world.Select(HandleUtility.WorldToGUIPoint).ToArray();
            EditorApplication.delayCall+=()=>
            {
                try
                {
                    void Probe(SceneView s){if(s==view&&Event.current.type==EventType.Layout)offset=Event.current.mousePosition;}
                    SceneView.duringSceneGui+=Probe;view.SendEvent(new Event{type=EventType.Layout,mousePosition=Vector2.zero});SceneView.duringSceneGui-=Probe;
                    Click(gui[0]);Click(gui[1]);Click(gui[2]);Require(Polygons().Length==0,"Draft clicks must not create a GameObject.");
                    Key(KeyCode.Backspace);Click(gui[2]);Click(gui[3]);Key(KeyCode.Return);
                    var polygon=Polygons().Single();Require(polygon.Points.Count==4&&Mathf.Abs(polygon.transform.position.y-2)<.001f,"Enter closes a four-point polygon at the drawing plane.");
                    var expected=polygon.Points.ToArray();Undo.PerformUndo();Require(Polygons().Length==0,"Create is one Undo action.");Undo.PerformRedo();polygon=Polygons().Single();Require(polygon.Points.SequenceEqual(expected),"Redo restores exact authored points.");
                    Require(WaterPolygonAuthoring.ChangeSmoothing(polygon,true,6,out var message),message);Undo.FlushUndoRecordObjects();
                    Require(polygon.SmoothEdges&&polygon.Outline.Count>expected.Length,"Inspector smoothing generates curve vertices.");
                    Undo.PerformUndo();polygon.Rebuild();Require(!polygon.SmoothEdges,"Inspector smoothing is undoable.");Undo.PerformRedo();polygon.Rebuild();Require(polygon.SmoothEdges,"Inspector smoothing supports Redo.");WaterPolygonTool.Edit(polygon);
                    // The actual clicked positions include Scene View's viewport conversion. Project fresh source points.
                    ProjectNext(polygon,Continue);
                }
                catch(Exception error){Finish(error);}
            };
        }
        static void ProjectNext(WaterPolygon polygon,Action<WaterPolygon,Vector2[]> next)
        {
            void Capture(SceneView current)
            {
                if(current!=view||Event.current.type!=EventType.Repaint)return;SceneView.duringSceneGui-=Capture;
                var points=polygon.Points.Select(p=>HandleUtility.WorldToGUIPoint(polygon.transform.TransformPoint(new Vector3(p.x,0,p.y)))).ToArray();EditorApplication.delayCall+=()=>{try{next(polygon,points);}catch(Exception error){Finish(error);}};
            }
            SceneView.duringSceneGui+=Capture;view.Repaint();
        }
        static void Continue(WaterPolygon polygon,Vector2[] gui)
        {
            Click((gui[0]+gui[1])*.5f);Require(polygon.Points.Count==5,"Clicking an edge + inserts a point.");
            var inserted=polygon.Points.ToArray();Undo.PerformUndo();Require(polygon.Points.Count==4,"Edge insertion is one Undo.");Undo.PerformRedo();Require(polygon.Points.SequenceEqual(inserted),"Edge insertion Redo restores the inserted point.");
            Key(KeyCode.Delete);Require(polygon.Points.Count==4,"Delete removes the inserted selected point.");Undo.PerformUndo();Require(polygon.Points.Count==5,"Point deletion supports Undo.");Undo.PerformRedo();Require(polygon.Points.Count==4,"Point deletion supports Redo.");
            ProjectNext(polygon,Move);
        }
        static void Move(WaterPolygon polygon,Vector2[] gui)
        {
            var before=polygon.Points.ToArray();Press(gui[0]);Drag(gui[0]);Drag(gui[0]+new Vector2(-25,-12));Drag(gui[0]+new Vector2(-40,-20));Release(gui[0]+new Vector2(-40,-20));
            Require(!polygon.Points.SequenceEqual(before),"Dragging a point must reshape the polygon.");var moved=polygon.Points.ToArray();Undo.PerformUndo();Require(polygon.Points.SequenceEqual(before),"A multi-event point drag is one Undo.");Undo.PerformRedo();Require(polygon.Points.SequenceEqual(moved),"Point drag Redo restores exact points.");
            ProjectNext(polygon,Cancel);
        }
        static void Cancel(WaterPolygon polygon,Vector2[] gui)
        {
            var before=polygon.Points.ToArray();Press(gui[1]);Drag(gui[1]);Drag(gui[1]+new Vector2(30,20));Key(KeyCode.Escape);
            Require(polygon.Points.SequenceEqual(before),"Escape during a point drag restores its original points.");Require(GUIUtility.hotControl==0,"Cancelled drag releases its mouse control.");
            Click(gui[2]);Key(KeyCode.Delete);Require(polygon.Points.Count==3,"A selected point can be removed down to a triangle.");Key(KeyCode.Delete);Require(polygon.Points.Count==3&&polygon,"Deleting below three points never deletes the water object.");
            var original=polygon.Points.ToArray();Send(EventType.Layout,gui[0],EventModifiers.Alt);Send(EventType.MouseDown,gui[0],EventModifiers.Alt);Send(EventType.MouseUp,gui[0],EventModifiers.Alt);Require(polygon.Points.SequenceEqual(original),"Alt navigation leaves source points unchanged.");
            WaterPolygonTool.BeginDraw();Click(gui[0]);Click(gui[1]);Key(KeyCode.Escape);Require(Polygons().Length==1&&!WaterPolygonTool.IsActive,"Escape cancels an unfinished outline without creating water.");
            WaterPolygonTool.BeginDraw();Click(gui[0]);Click(gui[1]);Click(gui[2]);Click(gui[3]);Click(gui[0]);Require(Polygons().Length==2,"Closing on the first point creates another overlapping polygon without refusal.");
            WaterPolygonTool.Edit(polygon);ProjectNext(polygon,FocusLoss);
        }
        static void FocusLoss(WaterPolygon polygon,Vector2[] gui)
        {
            var before=polygon.Points.ToArray();Press(gui[0]);Drag(gui[0]);Drag(gui[0]+new Vector2(-25,-12));Require(!polygon.Points.SequenceEqual(before),"Focus test starts with a live point move.");
            var sink=ScriptableObject.CreateInstance<WaterPolygonFocusSink>();sink.ShowUtility();sink.Focus();
            double started=EditorApplication.timeSinceStartup;
            void Verify()
            {
                if(EditorApplication.timeSinceStartup-started<.25)return;EditorApplication.update-=Verify;
                try{Require(EditorWindow.focusedWindow==sink,"The focus fixture must actually leave Scene View.");Require(polygon.Points.SequenceEqual(before),"Losing Scene View focus cancels the live point move.");Require(GUIUtility.hotControl==0,"Focus loss releases the point mouse control.");sink.Close();view.Focus();Finish(null);}
                catch(Exception error){sink.Close();Finish(error);}
            }
            EditorApplication.update+=Verify;
        }
        static WaterPolygon[] Polygons()=>scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<WaterPolygon>()).ToArray();
        static void Require(bool okay,string message){assertions++;if(!okay)throw new Exception(message+" Tool: "+WaterPolygonTool.Feedback);}
        static void Send(EventType type,Vector2 p,EventModifiers modifiers=EventModifiers.None)
        {var e=new Event{type=type,button=0,mousePosition=p-offset,modifiers=modifiers,delta=type==EventType.MouseDrag?p-last:Vector2.zero};view.SendEvent(e);last=p;}
        static void Press(Vector2 p){Send(EventType.Layout,p);Send(EventType.MouseDown,p);}
        static void Drag(Vector2 p)=>Send(EventType.MouseDrag,p);
        static void Release(Vector2 p)=>Send(EventType.MouseUp,p);
        static void Click(Vector2 p){Press(p);Release(p);}
        static void Key(KeyCode key)=>view.SendEvent(new Event{type=EventType.KeyDown,keyCode=key});
        static void OnLog(string message,string stack,LogType type)
        {
            if((type==LogType.Exception||type==LogType.Error)&&stack.Contains("WaterPolygonTool"))toolException=message;
        }
        static void Finish(Exception error)
        {
            if(!running)return;running=false;Application.logMessageReceived-=OnLog;EditorApplication.update-=Watch;SceneView.duringSceneGui-=Project;
            if(error==null&&toolException!=null)error=new Exception("Scene View tool logged an exception: "+toolException);
            try{WaterPolygonTool.Exit();Undo.RevertAllDownToGroup(group);if(scene.IsValid()&&scene.isLoaded)EditorSceneManager.CloseScene(scene,true);if(original.IsValid()&&original.isLoaded)SceneManager.SetActiveScene(original);Selection.objects=selection;if(view)view.LookAt(pivot,rotation,size,ortho,true);}
            finally{Directory.CreateDirectory("Temp/WaterValidation");File.WriteAllText("Temp/WaterValidation/PolygonGestures.txt",error==null?"PASS "+assertions+" actual Scene View gesture assertions without tool exceptions; draw, close, Auto Smooth, insert, drag, delete, Undo/Redo, cancel, overlapping polygons; stopped="+!EditorApplication.isPlaying:"FAIL after "+assertions+": "+error);}
        }
    }
}

namespace TerrainAuthoring.Editor { internal sealed class WaterPolygonFocusSink:UnityEditor.EditorWindow {} }
