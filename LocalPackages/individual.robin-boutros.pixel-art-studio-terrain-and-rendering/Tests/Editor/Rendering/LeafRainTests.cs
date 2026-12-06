using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PixelDemo.Atmosphere.Tests
{
    public sealed class LeafRainTests
    {
        const int Size = 64;
        Material probe;
        Vector4 previousRain;
        bool previousAsyncCompilation;
        static readonly int Rain = Shader.PropertyToID("_PixelLeafRain");

        [SetUp]
        public void SetUp()
        {
            previousRain = Shader.GetGlobalVector(Rain);
            previousAsyncCompilation = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            probe = new Material(Shader.Find("Hidden/PixelDemo/Tests/Leaf rain"));
            ShaderUtil.CompilePass(probe, 0, true);
            probe.SetVector("_ProbeNormal", Vector3.up);
            probe.SetVector("_BlitScaleBias", new Vector4(1,1,0,0));
            probe.SetFloat("_ProbeDip", .1f);
        }

        [TearDown]
        public void TearDown()
        {
            Shader.SetGlobalVector(Rain, previousRain);
            ShaderUtil.allowAsyncCompilation = previousAsyncCompilation;
            Object.DestroyImmediate(probe);
        }

        [Test]
        public void GpuImpulsesAreSparseBoundedDownwardWithSmallReboundsAndStableWhenFrozen()
        {
            var settings = new Vector4(3.2f, 1, 1.2f, .42f);
            var first = Capture(settings);
            var frozen = Capture(settings);
            Assert.That(frozen, Is.EqualTo(first), "Fixed time must preserve every cluster's response");
            int down = first.Count(x => x < -.001f), up = first.Count(x => x > .001f), resting = first.Count(x => x == 0);
            Assert.That(down, Is.GreaterThan(50)); Assert.That(up, Is.GreaterThan(20));
            Assert.That(resting, Is.GreaterThan(first.Length / 3), "A canopy needs quiet gaps, not constant oscillation");
            Assert.That(first.Min(), Is.GreaterThanOrEqualTo(-.1f)); Assert.That(first.Max(), Is.LessThan(.03f));
            Assert.That(-first.Min(), Is.GreaterThan(first.Max() * 2), "Downward impulses must dominate the rebound");
            settings.x += .1f;
            var later = Capture(settings);
            Assert.That(first.Zip(later, (a,b) => Mathf.Abs(a-b)).Sum(), Is.GreaterThan(5));
        }

        [Test]
        public void GpuExposureRejectsSideAndDownwardClustersAndScalesWithRainAndMaterial()
        {
            var settings = new Vector4(3.2f, 1, 1.2f, .42f);
            var upward = Capture(settings);
            foreach (var normal in new[] { Vector3.right, Vector3.down })
            {
                probe.SetVector("_ProbeNormal", normal);
                Assert.That(Capture(settings).All(x => x == 0), Is.True);
            }
            probe.SetVector("_ProbeNormal", new Vector3(.8f,.6f,0));
            var sloped = Capture(settings);
            Assert.That(sloped.Select(Mathf.Abs).Sum(), Is.InRange(.1f, upward.Select(Mathf.Abs).Sum() * .99f));
            probe.SetVector("_ProbeNormal", Vector3.up);
            settings.y = 0;
            Assert.That(Capture(settings).All(x => x == 0), Is.True);
            settings.y = .3f;
            Assert.That(Capture(settings).Select(Mathf.Abs).Sum(), Is.LessThan(upward.Select(Mathf.Abs).Sum() * .4f));
            settings.y = 1; probe.SetFloat("_ProbeDip", 0);
            Assert.That(Capture(settings).All(x => x == 0), Is.True);
        }

        [Test]
        public void GpuStrengthAboveOneAmplifiesMovementWithoutRemovingQuietGaps()
        {
            var settings = new Vector4(3.2f, 1, 1.2f, .42f);
            var baseline = Capture(settings);
            settings.y = 3;
            var stronger = Capture(settings);
            Assert.That(baseline.Count(x => x == 0), Is.GreaterThan(baseline.Length / 3));
            for (int i = 0; i < baseline.Length; i++)
                Assert.That(stronger[i], Is.EqualTo(baseline[i] * 3).Within(.00001f),
                    "Strength must amplify dips and rebounds, including preserving resting clusters");
            settings.y = AtmosphereRainSettings.MaximumLeafResponseStrength;
            var maximum = Capture(settings);
            Assert.That(maximum.Min(), Is.LessThan(-.3f), "Maximum strength must visibly exceed the old material dip cap");
            Assert.That(maximum.Min(), Is.GreaterThanOrEqualTo(-.5f));
            settings.y = 20;
            Assert.That(Capture(settings), Is.EqualTo(maximum), "Shader displacement must stay within reserved foliage bounds");
        }

        [Test]
        public void CameraUniformsFollowSceneRainAndRestoreAcrossNestedReflections()
        {
            var wet = EditorSceneManager.NewPreviewScene(); var dry = EditorSceneManager.NewPreviewScene();
            var settings = ScriptableObject.CreateInstance<AtmosphereRainSettings>();
            var wetOwner = new GameObject("Wet scene camera"); SceneManager.MoveGameObjectToScene(wetOwner, wet);
            var dryOwner = new GameObject("Dry scene camera"); SceneManager.MoveGameObjectToScene(dryOwner, dry);
            var camera = wetOwner.AddComponent<Camera>(); var dryCamera = dryOwner.AddComponent<Camera>();
            var provider = wetOwner.AddComponent<PixelAtmosphere>(); provider.atmosphereRainSettings = settings;
            settings.rain = true; settings.rainIntensity = .8f; settings.leafResponseStrength = .5f;
            settings.leafImpactRate = 2; settings.leafRecoveryTime = .6f;
            int nested = 0;
            try
            {
                var expected = new Vector4(0,.4f,2,.6f);
                Assert.That(PixelFoliageRain.SettingsForCamera(camera), Is.EqualTo(expected));
                Assert.That(PixelFoliageRain.SettingsForCamera(dryCamera), Is.EqualTo(Vector4.zero));
                PixelFoliageRain.BeginCamera(camera); nested++;
                Assert.That(Shader.GetGlobalVector(Rain), Is.EqualTo(expected));
                PixelFoliageRain.BeginCamera(dryCamera); nested++;
                Assert.That(Shader.GetGlobalVector(Rain), Is.EqualTo(Vector4.zero));
                PixelFoliageRain.EndCamera(); nested--;
                Assert.That(Shader.GetGlobalVector(Rain), Is.EqualTo(expected));
                camera.cameraType = CameraType.Reflection;
                Assert.That(PixelFoliageRain.SettingsForCamera(camera), Is.EqualTo(expected), "Water reflections need matching leaf motion");
                settings.leafResponseStrength = 3;
                Assert.That(PixelFoliageRain.SettingsForCamera(camera).y, Is.EqualTo(2.4f).Within(.0001f),
                    "Response above 1 must reach the shader and retain rain-intensity scaling");
                settings.leafResponseStrength = 20;
                Assert.That(PixelFoliageRain.SettingsForCamera(camera).y, Is.EqualTo(4).Within(.0001f));
                settings.leafResponseStrength = -1;
                Assert.That(PixelFoliageRain.SettingsForCamera(camera).y, Is.Zero);
                settings.leafResponseStrength = 0;
                Assert.That(PixelFoliageRain.SettingsForCamera(camera).y, Is.Zero);
                settings.leafResponseStrength = 1; settings.rainIntensity = 0;
                Assert.That(PixelFoliageRain.SettingsForCamera(camera), Is.EqualTo(Vector4.zero));
                settings.rainIntensity = 1; settings.rain = false;
                Assert.That(PixelFoliageRain.SettingsForCamera(camera), Is.EqualTo(Vector4.zero));
                settings.rain = true; provider.enabled = false;
                Assert.That(PixelFoliageRain.SettingsForCamera(camera), Is.EqualTo(Vector4.zero));
            }
            finally
            {
                while (nested-- > 0) PixelFoliageRain.EndCamera();
                EditorSceneManager.ClosePreviewScene(wet); EditorSceneManager.ClosePreviewScene(dry);
                Object.DestroyImmediate(settings);
            }
            Assert.That(Shader.GetGlobalVector(Rain), Is.EqualTo(previousRain));
        }

        [TestCase(1)]
        [TestCase(5)]
        public void LeafColorReceiverAndDistancePassesShareTheSameRainDisplacement(float strength)
        {
            var material = new Material(Shader.Find("PixelDemo/Leaf Cards"));
            var mesh = new Mesh(); var owner = new GameObject("Leaf pass alignment camera");
            var camera = owner.AddComponent<Camera>(); camera.enabled = false;
            camera.orthographic = true; camera.orthographicSize = 2.5f; camera.aspect = 1;
            camera.nearClipPlane = .1f; camera.farClipPlane = 30; camera.transform.position = new Vector3(0,0,-10);
            bool asyncCompilation = ShaderUtil.allowAsyncCompilation;
            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                material.SetColor("_BaseColor", Color.black); material.SetTexture("_LeafTexture", Texture2D.whiteTexture);
                material.SetFloat("_CardSize", .2f); material.SetFloat("_WindStrength", 0); material.SetFloat("_RainBobbing", .15f);
                for (int i = 0; i < material.passCount; i++) ShaderUtil.CompilePass(material, i, true);
                const int cards = 77;
                var vertices = new Vector3[cards*4]; var normals = new Vector3[cards*4];
                var uv = new Vector2[cards*4]; var corners = new Vector2[cards*4]; var colors = new Color[cards*4];
                var indices = new int[cards*6]; var quad = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
                for (int i = 0; i < cards; i++)
                {
                    for (int j = 0; j < 4; j++)
                    {
                        int k = i*4+j;
                        vertices[k] = new Vector3((i%11-5)*.4f,(i/11-3)*.5f,0); normals[k] = Vector3.up;
                        uv[k] = quad[j]; corners[k] = quad[j] - Vector2.one*.5f; colors[k] = new Color(Mathf.Repeat(i*.618f,1),0,0,1);
                    }
                    int t=i*6,v=i*4; indices[t]=v;indices[t+1]=v+1;indices[t+2]=v+2;indices[t+3]=v;indices[t+4]=v+2;indices[t+5]=v+3;
                }
                mesh.vertices=vertices;mesh.normals=normals;mesh.uv=uv;mesh.uv2=corners;mesh.colors=colors;mesh.triangles=indices;
                var rain = new Vector4(3.2f,strength,1.2f,.42f);
                var forward = Draw(0,rain); var receiver = Draw(1,rain); var depth = Draw(2,rain);
                Assert.That(forward.Count(c=>c.a>.5f), Is.GreaterThan(500));
                for (int i=0;i<forward.Length;i++)
                {
                    Assert.That(receiver[i].g>.5f, Is.EqualTo(forward[i].a>.5f), "Volume lighting must match the displaced leaf color");
                    Assert.That(depth[i].r>1, Is.EqualTo(forward[i].a>.5f), "Rain spatter and water need matching displaced leaf depth");
                }
                var dry = Draw(0,new Vector4(3.2f,0,1.2f,.42f));
                Assert.That(forward.Zip(dry,(a,b)=>Mathf.Abs(a.a-b.a)).Sum(), Is.GreaterThan(20), "Rain must move actual card geometry");
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = asyncCompilation;
                Object.DestroyImmediate(owner); Object.DestroyImmediate(mesh); Object.DestroyImmediate(material);
            }

            Color[] Draw(int pass, Vector4 rain)
            {
                const int size = 128;
                var target = RenderTexture.GetTemporary(size,size,24,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);
                var image = new Texture2D(size,size,TextureFormat.RGBAFloat,false,true); var previous = RenderTexture.active;
                try
                {
                    using (var command = new CommandBuffer())
                    {
                        command.SetRenderTarget(target);
                        command.ClearRenderTarget(true,true,Color.clear);
                        command.SetViewProjectionMatrices(camera.worldToCameraMatrix,GL.GetGPUProjectionMatrix(camera.projectionMatrix,true));
                        command.SetGlobalVector(Rain,rain);
                        if (pass==1) command.DrawMesh(mesh,Matrix4x4.identity,material,0,0);
                        command.DrawMesh(mesh,Matrix4x4.identity,material,0,pass);
                        Graphics.ExecuteCommandBuffer(command);
                    }
                    RenderTexture.active=target;image.ReadPixels(new Rect(0,0,size,size),0,0);image.Apply();return image.GetPixels();
                }
                finally { RenderTexture.active=previous;RenderTexture.ReleaseTemporary(target);Object.DestroyImmediate(image); }
            }
        }

        float[] Capture(Vector4 rain)
        {
            Shader.SetGlobalVector(Rain, rain);
            var target = RenderTexture.GetTemporary(Size,Size,0,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);
            var image = new Texture2D(Size,Size,TextureFormat.RGBAFloat,false,true);
            var previous = RenderTexture.active;
            try
            {
                using (var command = new CommandBuffer())
                {
                    command.SetRenderTarget(target);
                    command.DrawProcedural(Matrix4x4.identity,probe,0,MeshTopology.Triangles,3);
                    Graphics.ExecuteCommandBuffer(command);
                }
                RenderTexture.active = target; image.ReadPixels(new Rect(0,0,Size,Size),0,0); image.Apply();
                return image.GetPixels().Select(c => c.r).ToArray();
            }
            finally { RenderTexture.active = previous; RenderTexture.ReleaseTemporary(target); Object.DestroyImmediate(image); }
        }
    }
}
