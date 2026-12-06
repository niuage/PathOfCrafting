using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.Mathematics;

namespace TerrainAuthoring.Editor
{
    public static class TerrainCrispPatchChecks
    {
        public static void Run()
        {
            TerrainValidation.Require(!EditorApplication.isPlayingOrWillChangePlaymode,"Stop Play Mode before crisp patch checks.");
            CheckBorders();int pixels=CheckGpu();CheckGrass();
            File.WriteAllText("Temp/TerrainCrispPatchChecks.txt","PASS "+DateTime.UtcNow.ToString("O")+"; "+pixels+" CPU/GPU slot comparisons; four corner materials and void; duplicate-slot aggregation; negative-coordinate shared edges; managed/Burst grass eligibility and tint selection; grass hash invalidation; Play Mode stopped");
        }
        static void CheckBorders()
        {
            var slots=new int4(0,7,11,15);
            for(int i=0;i<4;i++)
                TerrainValidation.Require(TerrainCrispPatches.Select(slots,new float2(i%2,i/2),new float2(-4,-2),1,.8f)==slots[i],"Every painted corner, including void, must survive");
            for(int i=0;i<=100;i++)foreach(float strength in new[]{0f,.35f,1f})
            {
                float z=i/100f;var position=new float2(-2,z-3);
                int left=TerrainCrispPatches.Select(new int4(0,1,0,2),new float2(1,z),position,strength,.8f);
                int right=TerrainCrispPatches.Select(new int4(1,3,2,3),new float2(0,z),position,strength,.8f);
                TerrainValidation.Require(left==right,"Shared edges must not depend on the other cell corners");
            }
            TerrainValidation.Require(TerrainCrispPatches.Select(new int4(2,2,7,15),new float2(.5f,.4f),float2.zero,0,1)==2,"Repeated paint IDs must aggregate before choosing a winner");
        }
        static int CheckGpu()
        {
            var mesh=new Mesh();Material material=null;CommandBuffer commands=null;Texture2D image=null;RenderTexture target=null;
            var previous=RenderTexture.active;bool async=ShaderUtil.allowAsyncCompilation;int samples=0;
            try
            {
                ShaderUtil.allowAsyncCompilation=false;
                mesh.vertices=new[]{new Vector3(-1,-1,0),new Vector3(1,-1,0),new Vector3(-1,1,0),new Vector3(1,1,0)};
                mesh.uv=new[]{Vector2.zero,Vector2.right,Vector2.up,Vector2.one};mesh.triangles=new[]{0,1,2,1,3,2};
                material=new Material(Shader.Find("Hidden/Terrain Authoring/Crisp Patch Check"));
                TerrainValidation.Require(!ShaderUtil.GetShaderMessages(material.shader).Any(m=>m.severity.ToString()=="Error"),"Crisp patch test shader must compile");
                target=RenderTexture.GetTemporary(64,64,0,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);image=new Texture2D(64,64,TextureFormat.RGBAFloat,false,true);commands=new CommandBuffer();
                foreach(var slots in new[]{new int4(0,1,2,3),new int4(2,7,11,15),new int4(3,1,3,1),new int4(6,6,6,6)})
                    foreach(float strength in new[]{0f,.35f,1f})
                {
                    var props=new MaterialPropertyBlock();props.SetVector("_PackedSlots",new Vector4((slots.x+slots.y*16)/255f,(slots.z+slots.w*16)/255f));props.SetVector("_PatchTest",new Vector4(strength,.8f));
                    commands.Clear();commands.SetRenderTarget(target);commands.ClearRenderTarget(false,true,Color.clear);commands.DrawMesh(mesh,Matrix4x4.identity,material,0,0,props);Graphics.ExecuteCommandBuffer(commands);
                    RenderTexture.active=target;image.ReadPixels(new Rect(0,0,64,64),0,0);image.Apply();int mismatches=0;
                    for(int y=0;y<64;y++)for(int x=0;x<64;x++)
                    {
                        // This raw clip-space fixture does not use a camera's
                        // projection matrix to correct render-target Y orientation.
                        float v=(y+.5f)/64;if(SystemInfo.graphicsUVStartsAtTop)v=1-v;
                        var p=new float2((x+.5f)/64,v);int expected=TerrainCrispPatches.Select(slots,p,new float2(-3.25f,-1.75f)+p*2.5f,strength,.8f);
                        var actual=image.GetPixel(x,y);int slot=Mathf.RoundToInt(actual.r*15);
                        TerrainValidation.Require(Mathf.Abs(actual.r*15-slot)<.001f&&actual.a>.99f,"Shader must select a single exact slot without blended colors");
                        if(slot!=expected)mismatches++;samples++;
                    }
                    TerrainValidation.Require(mismatches<=2,"CPU/GPU patch selection diverged: "+slots+" / "+strength+" / "+mismatches);
                }
            }
            finally{ShaderUtil.allowAsyncCompilation=async;RenderTexture.active=previous;commands?.Dispose();if(target)RenderTexture.ReleaseTemporary(target);if(material)UnityEngine.Object.DestroyImmediate(material);if(image)UnityEngine.Object.DestroyImmediate(image);UnityEngine.Object.DestroyImmediate(mesh);}
            return samples;
        }
        static void CheckGrass()
        {
            var t=new GameObject("Crisp grass regression").AddComponent<MeshTerrain>();var palette=ScriptableObject.CreateInstance<TerrainPalette>();var mode=TerrainGeneration.ExecutionMode;
            try
            {
                t.samplesX=t.samplesZ=5;t.cellSize=new Vector2(1.25f,.75f);t.palette=palette;t.blendMode=TerrainBlend.CrispPatches;t.blendNoiseStrength=.35f;t.blendNoiseScale=.8f;t.collision=false;
                foreach(var coordinate in new[]{new Vector2Int(-1,-1),new Vector2Int(0,-1)})
                {
                    var c=t.AddChunk(coordinate);
                    for(int z=0;z<5;z++)for(int x=0;x<5;x++)c.ground[z*5+x]=(byte)(new[]{0,1,6}[((coordinate.x*4+x+z)%3+3)%3]);
                    TerrainGrassInstance[] reference=null;
                    foreach(var execution in new[]{TerrainExecutionMode.Managed,TerrainExecutionMode.Burst,TerrainExecutionMode.Parallel})
                    {
                        TerrainGeneration.ExecutionMode=execution;var cache=new TerrainCachedChunk();TerrainGrass.Generate(t,c,cache);
                        TerrainValidation.Require(cache.grass.Count>0,"Crisp fixture must generate grass");
                        foreach(var blade in cache.grass)
                        {
                            int x=Mathf.Min(3,(int)(blade.position.x/t.cellSize.x)),z=Mathf.Min(3,(int)(blade.position.z/t.cellSize.y));
                            float px=blade.position.x/t.cellSize.x-x,pz=blade.position.z/t.cellSize.y-z;int a=z*5+x;
                            var ids=new int4(c.ground[a],c.ground[a+1],c.ground[a+5],c.ground[a+6]);
                            var local=new float2(blade.position.x+coordinate.x*4*t.cellSize.x,blade.position.z+coordinate.y*4*t.cellSize.y);
                            int slot=TerrainCrispPatches.Select(ids,new float2(px,pz),local,t.blendNoiseStrength,t.blendNoiseScale);
                            TerrainValidation.Require(slot<6&&blade.style==slot,"Grass eligibility and tint must follow the visible crisp surface");
                            TerrainValidation.Require(TerrainGrass.TryCandidate(t,c,x,z,TerrainGrass.Cell(t,c,x,z),new TerrainMaterialAssignment(t,c,x,z),px,pz,out var candidate)&&candidate.style==slot,"Managed candidate oracle must agree with generated grass");
                        }
                        if(reference==null)reference=cache.grass.ToArray();
                        else
                        {
                            TerrainValidation.Require(reference.Length==cache.grass.Count&&reference.Select(g=>g.index).SequenceEqual(cache.grass.Select(g=>g.index))&&reference.Select(g=>g.style).SequenceEqual(cache.grass.Select(g=>g.style)),"All execution modes must produce identical crisp grass IDs and styles");
                            for(int i=0;i<reference.Length;i++)TerrainValidation.Require(Vector3.Distance(reference[i].position,cache.grass[i].position)<.0001f,"Grass positions must agree within floating-point tolerance");
                        }
                    }
                    string hash=TerrainGrass.SourceHash(t,c);t.blendNoiseStrength=.6f;TerrainValidation.Require(hash!=TerrainGrass.SourceHash(t,c),"Crisp edge settings must invalidate saved grass");t.blendNoiseStrength=.35f;
                }
            }
            finally{TerrainGeneration.ExecutionMode=mode;UnityEngine.Object.DestroyImmediate(t.gameObject);UnityEngine.Object.DestroyImmediate(palette);}
        }
    }
}
