using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;

namespace TerrainAuthoring.Editor
{
    public static class TerrainScatterFoundationChecks
    {
        [Serializable] public sealed class Result { public bool passed; public int assertions; public string details; }
        public static Result Run()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Stop Play Mode before scatter checks.");
            for(int i=0;i<SceneManager.sceneCount;i++)if(SceneManager.GetSceneAt(i).isDirty)throw new InvalidOperationException("Save modified scenes before scatter checks.");
            var result=new Result();
            void Require(bool condition,string message){result.assertions++;if(!condition)throw new InvalidOperationException(message);}
            CheckMasks(Require);
            var scene=EditorSceneManager.NewPreviewScene();
            try
            {
                var go=new GameObject("Scatter foundation checks");go.SetActive(false);SceneManager.MoveGameObjectToScene(go,scene);
                var terrain=go.AddComponent<MeshTerrain>();terrain.samplesX=terrain.samplesZ=3;terrain.cellSize=Vector2.one;terrain.grassEnabled=false;terrain.collision=false;
                var owner=go.AddComponent<TerrainScatterOwner>();
                Require(owner.HasSupportedTransform(out _),"Identity terrain transform is supported.");
                go.transform.SetPositionAndRotation(new Vector3(5,8,-10),Quaternion.Euler(25,60,10));go.transform.localScale=Vector3.one*2;
                Require(owner.HasSupportedTransform(out _),"Translated, rotated and uniformly scaled terrain is supported.");
                go.transform.localScale=new Vector3(1,2,1);Require(!owner.HasSupportedTransform(out _),"Nonuniform scale is rejected.");
                go.transform.localScale=new Vector3(-1,1,1);Require(!owner.HasSupportedTransform(out _),"Negative effective scale is rejected.");
                go.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity);go.transform.localScale=Vector3.one;
                CheckGeometry(owner,Require);
                CheckSurface(terrain,Require);
                result.passed=true;
                result.details="Sparse-mask negative coordinates, bilinear sampling, clone isolation, serialization cache reset and coordinate limits; spline corridor/caps, loops, self-intersection and transformed knots; terrain-only topmost geometric floors without colliders, void/wall rejection, material blend classifications and emitted terrain shapes passed.";
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
            return result;
        }
        static void CheckMasks(Action<bool,string> require)
        {
            var mask=new TerrainScatterMask();
            mask.Paint(new Vector2(-8,-.5f),.51f,1,0,false);
            require(mask.Sample(new Vector2(-8,-.5f))==1,"Painting spans negative mask tile coordinates.");
            require(mask.Sample(new Vector2(-8.25f,-.5f))==1,"Bilinear sampling is continuous across negative tile boundaries.");
            require(mask.Sample(new Vector2(100,100))==0,"Unallocated mask tiles are zero.");
            require(mask.TryGetBounds(out var bounds)&&bounds.Contains(new Vector2(-8,-.5f)),"Nonzero samples contribute mask bounds.");
            var copy=mask.Clone();copy.Paint(new Vector2(-8,-.5f),1,1,0,true);
            require(mask.Sample(new Vector2(-8,-.5f))==1&&copy.Sample(new Vector2(-8,-.5f))==0,"Preview clones isolate edits from authored masks.");
            mask=new TerrainScatterMask();mask.Paint(new Vector2(1,1),.1f,1,0,false);
            require(mask.Sample(new Vector2(1,1))==1&&mask.Tiles.Count==1,"One-tile fixture builds its transient lookup.");
            var replacement=new TerrainScatterMask();replacement.Paint(new Vector2(16,16),.1f,1,0,false);
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(replacement),mask);
            require(mask.Tiles.Count==1&&mask.Sample(new Vector2(16,16))==1&&mask.Sample(new Vector2(1,1))==0,"Deserialization invalidates the lookup even when tile counts agree.");
            require(mask.Sample(new Vector2(float.MaxValue,0))==0,"Unrepresentable sample coordinates safely return zero.");
            bool failed=false;try{mask.Paint(new Vector2(float.MaxValue,0),1,1,0,false);}catch(ArgumentOutOfRangeException){failed=true;}
            require(failed,"Huge finite painting coordinates fail before integer loops or allocations.");
        }
        static void CheckGeometry(TerrainScatterOwner owner,Action<bool,string> require)
        {
            var go=new GameObject("Check region");go.transform.SetParent(owner.transform,false);
            var region=go.AddComponent<TerrainScatterRegion>();region.Owner=owner;region.Mode=TerrainScatterMode.Corridor;region.Width=4;
            var container=go.AddComponent<SplineContainer>();
            SetSpline(container,false,new Vector3(0,0,0),new Vector3(10,0,0));
            bool valid=TerrainScatterGeometry.TryCreate(region,out var geometry,out var error);require(valid,"A two-knot Unity spline forms a valid corridor: "+error);
            require(geometry.Sample(new Vector2(5,0))==1&&geometry.Sample(new Vector2(5,2.1f))==0,"Corridor width is full-width, without a center gap.");
            require(geometry.Sample(new Vector2(-1,0))==1&&geometry.Sample(new Vector2(-2.1f,0))==0,"Open corridors have round end caps.");
            region.EdgeFalloff=1;TerrainScatterGeometry.TryCreate(region,out geometry,out _);
            require(geometry.Sample(new Vector2(5,1.5f))>.45f&&geometry.Sample(new Vector2(5,1.5f))<.55f,"Corridor edge falloff is measured inward from its boundary.");
            region.Mode=TerrainScatterMode.FilledLoop;region.EdgeFalloff=0;
            SetSpline(container,true,new Vector3(0,0,0),new Vector3(10,0,0),new Vector3(10,0,10),new Vector3(0,0,10));
            require(TerrainScatterGeometry.TryCreate(region,out geometry,out error),"A closed square forms a filled loop: "+error);
            require(geometry.Sample(new Vector2(5,5))==1&&geometry.Sample(new Vector2(-1,5))==0,"Filled loops use their interior.");
            go.transform.localPosition=new Vector3(20,0,0);TerrainScatterGeometry.TryCreate(region,out geometry,out _);
            require(geometry.Sample(new Vector2(25,5))==1&&geometry.Sample(new Vector2(5,5))==0,"Region spline transforms convert into owner-local XZ.");go.transform.localPosition=Vector3.zero;
            SetSpline(container,true,new Vector3(0,0,0),new Vector3(4,0,4),new Vector3(0,0,4),new Vector3(4,0,0),new Vector3(5,0,5));
            require(!TerrainScatterGeometry.TryCreate(region,out _,out error)&&error!=null,"Self-intersecting filled loops fail validation.");
            SetSpline(container,false,new Vector3(0,0,0),new Vector3(4,0,0),new Vector3(4,0,4));
            require(!TerrainScatterGeometry.TryCreate(region,out _,out error),"Filled loops require a closed spline.");
            region.Mode=TerrainScatterMode.Corridor;SetSpline(container,false,Vector3.zero,new Vector3(.00001f,0,0));
            require(!TerrainScatterGeometry.TryCreate(region,out _,out error),"Consecutive nearly coincident knots are rejected.");
        }
        static void SetSpline(SplineContainer container,bool closed,params Vector3[] points)
        {
            var knots=new BezierKnot[points.Length];for(int i=0;i<points.Length;i++)knots[i]=new BezierKnot(points[i]);
            container.Spline=new Spline(knots,closed);container.Spline.SetTangentMode(TangentMode.Linear);
        }
        static void CheckSurface(MeshTerrain terrain,Action<bool,string> require)
        {
            var source=terrain.AddChunk(Vector2Int.zero);var cache=terrain.CreateWorkingCache("Scatter foundation checks");
            var mesh=new Mesh{name="Scatter check mesh",hideFlags=HideFlags.HideAndDontSave};
            cache.chunks.Add(new TerrainCachedChunk{coordinate=Vector2Int.zero,mesh=mesh,ownsMesh=true});
            foreach(TerrainBlend blend in Enum.GetValues(typeof(TerrainBlend)))
            {
                terrain.blendMode=blend;
                foreach(TerrainShape shape in Enum.GetValues(typeof(TerrainShape)))
                {
                    source.shape=shape;for(int i=0;i<source.heights.Length;i++){source.heights[i]=2;source.ground[i]=3;}
                    TerrainGeneration.Build(terrain,source,mesh);
                    var query=new TerrainScatterSurface(terrain);
                    require(query.TryProject(new Vector2(.3f,.4f),out var hit)&&Mathf.Abs(hit.Position.y-2)<.0001f&&hit.Normal.y>.999f&&hit.MaterialSlot==3,
                        "Generated "+shape+" / "+blend+" supports collider-free geometric floor/material queries.");
                    require(!query.TryProject(new Vector2(-.1f,.4f),out _),"Missing chunk support remains empty.");
                }
                Fixture(mesh,blend,new[]{1f,5f},new[]{2,4},new[]{true,false});
                var floor=new TerrainScatterSurface(terrain);
                require(floor.TryProject(new Vector2(.5f,.5f),out var hitFloor)&&hitFloor.Position.y==1&&hitFloor.MaterialSlot==2,
                    "Wall-classified geometry cannot cover the actual supporting floor for "+blend+".");
                Fixture(mesh,blend,new[]{1f,3f},new[]{2,15},new[]{true,true});
                require(!new TerrainScatterSurface(terrain).TryProject(new Vector2(.5f,.5f),out _),"A topmost void floor never uncovers lower support.");
            }
            // Smooth blends choose the dominant authored A/B/C weight, rather than grass eligibility or texture pixels.
            terrain.blendMode=TerrainBlend.SmoothedTriangles;
            require(TerrainScatterSurfaceClassification.MaterialSlot(terrain,Vector2.zero,Vector4.zero,Vector4.zero,new Vector4((2+7*16)/255f,9/15f,0,0),new Vector4(0,0,.1f,.7f),Vector4.zero)==7,
                "Smooth blend material filters select the dominant authored weight.");
            terrain.blendMode=TerrainBlend.CrispPatches;
            var flat=new Vector4((2+7*16)/255f,(9+2*16)/255f,0,0);
            require(TerrainScatterSurfaceClassification.MaterialSlot(terrain,Vector2.zero,Vector4.zero,Vector4.zero,flat,new Vector4(0,0,.9f,.1f),Vector4.zero)==7,
                "Crisp patch classification uses shared corner selection.");
        }
        static void Fixture(Mesh mesh,TerrainBlend mode,float[] heights,int[] slots,bool[] floors)
        {
            mesh.Clear();var vertices=new List<Vector3>();var colors=new List<Color>();var indices=new List<int>();
            var second=new List<Vector4>();var geometry=new List<Vector4>();var blend=new List<Vector4>();var masks=new List<Vector4>();
            for(int i=0;i<heights.Length;i++)
            {
                int first=vertices.Count;vertices.Add(new Vector3(0,heights[i],0));vertices.Add(new Vector3(0,heights[i],4));vertices.Add(new Vector3(4,heights[i],0));
                for(int j=0;j<3;j++)
                {
                    indices.Add(first+j);colors.Add(TerrainMaterialAssignment.Encode(slots[i],false));second.Add(TerrainMaterialAssignment.Encode(slots[i],true));
                    geometry.Add(new Vector4(floors[i]?1:0,0,0,0));masks.Add(new Vector4(0,0,slots[i],0));
                    blend.Add(mode==TerrainBlend.CrispPatches?new Vector4((slots[i]+slots[i]*16)/255f,(slots[i]+slots[i]*16)/255f,0,0):new Vector4((slots[i]+slots[i]*16)/255f,slots[i]/15f,1,0));
                }
            }
            mesh.SetVertices(vertices);mesh.SetColors(colors);mesh.SetUVs(2,second);mesh.SetUVs(3,geometry);mesh.SetUVs(4,blend);mesh.SetUVs(5,masks);mesh.SetTriangles(indices,0);mesh.RecalculateBounds();
        }
    }
}
