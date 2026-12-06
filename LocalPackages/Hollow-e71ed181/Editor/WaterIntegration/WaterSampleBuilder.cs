using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using TerrainAuthoring.WaterRendering;

namespace TerrainAuthoring.Editor
{
    /// <summary>Creates an original, isolated pond sample without changing the current scene or project rendering settings.</summary>
    public static class WaterSampleBuilder
    {
        const string PackageRoot = "Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering";

        [MenuItem("Tools/Terrain Authoring/Water/Create Pond Sample")]
        public static void CreateMenu()
        {
            string folder = EditorUtility.SaveFolderPanel("Create water sample", "Assets", "Water Pond Sample");
            if (string.IsNullOrEmpty(folder)) return;
            folder = FileUtil.GetProjectRelativePath(folder);
            if (string.IsNullOrEmpty(folder) || !folder.StartsWith("Assets/", StringComparison.Ordinal))
                throw new InvalidOperationException("Choose a new sample folder inside Assets.");
            Create(folder);
        }

        public static string Create(string folder)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play Mode before creating a sample.");
            if (!folder.StartsWith("Assets/", StringComparison.Ordinal) || folder.Contains("..")) throw new ArgumentException("Use a project folder under Assets.", nameof(folder));
            if (Directory.Exists(folder) && Directory.GetFileSystemEntries(folder).Length != 0) throw new InvalidOperationException("Choose an empty folder to protect existing assets.");
            Directory.CreateDirectory(folder); AssetDatabase.Refresh();
            var original = SceneManager.GetActiveScene();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                SceneManager.SetActiveScene(scene);
                var plain = CreateRenderer(folder, "Plain URP Renderer", false);
                var pixel = CreateRenderer(folder, "Pixel URP Renderer", true);
                var pipeline = UniversalRenderPipelineAsset.Create(plain);
                pipeline.name = "Water Sample Pipeline"; pipeline.supportsCameraDepthTexture = true;
                pipeline.supportsCameraOpaqueTexture = true; pipeline.msaaSampleCount = 1;
                var serialized = new SerializedObject(pipeline); var renderers = serialized.FindProperty("m_RendererDataList");
                renderers.arraySize = 2; renderers.GetArrayElementAtIndex(1).objectReferenceValue = pixel; serialized.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.CreateAsset(pipeline, folder + "/Water Sample Pipeline.asset");

                var terrain = new GameObject("Pond terrain").AddComponent<MeshTerrain>();
                terrain.samplesX = terrain.samplesZ = 17; terrain.cellSize = Vector2.one;
                var palette=ScriptableObject.CreateInstance<TerrainPalette>();palette.name="Pond terrain palette";
                AssetDatabase.CreateAsset(palette,folder+"/Pond Terrain Palette.asset");
                TerrainPaletteRecipes.Configure(palette,TerrainPaletteRecipes.Read().palettes.First(p=>p.name=="Flat Toon"));
                terrain.palette = palette; terrain.storage = TerrainStorage.RegenerateOnLoad;
                terrain.defaultShape = TerrainShape.Polyhedron; terrain.runtimeAtlasEnabled = false;
                terrain.grassSubdivisions = 2; terrain.grassSize = new Vector2(.65f, .6f);
                terrain.surfaceLighting = new TerrainToonSettings { bands=4, lightStrength=.8f, ambientStrength=.4f, shadowColor=new Color(.22f,.29f,.25f), shadowIntensity=.1f };
                terrain.grassLighting=terrain.surfaceLighting;
                var chunk = terrain.AddChunk(Vector2Int.zero);
                for (int z = 0; z < 17; z++) for (int x = 0; x < 17; x++)
                {
                    float radius = new Vector2(x - 8, (z - 8) * 1.2f).magnitude;
                    chunk.heights[z * 17 + x] = radius < 4.6f ? -.8f : radius < 5.4f ? .15f : .75f;
                }
                terrain.NotifyChanged(); TerrainPersistence.Reconcile(terrain, true);
                var profile = ScriptableObject.CreateInstance<WaterProfile>(); profile.name = "Calm turquoise pond";
                AssetDatabase.CreateAsset(profile, folder + "/Calm Pond Profile.asset");
                var water = new GameObject("Pond water");water.transform.position=new Vector3(8,.35f,8);
                var polygon=water.AddComponent<WaterPolygon>();var surface=water.GetComponent<WaterSurface>();surface.ownerTerrain=terrain;surface.profile=profile;
                polygon.TrySetPoints(new[]{new Vector2(-6,-5),new Vector2(4,-6),new Vector2(6,-2),new Vector2(5,4),new Vector2(0,6),new Vector2(-6,3)},out _);polygon.Rebuild();

