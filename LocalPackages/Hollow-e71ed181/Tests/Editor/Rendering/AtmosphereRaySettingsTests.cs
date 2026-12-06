using System;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PixelDemo.Atmosphere.Tests
{
    public sealed class AtmosphereRaySettingsTests
    {
        Scene scene, otherScene;
        string folder;
        AtmosphereRaySettings settings;
        PixelAtmosphere provider;

        [SetUp]
        public void SetUp()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            folder = "Assets/RaySettingsTest-" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", folder.Substring(7));
            settings = ScriptableObject.CreateInstance<AtmosphereRaySettings>();
            AssetDatabase.CreateAsset(settings, folder + "/Rays.asset");
            scene = EditorSceneManager.NewPreviewScene();
            provider = CreateObject("Atmosphere", scene).AddComponent<PixelAtmosphere>();
            provider.atmosphereRaySettings = settings;
        }

        [TearDown]
        public void TearDown()
        {
            if (otherScene.IsValid() && otherScene.isLoaded) EditorSceneManager.ClosePreviewScene(otherScene);
            if (scene.IsValid() && scene.isLoaded) EditorSceneManager.ClosePreviewScene(scene);
            if (!string.IsNullOrEmpty(folder)) AssetDatabase.DeleteAsset(folder);
        }

        static GameObject CreateObject(string name, Scene scene)
        {
            var result = EditorUtility.CreateGameObjectWithHideFlags(name, HideFlags.HideAndDontSave);
            SceneManager.MoveGameObjectToScene(result, scene);
            result.hideFlags = HideFlags.None;
            return result;
        }

        [Test]
        public void PrefabAndAssetRoundTripPreservesRayLook()
        {
            settings.lightRays = false;
            settings.projectedSliceCount = 11;
            settings.projectedPatternScale = .08f;
            settings.projectedDayColor = Color.magenta;
            settings.rayPreview = PixelAtmosphere.RayPreview.Mask;
            settings.rayFollowCamera = false;
            settings.rayVolume = new Bounds(new Vector3(10, 4, 12), new Vector3(30, 8, 40));
            settings.projectedHeightRange = new Vector2(-3, 15);
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssetIfDirty(settings);
            string path = folder + "/Atmosphere.prefab";
            Assert.That(PrefabUtility.SaveAsPrefabAsset(provider.gameObject, path), Is.Not.Null);
            AssetDatabase.ImportAsset(folder + "/Rays.asset", ImportAssetOptions.ForceUpdate);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            provider = AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponent<PixelAtmosphere>();

            Assert.That(provider.atmosphereRaySettings, Is.SameAs(AssetDatabase.LoadAssetAtPath<AtmosphereRaySettings>(folder + "/Rays.asset")));
            Assert.That(provider.lightRays, Is.False);
            Assert.That(provider.projectedSliceCount, Is.EqualTo(11));
            Assert.That(provider.projectedPatternScale, Is.EqualTo(.08f));
            Assert.That(provider.projectedDayColor, Is.EqualTo(Color.magenta));
            Assert.That(provider.rayPreview, Is.EqualTo(PixelAtmosphere.RayPreview.Mask));
            var bounds = provider.RayBoundsForCamera(null);
            Assert.That(bounds.center.x, Is.EqualTo(10));
            Assert.That(bounds.size.z, Is.EqualTo(40));
            Assert.That(bounds.min.y, Is.EqualTo(-3));
            Assert.That(bounds.max.y, Is.EqualTo(15));
        }

        [Test]
        public void CameraUsesOnlyItsScenesProviderAndLiveAssetValues()
        {
            var camera = CreateObject("Camera", scene).AddComponent<Camera>();
            Assert.That(PixelAtmosphere.ForCamera(camera), Is.SameAs(provider));
            settings.projectedSliceOpacity = .37f;
            Assert.That(PixelAtmosphere.ForCamera(camera).projectedSliceOpacity, Is.EqualTo(.37f));
            otherScene = EditorSceneManager.NewPreviewScene();
            SceneManager.MoveGameObjectToScene(camera.gameObject, otherScene);
            Assert.That(PixelAtmosphere.ForCamera(camera), Is.Null);
            SceneManager.MoveGameObjectToScene(camera.gameObject, scene);
            provider.enabled = false;
            Assert.That(PixelAtmosphere.ForCamera(camera), Is.Null);
            provider.enabled = true;
            Assert.That(PixelAtmosphere.ForCamera(camera), Is.SameAs(provider));
        }

        [Test]
        public void SharedAssetAndRuntimeCloneHaveExpectedOwnership()
        {
            var second = CreateObject("Second provider", scene).AddComponent<PixelAtmosphere>();
            second.atmosphereRaySettings = settings;
            provider.lightRays = false;
            provider.projectedSliceOpacity = .7f;
            Assert.That(second.lightRays, Is.False);
            Assert.That(second.projectedSliceOpacity, Is.EqualTo(.7f));
            var copy = Object.Instantiate(settings);
            try
            {
                second.atmosphereRaySettings = copy;
                second.lightRays = true;
                second.projectedSliceOpacity = .1f;
                Assert.That(provider.lightRays, Is.False);
                Assert.That(provider.projectedSliceOpacity, Is.EqualTo(.7f));
            }
            finally { Object.DestroyImmediate(copy); }
        }

        [Test]
        public void AtmosphereShaderPassesMatchRenderGraph()
        {
            var shader = Shader.Find("Hidden/PixelDemo/Atmosphere");
            Assert.That(shader, Is.Not.Null);
            Assert.That(ShaderUtil.ShaderHasError(shader), Is.False);
            var material = new Material(shader);
            try
            {
                Assert.That(material.passCount, Is.EqualTo(5));
                // These indices are used by PixelAtmosphereGraph's draw callbacks.
                Assert.That(material.FindPass("Resolve foliage depth"), Is.EqualTo(0));
                Assert.That(material.FindPass("Pixel rain overlay"), Is.EqualTo(1));
                Assert.That(material.FindPass("Moonlit pixel finish"), Is.EqualTo(2));
                Assert.That(material.FindPass("Instanced shadow-map projected sheets"), Is.EqualTo(3));
                Assert.That(material.FindPass("Crisp sunbeam composite"), Is.EqualTo(4));
            }
            finally { Object.DestroyImmediate(material); }
        }

        [Test]
        public void RemainingShaderOverlaysRenderExpectedColors()
        {
            var material = new Material(Shader.Find("Hidden/PixelDemo/Atmosphere"));
            var source = SolidTexture(new Color(.2f, .3f, .4f, 1));
            var mask = SolidTexture(new Color(.5f, 0, 0, 1));
            var target = RenderTexture.GetTemporary(8, 8, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var readback = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
            var previous = RenderTexture.active;
            try
            {
                material.SetTexture("_BlitTexture", source);
                material.SetVector("_BlitScaleBias", new Vector4(1, 1, 0, 0));
                material.SetVector("_BlitTexture_TexelSize", new Vector4(.125f, .125f, 8, 8));
                material.SetTexture("_AtmoRainTexture", Texture2D.whiteTexture);
                material.SetVector("_AtmoRainSettings", new Vector4(0, 1, 0, 0));
                AssertColor(Draw(1), new Color(.453f, .5622f, .653f, 1));
                material.SetVector("_AtmoNightSettings", new Vector4(1, 0, 0, 0));
                AssertColor(Draw(2), new Color(.188f, .306f, .416f, 1));
                material.SetTexture("_SheetMask", mask);
                material.SetColor("_SheetColor", new Color(1, .8f, .6f, 1));
                material.SetVector("_SheetFade", new Vector4(0, 0, 0, .6f));
                AssertColor(Draw(4), new Color(.6f, .55f, .5f, 1));
                material.SetFloat("_SheetPreview", 1);
                AssertColor(Draw(4), new Color(.5f, .5f, .5f, 1));
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(readback);
                Object.DestroyImmediate(mask);
                Object.DestroyImmediate(source);
                Object.DestroyImmediate(material);
            }

            Color Draw(int pass)
            {
                using (var command = new UnityEngine.Rendering.CommandBuffer())
                {
                    command.SetRenderTarget(target);
                    command.ClearRenderTarget(false, true, Color.black);
                    command.DrawProcedural(Matrix4x4.identity, material, pass, MeshTopology.Triangles, 3);
                    Graphics.ExecuteCommandBuffer(command);
                }
                RenderTexture.active = target;
                readback.ReadPixels(new Rect(4, 4, 1, 1), 0, 0);
                return readback.GetPixel(0, 0);
            }
        }

        static Texture2D SolidTexture(Color color)
        {
            var texture = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
            texture.SetPixel(0, 0, color);
            texture.Apply();
            return texture;
        }

        static void AssertColor(Color actual, Color expected)
        {
            Assert.That(actual.r, Is.EqualTo(expected.r).Within(.003f));
            Assert.That(actual.g, Is.EqualTo(expected.g).Within(.003f));
            Assert.That(actual.b, Is.EqualTo(expected.b).Within(.003f));
        }
    }
}
