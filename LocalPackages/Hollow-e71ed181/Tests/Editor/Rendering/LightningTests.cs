using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace PixelDemo.Atmosphere.Tests
{
    public sealed class LightningTests
    {
        AtmosphereRainSettings settings;
        [SetUp] public void SetUp() => settings = ScriptableObject.CreateInstance<AtmosphereRainSettings>();
        [TearDown] public void TearDown() => Object.DestroyImmediate(settings);

        [Test]
        public void SingleAndDoubleFlashesHonorDurationGapStrengthAndQuietInterval()
        {
            settings.lightningDuration = .4f; settings.doubleFlashChance = 0; settings.lightningInterval = new Vector2(2,2);
            var sequence = new PixelLightningSequence(17);
            sequence.Trigger(10,settings);
            Assert.That(sequence.DoubleFlash, Is.False);
            Assert.That(sequence.StrengthAt(10), Is.EqualTo(1));
            Assert.That(sequence.StrengthAt(10.2), Is.InRange(.01f,.99f));
            Assert.That(sequence.StrengthAt(10.401), Is.Zero);
            sequence.Advance(10.401,settings,true,true);
            Assert.That(sequence.NextStrikeTime, Is.EqualTo(12.401).Within(.00001));
            sequence.Advance(12.4,settings,true,true); Assert.That(sequence.StrengthAt(12.4), Is.Zero);
            sequence.Advance(12.402,settings,true,true); Assert.That(sequence.StrengthAt(12.402), Is.EqualTo(1));
            settings.doubleFlashChance=100;settings.doubleFlashGap=new Vector2(.1f,.1f);settings.secondFlashStrength=.6f;
            sequence.Trigger(20,settings); var direction=sequence.Direction;
            Assert.That(sequence.DoubleFlash, Is.True);
            Assert.That(sequence.StrengthAt(20.45), Is.Zero, "There must be a dark gap between flashes");
            Assert.That(sequence.StrengthAt(sequence.SecondFlashTime), Is.EqualTo(.6f).Within(.0001f));
            sequence.Advance(sequence.SecondFlashTime+.01,settings,true,true);
            Assert.That(sequence.Direction, Is.EqualTo(direction), "A double flash must share one direction");
            sequence.Advance(sequence.EndTime+.001,settings,true,true);
            Assert.That(sequence.NextStrikeTime, Is.GreaterThan(22.89));
            sequence.Trigger(30,settings); sequence.Advance(30.05,settings,false,true);
            Assert.That(sequence.StrengthAt(30.05), Is.Zero); Assert.That(double.IsNaN(sequence.NextStrikeTime), Is.True);
        }

        [Test]
        public void DirectionAndScheduleAreSeededAndDoNotConsumeUnityRandom()
        {
            var original=Random.state;var a=new PixelLightningSequence(42);var b=new PixelLightningSequence(42);
            settings.lightningElevation=new Vector2(30,65);
            try
            {
                var before=Random.state;Quaternion previous=Quaternion.identity;int changes=0;
                for(int i=0;i<16;i++)
                {
                    a.Trigger(i*10,settings);b.Trigger(i*10,settings);
                    Assert.That(a.Rotation, Is.EqualTo(b.Rotation)); Assert.That(a.DoubleFlash, Is.EqualTo(b.DoubleFlash));
                    Assert.That(a.Direction.y, Is.InRange(Mathf.Sin(30*Mathf.Deg2Rad)-.0001f,Mathf.Sin(65*Mathf.Deg2Rad)+.0001f));
                    if(Quaternion.Angle(previous,a.Rotation)>1)changes++;previous=a.Rotation;
                }
                Assert.That(changes, Is.GreaterThan(12));
                float actual=Random.value;Random.state=before;Assert.That(Random.value, Is.EqualTo(actual));
            }
            finally {Random.state=original;}
        }

        [Test]
        public void CameraBindingUsesHardShadowsAndRestoresSunAcrossDryViewsAndReflections()
        {
            var wet=EditorSceneManager.NewPreviewScene();var dry=EditorSceneManager.NewPreviewScene();
            var originalSun=RenderSettings.sun;var previous=Shader.GetGlobalVector("_PixelLightning");int nested=0;
            var previousWrap=Shader.GetGlobalFloat("_PixelLightningLeafWrap");settings.lightningLeafWrap=.65f;
            var previousShade=Shader.GetGlobalVector("_PixelLightningLeafShade");var previousMid=Shader.GetGlobalVector("_PixelLightningLeafMid");
            GameObject Place(string name,Scene scene){var o=new GameObject(name);SceneManager.MoveGameObjectToScene(o,scene);return o;}
            var sun=Place("Original sun",wet).AddComponent<Light>();sun.type=LightType.Directional;sun.shadows=LightShadows.Soft;sun.color=Color.yellow;sun.intensity=.2f;
            var owner=Place("Storm",wet).AddComponent<PixelAtmosphere>();owner.atmosphereRainSettings=settings;
            var camera=Place("Wet camera",wet).AddComponent<Camera>();var reflection=Place("Reflection",wet).AddComponent<Camera>();reflection.cameraType=CameraType.Reflection;
            var dryCamera=Place("Dry camera",dry).AddComponent<Camera>();settings.rain=true;settings.lightningDuration=2;settings.doubleFlashChance=0;
            Light flash=null;
            try
            {
                RenderSettings.sun=sun;Assert.That(owner.PreviewLightning(),Is.True);
                PixelLightningRendering.BeginCamera(camera);nested++;flash=RenderSettings.sun;
                Assert.That(flash,Is.Not.Null);Assert.That(flash,Is.Not.SameAs(sun));Assert.That(flash.shadows,Is.EqualTo(LightShadows.Hard));
                Assert.That(flash.enabled,Is.True);Assert.That(Shader.GetGlobalVector("_PixelLightning").x,Is.GreaterThan(0));
                Assert.That(Shader.GetGlobalFloat("_PixelLightningLeafWrap"),Is.EqualTo(.65f));
                var shade=Shader.GetGlobalVector("_PixelLightningLeafShade");var mid=Shader.GetGlobalVector("_PixelLightningLeafMid");
                Assert.That(shade.w,Is.EqualTo(settings.lightningLeafToneVariation));
                var expectedMid=QualitySettings.activeColorSpace==ColorSpace.Linear?settings.lightningLeafMidColor.linear:settings.lightningLeafMidColor;
                Assert.That(mid.x,Is.EqualTo(expectedMid.r).Within(.001f));
                var baseColor=Shader.GetGlobalVector("_PixelLightningBaseColor");
                PixelLightningRendering.BeginCamera(reflection);nested++;
                Assert.That(RenderSettings.sun,Is.SameAs(flash));Assert.That(Shader.GetGlobalVector("_PixelLightningBaseColor"),Is.EqualTo(baseColor));
                Assert.That(Shader.GetGlobalVector("_PixelLightningLeafShade"),Is.EqualTo(shade));Assert.That(Shader.GetGlobalVector("_PixelLightningLeafMid"),Is.EqualTo(mid));
                Assert.That(Shader.GetGlobalFloat("_PixelLightningLeafWrap"),Is.EqualTo(.65f));
                PixelLightningRendering.BeginCamera(dryCamera);nested++;
                Assert.That(RenderSettings.sun,Is.SameAs(sun));Assert.That(flash.enabled,Is.False);Assert.That(Shader.GetGlobalVector("_PixelLightning"),Is.EqualTo(Vector4.zero));
                Assert.That(Shader.GetGlobalFloat("_PixelLightningLeafWrap"),Is.Zero);
                PixelLightningRendering.EndCamera();nested--;Assert.That(RenderSettings.sun,Is.SameAs(flash));Assert.That(flash.enabled,Is.True);
                Assert.That(Shader.GetGlobalFloat("_PixelLightningLeafWrap"),Is.EqualTo(.65f));
                PixelLightningRendering.EndCamera();nested--;
                PixelLightningRendering.EndCamera();nested--;
                Assert.That(RenderSettings.sun,Is.SameAs(sun));Assert.That(flash.enabled,Is.False);
                Assert.That(sun.color,Is.EqualTo(Color.yellow));Assert.That(sun.intensity,Is.EqualTo(.2f));Assert.That(sun.shadows,Is.EqualTo(LightShadows.Soft));
                Assert.That(Shader.GetGlobalVector("_PixelLightning"),Is.EqualTo(previous));
                Assert.That(Shader.GetGlobalFloat("_PixelLightningLeafWrap"),Is.EqualTo(previousWrap));
                Assert.That(Shader.GetGlobalVector("_PixelLightningLeafShade"),Is.EqualTo(previousShade));Assert.That(Shader.GetGlobalVector("_PixelLightningLeafMid"),Is.EqualTo(previousMid));
                owner.StopLightning();Assert.That(owner.LightningStrength,Is.Zero);
                PixelLightningRendering.BeginCamera(camera);nested++;
                Assert.That(RenderSettings.sun,Is.SameAs(sun));
                PixelLightningRendering.EndCamera();nested--;
                RenderSettings.sun=null;
                // Unity's getter can resolve an automatic sun after the assignment is cleared.
                var automaticSun=RenderSettings.sun;
                var expected=automaticSun!=null?(QualitySettings.activeColorSpace==ColorSpace.Linear?automaticSun.color.linear:automaticSun.color)*automaticSun.intensity:Color.black;
                Assert.That(owner.PreviewLightning(),Is.True);
                PixelLightningRendering.BeginCamera(camera);nested++;
                var fallback=Shader.GetGlobalVector("_PixelLightningBaseColor");
                Assert.That(fallback.x,Is.EqualTo(expected.r).Within(.001f));Assert.That(fallback.y,Is.EqualTo(expected.g).Within(.001f));
                PixelLightningRendering.EndCamera();nested--;Assert.That(RenderSettings.sun,Is.SameAs(automaticSun));
                owner.enabled=false;Assert.That(flash==null,Is.True,"Disabling the provider must destroy its temporary light");
            }
            finally
            {
                while(nested-->0)PixelLightningRendering.EndCamera();
                RenderSettings.sun=originalSun;Shader.SetGlobalVector("_PixelLightning",previous);Shader.SetGlobalFloat("_PixelLightningLeafWrap",previousWrap);
                Shader.SetGlobalVector("_PixelLightningLeafShade",previousShade);Shader.SetGlobalVector("_PixelLightningLeafMid",previousMid);
                EditorSceneManager.ClosePreviewScene(wet);EditorSceneManager.ClosePreviewScene(dry);
            }
        }

        [Test]
        public void HighlightGpuKeepsDarkPatchesAndHonorsDirectionShadowAndResponse()
        {
            var oldFlash=Shader.GetGlobalVector("_PixelLightning");var oldColor=Shader.GetGlobalVector("_PixelLightningLeafColor");
            var oldWrap=Shader.GetGlobalFloat("_PixelLightningLeafWrap");
            var oldShade=Shader.GetGlobalVector("_PixelLightningLeafShade");var oldMid=Shader.GetGlobalVector("_PixelLightningLeafMid");
            var material=new Material(Shader.Find("Hidden/PixelDemo/Tests/Leaf lightning"));bool oldAsync=ShaderUtil.allowAsyncCompilation;
            var basis=new Color(.04f,.12f,.035f,1);
            try
            {
                ShaderUtil.allowAsyncCompilation=false;ShaderUtil.CompilePass(material,0,true);
                Shader.SetGlobalFloat("_PixelLightningLeafWrap",0);
                Shader.SetGlobalColor("_PixelLightningLeafShade",new Color(.8f,.88f,1,0));Shader.SetGlobalColor("_PixelLightningLeafMid",new Color(.8f,.88f,1));
                material.SetVector("_BlitScaleBias",new Vector4(1,1,0,0));material.SetVector("_ProbeLight",Vector3.up);
                material.SetVector("_ProbeNormal",Vector3.up);material.SetColor("_ProbeBase",basis);material.SetFloat("_ProbeShadow",1);material.SetFloat("_ProbeResponse",1);
                Shader.SetGlobalVector("_PixelLightning",new Vector4(1,1,.5f,.22f));Shader.SetGlobalColor("_PixelLightningLeafColor",new Color(.8f,.88f,1));
                Assert.That(Capture().All(c=>c.r>.6f&&c.b>.8f),Is.True);
                Shader.SetGlobalColor("_PixelLightningLeafColor",new Color(.8f,.88f,1,.6f));
                var pockets=Capture();
                Assert.That(pockets.Count(c=>c.r<.05f),Is.GreaterThan(500),"Retain green pockets even when every normal faces the light");
                Assert.That(pockets.Count(c=>c.r>.6f),Is.GreaterThan(500));
                Shader.SetGlobalColor("_PixelLightningLeafColor",new Color(.8f,.88f,1,1));
                material.SetVector("_ProbeNormal",new Vector3(.8f,.6f,0));var varied=Capture();
                Assert.That(varied.Count(c=>c.r<.05f),Is.GreaterThan(50),"Preserve dark green clusters inside the highlight");
                Assert.That(varied.Count(c=>c.r>.6f),Is.GreaterThan(50));Assert.That(Capture(),Is.EqualTo(varied));
                foreach(var normal in new[]{Vector3.down,Vector3.right})
                {material.SetVector("_ProbeNormal",normal);AssertBase(Capture());}
                material.SetVector("_ProbeNormal",Vector3.up);material.SetFloat("_ProbeShadow",0);AssertBase(Capture());
                material.SetFloat("_ProbeShadow",1);material.SetFloat("_ProbeResponse",0);AssertBase(Capture());
                material.SetFloat("_ProbeResponse",1);material.SetVector("_ProbeNormal",Vector3.right);
                Shader.SetGlobalVector("_PixelLightning",new Vector4(1,1,.25f,0));
                Shader.SetGlobalColor("_PixelLightningLeafColor",new Color(.8f,.88f,1,.6f));
                AssertBase(Capture());
                Shader.SetGlobalFloat("_PixelLightningLeafWrap",1);var wrapped=Capture();
                Assert.That(wrapped.Count(c=>c.r>.6f),Is.GreaterThan(500),"Wrap must extend highlights to side-facing clusters");
                Assert.That(wrapped.Count(c=>c.r<.05f),Is.GreaterThan(500),"Coverage must retain green pockets with wrap enabled");
                material.SetFloat("_ProbeShadow",0);AssertBase(Capture());
                material.SetFloat("_ProbeShadow",1);material.SetVector("_ProbeNormal",Vector3.down);AssertBase(Capture());
                material.SetVector("_ProbeNormal",Vector3.right);Shader.SetGlobalFloat("_PixelLightningLeafWrap",0);AssertBase(Capture());
                Shader.SetGlobalFloat("_PixelLightningLeafWrap",1);
                material.SetFloat("_ProbeResponse",1);Shader.SetGlobalVector("_PixelLightning",Vector4.zero);AssertBase(Capture());

                // Distinct blue / pale-blue / near-white tones must coexist even
                // with identical facing and a bright green underlying canopy.
                material.SetVector("_ProbeNormal",Vector3.up);material.SetColor("_ProbeBase",new Color(.5f,1.2f,.2f));
                Shader.SetGlobalVector("_PixelLightning",new Vector4(1,1,.5f,0));
                var blue=new Color(.18f,.32f,.62f,1);var pale=new Color(.45f,.6f,.85f,1);var white=new Color(.8f,.88f,1,1);
                Shader.SetGlobalColor("_PixelLightningLeafShade",blue);Shader.SetGlobalColor("_PixelLightningLeafMid",pale);Shader.SetGlobalColor("_PixelLightningLeafColor",white);
                var palette=Capture();
                foreach(var tone in new[]{blue,pale,white})
                    Assert.That(palette.Count(c=>Mathf.Abs(c.r-tone.r)+Mathf.Abs(c.g-tone.g)+Mathf.Abs(c.b-tone.b)<.001f),Is.GreaterThan(256),"Each palette tone should survive without clamping against green");
                Assert.That(Capture(),Is.EqualTo(palette),"Palette assignment must remain stable between renders");
                blue.a=0;Shader.SetGlobalColor("_PixelLightningLeafShade",blue);
                Assert.That(Capture().All(c=>Mathf.Abs(c.r-white.r)+Mathf.Abs(c.g-white.g)+Mathf.Abs(c.b-white.b)<.001f),Is.True,"Zero tone variation follows the light facing");
                material.SetColor("_ProbeBase",basis);Shader.SetGlobalVector("_PixelLightning",Vector4.zero);AssertBase(Capture());
            }
            finally {ShaderUtil.allowAsyncCompilation=oldAsync;Shader.SetGlobalVector("_PixelLightning",oldFlash);Shader.SetGlobalVector("_PixelLightningLeafColor",oldColor);Shader.SetGlobalFloat("_PixelLightningLeafWrap",oldWrap);Shader.SetGlobalVector("_PixelLightningLeafShade",oldShade);Shader.SetGlobalVector("_PixelLightningLeafMid",oldMid);Object.DestroyImmediate(material);}

            void AssertBase(Color[] colors){foreach(var c in colors){Assert.That(c.r,Is.EqualTo(basis.r).Within(.001f));Assert.That(c.g,Is.EqualTo(basis.g).Within(.001f));Assert.That(c.b,Is.EqualTo(basis.b).Within(.001f));}}
            Color[] Capture()
            {
                var target=RenderTexture.GetTemporary(64,64,0,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);
                var image=new Texture2D(64,64,TextureFormat.RGBAFloat,false,true);var active=RenderTexture.active;
                try
                {
                    using(var command=new CommandBuffer()){command.SetRenderTarget(target);command.DrawProcedural(Matrix4x4.identity,material,0,MeshTopology.Triangles,3);Graphics.ExecuteCommandBuffer(command);}
                    RenderTexture.active=target;image.ReadPixels(new Rect(0,0,64,64),0,0);image.Apply();return image.GetPixels();
                }
                finally {RenderTexture.active=active;RenderTexture.ReleaseTemporary(target);Object.DestroyImmediate(image);}
            }
        }
    }
}