                var stone = Material(folder, "Warm stone", new Color(.48f, .43f, .35f));
                var bark = Material(folder, "Tree bark", new Color(.28f, .20f, .17f));
                var leaves = Material(folder, "Tree canopy", new Color(.30f, .48f, .30f));
                Primitive("Shore rock", PrimitiveType.Cube, new Vector3(4.4f, .7f, 8.8f), new Vector3(1.5f, 1.7f, 1.1f), stone);
                Primitive("Water contact rock", PrimitiveType.Cube, new Vector3(10.8f, .15f, 6), new Vector3(.9f, 1.5f, 1.1f), stone);
                Primitive("Submerged stone", PrimitiveType.Cube, new Vector3(7, -.65f, 7), new Vector3(1.3f, .4f, 1.2f), stone);
                Primitive("Tree trunk", PrimitiveType.Cylinder, new Vector3(11.8f, 1.6f, 11), new Vector3(.5f, 1.4f, .5f), bark);
                Primitive("Tree crown", PrimitiveType.Sphere, new Vector3(11.8f, 3.3f, 11), new Vector3(3, 2.7f, 2.6f), leaves);
                AddFoliageAndParticles(folder);
                var light = new GameObject("Afternoon sun").AddComponent<Light>(); light.type = LightType.Directional;
                light.transform.rotation = Quaternion.Euler(45, -35, 0); light.intensity = 1.4f; light.shadows = LightShadows.Soft;
                RenderSettings.ambientMode = AmbientMode.Flat; RenderSettings.ambientLight = new Color(.43f, .48f, .56f);
                var environment = new GameObject("Pond environment").AddComponent<CloudShadowManager>();
                environment.directionalLight=light;environment.ambientColor=new Color(.28f,.33f,.37f);
                var volume=new GameObject("Sample color grading").AddComponent<Volume>();volume.isGlobal=true;
                var volumeProfile=ScriptableObject.CreateInstance<VolumeProfile>();volumeProfile.name="Pond color grading";
                var grade=volumeProfile.Add<ColorAdjustments>(true);grade.postExposure.Override(.15f);grade.saturation.Override(-5);
                var tonemapping=volumeProfile.Add<Tonemapping>(true);tonemapping.mode.Override(TonemappingMode.Neutral);
                AssetDatabase.CreateAsset(volumeProfile,folder+"/Pond Color Grading.asset");
                foreach(var component in volumeProfile.components)AssetDatabase.AddObjectToAsset(component,volumeProfile);
                volume.sharedProfile=volumeProfile;
                var camera = new GameObject("Pond camera").AddComponent<Camera>();
                camera.transform.position = new Vector3(21, 15, -13); camera.transform.LookAt(new Vector3(8, .2f, 8));
                camera.orthographic = true; camera.orthographicSize = 9.5f; camera.nearClipPlane = .1f; camera.farClipPlane = 120;
                camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(.57f, .69f, .72f); camera.tag = "MainCamera";
                camera.GetUniversalAdditionalCameraData().SetRenderer(1);
                camera.GetUniversalAdditionalCameraData().renderPostProcessing=true;
                EditorSceneManager.SaveScene(scene, folder + "/Pond.unity");
                File.WriteAllText(folder + "/README.txt", "Editable polygon water pond sample. Assign Water Sample Pipeline in Graphics and Quality settings to preview. Renderer 0 is plain URP, renderer 1 is pixel mode. Both include WaterRendererFeature. All generated materials and geometry are original; the terrain palette uses this package's existing licensed resources. The sample generator does not change project rendering settings.\n");
                AssetDatabase.Refresh(); AssetDatabase.SaveAssets();
                return folder + "/Pond.unity";
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
                if (original.IsValid() && original.isLoaded) SceneManager.SetActiveScene(original);
            }
        }

        static UniversalRendererData CreateRenderer(string folder, string name, bool pixel)
        {
            var renderer = ScriptableObject.CreateInstance<UniversalRendererData>(); renderer.name = name;
            AssetDatabase.CreateAsset(renderer, folder + "/" + name + ".asset");
            var water = ScriptableObject.CreateInstance<WaterRendererFeature>(); water.name = "Water surfaces";
            water.reflectionRendererIndex = pixel ? 1 : 0;
            AssetDatabase.AddObjectToAsset(water, renderer); renderer.rendererFeatures.Add(water); water.Create();
            if (pixel)
            {
                var feature = ScriptableObject.CreateInstance<PixelRendererFeature>(); feature.name = "Pixel finish";
                feature.settings.width = 640; feature.settings.height = 360;
                feature.settings.outlineMaterial = PixelMaterial(folder, "Outline", "PostProcess/OutlineShader.shader");
                feature.settings.compositeMaterial = PixelMaterial(folder, "Composite", "PostProcess/CompositeShader.shader");
                feature.settings.upscaleMaterial = PixelMaterial(folder, "Sharp upscale", "PostProcess/SharpUpscaleShader.shader");
                AssetDatabase.AddObjectToAsset(feature, renderer); renderer.rendererFeatures.Add(feature); feature.Create();
            }
            EditorUtility.SetDirty(renderer); return renderer;
        }
        static Material PixelMaterial(string folder, string name, string path)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(PackageRoot + "/Runtime/Rendering/Shaders/" + path);
            if (!shader) throw new InvalidOperationException("Missing bundled pixel shader: " + path);
            var material = new Material(shader) { name = name }; AssetDatabase.CreateAsset(material, folder + "/" + name + ".mat"); return material;
        }
        static Material Material(string folder, string name, Color color)
        {
            var shader = Shader.Find("Universal Render Pipeline/Simple Lit");
            var material = new Material(shader) { name = name }; material.SetColor("_BaseColor", color);
            AssetDatabase.CreateAsset(material, folder + "/" + name + ".mat"); return material;
        }
        static void Primitive(string name, PrimitiveType type, Vector3 position, Vector3 scale, Material material)
        {
            var go = GameObject.CreatePrimitive(type); go.name = name; go.transform.position = position; go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = material;
        }

        static void AddFoliageAndParticles(string folder)
        {
            var leafShader = AssetDatabase.LoadAssetAtPath<Shader>(PackageRoot + "/Runtime/Rendering/Atmosphere/Shaders/PixelLeaves.shader");
            var leafMaterial = new Material(leafShader) { name = "Foreground cutout leaves" };
            leafMaterial.SetTexture("_LeafTexture", AssetDatabase.LoadAssetAtPath<Texture2D>(PackageRoot + "/Runtime/Rendering/Textures/foliage_sprite.png"));
            leafMaterial.SetFloat("_CardSize", 1.3f); AssetDatabase.CreateAsset(leafMaterial, folder + "/Foreground Leaves.mat");
            var mesh = new Mesh { name = "Leaf coverage fixture" };
            mesh.vertices = new[] { new Vector3(-.5f, 0, 0), new Vector3(.5f, 0, 0), new Vector3(-.5f, 1, 0), new Vector3(.5f, 1, 0) };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
            mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 }; mesh.RecalculateNormals(); mesh.RecalculateBounds();
            AssetDatabase.CreateAsset(mesh, folder + "/Leaf Coverage.asset");
            var leaf = new GameObject("Foreground alpha-tested foliage", typeof(MeshFilter), typeof(MeshRenderer));
            leaf.transform.position = new Vector3(7, .75f, 3.7f); leaf.GetComponent<MeshFilter>().sharedMesh = mesh; leaf.GetComponent<MeshRenderer>().sharedMaterial = leafMaterial;

            var particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            var material = new Material(particleShader) { name = "Foreground firefly particles" };
            material.SetFloat("_Surface", 1); material.SetFloat("_Blend", 0); material.SetFloat("_ZWrite", 0);
            material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            material.SetColor("_BaseColor", new Color(1, .87f, .5f, .8f)); material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); material.renderQueue = 3000;
            AssetDatabase.CreateAsset(material, folder + "/Firefly Particles.mat");
            var particles = new GameObject("Foreground transparency fixture").AddComponent<ParticleSystem>();
            particles.transform.position = new Vector3(8, 1.4f, 5);
            var main = particles.main; main.startLifetime = 4; main.startSpeed = .15f; main.startSize = .13f; main.maxParticles = 24;
            main.startColor = new Color(1, .87f, .5f, .8f); main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = particles.emission; emission.rateOverTime = 4;
            var shape = particles.shape; shape.shapeType = ParticleSystemShapeType.Box; shape.scale = new Vector3(4, .5f, 2);
            particles.useAutoRandomSeed = false; particles.randomSeed = 731;
            particles.GetComponent<ParticleSystemRenderer>().sharedMaterial = material;
            particles.Simulate(3, true, true);
        }
    }
}
