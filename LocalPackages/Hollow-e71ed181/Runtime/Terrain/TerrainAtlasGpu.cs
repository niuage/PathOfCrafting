using System;
using System.Collections;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;
namespace TerrainAuthoring
{
    public sealed class TerrainAtlasResult : IDisposable
    {
        public Mesh mesh;public Texture2D texture;public long residentBytes;
        internal RenderTexture renderTexture;
        public Texture SurfaceTexture=>renderTexture?renderTexture:texture;
        internal bool SurfaceValid=>renderTexture?renderTexture.IsCreated():texture;
        public bool IsGpuResident=>renderTexture;
        public bool Empty=>!mesh;
        public void Dispose()
        {
            DisposeObject(mesh);DisposeObject(texture);
            if(renderTexture){renderTexture.Release();DisposeObject(renderTexture);}
            mesh=null;texture=null;renderTexture=null;
        }
        internal static void DisposeObject(UnityEngine.Object value){if(!value)return;if(Application.isPlaying)UnityEngine.Object.Destroy(value);else UnityEngine.Object.DestroyImmediate(value);}
    }
    public readonly struct TerrainAtlasEstimate
    {
        public readonly int triangles,columns,size;
        public readonly long residentBytes,peakBytes;
        public TerrainAtlasEstimate(int triangles,int columns,int size,long resident,long peak){this.triangles=triangles;this.columns=columns;this.size=size;residentBytes=resident;peakBytes=peak;}
    }
    public static class TerrainAtlasGpu
    {
        [StructLayout(LayoutKind.Sequential)]
        struct RasterVertex
        {
            public Vector3 position,normal;
            public Color color;
            public Vector4 uv0,uv1,uv2,uv3,uv4,uv5;
            public Vector3 source;
        }
        static readonly VertexAttributeDescriptor[] RasterLayout={
            new VertexAttributeDescriptor(VertexAttribute.Position,VertexAttributeFormat.Float32,3),
            new VertexAttributeDescriptor(VertexAttribute.Normal,VertexAttributeFormat.Float32,3),
            new VertexAttributeDescriptor(VertexAttribute.Color,VertexAttributeFormat.Float32,4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0,VertexAttributeFormat.Float32,4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord1,VertexAttributeFormat.Float32,4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord2,VertexAttributeFormat.Float32,4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord3,VertexAttributeFormat.Float32,4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord4,VertexAttributeFormat.Float32,4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord5,VertexAttributeFormat.Float32,4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord6,VertexAttributeFormat.Float32,3)};
        public static int ActiveBakes {get;private set;}
        public static int MaximumActiveBakes {get;private set;}
        public static TerrainAtlasEstimate Estimate(Mesh source,int polygonResolution)=>Estimate(source,polygonResolution,false);
        internal static TerrainAtlasEstimate Estimate(Mesh source,int polygonResolution,bool gpuResident)
        {
            if(!source)throw new ArgumentException("A source mesh is required.");
            if(polygonResolution<1)throw new ArgumentOutOfRangeException(nameof(polygonResolution),"Polygon resolution must be at least 1.");
            long count=source.subMeshCount==0?0:(long)source.GetIndexCount(0)/3;if(count==0)return new TerrainAtlasEstimate(0,0,0,0,0);
            long columns=(long)Math.Ceiling(Math.Sqrt(count)),pitch=(long)polygonResolution+4,required=columns*pitch;
            if(required>SystemInfo.maxTextureSize)throw new InvalidOperationException($"Atlas needs at least {required} pixels per side; this device supports {SystemInfo.maxTextureSize}. Use smaller chunks or a lower polygon resolution.");
            int size=Mathf.NextPowerOfTwo((int)required);if(size>SystemInfo.maxTextureSize)throw new InvalidOperationException($"Atlas dimension {size} exceeds this device's {SystemInfo.maxTextureSize}-pixel texture limit.");
            long mesh=2*((long)source.vertexCount*32+count*3*4),resident=(long)size*size*(gpuResident?4:8)+mesh;
            // Includes readable CPU pixels, GPU pixels (one mip), output mesh CPU/GPU,
            // temporary render target, raster mesh and managed construction buffers.
            long peak=resident+(gpuResident?0:(long)size*size*4)+count*30*608+(long)source.vertexCount*248;
            return new TerrainAtlasEstimate((int)count,(int)columns,size,resident,peak);
        }
        public static TerrainAtlasResult Bake(MeshTerrain t,TerrainCachedChunk chunk,int polygonResolution,long memoryBudgetBytes=0,long otherResidentBytes=0,Func<int,int,bool> cancel=null,bool includePaths=false)
            =>Bake(t,chunk,polygonResolution,memoryBudgetBytes,otherResidentBytes,cancel,includePaths,false);
        internal static TerrainAtlasResult BakeRuntime(MeshTerrain t,TerrainCachedChunk chunk,int resolution,long budget,long resident)
            =>Bake(t,chunk,resolution,budget,resident,null,false,true);
        sealed class Buffer<T> : IDisposable where T:unmanaged
        {
            internal NativeArray<T> array;
            readonly long bytes;
            internal Buffer(int count,bool clear=false)
            {
                array=new NativeArray<T>(count,Allocator.Persistent,clear?NativeArrayOptions.ClearMemory:NativeArrayOptions.UninitializedMemory);
                bytes=(long)count*UnsafeUtility.SizeOf<T>();TerrainPerformance.NativeAllocated(bytes);
            }
            public void Dispose(){if(!array.IsCreated)return;array.Dispose();TerrainPerformance.NativeReleased(bytes);}
        }
        sealed class Snapshot : IDisposable
        {
            internal Buffer<Vector3> positions,normals;
            internal Buffer<Color> colors;
            internal Buffer<int> indices;
            internal readonly Buffer<Vector4>[] uv=new Buffer<Vector4>[6];
            internal Snapshot(Mesh source,int indexCount)
            {
                try
                {
                    int count=source.vertexCount;
                    positions=new Buffer<Vector3>(count);normals=new Buffer<Vector3>(count);colors=new Buffer<Color>(count);indices=new Buffer<int>(indexCount);
                    using var read=Mesh.AcquireReadOnlyMeshData(source);var data=read[0];
                    data.GetVertices(positions.array);data.GetNormals(normals.array);data.GetColors(colors.array);data.GetIndices(indices.array,0);
                    for(int channel=0;channel<6;channel++){uv[channel]=new Buffer<Vector4>(count);data.GetUVs(channel,uv[channel].array);}
                }
                catch{Dispose();throw;}
            }
            public void Dispose(){foreach(var channel in uv)channel?.Dispose();indices?.Dispose();colors?.Dispose();normals?.Dispose();positions?.Dispose();}
        }
        internal sealed class Operation : IDisposable
        {
            readonly TerrainAtlasResult result=new TerrainAtlasResult();
            IEnumerator steps;
            bool complete,taken;
            internal Operation(MeshTerrain terrain,TerrainCachedChunk chunk,int resolution,long budget,long resident,Func<int,int,bool> cancel,bool paths,bool gpu)
            {steps=BakeSteps(terrain,chunk,resolution,budget,resident,cancel,paths,gpu,result);}
            internal string Stage=>steps?.Current as string??"Atlas setup";
            internal bool MoveNext()
            {
                if(complete)return false;
                try{if(steps.MoveNext())return true;complete=true;return false;}
                catch{Dispose();throw;}
            }
            internal TerrainAtlasResult TakeResult()
            {if(!complete)throw new InvalidOperationException("Atlas preparation has not completed.");taken=true;return result;}
            public void Dispose(){(steps as IDisposable)?.Dispose();steps=null;complete=true;if(!taken)result.Dispose();}
        }
        internal static Operation BeginRuntimeBake(MeshTerrain terrain,TerrainCachedChunk chunk,int resolution,long budget,long resident)
            =>new Operation(terrain,chunk,resolution,budget,resident,null,false,true);
        static TerrainAtlasResult Bake(MeshTerrain t,TerrainCachedChunk chunk,int polygonResolution,long memoryBudgetBytes,long otherResidentBytes,Func<int,int,bool> cancel,bool includePaths,bool gpuResident)
        {
            using var operation=new Operation(t,chunk,polygonResolution,memoryBudgetBytes,otherResidentBytes,cancel,includePaths,gpuResident);
            while(operation.MoveNext()){}
            return operation.TakeResult();
        }
        static IEnumerator BakeSteps(MeshTerrain t,TerrainCachedChunk chunk,int polygonResolution,long memoryBudgetBytes,long otherResidentBytes,Func<int,int,bool> cancel,bool includePaths,bool gpuResident,TerrainAtlasResult result)
        {
            if(memoryBudgetBytes<0||otherResidentBytes<0)throw new ArgumentOutOfRangeException(nameof(memoryBudgetBytes),"Atlas memory budgets cannot be negative.");
            var source=chunk.mesh;var estimate=Estimate(source,polygonResolution,gpuResident);if(estimate.triangles==0)yield break;
            if(memoryBudgetBytes>0&&estimate.peakBytes+otherResidentBytes>memoryBudgetBytes)throw new InvalidOperationException($"Atlas needs an estimated {(estimate.peakBytes+otherResidentBytes)/1048576.0:0.0} MB of CPU/GPU memory; the budget is {memoryBudgetBytes/1048576.0:0.0} MB. Increase the budget, use smaller chunks, or lower polygon resolution.");
            if(!t.palette||!t.palette.terrainMaterial)throw new InvalidOperationException("Assign and build a terrain palette before baking.");
            var shader=TerrainRenderingResources.Load().atlasShader;if(!shader.isSupported)throw new NotSupportedException("The terrain atlas shader is unsupported on this graphics device.");
            if(!source.HasVertexAttribute(VertexAttribute.Normal)||!source.HasVertexAttribute(VertexAttribute.Color))throw new InvalidOperationException("Source mesh lacks terrain material attributes. Regenerate the source chunk before baking.");
            for(int channel=0;channel<6;channel++)if(!source.HasVertexAttribute((VertexAttribute)((int)VertexAttribute.TexCoord0+channel)))throw new InvalidOperationException("Source mesh lacks terrain material attributes. Regenerate the source chunk before baking.");
            using var snapshot=new Snapshot(source,estimate.triangles*3);
            var original=snapshot.positions.array;var indices=snapshot.indices.array;
            var originalColors=snapshot.colors.array;var originalNormals=snapshot.normals.array;
            int triangles=estimate.triangles,tile=polygonResolution,pitch=tile+4,columns=estimate.columns,size=estimate.size;
            int rasterVertices=checked(triangles*30);
            using var outputUV=new Buffer<Vector2>(original.Length,true);var bakedUV=outputUV.array;int rasterAt=0;
            NativeArray<RasterVertex> vertices=default;NativeArray<int> rasterIndices=default;
            long vertexBytes=(long)rasterVertices*UnsafeUtility.SizeOf<RasterVertex>(),indexBytes=(long)rasterVertices*sizeof(int);
            void Add(Vector2 uv,int vertex)
            {
                vertices[rasterAt]=new RasterVertex{position=new Vector3(uv.x/size*2-1,uv.y/size*2-1,0),normal=originalNormals[vertex],color=originalColors[vertex],
                    uv0=snapshot.uv[0].array[vertex],uv1=snapshot.uv[1].array[vertex],uv2=snapshot.uv[2].array[vertex],uv3=snapshot.uv[3].array[vertex],uv4=snapshot.uv[4].array[vertex],uv5=snapshot.uv[5].array[vertex],source=original[vertex]};
                rasterIndices[rasterAt]=rasterAt;rasterAt++;
            }
            void Triangle(Vector2 a,int ia,Vector2 b,int ib,Vector2 c,int ic){Add(a,ia);Add(b,ib);Add(c,ic);}
            Mesh baking=null;Material material=null;RenderTexture rt=null;CommandBuffer command=null;
            ActiveBakes++;MaximumActiveBakes=Math.Max(MaximumActiveBakes,ActiveBakes);
            try
            {
                // Persistent staging has an explicit operation lifetime and may span frames.
                // Avoid large managed raster arrays and repeated mesh layout repacking.
                vertices=new NativeArray<RasterVertex>(rasterVertices,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);TerrainPerformance.NativeAllocated(vertexBytes);
                rasterIndices=new NativeArray<int>(rasterVertices,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);TerrainPerformance.NativeAllocated(indexBytes);
                yield return "Atlas allocate workspace";
                var uv=new Vector2[3];var v=new int[3];
                for(int n=0;n<triangles;n++)
                {
                    if(n>0&&n%128==0)yield return "Atlas raster geometry";
                    if(n%256==0&&cancel!=null&&cancel(n,triangles))throw new OperationCanceledException();
                    var origin=new Vector2((n%columns)*pitch+2,(n/columns)*pitch+2);
                    uv[0]=origin;uv[1]=origin+new Vector2(tile,0);uv[2]=origin+new Vector2(0,tile);v[0]=indices[n*3];v[1]=indices[n*3+1];v[2]=indices[n*3+2];
                    Triangle(uv[0],v[0],uv[1],v[1],uv[2],v[2]);
                    for(int j=0;j<3;j++)
                    {
                        int next=(j+1)%3,previous=(j+2)%3;Vector2 d=(uv[next]-uv[j]).normalized,dp=(uv[j]-uv[previous]).normalized;
                        Vector2 outward=new Vector2(d.y,-d.x)*2,previousOut=new Vector2(dp.y,-dp.x)*2;
                        Triangle(uv[j],v[j],uv[next],v[next],uv[next]+outward,v[next]);
                        Triangle(uv[j],v[j],uv[next]+outward,v[next],uv[j]+outward,v[j]);
                        Triangle(uv[j],v[j],uv[j]+outward,v[j],uv[j]+previousOut,v[j]);
                        bakedUV[v[j]]=uv[j]/size;
                    }
                }
                yield return "Atlas raster geometry";
                baking=new Mesh {name="Atlas bake geometry",hideFlags=HideFlags.HideAndDontSave};
                var flags=MeshUpdateFlags.DontRecalculateBounds|MeshUpdateFlags.DontValidateIndices;
                baking.SetVertexBufferParams(rasterVertices,RasterLayout);
                yield return "Atlas vertex buffer allocation";
                for(int first=0;first<rasterVertices;first+=4096)
                {
                    int length=Mathf.Min(4096,rasterVertices-first);
                    baking.SetVertexBufferData(vertices,first,first,length,0,flags);
                    yield return "Atlas vertex buffer upload";
                }
                baking.SetIndexBufferParams(rasterVertices,IndexFormat.UInt32);baking.SetIndexBufferData(rasterIndices,0,0,rasterVertices,flags);baking.subMeshCount=1;
                var rasterBounds=new Bounds(Vector3.zero,new Vector3(2,2,1));
                baking.SetSubMesh(0,new SubMeshDescriptor(0,rasterVertices){bounds=rasterBounds,vertexCount=rasterVertices},flags);baking.bounds=rasterBounds;
                yield return "Atlas index buffer upload";
                rasterIndices.Dispose();TerrainPerformance.NativeReleased(indexBytes);
                vertices.Dispose();TerrainPerformance.NativeReleased(vertexBytes);
                yield return "Atlas staging release";
                material=new Material(shader){hideFlags=HideFlags.HideAndDontSave};material.CopyPropertiesFromMaterial(t.palette.terrainMaterial);
                var properties=new MaterialPropertyBlock();t.ApplySurfaceProperties(properties);properties.SetMatrix("_TerrainLocalToWorld",t.transform.localToWorldMatrix);properties.SetVector("_ChunkOffset",new Vector4(chunk.coordinate.x*t.Stride.x*t.cellSize.x,0,chunk.coordinate.y*t.Stride.y*t.cellSize.y,0));properties.SetVector("_CellSize",new Vector4(t.cellSize.x,t.cellSize.y,0,0));
                if(includePaths)TerrainPathRenderer.Apply(t,chunk.coordinate,properties);
#if UNITY_EDITOR
                if(gpuResident)t.ApplyEditorSurfacePreview(properties);
#endif
                if(gpuResident)
                {
                    result.renderTexture=new RenderTexture(size,size,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB)
                    {name="Terrain runtime atlas",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.HideAndDontSave};
                    if(!result.renderTexture.Create())throw new InvalidOperationException("The runtime atlas render texture could not be created.");
                    rt=result.renderTexture;
                }
                else rt=RenderTexture.GetTemporary(size,size,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
                command=new CommandBuffer {name="Terrain albedo atlas"};command.SetRenderTarget(rt);command.ClearRenderTarget(false,true,Color.clear);command.DrawMesh(baking,Matrix4x4.identity,material,0,0,properties);Graphics.ExecuteCommandBuffer(command);
                // Runtime sampling stays on the GPU. Only file export needs readable pixels.
                if(!gpuResident)
                {
                    var previous=RenderTexture.active;
                    try
                    {
                        RenderTexture.active=rt;result.texture=new Texture2D(size,size,TextureFormat.RGBA32,false,false){name="Terrain atlas",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.HideAndDontSave};result.texture.ReadPixels(new Rect(0,0,size,size),0,0);result.texture.Apply();
                    }
                    finally{RenderTexture.active=previous;}
                }
                yield return "Atlas GPU raster submission";
                result.mesh=new Mesh{name=source.name+" Baked",indexFormat=source.indexFormat,hideFlags=HideFlags.HideAndDontSave};
                result.mesh.SetVertices(original);yield return "Atlas output positions";
                result.mesh.SetNormals(originalNormals);yield return "Atlas output normals";
                result.mesh.SetUVs(0,bakedUV);yield return "Atlas output UVs";
                result.mesh.SetIndices(indices,MeshTopology.Triangles,0);result.mesh.RecalculateBounds();result.residentBytes=estimate.residentBytes;
                yield return "Atlas output indices";
            }
            finally
            {
                command?.Dispose();if(rt&&!gpuResident)RenderTexture.ReleaseTemporary(rt);TerrainAtlasResult.DisposeObject(material);TerrainAtlasResult.DisposeObject(baking);
                if(rasterIndices.IsCreated){rasterIndices.Dispose();TerrainPerformance.NativeReleased(indexBytes);}
                if(vertices.IsCreated){vertices.Dispose();TerrainPerformance.NativeReleased(vertexBytes);}
                ActiveBakes--;
            }
        }
    }
}
