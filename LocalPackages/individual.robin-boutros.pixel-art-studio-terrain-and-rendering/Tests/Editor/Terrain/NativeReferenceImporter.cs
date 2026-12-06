using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace TerrainAuthoring.Editor
{
    [InitializeOnLoad]
    public static class NativeReferenceImporter
    {
        public static readonly string Root=TerrainAuthoring.Editor.TerrainSamplePaths.Root + "/TerrainReference",Source=TerrainPaletteRecipes.Source;
        [Serializable] public sealed class Document {public Image[] images;public Palette[] palettes;public Demo[] demos;public string revision,original_sprite_sha256;}
        [Serializable] public sealed class Image {public string file,source,png_sha256,raw_sha256;public int width,height,format;}
        [Serializable] public sealed class Palette {public string name;public Slot[] slots;}
        [Serializable] public sealed class Slot {public string name,texture,sprite;public float scale;public Color tint;public bool grass;}
        [Serializable] public sealed class Demo {public string name;public int samplesX,samplesZ,vertical;public float cellX,cellZ,pivotX,pivotY,pivotZ,cameraX,cameraY,cameraZ,cameraSize,cameraHalfHeight,lightX,lightY,lightZ,lightUpX,lightUpY,lightUpZ;public Palette palette;public Chunk[] chunks;}
        [Serializable] public sealed class Chunk {public int x,z,shape;public float[] heights;public int[] ground,walls,grass;}
        public static Document Read()=>JsonUtility.FromJson<Document>(TerrainPackageFiles.ReadAllText(Source+"/NativeResources.json"));
        static NativeReferenceImporter(){EditorApplication.update+=()=>{const string path="Temp/TerrainNativeResources.request";if(File.Exists(path)&&!EditorApplication.isCompiling&&!EditorApplication.isUpdating&&!EditorApplication.isPlayingOrWillChangePlaymode){File.Delete(path);try{Import();File.WriteAllText("Temp/TerrainNativeResources.txt","PASS "+DateTime.UtcNow.ToString("O")+"; native images/palettes/3 saved chunks; demos added; existing nonterrain components unchanged; Play Mode stopped: "+!EditorApplication.isPlaying);}catch(Exception error){File.WriteAllText("Temp/TerrainNativeResources.txt","FAIL "+error);Debug.LogException(error);}}};}
        public static void Configure(TerrainPalette target,Palette source)
        {
            target.defaultGrassSprite=Resources.Load<Texture2D>("TerrainAuthoring/GrassSprite");target.resolution=32;
            for(int i=0;i<15;i++)
            {
                var s=source.slots[i];var texture=string.IsNullOrEmpty(s.texture)?null:AssetDatabase.LoadAssetAtPath<Texture2D>(Source+"/"+s.texture+".png");
                target.slots[i]=new TerrainTextureSlot{name=s.name,tint=s.tint,scale=s.scale,grass=s.grass,texture=texture};if(texture)target.resolution=Mathf.Max(target.resolution,texture.width,texture.height);
            }
            TerrainPaletteBuilder.Build(target);
        }
        static void Import()
        {
            var doc=Read();if(doc.revision!="428f7ef22bff58000e9c4733a0ed92cbfbfcf9c6")throw new InvalidOperationException("Native reference revision changed.");
            foreach(var image in doc.images)ConfigureImage(Source+"/"+image.file+".png",image.source.EndsWith(".png",StringComparison.Ordinal));
            ConfigureImage("Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Runtime/Terrain/Resources/TerrainAuthoring/GrassSprite.png",true);
            foreach(var source in doc.palettes)
            {
                string path=TerrainPaletteBuilder.PaletteFolder+"/"+source.name+".asset";var palette=AssetDatabase.LoadAssetAtPath<TerrainPalette>(path);
                if(!palette){palette=ScriptableObject.CreateInstance<TerrainPalette>();palette.name=source.name;AssetDatabase.CreateAsset(palette,path);}
                Configure(palette,source);
                foreach(var asset in AssetDatabase.LoadAllAssetsAtPath(path).OfType<Texture2D>().Where(t=>t.name=="Icy terrain noise"))UnityEngine.Object.DestroyImmediate(asset,true);
                EditorUtility.SetDirty(palette);AssetDatabase.SaveAssetIfDirty(palette);
            }
            foreach(var demo in doc.demos)CreateDemo(demo);
            RefreshExisting();AssetDatabase.SaveAssets();
        }
        static void ConfigureImage(string path,bool sprite)
        {
            var importer=(TextureImporter)AssetImporter.GetAtPath(path);if(!importer)throw new InvalidOperationException("Import the native source files first: "+path);
            importer.textureType=TextureImporterType.Default;importer.textureCompression=TextureImporterCompression.Uncompressed;importer.sRGBTexture=true;importer.filterMode=FilterMode.Point;importer.wrapMode=TextureWrapMode.Repeat;importer.mipmapEnabled=false;importer.npotScale=TextureImporterNPOTScale.None;importer.maxTextureSize=1024;importer.alphaIsTransparency=sprite;importer.isReadable=true;importer.SaveAndReimport();
        }
        static void CreateDemo(Demo data)
        {
            string name=data.name=="mst_demo_scene"?"Native Terrain Demo":"Native Preset Demo",path=Root+"/"+name+".unity";
            if(File.Exists(path))throw new InvalidOperationException("Reference demo already exists; preserve its edits: "+path);
            var previous=SceneManager.GetActiveScene();var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);SceneManager.SetActiveScene(scene);
            try
            {
                var palette=ScriptableObject.CreateInstance<TerrainPalette>();palette.name=name;AssetDatabase.CreateAsset(palette,Root+"/"+name+" Palette.asset");Configure(palette,data.palette);
                var terrain=new GameObject("Terrain").AddComponent<MeshTerrain>();terrain.palette=palette;terrain.samplesX=data.samplesX;terrain.samplesZ=data.samplesZ;terrain.verticalSize=data.vertical;terrain.cellSize=new Vector2(data.cellX,data.cellZ);
                foreach(var source in data.chunks)
                {
                    var chunk=new TerrainChunkData(new Vector2Int(source.x,source.z),source.heights.Length,5){shape=(TerrainShape)source.shape,heights=source.heights.ToArray(),ground=source.ground.Select(i=>(byte)i).ToArray(),walls=source.walls.Select(i=>(byte)i).ToArray(),grass=source.grass.Select(i=>(GrassRule)i).ToArray()};terrain.chunks.Add(chunk);
                }
                terrain.RebuildAll();TerrainPersistence.Reconcile(terrain,true);
                var pivot=new GameObject("Camera Pivot");pivot.transform.position=new Vector3(data.pivotX,data.pivotY,data.pivotZ);
                var type=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("TerrainAuthoring.ReferenceSamples.NativeDemoCamera")).FirstOrDefault(t=>t!=null);if(type==null)throw new InvalidOperationException("Reference camera assembly missing.");pivot.AddComponent(type);
                var camera=new GameObject("Camera",typeof(Camera)).GetComponent<Camera>();camera.tag="MainCamera";camera.transform.SetParent(pivot.transform,false);camera.transform.localPosition=new Vector3(data.cameraX,data.cameraY,data.cameraZ);camera.transform.LookAt(pivot.transform.position);camera.orthographic=true;camera.orthographicSize=data.cameraHalfHeight;camera.nearClipPlane=.003f;camera.farClipPlane=1200;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;camera.allowHDR=true;
                var light=new GameObject("Sun").AddComponent<Light>();light.type=LightType.Directional;light.transform.rotation=Quaternion.LookRotation(new Vector3(data.lightX,data.lightY,data.lightZ),new Vector3(data.lightUpX,data.lightUpY,data.lightUpZ));light.shadows=LightShadows.Hard;light.intensity=1;
                RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Flat;RenderSettings.ambientLight=Color.black;EditorSceneManager.SaveScene(scene,path);
            }
            finally{EditorSceneManager.CloseScene(scene,true);if(previous.IsValid())SceneManager.SetActiveScene(previous);}
        }
        static void RefreshExisting()
        {
            var previous=SceneManager.GetActiveScene();
            foreach(string path in new[]{TerrainAuthoring.Editor.TerrainSamplePaths.Root + "/TerrainDemos/TerrainShowcase.unity",TerrainAuthoring.Editor.TerrainSamplePaths.Root + "/TerrainDemos/PaletteShowcase.unity"})
            {
                if(!File.Exists(path))continue;
                var scene=SceneManager.GetSceneByPath(path);bool opened=!scene.IsValid()||!scene.isLoaded;if(opened)scene=EditorSceneManager.OpenScene(path,OpenSceneMode.Additive);
                try
                {
                    SceneManager.SetActiveScene(scene);var all=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<Component>(true)).Where(c=>c).ToArray();var terrains=all.OfType<MeshTerrain>().ToArray();
                    var generated=terrains.SelectMany(t=>t.GetComponentsInChildren<TerrainChunkView>(true)).Select(v=>v.gameObject).ToHashSet();
                    var preserved=all.Where(c=>!(c is MeshTerrain)&&!(c is TerrainGrassRenderer)&&!generated.Contains(c.gameObject)).ToDictionary(c=>GlobalObjectId.GetGlobalObjectIdSlow(c).ToString(),c=>EditorJsonUtility.ToJson(c));
                    foreach(var terrain in terrains){terrain.grassSize=Vector2.one;terrain.grassAnimationFps=0;terrain.ResetAppearance();TerrainPersistence.Reconcile(terrain,true);TerrainPersistence.Persist(terrain,path);}
                    foreach(var c in all.Where(c=>c&&preserved.ContainsKey(GlobalObjectId.GetGlobalObjectIdSlow(c).ToString())))if(EditorJsonUtility.ToJson(c)!=preserved[GlobalObjectId.GetGlobalObjectIdSlow(c).ToString()])throw new InvalidOperationException("Unrelated component changed: "+c.name);
                    EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);
                }
                finally{if(opened)EditorSceneManager.CloseScene(scene,true);}
            }
            if(previous.IsValid())SceneManager.SetActiveScene(previous);
        }
    }
}
