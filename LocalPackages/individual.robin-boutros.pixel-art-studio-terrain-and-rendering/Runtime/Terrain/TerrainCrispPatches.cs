using Unity.Mathematics;

namespace TerrainAuthoring
{
    // Shared by managed and Burst grass placement. Keep the shader counterpart
    // in TerrainCrispPatches.hlsl numerically equivalent, including tie order.
    internal static class TerrainCrispPatches
    {
        static float Value(int x,int z,int slot)
        {
            uint key=unchecked((uint)x*0x8da6b343u^(uint)z*0xd8163841u^(uint)(slot+1)*0xcb1ab31fu);
            key^=key>>16;key*=0x7feb352du;key^=key>>15;key*=0x846ca68bu;key^=key>>16;
            return (key&0xffffu)/65535f;
        }
        static float Noise(float2 position,int slot)
        {
            var cell=(int2)math.floor(position);var f=math.frac(position);f=f*f*(3-2*f);
            return math.lerp(math.lerp(Value(cell.x,cell.y,slot),Value(cell.x+1,cell.y,slot),f.x),
                math.lerp(Value(cell.x,cell.y+1,slot),Value(cell.x+1,cell.y+1,slot),f.x),f.y);
        }
        public static int Select(int4 slots,float2 cellPosition,float2 terrainPosition,float strength,float scale)
        {
            if(slots.x==slots.y&&slots.x==slots.z&&slots.x==slots.w)return slots.x;
            var p=math.saturate(cellPosition);
            var weights=new float4((1-p.x)*(1-p.y),p.x*(1-p.y),(1-p.x)*p.y,p.x*p.y);
            int best=15;float bestScore=-1;
            for(int i=0;i<4;i++)
            {
                int slot=slots[i];float weight=0;
                bool repeated=false;for(int j=0;j<i;j++)if(slots[j]==slot)repeated=true;
                if(repeated)continue;
                for(int j=0;j<4;j++)if(slots[j]==slot)weight+=weights[j];
                // Multiplicative noise keeps absent slots absent, and shared
                // chunk/cell edges identical regardless of their other corners.
                float gain=strength>0?math.max(.05f,1+(Noise(terrainPosition*scale,slot)*2-1)*math.saturate(strength)*2):1;
                float score=weight*gain;
                if(score>bestScore||(score==bestScore&&slot<best)){best=slot;bestScore=score;}
            }
            return best;
        }
        public static int4 Unpack(float first,float second)
        {
            int a=(int)math.round(first*255),b=(int)math.round(second*255);
            return new int4(a&15,a>>4,b&15,b>>4);
        }
    }
}
