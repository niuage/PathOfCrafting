#ifndef TERRAIN_AUTHORING_BILLBOARD_INCLUDED
#define TERRAIN_AUTHORING_BILLBOARD_INCLUDED
float3 TerrainBillboard(float3 vertex,float3 origin,float2 size,float3 cameraBack,float3 cameraRight)
{
    float3 back=normalize(cameraBack);
    float3 right=cross(float3(0,1,0),back);
    if(dot(right,right)<1e-8)
    {
        right=float3(cameraRight.x,0,cameraRight.z);
        if(dot(right,right)<1e-8)right=float3(1,0,0);
    }
    right=normalize(right);
    return origin+right*vertex.x*size.x+float3(0,1,0)*vertex.y*size.y+back*vertex.z*size.x;
}
#endif
