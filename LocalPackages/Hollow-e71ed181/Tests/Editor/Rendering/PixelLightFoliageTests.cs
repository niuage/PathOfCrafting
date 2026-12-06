using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace PixelDemo.Rendering.Tests
{
    public sealed class PixelLightFoliageTests
    {
        [UnityTest]
        public IEnumerator FoliageReceivesNearbyVolumeLightingAndOccludesHiddenLights()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            var oldDefault = GraphicsSettings.defaultRenderPipeline;
            var oldQuality = QualitySettings.renderPipeline;
            bool oldAsync = ShaderUtil.allowAsyncCompilation;
            var scene = EditorSceneManager.NewPreviewScene();
            var owned = new List<Object>();
            T Own<T>(T value) where T : Object { owned.Add(value); return value; }
            GameObject Place(string name)
            {
                var go = new GameObject(name); SceneManager.MoveGameObjectToScene(go,scene); go.layer=31; return go;
            }
            var renderer = Own(ScriptableObject.CreateInstance<UniversalRendererData>());
            var feature = Own(ScriptableObject.CreateInstance<PixelRendererFeature>());
            feature.settings.width=feature.settings.height=128;
            renderer.rendererFeatures.Add(feature);
            var pipeline = Own(UniversalRenderPipelineAsset.Create(renderer));
            var wallMaterial = Own(new Material(Shader.Find("Universal Render Pipeline/Lit")));
            wallMaterial.SetColor("_BaseColor",Color.black);
            wallMaterial.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF"); wallMaterial.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            var wall=GameObject.CreatePrimitive(PrimitiveType.Quad); SceneManager.MoveGameObjectToScene(wall,scene); wall.layer=31;
            wall.transform.position=new Vector3(0,0,2); wall.transform.localScale=Vector3.one*20;
            wall.GetComponent<MeshRenderer>().sharedMaterial=wallMaterial;
            var volume=GameObject.CreatePrimitive(PrimitiveType.Cube); SceneManager.MoveGameObjectToScene(volume,scene); volume.layer=31;
            volume.transform.localScale=Vector3.one*6;
            var lightMaterial=Own(new Material(Shader.Find("Pixel Art/Volume Light")));
            lightMaterial.SetColor("_LightColor",Color.red); lightMaterial.SetFloat("_LightSteps",0); lightMaterial.SetFloat("_HaloSteps",0);
            lightMaterial.SetFloat("_Falloff",1); lightMaterial.SetFloat("_HaloSize",.8f);
            volume.GetComponent<MeshRenderer>().sharedMaterial=lightMaterial;
            var camera=Place("Foliage light regression camera").AddComponent<Camera>();
            camera.enabled=false; camera.scene=scene; camera.cullingMask=1<<31;
            camera.transform.position=new Vector3(0,0,-6); camera.orthographicSize=2; camera.fieldOfView=55;
            camera.nearClipPlane=.1f; camera.farClipPlane=30; camera.allowHDR=false;
            camera.clearFlags=CameraClearFlags.SolidColor; camera.backgroundColor=Color.black;
            var sun=Place("Foliage fixture sun").AddComponent<Light>();
            sun.type=LightType.Directional; sun.cullingMask=1<<31; sun.intensity=1;
            sun.transform.rotation=Quaternion.Euler(40,0,0);
            var sprite=Own(new Texture2D(16,16,TextureFormat.RGBA32,false,true));
            var texels=new Color[256];
            for(int y=0;y<16;y++)for(int x=0;x<16;x++) texels[y*16+x]=new Color(1,1,1,x<5||x>10?1:0);
            sprite.SetPixels(texels); sprite.Apply(); sprite.filterMode=FilterMode.Point;
            var sprites=Own(new Texture2DArray(16,16,1,TextureFormat.RGBA32,false,true));
            sprites.SetPixels(texels,0); sprites.Apply(); sprites.filterMode=FilterMode.Point;
            var grassMesh=Own(new Mesh());
            grassMesh.vertices=new[]{new Vector3(-.5f,0,0),new Vector3(.5f,0,0),new Vector3(-.5f,1,0),new Vector3(.5f,1,0)};
            grassMesh.uv=new[]{Vector2.zero,Vector2.right,Vector2.up,Vector2.one};
            grassMesh.triangles=new[]{0,2,1,2,3,1,0,1,2,2,1,3}; grassMesh.RecalculateBounds();
            var leafMesh=Own(new Mesh());
            leafMesh.vertices=new Vector3[4]; leafMesh.normals=new[]{Vector3.back,Vector3.back,Vector3.back,Vector3.back};
            leafMesh.uv=grassMesh.uv;
            leafMesh.uv2=new[]{new Vector2(-1,-1),new Vector2(1,-1),new Vector2(-1,1),new Vector2(1,1)};
            leafMesh.colors=new[]{Color.gray,Color.gray,Color.gray,Color.gray}; leafMesh.triangles=grassMesh.triangles;
            leafMesh.bounds=new Bounds(Vector3.zero,Vector3.one*6);
            var foliage=Place("Foreground foliage"); var filter=foliage.AddComponent<MeshFilter>(); var foliageRenderer=foliage.AddComponent<MeshRenderer>();
            var matrices=new Matrix4x4[1]; Material instancedMaterial=null; MaterialPropertyBlock properties=null; bool instanced=false;
            void DrawGrass(ScriptableRenderContext context,Camera target)
            {
                if(target==camera && instanced)
                    Graphics.DrawMeshInstanced(grassMesh,0,instancedMaterial,matrices,1,properties,ShadowCastingMode.Off,false,31,camera,LightProbeUsage.Off);
            }
            try
            {
                ShaderUtil.allowAsyncCompilation=false;
                GraphicsSettings.defaultRenderPipeline=QualitySettings.renderPipeline=pipeline;
                RenderPipelineManager.beginCameraRendering+=DrawGrass;
                yield return null; yield return null;
                foreach(int samples in new[]{1,4})
                foreach(bool perspective in new[]{false,true})
                {
                    pipeline.msaaSampleCount=samples; camera.allowMSAA=samples>1; camera.orthographic=!perspective;
                    foreach(string shaderName in new[]{"PixelDemo/Leaf Cards","Terrain Authoring/Grass","Custom/GrassBlade"})
                    {
                        bool leaves=shaderName=="PixelDemo/Leaf Cards";
                        var material=Own(new Material(Shader.Find(shaderName))); material.enableInstancing=true;
                        material.SetTexture("_LeafTexture",sprite); material.SetTexture("_GrassTexture",sprite); material.SetTexture("_GrassTextures",sprites);
                        material.SetColor("_BaseColor",Color.green); material.SetColor("_Color2",Color.green); material.SetColor("_Color3",Color.green);
                        material.SetFloat("_WindStrength",0); material.SetFloat("_WindSwayAngle",0); material.SetFloat("_AccentEnabled",0);
                        material.SetFloat("_CardSize",1);
                        for(int p=0;p<material.passCount;p++)ShaderUtil.CompilePass(material,p,true);
                        filter.sharedMesh=leaves?leafMesh:grassMesh; foliageRenderer.sharedMaterial=material;
                        foliage.transform.position=new Vector3(0,leaves?0:-1,-3.5f);
                        foliage.transform.localScale=Vector3.one*(leaves?1:2);
                        matrices[0]=foliage.transform.localToWorldMatrix;
                        properties=new MaterialPropertyBlock();
                        properties.SetVector("_GrassCameraBack",-camera.transform.forward); properties.SetVector("_GrassCameraRight",camera.transform.right);
                        properties.SetMatrix("_GrassWorldToTerrain",Matrix4x4.identity);
                        properties.SetColor("_GrassTint1",Color.green); properties.SetVector("_GrassBase0",Vector4.one);
                        properties.SetColor("_InstanceColor",Color.green); properties.SetVector("_InstanceNormal",new Vector4(0,1,0,1));
                        properties.SetVector("_InstanceStyle",Vector4.zero); properties.SetFloat("_AnimateGrass",0);
                        properties.SetColor("_BaseColor",Color.green); properties.SetColor("_Color2",Color.green); properties.SetColor("_Color3",Color.green);
                        foliageRenderer.SetPropertyBlock(properties);
                        foreach(bool useInstancing in leaves?new[]{false}:new[]{false,true})
                        {
                            instanced=useInstancing; foliageRenderer.enabled=!instanced;
                            if(instanced)
                            {
                                properties.SetVectorArray("_InstanceColor",new[]{new Vector4(0,1,0,1)});
                                properties.SetVectorArray("_InstanceNormal",new[]{new Vector4(0,1,0,1)});
                                properties.SetVectorArray("_InstanceStyle",new[]{Vector4.zero});
                            }
                            instancedMaterial=material;
                            string label=$"{shaderName}, instanced={instanced}, perspective={perspective}, MSAA={samples}";
                            volume.transform.position=Vector3.zero; volume.transform.localScale=Vector3.one*6;
                            volume.SetActive(false); var baseline=Capture(camera,samples);
                            float maximumGreen=0; foreach(var c in baseline)maximumGreen=Mathf.Max(maximumGreen,c.g);
                            // Partially covered MSAA edge pixels can legitimately mix visible
                            // light through the uncovered samples. Compare solid card pixels.
                            bool Solid(Color c)=>c.g>.01f && c.g>=maximumGreen*.98f && c.g>c.r+.01f;
                            int foliagePixels=0; foreach(var c in baseline) if(Solid(c))foliagePixels++;
                            Assert.That(foliagePixels,Is.GreaterThan(20),"Fixture must render actual cutout foliage: "+label);
                            volume.SetActive(true);
                            foreach(bool haloOnly in new[]{false,true})
                            {
                                lightMaterial.SetFloat("_Intensity",haloOnly?0:1);
                                lightMaterial.SetFloat("_HaloIntensity",haloOnly?1:0);
                                for(int p=0;p<lightMaterial.passCount;p++)ShaderUtil.CompilePass(lightMaterial,p,true);
                                var lit=Capture(camera,samples); int lightPixels=0;
                                for(int i=0;i<lit.Length;i++)
                                {
                                    if(Solid(baseline[i]))
                                        Assert.That(lit[i].r,Is.LessThanOrEqualTo(baseline[i].r+.02f),"Light must not project over foreground cutout pixels: "+label+", halo="+haloOnly);
                                    if(lit[i].r>baseline[i].r+.08f)lightPixels++;
                                }
                                Assert.That(lightPixels,Is.GreaterThan(100),"Lighting remains visible through alpha holes and around foliage: "+label+", halo="+haloOnly);
                            }
                            volume.transform.position=new Vector3(0,2,-4.5f); volume.transform.localScale=Vector3.one*8;
                            lightMaterial.SetFloat("_Intensity",2); lightMaterial.SetFloat("_HaloIntensity",0);
                            var received=Capture(camera,samples); int receivingPixels=0;
                            for(int i=0;i<received.Length;i++)
                                if(Solid(baseline[i]) && received[i].r>baseline[i].r+.03f)receivingPixels++;
                            Assert.That(receivingPixels,Is.GreaterThan(foliagePixels*.5f),"Nearby light must illuminate visible foliage using its own normals: "+label);
                            // A forward-only third-party shader with no receiver pass must
                            // still hide terrain lighting, as before this receiving feature.
                            material.SetShaderPassEnabled("PixelLightReceiver",false);
                            var unsupported=Capture(camera,samples);
                            for(int i=0;i<unsupported.Length;i++)if(Solid(baseline[i]))
                                Assert.That(unsupported[i].r,Is.LessThanOrEqualTo(baseline[i].r+.02f),"Missing receiver data must preserve occlusion: "+label);
                            material.SetShaderPassEnabled("PixelLightReceiver",true);
                        }
                    }
                }
            }
            finally
            {
                RenderPipelineManager.beginCameraRendering-=DrawGrass;
                GraphicsSettings.defaultRenderPipeline=oldDefault; QualitySettings.renderPipeline=oldQuality;
                ShaderUtil.allowAsyncCompilation=oldAsync;
                EditorSceneManager.ClosePreviewScene(scene);
                for(int i=owned.Count-1;i>=0;i--)if(owned[i])Object.DestroyImmediate(owned[i]);
            }
            yield return null;
        }
        static Color[] Capture(Camera camera,int samples)
        {
            var target=RenderTexture.GetTemporary(128,128,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear,samples);
            var image=new Texture2D(128,128,TextureFormat.RGBA32,false,true); var previous=RenderTexture.active;
            try
            {
                RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=target});
                RenderTexture.active=target; image.ReadPixels(new Rect(0,0,128,128),0,0);image.Apply();return image.GetPixels();
            }
            finally{RenderTexture.active=previous;RenderTexture.ReleaseTemporary(target);Object.DestroyImmediate(image);}
        }
    }
}
