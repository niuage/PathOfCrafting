using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;

namespace TerrainAuthoring.Editor
{
    [EditorTool("Water Polygon")]
    public sealed class WaterPolygonTool:EditorTool
    {
        static WaterPolygon targetPolygon;
        static MeshTerrain owner;
        static WaterProfile profile;
        static readonly List<Vector3> draft=new List<Vector3>();
        static bool drawing;
        static int selected=-1;
        static string feedback="";
        int dragGroup=-1,dragControl;
        SceneView dragView;
        public static bool IsActive=>ToolManager.activeToolType==typeof(WaterPolygonTool);
        public static bool IsDrawing=>IsActive&&drawing;
        public static WaterPolygon Target=>targetPolygon;
        public static MeshTerrain Owner=>owner;
        public static string Feedback=>feedback;
        public static event System.Action Changed;
        public override GUIContent toolbarIcon=>new GUIContent(EditorGUIUtility.IconContent("EditCollider").image,"Edit water outline");
        public static void BeginDraw(MeshTerrain terrain=null,WaterProfile appearance=null)
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            ToolManager.SetActiveTool<WaterPolygonTool>();targetPolygon=null;owner=terrain;profile=appearance;draft.Clear();drawing=true;selected=-1;SetFeedback("Click outline points. Click the first point or press Enter to finish. Esc cancels.");FocusScene();
        }
        public static void Edit(WaterPolygon polygon)
        {
            if(!polygon||EditorUtility.IsPersistent(polygon)||EditorApplication.isPlayingOrWillChangePlaymode)return;
            ToolManager.SetActiveTool<WaterPolygonTool>();draft.Clear();drawing=false;targetPolygon=polygon;owner=polygon.GetComponent<WaterSurface>().ownerTerrain;selected=-1;Selection.activeGameObject=polygon.gameObject;
            SetFeedback("Drag points to reshape. Click + on an edge to insert. Select a point and press Delete to remove it. Esc exits.");FocusScene();
        }
        static void FocusScene(){var scene=SceneView.lastActiveSceneView;if(!scene)scene=EditorWindow.GetWindow<SceneView>();scene.Show();scene.Focus();}
        static void SetFeedback(string text){feedback=text;Changed?.Invoke();SceneView.RepaintAll();}
        public static void Exit(){if(IsActive)ToolManager.RestorePreviousPersistentTool();}
        public override void OnActivated(){Undo.undoRedoPerformed+=OnUndo;Selection.selectionChanged+=OnSelection;EditorApplication.update+=WatchDrag;}
        public override void OnWillBeDeactivated(){FinishDrag(true);Undo.undoRedoPerformed-=OnUndo;Selection.selectionChanged-=OnSelection;EditorApplication.update-=WatchDrag;draft.Clear();drawing=false;targetPolygon=null;owner=null;Changed?.Invoke();}
        void OnUndo(){dragGroup=-1;dragControl=0;dragView=null;if(targetPolygon){targetPolygon.Rebuild();selected=Mathf.Min(selected,targetPolygon.Points.Count-1);}SceneView.RepaintAll();}
        void OnSelection(){if(!drawing&&targetPolygon&&Selection.activeGameObject!=targetPolygon.gameObject)Exit();}
        void WatchDrag()
        {
            if(dragControl!=0&&(!dragView||EditorWindow.focusedWindow!=dragView||!UnityEditorInternal.InternalEditorUtility.isApplicationActive||GUIUtility.hotControl!=dragControl))
            {FinishDrag(true);SetFeedback("Point move cancelled after Scene View lost focus or mouse capture.");}
        }
        void FinishDrag(bool cancel)
        {
            int ownedControl=dragControl;
            if(dragGroup>=0){int group=dragGroup;dragGroup=-1;if(cancel)Undo.RevertAllDownToGroup(group);else{Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(group);}}
            if(ownedControl!=0&&GUIUtility.hotControl==ownedControl)GUIUtility.hotControl=0;dragControl=0;dragView=null;
        }
        public override void OnToolGUI(EditorWindow window)
        {
            if(!(window is SceneView scene))return;var e=Event.current;
            if(EditorApplication.isPlayingOrWillChangePlaymode){Exit();return;}
            if(e.type==EventType.KeyDown&&e.keyCode==KeyCode.Escape){if(dragGroup>=0){FinishDrag(true);SetFeedback("Point move cancelled.");}else Exit();e.Use();return;}
            if(dragControl!=0&&dragView&&window!=dragView)return;
            if(e.alt)return;
            if(drawing)DrawNew(e);else if(targetPolygon)EditPoints(e);else{Exit();return;}
            // A fixed-rect hint remains safe when point handles consume an IMGUI event.
            float width=Mathf.Max(180,Mathf.Min(450,scene.position.width-24));
            Handles.BeginGUI();GUI.Label(new Rect(12,12,width,EditorStyles.helpBox.CalcHeight(new GUIContent(feedback),width)),feedback,EditorStyles.helpBox);Handles.EndGUI();
            if(e.type==EventType.MouseMove)scene.Repaint();
        }
        void DrawNew(Event e)
        {
            int control=GUIUtility.GetControlID(FocusType.Passive);if(e.type==EventType.Layout)HandleUtility.AddDefaultControl(control);
            var ray=HandleUtility.GUIPointToWorldRay(e.mousePosition);float height=draft.Count>0?draft[0].y:owner?owner.transform.position.y:SceneView.currentDrawingSceneView.pivot.y;
            var plane=new Plane(Vector3.up,new Vector3(0,height,0));bool hit=plane.Raycast(ray,out float distance);var point=hit?ray.GetPoint(distance):Vector3.zero;
            if(draft.Count==0&&owner&&TerrainSurfacePicker.Raycast(owner,ray,out var local)){point=owner.transform.TransformPoint(local);hit=true;}
            Handles.color=new Color(.25f,.85f,1);for(int i=0;i<draft.Count;i++){if(i>0)Handles.DrawAAPolyLine(3,draft[i-1],draft[i]);Handles.DotHandleCap(0,draft[i],Quaternion.identity,HandleUtility.GetHandleSize(draft[i])*.05f,EventType.Repaint);}
            if(hit&&draft.Count>0)Handles.DrawDottedLine(draft[draft.Count-1],point,4);
            bool close=hit&&draft.Count>=3&&Vector2.Distance(HandleUtility.WorldToGUIPoint(draft[0]),e.mousePosition)<12;
            if(close)Handles.DrawWireDisc(draft[0],Vector3.up,HandleUtility.GetHandleSize(draft[0])*.09f);
            if(e.type==EventType.KeyDown&&(e.keyCode==KeyCode.Return||e.keyCode==KeyCode.KeypadEnter)){Complete();e.Use();}
            if(e.type==EventType.KeyDown&&(e.keyCode==KeyCode.Backspace||e.keyCode==KeyCode.Delete)){if(draft.Count>0)draft.RemoveAt(draft.Count-1);e.Use();}
            if(e.type==EventType.MouseDown&&e.button==0&&hit&&GUIUtility.hotControl==0&&HandleUtility.nearestControl==control)
            {
                if(close||e.clickCount==2){Complete();}
                else if(draft.Count<WaterPolygonGeometry.MaxPoints){draft.Add(point);SetFeedback(draft.Count+" points · Click first point or Enter to finish. Backspace removes the last point. Esc cancels.");}
                else SetFeedback("Use at most 256 points per polygon.");e.Use();
            }
        }
        void Complete()
        {
            if(draft.Count<3){SetFeedback("Add at least three points before closing the polygon.");return;}
            var points=draft.Select(p=>new Vector2(p.x,p.z)).ToArray();if(!WaterPolygonGeometry.TryTriangulate(points,out _,out string message)){SetFeedback(message);return;}
            var polygon=WaterPolygonAuthoring.Create(draft,owner,profile);drawing=false;targetPolygon=polygon;draft.Clear();SetFeedback("Water created. Drag points; click edge + to insert; Delete removes the selected point. Use Move to change water height.");
        }
        void EditPoints(Event e)
        {
            // Handles can consume MouseUp; remember the release before asking them to draw/process.
            bool released=e.button==0&&(e.type==EventType.MouseUp||e.rawType==EventType.MouseUp);
            if(!WaterSurface.SupportedTransform(targetPolygon.transform)){SetFeedback("Use world rotation 0 and scale 1. Edit the points to change the shape.");return;}
            if(EditorUtility.IsPersistent(targetPolygon)){Exit();return;}
            var points=targetPolygon.Points;int count=points.Count;
            if(e.type==EventType.KeyDown&&(e.keyCode==KeyCode.Delete||e.keyCode==KeyCode.Backspace))
            {
                if(selected>=0&&selected<count)
                {
                    if(count<=3)SetFeedback("Keep at least three points.");else{var next=new List<Vector2>(points);next.RemoveAt(selected);if(WaterPolygonAuthoring.Change(targetPolygon,next,"Delete water point",out var message)){selected=Mathf.Min(selected,next.Count-1);SetFeedback("Point removed.");}else SetFeedback(message);}
                }
                else SetFeedback("Click a point first, then press Delete to remove it.");
                // Points is a live view of the spline; deletion changes its count immediately.
                e.Use();return;
            }
            if(targetPolygon.SmoothEdges)
            {
                var outline=targetPolygon.Outline;Handles.color=new Color(.25f,.85f,1);
                for(int i=0;i<outline.Count;i++)Handles.DrawAAPolyLine(3,World(outline[i]),World(outline[(i+1)%outline.Count]));
            }
            for(int i=0;i<count;i++)
            {
                var a=World(points[i]);var b=World(points[(i+1)%count]);
                if(targetPolygon.SmoothEdges){Handles.color=new Color(.25f,.85f,1,.4f);Handles.DrawDottedLine(a,b,4);}
                else{Handles.color=new Color(.25f,.85f,1);Handles.DrawAAPolyLine(2,a,b);}
                Handles.color=new Color(.25f,.85f,1);
                var midpoint=(a+b)*.5f;float size=HandleUtility.GetHandleSize(midpoint)*.035f;
                // Allocate the same edge controls while dragging, so point control IDs stay stable.
                if(count<WaterPolygonGeometry.MaxPoints&&Handles.Button(midpoint,Quaternion.LookRotation(Vector3.up),size,size*1.4f,Handles.RectangleHandleCap))
                {var next=new List<Vector2>(points);next.Insert(i+1,(points[i]+points[(i+1)%count])*.5f);if(WaterPolygonAuthoring.Change(targetPolygon,next,"Insert water point",out string message)){selected=i+1;SetFeedback("Point inserted. Drag it to reshape the outline.");}else SetFeedback(message);return;}
                if(count<WaterPolygonGeometry.MaxPoints)Handles.Label(midpoint,"+",EditorStyles.miniBoldLabel);
            }
            for(int i=0;i<count;i++)
            {
                var point=World(points[i]);int control=GUIUtility.GetControlID(FocusType.Passive);Handles.color=i==selected?new Color(1,.8f,.25f):new Color(.25f,.85f,1);
                EditorGUI.BeginChangeCheck();var moved=Handles.Slider2D(control,point,Vector3.up,Vector3.right,Vector3.forward,HandleUtility.GetHandleSize(point)*.065f,Handles.DotHandleCap,Vector2.zero);
                if(GUIUtility.hotControl==control){selected=i;dragControl=control;dragView=SceneView.currentDrawingSceneView;}
                if(EditorGUI.EndChangeCheck())
                {
                    if(dragGroup<0){Undo.IncrementCurrentGroup();dragGroup=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("Move water point");}
                    var next=new List<Vector2>(points);var local=targetPolygon.transform.InverseTransformPoint(moved);next[i]=new Vector2(local.x,local.z);
                    if(!WaterPolygonAuthoring.Change(targetPolygon,next,"Move water point",out string message))SetFeedback(message);else SetFeedback("Point "+(i+1)+" · Drag to move; Delete to remove. Esc cancels this move.");
                }
                if(i==selected)Handles.Label(point+Vector3.up*HandleUtility.GetHandleSize(point)*.1f,"Point "+(i+1),EditorStyles.miniLabel);
            }
            if(dragGroup>=0&&GUIUtility.hotControl==0)
            {
                FinishDrag(!released);
                if(!released)SetFeedback("Point move cancelled after losing mouse capture.");
            }
            Vector3 World(Vector2 p)=>targetPolygon.transform.TransformPoint(new Vector3(p.x,0,p.y));
        }
    }
}
