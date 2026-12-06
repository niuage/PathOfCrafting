using System.Collections.Generic;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;
using UnityEngine.Splines;

namespace TerrainAuthoring.Editor
{
    [EditorTool("Terrain Path")]
    public sealed class TerrainPathTool : EditorTool
    {
        static MeshTerrain owner;
        static TerrainPath targetPath;
        static readonly List<Vector3> draft=new List<Vector3>();
        static bool drawing;
        static int selected=-1;
        static string feedback="";
        int dragGroup=-1,dragControl;
        SceneView dragView;
        public static bool IsActive=>ToolManager.activeToolType==typeof(TerrainPathTool);
        public static string Feedback=>feedback;
        public static event System.Action Changed;
        public override GUIContent toolbarIcon=>new GUIContent(EditorGUIUtility.IconContent("EditCollider").image,"Draw and edit terrain paths");
        public static void BeginDraw(MeshTerrain terrain)
        {
            if(!terrain||EditorUtility.IsPersistent(terrain)||EditorApplication.isPlayingOrWillChangePlaymode)return;
            ToolManager.SetActiveTool<TerrainPathTool>();owner=terrain;targetPath=null;drawing=true;draft.Clear();selected=-1;
            SetFeedback("Click points on the terrain. Enter finishes the path. Backspace removes the last point. Esc cancels.");FocusScene();
        }
        public static void Edit(TerrainPath path)
        {
            if(!path||!path.terrain||EditorUtility.IsPersistent(path)||EditorApplication.isPlayingOrWillChangePlaymode)return;
            ToolManager.SetActiveTool<TerrainPathTool>();targetPath=path;owner=path.terrain;drawing=false;draft.Clear();selected=-1;Selection.activeGameObject=path.gameObject;
            SetFeedback("Drag points across the terrain. Click + to insert. Select a point and press Delete to remove it. Esc exits.");FocusScene();
        }
        public static void Focus()=>FocusScene();
        static void FocusScene(){var view=SceneView.lastActiveSceneView;if(!view)view=EditorWindow.GetWindow<SceneView>();view.Show();view.Focus();}
        static void SetFeedback(string message){feedback=message;Changed?.Invoke();SceneView.RepaintAll();}
        public static void Exit(){if(IsActive)ToolManager.RestorePreviousPersistentTool();}
        public override void OnActivated(){Undo.undoRedoPerformed+=OnUndo;Selection.selectionChanged+=OnSelection;EditorApplication.update+=WatchDrag;}
        public override void OnWillBeDeactivated(){FinishDrag(true);Undo.undoRedoPerformed-=OnUndo;Selection.selectionChanged-=OnSelection;EditorApplication.update-=WatchDrag;draft.Clear();drawing=false;targetPath=null;owner=null;Changed?.Invoke();}
        void OnUndo(){dragGroup=-1;dragControl=0;dragView=null;if(targetPath)targetPath.Invalidate();SceneView.RepaintAll();}
        void OnSelection(){if(!drawing&&targetPath&&Selection.activeGameObject!=targetPath.gameObject)Exit();}
        void WatchDrag()
        {
            if(dragControl!=0&&(!dragView||EditorWindow.focusedWindow!=dragView||!UnityEditorInternal.InternalEditorUtility.isApplicationActive||GUIUtility.hotControl!=dragControl))
            {FinishDrag(true);SetFeedback("Point move cancelled after Scene View lost focus or mouse capture.");}
        }
        void FinishDrag(bool cancel)
        {
            int control=dragControl;
            if(dragGroup>=0){int group=dragGroup;dragGroup=-1;if(cancel)Undo.RevertAllDownToGroup(group);else{Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(group);}}
            if(control!=0&&GUIUtility.hotControl==control)GUIUtility.hotControl=0;dragControl=0;dragView=null;
            if(targetPath)targetPath.Invalidate();
        }
        public override void OnToolGUI(EditorWindow window)
        {
            if(!(window is SceneView scene))return;var e=Event.current;
            if(!owner||EditorApplication.isPlayingOrWillChangePlaymode){Exit();return;}
            if(e.type==EventType.KeyDown&&e.keyCode==KeyCode.Escape){if(dragGroup>=0){FinishDrag(true);SetFeedback("Point move cancelled.");}else Exit();e.Use();return;}
            if(dragControl!=0&&dragView&&window!=dragView)return;if(e.alt)return;
            if(drawing)DrawNew(e);else if(targetPath)EditPoints(e);else{Exit();return;}
            Handles.BeginGUI();GUILayout.BeginArea(new Rect(12,12,Mathf.Max(180,Mathf.Min(470,scene.position.width-24)),75));GUILayout.Label(feedback,EditorStyles.helpBox);GUILayout.EndArea();Handles.EndGUI();
            if(e.type==EventType.MouseMove)scene.Repaint();
        }
        void DrawNew(Event e)
        {
            int control=GUIUtility.GetControlID(FocusType.Passive);if(e.type==EventType.Layout)HandleUtility.AddDefaultControl(control);
            bool hit=TerrainSurfacePicker.Raycast(owner,HandleUtility.GUIPointToWorldRay(e.mousePosition),out var local);
            var point=owner.transform.TransformPoint(local);
            Handles.color=new Color(1,.75f,.3f);
            for(int i=0;i<draft.Count;i++){if(i>0)Handles.DrawAAPolyLine(3,draft[i-1],draft[i]);Handles.DotHandleCap(0,draft[i],Quaternion.identity,HandleUtility.GetHandleSize(draft[i])*.05f,EventType.Repaint);}
            if(hit&&draft.Count>0)Handles.DrawDottedLine(draft[draft.Count-1],point,4);
            if(e.type==EventType.KeyDown&&(e.keyCode==KeyCode.Return||e.keyCode==KeyCode.KeypadEnter)){Complete();e.Use();}
            if(e.type==EventType.KeyDown&&(e.keyCode==KeyCode.Backspace||e.keyCode==KeyCode.Delete)){if(draft.Count>0)draft.RemoveAt(draft.Count-1);e.Use();}
            if(e.type==EventType.MouseDown&&e.button==0&&GUIUtility.hotControl==0&&HandleUtility.nearestControl==control)
            {
                if(!hit)SetFeedback("Click a visible surface of the selected terrain to add a point.");
                else if(e.clickCount==2)Complete();
                else if(draft.Count>=256)SetFeedback("Use at most 256 points per path.");
                else if(draft.Count==0||new Vector2(point.x-draft[draft.Count-1].x,point.z-draft[draft.Count-1].z).sqrMagnitude>.0025f)
                {draft.Add(point);SetFeedback(draft.Count+" points · Enter finishes. Backspace removes the last point. Esc cancels.");}
                e.Use();
            }
        }
        void Complete()
        {
            if(draft.Count<2){SetFeedback("Add at least two points before finishing the path.");return;}
            targetPath=TerrainPathAuthoring.Create(owner,draft);drawing=false;draft.Clear();SetFeedback("Path created. Drag points to reshape; + inserts a point. Set width, surface and grass clearance in the Inspector.");
        }
        void EditPoints(Event e)
        {
            var spline=targetPath.Container.Spline;if(spline==null)return;
            bool released=e.button==0&&(e.type==EventType.MouseUp||e.rawType==EventType.MouseUp);
            if(e.type==EventType.KeyDown&&(e.keyCode==KeyCode.Delete||e.keyCode==KeyCode.Backspace))
            {
                if(selected>=0&&selected<spline.Count&&spline.Count>2){Undo.RecordObject(targetPath.Container,"Delete path point");spline.RemoveAt(selected);selected=Mathf.Min(selected,spline.Count-1);TerrainPathAuthoring.Changed(targetPath);}
                else SetFeedback(spline.Count<=2?"Keep at least two points.":"Select a point before pressing Delete.");e.Use();
            }
            var line=targetPath.Centerline;Handles.color=new Color(1,.75f,.3f);
            if(line.Count>0){var previous=Project(line[0]);int step=Mathf.Max(1,line.Count/256);for(int i=step;i<line.Count+step;i+=step){var next=Project(line[Mathf.Min(i,line.Count-1)]);Handles.DrawAAPolyLine(3,previous,next);previous=next;}}
            int edges=spline.Closed?spline.Count:spline.Count-1;
            for(int i=0;i<edges;i++)
            {
                var curve=spline.GetCurve(i);var midpoint=Project(targetPath.transform.TransformPoint(CurveUtility.EvaluatePosition(curve,.5f)));float size=HandleUtility.GetHandleSize(midpoint)*.035f;
                if(spline.Count<256&&Handles.Button(midpoint,Quaternion.LookRotation(Vector3.up),size,size*1.4f,Handles.RectangleHandleCap))
                {
                    Undo.RecordObject(targetPath.Container,"Insert path point");spline.Insert(i+1,new BezierKnot(targetPath.transform.InverseTransformPoint(midpoint)),TangentMode.AutoSmooth);
                    selected=i+1;TerrainPathAuthoring.Changed(targetPath);return;
                }
                if(spline.Count<256)Handles.Label(midpoint,"+",EditorStyles.miniBoldLabel);
            }
            for(int i=0;i<spline.Count;i++)
            {
                var point=Project(targetPath.transform.TransformPoint(spline[i].Position));int control=GUIUtility.GetControlID(FocusType.Passive);Handles.color=i==selected?Color.white:new Color(1,.75f,.3f);
                EditorGUI.BeginChangeCheck();var moved=Handles.Slider2D(control,point,Vector3.up,Vector3.right,Vector3.forward,HandleUtility.GetHandleSize(point)*.065f,Handles.DotHandleCap,Vector2.zero);
                if(GUIUtility.hotControl==control){selected=i;dragControl=control;dragView=SceneView.currentDrawingSceneView;}
                if(EditorGUI.EndChangeCheck())
                {
                    if(dragGroup<0){Undo.IncrementCurrentGroup();dragGroup=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("Move path point");}
                    Undo.RecordObject(targetPath.Container,"Move path point");var knot=spline[i];knot.Position=targetPath.transform.InverseTransformPoint(Project(moved));spline[i]=knot;TerrainPathAuthoring.Changed(targetPath);
                }
                if(i==selected)Handles.Label(point+Vector3.up*HandleUtility.GetHandleSize(point)*.1f,"Point "+(i+1),EditorStyles.miniLabel);
            }
            if(dragGroup>=0&&GUIUtility.hotControl==0)FinishDrag(!released);
        }
        Vector3 Project(Vector3 world)
        {
            // This is a visual projection only; changing ground heights never edits the spline or terrain.
            float top=owner.transform.position.y+owner.verticalSize*owner.transform.lossyScale.y+1000;
            if(TerrainSurfacePicker.Raycast(owner,new Ray(new Vector3(world.x,top,world.z),Vector3.down),out var local))return owner.transform.TransformPoint(local)+Vector3.up*.025f;
            return world;
        }
    }
}
