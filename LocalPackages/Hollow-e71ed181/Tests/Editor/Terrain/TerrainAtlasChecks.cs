using System;
using UnityEditor;
using UnityEngine;
namespace TerrainAuthoring.Editor
{
    internal static class TerrainAtlasChecks
    {
        public static void Run()
        {
            var terrain=new GameObject("Atlas defaults").AddComponent<MeshTerrain>();var empty=new Mesh();TerrainAtlasResult result=null;Material template=null,clone=null;
            try
            {
                TerrainValidation.Require(terrain.runtimeAtlasEnabled&&terrain.atlasPolygonResolution==32&&terrain.atlasMemoryBudgetMB==0,"Native runtime baking defaults");
                var resources=TerrainRenderingResources.Load();TerrainValidation.Require(resources.atlasShader&&resources.bakedShader&&!ShaderUtil.ShaderHasError(resources.atlasShader)&&!ShaderUtil.ShaderHasError(resources.bakedShader),"Bundled atlas/baked shaders compile");
                var estimate=TerrainAtlasGpu.Estimate(empty,32);TerrainValidation.Require(estimate.size==0&&estimate.peakBytes==0,"Empty atlas preflight");
                result=TerrainAtlasGpu.Bake(terrain,new TerrainCachedChunk{mesh=empty},32);TerrainValidation.Require(result.Empty&&!result.texture,"Empty atlas skips even without palette");result.Dispose();result=null;
                bool rejected=false;try{TerrainAtlasGpu.Estimate(empty,0);}catch(ArgumentOutOfRangeException){rejected=true;}TerrainValidation.Require(rejected,"Invalid resolution rejected");
                template=new Material(resources.bakedShader);int crc=template.ComputeCRC();clone=TerrainBakedMaterial.Create(terrain,Texture2D.whiteTexture,template);
                TerrainValidation.Require(clone!=template&&template.ComputeCRC()==crc&&clone.GetTexture("_BaseMap")==Texture2D.whiteTexture&&clone.GetFloat("_Cutoff")==.5f,"Shared runtime/export baked material clone");
                terrain.samplesX=terrain.samplesZ=3;terrain.grassEnabled=false;terrain.collision=false;terrain.palette=TerrainPaletteBuilder.DefaultPalette();terrain.AddChunk(Vector2Int.zero);terrain.RebuildAll();
                estimate=TerrainAtlasGpu.Estimate(terrain.Cache.chunks[0].mesh,32);TerrainValidation.Require(estimate.peakBytes>estimate.residentBytes&&estimate.residentBytes>estimate.size*estimate.size*4L,"CPU/GPU readable pixels and mesh included in memory estimate");
                rejected=false;try{TerrainAtlasGpu.Bake(terrain,terrain.Cache.chunks[0],32,1);}catch(InvalidOperationException error){rejected=error.Message.Contains("budget");}TerrainValidation.Require(rejected&&TerrainAtlasGpu.ActiveBakes==0,"Budget fails before GPU allocation");
                rejected=false;try{TerrainAtlasGpu.Bake(terrain,terrain.Cache.chunks[0],32,0,0,(done,total)=>true);}catch(OperationCanceledException){rejected=true;}TerrainValidation.Require(rejected&&TerrainAtlasGpu.ActiveBakes==0,"Cancelled export releases transient state");
                CheckRuntimeAtlas(terrain);
            }
            finally{result?.Dispose();UnityEngine.Object.DestroyImmediate(empty);if(clone)UnityEngine.Object.DestroyImmediate(clone);if(template)UnityEngine.Object.DestroyImmediate(template);UnityEngine.Object.DestroyImmediate(terrain.gameObject);}
        }
        static TerrainAtlasResult CompleteIncremental(MeshTerrain terrain,TerrainCachedChunk chunk,long budget)
        {
            long baseline=TerrainAtlasGpu.ActiveBakes,native=TerrainPerformance.NativeBytes;
            using(var cancelled=TerrainAtlasGpu.BeginRuntimeBake(terrain,chunk,8,budget,0))
            {
                TerrainValidation.Require(cancelled.MoveNext()&&TerrainAtlasGpu.ActiveBakes==baseline+1,"Incremental bake starts without completing a whole chunk");
            }
            TerrainValidation.Require(TerrainAtlasGpu.ActiveBakes==baseline&&TerrainPerformance.NativeBytes==native,"Cancelled incremental bake releases active workspace");
            using(var operation=TerrainAtlasGpu.BeginRuntimeBake(terrain,chunk,8,budget,0))
            {
                int steps=0;var previous=RenderTexture.active;
                while(operation.MoveNext())
                {steps++;TerrainValidation.Require(RenderTexture.active==previous,"Yielding atlas preparation leaves the active render target untouched");}
                TerrainValidation.Require(steps>=10&&TerrainAtlasGpu.ActiveBakes==baseline&&TerrainPerformance.NativeBytes==native,"Raster construction and uploads expose bounded steps and finish cleanly");
                return operation.TakeResult();
            }
        }
        static void CheckRuntimeAtlas(MeshTerrain terrain)
        {
            var previous=RenderTexture.active;Texture2D readback=null;
            try
            {
                terrain.colorNoise.layer1.texture=Texture2D.whiteTexture;terrain.colorNoise.layer1.strength=.7f;
                terrain.colorNoise.layer1.gain=new Color(.4f,.8f,.6f);
                foreach(TerrainShape shape in Enum.GetValues(typeof(TerrainShape)))
                {
                    terrain.chunks[0].shape=shape;terrain.chunks[0].heights[4]=2;terrain.RebuildAll();
                    var chunk=terrain.Cache.chunks[0];var estimate=TerrainAtlasGpu.Estimate(chunk.mesh,8);
                    var gpuEstimate=TerrainAtlasGpu.Estimate(chunk.mesh,8,true);
                    long pixels=estimate.size*(long)estimate.size*4;
                    TerrainValidation.Require(estimate.residentBytes-gpuEstimate.residentBytes==pixels&&estimate.peakBytes-gpuEstimate.peakBytes==pixels*2,"Runtime estimate excludes CPU texture and temporary raster target");
                    using(var cpu=TerrainAtlasGpu.Bake(terrain,chunk,8))
                    using(var gpu=CompleteIncremental(terrain,chunk,gpuEstimate.peakBytes))
                    {
                        TerrainValidation.Require(gpu.IsGpuResident&&!gpu.texture&&gpu.SurfaceValid&&gpu.SurfaceTexture==gpu.renderTexture,"Runtime owns a GPU texture without readable CPU pixels");
                        TerrainValidation.Require(cpu.texture&&cpu.texture.isReadable&&cpu.texture.EncodeToPNG().Length>0,"Export retains readable PNG pixels");
                        RenderTexture.active=gpu.renderTexture;readback=new Texture2D(estimate.size,estimate.size,TextureFormat.RGBA32,false,false);
                        readback.ReadPixels(new Rect(0,0,estimate.size,estimate.size),0,0);readback.Apply();
                        var wanted=cpu.texture.GetPixels32();var actual=readback.GetPixels32();bool equal=wanted.Length==actual.Length;
                        for(int i=0;i<wanted.Length&&equal;i++)equal=wanted[i].Equals(actual[i]);
                        TerrainValidation.Require(equal,"Runtime and export atlas pixels match for "+shape);
                        UnityEngine.Object.DestroyImmediate(readback);readback=null;RenderTexture.active=previous;
                        TerrainValidation.Require(gpu.mesh.vertexCount==cpu.mesh.vertexCount&&gpu.residentBytes==gpuEstimate.residentBytes,"Runtime retains mesh and budget accounting");
                        var target=gpu.renderTexture;gpu.renderTexture.Release();TerrainValidation.Require(!gpu.SurfaceValid,"Lost runtime target is detected");
                        gpu.Dispose();gpu.Dispose();TerrainValidation.Require(!target&&!gpu.SurfaceTexture&&!gpu.mesh,"Runtime disposal releases target and mesh and is idempotent");
                    }
                    bool rejected=false;try{using(var ignored=TerrainAtlasGpu.BakeRuntime(terrain,chunk,8,gpuEstimate.peakBytes-1,0)){};}catch(InvalidOperationException){rejected=true;}
                    TerrainValidation.Require(rejected&&TerrainAtlasGpu.ActiveBakes==0,"Runtime memory limit fails before allocation");
                }
            }
            finally{RenderTexture.active=previous;if(readback)UnityEngine.Object.DestroyImmediate(readback);}
        }
    }
}
