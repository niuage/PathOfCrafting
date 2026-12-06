using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace TerrainAuthoring
{
    /// <summary>Numerical path work. Unity objects, spline sampling and texture upload stay on the caller thread.</summary>
    internal static class TerrainPathRasterizer
    {
        internal static TerrainExecutionMode ExecutionMode=TerrainExecutionMode.Automatic;
        static bool Parallel(int count,int threshold)=>ExecutionMode==TerrainExecutionMode.Parallel||ExecutionMode==TerrainExecutionMode.Automatic&&count>=threshold;
        internal static float EdgeOffset(Vector2 point,float amount,float size)
            =>amount==0?0:noise.snoise(new float2(point.x,point.y)/size)*amount;
        internal static float GrassThreshold(Vector3 root)
        {
            uint x=unchecked((uint)Mathf.RoundToInt(root.x*1024)),z=unchecked((uint)Mathf.RoundToInt(root.z*1024));
            uint h=unchecked(x*73856093u^z*19349663u);h^=h>>16;h=unchecked(h*2246822519u);h^=h>>13;
            return (h&0xFFFFFF)/16777216f;
        }
        struct Path
        {
            public Rect bounds;
            public float radius,softness,border,noise,size;
            public int firstSegment,firstNode,nodeCount;
        }
        sealed class Buffer<T>:IDisposable where T:unmanaged
        {
            internal NativeArray<T> array;readonly long bytes;
            internal Buffer(int count)
            {
                array=new NativeArray<T>(count,Allocator.TempJob,NativeArrayOptions.UninitializedMemory);
                bytes=(long)count*UnsafeUtility.SizeOf<T>();TerrainPerformance.NativeAllocated(bytes);
            }
            public void Dispose(){if(!array.IsCreated)return;array.Dispose();TerrainPerformance.NativeReleased(bytes);}
        }
        sealed class Snapshot:IDisposable
        {
            internal Buffer<Path> paths;
            internal Buffer<TerrainPath.Segment> segments;
            internal Buffer<TerrainPath.Node> nodes;
            internal Snapshot(List<TerrainPath> source)
            {
                try
                {
                    int segmentCount=0,nodeCount=0;
                    foreach(var path in source){segmentCount=checked(segmentCount+path.Segments.Count);nodeCount=checked(nodeCount+path.Nodes.Count);}
                    paths=new Buffer<Path>(source.Count);segments=new Buffer<TerrainPath.Segment>(segmentCount);nodes=new Buffer<TerrainPath.Node>(nodeCount);
                    int segment=0,node=0;
                    for(int i=0;i<source.Count;i++)
                    {
                        var p=source[i];
                        paths.array[i]=new Path{bounds=p.WorldBounds,radius=p.width*.5f,softness=p.edgeSoftness,border=p.grassBorder,noise=p.edgeNoise,size=p.edgeNoiseSize,
                            firstSegment=segment,firstNode=node,nodeCount=p.Nodes.Count};
                        foreach(var value in p.Segments)segments.array[segment++]=value;
                        foreach(var value in p.Nodes)nodes.array[node++]=value;
                    }
                }
                catch{Dispose();throw;}
            }
            public void Dispose(){nodes?.Dispose();segments?.Dispose();paths?.Dispose();}
        }
        static float SignedDistance(Path path,NativeArray<TerrainPath.Segment> segments,NativeArray<TerrainPath.Node> nodes,Vector2 point,bool grass=false,float padding=0)
        {
            if(!TerrainPath.Contains(path.bounds,point,padding))return float.PositiveInfinity;
            float nearest=float.PositiveInfinity;
            // Preorder nodes carry an escape index. The jobs need no recursion or per-query stack.
            for(int index=path.firstNode;index<path.firstNode+path.nodeCount;)
            {
                var node=nodes[index];
                if(!TerrainPath.Contains(node.bounds,point,padding)){index=path.firstNode+node.end;continue;}
                index++;
                for(int s=node.start;s<node.start+node.count;s++)
                {
                    var segment=segments[path.firstSegment+s];if(!TerrainPath.Contains(segment.bounds,point,padding))continue;
                    float t=Mathf.Clamp01(Vector2.Dot(point-segment.a,segment.direction)*segment.inverseLengthSquared);
                    nearest=Mathf.Min(nearest,(point-segment.a-segment.direction*t).sqrMagnitude);
                }
            }
            float radius=Mathf.Max(0,path.radius+EdgeOffset(point,path.noise,path.size)+(grass?path.border:0));
            return Mathf.Sqrt(nearest)-radius;
        }
        static float Coverage(Path path,NativeArray<TerrainPath.Segment> segments,NativeArray<TerrainPath.Node> nodes,Vector2 point,bool grass=false)
        {
            float distance=SignedDistance(path,segments,nodes,point,grass);
            if(distance<=0)return 1;
            return path.softness<=0?0:1-Mathf.SmoothStep(0,1,Mathf.Clamp01(distance/path.softness));
        }
        internal static float FieldPadding(int nx,int nz,Vector2 size,Matrix4x4 matrix)
            =>2*Mathf.Max(matrix.MultiplyVector(new Vector3(size.x/(nx-1),0,0)).magnitude,matrix.MultiplyVector(new Vector3(0,0,size.y/(nz-1))).magnitude);
        internal static void Build(List<TerrainPath> paths,int nx,int nz,Vector2 minimum,Vector2 size,Matrix4x4 matrix,Texture2DArray texture)
        {
            using var source=new Snapshot(paths);
            int pixels=checked(nx*nz);
            using var output=new Buffer<half>(checked(pixels*paths.Count));
            // A halo keeps neighboring field samples finite on both sides of a hard edge.
            float padding=FieldPadding(nx,nz,size,matrix);
            var job=new DistanceJob{paths=source.paths.array,segments=source.segments.array,nodes=source.nodes.array,
                output=output.array,nx=nx,nz=nz,minimum=minimum,size=size,matrix=matrix,padding=padding};
            JobHandle handle=default;bool scheduled=false;
            try
            {
                int rows=checked(nz*paths.Count);
                if(ExecutionMode==TerrainExecutionMode.Managed){for(int row=0;row<rows;row++)job.Execute(row);}
                else if(Parallel(pixels*paths.Count,4096)){handle=job.Schedule(rows,1);scheduled=true;handle.Complete();}
                else job.Run(rows);
                for(int layer=0;layer<paths.Count;layer++)texture.SetPixelData(output.array.GetSubArray(layer*pixels,pixels),0,layer);
            }
            finally{if(scheduled)handle.Complete();}
        }
        [BurstCompile(CompileSynchronously=true,FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.High)]
        struct DistanceJob:IJobParallelFor
        {
            [ReadOnly] public NativeArray<Path> paths;
            [ReadOnly] public NativeArray<TerrainPath.Segment> segments;
            [ReadOnly] public NativeArray<TerrainPath.Node> nodes;
            [NativeDisableParallelForRestriction] public NativeArray<half> output;
            public int nx,nz;public float padding;public Vector2 minimum,size;public Matrix4x4 matrix;
            public void Execute(int row)
            {
                int layer=row/nz,z=row%nz;var path=paths[layer];
                for(int x=0;x<nx;x++)
                {
                    var local=new Vector3(minimum.x+size.x*x/(nx-1),0,minimum.y+size.y*z/(nz-1));
                    var world=matrix.MultiplyPoint3x4(local);var point=new Vector2(world.x,world.z);
                    // Keep distance, not pre-thresholded coverage: interpolation can locate the
                    // zero crossing between texels without imposing a world-space blend width.
                    float distance=SignedDistance(path,segments,nodes,point,false,padding);
                    output[layer*nx*nz+z*nx+x]=(half)Mathf.Clamp(distance,-padding,path.softness+padding);
                }
            }
        }
        internal static void FilterGrass(List<TerrainPath> paths,Vector3[] roots,List<int> visible)
        {
            if(paths.Count==0||visible.Count==0)return;
            // Match the existing grass numerical pipeline's temporary-root memory budget.
            if(visible.Count>262144)
            {
                int kept=0;for(int i=0;i<visible.Count;i++)if(!TerrainPath.ClearsGrass(paths,roots[visible[i]]))visible[kept++]=visible[i];
                if(kept<visible.Count)visible.RemoveRange(kept,visible.Count-kept);return;
            }
            using var source=new Snapshot(paths);
            using var input=new Buffer<Vector3>(visible.Count);using var output=new Buffer<byte>(visible.Count);
            for(int i=0;i<visible.Count;i++)input.array[i]=roots[visible[i]];
            var job=new GrassJob{paths=source.paths.array,segments=source.segments.array,nodes=source.nodes.array,roots=input.array,keep=output.array};
            JobHandle handle=default;bool scheduled=false;
            try
            {
                if(ExecutionMode==TerrainExecutionMode.Managed){for(int i=0;i<visible.Count;i++)job.Execute(i);}
                else if(Parallel(visible.Count,8192)){handle=job.Schedule(visible.Count,128);scheduled=true;handle.Complete();}else job.Run(visible.Count);
                int kept=0;for(int i=0;i<visible.Count;i++)if(output.array[i]!=0)visible[kept++]=visible[i];
                if(kept<visible.Count)visible.RemoveRange(kept,visible.Count-kept);
            }
            finally{if(scheduled)handle.Complete();}
        }
        [BurstCompile(CompileSynchronously=true,FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.High)]
        struct GrassJob:IJobParallelFor
        {
            [ReadOnly] public NativeArray<Path> paths;
            [ReadOnly] public NativeArray<TerrainPath.Segment> segments;
            [ReadOnly] public NativeArray<TerrainPath.Node> nodes;
            [ReadOnly] public NativeArray<Vector3> roots;
            [WriteOnly] public NativeArray<byte> keep;
            public void Execute(int index)
            {
                var root=roots[index];var point=new Vector2(root.x,root.z);float threshold=GrassThreshold(root);keep[index]=1;
                for(int i=0;i<paths.Length;i++)if(Coverage(paths[i],segments,nodes,point,true)>threshold){keep[index]=0;return;}
            }
        }
    }
}
