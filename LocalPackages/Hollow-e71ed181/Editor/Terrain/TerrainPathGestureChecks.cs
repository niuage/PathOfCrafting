using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;

namespace TerrainAuthoring.Editor
{
    /// <summary>Real Scene View gestures; restores the user's scene, view and selection.</summary>
    public static class TerrainPathGestureChecks
    {
        static Scene scene,original;
        static SceneView view;
        static MeshTerrain terrain;
        static Vector3 pivot;
        static Quaternion rotation;
        static float size;
        static bool ortho,running;
        static UnityEngine.Object[] selection;
        static int group,assertions;
        static double deadline;
        static Vector2 offset,last;
        public static void Run()
        {
            if(running||EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Stop Play Mode / existing checks first.");
            for(int i=0;i<SceneManager.sceneCount;i++)if(SceneManager.GetSceneAt(i).isDirty)throw new InvalidOperationException("Save modified scenes first.");
            var palette=TerrainPersistence.All().Select(t=>t.palette).FirstOrDefault(p=>p&&p.albedoArray);
            if(!palette)throw new InvalidOperationException("Load a terrain with a built palette before gesture checks.");
            running=true;assertions=0;original=SceneManager.GetActiveScene();selection=Selection.objects;view=SceneView.lastActiveSceneView;if(!view)view=EditorWindow.GetWindow<SceneView>();
            pivot=view.pivot;rotation=view.rotation;size=view.size;ortho=view.orthographic;
            Undo.IncrementCurrentGroup();group=Undo.GetCurrentGroup();scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);SceneManager.SetActiveScene(scene);
            var go=new GameObject("Path gesture terrain");go.transform.position=new Vector3(200,0,200);terrain=go.AddComponent<MeshTerrain>();terrain.samplesX=terrain.samplesZ=9;terrain.cellSize=Vector2.one;terrain.palette=palette;terrain.AddChunk(Vector2Int.zero);terrain.RebuildAll();
            deadline=EditorApplication.timeSinceStartup+45;EditorApplication.update+=Watch;
            view.LookAt(new Vector3(204,0,204),Quaternion.Euler(90,0,0),7,true,true);TerrainPathTool.BeginDraw(terrain);SceneView.duringSceneGui+=Project;view.Repaint();
        }
        static void Watch(){if(running&&EditorApplication.timeSinceStartup>deadline)Finish(new Exception("Path gesture checks timed out."));}
        static void Project(SceneView current)
        {
            if(current!=view||Event.current.type!=EventType.Repaint)return;SceneView.duringSceneGui-=Project;
            var gui=new[]{new Vector3(201,0,202),new Vector3(204,0,205),new Vector3(207,0,202)}.Select(HandleUtility.WorldToGUIPoint).ToArray();
            EditorApplication.delayCall+=()=>
            {
                try
                {
                    void Probe(SceneView s){if(s==view&&Event.current.type==EventType.Layout)offset=Event.current.mousePosition;}
                    SceneView.duringSceneGui+=Probe;view.SendEvent(new Event{type=EventType.Layout,mousePosition=Vector2.zero});SceneView.duringSceneGui-=Probe;
                    Click(gui[0]);Click(gui[1]);Require(Paths().Length==0,"Draft points create no path object.");Key(KeyCode.Backspace);Click(gui[1]);Click(gui[2]);Key(KeyCode.Return);
                    var path=Paths().Single();Require(path.Container.Spline.Count==3,"Enter creates a three-point spline from terrain clicks.");
                    Require(path.transform.parent.name=="Paths"&&path.terrain==terrain,"Created paths have the terrain owner and hierarchy group.");
                    var expected=path.Container.Spline.ToArray();Undo.PerformUndo();Require(Paths().Length==0,"Creation is one Undo action.");Undo.PerformRedo();path=Paths().Single();Require(path.Container.Spline.SequenceEqual(expected),"Redo restores exact spline data.");
                    TerrainPathTool.Edit(path);ProjectNext(path,Move);
                }
                catch(Exception error){Finish(error);}
            };
        }
        static void ProjectNext(TerrainPath path,Action<TerrainPath,Vector2[]> next)
        {
            void Handler(SceneView current)
            {
                if(current!=view||Event.current.type!=EventType.Repaint)return;SceneView.duringSceneGui-=Handler;
                var points=path.Container.Spline.Select(k=>HandleUtility.WorldToGUIPoint(path.transform.TransformPoint(k.Position))).ToArray();
                EditorApplication.delayCall+=()=>{try{next(path,points);}catch(Exception error){Finish(error);}};
            }
            SceneView.duringSceneGui+=Handler;view.Repaint();
        }
        static void Move(TerrainPath path,Vector2[] gui)
        {
            var before=path.Container.Spline.ToArray();Press(gui[0]);Drag(gui[0]);Drag(gui[0]+new Vector2(20,-10));Drag(gui[0]+new Vector2(35,-20));Release(gui[0]+new Vector2(35,-20));
            Require(!path.Container.Spline.SequenceEqual(before),"Dragging a point reshapes the spline.");var moved=path.Container.Spline.ToArray();Undo.PerformUndo();Require(path.Container.Spline.SequenceEqual(before),"A multi-event point drag is one Undo.");Undo.PerformRedo();Require(path.Container.Spline.SequenceEqual(moved),"Point drag Redo restores exact knots.");
            ProjectNext(path,Cancel);
        }
        static void Cancel(TerrainPath path,Vector2[] gui)
        {
            var before=path.Container.Spline.ToArray();Press(gui[1]);Drag(gui[1]);Drag(gui[1]+new Vector2(30,20));Key(KeyCode.Escape);
            Require(path.Container.Spline.SequenceEqual(before)&&GUIUtility.hotControl==0,"Escape cancels a live point move and releases mouse capture.");
            Click(gui[2]);Key(KeyCode.Delete);Require(path.Container.Spline.Count==2,"Delete removes the selected point.");Key(KeyCode.Delete);Require(path&&path.Container.Spline.Count==2,"Two endpoint knots and the path object are retained.");
            TerrainPathTool.BeginDraw(terrain);Click(gui[0]);Click(gui[1]);Key(KeyCode.Escape);Require(Paths().Length==1&&!TerrainPathTool.IsActive,"Escape discards a draft without creating another path.");
            TerrainPathTool.Edit(path);ProjectNext(path,Insert);
        }
        static void Insert(TerrainPath path,Vector2[] gui)
        {
            void Handler(SceneView current)
            {
                if(current!=view||Event.current.type!=EventType.Repaint)return;SceneView.duringSceneGui-=Handler;
                var curve=path.Container.Spline.GetCurve(0);var world=path.transform.TransformPoint(CurveUtility.EvaluatePosition(curve,.5f));world.y=.025f;var midpoint=HandleUtility.WorldToGUIPoint(world);
                EditorApplication.delayCall+=()=>{try{Click(midpoint);Require(path.Container.Spline.Count==3,"Clicking + inserts a spline point.");Finish(null);}catch(Exception error){Finish(error);}};
            }
            SceneView.duringSceneGui+=Handler;view.Repaint();
        }
        static TerrainPath[] Paths()=>scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<TerrainPath>()).ToArray();
        static void Require(bool okay,string message){assertions++;if(!okay)throw new Exception(message+" Tool: "+TerrainPathTool.Feedback);}
        static void Send(EventType type,Vector2 p)
        {var e=new Event{type=type,button=0,mousePosition=p-offset,delta=type==EventType.MouseDrag?p-last:Vector2.zero};view.SendEvent(e);last=p;}
        static void Press(Vector2 p){Send(EventType.Layout,p);Send(EventType.MouseDown,p);}
        static void Drag(Vector2 p)=>Send(EventType.MouseDrag,p);
        static void Release(Vector2 p)=>Send(EventType.MouseUp,p);
        static void Click(Vector2 p){Press(p);Release(p);}
        static void Key(KeyCode key)=>view.SendEvent(new Event{type=EventType.KeyDown,keyCode=key});
        static void Finish(Exception error)
        {
            if(!running)return;running=false;EditorApplication.update-=Watch;SceneView.duringSceneGui-=Project;
            try{TerrainPathTool.Exit();Undo.RevertAllDownToGroup(group);if(scene.IsValid()&&scene.isLoaded)EditorSceneManager.CloseScene(scene,true);if(original.IsValid()&&original.isLoaded)SceneManager.SetActiveScene(original);Selection.objects=selection;if(view)view.LookAt(pivot,rotation,size,ortho,true);}
            finally{Directory.CreateDirectory("Temp/PathValidation");File.WriteAllText("Temp/PathValidation/Gestures.txt",error==null?"PASS "+assertions+" actual Scene View gesture assertions; draw, draft cancellation, insert, drag, delete, Undo/Redo; stopped="+!EditorApplication.isPlaying:"FAIL after "+assertions+": "+error);}
        }
    }
}
