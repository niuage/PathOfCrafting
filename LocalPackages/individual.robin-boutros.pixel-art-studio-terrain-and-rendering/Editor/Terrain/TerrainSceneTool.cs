using System.Collections.Generic;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;
namespace TerrainAuthoring.Editor
{
    public enum TerrainSceneAction { Brush, AddChunk, SelectChunk, RemoveChunk }

    [EditorTool("Terrain Authoring",typeof(MeshTerrain))]
    public sealed class TerrainSceneTool : EditorTool
    {
        public static MeshTerrain Current;
        public static readonly TerrainBrushSettings Settings=new TerrainBrushSettings();
        public static TerrainSceneAction Action { get; private set; }
        public static Vector2Int SelectedChunk { get; private set; }
        public static event System.Action Changed;
        readonly Dictionary<Vector2Int,float> accumulated=new Dictionary<Vector2Int,float>();
        static TerrainSceneTool activeInstance;
        TerrainStroke stroke;
        TerrainBrushSettings gestureSettings;
        MeshTerrain gestureTerrain;
        SceneView gestureView;
        TerrainQuickPaint gesturePaint;
        Vector3 gestureLast;
        Vector2 gestureMouse;
        Vector3 start;
        bool selectingHeight,draggingHeight,paintSelecting,gestureReverse,gestureAppActive;
        TerrainBrushMode observedMode;
        float selectionHeight,previewHeight;
        Plane heightDragPlane;
        int control;
        static MeshTerrain SelectedTerrain=>Selection.activeGameObject?Selection.activeGameObject.GetComponentInParent<MeshTerrain>():null;
        public override GUIContent toolbarIcon=>new GUIContent(EditorGUIUtility.IconContent("TerrainInspector.TerrainToolSculpt").image,"Terrain Authoring");
        public override void OnActivated() { activeInstance=this;Current=target as MeshTerrain;observedMode=Settings.mode;EditorApplication.update+=WatchGesture;NotifyChanged(); }
        public override void OnWillBeDeactivated() {Cancel();EditorApplication.update-=WatchGesture;activeInstance=null;NotifyChanged();}
        void WatchGesture()
        {
            if(observedMode!=Settings.mode){Cancel();observedMode=Settings.mode;}
            if(gestureSettings!=null&&(!gestureTerrain||!gestureTerrain.isActiveAndEnabled||!gestureTerrain.gameObject.activeInHierarchy||target as MeshTerrain!=gestureTerrain||SelectedTerrain!=gestureTerrain||gestureSettings.mode!=Settings.mode||EditorWindow.focusedWindow!=gestureView||(gestureAppActive&&!UnityEditorInternal.InternalEditorUtility.isApplicationActive)))Cancel();
        }
        void BeginGesture(MeshTerrain terrain,SceneView view,Vector3 point,bool recordStroke=true,bool reverse=false)
        {
            gestureSettings=JsonUtility.FromJson<TerrainBrushSettings>(JsonUtility.ToJson(Settings));
            gestureSettings.sculptWall=terrain.defaultWall;gestureReverse=reverse;gestureAppActive=UnityEditorInternal.InternalEditorUtility.isApplicationActive;
            if(gestureSettings.mode>=TerrainBrushMode.GroundPaint&&gestureSettings.mode!=TerrainBrushMode.Plants)gestureSettings.falloff=false;
            if(gestureSettings.mode==TerrainBrushMode.Bridge)gestureSettings.falloff=false;
            if(Settings.quickPaint){gesturePaint=Instantiate(Settings.quickPaint);gesturePaint.hideFlags=HideFlags.DontSave;gestureSettings.quickPaint=gesturePaint;}
            gestureTerrain=terrain;gestureView=view;gestureLast=point;
            if(recordStroke)stroke=new TerrainStroke(terrain,gestureSettings.mode==TerrainBrushMode.Plants?"Paint plants":"Terrain stroke",gestureSettings.mode==TerrainBrushMode.Plants);
        }
        void EndGesture()
        {
            gestureSettings=null;gestureTerrain=null;gestureView=null;paintSelecting=false;
            if(gesturePaint)DestroyImmediate(gesturePaint);gesturePaint=null;
        }
        public static void NotifyChanged() { Changed?.Invoke();SceneView.RepaintAll(); }
        public static void ExitToSelection()
        {
            if(ToolManager.activeToolType==typeof(TerrainSceneTool))ToolManager.RestorePreviousPersistentTool();
        }
        public static void SetAction(TerrainSceneAction action)
        {
            if(activeInstance)activeInstance.Cancel();
            Action=action;NotifyChanged();
        }
        public static void SelectChunk(Vector2Int coordinate) {SelectedChunk=coordinate;NotifyChanged();}
        public static Vector2Int ChunkAt(MeshTerrain terrain,Vector3 localPoint)
        {
            return new Vector2Int(Mathf.FloorToInt(localPoint.x/(terrain.Stride.x*terrain.cellSize.x)),
                Mathf.FloorToInt(localPoint.z/(terrain.Stride.y*terrain.cellSize.y)));
        }
        public static bool EditChunk(MeshTerrain terrain,Vector2Int coordinate,TerrainSceneAction action)
        {
            if(!terrain || EditorUtility.IsPersistent(terrain) || !terrain.SupportedTransform || EditorApplication.isPlayingOrWillChangePlaymode)return false;
            var existing=terrain.Find(coordinate);
            if(action==TerrainSceneAction.SelectChunk)
            {if(existing==null)return false;SelectChunk(coordinate);return true;}
            if(action!=TerrainSceneAction.AddChunk && action!=TerrainSceneAction.RemoveChunk)return false;
            if(action==TerrainSceneAction.AddChunk ? existing!=null : existing==null)return false;
            using(var change=new TerrainStroke(terrain,action==TerrainSceneAction.AddChunk?"Add terrain chunk":"Remove terrain chunk"))
            {
                if(action==TerrainSceneAction.AddChunk)terrain.AddChunk(coordinate);
                else terrain.chunks.Remove(existing);
                change.Finish();
            }
            SelectChunk(coordinate);return true;
        }
        void Cancel() {stroke?.Cancel();stroke=null;EndGesture();selectingHeight=draggingHeight=false;accumulated.Clear();if(GUIUtility.hotControl==control)GUIUtility.hotControl=0;SceneView.RepaintAll();}
        public override void OnToolGUI(EditorWindow window)
        {
            if(!(window is SceneView scene))return;
            // Unity's component-tool target follows selection even when the window is closed.
            var t=target as MeshTerrain;
            if(t!=SelectedTerrain){Cancel();return;}
            if(observedMode!=Settings.mode){Cancel();observedMode=Settings.mode;}
            if(gestureSettings!=null)
            {
                if(t!=gestureTerrain||Settings.mode!=gestureSettings.mode){Cancel();return;}
                if(scene!=gestureView)return;
            }
            if(!t || !t.isActiveAndEnabled || !t.gameObject.activeInHierarchy || EditorApplication.isPlayingOrWillChangePlaymode || !t.SupportedTransform){Cancel();return;}
            var e=Event.current;control=GUIUtility.GetControlID(FocusType.Passive);
            if(gestureSettings!=null&&GUIUtility.hotControl!=control){Cancel();return;}
            if(e.type==EventType.KeyDown && e.keyCode==KeyCode.Escape)
            {bool editing=stroke!=null||accumulated.Count>0;Cancel();if(!editing)ExitToSelection();e.Use();return;}
            if(Action!=TerrainSceneAction.Brush){ChunkGUI(t,scene,e);return;}
            if(e.type==EventType.KeyDown && (e.keyCode==KeyCode.LeftBracket||e.keyCode==KeyCode.RightBracket))
            {Settings.radius=Mathf.Clamp(Settings.radius*(e.keyCode==KeyCode.LeftBracket?.8f:1.25f),.1f,50);NotifyChanged();e.Use();window.Repaint();}
            if(Settings.mode==TerrainBrushMode.RaiseLower){HeightGUI(t,scene,e);return;}
            if(Settings.mode==TerrainBrushMode.Level||Settings.mode==TerrainBrushMode.Smooth||Settings.mode==TerrainBrushMode.Bridge){RegionGUI(t,scene,e);return;}
            PaintGUI(t,scene,e);
        }
        void PaintGUI(MeshTerrain t,SceneView scene,Event e)
        {
            if(e.alt||(e.type==EventType.MouseDown&&e.button>0)){Cancel();return;}
            if(e.type==EventType.Layout)HandleUtility.AddDefaultControl(control);
            var settings=gestureSettings??Settings;
            bool valid=TerrainSurfacePicker.RaycastSurface(t,HandleUtility.GUIPointToWorldRay(e.mousePosition),out var hit);var point=hit.point;
            if(valid)TerrainBrushPreview.Draw(t,hit,settings);
            if(valid&&settings.mode==TerrainBrushMode.Debug&&e.type==EventType.MouseDown&&e.button==0&&HandleUtility.nearestControl==control)
            {Debug.Log(TerrainBrushPreview.Describe(t,hit),t);e.Use();return;}
            if(e.type==EventType.MouseDown&&e.button==0&&valid&&HandleUtility.nearestControl==control&&GUIUtility.hotControl==0)
            {
                bool selecting=Settings.mode!=TerrainBrushMode.Plants&&(e.control||e.command);BeginGesture(t,scene,point,!selecting,e.shift);paintSelecting=selecting;gestureMouse=e.mousePosition;
                if(selecting)Accumulate(t,point,gestureSettings);else Stamp(t,point,gestureReverse);
                GUIUtility.hotControl=control;e.Use();
            }
            else if(e.type==EventType.MouseDrag&&GUIUtility.hotControl==control&&gestureSettings!=null)
            {
                if(valid&&gestureMouse!=e.mousePosition)
                {gestureMouse=e.mousePosition;if(paintSelecting)Accumulate(t,point,gestureSettings);else Stamp(t,point,gestureReverse);}
                e.Use();scene.Repaint();
            }
            else if(e.type==EventType.MouseUp&&e.button==0&&GUIUtility.hotControl==control&&gestureSettings!=null)
            {
                if(stroke!=null){stroke.Finish();stroke=null;accumulated.Clear();}
                EndGesture();GUIUtility.hotControl=0;e.Use();scene.Repaint();
            }
            if(e.type==EventType.MouseMove)scene.Repaint();
        }
        void RegionGUI(MeshTerrain t,SceneView scene,Event e)
        {
            if(e.alt||(e.type==EventType.MouseDown&&e.button>0)){Cancel();return;}
            if(e.type==EventType.Layout)HandleUtility.AddDefaultControl(control);
            var settings=gestureSettings??Settings;
            Vector3 point=gestureLast;bool valid=TerrainSurfacePicker.Raycast(t,HandleUtility.GUIPointToWorldRay(e.mousePosition),out var hit);
            if(valid)point=hit;
            using(new Handles.DrawingScope(new Color(.3f,1,.7f,.9f),t.transform.localToWorldMatrix))
            {
                if(valid){if(settings.square)Handles.DrawWireCube(point,new Vector3(settings.radius*2,.02f,settings.radius*2));else Handles.DrawWireDisc(point,Vector3.up,settings.radius);}
                foreach(var entry in accumulated)if(t.TrySample(entry.Key.x,entry.Key.y,out var c,out int i))
                    Handles.DotHandleCap(0,new Vector3(entry.Key.x*t.cellSize.x,c.heights[i]+.02f,entry.Key.y*t.cellSize.y),Quaternion.identity,.08f,EventType.Repaint);
                if(gestureSettings?.mode==TerrainBrushMode.Bridge)Handles.DrawAAPolyLine(4,start,gestureLast);
            }
            if(e.type==EventType.MouseDown&&e.button==0&&valid&&HandleUtility.nearestControl==control&&GUIUtility.hotControl==0)
            {
                if(Settings.mode==TerrainBrushMode.Level&&(e.control||e.command)){Settings.level=point.y;NotifyChanged();e.Use();return;}
                accumulated.Clear();BeginGesture(t,scene,point);start=point;gestureMouse=e.mousePosition;Accumulate(t,point,gestureSettings);GUIUtility.hotControl=control;e.Use();
            }
            else if(e.type==EventType.MouseDrag&&GUIUtility.hotControl==control&&gestureSettings!=null)
            {
                if(valid&&e.mousePosition!=gestureMouse)
                {
                    gestureLast=point;gestureMouse=e.mousePosition;
                    if(gestureSettings.mode==TerrainBrushMode.Smooth)
                    {accumulated.Clear();Accumulate(t,point,gestureSettings);TerrainBrush.Apply(t,accumulated,gestureSettings);TerrainPersistence.Reconcile(t);}
                    else Accumulate(t,point,gestureSettings);
                }
                e.Use();scene.Repaint();
            }
            else if(e.type==EventType.MouseUp&&e.button==0&&GUIUtility.hotControl==control&&gestureSettings!=null)
            {
                if(gestureSettings.mode==TerrainBrushMode.Level)TerrainBrush.Apply(t,accumulated,gestureSettings);
                else if(gestureSettings.mode==TerrainBrushMode.Bridge&&!TerrainBrush.Bridge(t,accumulated,start,gestureLast,gestureSettings))
                    scene.ShowNotification(new GUIContent("Bridge needs three selected samples and endpoints at least 0.5 units apart."));
                stroke.Finish();stroke=null;EndGesture();accumulated.Clear();GUIUtility.hotControl=0;e.Use();scene.Repaint();
            }
            if(e.type==EventType.MouseMove)scene.Repaint();
        }
        void HeightGUI(MeshTerrain t,SceneView scene,Event e)
        {
            if(e.alt || (e.type==EventType.MouseDown&&e.button==1)){Cancel();return;}
            if(e.button>0)return;
            if(e.type==EventType.Layout)HandleUtility.AddDefaultControl(control);
            var settings=gestureSettings??Settings;
            var worldRay=HandleUtility.GUIPointToWorldRay(e.mousePosition);
            var ray=new Ray(t.transform.InverseTransformPoint(worldRay.origin),t.transform.InverseTransformDirection(worldRay.direction));
            Vector3 point;
            if(draggingHeight)
            {
                if(heightDragPlane.Raycast(ray,out float distance))previewHeight=ray.GetPoint(distance).y;
                point=start;
            }
            else if(settings.flatten&&accumulated.Count>0)
            {
                if(!new Plane(Vector3.up,new Vector3(0,selectionHeight,0)).Raycast(ray,out float distance))return;
                point=ray.GetPoint(distance);
            }
            else if(!TerrainSurfacePicker.Raycast(t,worldRay,out point))
            {
                if(!new Plane(Vector3.up,new Vector3(0,selectionHeight,0)).Raycast(ray,out float distance))return;
                point=ray.GetPoint(distance);
            }
            using(new Handles.DrawingScope(new Color(.3f,1,.7f,.9f),t.transform.localToWorldMatrix))
            {
                if(!draggingHeight)
                {
                    if(settings.square)Handles.DrawWireCube(point,new Vector3(settings.radius*2,.02f,settings.radius*2));
                    else Handles.DrawWireDisc(point,Vector3.up,settings.radius);
                }
                foreach(var entry in accumulated)
                {
                    if(!t.TrySample(entry.Key.x,entry.Key.y,out var chunk,out int index))continue;
                    float h=chunk.heights[index];
                    float y=draggingHeight?TerrainBrush.HeightPreview(h,entry.Value,previewHeight,selectionHeight,settings.flatten):h;
                    var source=new Vector3(entry.Key.x*t.cellSize.x,h+.02f,entry.Key.y*t.cellSize.y);
                    var destination=new Vector3(source.x,y+.02f,source.z);
                    if(draggingHeight)Handles.DrawLine(source,destination);
                    float size=Mathf.Min(t.cellSize.x,t.cellSize.y)*.35f*entry.Value;
                    Handles.DrawWireCube(destination,new Vector3(size,.01f,size));
                }
                if(draggingHeight)Handles.Label(start+Vector3.up*(previewHeight-start.y),$"Height {previewHeight:0.##}  ·  Change {previewHeight-selectionHeight:+0.##;-0.##;0}\nRelease to apply · Esc to cancel",EditorStyles.helpBox);
            }
            if(e.type==EventType.MouseDown&&e.button==0&&HandleUtility.nearestControl==control&&GUIUtility.hotControl==0)
            {
                if(e.control||e.command||e.shift||accumulated.Count==0)
                {
                    if(accumulated.Count==0)selectionHeight=point.y;
                    BeginGesture(t,scene,point,false);settings=gestureSettings;selectingHeight=true;Accumulate(t,point,settings);
                }
                else
                {
                    if(!settings.flatten)selectionHeight=point.y;
                    start=point;previewHeight=point.y;
                    var normal=new Vector3(ray.direction.x,0,ray.direction.z);
                    if(normal.sqrMagnitude<1e-8f)return;
                    BeginGesture(t,scene,point);heightDragPlane=new Plane(normal.normalized,point);draggingHeight=true;
                }
                GUIUtility.hotControl=control;e.Use();scene.Repaint();
            }
            else if(e.type==EventType.MouseDrag&&GUIUtility.hotControl==control)
            {
                if(selectingHeight)Accumulate(t,point,settings);
                e.Use();scene.Repaint();
            }
            else if(e.type==EventType.MouseUp&&e.button==0&&GUIUtility.hotControl==control)
            {
                if(draggingHeight)
                {
                    TerrainBrush.ApplyHeight(t,accumulated,settings,previewHeight,selectionHeight);stroke.Finish();stroke=null;
                    accumulated.Clear();
                }
                selectingHeight=draggingHeight=false;EndGesture();GUIUtility.hotControl=0;e.Use();scene.Repaint();
            }
        }
        void ChunkGUI(MeshTerrain t,SceneView scene,Event e)
        {
            if(e.type==EventType.MouseUp && e.button==0 && GUIUtility.hotControl==control)
            {GUIUtility.hotControl=0;e.Use();return;}
            if(e.alt || e.button>0)return;
            if(e.type==EventType.Layout)HandleUtility.AddDefaultControl(control);
            Ray ray=HandleUtility.GUIPointToWorldRay(e.mousePosition);
            Vector3 point;
            if(TerrainSurfacePicker.Raycast(t,ray,out var surface))point=surface;
            else
            {
                // Chunk locations are always projected onto the terrain's own base plane,
                // independent of the Level brush's sampled height.
                var plane=new Plane(t.transform.up,t.transform.position);
                if(!plane.Raycast(ray,out float distance))return;
                point=t.transform.InverseTransformPoint(ray.GetPoint(distance));
            }
            var coordinate=ChunkAt(t,point);var chunk=t.Find(coordinate);
            bool valid=Action==TerrainSceneAction.AddChunk?chunk==null:chunk!=null;
            Color color=!valid?new Color(.95f,.7f,.25f):Action==TerrainSceneAction.RemoveChunk?new Color(1,.35f,.3f):new Color(.25f,.85f,.65f);
            float width=t.Stride.x*t.cellSize.x,depth=t.Stride.y*t.cellSize.y;
            float height=chunk==null?0:chunk.heights[chunk.heights.Length/2];
            var origin=new Vector3(coordinate.x*width,height+.06f,coordinate.y*depth);
            using(new Handles.DrawingScope(t.transform.localToWorldMatrix))
            {
                var corners=new[]{origin,origin+Vector3.forward*depth,origin+new Vector3(width,0,depth),origin+Vector3.right*width};
                Handles.DrawSolidRectangleWithOutline(corners,new Color(color.r,color.g,color.b,.12f),color);
                Handles.Label(origin+new Vector3(width*.5f,0,depth*.5f),
                    $"{coordinate.x}, {coordinate.y}\n"+(valid?(Action==TerrainSceneAction.AddChunk?"Click to add":Action==TerrainSceneAction.RemoveChunk?"Click to remove":"Click to select"):
                    Action==TerrainSceneAction.AddChunk?"Chunk already exists":"No chunk here"),EditorStyles.helpBox);
            }
            if(e.type==EventType.MouseDown && e.button==0 && GUIUtility.hotControl==0 && HandleUtility.nearestControl==control)
            {
                EditChunk(t,coordinate,Action);GUIUtility.hotControl=control;e.Use();
            }
            if(e.type==EventType.MouseMove||e.type==EventType.MouseDrag)scene.Repaint();
        }
        void Accumulate(MeshTerrain t,Vector3 point,TerrainBrushSettings settings=null)
        {
            // Selection is additive: a later brush edge must not weaken an earlier pass.
            var current=settings??Settings;
            foreach(var pair in TerrainBrush.Selection(t,point,current))
                accumulated[pair.Key]=accumulated.TryGetValue(pair.Key,out float weight)?Mathf.Max(weight,pair.Value):pair.Value;
        }
        void Stamp(MeshTerrain t,Vector3 point,bool reverse)
        {
            var current=gestureSettings??Settings;
            if(current.mode==TerrainBrushMode.Plants)
            {
                // Resample long pointer moves so low frame rates cannot leave gaps in a stroke.
                float distance=Vector3.Distance(gestureLast,point),step=Mathf.Max(.05f,current.radius*.25f);
                int steps=Mathf.Max(1,Mathf.CeilToInt(distance/step));
                for(int i=1;i<=steps;i++)TerrainPlantBrush.Apply(t.GetComponent<TerrainPlants>(),Vector3.Lerp(gestureLast,point,(float)i/steps),current,current.erasePlants||reverse);
                gestureLast=point;SceneView.RepaintAll();return;
            }
            var selection=TerrainBrush.Selection(t,point,gestureSettings??Settings);foreach(var p in accumulated)selection[p.Key]=p.Value;
            TerrainBrush.Apply(t,selection,gestureSettings??Settings,reverse);
            TerrainPersistence.Reconcile(t);SceneView.RepaintAll();
        }
    }
}
