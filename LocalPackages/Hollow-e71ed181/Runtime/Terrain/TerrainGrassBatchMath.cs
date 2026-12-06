using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using UnityEngine;

namespace TerrainAuthoring
{
    /// <summary>Shared grass numerical work. Unity objects and accent selection stay on the caller thread.</summary>
    internal static class TerrainGrassBatchMath
    {
        // Complete small/large rebuild measurements favor serial Burst; parallel's small-case
        // scheduling cost outweighs its marginal large-case improvement. Keep explicit modes for checks.
        internal static TerrainExecutionMode ExecutionMode=TerrainExecutionMode.Automatic;
        // Bound temporary native memory independently of authored grass density and water-body count.
        const int NativeRootLimit=262144,NativeEdgeLimit=262144;
        struct Body {public Vector4 bounds;public float threshold;public int first,count;}
        struct Polygon {public int first,count;}
        struct Edge {public Vector2 start,direction;public float sign,tolerance;}
        sealed class Buffer<T>:IDisposable where T:unmanaged
        {
            internal NativeArray<T> array;readonly long bytes;
            internal Buffer(int count){array=new NativeArray<T>(count,Allocator.TempJob,NativeArrayOptions.UninitializedMemory);bytes=(long)count*UnsafeUtility.SizeOf<T>();TerrainPerformance.NativeAllocated(bytes);}
            public void Dispose(){if(!array.IsCreated)return;array.Dispose();TerrainPerformance.NativeReleased(bytes);}
        }
        internal static void Prepare(List<TerrainGrassInstance> grass,Matrix4x4 matrix,Vector3 offset,Vector3[] roots,Vector4[] normals)
            =>PrepareRange(grass,matrix,offset,0,grass.Count,roots,normals);
        internal static void PrepareRange(List<TerrainGrassInstance> grass,Matrix4x4 matrix,Vector3 offset,int first,int count,Vector3[] roots,Vector4[] normals)
        {
            if(count==0)return;
            // Keep the original managed Unity expression for roots. Burst/Mono matrix evaluation
            // can differ by one world-coordinate ULP, which exceeds the shoreline tolerance at512.
            // Cache this once; both visible matrices and filtering use these identical positions.
            for(int i=0;i<count;i++)roots[first+i]=matrix.MultiplyPoint3x4(grass[first+i].position+offset);
            if(ExecutionMode==TerrainExecutionMode.Managed||grass.Count>NativeRootLimit)
            {for(int i=0;i<count;i++)normals[first+i]=PrepareNormal(grass[first+i],matrix);return;}
            using var input=new Buffer<TerrainGrassInstance>(count);for(int i=0;i<count;i++)input.array[i]=grass[first+i];
            using var output=new Buffer<Vector4>(count);
            var job=new PrepareJob{input=input.array,output=output.array,matrix=matrix};
            JobHandle handle=default;bool scheduled=false;
            try
            {
                if(ExecutionMode==TerrainExecutionMode.Parallel){handle=job.Schedule(count,128);scheduled=true;handle.Complete();}else job.Run(count);
                for(int i=0;i<count;i++)normals[first+i]=output.array[i];
            }
            finally{if(scheduled)handle.Complete();}
        }
        internal static Vector4 PrepareNormal(TerrainGrassInstance g,Matrix4x4 matrix)
        {
            var face=Normalize(matrix.MultiplyVector(g.normal));var light=Normalize(matrix.MultiplyVector(g.shadingNormal.sqrMagnitude>.5f?g.shadingNormal:g.normal));
            return new Vector4(light.x,light.y,light.z,face.y);
        }
        // Match Unity Vector3.Normalize, including its near-zero cutoff.
        static Vector3 Normalize(Vector3 value){float magnitude=Mathf.Sqrt(value.x*value.x+value.y*value.y+value.z*value.z);return magnitude>1e-5f?value/magnitude:Vector3.zero;}
        [BurstCompile(CompileSynchronously=true,FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.High)]
        struct PrepareJob:IJobParallelFor
        {
            [ReadOnly] public NativeArray<TerrainGrassInstance> input;
            [WriteOnly] public NativeArray<Vector4> output;
            public Matrix4x4 matrix;
            public void Execute(int index){output[index]=PrepareNormal(input[index],matrix);}
        }
        internal static void Filter(List<WaterSurface> source,Vector3[] roots,List<int> visible)
        {
            visible.Clear();if(roots.Length==0)return;
            if(source.Count==0){for(int i=0;i<roots.Length;i++)visible.Add(i);return;}
            if(roots.Length>NativeRootLimit||source.Count>NativeEdgeLimit)
            {FilterManaged(source,roots,visible);return;}
            int edgeCount=0,polygonCount=0;
            foreach(var body in source)foreach(var polygon in body.AcceptedPolygons)
            {if(polygonCount==NativeEdgeLimit||polygon.vertices.Length>NativeEdgeLimit-edgeCount){FilterManaged(source,roots,visible);return;}edgeCount+=polygon.vertices.Length;polygonCount++;}
            using var bodies=new Buffer<Body>(source.Count);using var polygons=new Buffer<Polygon>(polygonCount);using var edges=new Buffer<Edge>(edgeCount);
            int polygonIndex=0,edgeIndex=0;
            for(int i=0;i<source.Count;i++)
            {
                var body=source[i];body.TryGetOccupancyBounds(out var bounds);
                bodies.array[i]=new Body{bounds=new Vector4(bounds.xMin,bounds.yMin,bounds.xMax,bounds.yMax),threshold=body.GrassCutoffLevel,first=polygonIndex,count=body.AcceptedPolygons.Count};
                foreach(var polygon in body.AcceptedPolygons)
                {
                    var vertices=polygon.vertices;polygons.array[polygonIndex++]=new Polygon{first=edgeIndex,count=vertices.Length};float sign=WaterSurface.SignedArea(vertices)>=0?1:-1;
                    for(int j=0;j<vertices.Length;j++){var start=WaterSurface.XZ(vertices[j]);var direction=WaterSurface.XZ(vertices[(j+1)%vertices.Length])-start;edges.array[edgeIndex++]=new Edge{start=start,direction=direction,sign=sign,tolerance=.00001f*direction.magnitude};}
                }
            }
            using var input=new Buffer<Vector3>(roots.Length);input.array.CopyFrom(roots);using var output=new Buffer<byte>(roots.Length);
            var job=new FilterJob{roots=input.array,bodies=bodies.array,polygons=polygons.array,edges=edges.array,visible=output.array};
            JobHandle handle=default;bool scheduled=false;
            try
            {
                if(ExecutionMode==TerrainExecutionMode.Managed){for(int i=0;i<roots.Length;i++)job.Execute(i);}
                else if(ExecutionMode==TerrainExecutionMode.Parallel){handle=job.Schedule(roots.Length,128);scheduled=true;handle.Complete();}else job.Run(roots.Length);
                for(int i=0;i<roots.Length;i++)if(output.array[i]!=0)visible.Add(i);
            }
            finally{if(scheduled)handle.Complete();}
        }
        static void FilterManaged(List<WaterSurface> bodies,Vector3[] roots,List<int> visible)
        {for(int i=0;i<roots.Length;i++)if(!TerrainWaterOccupancy.IsSubmerged(bodies,roots[i]))visible.Add(i);}
        [BurstCompile(CompileSynchronously=true,FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.High)]
        struct FilterJob:IJobParallelFor
        {
            [ReadOnly] public NativeArray<Vector3> roots;
            [ReadOnly] public NativeArray<Body> bodies;
            [ReadOnly] public NativeArray<Polygon> polygons;
            [ReadOnly] public NativeArray<Edge> edges;
            [WriteOnly] public NativeArray<byte> visible;
            public void Execute(int index)
            {
                var root=roots[index];visible[index]=1;
                if(!WaterPolygonGeometry.Finite(root.x)||!WaterPolygonGeometry.Finite(root.z))return;
                var point=new Vector2(root.x,root.z);
                for(int b=0;b<bodies.Length;b++)
                {
                    var body=bodies[b];var bounds=body.bounds;
                    if(!(root.y<body.threshold)||point.x<bounds.x-.00001f||point.x>bounds.z+.00001f||point.y<bounds.y-.00001f||point.y>bounds.w+.00001f)continue;
                    for(int p=body.first;p<body.first+body.count;p++)
                    {
                        var polygon=polygons[p];bool inside=polygon.count>=3;
                        for(int e=polygon.first;e<polygon.first+polygon.count&&inside;e++){var edge=edges[e];inside=!WaterSurface.OutsideEdge(edge.start,edge.direction,point,edge.sign,edge.tolerance);}
                        if(inside){visible[index]=0;return;}
                    }
                }
            }
        }
    }
}
