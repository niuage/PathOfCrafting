using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;

namespace TerrainAuthoring.Editor
{
    public static class WaterPolygonChecks
    {
        [Serializable] public sealed class Result{public bool passed;public int assertions;public string details;}
        public static Result Run()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Stop Play Mode before checks.");
            for(int i=0;i<SceneManager.sceneCount;i++)if(SceneManager.GetSceneAt(i).isDirty)throw new InvalidOperationException("Save modified scenes before checks.");
            var result=new Result();void Require(bool okay,string text){result.assertions++;if(!okay)throw new InvalidOperationException(text);}
            var concave=new[]{new Vector2(0,0),new Vector2(5,0),new Vector2(5,2),new Vector2(2,2),new Vector2(2,5),new Vector2(0,5)};
            foreach(var polygon in new[]{concave,concave.Reverse().ToArray(),concave.Select(v=>v+new Vector2(1024,-2048)).ToArray(),new[]{Vector2.zero,Vector2.right,Vector2.right*2,new Vector2(2,2),new Vector2(0,2)}})
            {
                Require(WaterPolygonGeometry.TryTriangulate(polygon,out var triangles,out var message),message);
                double sourceArea=0,area=0;var origin=polygon[0];for(int i=0;i<polygon.Length;i++)sourceArea+=Cross(polygon[i]-origin,polygon[(i+1)%polygon.Length]-origin);
                for(int i=0;i<triangles.Length;i+=3)
                {
                    var a=polygon[triangles[i]];var b=polygon[triangles[i+1]];var c=polygon[triangles[i+2]];double triangle=Cross(b-a,c-a);
                    Require(triangle<0,"Every triangle must face world up in X/Z.");area-=triangle;
                    Require(Inside(polygon,(a+b+c)/3),"Concave triangulation must not bridge the missing corner.");
                }
                Require(Math.Abs(Math.Abs(sourceArea)-area)<.000001,"Triangle areas must cover exactly the polygon area.");
            }
            foreach(int count in new[]{32,128,256})
            {
                var ring=Enumerable.Range(0,count).Select(i=>{float angle=i*Mathf.PI*2/count,radius=i%2==0?4:2;return new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*radius;}).ToArray();
                Require(WaterPolygonGeometry.TryTriangulate(ring,out var triangles,out _)&&triangles.Length==(count-2)*3,"Bounded concave stress polygon must triangulate completely.");
            }
            foreach(var invalid in new[]{new[]{Vector2.zero,Vector2.one},new[]{Vector2.zero,Vector2.right,Vector2.right*2},new[]{Vector2.zero,Vector2.one,Vector2.up,Vector2.right},new[]{Vector2.zero,Vector2.right,Vector2.right,new Vector2(0,2)},new[]{Vector2.zero,new Vector2(2,0),Vector2.right,new Vector2(1,2)},new[]{Vector2.zero,Vector2.right,new Vector2(float.NaN,1)},Enumerable.Repeat(Vector2.one,257).ToArray()})
                Require(!WaterPolygonGeometry.TryTriangulate(invalid,out var triangles,out string message)&&triangles.Length==0&&!string.IsNullOrEmpty(message),"Invalid outline must fail without partial triangles.");
            var square=new[]{Vector2.zero,new Vector2(4,0),new Vector2(4,4),new Vector2(0,4)};
            foreach(var control in new[]{square,square.Reverse().ToArray(),concave,concave.Reverse().ToArray(),concave.Select(p=>p+new Vector2(1024,-2048)).ToArray(),new[]{Vector2.zero,Vector2.right,Vector2.right*2,new Vector2(2,2),new Vector2(0,2)}})
            foreach(bool smooth in new[]{false,true})foreach(int segments in new[]{2,6,16})
            {
                Require(WaterPolygonGeometry.TryBuildOutline(control,smooth,segments,out var outline,out var triangles,out string message),message);
                Require(outline.Length<=control.Length*segments,"Generated outline obeys its point budget.");
                if(!smooth)Require(outline.SequenceEqual(control),"Linear splines preserve exact source coordinates.");
                double area=0,covered=0;var origin=outline[0];for(int i=0;i<outline.Length;i++)area+=Cross(outline[i]-origin,outline[(i+1)%outline.Length]-origin);
                for(int i=0;i<triangles.Length;i+=3)
                {
                    var a=outline[triangles[i]];var b=outline[triangles[i+1]];var c=outline[triangles[i+2]];double triangle=Cross(b-a,c-a);
                    Require(triangle<0,"Smoothed triangles must face up without degeneracy.");covered-=triangle;
                    Require(Inside(outline,(a+b+c)/3),"Smoothed triangulation must respect curved concavities.");
                }
                Require(Math.Abs(Math.Abs(area)-covered)<.00001,"Smoothed triangles cover precisely the generated outline.");
            }
            Require(WaterPolygonGeometry.TryBuildSpline(square,true,6,out var native,out var rounded,out _,out _)&&rounded.Length==24,"Auto Smooth samples every closed Unity spline span.");
            for(int i=0;i<square.Length;i++)
            {
                Require(native.Closed&&native.GetTangentMode(i)==TangentMode.AutoSmooth&&native.GetAutoSmoothTension(i)==.5f,"Native spline owns closed state, tangent mode and smoothness.");
                for(int step=0;step<6;step++){Vector3 expected=CurveUtility.EvaluatePosition(native.GetCurve(i),step/6f);Require((rounded[i*6+step]-new Vector2(expected.x,expected.z)).sqrMagnitude<1e-10f,"Generated outline uses Unity's curve evaluation exactly.");}
            }
            Require(WaterPolygonGeometry.TryBuildOutline(square,false,6,out var sharp,out _,out _)&&sharp.SequenceEqual(square),"Disabled smoothing preserves exact source outline.");
            var dense=Enumerable.Range(0,WaterPolygonGeometry.MaxPoints).Select(i=>{float angle=i*Mathf.PI*2/WaterPolygonGeometry.MaxPoints;return new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*100;}).ToArray();
            Require(WaterPolygonGeometry.TryBuildOutline(dense,true,16,out var denseOutline,out var denseTriangles,out _)&&denseOutline.Length==WaterPolygonGeometry.MaxOutlinePoints&&denseTriangles.Length==(denseOutline.Length-2)*3,"Maximum authored points and curve detail triangulate completely beyond the editing-point limit.");
            var closeEdges=CrossingControl;
            Require(WaterPolygonGeometry.TryTriangulate(closeEdges,out _,out _)&&!WaterPolygonGeometry.TryBuildOutline(closeEdges,true,6,out var refusedOutline,out var refusedTriangles,out var refusedMessage)&&refusedOutline.Length==0&&refusedTriangles.Length==0&&refusedMessage.StartsWith("Auto Smooth"),"Crossing curves are refused even when their control polygon is valid.");
            var scene=EditorSceneManager.NewPreviewScene();var selection=Selection.objects;Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();
            try
            {
                var go=new GameObject("Polygon checks");SceneManager.MoveGameObjectToScene(go,scene);var polygon=go.AddComponent<WaterPolygon>();
                Require(polygon.TrySetPoints(concave,out var message),message);var mesh=go.GetComponent<MeshFilter>().sharedMesh;
                Require(mesh&&mesh.vertices.All(v=>v.y==0)&&mesh.uv2.Length==0,"Generated mesh is flat and has no legacy shoreline/depth channel.");
                Require(go.GetComponent<WaterSurface>().IsValid&&go.GetComponent<WaterSurface>().GetRenderMesh(go.GetComponent<MeshRenderer>()),"Standalone water rendering accepts the polygon.");
                string before=JsonUtility.ToJson(polygon);Require(!polygon.TrySetPoints(new[]{Vector2.zero,Vector2.one},out _)&&JsonUtility.ToJson(polygon)==before&&go.GetComponent<MeshFilter>().sharedMesh==mesh,"Refused source edits preserve the exact previous shape and mesh.");
                Undo.RegisterCompleteObjectUndo(polygon,"Edit water outline");var expanded=concave.Select(v=>v*2).ToArray();Require(polygon.TrySetPoints(expanded,out _),"Valid replacement succeeds.");Undo.FlushUndoRecordObjects();
                Undo.PerformUndo();polygon.Rebuild();Require(polygon.Points.SequenceEqual(concave),"Undo restores authored points.");Undo.PerformRedo();polygon.Rebuild();Require(polygon.Points.SequenceEqual(expanded),"Redo restores edited points.");
                Undo.RegisterCompleteObjectUndo(polygon,"Smooth water edges");Require(polygon.TrySetSmoothing(true,6,out message),message);Undo.FlushUndoRecordObjects();
                var smoothMesh=go.GetComponent<MeshFilter>().sharedMesh;
                Require(polygon.Points.SequenceEqual(expanded)&&smoothMesh.vertexCount>expanded.Length&&polygon.Outline.Count==smoothMesh.vertexCount,"Smoothing adds render vertices without changing control points.");
                Require(smoothMesh.uv2.Length==0&&smoothMesh.vertices.All(v=>v.y==0),"Rounded water stays flat without a legacy shoreline/depth channel.");
                Require(go.GetComponent<WaterSurface>().GetRenderMesh(go.GetComponent<MeshRenderer>())==smoothMesh,"Surface queries use the curved mesh for rendering, grass and export.");
                string smoothedSource=JsonUtility.ToJson(polygon);var savedVertices=smoothMesh.vertices;
                foreach(int invalid in new[]{1,17})
                    Require(!polygon.TrySetSmoothing(true,invalid,out _)&&JsonUtility.ToJson(polygon)==smoothedSource&&go.GetComponent<MeshFilter>().sharedMesh==smoothMesh,"Invalid smoothing edits preserve source and mesh.");
                Undo.PerformUndo();polygon.Rebuild();Require(!polygon.SmoothEdges&&go.GetComponent<MeshFilter>().sharedMesh.vertexCount==expanded.Length,"Undo restores sharp geometry.");
                Undo.PerformRedo();polygon.Rebuild();Require(polygon.SmoothEdges&&go.GetComponent<MeshFilter>().sharedMesh.vertices.SequenceEqual(savedVertices),"Redo restores curved geometry.");
                Require(polygon.TrySetSmoothing(false,2,out _),"Smoothing can be disabled.");JsonUtility.FromJsonOverwrite(smoothedSource,polygon);polygon.Rebuild();
                Require(polygon.SmoothEdges&&polygon.SourceSpline.GetAutoSmoothTension(0)==SplineUtility.CatmullRomTension&&polygon.CurveSegments==6&&polygon.Points.SequenceEqual(expanded)&&go.GetComponent<MeshFilter>().sharedMesh.vertices.SequenceEqual(savedVertices),"Saved smoothing settings regenerate identical geometry.");
                var surface=go.GetComponent<WaterSurface>();
                Require(surface.IsSubmerged(new Vector3(2,-1,1))&&!surface.IsSubmerged(new Vector3(20,-1,20)),"Grass containment follows the native spline surface and excludes outside points.");
                Require(polygon.TrySetSmoothing(true,6,out _),"Auto Smooth succeeds on a supported outline.");string safeSource=JsonUtility.ToJson(polygon);var safeMesh=go.GetComponent<MeshFilter>().sharedMesh;
                Require(!polygon.TrySetPoints(closeEdges,out _)&&JsonUtility.ToJson(polygon)==safeSource&&go.GetComponent<MeshFilter>().sharedMesh==safeMesh,"Point edits that cross smoothed edges preserve the previous source and mesh.");
                Require(polygon.TrySetSmoothing(false,6,out _)&&polygon.TrySetPoints(closeEdges,out _),"The close-edge fixture remains editable without smoothing.");safeSource=JsonUtility.ToJson(polygon);safeMesh=go.GetComponent<MeshFilter>().sharedMesh;
                Require(!polygon.TrySetSmoothing(true,6,out _)&&JsonUtility.ToJson(polygon)==safeSource&&go.GetComponent<MeshFilter>().sharedMesh==safeMesh,"Unsafe smoothing settings preserve the previous source and mesh.");
                JsonUtility.FromJsonOverwrite(smoothedSource,polygon);polygon.Rebuild();
                go.transform.position=new Vector3(10,3,-8);Require(go.GetComponent<WaterSurface>().WorldLevel==3,"Transform position supplies the only water height.");
                polygon.enabled=false;Require(!go.GetComponent<MeshFilter>().sharedMesh,"Disable releases the private polygon mesh.");polygon.enabled=true;Require(go.GetComponent<MeshFilter>().sharedMesh,"Re-enable regenerates from the saved spline.");
                CheckMigration(scene,Require);
                int builds=polygon.MeshBuildCount;var update=typeof(WaterPolygon).GetMethod("Update",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
                for(int i=0;i<100;i++)update.Invoke(polygon,null);
                Require(polygon.MeshBuildCount==builds,"One hundred idle updates do not retessellate the water spline.");
                var reusable=go.GetComponent<MeshFilter>().sharedMesh;var knot=polygon.SourceSpline[0];knot.Position+=new Unity.Mathematics.float3(.1f,0,0);polygon.SourceSpline[0]=knot;update.Invoke(polygon,null);
                Require(polygon.MeshBuildCount==builds+1&&go.GetComponent<MeshFilter>().sharedMesh==reusable,"A native knot change updates once and reuses the owned mesh.");
            }
            finally{Undo.RevertAllDownToGroup(group);Selection.objects=selection;EditorSceneManager.ClosePreviewScene(scene);}
            result.passed=true;result.details="Sharp and Unity Auto Smooth outlines, one-time migration, single-source serialization, idle cache reuse, concavity, both windings, translated and collinear points, maximum subdivision budget, triangle coverage, invalid edit preservation, saved settings, Undo/Redo and private mesh lifecycle passed.";return result;
        }
        static readonly Vector2[] CrossingControl={new Vector2(3.33794641f,.296515942f),new Vector2(.153503463f,.202541128f),new Vector2(.4168072f,2.74704146f),new Vector2(-3.44381952f,5.66270876f),new Vector2(-4.224516f,.67763555f),new Vector2(-6.216288f,-4.02543449f),new Vector2(-.0350266732f,-.0772760957f),new Vector2(2.3688457f,-5.51812267f),new Vector2(1.187522f,-.6670832f)};
        static void CheckMigration(Scene scene,Action<bool,string> require)
        {
            var go=new GameObject("Legacy pond check");go.SetActive(false);SceneManager.MoveGameObjectToScene(go,scene);
            var polygon=go.AddComponent<WaterPolygon>();var surface=go.GetComponent<WaterSurface>();
            var profile=ScriptableObject.CreateInstance<WaterProfile>();surface.profile=profile;go.transform.position=new Vector3(23,4,-12);
            const string legacy="{\"legacyPoints\":[{\"x\":0,\"y\":0},{\"x\":4,\"y\":0},{\"x\":4,\"y\":4},{\"x\":0,\"y\":4}],\"legacySmoothEdges\":true,\"smoothness\":0.5,\"curveSegments\":6}";
            JsonUtility.FromJsonOverwrite(legacy,polygon);go.SetActive(true);
            require(polygon.SourceSpline.Closed&&polygon.SourceSpline.Count==4&&polygon.SmoothEdges,"A saved legacy point list becomes a closed Auto Smooth Unity spline.");
            require(polygon.Points.SequenceEqual(new[]{Vector2.zero,new Vector2(4,0),new Vector2(4,4),new Vector2(0,4)})&&polygon.SourceSpline.GetAutoSmoothTension(0)==SplineUtility.CatmullRomTension&&polygon.CurveSegments==6,"Migration preserves knot positions and simple smoothing/detail settings.");
            require(go.name=="Legacy pond check"&&go.transform.position==new Vector3(23,4,-12)&&surface.profile==profile,"Migration preserves pond name, height, position and profile.");
            var serialized=new SerializedObject(polygon);
            require(serialized.FindProperty("splineVersion").intValue==1&&serialized.FindProperty("legacyPoints").arraySize==0,"Migration clears the old source list and records its version.");
            var source=polygon.SourceSpline;polygon.Rebuild();require(ReferenceEquals(source,polygon.SourceSpline),"Rebuilding never repeats source migration.");
            string json=JsonUtility.ToJson(polygon);var points=polygon.Points.ToArray();var vertices=go.GetComponent<MeshFilter>().sharedMesh.vertices;
            var clone=new GameObject("Round trip spline");clone.SetActive(false);SceneManager.MoveGameObjectToScene(clone,scene);var restored=clone.AddComponent<WaterPolygon>();
            JsonUtility.FromJsonOverwrite(json,restored);clone.SetActive(true);
            require(restored.Points.SequenceEqual(points)&&clone.GetComponent<MeshFilter>().sharedMesh.vertices.SequenceEqual(vertices)&&restored.SmoothEdges,"The native spline regenerates identical geometry after serialization.");
            JsonUtility.FromJsonOverwrite("{\"splineVersion\":0,\"legacyPoints\":[{\"x\":0,\"y\":0},{\"x\":4,\"y\":0},{\"x\":4,\"y\":4},{\"x\":0,\"y\":4}],\"legacySmoothEdges\":false,\"smoothness\":0.5}",restored);restored.Rebuild();
            require(!restored.SmoothEdges&&restored.Outline.SequenceEqual(points),"Straight legacy ponds retain their exact polygon outline.");
            var fallback=new SerializedObject(restored);fallback.FindProperty("splineVersion").intValue=0;
            var legacyPoints=fallback.FindProperty("legacyPoints");legacyPoints.arraySize=CrossingControl.Length;
            for(int i=0;i<CrossingControl.Length;i++)legacyPoints.GetArrayElementAtIndex(i).vector2Value=CrossingControl[i];
            fallback.FindProperty("legacySmoothEdges").boolValue=true;fallback.ApplyModifiedPropertiesWithoutUndo();restored.Rebuild();
            require(!restored.SmoothEdges&&restored.Points.SequenceEqual(CrossingControl)&&restored.ValidationMessage==""&&restored.MigrationMessage!="","A legacy outline that crosses under Auto Smooth migrates to a valid Linear spline with feedback.");
            UnityEngine.Object.DestroyImmediate(clone);UnityEngine.Object.DestroyImmediate(go);UnityEngine.Object.DestroyImmediate(profile);
        }
        static double Cross(Vector2 a,Vector2 b)=>(double)a.x*b.y-(double)a.y*b.x;
        static bool Inside(IReadOnlyList<Vector2> polygon,Vector2 point)
        {
            bool inside=false;for(int i=0,j=polygon.Count-1;i<polygon.Count;j=i++)
            {var a=polygon[i];var b=polygon[j];if((a.y>point.y)!=(b.y>point.y)&&point.x<(b.x-a.x)*(point.y-a.y)/(b.y-a.y)+a.x)inside=!inside;}return inside;
        }
    }
}
