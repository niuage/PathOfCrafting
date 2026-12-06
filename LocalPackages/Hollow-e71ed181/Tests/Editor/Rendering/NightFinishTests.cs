using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace PixelDemo.Atmosphere.Tests
{
    public sealed class NightFinishTests
    {
        Material material;
        Texture2D source;
        bool oldAsync;

        [SetUp]
        public void SetUp()
        {
            oldAsync = ShaderUtil.allowAsyncCompilation; ShaderUtil.allowAsyncCompilation = false;
            material = new Material(Shader.Find("Hidden/PixelDemo/Atmosphere"));
            ShaderUtil.CompilePass(material, 2, true);
            source = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
            SetSource(new Color(.2f, .3f, .4f, 1));
            material.SetTexture("_BlitTexture", source);
            material.SetVector("_BlitScaleBias", new Vector4(1, 1, 0, 0));
            material.SetVector("_BlitTexture_TexelSize", new Vector4(1f/64, 1f/64, 64, 64));
            material.SetVector("_AtmoNightGrain", new Vector4(1, 0, 0, 0));
        }
        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(material); Object.DestroyImmediate(source);
            ShaderUtil.allowAsyncCompilation = oldAsync;
        }
        void SetSource(Color color) { source.SetPixel(0, 0, color); source.Apply(); }

        [Test]
        public void NightVignetteDarkensEdgesWithoutChangingCenterOrDay()
        {
            material.SetVector("_AtmoNightSettings", new Vector4(1, 0, 0, 0));
            var baseline = Capture();
            material.SetVector("_AtmoNightSettings", new Vector4(1, 0, 0, .4f));
            var vignette = Capture();
            Assert.That(vignette[0].r, Is.LessThan(baseline[0].r * .65f));
            Assert.That(vignette[32*64+32], Is.EqualTo(baseline[32*64+32]));
            material.SetVector("_AtmoNightSettings", new Vector4(1, 0, 0, 1));
            Assert.That(Capture()[0].r, Is.Zero.Within(.0001f));
            material.SetVector("_AtmoNightSettings", new Vector4(0, 0, 0, 1));
            foreach (var color in Capture())
            {
                Assert.That(color.r, Is.EqualTo(.2f).Within(.0001f));
                Assert.That(color.g, Is.EqualTo(.3f).Within(.0001f));
                Assert.That(color.b, Is.EqualTo(.4f).Within(.0001f));
            }
            material.SetVector("_AtmoNightSettings", new Vector4(1, 0, 0, 0));
            Assert.That(Capture(), Is.EqualTo(baseline));
        }

        [Test]
        public void RelativeGrainPreservesBlackHueAndMeanWhileProtectingDeepShadows()
        {
            material.SetVector("_AtmoNightSettings", new Vector4(1, .2f, 0, 0));
            SetSource(Color.black);
            foreach (var color in Capture()) Assert.That(color, Is.EqualTo(Color.black));

            var basis = new Color(.2f, .3f, .4f, 1);SetSource(basis);
            material.SetVector("_AtmoNightSettings", new Vector4(1, 0, 0, 0));var baseline = Capture()[0];
            material.SetVector("_AtmoNightSettings", new Vector4(1, .2f, 0, 0));var grain = Capture();
            float sum = 0, min = float.MaxValue, max = 0;
            foreach (var color in grain)
            {
                float gain = color.r / baseline.r;sum += gain;min = Mathf.Min(min,gain);max = Mathf.Max(max,gain);
                Assert.That(color.g / baseline.g, Is.EqualTo(gain).Within(.003f));
                Assert.That(color.b / baseline.b, Is.EqualTo(gain).Within(.003f));
            }
            Assert.That(sum/grain.Length, Is.EqualTo(1).Within(.01f), "Grain should not lift average brightness");
            Assert.That(max-min, Is.GreaterThan(.1f), "The grain control must still produce visible contrast");
            Assert.That(min, Is.GreaterThan(.79f));Assert.That(max, Is.LessThan(1.21f));

            SetSource(new Color(.001f,.001f,.001f,1));var deep = Capture();
            float deepMin=float.MaxValue,deepMax=0;
            foreach(var color in deep){deepMin=Mathf.Min(deepMin,color.r);deepMax=Mathf.Max(deepMax,color.r);}
            Assert.That((deepMax-deepMin)/.001f, Is.LessThan(.005f), "Protect near-black pixels from visible sparkles");
        }

        [Test]
        public void GrainPatternIsRepeatableChangesWithFrameAndRespectsPixelSize()
        {
            material.SetVector("_AtmoNightSettings", new Vector4(1, .2f, 0, 0));var first=Capture();
            Assert.That(Capture(), Is.EqualTo(first));
            material.SetVector("_AtmoNightSettings", new Vector4(1, .2f, 1, 0));Assert.That(Capture(), Is.Not.EqualTo(first));
            material.SetVector("_AtmoNightGrain", new Vector4(2,0,0,0));var coarse=Capture();
            Assert.That(coarse[0], Is.EqualTo(coarse[1]));Assert.That(coarse[0], Is.EqualTo(coarse[64]));Assert.That(coarse[0], Is.EqualTo(coarse[65]));
            material.SetVector("_AtmoNightSettings", new Vector4(1,0,1,0));var clean=Capture();
            foreach(var color in clean) Assert.That(color, Is.EqualTo(clean[0]));
        }

        Color[] Capture()
        {
            var target = RenderTexture.GetTemporary(64, 64, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var image = new Texture2D(64, 64, TextureFormat.RGBAFloat, false, true);
            var active = RenderTexture.active;
            try
            {
                using (var command = new CommandBuffer())
                {
                    command.SetRenderTarget(target);
                    command.DrawProcedural(Matrix4x4.identity, material, 2, MeshTopology.Triangles, 3);
                    Graphics.ExecuteCommandBuffer(command);
                }
                RenderTexture.active = target; image.ReadPixels(new Rect(0, 0, 64, 64), 0, 0); image.Apply();
                return image.GetPixels();
            }
            finally { RenderTexture.active = active; RenderTexture.ReleaseTemporary(target); Object.DestroyImmediate(image); }
        }
    }
}
