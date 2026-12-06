using System;
using UnityEngine;
namespace TerrainAuthoring
{
    public static class TerrainGrass
    {
        const int GeneratorVersion=3;
        [Serializable] struct PlacementAppearance { public float[] scales; public bool[] textures; }
        public static string SourceHash(MeshTerrain t,TerrainChunkData c) => SourceHash(t,c,t.SourceHash(c));
        public static string SourceHash(MeshTerrain t,TerrainChunkData c,string sourceHash)
        {
            t.EnsureAppearance();
            // Tints/base-color switches are shader uniforms. Only scales and eligibility affect generated instances.
            var placement=new PlacementAppearance{scales=t.appearance.scales,textures=t.appearance.grassTextures};
            string crisp=t.blendMode==TerrainBlend.CrispPatches?"|Crisp|"+t.blendNoiseStrength.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"|"+t.blendNoiseScale.ToString("R",System.Globalization.CultureInfo.InvariantCulture):"";
            using(TerrainPerformance.Measure(TerrainWorkPhase.Hashing))return Hash128.Compute(sourceHash+"|Grass"+GeneratorVersion+"|"+t.seed+"|"+t.grassEnabled+"|"+t.grassSubdivisions+"|"+(t.palette?t.palette.revision:0)+"|"+JsonUtility.ToJson(placement)+crisp).ToString();
        }
        public static void Generate(MeshTerrain t,TerrainChunkData c,TerrainCachedChunk cache) => Generate(t,c,cache,SourceHash(t,c));
        public static void Generate(MeshTerrain t,TerrainChunkData c,TerrainCachedChunk cache,string grassHash)
        {
            if(!t.grassEnabled||!t.palette){cache.grass.Clear();cache.grass.TrimExcess();cache.grassRevision++;}
            else TerrainGeneration.Build(t,c,null,cache);
            cache.grassHash=grassHash;
        }
        public static TerrainCell Cell(MeshTerrain t,TerrainChunkData c,int x,int z)
        {
            int a=z*t.samplesX+x;var cell=new TerrainCell(c.heights[a],c.heights[a+1],c.heights[a+t.samplesX],c.heights[a+t.samplesX+1],t.EffectiveThreshold(c));cell.Generate();return cell;
        }
        public static bool Visible(MeshTerrain t,TerrainChunkData c,Vector3 localNormal)
        {
            float threshold=t.wallThreshold;if((c.shape==TerrainShape.SemiRound||c.shape==TerrainShape.Spherical)&&threshold<=0)threshold-=1.5f;
            return t.transform.TransformDirection(localNormal).normalized.y>threshold;
        }
        public static bool TryCandidate(MeshTerrain t,TerrainChunkData c,int x,int z,TerrainCell cell,TerrainMaterialAssignment materials,float px,float pz,out TerrainGrassInstance instance)
        {
            t.EnsureAppearance();instance=default;var rule=c.grass[z*t.samplesX+x];if(rule==GrassRule.Disabled)return false;
            for(int k=0;k<cell.points.Count;k+=3)
            {
                if(!cell.floors[k])continue;
                var p=cell.points[k];var q=cell.points[k+1];var r=cell.points[k+2];
                if(!Barycentric(px,pz,p,q,r,out var w))continue;
                var edge=cell.edges[k]*w.x+cell.edges[k+1]*w.y+cell.edges[k+2]*w.z;
                if(edge.y>0||edge.x>.5f)return false;
                Vector4 first=Vector4.zero,second=Vector4.zero;
                for(int j=0;j<3;j++)
                {materials.Evaluate(cell.points[k+j],cell.edges[k+j],true,out var c0,out var c1,out _,out _);first+=c0*w[j];second+=c1*w[j];}
                int slot=TerrainMaterialAssignment.Decode(first,second);
                if(t.blendMode==TerrainBlend.CrispPatches)
                {
                    var local=new Vector2((c.coordinate.x*t.Stride.x+x+px)*t.cellSize.x,(c.coordinate.y*t.Stride.y+z+pz)*t.cellSize.y);
                    slot=materials.CrispSurface(new Vector2(px,pz),local,t.blendNoiseStrength,t.blendNoiseScale);
                }
                // Base grass is always eligible; Forced bypasses texture eligibility,
                // including void, but never the cell mask or geometric exclusion.
                if(rule!=GrassRule.Forced&&(slot>=15||(slot!=0&&!t.appearance.grassTextures[slot])))return false;
                var normal=Vector3.Cross(Vector3.Scale(r-p,new Vector3(t.cellSize.x,1,t.cellSize.y)),Vector3.Scale(q-p,new Vector3(t.cellSize.x,1,t.cellSize.y))).normalized;
                instance=new TerrainGrassInstance{position=new Vector3((x+px)*t.cellSize.x,p.y*w.x+q.y*w.y+r.y*w.z,(z+pz)*t.cellSize.y),normal=normal,color=SampleColor(t,new Vector3((x+px)*t.cellSize.x,0,(z+pz)*t.cellSize.y),slot),style=slot<15?slot:5,forced=rule==GrassRule.Forced};
                return true;
            }
            return false;
        }
        public static Color SampleColor(MeshTerrain t,Vector3 position,int slot)
        {
            t.EnsureAppearance();int image=slot<15?slot:0;
            var images=t.palette.grassColorImages;var source=images!=null&&images.Length>image?images[image]:null;if(source==null||source.srgbPixels==null||source.srgbPixels.Length==0)return Color.white;
            float scale=t.appearance.scales[slot<15?slot:5];
            float u=Mathf.Abs(Mathf.Clamp01(position.x/(t.Stride.x*t.cellSize.x))*scale%1),v=Mathf.Abs(Mathf.Clamp01(position.z/(t.Stride.y*t.cellSize.y))*scale%1);
            return source.Sample(u,v);
        }
        public static bool Barycentric(float x,float z,Vector3 a,Vector3 b,Vector3 c,out Vector3 weight)
        {
            float det=(b.z-c.z)*(a.x-c.x)+(c.x-b.x)*(a.z-c.z);
            if(Mathf.Abs(det)<1e-8f){weight=default;return false;}
            float u=((b.z-c.z)*(x-c.x)+(c.x-b.x)*(z-c.z))/det;
            float v=((c.z-a.z)*(x-c.x)+(a.x-c.x)*(z-c.z))/det;weight=new Vector3(u,v,1-u-v);
            return u>=0 && v>=0 && u+v<=1;
        }
    }
}
