using System;
using UnityEngine;
namespace TerrainAuthoring
{
    [Serializable]
    public sealed class TerrainAppearance
    {
        public Color[] surfaceTints=new Color[15],grassTints=new Color[15];
        public float[] scales=new float[15];
        public bool[] grassTextures=new bool[15],grassBaseColors=new bool[15];
        public TerrainAppearance(){Array.Fill(surfaceTints,Color.white);Array.Fill(grassTints,Color.white);Array.Fill(scales,1);Array.Fill(grassTextures,true);}
        public static TerrainAppearance FromPalette(TerrainPalette palette)
        {
            var value=new TerrainAppearance();if(!palette)return value;
            for(int i=0;i<15;i++)
            {
                value.scales[i]=palette.slots[i].scale;value.surfaceTints[i]=value.grassTints[i]=palette.slots[i].tint;
                value.grassTextures[i]=i==0||palette.slots[i].grass;value.grassBaseColors[i]=!palette.slots[i].texture;
            }
            return value;
        }
        // Extend legacy six-style appearances without replacing authored overrides.
        public void EnsureSlots(TerrainAppearance defaults)
        {
            Resize(ref surfaceTints,defaults.surfaceTints);Resize(ref grassTints,defaults.grassTints);
            Resize(ref scales,defaults.scales);Resize(ref grassTextures,defaults.grassTextures);Resize(ref grassBaseColors,defaults.grassBaseColors);
        }
        static void Resize<T>(ref T[] values,T[] defaults)
        {
            if(values!=null&&values.Length==15)return;
            var next=(T[])defaults.Clone();if(values!=null)Array.Copy(values,next,Math.Min(values.Length,15));values=next;
        }
        public void MergeDefaults(TerrainAppearance previous,TerrainAppearance next)
        {
            Merge(surfaceTints,previous.surfaceTints,next.surfaceTints);Merge(grassTints,previous.grassTints,next.grassTints);
            Merge(scales,previous.scales,next.scales);Merge(grassTextures,previous.grassTextures,next.grassTextures);Merge(grassBaseColors,previous.grassBaseColors,next.grassBaseColors);
        }
        static void Merge<T>(T[] values,T[] previous,T[] next)
        {
            for(int i=0;i<15;i++)if(System.Collections.Generic.EqualityComparer<T>.Default.Equals(values[i],previous[i]))values[i]=next[i];
        }
        public void ApplySurface(MaterialPropertyBlock properties)
        {
            for(int i=0;i<15;i++)properties.SetVector("_Tint"+(i+1),(Vector4)surfaceTints[i].linear);
            for(int group=0;group<4;group++){var scales4=Vector4.one;for(int j=0;j<4;j++)if(group*4+j<15)scales4[j]=scales[group*4+j];properties.SetVector("_Scales"+group,scales4);}
        }
        public void ApplyGrass(MaterialPropertyBlock properties)
        {
            for(int i=0;i<15;i++)properties.SetVector("_GrassTint"+(i+1),(Vector4)grassTints[i].linear);
            for(int group=0;group<4;group++)
            {var baseColors=Vector4.zero;var textures=Vector4.zero;for(int j=0;j<4;j++)if(group*4+j<15){baseColors[j]=grassBaseColors[group*4+j]?1:0;textures[j]=grassTextures[group*4+j]?1:0;}properties.SetVector("_GrassBase"+group,baseColors);properties.SetVector("_GrassEnabled"+group,textures);}
        }
    }
    [Serializable]
    public sealed class TerrainTextureReadback
    {
        public int width,height;
        public byte[] srgbPixels;
        public Color Sample(float u,float v)
        {int i=((int)(v*(height-1))*width+(int)(u*(width-1)))*4;return ((Color)new Color32(srgbPixels[i],srgbPixels[i+1],srgbPixels[i+2],srgbPixels[i+3])).linear;}
    }
}
