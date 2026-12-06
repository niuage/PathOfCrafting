using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace PixelDemo.Atmosphere.Tests
{
    public sealed class LightningRenderTests
    {
        Scene scene;
        readonly List<Object> owned=new();
        RenderPipelineAsset oldDefault,oldQuality;
        Light oldSun,sun;
        Camera camera;
        PixelAtmosphere atmosphere;
        AtmosphereRainSettings settings;
        GameObject ground,cube;
        bool oldAsync;
        T Own<T>(T value) where T:Object {owned.Add(value);return value;}
        GameObject Place(string name){var go=new GameObject(name);SceneManager.MoveGameObjectToScene(go,scene);go.layer=31;return go;}

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode,Is.False);
            oldDefault=GraphicsSettings.defaultRenderPipeline;oldQuality=QualitySettings.renderPipeline;oldSun=RenderSettings.sun;
            oldAsync=ShaderUtil.allowAsyncCompilation;ShaderUtil.allowAsyncCompilation=false;
            scene=EditorSceneManager.NewPreviewScene();
            var renderer=Own(ScriptableObject.CreateInstance<UniversalRendererData>());
            var pipeline=Own(UniversalRenderPipelineAsset.Create(renderer));pipeline.msaaSampleCount=1;
            var serialized=new SerializedObject(pipeline);
            serialized.FindProperty("m_MainLightShadowsSupported").boolValue=true;
            serialized.FindProperty("m_SoftShadowsSupported").boolValue=true;
            var any=serialized.FindProperty("m_AnyShadowsSupported");if(any!=null)any.boolValue=true;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            pipeline.mainLightShadowmapResolution=2048;pipeline.shadowDistance=40;pipeline.shadowCascadeCount=1;
            var material=Own(new Material(Shader.Find("Universal Render Pipeline/Lit")));
            material.SetColor("_BaseColor",new Color(.2f,.2f,.2f));material.SetFloat("_Smoothness",0);
            material.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");material.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            ground=Solid("Shadow ground",new Vector3(0,-.1f,0),new Vector3(12,.2f,12),material);
            cube=Solid("Shadow caster",new Vector3(0,1,0),new Vector3(1.5f,2,1.5f),material);
            camera=Place("Lightning regression camera").AddComponent<Camera>();camera.scene=scene;camera.enabled=false;
            camera.orthographic=true;camera.orthographicSize=4.5f;camera.aspect=1;camera.nearClipPlane=.1f;camera.farClipPlane=40;
            camera.transform.SetPositionAndRotation(new Vector3(0,8,-8),Quaternion.Euler(45,0,0));
            camera.cullingMask=1<<31;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;
            camera.allowHDR=camera.allowMSAA=false;camera.GetUniversalAdditionalCameraData().renderShadows=true;
            sun=Place("Ordinary sun").AddComponent<Light>();sun.type=LightType.Directional;sun.cullingMask=1<<31;
            sun.color=Color.white;sun.intensity=.15f;sun.transform.rotation=Quaternion.Euler(60,10,0);sun.shadows=LightShadows.Soft;
            RenderSettings.sun=sun;
            settings=Own(ScriptableObject.CreateInstance<AtmosphereRainSettings>());
            settings.rain=true;settings.lightning=true;settings.lightningDuration=2;settings.doubleFlashChance=0;
            settings.lightningElevation=new Vector2(45,45);settings.lightningColor=Color.white;
            atmosphere=Place("Lightning provider").AddComponent<PixelAtmosphere>();atmosphere.atmosphereRainSettings=settings;
            var clouds=Place("Neutral cloud provider").AddComponent<CloudShadowManager>();clouds.ambientColor=new Color(.2f,.2f,.2f);
            GraphicsSettings.defaultRenderPipeline=QualitySettings.renderPipeline=pipeline;
            yield return null;yield return null;Capture();
        }
        GameObject Solid(string name,Vector3 position,Vector3 scale,Material material)
        {
            var go=GameObject.CreatePrimitive(PrimitiveType.Cube);SceneManager.MoveGameObjectToScene(go,scene);go.name=name;go.layer=31;
            go.transform.position=position;go.transform.localScale=scale;go.GetComponent<MeshRenderer>().sharedMaterial=material;
            Object.DestroyImmediate(go.GetComponent<Collider>());return go;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            RenderSettings.sun=oldSun;GraphicsSettings.defaultRenderPipeline=oldDefault;QualitySettings.renderPipeline=oldQuality;
            if(scene.IsValid())EditorSceneManager.ClosePreviewScene(scene);
            foreach(var value in owned)if(value)Object.DestroyImmediate(value);owned.Clear();
            ShaderUtil.allowAsyncCompilation=oldAsync;yield return null;
        }

        [Test]
        public void FlashSelectsARealShadowCastingLightAndRestoresTheNormalScene()
        {
            RenderSettings.sun=sun;
            var ordinary=Capture();Assert.That(atmosphere.PreviewLightning(),Is.True);
            PixelLightningRendering.BeginCamera(camera);var flash=RenderSettings.sun;PixelLightningRendering.EndCamera();
            Assert.That(flash.shadows,Is.EqualTo(LightShadows.Hard));
            var shadowed=Capture();flash.shadows=LightShadows.None;var unshadowed=Capture();
            int shadows=0,brightened=0;
            for(int i=0;i<ordinary.Length;i++)
            {
                if(unshadowed[i].r-shadowed[i].r>.025f)shadows++;
                if(shadowed[i].b-ordinary[i].b>.04f)brightened++;
            }
            Assert.That(shadows,Is.GreaterThan(30),"The temporary main light must render an actual shadow map");
            Assert.That(brightened,Is.GreaterThan(200),"The flash must light the scene geometry");
            Assert.That(RenderSettings.sun,Is.SameAs(sun));Assert.That(flash.enabled,Is.False);
            settings.lightning=false;var restored=Capture();
            Assert.That(ordinary.Zip(restored,(a,b)=>Mathf.Abs(a.r-b.r)+Mathf.Abs(a.g-b.g)+Mathf.Abs(a.b-b.b)).Count(d=>d>.01f),Is.Zero);
        }

        [Test]
        public void ActualLeafShaderHighlightsFacingClustersAndPreservesDarkGreenPockets()
        {
            RenderSettings.sun=sun;
            ground.SetActive(false);cube.SetActive(false);Assert.That(atmosphere.PreviewLightning(),Is.True);
            PixelLightningRendering.BeginCamera(camera);Vector3 direction=-RenderSettings.sun.transform.forward;PixelLightningRendering.EndCamera();
            var material=Own(new Material(Shader.Find("PixelDemo/Leaf Cards")));
            material.SetTexture("_LeafTexture",Texture2D.whiteTexture);material.SetColor("_BaseColor",new Color(.12f,.35f,.06f));
            material.SetFloat("_WindStrength",0);material.SetFloat("_RainBobbing",0);material.SetFloat("_RotationVariation",0);
            material.SetFloat("_SizeVariation",0);material.SetFloat("_ColorVariation",0);material.SetFloat("_CardSize",.45f);
            var mesh=Own(new Mesh());var vertices=new Vector3[48];var normals=new Vector3[48];var uv=new Vector2[48];var corners=new Vector2[48];var colors=new Color[48];var triangles=new int[72];
            var quad=new[]{Vector2.zero,Vector2.right,Vector2.one,Vector2.up};
            for(int i=0;i<12;i++)
            {
                for(int j=0;j<4;j++){int k=i*4+j;vertices[k]=new Vector3((i%4-1.5f)*.7f,2+(i/4)*.7f,0);normals[k]=i%2==0?direction:-direction;uv[k]=quad[j];corners[k]=quad[j]-Vector2.one*.5f;colors[k]=Color.gray;}
                int t=i*6,v=i*4;triangles[t]=v;triangles[t+1]=v+1;triangles[t+2]=v+2;triangles[t+3]=v;triangles[t+4]=v+2;triangles[t+5]=v+3;
            }
            mesh.vertices=vertices;mesh.normals=normals;mesh.uv=uv;mesh.uv2=corners;mesh.colors=colors;mesh.triangles=triangles;mesh.bounds=new Bounds(new Vector3(0,3,0),Vector3.one*10);
            var go=Place("Leaf highlight cards");go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterial=material;
            var lit=Capture();
            Assert.That(lit.Count(c=>c.b>.25f&&c.b>c.r*1.15f&&c.b>c.g*1.05f),Is.GreaterThan(30),"Facing leaf clusters should use the blue-white palette");
            Assert.That(lit.Count(c=>c.g>c.r*1.5f&&c.g>c.b*1.5f&&c.g>.005f),Is.GreaterThan(30),"Other clusters must retain dark green shading");
            settings.lightningLeafShadeColor=new Color(.7f,.15f,.2f);settings.lightningLeafMidColor=new Color(.9f,.3f,.4f);settings.lightningLeafColor=new Color(1,.6f,.65f);
            var customized=Capture();
            Assert.That(customized.Count(c=>c.r>.2f&&c.r>c.g*1.4f&&c.r>c.b*1.4f),Is.GreaterThan(30),"User palette colors must reach the actual leaf shader");
            settings.lightningLeafStrength=0;var noHighlight=Capture();
            Assert.That(noHighlight.Count(c=>c.r>.2f&&c.r>c.g*1.4f&&c.r>c.b*1.4f),Is.Zero);
        }

        Color[] Capture()
        {
            var target=RenderTexture.GetTemporary(256,256,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            var image=new Texture2D(256,256,TextureFormat.RGBA32,false,true);var previous=RenderTexture.active;
            try
            {
                RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=target});
                RenderTexture.active=target;image.ReadPixels(new Rect(0,0,256,256),0,0);image.Apply();return image.GetPixels();
            }
            finally {RenderTexture.active=previous;RenderTexture.ReleaseTemporary(target);Object.DestroyImmediate(image);}
        }
    }
}
