using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;
using UnityEngine.Splines;

namespace TerrainAuthoring.Editor
{
    [EditorTool("Terrain Scatter")]
    public sealed class TerrainScatterTool : EditorTool
    {
        public enum Action { Paint, Erase, Exclude, Corridor, Loop }
        static MeshTerrain terrain;
        static TerrainScatterRegion region;
        static TerrainScatterProfile profile;
        static Action action;
        static bool drawing;
        static readonly List<Vector3> draft=new List<Vector3>();
        static string feedback="";
        static float radius=3;
        public static float Radius { get=>radius;set=>radius=Mathf.Clamp(value,.5f,50); }
        public static float Strength=.5f, Falloff=.5f;
        public static bool IsActive=>ToolManager.activeToolType==typeof(TerrainScatterTool);
        public static string Feedback=>feedback;
        public static TerrainScatterRegion ActiveRegion=>region;
        public static MeshTerrain ActiveTerrain=>terrain;
        public static void UpdateProfile(MeshTerrain target,TerrainScatterProfile value){if(IsActive&&terrain==target)profile=value;}
        public static event System.Action Changed;
        TerrainScatterMask preview;
        Vector2 lastInput;
        float travel;
        bool eraseGesture;
        float gestureRadius,gestureStrength,gestureFalloff;
        int brushControl, pointControl, pointGroup=-1, selected=-1;
        SceneView gestureView;
        TerrainScatterSurface surface;
        MeshTerrain surfaceTerrain;
        uint surfaceRevision;
        TerrainScatterGeometry cachedGeometry;
        TerrainScatterRegion cachedRegion;
        Matrix4x4 cachedRegionMatrix;
        bool geometryDirty=true;
        public override GUIContent toolbarIcon=>new GUIContent(EditorGUIUtility.IconContent("TreeEditor.AddBranches").image,"Paint and edit terrain scatter regions");
        public static void Begin(MeshTerrain target,TerrainScatterRegion selectedRegion,TerrainScatterProfile selectedProfile,Action mode)
        {
            if(!target||EditorUtility.IsPersistent(target)||EditorApplication.isPlayingOrWillChangePlaymode)return;
            if(IsActive)Exit();
            Selection.activeGameObject=target.gameObject;ToolManager.SetActiveTool<TerrainScatterTool>();terrain=target;region=selectedRegion&&selectedRegion.Owner&&selectedRegion.Owner.Terrain==target?selectedRegion:null;profile=selectedProfile;action=mode;drawing=mode==Action.Corridor||mode==Action.Loop;draft.Clear();
            SetFeedback(drawing?"Click terrain to add points. Enter finishes; Backspace removes the last point; Esc cancels.":"Drag on terrain to paint. Shift restores exclusions. Esc cancels a stroke or exits.");Focus();
        }
        public static void Edit(TerrainScatterRegion target)
        {
            if(!target||!target.Owner||target.Mode==TerrainScatterMode.Brush)return;
            Begin(target.Owner.Terrain,target,target.Profile,target.Mode==TerrainScatterMode.Corridor?Action.Corridor:Action.Loop);drawing=false;Selection.activeGameObject=target.gameObject;
            SetFeedback("Drag points, click + to insert, or select a point and press Delete. Release regenerates. Esc cancels the move or exits.");
        }
        public static void Focus(){var view=SceneView.lastActiveSceneView;if(!view)view=EditorWindow.GetWindow<SceneView>();view.Show();view.Focus();}
        public static void Exit(){if(IsActive)ToolManager.RestorePreviousPersistentTool();}
        static void SetFeedback(string message){feedback=message;Changed?.Invoke();SceneView.RepaintAll();}
        public override void OnActivated(){Selection.selectionChanged+=OnSelection;Undo.undoRedoPerformed+=OnUndo;EditorApplication.update+=WatchGesture;Spline.Changed+=OnSplineChanged;TerrainScatterAuthoring.Changed+=InvalidateGeometry;AssemblyReloadEvents.beforeAssemblyReload+=CancelGesture;EditorApplication.quitting+=CancelGesture;}
        public override void OnWillBeDeactivated(){CancelGesture();Selection.selectionChanged-=OnSelection;Undo.undoRedoPerformed-=OnUndo;EditorApplication.update-=WatchGesture;Spline.Changed-=OnSplineChanged;TerrainScatterAuthoring.Changed-=InvalidateGeometry;AssemblyReloadEvents.beforeAssemblyReload-=CancelGesture;EditorApplication.quitting-=CancelGesture;surface=null;cachedGeometry=null;cachedRegion=null;draft.Clear();drawing=false;region=null;terrain=null;Changed?.Invoke();}
        void InvalidateGeometry(){geometryDirty=true;}
        void OnSplineChanged(Spline spline,int knot,SplineModification modification){if(region&&region.Container&&ReferenceEquals(spline,region.Container.Spline))geometryDirty=true;}
        void OnSelection()
        {
            var go=Selection.activeGameObject;if(!terrain)return;
            if(go==terrain.gameObject)return;
            var selectedRegion=go?go.GetComponent<TerrainScatterRegion>():null;
            if(!drawing&&selectedRegion&&selectedRegion.Owner&&selectedRegion.Owner.Terrain==terrain){CancelGesture();region=selectedRegion;profile=region.Profile;if(action!=Action.Exclude){if(region.Mode!=TerrainScatterMode.Brush)action=region.Mode==TerrainScatterMode.Corridor?Action.Corridor:Action.Loop;else if(action==Action.Corridor||action==Action.Loop)action=Action.Paint;}geometryDirty=true;Changed?.Invoke();return;}
            Exit();
        }
        void OnUndo(){geometryDirty=true;surface=null;preview=null;ReleaseCapture();pointGroup=-1;SceneView.RepaintAll();}
        void WatchGesture()
        {
            int control=brushControl!=0?brushControl:pointControl;
            if(control!=0&&(!gestureView||EditorWindow.focusedWindow!=gestureView||!UnityEditorInternal.InternalEditorUtility.isApplicationActive||GUIUtility.hotControl!=control))
            {CancelGesture();SetFeedback("Gesture cancelled after Scene View lost focus or mouse capture.");}
        }
        void ReleaseCapture(){int id=brushControl!=0?brushControl:pointControl;if(id!=0&&GUIUtility.hotControl==id)GUIUtility.hotControl=0;brushControl=pointControl=0;gestureView=null;}
        void CancelGesture(){preview=null;if(pointGroup>=0){int group=pointGroup;pointGroup=-1;Undo.RevertAllDownToGroup(group);}ReleaseCapture();SceneView.RepaintAll();}
        public override void OnToolGUI(EditorWindow window)
        {
            if(!(window is SceneView scene))return;var e=Event.current;
            if(!terrain||EditorApplication.isPlayingOrWillChangePlaymode){Exit();return;}
            if(e.type==EventType.KeyDown&&e.keyCode==KeyCode.Escape){if(preview!=null||pointGroup>=0){CancelGesture();SetFeedback("Gesture cancelled. Last completed props are unchanged.");}else Exit();e.Use();return;}
            if(gestureView&&scene!=gestureView)return;
            if(e.alt){if(preview!=null||pointGroup>=0)CancelGesture();return;}
            if(drawing)DrawNew(e);else if(action==Action.Corridor||action==Action.Loop)EditPoints(e);else Paint(e,scene);
            DrawRegion();
            Handles.BeginGUI();GUILayout.BeginArea(new Rect(12,12,Mathf.Max(180,Mathf.Min(490,scene.position.width-24)),85));GUILayout.Label(feedback,EditorStyles.helpBox);GUILayout.EndArea();Handles.EndGUI();
            if(e.type==EventType.MouseMove)scene.Repaint();
        }
        bool Pick(Event e,out Vector3 local)=>TerrainSurfacePicker.Raycast(terrain,HandleUtility.GUIPointToWorldRay(e.mousePosition),out local);
        Vector3 Project(Vector3 local)
        {
            if(surfaceTerrain!=terrain||surfaceRevision!=terrain.SourceRevision||surface==null)
            {surfaceTerrain=terrain;surfaceRevision=terrain.SourceRevision;surface=TerrainScatterCache.GetSurface(terrain);}
            if(surface.TryProject(new Vector2(local.x,local.z),out var hit))local=hit.Position;
            return terrain.transform.TransformPoint(local)+terrain.transform.up*.035f;
        }
        void Paint(Event e,SceneView scene)
        {
            int control=GUIUtility.GetControlID(FocusType.Passive);if(e.type==EventType.Layout)HandleUtility.AddDefaultControl(control);
            if(e.type==EventType.KeyDown&&(e.keyCode==KeyCode.LeftBracket||e.keyCode==KeyCode.RightBracket)){Radius*=e.keyCode==KeyCode.LeftBracket?.8f:1.25f;e.Use();Changed?.Invoke();}
            bool hit=Pick(e,out var local);var p=new Vector2(local.x,local.z);
            if(hit)
            {
                Handles.color=action==Action.Exclude?new Color(1,.35f,.25f):action==Action.Erase?new Color(1,.65f,.25f):new Color(.35f,1,.6f);
                Handles.DrawWireDisc(Project(local),terrain.transform.up,Radius*terrain.transform.lossyScale.x,2);
                Handles.DrawWireDisc(Project(local),terrain.transform.up,Radius*(1-Falloff)*terrain.transform.lossyScale.x);
            }
            if(e.type==EventType.MouseDown&&e.button==0&&GUIUtility.hotControl==0&&HandleUtility.nearestControl==control)
            {
                if(!hit){SetFeedback("Start the stroke on a visible surface of this terrain.");e.Use();return;}
                bool exclusion=action==Action.Exclude;
                if(!exclusion&&(!profile&&(!region||!region.Profile))){SetFeedback("Choose a scatter profile before painting.");e.Use();return;}
                if(action==Action.Erase&&(!region||region.Mode!=TerrainScatterMode.Brush)){SetFeedback("Select a brush region in the Scatter page before erasing.");e.Use();return;}
                var owner=terrain.GetComponent<TerrainScatterOwner>();var source=exclusion?(owner?owner.ExclusionMask:null):(region&&region.Mode==TerrainScatterMode.Brush?region.Mask:null);
                preview=source!=null?source.Clone():new TerrainScatterMask();gestureRadius=Radius;gestureStrength=Strength;gestureFalloff=Falloff;eraseGesture=action==Action.Erase||exclusion&&e.shift;
                lastInput=p;travel=0;preview.Paint(p,gestureRadius,gestureStrength,gestureFalloff,eraseGesture);brushControl=control;gestureView=scene;GUIUtility.hotControl=control;e.Use();SetFeedback("Preview · release to apply once. Esc discards the stroke.");
            }
            if(preview!=null&&e.type==EventType.MouseDrag&&e.button==0)
            {
                if(hit)
                {
                    Vector2 delta=p-lastInput;float distance=delta.magnitude;float step=gestureRadius*.25f;
                    if(distance>0){var direction=delta/distance;float along=step-travel;while(along<=distance){preview.Paint(lastInput+direction*along,gestureRadius,gestureStrength,gestureFalloff,eraseGesture);along+=step;}travel=(travel+distance)%step;lastInput=p;}
                }
                e.Use();scene.Repaint();
            }
            if(preview!=null&&e.button==0&&(e.type==EventType.MouseUp||e.rawType==EventType.MouseUp))
            {
                var mask=preview;preview=null;ReleaseCapture();
                Commit("Paint terrain scatter",()=>
                {
                    var owner=TerrainScatterAuthoring.GetOrCreateOwner(terrain);
                    if(action==Action.Exclude){Undo.RecordObject(owner,"Paint scatter exclusion");owner.ExclusionMask=mask;EditorUtility.SetDirty(owner);}
                    else{if(!region||region.Mode!=TerrainScatterMode.Brush)region=TerrainScatterAuthoring.CreateRegion(owner,TerrainScatterMode.Brush,profile);Undo.RecordObject(region,"Paint scatter mask");region.Mask=mask;EditorUtility.SetDirty(region);}
                    if(region&&action!=Action.Exclude)Selection.activeGameObject=region.gameObject;
                    TerrainScatterAuthoring.NotifyChanged(owner);return owner;
                });e.Use();
            }
            if(preview!=null&&hit)
            {
                // Bounded source preview, independent of pointer event rate and authoritative solving.
                int count=0;float spacing=Mathf.Max(.5f,gestureRadius/8);
                for(float x=-gestureRadius;x<=gestureRadius;x+=spacing)for(float z=-gestureRadius;z<=gestureRadius;z+=spacing)
                {var sample=p+new Vector2(x,z);if(count++>289)break;float value=preview.Sample(sample);if(value<=0)continue;Handles.color=new Color(.4f,1,.6f,value*.8f);var world=Project(new Vector3(sample.x,local.y,sample.y));Handles.DotHandleCap(0,world,Quaternion.identity,HandleUtility.GetHandleSize(world)*.025f,EventType.Repaint);}
            }
        }
        void Commit(string label,Func<TerrainScatterOwner> edit)
        {
            Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();Undo.SetCurrentGroupName(label);
            try{var owner=edit();bool success=TerrainScatterAuthoring.Regenerate(owner);SetFeedback(success?$"Current · {owner.PlacementCount:N0} props placed.":owner.StatusMessage);Undo.SetCurrentGroupName(label);Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(group);}
            catch(Exception error){Undo.RevertAllDownToGroup(group);SetFeedback(error.Message);Debug.LogException(error);}
        }
        void DrawNew(Event e)
        {
            int control=GUIUtility.GetControlID(FocusType.Passive);if(e.type==EventType.Layout)HandleUtility.AddDefaultControl(control);
            bool hit=Pick(e,out var local);Handles.color=new Color(.35f,1,.65f);
            for(int i=0;i<draft.Count;i++){var p=Project(draft[i]);Handles.DotHandleCap(0,p,Quaternion.identity,HandleUtility.GetHandleSize(p)*.05f,EventType.Repaint);if(i>0)Handles.DrawAAPolyLine(3,Project(draft[i-1]),p);}
            if(hit&&draft.Count>0)Handles.DrawDottedLine(Project(draft[draft.Count-1]),Project(local),4);
            if(action==Action.Loop&&draft.Count>=3)Handles.DrawDottedLine(Project(draft[draft.Count-1]),Project(draft[0]),4);
            if(e.type==EventType.KeyDown&&(e.keyCode==KeyCode.Return||e.keyCode==KeyCode.KeypadEnter)){Complete();e.Use();}
            if(e.type==EventType.KeyDown&&(e.keyCode==KeyCode.Backspace||e.keyCode==KeyCode.Delete)){if(draft.Count>0)draft.RemoveAt(draft.Count-1);e.Use();}
            if(e.type==EventType.MouseDown&&e.button==0&&GUIUtility.hotControl==0&&HandleUtility.nearestControl==control)
            {
                if(!profile)SetFeedback("Choose a scatter profile before drawing.");else if(!hit)SetFeedback("Click a visible surface of this terrain.");else if(e.clickCount==2)Complete();else if(draft.Count>=256)SetFeedback("Use at most 256 points in one region.");else if(draft.Count==0||(new Vector2(local.x-draft[draft.Count-1].x,local.z-draft[draft.Count-1].z)).sqrMagnitude>=.00000001f){draft.Add(local);SetFeedback($"{draft.Count} points · Enter finishes; Backspace removes; Esc cancels.");}e.Use();
            }
        }
        void Complete()
        {
            int min=action==Action.Loop?3:2;if(draft.Count<min){SetFeedback($"Add at least {min} distinct points before finishing.");return;}
            Commit("Create scatter region",()=>
            {
                var owner=TerrainScatterAuthoring.GetOrCreateOwner(terrain);region=TerrainScatterAuthoring.CreateRegion(owner,action==Action.Loop?TerrainScatterMode.FilledLoop:TerrainScatterMode.Corridor,profile);
                var container=region.Container?region.Container:Undo.AddComponent<SplineContainer>(region.gameObject);Undo.RecordObject(container,"Draw scatter spline");
                var spline=new Spline();foreach(var local in draft)spline.Add(new BezierKnot(region.transform.InverseTransformPoint(terrain.transform.TransformPoint(local))),TangentMode.AutoSmooth);spline.Closed=action==Action.Loop;container.Spline=spline;EditorUtility.SetDirty(container);drawing=false;draft.Clear();Selection.activeGameObject=region.gameObject;TerrainScatterAuthoring.NotifyChanged(owner);return owner;
            });
            if(region){drawing=false;draft.Clear();Changed?.Invoke();}
        }
        void DrawRegion()
        {
            if(!region)return;
            if(geometryDirty||cachedRegion!=region||cachedRegionMatrix!=region.transform.localToWorldMatrix)
            {geometryDirty=false;cachedRegion=region;cachedRegionMatrix=region.transform.localToWorldMatrix;TerrainScatterGeometry.TryCreate(region,out cachedGeometry,out _);}
            if(cachedGeometry==null)return;var geometry=cachedGeometry;Handles.color=new Color(.3f,1,.65f,.8f);
            if(region.Mode==TerrainScatterMode.Brush)
            {
                if(!region.Mask.TryGetBounds(out var bounds))return;
                float spacing=Mathf.Max(.5f,Mathf.Max(bounds.width,bounds.height)/18);int count=0;
                for(float z=bounds.yMin;z<=bounds.yMax&&count<361;z+=spacing)for(float x=bounds.xMin;x<=bounds.xMax&&count<361;x+=spacing)
                {float value=region.Mask.Sample(new Vector2(x,z));count++;if(value<=0)continue;Handles.color=new Color(.3f,1,.65f,value*.6f);var world=Project(new Vector3(x,0,z));Handles.DotHandleCap(0,world,Quaternion.identity,HandleUtility.GetHandleSize(world)*.02f,EventType.Repaint);}return;
            }
            var points=geometry.Points;if(points==null||points.Count<2)return;
            int step=Mathf.Max(1,points.Count/256);
            for(int i=step;i<points.Count+step;i+=step)
            {
                int aIndex=Mathf.Max(0,i-step),bIndex=Mathf.Min(i,points.Count-1);var a=points[aIndex];var b=points[bIndex];
                if(region.Mode==TerrainScatterMode.Corridor)
                {
                    Vector2 direction=(b-a).normalized;Vector2 normal=new Vector2(-direction.y,direction.x)*region.Width*.5f;
                    Handles.DrawAAPolyLine(2,Project(new Vector3(a.x+normal.x,0,a.y+normal.y)),Project(new Vector3(b.x+normal.x,0,b.y+normal.y)));
                    Handles.DrawAAPolyLine(2,Project(new Vector3(a.x-normal.x,0,a.y-normal.y)),Project(new Vector3(b.x-normal.x,0,b.y-normal.y)));
                    Handles.DrawDottedLine(Project(new Vector3(a.x,0,a.y)),Project(new Vector3(b.x,0,b.y)),5);
                }
                else Handles.DrawAAPolyLine(2,Project(new Vector3(a.x,0,a.y)),Project(new Vector3(b.x,0,b.y)));
            }
            if(region.Mode==TerrainScatterMode.Corridor)
            {var a=points[0];var b=points[points.Count-1];Handles.DrawWireDisc(Project(new Vector3(a.x,0,a.y)),terrain.transform.up,region.Width*.5f*terrain.transform.lossyScale.x);Handles.DrawWireDisc(Project(new Vector3(b.x,0,b.y)),terrain.transform.up,region.Width*.5f*terrain.transform.lossyScale.x);}
        }
        void EditPoints(Event e)
        {
            if(!region||!region.Container){Exit();return;}var spline=region.Container.Spline;if(spline==null)return;
            bool released=e.button==0&&(e.type==EventType.MouseUp||e.rawType==EventType.MouseUp);int min=region.Mode==TerrainScatterMode.FilledLoop?3:2;
            if(e.type==EventType.KeyDown&&(e.keyCode==KeyCode.Delete||e.keyCode==KeyCode.Backspace))
            {if(selected>=0&&selected<spline.Count&&spline.Count>min)Commit("Delete scatter point",()=>{Undo.RecordObject(region.Container,"Delete scatter point");spline.RemoveAt(selected);selected=Mathf.Min(selected,spline.Count-1);PersistSpline();return region.Owner;});else SetFeedback($"Select a point to remove; keep at least {min} points.");e.Use();}
            int edges=spline.Closed?spline.Count:spline.Count-1;
            for(int i=0;i<edges;i++)
            {
                var mid=region.transform.TransformPoint(CurveUtility.EvaluatePosition(spline.GetCurve(i),.5f));var local=terrain.transform.InverseTransformPoint(mid);mid=Project(local);float size=HandleUtility.GetHandleSize(mid)*.035f;
                if(spline.Count<256&&Handles.Button(mid,Quaternion.LookRotation(terrain.transform.up),size,size*1.4f,Handles.RectangleHandleCap))
                {int insert=i+1;Commit("Insert scatter point",()=>{Undo.RecordObject(region.Container,"Insert scatter point");spline.Insert(insert,new BezierKnot(region.transform.InverseTransformPoint(mid)),TangentMode.AutoSmooth);selected=insert;PersistSpline();return region.Owner;});return;}
                if(spline.Count<256)Handles.Label(mid,"+",EditorStyles.miniBoldLabel);
            }
            for(int i=0;i<spline.Count;i++)
            {
                var point=Project(terrain.transform.InverseTransformPoint(region.transform.TransformPoint(spline[i].Position)));int control=GUIUtility.GetControlID(FocusType.Passive);Handles.color=i==selected?Color.white:new Color(.35f,1,.65f);
                EditorGUI.BeginChangeCheck();var moved=Handles.Slider2D(control,point,terrain.transform.up,terrain.transform.right,terrain.transform.forward,HandleUtility.GetHandleSize(point)*.065f,Handles.DotHandleCap,Vector2.zero);
                if(GUIUtility.hotControl==control){selected=i;pointControl=control;gestureView=SceneView.currentDrawingSceneView;}
                if(EditorGUI.EndChangeCheck())
                {
                    if(pointGroup<0){Undo.IncrementCurrentGroup();pointGroup=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("Move scatter point");}
                    Undo.RecordObject(region.Container,"Move scatter point");var knot=spline[i];knot.Position=region.transform.InverseTransformPoint(Project(terrain.transform.InverseTransformPoint(moved)));spline[i]=knot;EditorUtility.SetDirty(region.Container);
                }
            }
            if(pointControl!=0&&GUIUtility.hotControl==0)
            {
                if(!released){CancelGesture();return;}
                int group=pointGroup;pointGroup=-1;ReleaseCapture();if(group>=0){PersistSpline();bool success=TerrainScatterAuthoring.Regenerate(region.Owner);Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(group);SetFeedback(success?"Region updated. Drag a point to reshape it.":region.Owner.StatusMessage);}
            }
        }
        void PersistSpline(){EditorUtility.SetDirty(region.Container);PrefabUtility.RecordPrefabInstancePropertyModifications(region.Container);TerrainScatterAuthoring.NotifyChanged(region.Owner);}
    }
}
