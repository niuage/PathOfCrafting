using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TerrainAuthoring.Editor
{
    // Executable source-based regressions; request file selects the finding to run.
    [InitializeOnLoad]
    public static class TerrainParityChecks
    {
        static TerrainParityChecks(){EditorApplication.update+=Poll;}
        static void Poll()
        {
            const string request="Temp/TerrainParity.request";
            if(!File.Exists(request)||EditorApplication.isCompiling||EditorApplication.isUpdating||TerrainGestureChecks.IsRunning||TerrainCameraRegressionChecks.IsRunning)return;
            string[] findings=TerrainPackageFiles.ReadAllText(request).Trim().Split(',');File.Delete(request);foreach(string finding in findings)Run(finding.Trim());
        }
        static void Near(float actual,float expected,string label)
            =>TerrainValidation.Require(Mathf.Abs(actual-expected)<.0001f,label+": "+actual+" != "+expected);
        public static void Run(string finding)
        {
            var original=SceneManager.GetActiveScene();Scene fixture=default;
            try
            {
                TerrainValidation.Require(!EditorApplication.isPlayingOrWillChangePlaymode,"Stop Play Mode first.");
                fixture=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);SceneManager.SetActiveScene(fixture);
                switch(finding){case "ColorNoise":TerrainColorNoiseChecks.Run();break;case "F07":Heights();break;case "F02":Falloff();break;case "F04":Level();break;case "F03":Smooth();break;case "F05":Bridge();break;case "F06":Shapes();break;case "F16":Noise();break;case "F09":Materials();break;case "F09-controls":TerrainMaterialGpuChecks.Run(7);break;case "F10":TextureCoordinates();break;case "F11":Transitions();break;case "F11-custom":TerrainMaterialGpuChecks.Run(6);break;case "F17":Lighting();break;case "F08":QuickPaint();break;case "F08-paint":PaintFootprint();break;case "F14":TerrainGrassParityChecks.Run();break;case "F12":TerrainBillboardChecks.Run();break;case "F13":TerrainGrassVisualChecks.Run();break;case "F18":TerrainStorageChecks.Run();break;case "F15":TerrainAtlasChecks.Run();break;case "F19":NativeReferenceChecks.Run();TerrainPackageChecks.Run();break;case "F20":TerrainFeedbackChecks.Run();break;case "RenderState":TerrainRenderStateChecks.Run();break;default:throw new ArgumentException("Unknown parity finding: "+finding);}
                File.WriteAllText("Temp/TerrainParity-"+finding+".txt","PASS "+finding+" "+DateTime.UtcNow.ToString("O")+"; source-based checks; Play Mode stopped: "+!EditorApplication.isPlaying);
            }
            catch(Exception e){File.WriteAllText("Temp/TerrainParity-"+finding+".txt","FAIL "+e);Debug.LogException(e);}
            finally{if(fixture.IsValid())EditorSceneManager.CloseScene(fixture,true);if(original.IsValid())SceneManager.SetActiveScene(original);}
        }
        static MeshTerrain Terrain(int samples=5)
        {
            var t=new GameObject("Parity fixture").AddComponent<MeshTerrain>();t.samplesX=t.samplesZ=samples;t.cellSize=Vector2.one;t.grassEnabled=false;t.collision=false;t.AddChunk(Vector2Int.zero);return t;
        }
        static void PaintFootprint()
        {
            foreach(var mode in new[]{TerrainBrushMode.GroundPaint,TerrainBrushMode.WallPaint,TerrainBrushMode.Grass})
            {
                var t=Terrain(3);t.AddChunk(Vector2Int.right);var selection=new Dictionary<Vector2Int,float>{{Vector2Int.one,.001f},{new Vector2Int(2,1),.001f}};
                using(var stroke=new TerrainStroke(t)){TerrainBrush.Apply(t,selection,new TerrainBrushSettings{mode=mode,texture=9,grass=GrassRule.Disabled});stroke.Finish();}
                foreach(var point in selection.Keys)
                {t.TrySample(point.x,point.y,out var c,out int i);TerrainValidation.Require(mode==TerrainBrushMode.GroundPaint?c.ground[i]==9:mode==TerrainBrushMode.WallPaint?c.walls[i]==9:c.grass[i]==GrassRule.Disabled,"Native full observed footprint includes .001 edge for "+mode);}
                var neighbor=t.Find(Vector2Int.right);TerrainValidation.Require(mode==TerrainBrushMode.GroundPaint?neighbor.ground[3]==9:mode==TerrainBrushMode.WallPaint?neighbor.walls[3]==9:neighbor.grass[3]==GrassRule.Disabled,"Shared seam receives same paint");
                Undo.PerformUndo();TerrainValidation.Require(t.chunks.TrueForAll(c=>mode==TerrainBrushMode.GroundPaint?Array.TrueForAll(c.ground,x=>x==0):mode==TerrainBrushMode.WallPaint?Array.TrueForAll(c.walls,x=>x==5):Array.TrueForAll(c.grass,x=>x==GrassRule.Automatic)),"Paint footprint is one Undo");UnityEngine.Object.DestroyImmediate(t.gameObject);
            }
        }
        static void QuickPaint()
        {
            var paint=ScriptableObject.CreateInstance<TerrainQuickPaint>();paint.ground=5;paint.wall=9;paint.grass=GrassRule.Forced;
            try
            {
                foreach(var mode in new[]{TerrainBrushMode.RaiseLower,TerrainBrushMode.Level,TerrainBrushMode.Smooth,TerrainBrushMode.Bridge})
                {
                    var t=Terrain();t.AddChunk(Vector2Int.left);t.AddChunk(Vector2Int.right);
                    var selected=new Dictionary<Vector2Int,float>{{new Vector2Int(0,2),.001f},{new Vector2Int(1,2),1},{new Vector2Int(4,2),1}};
                    var settings=new TerrainBrushSettings{mode=mode,level=10,quickPaint=paint};
                    using(var stroke=new TerrainStroke(t))
                    {
                        if(mode==TerrainBrushMode.RaiseLower)TerrainBrush.ApplyHeight(t,selected,settings,5,0);
                        else if(mode==TerrainBrushMode.Bridge)TerrainBrush.Bridge(t,selected,new Vector3(0,1,2),new Vector3(4,5,2),settings);
                        else TerrainBrush.Apply(t,selected,settings);
                        stroke.Finish();
                    }
                    foreach(var chunk in t.chunks)for(int z=0;z<5;z++)for(int x=0;x<5;x++)
                    {
                        var key=new Vector2Int(chunk.coordinate.x*4+x,z);bool ring=false;
                        foreach(var point in selected.Keys)if(Mathf.Abs(point.x-key.x)<=1&&Mathf.Abs(point.y-key.y)<=1)ring=true;
                        int index=z*5+x;
                        TerrainValidation.Require(chunk.walls[index]==(ring?9:5),mode+" exact eight-neighbor wall ring across seams/negative chunks");
                        TerrainValidation.Require(chunk.ground[index]==(selected.ContainsKey(key)?5:0)&&chunk.grass[index]==(selected.ContainsKey(key)?GrassRule.Forced:GrassRule.Automatic),mode+" ground/grass only selected samples including soft edge");
                    }
                    Undo.PerformUndo();TerrainValidation.Require(t.chunks.TrueForAll(c=>System.Array.TrueForAll(c.walls,v=>v==5)&&System.Array.TrueForAll(c.ground,v=>v==0)&&System.Array.TrueForAll(c.grass,v=>v==GrassRule.Automatic)),mode+" one atomic Undo");
                    Undo.PerformRedo();TerrainValidation.Require(t.chunks[0].grass[10]==GrassRule.Forced,mode+" Redo");UnityEngine.Object.DestroyImmediate(t.gameObject);
                }
                var snow=AssetDatabase.LoadAssetAtPath<TerrainQuickPaint>(TerrainAuthoring.Editor.TerrainSamplePaths.Root + "/TerrainPresets/Full Snow.asset");var noGrass=AssetDatabase.LoadAssetAtPath<TerrainQuickPaint>(TerrainAuthoring.Editor.TerrainSamplePaths.Root + "/TerrainPresets/No Grass.asset");
                TerrainValidation.Require(snow.grass==GrassRule.Forced&&noGrass.wall==0,"Native Quick Paint preset semantics");
                var terrain=Terrain();terrain.defaultWall=8;TerrainBrush.ApplyHeight(terrain,new Dictionary<Vector2Int,float>{{new Vector2Int(2,2),1}},new TerrainBrushSettings(),3,0);
                TerrainValidation.Require(terrain.chunks[0].walls[6]==8&&terrain.chunks[0].walls[0]==5,"Unpainted sculpt default-wall ring");
            }
            finally{UnityEngine.Object.DestroyImmediate(paint);}
        }
        static void Lighting()
        {
            var t=Terrain();TerrainValidation.Require(t.surfaceLighting.bands==5&&t.grassLighting.bands==5,"Native five bands");Near(t.surfaceLighting.shadowIntensity,0,"Native shadow intensity");
            Near(JsonUtility.FromJson<TerrainToonSettings>("{\"bands\":5,\"shadowIntensity\":0}").lightStrength,.3f,"Existing saved settings retain original strength");
            Near(t.surfaceLighting.lightStrength,.3f,"New terrain strength default");t.surfaceLighting.lightStrength=1;
            t.surfaceLighting.bands=3;var props=new MaterialPropertyBlock();t.ApplySurfaceProperties(props);Near(props.GetFloat("_ToonBands"),3,"Terrain instance lighting");
            Near(props.GetFloat("_ToonLightStrength"),1,"Surface light strength reaches rendering");
            Near(JsonUtility.FromJson<TerrainToonSettings>(JsonUtility.ToJson(t.surfaceLighting)).lightStrength,1,"Strength survives save and reload");
            t.grassLighting.lightStrength=.8f;t.grassLighting.Apply(props);Near(props.GetFloat("_ToonLightStrength"),.8f,"Independent grass light strength");
            var baked=TerrainBakedMaterial.Create(t,Texture2D.whiteTexture);try{Near(baked.GetFloat("_ToonLightStrength"),1,"Exported material retains strength");}finally{UnityEngine.Object.DestroyImmediate(baked);}
            TerrainLightingGpuChecks.Run();
        }
        static void Transitions()
        {
            var t=Terrain();Near(t.ridgeThreshold,1,"Native ridge default");Near(t.ledgeThreshold,1,"Native ledge intent default");Near(t.ridgeNoiseStrength,10,"Native transition noise");
            TerrainValidation.Require(Resources.Load<Texture2D>("TerrainAuthoring/RidgeNoise"),"Bundled native generated ridge noise");
            for(int variant=3;variant<7;variant++)TerrainMaterialGpuChecks.Run(variant);
        }
        static void Heights()
        {
            var t=Terrain();t.AddChunk(Vector2Int.left);
            t.SetSample(0,0,40);Near(t.chunks[0].heights[0],40,"Native requested height 40");Near(t.chunks[1].heights[4],40,"Unbounded shared seam");
            t.SetSample(0,0,-47.5f);Near(t.chunks[0].heights[0],-47.5f,"Native negative height");
            var s=new TerrainBrushSettings{flatten=true};var pattern=new Dictionary<Vector2Int,float>{{Vector2Int.zero,1}};
            float preview=TerrainBrush.HeightPreview(-47.5f,1,100,0,true);
            using(var stroke=new TerrainStroke(t)){TerrainBrush.ApplyHeight(t,pattern,s,100,0);stroke.Finish();}
            Near(t.chunks[0].heights[0],preview,"Preview equals unbounded committed height");
            Undo.PerformUndo();Near(t.chunks[0].heights[0],-47.5f,"Unbounded Undo");Undo.PerformRedo();Near(t.chunks[0].heights[0],preview,"Unbounded Redo");
            string serialized=EditorJsonUtility.ToJson(t);t.SetSample(0,0,0);EditorJsonUtility.FromJsonOverwrite(serialized,t);Near(t.chunks[0].heights[0],preview,"Serialized source retains height");
            var noise=ScriptableObject.CreateInstance<TerrainNoiseSettings>();t.initialNoise=noise;t.verticalSize=128;var next=t.AddChunk(Vector2Int.right);
            Near(next.heights[2*t.samplesX+2],noise.Sample(6,2)*128,"Initial raw noise scales by vertical dimension without clamp");UnityEngine.Object.DestroyImmediate(noise);
        }
        static void Falloff()
        {
            var s=new TerrainBrushSettings{radius=4};
            Near(TerrainBrush.RawInfluence(2,0,s),.84375f,"Native round half radius");
            Near(TerrainBrush.RawInfluence(0,0,s),.99999702f,"Native round center raw");
            Near(TerrainBrush.RawInfluence(4,0,s),.000002998f,"Native edge raw");
            s.square=true;Near(TerrainBrush.RawInfluence(0,0,s),.896f,"Native square center");Near(TerrainBrush.RawInfluence(2,0,s),.5f,"Native square half");
            s.falloffCurve=AnimationCurve.Linear(0,0,1,1);Near(TerrainBrush.RawInfluence(0,0,s),.8f,"Custom curve mapping");
            s.falloff=false;Near(TerrainBrush.RawInfluence(0,0,s),1,"Hard raw");Near(TerrainBrush.AppliedInfluence(1),.999f,"Native applied upper clamp");
            Near(TerrainBrush.AppliedInfluence(0),.001f,"Native applied lower clamp");
            var t=Terrain(9);s.square=false;s.falloff=true;s.falloffCurve=new AnimationCurve(new Keyframe(0,0,0,0),new Keyframe(1,1,0,0));
            var selection=TerrainBrush.Selection(t,new Vector3(4,0,4),s);Near(selection[new Vector2Int(6,4)],.84375f,"Selection profile");Near(selection[new Vector2Int(8,4)],.001f,"Selection boundary applied");
            TerrainBrush.ApplyHeight(t,selection,s,10,0);Near(t.chunks[0].heights[4*9+6],TerrainBrush.HeightPreview(0,selection[new Vector2Int(6,4)],10,0,true),"Preview/commit match");
        }
        static void Level()
        {
            var t=Terrain();t.AddChunk(Vector2Int.right);
            var selection=new Dictionary<Vector2Int,float>{{new Vector2Int(4,2),1},{new Vector2Int(3,2),.25f}};
            var settings=new TerrainBrushSettings{mode=TerrainBrushMode.Level,level=10,strength=.5f};
            using(var stroke=new TerrainStroke(t)){TerrainBrush.Apply(t,selection,settings);stroke.Finish();}
            Near(t.chunks[0].heights[14],9.99f,"Native Level independent of Strength");Near(t.chunks[1].heights[10],9.99f,"Level shared seam");Near(t.chunks[0].heights[13],2.5f,"Soft Level");
            Undo.PerformUndo();Near(t.chunks[0].heights[14],0,"Level single Undo");Undo.PerformRedo();Near(t.chunks[0].heights[14],9.99f,"Level Redo");
        }
        static void Smooth()
        {
            foreach(bool seam in new[]{false,true})foreach(bool reverse in new[]{false,true})
            {
                var t=Terrain();if(seam)t.AddChunk(Vector2Int.right);
                var a=new Vector2Int(seam?4:1,2);var b=a+Vector2Int.right;
                t.SetSample(a.x,a.y,9);t.SetSample(b.x,b.y,0);t.SetSample(a.x,a.y-1,100);
                var pattern=new Dictionary<Vector2Int,float>();pattern[reverse?b:a]=1;pattern[reverse?a:b]=1;
                TerrainBrush.Apply(t,pattern,new TerrainBrushSettings{mode=TerrainBrushMode.Smooth,strength=1});
                t.TrySample(a.x,a.y,out var ca,out int ai);t.TrySample(b.x,b.y,out var cb,out int bi);
                Near(ca.heights[ai],4.5045f,"Smooth selected mean / snapshot / seam / order");Near(cb.heights[bi],4.4955f,"Smooth selected mean");
                t.TrySample(a.x,a.y-1,out var outside,out int oi);Near(outside.heights[oi],100,"Unselected neighbor remains unchanged");
                if(seam)Near(t.chunks[1].heights[2*5],4.5045f,"Shared physical sample written equally");
                UnityEngine.Object.DestroyImmediate(t.gameObject);
            }
            var empty=Terrain();TerrainBrush.Apply(empty,new Dictionary<Vector2Int,float>(),new TerrainBrushSettings{mode=TerrainBrushMode.Smooth});
        }
        static void Bridge()
        {
            var t=Terrain();t.AddChunk(Vector2Int.right);t.AddChunk(Vector2Int.left);
            var pattern=new Dictionary<Vector2Int,float>{{new Vector2Int(3,2),1},{new Vector2Int(4,2),.2f},{new Vector2Int(5,2),1}};
            var settings=new TerrainBrushSettings{mode=TerrainBrushMode.Bridge,falloff=true,radius=50};
            TerrainValidation.Require(TerrainBrush.Bridge(t,pattern,new Vector3(3,1,2),new Vector3(5,5,2),settings),"Three unique samples across seam accepted");
            t.TrySample(4,2,out var c,out int i);Near(c.heights[i],3,"Native Bridge direct midpoint ignores falloff");Near(t.chunks[1].heights[10],3,"Bridge seam");Near(t.chunks[0].heights[0],0,"Bridge cannot invent capsule footprint");
            var negative=new Dictionary<Vector2Int,float>{{new Vector2Int(-3,1),1},{new Vector2Int(-2,1),1},{new Vector2Int(-1,1),1}};
            TerrainBrush.Bridge(t,negative,new Vector3(-3,1,1),new Vector3(-1,5,1),settings);t.TrySample(-2,1,out c,out i);Near(c.heights[i],3,"Bridge negative chunk coordinate stride");
            TerrainValidation.Require(!TerrainBrush.Bridge(t,negative,Vector3.zero,new Vector3(.1f,10,0),settings),"Tiny Bridge rejected");
            TerrainValidation.Require(!TerrainBrush.Bridge(t,new Dictionary<Vector2Int,float>{{Vector2Int.zero,1}},Vector3.zero,Vector3.right,settings),"Insufficient samples rejected");
            Near(TerrainBrush.BridgeProgress(.25f,2),.0625f,"Godot positive ease");Near(TerrainBrush.BridgeProgress(.25f,-2),.125f,"Godot negative ease");
        }
        static void Shapes()
        {
            var t=Terrain(33);var first=t.chunks[0];first.shape=TerrainShape.Cubic;var next=t.AddChunk(Vector2Int.right);next.shape=TerrainShape.Spherical;
            Near(t.EffectiveThreshold(first),.3f,"Cubic native sample/cell scaling");Near(t.EffectiveThreshold(next),10,"Spherical threshold independent of Cubic neighbor");
            string hash=t.SourceHash(first);next.shape=TerrainShape.SemiRound;TerrainValidation.Require(t.SourceHash(first)==hash,"Neighbor shape must not invalidate local topology");
            UnityEngine.Object.DestroyImmediate(t.gameObject);
            t=Terrain(3);var chunk=t.chunks[0];chunk.heights=new[]{0f,.05f,.3f,.02f,.07f,.32f,.04f,.09f,.34f};
            TerrainPersistence.Reconcile(t);var mesh=t.Cache.chunks[0].mesh;var positions=mesh.vertices;var normals=mesh.normals;
            using(var reader=new BinaryReader(TerrainPackageFiles.OpenRead("Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Tests/Editor/Terrain/Fixtures/NativeNormals.bytes")))
            {
                int count=reader.ReadInt32();
                for(int i=0;i<count;i++)
                {
                    var p=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());var n=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());bool found=false;
                    for(int j=0;j<positions.Length;j++)if(Vector3.Distance(p,positions[j])<.0001f&&Vector3.Distance(n,normals[j])<.0001f){found=true;break;}
                    TerrainValidation.Require(found,"Native per-chunk normal differs at "+p+" expected "+n);
                }
            }
        }
        static void Noise()
        {
            var noise=ScriptableObject.CreateInstance<TerrainNoiseSettings>();
            try
            {
                bool outside=false;
                using(var reader=new BinaryReader(TerrainPackageFiles.OpenRead("Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Tests/Editor/Terrain/Fixtures/NoiseSamples.bytes")))
                {
                    int count=reader.ReadInt32();TerrainValidation.Require(count>=150,"Native noise fixture count");
                    for(int row=0;row<count;row++)
                    {
                        var v=new float[28];for(int i=0;i<28;i++)v[i]=reader.ReadSingle();
                        var s=new TerrainNoiseSettings.Configuration{
                            generator=(TerrainAuthoring.Noise.FastNoiseLite.NoiseType)(int)v[0],seed=(int)v[1],frequency=v[2],offset=new Vector3(v[3],v[4],v[5]),
                            fractal=(TerrainNoiseSettings.Fractal)(int)v[6],octaves=(int)v[7],lacunarity=v[8],gain=v[9],weightedStrength=v[10],pingPongStrength=v[11],
                            distance=(TerrainAuthoring.Noise.FastNoiseLite.CellularDistanceFunction)(int)v[12],cellularReturn=(TerrainAuthoring.Noise.FastNoiseLite.CellularReturnType)(int)v[13],jitter=v[14],
                            warpEnabled=v[15]>0,warpType=(TerrainAuthoring.Noise.FastNoiseLite.DomainWarpType)(int)v[16],warpAmplitude=v[17],warpFrequency=v[18],warpFractal=(TerrainNoiseSettings.WarpFractal)(int)v[19],warpOctaves=(int)v[20],warpLacunarity=v[21],warpGain=v[22]};
                        noise.settings=s;var sampler=noise.CreateSampler();float a=sampler.Sample(v[23],v[24]),b=sampler.Sample(v[23],v[24],v[25]);
                        TerrainValidation.Require(Mathf.Abs(a-v[26])<=.00001f&&Mathf.Abs(b-v[27])<=.00001f,$"Native noise row {row} differs: {a}/{b} != {v[26]}/{v[27]}");
                        outside|=Mathf.Abs(a)>1||Mathf.Abs(b)>1;
                    }
                }
                TerrainValidation.Require(outside,"Cellular raw values must not be clamped or normalized.");
                noise.settings=TerrainNoiseSettings.Configuration.NativeDefaults;var t=Terrain();t.initialNoise=noise;t.verticalSize=32;
                var left=t.AddChunk(Vector2Int.left);var far=t.AddChunk(new Vector2Int(-2,0));
                for(int z=0;z<5;z++)Near(left.heights[z*5],far.heights[z*5+4],"Negative-coordinate noise seam");
                var frozen=noise.CreateSampler();float before=frozen.Sample(17,29);noise.settings.seed=123;
                Near(frozen.Sample(17,29),before,"Generation sampler immutable across asset edits");TerrainValidation.Require(!ReferenceEquals(frozen,noise.CreateSampler()),"Settings edit must invalidate sampler");
            }
            finally{UnityEngine.Object.DestroyImmediate(noise);}
        }
        static Vector4 Read4(BinaryReader r)=>new Vector4(r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
        static void TextureCoordinates()
        {
            TerrainMaterialGpuChecks.Run(1);TerrainMaterialGpuChecks.Run(2);
            string folder="Assets/TerrainAuthoring/Editor/UV-"+Guid.NewGuid().ToString("N");Directory.CreateDirectory(folder);AssetDatabase.Refresh();
            try
            {
                var importer=(TextureImporter)AssetImporter.GetAtPath("Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Tests/Editor/Terrain/Fixtures/NativePatternTexture.png");
                if(importer.textureCompression!=TextureImporterCompression.Uncompressed||importer.mipmapEnabled)
                {importer.textureCompression=TextureImporterCompression.Uncompressed;importer.mipmapEnabled=false;importer.SaveAndReimport();}
                var palette=ScriptableObject.CreateInstance<TerrainPalette>();palette.resolution=32;palette.slots[0].tint=Color.white;
                palette.slots[0].texture=AssetDatabase.LoadAssetAtPath<Texture2D>("Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Tests/Editor/Terrain/Fixtures/NativePatternTexture.png");
                TerrainValidation.Require(palette.slots[0].texture,"Native pattern texture fixture missing");AssetDatabase.CreateAsset(palette,folder+"/Pattern.asset");TerrainPaletteBuilder.Build(palette);
                Color corner=palette.albedoArray.GetPixels(0)[0];var expected=(Color)new Color32(39,27,105,255);
                TerrainValidation.Require(Mathf.Abs(corner.r-expected.r)<.01f&&Mathf.Abs(corner.g-expected.g)<.01f&&Mathf.Abs(corner.b-expected.b)<.01f,"Imported terrain texture must retain native top-left sampling orientation: "+corner+" != "+expected);
                var t=Terrain(6);t.chunks.Clear();t.samplesZ=5;t.cellSize=new Vector2(1.5f,2.5f);t.verticalSize=18;t.palette=palette;t.useRidgeTexture=t.useLedgeTexture=false;var c=t.AddChunk(Vector2Int.zero);
                for(int z=0;z<5;z++)for(int x=0;x<6;x++)t.SetSample(x,z,x<3?0:3,ground:0,wall:0);
                TerrainPersistence.Reconcile(t);var block=new MaterialPropertyBlock();t.GetComponentInChildren<MeshRenderer>().GetPropertyBlock(block);
                TerrainValidation.Require(block.GetVector("_ChunkDimensions")==new Vector4(5,17,4,0),"Independent sample/vertical strides reach the renderer");
                Color32[] before;using(var bake=TerrainAtlasBaker.Bake(t,t.Cache.chunks[0],16,false))before=bake.texture.GetPixels32();
                t.transform.SetPositionAndRotation(new Vector3(53,-12,17),Quaternion.Euler(17,30,0));t.transform.localScale=Vector3.one*2;
                using(var bake=TerrainAtlasBaker.Bake(t,t.Cache.chunks[0],16,false))TerrainValidation.Require(System.Linq.Enumerable.SequenceEqual(before,bake.texture.GetPixels32()),"Terrain-local UV projection must remain stable under translation/rotation/uniform scale");
            }
            finally{AssetDatabase.DeleteAsset(folder);}
        }
        static void Materials()
        {
            using(var reader=new BinaryReader(TerrainPackageFiles.OpenRead("Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Tests/Editor/Terrain/Fixtures/NativeMaterials.bytes")))
            {
                int cases=reader.ReadInt32();TerrainValidation.Require(cases==30,"Native material fixture count");
                for(int fixture=0;fixture<cases;fixture++)
                {
                    var t=Terrain(3);t.blendMode=(TerrainBlend)reader.ReadInt32();var c=t.chunks[0];
                    for(int i=0;i<9;i++)c.heights[i]=reader.ReadSingle();for(int i=0;i<9;i++)c.ground[i]=(byte)reader.ReadInt32();for(int i=0;i<9;i++)c.walls[i]=(byte)reader.ReadInt32();
                    for(int z=0;z<2;z++)for(int x=0;x<2;x++)
                    {
                        var assignment=new TerrainMaterialAssignment(t,c,x,z);int count=reader.ReadInt32();
                        for(int i=0;i<count;i++)
                        {
                            var p=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());var edge=new Vector2(reader.ReadSingle(),reader.ReadSingle());bool floor=reader.ReadBoolean();
                            var first=Read4(reader);var second=Read4(reader);var custom=Read4(reader);var blend=Read4(reader);
                            assignment.Evaluate(p,edge,floor,out var a,out var b,out var flags,out var actualBlend);
                            TerrainValidation.Require(Vector4.Distance(a,first)<.0001f&&Vector4.Distance(b,second)<.0001f&&Vector4.Distance(actualBlend,blend)<.0001f,$"Native material fixture {fixture} cell {x},{z} vertex {i}: colors {a}/{b}, blend {actualBlend}, expected {first}/{second}, {blend}");
                            TerrainValidation.Require(flags.x==(floor?1:0)&&flags.y==custom.y&&flags.z==custom.z&&flags.w==custom.w,"Native geometry / painted wall flags");
                        }
                    }
                    TerrainPersistence.Reconcile(t);var masks=new List<Vector4>();t.Cache.chunks[0].mesh.GetUVs(5,masks);
                    for(int i=0;i<masks.Count;i+=3)TerrainValidation.Require(masks[i].z==masks[i+1].z&&masks[i].z==masks[i+2].z,"Flat material IDs must be repeated before winding conversion");
                    UnityEngine.Object.DestroyImmediate(t.gameObject);
                }
            }
            var left=Terrain(3);var right=Terrain(3);left.palette=right.palette=TerrainPaletteBuilder.DefaultPalette();
            left.blendMode=TerrainBlend.HardSquares;right.blendMode=TerrainBlend.HardTriangles;
            left.blendSharpness=1;right.blendSharpness=9;left.blendNoiseStrength=.1f;right.blendNoiseStrength=.8f;
            string palette=EditorJsonUtility.ToJson(left.palette);
            TerrainPersistence.Reconcile(left);TerrainPersistence.Reconcile(right);
            var aBlock=new MaterialPropertyBlock();var bBlock=new MaterialPropertyBlock();
            left.GetComponentInChildren<MeshRenderer>().GetPropertyBlock(aBlock);right.GetComponentInChildren<MeshRenderer>().GetPropertyBlock(bBlock);
            TerrainValidation.Require(aBlock.GetFloat("_BlendMode")==1&&bBlock.GetFloat("_BlendMode")==2&&aBlock.GetFloat("_Sharpness")==1&&bBlock.GetFloat("_Sharpness")==9,"Shared palettes cannot override independent terrain blend settings");
            TerrainValidation.Require(palette==EditorJsonUtility.ToJson(left.palette),"Terrain appearance changes cannot mutate the shared palette");
            UnityEngine.Object.DestroyImmediate(left.gameObject);UnityEngine.Object.DestroyImmediate(right.gameObject);
            TerrainMaterialGpuChecks.Run();
        }
    }
}
