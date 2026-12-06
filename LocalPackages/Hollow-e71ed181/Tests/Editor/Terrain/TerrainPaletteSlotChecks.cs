using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
namespace TerrainAuthoring.Editor
{
    public static class TerrainPaletteSlotChecks
    {
        public static void Run()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Run palette checks in Edit Mode.");
            string folder="Assets/PaletteSlotChecks-"+Guid.NewGuid().ToString("N");AssetDatabase.CreateFolder("Assets",folder.Substring(7));
            var palette=ScriptableObject.CreateInstance<TerrainPalette>();var terrain=new GameObject("Palette slot regression").AddComponent<MeshTerrain>();
            var source=new Texture2D(2,2,TextureFormat.RGBA32,false);bool async=ShaderUtil.allowAsyncCompilation;ShaderUtil.allowAsyncCompilation=false;
            try
            {
                source.SetPixels(new[]{Color.white,Color.black,Color.white,Color.black});source.Apply();
                AssetDatabase.CreateAsset(source,folder+"/Source.asset");palette.resolution=32;palette.defaultGrassSprite=Texture2D.whiteTexture;
                foreach(var slot in palette.slots){slot.texture=source;slot.grass=true;slot.tint=new Color(.7f,.4f,.2f,1);}
                AssetDatabase.CreateAsset(palette,folder+"/Palette.asset");TerrainPaletteBuilder.Build(palette);
                Require(palette.grassArray.depth==15&&palette.grassColorImages.Length==15,"All grass sprites and CPU images are built");
                terrain.palette=palette;terrain.samplesX=terrain.samplesZ=3;terrain.cellSize=Vector2.one;terrain.grassSubdivisions=2;terrain.collision=false;terrain.EnsureAppearance();
                var legacy=TerrainAppearance.FromPalette(palette);Array.Resize(ref legacy.surfaceTints,6);Array.Resize(ref legacy.grassTints,6);Array.Resize(ref legacy.grassTextures,6);Array.Resize(ref legacy.grassBaseColors,6);legacy.surfaceTints[0]=Color.blue;terrain.appearance=legacy;
                // Simulate a serialized terrain created before the 15-style format.
                legacy.EnsureSlots(TerrainAppearance.FromPalette(palette));
                Require(legacy.surfaceTints[0]==Color.blue&&legacy.surfaceTints[14]==palette.slots[14].tint,"Legacy migration preserves overrides and inherits added slots");
                terrain.appearance=legacy;
                terrain.appearance.surfaceTints[14]=Color.cyan;palette.slots[6].tint=Color.green;palette.slots[6].scale=2;palette.slots[6].grass=false;
                TerrainPaletteBuilder.Build(palette);terrain.EnsureAppearance();
                Require(terrain.appearance.surfaceTints[6]==Color.green&&terrain.appearance.scales[6]==2&&!terrain.appearance.grassTextures[6],"Palette edits update inherited slot settings");
                Require(terrain.appearance.surfaceTints[0]==Color.blue&&terrain.appearance.surfaceTints[14]==Color.cyan,"Palette edits preserve terrain overrides");
                palette.slots[6].grass=true;TerrainPaletteBuilder.Build(palette);terrain.ResetAppearance();
                var chunk=terrain.AddChunk(Vector2Int.zero);var cache=new TerrainCachedChunk();
                for(int slot=0;slot<15;slot++)
                {
                    Array.Fill(chunk.ground,(byte)slot);TerrainGrass.Generate(terrain,chunk,cache);
                    Require(cache.grass.Count>0&&cache.grass.All(g=>g.style==slot),"Burst grass uses slot "+(slot+1));
                    var cell=TerrainGrass.Cell(terrain,chunk,0,0);var materials=new TerrainMaterialAssignment(terrain,chunk,0,0);
                    Require(TerrainGrass.TryCandidate(terrain,chunk,0,0,cell,materials,.3f,.3f,out var blade)&&blade.style==slot,"Managed grass uses slot "+(slot+1));
                    Require(TerrainGrass.SampleColor(terrain,Vector3.zero,slot).r>.99f,"CPU image exists for slot "+(slot+1));
                    if(slot>0){terrain.appearance.grassTextures[slot]=false;TerrainGrass.Generate(terrain,chunk,cache);Require(cache.grass.Count==0,"Automatic grass toggle for slot "+(slot+1));terrain.appearance.grassTextures[slot]=true;}
                }
                Array.Fill(chunk.ground,(byte)15);TerrainGrass.Generate(terrain,chunk,cache);Require(cache.grass.Count==0,"Automatic void remains empty");
                Array.Fill(chunk.grass,GrassRule.Forced);TerrainGrass.Generate(terrain,chunk,cache);Require(cache.grass.Count>0&&cache.grass.All(g=>g.style==5),"Forced void retains legacy fallback");
                CheckGpu(palette);
                UnityEngine.Debug.Log("PASS: 15 palette slots; legacy migration; inherited defaults and overrides; managed/Burst grass; void rules; GPU tint, scale and grass toggles.");
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation=async;UnityEngine.Object.DestroyImmediate(terrain.gameObject);AssetDatabase.DeleteAsset(folder);
            }
        }
        static void CheckGpu(TerrainPalette palette)
        {
            var shader=Shader.Find("Hidden/Terrain Authoring/Palette Slots");Require(shader&&shader.isSupported,"Palette shader supported");
            var material=new Material(shader);var mesh=new Mesh();var commands=new CommandBuffer();var previous=RenderTexture.active;
            var rt=RenderTexture.GetTemporary(8,8,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);var image=new Texture2D(8,8,TextureFormat.RGBAFloat,false,true);
            try
            {
                mesh.vertices=new[]{new Vector3(-1,-1,0),new Vector3(1,-1,0),new Vector3(-1,1,0),new Vector3(1,1,0)};mesh.triangles=new[]{0,1,2,1,3,2};
                var appearance=TerrainAppearance.FromPalette(palette);var properties=new MaterialPropertyBlock();
                properties.SetTexture("_TerrainTextures",palette.albedoArray);properties.SetTexture("_GrassTextures",palette.grassArray);properties.SetFloat("_Cutoff",.5f);
                Color Render(int slot,int pass,float u=.1f)
                {
                    appearance.ApplySurface(properties);appearance.ApplyGrass(properties);properties.SetFloat("_TestSlot",slot);properties.SetFloat("_TestU",u);
                    commands.Clear();commands.SetRenderTarget(rt);commands.ClearRenderTarget(false,true,Color.clear);commands.DrawMesh(mesh,Matrix4x4.identity,material,0,pass,properties);Graphics.ExecuteCommandBuffer(commands);
                    RenderTexture.active=rt;image.ReadPixels(new Rect(0,0,8,8),0,0);image.Apply();return image.GetPixel(4,4);
                }
                for(int slot=0;slot<15;slot++)
                {
                    appearance.surfaceTints[slot]=appearance.grassTints[slot]=new Color(.7f,.4f,.2f,1);appearance.scales[slot]=1;
                    Color expected=appearance.surfaceTints[slot].linear;
                    foreach(int pass in new[]{0,1}){Color actual=Render(slot,pass);Require(Mathf.Abs(actual.r-expected.r)+Mathf.Abs(actual.g-expected.g)+Mathf.Abs(actual.b-expected.b)<.004f&&actual.a>.99f,"GPU tint for slot "+(slot+1)+" pass "+pass+": "+actual);}
                    Require(Render(slot,0,.3f).r>.1f,"Scale 1 samples white");appearance.scales[slot]=2;Require(Render(slot,0,.3f).r<.001f,"Scale 2 samples black for slot "+(slot+1));
                    if(slot>0){appearance.grassTextures[slot]=false;Require(Render(slot,1).a<.01f,"GPU grass disabled for slot "+(slot+1));appearance.grassTextures[slot]=true;}
                }
                Require(Render(15,0).a<.01f,"Void stays transparent");Require(!ShaderUtil.ShaderHasError(shader),"Both slot shader passes compile");
            }
            finally{RenderTexture.active=previous;commands.Dispose();RenderTexture.ReleaseTemporary(rt);UnityEngine.Object.DestroyImmediate(image);UnityEngine.Object.DestroyImmediate(mesh);UnityEngine.Object.DestroyImmediate(material);}
        }
        static void Require(bool condition,string message){if(!condition)throw new Exception(message);}
    }
}
