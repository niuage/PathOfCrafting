using System;
using System.IO;
using UnityEditor;
using UnityEngine;
namespace TerrainAuthoring.Editor
{
    public static class TerrainPaletteRecipes
    {
        public const string Source = "Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Editor/Terrain/PaletteSources";
        [Serializable] public sealed class Document {public Image[] images;public Palette[] palettes;public Demo[] demos;public string revision,original_sprite_sha256;}
        [Serializable] public sealed class Image {public string file,source,png_sha256,raw_sha256;public int width,height,format;}
        [Serializable] public sealed class Palette {public string name;public Slot[] slots;}
        [Serializable] public sealed class Slot {public string name,texture,sprite;public float scale;public Color tint;public bool grass;}
        [Serializable] public sealed class Demo {public string name;public int samplesX,samplesZ,vertical;public float cellX,cellZ,pivotX,pivotY,pivotZ,cameraX,cameraY,cameraZ,cameraSize,cameraHalfHeight,lightX,lightY,lightZ,lightUpX,lightUpY,lightUpZ;public Palette palette;public Chunk[] chunks;}
        [Serializable] public sealed class Chunk {public int x,z,shape;public float[] heights;public int[] ground,walls,grass;}
        public static Document Read()=>JsonUtility.FromJson<Document>(TerrainPackageFiles.ReadAllText(Source+"/NativeResources.json"));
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
    }
}
