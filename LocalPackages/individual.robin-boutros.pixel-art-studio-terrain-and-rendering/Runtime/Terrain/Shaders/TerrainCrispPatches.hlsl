#ifndef TERRAIN_AUTHORING_CRISP_PATCHES_INCLUDED
#define TERRAIN_AUTHORING_CRISP_PATCHES_INCLUDED
float TerrainPatchValue(int2 cell,int slot)
{
    uint key=(uint)cell.x*0x8da6b343u^(uint)cell.y*0xd8163841u^(uint)(slot+1)*0xcb1ab31fu;
    key^=key>>16;key*=0x7feb352du;key^=key>>15;key*=0x846ca68bu;key^=key>>16;
    return (key&0xffffu)/65535.0;
}
float TerrainPatchNoise(float2 position,int slot)
{
    int2 cell=(int2)floor(position);float2 f=frac(position);f=f*f*(3-2*f);
    return lerp(lerp(TerrainPatchValue(cell,slot),TerrainPatchValue(cell+int2(1,0),slot),f.x),
        lerp(TerrainPatchValue(cell+int2(0,1),slot),TerrainPatchValue(cell+1,slot),f.x),f.y);
}
int TerrainPatchSelect(float2 packed,float2 cellPosition,float2 terrainPosition,float strength,float scale)
{
    int2 bits=(int2)round(packed*255);int4 slots=int4(bits.x&15,bits.x>>4,bits.y&15,bits.y>>4);
    if(slots.x==slots.y&&slots.x==slots.z&&slots.x==slots.w)return slots.x;
    float2 p=saturate(cellPosition);float4 weights=float4((1-p.x)*(1-p.y),p.x*(1-p.y),(1-p.x)*p.y,p.x*p.y);
    int best=15;float bestScore=-1;
    [unroll] for(int i=0;i<4;i++)
    {
        int slot=slots[i];float weight=0;
        bool repeated=false;[unroll] for(int j=0;j<4;j++)if(j<i&&slots[j]==slot)repeated=true;
        if(repeated)continue;
        [unroll] for(int k=0;k<4;k++)if(slots[k]==slot)weight+=weights[k];
        float gain=strength>0?max(.05,1+(TerrainPatchNoise(terrainPosition*scale,slot)*2-1)*saturate(strength)*2):1;
        float score=weight*gain;
        if(score>bestScore||(score==bestScore&&slot<best)){best=slot;bestScore=score;}
    }
    return best;
}
#endif
