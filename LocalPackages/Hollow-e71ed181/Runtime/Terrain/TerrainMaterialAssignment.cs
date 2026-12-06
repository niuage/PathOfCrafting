// Port of marching_squares_terrain_vertex_color_helper.gd at the pinned revision.
// See Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Runtime/Terrain/Resources/TerrainAuthoring/SourceLicense.txt (MIT).
using UnityEngine;

namespace TerrainAuthoring
{
    public sealed class TerrainMaterialAssignment
    {
        readonly TerrainBlend mode;
        readonly float[] heights=new float[4];
        readonly byte[] ground=new byte[4],walls=new byte[4];
        readonly int low,high;
        readonly float min,max;
        readonly bool boundary,hasBlendWalls;
        readonly int materialA,materialB,materialC;
        public TerrainMaterialAssignment(MeshTerrain t,TerrainChunkData chunk,int x,int z)
        {
            mode=t.blendMode;int a=z*t.samplesX+x;int[] indices={a,a+1,a+t.samplesX,a+t.samplesX+1};
            int lo=0,hi=0;
            for(int i=0;i<4;i++)
            {heights[i]=chunk.heights[indices[i]];ground[i]=chunk.ground[indices[i]];walls[i]=chunk.walls[indices[i]];if(heights[i]<heights[lo])lo=i;if(heights[i]>heights[hi])hi=i;}
            low=lo;high=hi;min=heights[low];max=heights[high];float threshold=t.EffectiveThreshold(chunk);
            boundary=max-min>threshold;float blendThreshold=threshold*1.25f;
            hasBlendWalls=!(Mathf.Abs(heights[0]-heights[1])<blendThreshold&&Mathf.Abs(heights[0]-heights[2])<blendThreshold&&Mathf.Abs(heights[1]-heights[3])<blendThreshold&&Mathf.Abs(heights[2]-heights[3])<blendThreshold);
            // Native insertion order breaks equal-count ties; cells have at most four IDs.
            var ids=new int[4];var counts=new int[4];int count=0;
            foreach(int id in ground)
            {int found=-1;for(int i=0;i<count;i++)if(ids[i]==id){found=i;break;}if(found<0){found=count;ids[count++]=id;}counts[found]++;}
            for(int i=1;i<count;i++){int id=ids[i],n=counts[i],j=i-1;while(j>=0&&counts[j]<n){ids[j+1]=ids[j];counts[j+1]=counts[j];j--;}ids[j+1]=id;counts[j+1]=n;}
            materialA=ids[0];materialB=count>1?ids[1]:ids[0];materialC=count>2?ids[2]:materialB;
        }
        public static Vector4 Encode(int id,bool second)
        {var color=Vector4.zero;color[second?id%4:id/4]=1;return color;}
        public static int Dominant(Vector4 color)
        {int best=0;for(int i=1;i<4;i++)if(color[i]>color[best])best=i;return best;}
        public static int Decode(Vector4 first,Vector4 second)=>Dominant(first)*4+Dominant(second);
        Vector4 Interpolate(Vector3 p,byte[] source,bool second,bool diagonal=false)
        {
            if(mode==TerrainBlend.HardSquares)return Encode(source[0],second);
            if(diagonal)
            {
                var ad=(Encode(source[0],second)+Encode(source[3],second))*.5f;var bc=(Encode(source[1],second)+Encode(source[2],second))*.5f;var result=Vector4.Min(ad,bc);
                for(int i=0;i<4;i++)if(ad[i]>.99f||bc[i]>.99f)result[i]=1;return result;
            }
            Vector4 color;
            if(boundary)
            {
                float factor=Mathf.Clamp01((p.y-min)/(max-min));var lower=Encode(source[low],second);var upper=Encode(source[high],second);
                color=factor<.3f?lower:factor>.7f?upper:Vector4.Lerp(lower,upper,(factor-.3f)/.4f);
            }
            else color=Vector4.Lerp(Vector4.Lerp(Encode(source[0],second),Encode(source[1],second),p.x),Vector4.Lerp(Encode(source[2],second),Encode(source[3],second),p.x),p.z);
            var dominant=Vector4.zero;dominant[Dominant(color)]=1;return dominant;
        }
        public void Evaluate(Vector3 p,Vector2 edge,bool floor,out Vector4 color0,out Vector4 color1,out Vector4 geometry,out Vector4 blend)
        {
            var source=floor?ground:walls;color0=Interpolate(p,source,false);color1=Interpolate(p,source,true);
            geometry=new Vector4(floor?1:0,floor&&edge.y>0?1:0,floor&&edge.x>0?1:0,Decode(Interpolate(p,walls,false),Interpolate(p,walls,true)));
            float wa=0,wb=0,wc=0;float[] cornerWeights={(1-p.x)*(1-p.z),p.x*(1-p.z),(1-p.x)*p.z,p.x*p.z};
            for(int i=0;i<4;i++){if(source[i]==materialA)wa+=cornerWeights[i];else if(source[i]==materialB)wb+=cornerWeights[i];else if(source[i]==materialC)wc+=cornerWeights[i];}
            float total=wa+wb+wc;if(total>.001f){wa/=total;wb/=total;}
            blend=new Vector4((materialA+materialB*16)/255f,materialC/15f,wa,hasBlendWalls&&floor?2:wb);
            if(mode==TerrainBlend.CrispPatches&&floor)
                blend=new Vector4((ground[0]+ground[1]*16)/255f,(ground[2]+ground[3]*16)/255f,p.x,p.z);
        }
        internal int CrispSurface(Vector2 cellPosition,Vector2 terrainPosition,float strength,float scale)
            =>TerrainCrispPatches.Select(new Unity.Mathematics.int4(ground[0],ground[1],ground[2],ground[3]),new Unity.Mathematics.float2(cellPosition.x,cellPosition.y),new Unity.Mathematics.float2(terrainPosition.x,terrainPosition.y),strength,scale);
    }
}
