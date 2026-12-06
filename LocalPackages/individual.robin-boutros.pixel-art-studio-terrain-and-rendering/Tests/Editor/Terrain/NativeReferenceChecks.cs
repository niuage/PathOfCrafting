using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace TerrainAuthoring.Editor
{
    internal static class NativeReferenceChecks
    {
        static string Hash(byte[] data){using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(data)).Replace("-","").ToLowerInvariant();}
        public static void Run()
        {
            var doc=NativeReferenceImporter.Read();var sprite=Resources.Load<Texture2D>("TerrainAuthoring/GrassSprite");TerrainValidation.Require(sprite&&sprite.width==32&&sprite.height==32,"Bundled original grass sprite");
            TerrainValidation.Require(Hash(TerrainPackageFiles.ReadAllBytes(AssetDatabase.GetAssetPath(sprite)))==doc.original_sprite_sha256,"Exact original source sprite bytes");
            foreach(var image in doc.images)
            {
                string path=NativeReferenceImporter.Source+"/"+image.file+".png";TerrainValidation.Require(Hash(TerrainPackageFiles.ReadAllBytes(path))==image.png_sha256,"Native PNG checksum: "+path);
                var texture=AssetDatabase.LoadAssetAtPath<Texture2D>(path);var importer=(TextureImporter)AssetImporter.GetAtPath(path);
                TerrainValidation.Require(texture.width==image.width&&texture.height==image.height&&texture.mipmapCount==1&&importer.textureCompression==TextureImporterCompression.Uncompressed&&importer.sRGBTexture,"Native dimensions/color import: "+path);
                if(image.format==0)
                {
                    var pixels=texture.GetPixels32();var data=new byte[pixels.Length];for(int y=0;y<image.height;y++)for(int x=0;x<image.width;x++){var color=pixels[(image.height-1-y)*image.width+x];TerrainValidation.Require(color.r==color.g&&color.r==color.b,"Native L8 grayscale");data[y*image.width+x]=color.r;}
                    TerrainValidation.Require(Hash(data)==image.raw_sha256,"Every native generated L8 pixel: "+path);
                }
            }
            foreach(var source in doc.palettes)
            {
                var palette=AssetDatabase.LoadAssetAtPath<TerrainPalette>(TerrainPaletteBuilder.PaletteFolder+"/"+source.name+".asset");
                for(int i=0;i<15;i++){var a=palette.slots[i];var b=source.slots[i];TerrainValidation.Require(a.name==b.name&&a.tint==b.tint&&a.scale==b.scale&&a.grass==b.grass&&(a.texture?a.texture.name:"")==b.texture,"Native palette controls "+source.name+" / "+i);}
                TerrainValidation.Require(palette.defaultGrassSprite==sprite,"Portable palette sprite");
                if(source.name.Contains("Icey"))TerrainValidation.Require(palette.resolution==512&&palette.grassColorImages[0].width==512,"Native 512 texture grain retained");
                var dependencies=AssetDatabase.GetDependencies(AssetDatabase.GetAssetPath(palette),true).Where(path=>path.StartsWith("Assets/",StringComparison.Ordinal));TerrainValidation.Require(dependencies.All(path=>path.StartsWith("Assets/TerrainAuthoring/",StringComparison.Ordinal)),"Core palette depends on external assets");
            }
            var previous=SceneManager.GetActiveScene();
            foreach(var demo in doc.demos)
            {
                string name=demo.name=="mst_demo_scene"?"Native Terrain Demo":"Native Preset Demo";var scene=EditorSceneManager.OpenScene(NativeReferenceImporter.Root+"/"+name+".unity",OpenSceneMode.Additive);
                try
                {
                    var terrain=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<MeshTerrain>()).Single();TerrainValidation.Require(terrain.chunks.Count==demo.chunks.Length&&terrain.samplesX==demo.samplesX&&terrain.samplesZ==demo.samplesZ,"Native demo dimensions/count");
                    foreach(var source in demo.chunks)
                    {var chunk=terrain.Find(new Vector2Int(source.x,source.z));TerrainValidation.Require(chunk.shape==(TerrainShape)source.shape&&chunk.heights.SequenceEqual(source.heights)&&chunk.ground.Select(i=>(int)i).SequenceEqual(source.ground)&&chunk.walls.Select(i=>(int)i).SequenceEqual(source.walls)&&chunk.grass.Select(i=>(int)i).SequenceEqual(source.grass),"Every native saved source sample: "+name);}
                    var camera=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<Camera>()).Single();TerrainValidation.Require(camera.orthographic&&Mathf.Abs(camera.orthographicSize-demo.cameraHalfHeight)<.0001f&&Vector3.Distance(camera.transform.localPosition,new Vector3(demo.cameraX,demo.cameraY,demo.cameraZ))<.0001f,"Native camera projection/position");
                    var controller=camera.transform.parent.GetComponents<MonoBehaviour>().Single(c=>c.GetType().Name=="NativeDemoCamera");var type=controller.GetType();type.GetField("autoOrbit").SetValue(controller,false);var step=type.GetMethod("Step");var advance=type.GetMethod("Advance");var start=camera.transform.parent.localRotation;step.Invoke(controller,new object[]{1});advance.Invoke(controller,new object[]{.25f});TerrainValidation.Require(Mathf.Abs(Quaternion.Angle(start,camera.transform.parent.localRotation)-22.5f)<.001f,"Native half-second cubic camera midpoint");advance.Invoke(controller,new object[]{.25f});TerrainValidation.Require(Mathf.Abs(Quaternion.Angle(start,camera.transform.parent.localRotation)-45)<.001f,"Native Q/E 45-degree step");step.Invoke(controller,new object[]{-1});advance.Invoke(controller,new object[]{.5f});TerrainValidation.Require(Quaternion.Angle(start,camera.transform.parent.localRotation)<.001f,"Native reverse step");
                    type.GetField("autoOrbit").SetValue(controller,true);advance.Invoke(controller,new object[]{1f});TerrainValidation.Require(Mathf.Abs(Quaternion.Angle(start,camera.transform.parent.localRotation)-15)<.001f,"Native optional orbit 15 degrees/second");
                }
                finally{EditorSceneManager.CloseScene(scene,true);}
            }
            if(previous.IsValid())SceneManager.SetActiveScene(previous);
        }
    }
}
