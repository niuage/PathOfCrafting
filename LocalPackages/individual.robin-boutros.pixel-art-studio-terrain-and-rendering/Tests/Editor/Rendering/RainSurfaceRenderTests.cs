using System.Collections;
using NUnit.Framework;
using TerrainAuthoring;
using TerrainAuthoring.WaterRendering;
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
    public sealed class RainSurfaceRenderTests
    {
        const int Size = 128;
        Scene scene;
        RenderPipelineAsset originalDefault, originalQuality;
        UniversalRenderPipelineAsset pipeline;
        UniversalRendererData renderer;
        PixelRendererFeature pixel;
        WaterRendererFeature water;
        Material atmosphereMaterial, solidMaterial, waterMaterial;
        AtmosphereRainSettings settings;
        WaterProfile profile;
        Mesh waterMesh;
        Camera camera;
        PixelAtmosphere atmosphere;
        GameObject ground, cube, pond;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            originalDefault = GraphicsSettings.defaultRenderPipeline;
            originalQuality = QualitySettings.renderPipeline;
            scene = EditorSceneManager.NewPreviewScene();
            renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
            pixel = ScriptableObject.CreateInstance<PixelRendererFeature>();
            water = ScriptableObject.CreateInstance<WaterRendererFeature>();
            atmosphereMaterial = new Material(Shader.Find("Hidden/PixelDemo/Atmosphere"));
            pixel.settings.width = pixel.settings.height = Size;
            pixel.settings.atmosphereMaterial = atmosphereMaterial;
            pixel.settings.upscaleMaterial = null;
            renderer.rendererFeatures.Add(pixel); renderer.rendererFeatures.Add(water);
            pipeline = UniversalRenderPipelineAsset.Create(renderer); pipeline.msaaSampleCount = 1;
            solidMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            solidMaterial.SetColor("_BaseColor", new Color(.3f, .3f, .3f, 1));
            ground = Solid("Rain ground", new Vector3(0,-.1f,0), new Vector3(8,.2f,8));
            cube = Solid("Rain prop", new Vector3(1.3f,1,0), new Vector3(1.5f,2,1.5f));

            profile = ScriptableObject.CreateInstance<WaterProfile>();
            profile.shallowColor = profile.deepColor = new Color(.15f,.35f,.6f,1);
            profile.shadowColor = Color.white;
            profile.opacity = 1; profile.reflectionQuality = WaterReflectionQuality.Disabled;
            profile.reflectionStrength = profile.ambientStrength = profile.shadowStrength = 0;
            profile.foamWidth = profile.intersectionWidth = profile.refractionStrength = 0;
            profile.glintDensity = profile.waveStrength = profile.foamMotion = 0; profile.cloudShadows = false;
            waterMaterial = profile.CreateMaterial();
            waterMesh = new Mesh
            {
                vertices = new[] { new Vector3(-4,0,-4), new Vector3(0,0,-4), new Vector3(0,0,4), new Vector3(-4,0,4) },
                triangles = new[] { 0,2,1,0,3,2 }
            };
            pond = Create("Rain pond");
            pond.transform.position = new Vector3(0,.05f,0);
            pond.AddComponent<MeshFilter>().sharedMesh = waterMesh;
            var pondRenderer = pond.AddComponent<MeshRenderer>(); pondRenderer.sharedMaterial = waterMaterial;
            var surface = pond.AddComponent<WaterSurface>(); surface.profile = profile; surface.surfaceRenderers = new[] { pondRenderer };
            camera = Create("Rain test camera").AddComponent<Camera>();
            camera.scene = scene; camera.enabled = false; camera.orthographic = true; camera.orthographicSize = 4;
            camera.nearClipPlane = .1f; camera.farClipPlane = 40; camera.aspect = 1;
            camera.cullingMask = 1 << 31; camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.black;
            camera.allowHDR = camera.allowMSAA = false;
            camera.transform.SetPositionAndRotation(new Vector3(0,8,-8), Quaternion.Euler(45,0,0));
            settings = ScriptableObject.CreateInstance<AtmosphereRainSettings>();
            settings.rainIntensity = 1; settings.rainStreakTexture = null;
            settings.impactDensity = 4; settings.splashRadius = .2f; settings.rippleRadius = .35f;
            settings.splashStrength = settings.spatterStrength = settings.rippleStrength = 0;
            atmosphere = Create("Rain atmosphere").AddComponent<PixelAtmosphere>();
            atmosphere.atmosphereRainSettings = settings; atmosphere.lightRays = atmosphere.nightFinish = false;
            GraphicsSettings.defaultRenderPipeline = QualitySettings.renderPipeline = pipeline;
            yield return null; yield return null;
            Capture(); // Warm renderer and water ownership.
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            GraphicsSettings.defaultRenderPipeline = originalDefault; QualitySettings.renderPipeline = originalQuality;
            if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
            foreach (var owned in new Object[] { pipeline, renderer, pixel, water, atmosphereMaterial, solidMaterial, waterMaterial, settings, profile, waterMesh })
                if (owned) Object.DestroyImmediate(owned);
            yield return null;
        }

        [Test]
        public void SceneViewToggleLeavesGameCameraRainUnchanged()
        {
            var dry = Capture();
            settings.rain = true;
            settings.splashStrength = settings.spatterStrength = settings.rippleStrength = 1;
            var wet = Capture();
            Assert.That(ChangedCount(dry, wet), Is.GreaterThan(30));
            atmosphere.showRainInSceneView = false;
            Assert.That(ChangedCount(wet, Capture()), Is.Zero, "Hiding Scene view rain must preserve Game camera rendering");
            atmosphere.showRainInSceneView = true;
            Assert.That(ChangedCount(wet, Capture()), Is.Zero, "Restoring the preview must also preserve Game camera rendering");
        }

        [Test]
        public void SplashesReachGroundAndPropTopsButExcludeWallsSkyAndWater()
        {
            var baseline = Capture();
            settings.rain = true; settings.splashStrength = 1;
            var splashes = Capture();
            int groundHits = 0, topHits = 0, wallHits = 0, skyHits = 0, waterHits = 0;
            for (int y = 2; y < Size - 2; y++)
            for (int x = 2; x < Size - 2; x++)
            {
                int i = y * Size + x;
                if (!Changed(baseline[i], splashes[i])) continue;
                var ray = camera.ViewportPointToRay(new Vector3((x + .5f) / Size, (y + .5f) / Size));
                var bounds = new Bounds(cube.transform.position, cube.transform.localScale);
                if (bounds.IntersectRay(ray, out float distance))
                {
                    var hit = ray.GetPoint(distance);
                    if (hit.y > 1.97f) topHits++;
                    // At the ground contact, CPU bounds intersections and GPU
                    // rasterization can choose opposite sides of a depth tie.
                    // Classify face interiors, as with the top rim above.
                    else if (hit.y > .02f && hit.y < 1.85f) wallHits++;
                    continue;
                }
                if (baseline[i].r < .005f && baseline[i].b < .005f) { skyHits++; continue; }
                if (baseline[i].b > baseline[i].r + .01f) waterHits++;
                else groundHits++;
            }
            Assert.That(groundHits, Is.GreaterThan(30), "Ground needs visible impacts without colliders or CPU splash meshes");
            Assert.That(topHits, Is.GreaterThan(2), "Prop tops must also receive impacts");
            Assert.That(wallHits, Is.Zero, "Vertical faces must not become splash receivers");
            Assert.That(skyHits, Is.Zero); Assert.That(waterHits, Is.Zero, "Ground crowns must not leak onto water");
            settings.splashStrength = 0;
            Assert.That(ChangedCount(baseline, Capture()), Is.Zero, "Zero strength disables surface rain with no streak texture assigned");
        }

        [Test]
        public void RipplesUseVisibleWaterCoverageAndDoNotReachLandOrOccludingProps()
        {
            cube.transform.position = new Vector3(-.6f,1,0); // Partially occlude the pond.
            var baseline = Capture();
            settings.rain = true; settings.rippleStrength = 1;
            var ripples = Capture();
            int waterHits = 0, otherHits = 0;
            for (int i = 0; i < baseline.Length; i++)
                if (Changed(baseline[i], ripples[i]))
                {
                    if (baseline[i].b > baseline[i].r + .01f) waterHits++;
                    else otherHits++;
                }
            Assert.That(waterHits, Is.GreaterThan(30), $"Water pixels: {waterHits}; other changed pixels: {otherHits}; rendered water surfaces: {WaterRendererFeature.LastDrawnSurfaceCount(camera)}");
            Assert.That(otherHits, Is.Zero, "Water coverage must exclude ground, sky and props");
            settings.rainIntensity = 0;
            Assert.That(ChangedCount(baseline, Capture()), Is.Zero, "Zero rainfall stops ripples too");
        }

        [Test]
        public void SpatterAppearsOnlyAboveUpperSilhouettes()
        {
            ground.SetActive(false); pond.SetActive(false);
            // A broad receiver exercises several impact bands in this frozen frame.
            cube.transform.localScale = new Vector3(4,2,1.5f);
            settings.spatterHeight = 6;
            var baseline = Capture();
            settings.rain = true; settings.spatterStrength = 1;
            var spatter = Capture();
            int hits = 0;
            for (int y = 1; y < Size - 1; y++)
            for (int x = 1; x < Size - 1; x++)
            {
                int i = y * Size + x;
                if (!Changed(baseline[i], spatter[i])) continue;
                hits++;
                Assert.That(baseline[i].r, Is.LessThan(.005f), "Airborne spatter must be outside the silhouette");
                bool aboveObject = false;
                for (int d = 1; d <= settings.spatterHeight && y - d >= 0; d++)
                    aboveObject |= baseline[(y - d) * Size + x].r > .01f;
                Assert.That(aboveObject, Is.True, $"Side and bottom edges must not emit spatter ({x}, {y})");
            }
            Assert.That(hits, Is.GreaterThan(2));
        }

        [TestCase(1)]
        [TestCase(3)]
        [TestCase(6)]
        public void SpatterKeepsDenseBandsWithStaggeredPixelHeights(int height)
        {
            ground.SetActive(false); pond.SetActive(false);
            cube.transform.position = new Vector3(0,1,0);
            cube.transform.localScale = new Vector3(7,2,1.5f);
            settings.spatterHeight = height;
            var baseline = Capture();
            settings.rain = true; settings.spatterStrength = 1;
            var spatter = Capture();
            int hits = 0, minimumHeight = int.MaxValue, maximumHeight = 0;
            var columnHeights = new int[Size];
            for (int y = 1; y < Size - 1; y++)
            {
                for (int x = 1; x < Size - 1; x++)
                {
                    int i = y * Size + x;
                    if (!Changed(baseline[i], spatter[i])) continue;
                    hits++;
                    int aboveSurface = 0;
                    for (int d = 1; d <= height && y - d >= 0; d++)
                        if (baseline[(y - d) * Size + x].r > .01f) { aboveSurface = d; break; }
                    Assert.That(aboveSurface, Is.InRange(1, height), "Spatter must remain above its receiver and respect Height");
                    columnHeights[x] = aboveSurface;
                    minimumHeight = Mathf.Min(minimumHeight, aboveSurface);
                    maximumHeight = Mathf.Max(maximumHeight, aboveSurface);
                }
            }
            // The original broad bands cover 34 columns in this fixture. Keep
            // comparable coverage rather than reducing each band to one dot.
            Assert.That(hits, Is.GreaterThanOrEqualTo(24), "Spatter should retain dense band coverage");
            int neighbors = 0, unevenNeighbors = 0;
            for (int x = 1; x < Size; x++)
                if (columnHeights[x - 1] > 0 && columnHeights[x] > 0)
                {
                    neighbors++;
                    if (columnHeights[x - 1] != columnHeights[x]) unevenNeighbors++;
                }
            Assert.That(neighbors, Is.GreaterThanOrEqualTo(12), "Bands need neighboring lit columns, even when they rise to different rows");
            if (height > 1)
            {
                Assert.That(maximumHeight, Is.GreaterThan(minimumHeight), "Band pixels should have varied flight heights");
                Assert.That(unevenNeighbors, Is.GreaterThanOrEqualTo(3), "Adjacent band pixels must rise differently instead of sharing one flat height");
            }

            camera.transform.position += camera.transform.right * .5f; // Eight render pixels.
            var moved = Capture();
            float error = 0; int samples = 0;
            for (int y = 8; y < Size - 8; y++)
            for (int x = 8; x < Size - 16; x++)
            {
                int source = y * Size + x + 8;
                if (!Changed(baseline[source], spatter[source])) continue;
                error += Mathf.Abs(moved[y * Size + x].r - spatter[source].r);
                samples++;
            }
            Assert.That(samples, Is.GreaterThan(2), "Compare visible droplets rather than averaging over empty pixels");
            Assert.That(error / samples, Is.LessThan(.02f), "Randomized emitters must move with their world-space anchors");
            settings.spatterStrength = 0;
            settings.rain = false;
            var movedBaseline = Capture();
            settings.rain = true;
            Assert.That(ChangedCount(movedBaseline, Capture()), Is.Zero, "Zero spatter strength disables droplets");
            settings.spatterStrength = 1; settings.rainIntensity = 0;
            Assert.That(ChangedCount(movedBaseline, Capture()), Is.Zero, "Zero rainfall disables droplets");
        }

        [Test]
        public void SurfaceRainRemainsAttachedToWorldPositionsDuringCameraTranslation()
        {
            cube.SetActive(false);
            settings.rain = true; settings.splashStrength = settings.rippleStrength = 1;
            var first = Capture();
            camera.transform.position += camera.transform.right * .5f; // Eight render pixels.
            var shifted = Capture();
            float error = 0; int comparisons = 0;
            for (int y = 8; y < Size - 8; y++)
            for (int x = 8; x < Size - 16; x++)
            {
                error += Mathf.Abs(shifted[y * Size + x].r - first[y * Size + x + 8].r);
                comparisons++;
            }
            Assert.That(error / comparisons, Is.LessThan(.004f), "Moving the camera must translate the surface pattern with its receivers");
        }

        [Test]
        public void SlopeLimitExcludesSteepGroundAndCanBeAdjustedLive()
        {
            cube.SetActive(false); pond.SetActive(false);
            ground.transform.rotation = Quaternion.Euler(30,0,0);
            var baseline = Capture();
            settings.rain = true; settings.splashStrength = 1; settings.maximumSplashSlope = 15;
            Assert.That(ChangedCount(baseline, Capture()), Is.Zero, "A 30 degree slope must exceed a 15 degree limit");
            settings.maximumSplashSlope = 45;
            Assert.That(ChangedCount(baseline, Capture()), Is.GreaterThan(30), "Live settings should enable gently sloped receivers");
        }

        [Test]
        public void ContinuousGroundDepthDoesNotEmitEdgeSpatter()
        {
            cube.SetActive(false); pond.SetActive(false);
            ground.transform.localScale = new Vector3(100,.2f,100);
            camera.transform.rotation = Quaternion.Euler(20,0,0);
            var baseline = Capture();
            settings.rain = true; settings.spatterStrength = 1;
            Assert.That(ChangedCount(baseline, Capture()), Is.Zero, "The ground's perspective depth gradient is not an object boundary");
        }

        [TestCase(0)]
        [TestCase(8)]
        public void ForwardOnlyGrassOccludesRainWithoutEmittingSpatter(float dolly)
        {
            cube.SetActive(false);
            ground.transform.localScale = new Vector3(100, .2f, 100);
            // The water pipeline preserves forward-only grass in actual depth,
            // while the prepass deliberately excludes it from object silhouettes.
            camera.nearClipPlane = .3f; camera.farClipPlane = 1000;
            camera.transform.position -= camera.transform.forward * dolly;
            var material = new Material(Shader.Find("Hidden/PixelDemo/Tests/Outline foliage coverage"));
            material.SetShaderPassEnabled("PixelFoliageDepth", false);
            try
            {
                for (int z = -3; z <= 3; z++)
                for (int x = -3; x <= 3; x++)
                {
                    var card = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    SceneManager.MoveGameObjectToScene(card, scene); card.layer = 31;
                    card.transform.position = new Vector3(x, .2f, z);
                    card.transform.localScale = new Vector3(.5f, .4f, 1);
                    card.GetComponent<Renderer>().sharedMaterial = material;
                }
                var baseline = Capture();
                settings.rain = true; settings.spatterStrength = 1;
                Assert.That(ChangedCount(baseline, Capture()), Is.Zero,
                    "Forward-only grass tips must not fill the ground with airborne spatter at any camera distance");

                settings.rain = false;
                material.SetShaderPassEnabled("PixelFoliageDepth", true);
                baseline = Capture();
                settings.rain = true;
                Assert.That(ChangedCount(baseline, Capture()), Is.GreaterThan(10),
                    "Eligible foliage silhouettes must still emit spatter");
            }
            finally { Object.DestroyImmediate(material); }
        }

        [Test]
        public void StreakCompensationMatchesHorizontalAndVerticalPansInTheRenderer()
        {
            ground.SetActive(false); cube.SetActive(false); pond.SetActive(false);
            var streaks = new Texture2D(64,64,TextureFormat.RGBA32,false,true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
            try
            {
                var colors = new Color[64*64]; var random = new System.Random(10);
                for(int i=0;i<colors.Length;i++) colors[i] = new Color(1,1,1,random.NextDouble()<.1 ? 1 : 0);
                streaks.SetPixels(colors); streaks.Apply(); settings.rainStreakTexture = streaks; settings.rain = true;
                var position = camera.transform.position;
                var first = Capture();
                foreach(var direction in new[] { Vector2.right, Vector2.up })
                {
                    camera.transform.position = position + (camera.transform.right * direction.x + camera.transform.up * direction.y) * .5f;
                    var moved = Capture(); float error=0; int samples=0;
                    for(int y=8;y<Size-16;y++)
                    for(int x=8;x<Size-16;x++)
                    {
                        error += Mathf.Abs(moved[y*Size+x].r - first[(y+(int)direction.y*8)*Size+x+(int)direction.x*8].r); samples++;
                    }
                    Assert.That(error/samples, Is.LessThan(.002f), $"Streak motion must match scene motion for {direction}");
                }
            }
            finally { settings.rainStreakTexture=null; Object.DestroyImmediate(streaks); }
        }

        [TestCase(false, 247563.5f)]
        [TestCase(false, 2000000f)]
        [TestCase(true, 247563.5f)]
        [TestCase(true, 2000000f)]
        public void EmptySkyDoesNotReceiveSurfaceRainWithLongSceneViewClipPlanes(bool orthographic, float farClip)
        {
            ground.SetActive(false); cube.SetActive(false); pond.SetActive(false);
            camera.orthographic = orthographic;
            camera.nearClipPlane = farClip / 200000;
            camera.farClipPlane = farClip;
            // Captured Scene view pose: its pitch exposes the erroneous upward
            // sky normals produced by imprecise far-plane reconstruction.
            camera.transform.SetPositionAndRotation(new Vector3(-23.83f,46.57f,-45.77f),
                new Quaternion(-.330576479f,-.230837777f,.08373985f,-.911283731f));
            camera.backgroundColor = new Color(.4f,.4f,.4f,1);
            var baseline = Capture();
            settings.rain = true;
            settings.splashStrength = settings.spatterStrength = settings.rippleStrength = 1;
            Assert.That(ChangedCount(baseline, Capture()), Is.Zero,
                "Empty sky must not become an impact receiver or emit spatter, even with a Scene view's distant far plane");
        }

        GameObject Create(string name)
        {
            var result = new GameObject(name); SceneManager.MoveGameObjectToScene(result, scene); result.layer = 31; return result;
        }
        GameObject Solid(string name, Vector3 position, Vector3 scale)
        {
            var result = GameObject.CreatePrimitive(PrimitiveType.Cube); result.name = name;
            SceneManager.MoveGameObjectToScene(result, scene); result.layer = 31;
            result.transform.position = position; result.transform.localScale = scale;
            result.GetComponent<MeshRenderer>().sharedMaterial = solidMaterial;
            Object.DestroyImmediate(result.GetComponent<Collider>());
            return result;
        }
        static bool Changed(Color a, Color b) => Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) > .015f;
        static int ChangedCount(Color[] a, Color[] b)
        {
            int count = 0; for (int i = 0; i < a.Length; i++) if (Changed(a[i], b[i])) count++; return count;
        }
        Color[] Capture()
        {
            var target = RenderTexture.GetTemporary(Size, Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var image = new Texture2D(Size, Size, TextureFormat.RGBA32, false, true);
            var previous = RenderTexture.active;
            try
            {
                RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = target });
                RenderTexture.active = target; image.ReadPixels(new Rect(0,0,Size,Size), 0, 0); image.Apply(); return image.GetPixels();
            }
            finally { RenderTexture.active = previous; RenderTexture.ReleaseTemporary(target); Object.DestroyImmediate(image); }
        }
    }
}
