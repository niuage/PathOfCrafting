using System;
using UnityEngine;
namespace TerrainAuthoring
{
    public static class TerrainBakedMaterial
    {
        public static Material Create(MeshTerrain terrain,Texture texture,Material template=null)
        {
            var shader=template?template.shader:TerrainRenderingResources.Load().bakedShader;
            if(!shader||!shader.isSupported)throw new InvalidOperationException("The baked terrain shader is missing or unsupported on this device.");
            bool toolkit=shader.name=="Terrain Authoring/Baked",lit=shader.name=="Universal Render Pipeline/Lit";
            if(!toolkit&&!lit)throw new InvalidOperationException("Baked material must use Terrain Authoring/Baked or Universal Render Pipeline/Lit with a _BaseMap texture.");
            var material=template?new Material(template):new Material(shader);material.name=terrain.name+" Baked Surface";material.hideFlags=HideFlags.HideAndDontSave;
            if(!material.HasProperty("_BaseMap")){TerrainAtlasResult.DisposeObject(material);throw new InvalidOperationException("Baked material is missing its _BaseMap texture property.");}
            material.SetTexture("_BaseMap",texture);material.SetFloat("_Cutoff",.5f);
            if(lit)
            {
                material.SetFloat("_AlphaClip",1);material.SetFloat("_Surface",0);material.SetFloat("_Cull",(float)UnityEngine.Rendering.CullMode.Back);material.SetColor("_BaseColor",Color.white);
                material.EnableKeyword("_ALPHATEST_ON");material.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");material.renderQueue=2450;
            }
            else
            {
                material.SetFloat("_ToonBands",terrain.surfaceLighting.bands);material.SetColor("_ToonShadowColor",terrain.surfaceLighting.shadowColor);material.SetFloat("_ToonShadowIntensity",terrain.surfaceLighting.shadowIntensity);
                material.SetFloat("_ToonLightStrength",terrain.surfaceLighting.lightStrength);
                material.SetFloat("_ToonAmbientStrength",terrain.surfaceLighting.ambientStrength);
                material.SetFloat("_WallAmbientStrength",terrain.wallAmbientStrength);
                material.SetFloat("_WallThreshold",terrain.wallThreshold);
                material.SetFloat("_ToonBandSoftness",terrain.surfaceLighting.bandSoftness);
                material.SetFloat("_UseCloudShadows",terrain.cloudShadows?1:0);
            }
            return material;
        }
    }
}
