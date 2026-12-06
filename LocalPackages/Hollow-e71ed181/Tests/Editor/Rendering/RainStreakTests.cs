using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace PixelDemo.Atmosphere.Tests
{
    public sealed class RainStreakTests
    {
        [Test]
        public void HiddenSceneViewRainSkipsTheCompositeWithoutChangingRainSettings()
        {
            var owner = new GameObject("Scene view rain toggle");
            var settings = ScriptableObject.CreateInstance<AtmosphereRainSettings>();
            try
            {
                var camera = owner.AddComponent<Camera>();
                camera.cameraType = CameraType.SceneView;
                var atmosphere = owner.AddComponent<PixelAtmosphere>();
                Assert.That(atmosphere.showRainInSceneView, Is.True, "Existing scenes keep their rain preview");
                atmosphere.atmosphereRainSettings = settings;
                settings.rain = true; settings.rainIntensity = .8f;
                atmosphere.showRainInSceneView = false;
                // No graph or material is needed when Scene view rain is hidden.
                using (var graph = new PixelAtmosphereGraph())
                    Assert.That(graph.AddRain(null, camera, atmosphere, null, default, default, default, default),
                        Is.EqualTo(default(UnityEngine.Rendering.RenderGraphModule.TextureHandle)));
                Assert.That(settings.rain, Is.True);
                Assert.That(settings.rainIntensity, Is.EqualTo(.8f));
            }
            finally { Object.DestroyImmediate(owner); Object.DestroyImmediate(settings); }
        }

        [Test]
        public void CameraCompensationHandlesPansTeleportsAndIndependentCameras()
        {
            var owner = new GameObject("Rain compensation camera");
            try
            {
                var camera = owner.AddComponent<Camera>();
                camera.orthographic = true; camera.orthographicSize = 5;
                camera.transform.rotation = Quaternion.Euler(35, 45, 0);
                camera.transform.position = new Vector3(3, 7, -12);
                var original = PixelAtmosphereGraph.RainCameraOffset(camera, 360);
                camera.transform.position += camera.transform.right * 2;
                var moved = PixelAtmosphereGraph.RainCameraOffset(camera, 360);
                Assert.That(moved.x - original.x, Is.EqualTo(72).Within(.001f));
                Assert.That(moved.y, Is.EqualTo(original.y).Within(.001f));
                camera.transform.position += camera.transform.up;
                var raised = PixelAtmosphereGraph.RainCameraOffset(camera, 360);
                Assert.That(raised.y - moved.y, Is.EqualTo(36).Within(.001f));
                camera.transform.position = new Vector3(3, 7, -12);
                Assert.That(Vector2.Distance(original, PixelAtmosphereGraph.RainCameraOffset(camera, 360)), Is.LessThan(.001f));
                Assert.That(PixelAtmosphereGraph.RainCameraOffset(null, 360), Is.EqualTo(Vector2.zero));
                Assert.That(PixelAtmosphereGraph.RainCameraOffset(camera, 720), Is.EqualTo(original * 2));
            }
            finally { Object.DestroyImmediate(owner); }
        }

        [TestCase(64)]
        [TestCase(128)]
        public void StreakShaderPreservesNativeTexelsSingleLayerAndCameraCompensation(int size)
        {
            var material = new Material(Shader.Find("Hidden/PixelDemo/Atmosphere"));
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
                { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
            var random = new System.Random(42);
            var pixels = new Color[size * size];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color(1, 1, 1, random.NextDouble() < .1 ? 1 : 0);
            texture.SetPixels(pixels); texture.Apply();
            var target = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var readback = new Texture2D(size, size, TextureFormat.RGBAFloat, false, true);
            var previous = RenderTexture.active;
            try
            {
                material.SetTexture("_BlitTexture", Texture2D.blackTexture);
                material.SetVector("_BlitScaleBias", new Vector4(1, 1, 0, 0));
                material.SetVector("_BlitTexture_TexelSize", new Vector4(1f / size, 1f / size, size, size));
                material.SetTexture("_AtmoRainTexture", texture);
                material.SetVector("_AtmoRainTexture_TexelSize", new Vector4(1f / size, 1f / size, size, size));
                material.SetVector("_AtmoRainSettings", new Vector4(0, 1, 0, 0));
                material.SetVector("_AtmoRainStreaks", new Vector4(1, 0, 1, 0));
                var first = Capture();
                for (int i = 0; i < pixels.Length; i++)
                    Assert.That(first[i].r, Is.EqualTo(pixels[i].a * .46f * .75f).Within(.001f),
                        "Each mask pixel must render once at native size, without a second layer adding strands");
                material.SetVector("_AtmoRainCameraOffset", new Vector4(4, 0, 0, 0));
                var shifted = Capture();
                float energy = 0, change = 0;
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size - 4; x++)
                    {
                        Assert.That(shifted[y * size + x].r, Is.EqualTo(first[y * size + x + 4].r).Within(.001f), "A pan must translate the streak pattern");
                        energy += first[y * size + x].r;
                        change += Mathf.Abs(first[y * size + x].r - shifted[y * size + x].r);
                    }
                Assert.That(energy, Is.GreaterThan(10));
                Assert.That(change, Is.GreaterThan(10), "Streaks must not remain attached to the screen");
                material.SetVector("_AtmoRainCameraOffset", Vector4.zero);
                material.SetVector("_AtmoRainSettings", new Vector4(2, 1, 0, 0));
                var moving = Capture();
                material.SetVector("_AtmoRainStreaks", new Vector4(2, 0, 1, 0));
                material.SetVector("_AtmoRainSettings", new Vector4(1, 1, 0, 0));
                AssertSame(moving, Capture(), "Double speed must cover the same distance in half the time");
                material.SetVector("_AtmoRainStreaks", new Vector4(0, 0, 1, 0));
                AssertSame(first, Capture(), "Zero speed must freeze the streak pattern at its original position");
                material.SetVector("_AtmoRainStreaks", new Vector4(1, 0, 1, 0));
                var originalDirection = Capture();
                material.SetVector("_AtmoRainStreaks", new Vector4(1, Mathf.PI * .5f, 1, 0));
                var turned = Capture();
                float directionChange = 0;
                for (int i = 0; i < turned.Length; i++) directionChange += Mathf.Abs(turned[i].r - originalDirection[i].r);
                Assert.That(directionChange, Is.GreaterThan(10), "Direction must change streak travel even without changing the texture");
                material.SetVector("_AtmoRainSettings", new Vector4(0, 1, 0, 0));
                material.SetVector("_AtmoRainStreaks", new Vector4(1, 0, 2, 0));
                var enlarged = Capture();
                for (int y = 0; y < size / 2; y++)
                    for (int x = 0; x < size / 2; x++)
                        Assert.That(enlarged[(y * 2) * size + x * 2].r, Is.EqualTo(first[y * size + x].r).Within(.001f),
                            "Double scale must double the pattern size");
                material.SetVector("_AtmoRainSettings", Vector4.zero);
                foreach (var pixel in Capture()) Assert.That(pixel.r, Is.EqualTo(0).Within(.001f));
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(readback); Object.DestroyImmediate(texture); Object.DestroyImmediate(material);
            }

            Color[] Capture()
            {
                using (var command = new CommandBuffer())
                {
                    command.SetRenderTarget(target);
                    command.DrawProcedural(Matrix4x4.identity, material, 1, MeshTopology.Triangles, 3);
                    Graphics.ExecuteCommandBuffer(command);
                }
                RenderTexture.active = target;
                readback.ReadPixels(new Rect(0, 0, size, size), 0, 0); readback.Apply();
                return readback.GetPixels();
            }

            void AssertSame(Color[] expected, Color[] actual, string message)
            {
                for (int i = 0; i < expected.Length; i++)
                    Assert.That(actual[i].r, Is.EqualTo(expected[i].r).Within(.001f), message);
            }
        }
    }
}
