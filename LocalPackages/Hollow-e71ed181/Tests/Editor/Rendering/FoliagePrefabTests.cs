using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using PixelDemo.Atmosphere.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace PixelDemo.Atmosphere.Tests
{
    public sealed class FoliagePrefabTests
    {
        string folder;
        Scene scene;
        GameObject source;
        MeshFilter canopy;
        Mesh mesh;
        Material material;
        PixelTreeBake template;

        [SetUp]
        public void SetUp()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            folder = "Assets/FoliageHelperTest-" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", folder.Substring(7));
            scene = EditorSceneManager.NewPreviewScene();
            source = MakeObject("Shrub", null);
            source.transform.localPosition = new Vector3(3, 2, -4);
            source.transform.localRotation = Quaternion.Euler(0, 30, 0);
            source.transform.localScale = Vector3.one * 1.5f;
            mesh = new Mesh { name = "Canopy surface" };
            mesh.vertices = new[] { Vector3.zero, Vector3.right * 2, Vector3.forward * 2, Vector3.up * 2 };
            mesh.triangles = new[] { 0, 2, 1, 0, 1, 3, 0, 3, 2, 1, 2, 3 };
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            AssetDatabase.CreateAsset(mesh, folder + "/Canopy.asset");
            material = new Material(Shader.Find("PixelDemo/Leaf Cards"));
            var texture = new Texture2D(2, 2);
            texture.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white }); texture.Apply();
            AssetDatabase.CreateAsset(texture, folder + "/Leaf.asset");
            material.SetTexture("_LeafTexture", texture);
            material.SetFloat("_CardSize", .71f);
            AssetDatabase.CreateAsset(material, folder + "/Leaves.mat");
            template = ScriptableObject.CreateInstance<PixelTreeBake>();
            template.canopySurface = mesh;
            template.leafMaterial = material;
            template.targetCount = 40;
            template.minimumSpacing = .15f;
            template.cardSize = .4f;
            template.maximumWind = .2f;
            AssetDatabase.CreateAsset(template, folder + "/Template.asset");
            // Deliberately use duplicate sibling names. Mapping must use sibling identity, not name lookup.
            var trunk = MakeObject("Part", source.transform);
            trunk.AddComponent<MeshFilter>().sharedMesh = mesh;
            var trunkRenderer = trunk.AddComponent<MeshRenderer>(); trunkRenderer.sharedMaterial = material;
            trunk.AddComponent<BoxCollider>();
            var canopyObject = MakeObject("Part", source.transform);
            canopyObject.transform.localPosition = new Vector3(.5f, 2, -.2f);
            canopyObject.transform.localRotation = Quaternion.Euler(5, 10, 15);
            canopyObject.transform.localScale = Vector3.one * .8f;
            canopy = canopyObject.AddComponent<MeshFilter>(); canopy.sharedMesh = mesh;
            var renderer = canopyObject.AddComponent<MeshRenderer>(); renderer.sharedMaterial = material;
            canopyObject.AddComponent<MeshCollider>().sharedMesh = mesh;
            var lods = source.AddComponent<LODGroup>();
            lods.SetLODs(new[] { new LOD(.5f, new Renderer[] { renderer, trunkRenderer }), new LOD(.05f, new Renderer[] { renderer }) });
            PixelTreeBaker.Bake(template);
            AssetDatabase.SaveAssetIfDirty(material);
        }

        [TearDown]
        public void TearDown()
        {
            if (scene.IsValid() && scene.isLoaded) EditorSceneManager.ClosePreviewScene(scene);
            if (!string.IsNullOrEmpty(folder)) AssetDatabase.DeleteAsset(folder);
        }

        GameObject MakeObject(string name, Transform parent)
        {
            var result = EditorUtility.CreateGameObjectWithHideFlags(name, HideFlags.HideAndDontSave);
            SceneManager.MoveGameObjectToScene(result, scene);
            result.hideFlags = HideFlags.None;
            result.transform.SetParent(parent, false);
            return result;
        }

        GameObject Create(string name = "Shrub Foliage") => FoliagePrefabBuilder.Create(source, canopy, template, folder, name);

        [Test]
        public void CreationIsIsolatedPreservesHierarchyAndLodRendererIdentity()
        {
            string sourcePath = folder + "/Source.prefab";
            PrefabUtility.SaveAsPrefabAsset(source, sourcePath);
            var files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories).ToDictionary(path => path, File.ReadAllBytes);
            string hierarchyBefore = EditorJsonUtility.ToJson(source);
            var prefab = Create();
            foreach (var file in files) Assert.That(File.ReadAllBytes(file.Key), Is.EqualTo(file.Value), file.Key + " changed");
            Assert.That(EditorJsonUtility.ToJson(source), Is.EqualTo(hierarchyBefore));
            Assert.That(canopy.sharedMesh, Is.EqualTo(mesh));
            Assert.That(canopy.GetComponent<MeshRenderer>().sharedMaterial, Is.EqualTo(material));
            Assert.That(canopy.GetComponent<PixelTreeBounds>(), Is.Null);
            Assert.That(prefab.transform.localPosition, Is.EqualTo(source.transform.localPosition));
            Assert.That(prefab.transform.localRotation, Is.EqualTo(source.transform.localRotation));
            Assert.That(prefab.transform.localScale, Is.EqualTo(source.transform.localScale));
            Assert.That(prefab.transform.childCount, Is.EqualTo(2));
            var clone = prefab.transform.GetChild(1);
            Assert.That(clone.localPosition, Is.EqualTo(canopy.transform.localPosition));
            Assert.That(clone.localRotation, Is.EqualTo(canopy.transform.localRotation));
            Assert.That(clone.localScale, Is.EqualTo(canopy.transform.localScale));
            Assert.That(prefab.transform.GetChild(0).GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(mesh));
            Assert.That(prefab.transform.GetChild(0).GetComponent<BoxCollider>(), Is.Not.Null);
            Assert.That(clone.GetComponent<MeshCollider>().sharedMesh, Is.EqualTo(mesh));
            var createdBake = clone.GetComponent<PixelTreeBounds>().bake;
            Assert.That(createdBake, Is.Not.EqualTo(template));
            Assert.That(createdBake.bakedLeaves, Is.Not.EqualTo(template.bakedLeaves));
            Assert.That(createdBake.leafMaterial, Is.Not.EqualTo(material));
            Assert.That(createdBake.canopySurface, Is.EqualTo(mesh));
            Assert.That(createdBake.achievedCount, Is.EqualTo(40));
            Assert.That(clone.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(createdBake.bakedLeaves));
            Assert.That(clone.GetComponent<MeshRenderer>().sharedMaterial, Is.EqualTo(createdBake.leafMaterial));
            Assert.That(createdBake.leafMaterial.GetTexture("_LeafTexture"), Is.EqualTo(material.GetTexture("_LeafTexture")));
            var lods = prefab.GetComponent<LODGroup>().GetLODs();
            Assert.That(lods[0].renderers[0], Is.EqualTo(clone.GetComponent<MeshRenderer>()));
            Assert.That(lods[0].renderers[1], Is.EqualTo(prefab.transform.GetChild(0).GetComponent<MeshRenderer>()));
            Assert.That(lods[1].renderers[0], Is.EqualTo(clone.GetComponent<MeshRenderer>()));
        }

        [Test]
        public void RebakeKeepsMeshReferenceAndInstancesShareOwnedAssets()
        {
            var prefab = Create();
            var bake = prefab.transform.GetChild(1).GetComponent<PixelTreeBounds>().bake;
            string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(bake.bakedLeaves));
            var originalMesh = bake.bakedLeaves;
            var templateVertices = template.bakedLeaves.vertices;
            bake.targetCount = 20; bake.seed++;
            PixelTreeBaker.Bake(bake);
            Assert.That(bake.bakedLeaves, Is.EqualTo(originalMesh));
            Assert.That(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(bake.bakedLeaves)), Is.EqualTo(guid));
            Assert.That(bake.bakedLeaves.vertexCount, Is.EqualTo(80));
            Assert.That(template.bakedLeaves.vertices, Is.EqualTo(templateVertices));
            var first = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            var second = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            Assert.That(first.transform.GetChild(1).GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(originalMesh));
            Assert.That(second.transform.GetChild(1).GetComponent<MeshRenderer>().sharedMaterial, Is.EqualTo(bake.leafMaterial));
            Assert.That(first.transform.GetChild(1).GetComponent<PixelTreeBounds>().bake, Is.EqualTo(bake));
        }

        [Test]
        public void RebakeRefreshesRenderedGeometryWithoutReassigningMesh()
        {
            var ambient = Shader.GetGlobalVector("_GlobalAmbientColor");
            var clouds = Shader.GetGlobalVector("_CloudLightDirection");
            Mesh fresh = null;
            try
            {
                template.targetCount = 40; template.minimumSpacing = .01f;
                template.cardSize = .08f; template.maximumWind = 0;
                PixelTreeBaker.Bake(template);
                var leaves = MakeObject("Render rebake fixture", null); leaves.layer = 31;
                var filter = leaves.AddComponent<MeshFilter>(); filter.sharedMesh = template.bakedLeaves;
                leaves.AddComponent<MeshRenderer>().sharedMaterial = template.leafMaterial;
                var camera = MakeObject("Rebake camera", null).AddComponent<Camera>();
                camera.enabled = false; camera.scene = scene; camera.cullingMask = 1 << 31;
                camera.orthographic = true; camera.orthographicSize = 1.8f; camera.aspect = 1;
                camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.black;
                camera.allowHDR = camera.allowMSAA = false;
                camera.transform.position = new Vector3(1, 1, -5); camera.transform.LookAt(Vector3.one);
                Shader.SetGlobalVector("_GlobalAmbientColor", Vector4.one);
                Shader.SetGlobalVector("_CloudLightDirection", Vector4.zero);
                var before = CaptureFoliage(camera);
                var originalMesh = filter.sharedMesh;
                template.targetCount = 400;
                PixelTreeBaker.Bake(template);
                var rebaked = CaptureFoliage(camera);
                Assert.That(filter.sharedMesh, Is.EqualTo(originalMesh));
                Assert.That(template.achievedCount, Is.EqualTo(400));
                Assert.That(rebaked.Zip(before, (a,b) => a.Equals(b) ? 0 : 1).Sum(), Is.GreaterThan(20), "Increasing the baked count must update the geometry drawn by an already-bound renderer.");
                fresh = PixelTreeBaker.MakeLeafMesh(PixelTreeBaker.SampleSurface(template.canopySurface, template.targetCount, template.minimumSpacing, template.seed));
                filter.sharedMesh = fresh;
                Assert.That(rebaked, Is.EqualTo(CaptureFoliage(camera)), "An in-place rebake must render identically to fresh geometry.");
            }
            finally
            {
                if (fresh != null) Object.DestroyImmediate(fresh);
                Shader.SetGlobalVector("_GlobalAmbientColor", ambient);
                Shader.SetGlobalVector("_CloudLightDirection", clouds);
            }
        }

        static Color32[] CaptureFoliage(Camera camera)
        {
            var target = RenderTexture.GetTemporary(256, 256, 24, RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active;
            var image = new Texture2D(256, 256, TextureFormat.RGBA32, false);
            try
            {
                RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = target });
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, 256, 256), 0, 0); image.Apply();
                return image.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(image);
            }
        }

        [Test]
        public void PrefabSourceAndNestedCanopyKeepOverridesAndBoundsAfterReload()
        {
            string nestedPath = folder + "/Nested.prefab";
            PrefabUtility.SaveAsPrefabAsset(canopy.gameObject, nestedPath);
            var nested = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(nestedPath), scene);
            nested.transform.SetParent(source.transform, false);
            var original = canopy;
            canopy = nested.GetComponent<MeshFilter>();
            canopy.GetComponent<MeshRenderer>().enabled = false;
            var previousBounds = canopy.gameObject.AddComponent<PixelTreeBounds>(); previousBounds.bake = template;
            string sourcePath = folder + "/Source.prefab";
            PrefabUtility.SaveAsPrefabAsset(source, sourcePath);
            source = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath);
            canopy = source.transform.GetChild(2).GetComponent<MeshFilter>();
            byte[] sourceBytes = File.ReadAllBytes(sourcePath), nestedBytes = File.ReadAllBytes(nestedPath);
            var prefab = Create();
            string path = AssetDatabase.GetAssetPath(prefab);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var clone = AssetDatabase.LoadAssetAtPath<GameObject>(path).transform.GetChild(2);
            Assert.That(clone.GetComponents<PixelTreeBounds>().Length, Is.EqualTo(1));
            Assert.That(clone.GetComponent<MeshRenderer>().enabled, Is.False);
            Assert.That(PrefabUtility.IsPartOfPrefabInstance(clone), Is.True);
            Assert.That(clone.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(clone.GetComponent<PixelTreeBounds>().bake.bakedLeaves));
            Assert.That(File.ReadAllBytes(sourcePath), Is.EqualTo(sourceBytes));
            Assert.That(File.ReadAllBytes(nestedPath), Is.EqualTo(nestedBytes));
            Assert.That(original.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(mesh));
        }

        [Test]
        public void RepeatedNamesProduceIndependentOutputs()
        {
            var first = Create(); var second = Create();
            Assert.That(AssetDatabase.GetAssetPath(first), Is.Not.EqualTo(AssetDatabase.GetAssetPath(second)));
            Assert.That(first.transform.GetChild(1).GetComponent<MeshFilter>().sharedMesh, Is.Not.EqualTo(second.transform.GetChild(1).GetComponent<MeshFilter>().sharedMesh));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CreationMapsCanopyPastUnsavedSiblings(bool nested)
        {
            if (nested)
            {
                var branch = MakeObject("Part", source.transform);
                canopy.transform.SetParent(branch.transform, false);
                var generated = MakeObject("Part", branch.transform);
                generated.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;
                generated.transform.SetAsFirstSibling();
            }
            var transientSibling = MakeObject("Part", source.transform);
            transientSibling.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;
            transientSibling.transform.SetAsFirstSibling();
            // A non-save-related flag must not make an ordinary sibling disappear from the mapping.
            source.transform.GetChild(1).gameObject.hideFlags = HideFlags.NotEditable;
            string hierarchyBefore = EditorJsonUtility.ToJson(source);
            var prefab = Create();
            var createdBounds = prefab.GetComponentsInChildren<PixelTreeBounds>(true).Single();
            var createdCanopy = createdBounds.GetComponent<MeshFilter>();
            Assert.That(createdCanopy.sharedMesh, Is.EqualTo(createdBounds.bake.bakedLeaves));
            Assert.That(createdCanopy.transform.localPosition, Is.EqualTo(canopy.transform.localPosition));
            Assert.That(createdCanopy.transform.localRotation, Is.EqualTo(canopy.transform.localRotation));
            Assert.That(prefab.transform.childCount, Is.EqualTo(2));
            Assert.That(nested ? createdCanopy.transform.parent.childCount : prefab.transform.childCount, Is.EqualTo(nested ? 1 : 2));
            Assert.That(prefab.GetComponent<LODGroup>().GetLODs()[0].renderers[0], Is.EqualTo(createdCanopy.GetComponent<MeshRenderer>()));
            Assert.That(EditorJsonUtility.ToJson(source), Is.EqualTo(hierarchyBefore));
            Assert.That(transientSibling, Is.Not.Null);
            Assert.That(canopy.sharedMesh, Is.EqualTo(mesh));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UnsavableCanopyOrAncestorIsRejectedBeforeCreatingAssets(bool ancestor)
        {
            (ancestor ? source : canopy.gameObject).hideFlags = HideFlags.DontSaveInEditor;
            var paths = AssetDatabase.FindAssets("", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(path => path).ToArray();
            Assert.That(FoliagePrefabBuilder.Validate(source, canopy, template), Does.Contain("excluded from prefab saves"));
            Assert.Throws<ArgumentException>(() => Create());
            Assert.That(AssetDatabase.FindAssets("", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(path => path).ToArray(), Is.EqualTo(paths));
        }

        [Test]
        public void SourceCanBeTheCanopyObjectItself()
        {
            source = canopy.gameObject;
            var prefab = Create();
            Assert.That(prefab.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(prefab.GetComponent<PixelTreeBounds>().bake.bakedLeaves));
            Assert.That(prefab.GetComponent<MeshCollider>().sharedMesh, Is.EqualTo(mesh));
            Assert.That(canopy.sharedMesh, Is.EqualTo(mesh));
        }

        [Test]
        public void CreationDoesNotSaveDirtyTemplateOrUnrelatedAssets()
        {
            var unrelated = new Material(material);
            AssetDatabase.CreateAsset(unrelated, folder + "/Unrelated.mat");
            byte[] unrelatedBytes = File.ReadAllBytes(folder + "/Unrelated.mat");
            byte[] templateBytes = File.ReadAllBytes(folder + "/Template.asset");
            byte[] materialBytes = File.ReadAllBytes(folder + "/Leaves.mat");
            unrelated.SetFloat("_WindSpeed", 19); EditorUtility.SetDirty(unrelated);
            material.SetFloat("_WindSpeed", 7); EditorUtility.SetDirty(material);
            template.targetCount = 25; EditorUtility.SetDirty(template);
            var prefab = Create();
            Assert.That(File.ReadAllBytes(folder + "/Unrelated.mat"), Is.EqualTo(unrelatedBytes));
            Assert.That(File.ReadAllBytes(folder + "/Template.asset"), Is.EqualTo(templateBytes));
            Assert.That(File.ReadAllBytes(folder + "/Leaves.mat"), Is.EqualTo(materialBytes));
            Assert.That(EditorUtility.IsDirty(unrelated), Is.True);
            Assert.That(EditorUtility.IsDirty(template), Is.True);
            Assert.That(EditorUtility.IsDirty(material), Is.True);
            var bake = prefab.transform.GetChild(1).GetComponent<PixelTreeBounds>().bake;
            Assert.That(bake.achievedCount, Is.EqualTo(25));
            Assert.That(bake.leafMaterial.GetFloat("_WindSpeed"), Is.EqualTo(7));
        }

        [TestCase(1)] [TestCase(2)] [TestCase(3)] [TestCase(4)]
        public void PartialFailureRemovesOnlyNewOutput(int failureStep)
        {
            var existing = Create();
            var paths = AssetDatabase.FindAssets("", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(path => path).ToArray();
            int step = 0;
            Assert.Throws<InvalidOperationException>(() => FoliagePrefabBuilder.Create(source, canopy, template, folder, "Shrub Foliage", path =>
            {
                if (++step == failureStep) throw new InvalidOperationException("Injected asset write failure");
            }));
            Assert.That(AssetDatabase.FindAssets("", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(path => path).ToArray(), Is.EqualTo(paths));
            Assert.That(existing, Is.Not.Null);
            Assert.That(template.bakedLeaves, Is.Not.Null);
        }

        [Test]
        public void InvalidSettingsGeometryTransformsAndLodsFailBeforeWriting()
        {
            void Rejected(string expected)
            {
                Assert.That(FoliagePrefabBuilder.Validate(source, canopy, template), Does.Contain(expected));
                int count = AssetDatabase.FindAssets("", new[] { folder }).Length;
                Assert.Throws<ArgumentException>(() => Create());
                Assert.That(AssetDatabase.FindAssets("", new[] { folder }).Length, Is.EqualTo(count));
            }
            canopy.transform.localScale = new Vector3(1, 2, 1); Rejected("uniform");
            canopy.transform.localScale = -Vector3.one; Rejected("uniform");
            canopy.transform.localScale = Vector3.one;
            template.minimumSpacing = float.NaN; Rejected("Spacing"); template.minimumSpacing = .1f;
            template.cardSize = float.PositiveInfinity; Rejected("Card Size"); template.cardSize = .4f;
            template.maximumWind = -.1f; Rejected("Wind"); template.maximumWind = .2f;
            template.targetCount = 16001; Rejected("Count"); template.targetCount = 40;
            template.canopySurface = template.bakedLeaves; Rejected("mesh"); template.canopySurface = mesh;
            material.SetTexture("_LeafTexture", null); Rejected("texture");
            material.SetTexture("_LeafTexture", AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "/Leaf.asset"));
            source.GetComponent<LODGroup>().SetLODs(new[] { new LOD(.5f, new Renderer[] { null }) }); Rejected("LOD");
            source.GetComponent<LODGroup>().SetLODs(Array.Empty<LOD>());
            mesh.vertices = new[] { Vector3.zero, Vector3.zero, Vector3.zero, Vector3.zero }; Rejected("nondegenerate");
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.forward, new Vector3(float.NaN, 0, 0) }; Rejected("nonfinite");
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.forward, Vector3.up };
            mesh.UploadMeshData(true); Rejected("Read/Write");
        }

        [TestCase("Packages", "Foliage")]
        [TestCase("Assets/../Library", "Foliage")]
        [TestCase("Assets", "../Existing")]
        [TestCase("Assets", "Bad:Name")]
        [TestCase("Assets", "Trailing.")]
        [TestCase("Assets", "CON")]
        public void InvalidDestinationsAreRejected(string output, string name)
        {
            Assert.That(FoliagePrefabBuilder.ValidateDestination(output, name), Is.Not.Null);
            Assert.Throws<ArgumentException>(() => FoliagePrefabBuilder.Create(source, canopy, template, output, name));
        }

        [TestCase(0f)]
        [TestCase(.2f)]
        [TestCase(1f)]
        public void BoundsCoverBillboardCornersWindAndRainUnderCameraRotation(float sizeVariation)
        {
            var prefab = Create();
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            var foliage = instance.transform.GetChild(1);
            var renderer = foliage.GetComponent<MeshRenderer>();
            renderer.sharedMaterial.SetFloat("_RainBobbing", .2f);
            renderer.sharedMaterial.SetFloat("_SizeVariation", sizeVariation);
            foliage.GetComponent<PixelTreeBounds>().SendMessage("LateUpdate");
            var bake = foliage.GetComponent<PixelTreeBounds>().bake;
            float half = bake.cardSize * (1 + sizeVariation) * .5f;
            float scale = foliage.localToWorldMatrix.GetColumn(0).magnitude;
            var camera = MakeObject("Camera", null).AddComponent<Camera>();
            foreach (float yaw in new[] { 0f, 45f, 90f, 180f, 270f })
            {
                camera.transform.rotation = Quaternion.Euler(30, yaw, 0);
                foreach (var center in bake.bakedLeaves.vertices.Distinct())
                    foreach (float x in new[] { -half, half }) foreach (float y in new[] { -half, half })
                    foreach (float tilt in new[] { 0f, 25f, 45f, 90f, 180f })
                    {
                        foreach (float wave in new[] { -1f, 1f })
                        {
                            var rotated = Quaternion.AngleAxis(tilt, Vector3.forward) * new Vector3(x, y, 0);
                            var corner = foliage.TransformPoint(center) + (camera.transform.right * rotated.x + camera.transform.up * rotated.y) * scale;
                            corner += new Vector3(1, 0, .38f) * (wave * bake.maximumWind * Mathf.Clamp01(center.y * .3f) * scale);
                            float maximumDip = .2f * AtmosphereRainSettings.MaximumLeafResponseStrength;
                            foreach (float dip in new[] { -maximumDip, maximumDip })
                                Assert.That(renderer.localBounds.Contains(foliage.InverseTransformPoint(corner + Vector3.up * (dip * scale))), Is.True,
                                    "Rotated billboard escaped its foliage bounds during rain response at size variation " + sizeVariation);
                        }
                    }
            }
        }

        [Test]
        public void ExistingSamplerRemainsDeterministic() => PixelTreeBaker.CheckSampler();
    }
}
