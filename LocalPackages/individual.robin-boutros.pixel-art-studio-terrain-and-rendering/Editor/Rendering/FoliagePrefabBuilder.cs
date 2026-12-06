using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PixelDemo.Atmosphere.Editor
{
    /// <summary>Creates an independent foliage prefab and bake assets without editing its sources.</summary>
    public static class FoliagePrefabBuilder
    {
        public static string Validate(GameObject source, MeshFilter canopy, PixelTreeBake template)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "Exit Play Mode before creating foliage assets.";
            if (source == null) return "Choose a source hierarchy, such as a bush, shrub or tree prefab.";
            if (EditorUtility.IsPersistent(source) && AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GetAssetPath(source)) != source)
                return "Choose the root of the source prefab or model asset, then select its canopy below.";
            if (canopy == null || !canopy.transform.IsChildOf(source.transform)) return "Choose a canopy Mesh Filter inside the source hierarchy.";
            var renderer = canopy.GetComponent<MeshRenderer>();
            if (renderer == null || canopy.GetComponents<Renderer>().Length != 1) return "The canopy needs one static Mesh Renderer on the same object as its Mesh Filter.";
            if (ExcludedFromPrefab(canopy) || ExcludedFromPrefab(renderer)) return "The selected canopy components are excluded from prefab saves. Choose a persistent source canopy.";
            for (var current = canopy.transform; current != null; current = current == source.transform ? null : current.parent)
                if (ExcludedFromPrefab(current.gameObject) || ExcludedFromPrefab(current))
                    return "The selected canopy or one of its ancestors is excluded from prefab saves. Choose a persistent source hierarchy.";
            if (template == null || !EditorUtility.IsPersistent(template)) return "Choose a saved Foliage Surface Bake asset to use as a template.";
            if (canopy.sharedMesh == null || canopy.sharedMesh != template.canopySurface) return "Set the template's Canopy Surface to the selected canopy's mesh.";
            if (!EditorUtility.IsPersistent(canopy.sharedMesh)) return "Save the canopy mesh as an asset before creating a foliage prefab.";
            if (template.leafMaterial == null || template.leafMaterial.shader == null || template.leafMaterial.shader.name != "PixelDemo/Leaf Cards")
                return "Assign a leaf material using the PixelDemo/Leaf Cards shader to the template.";
            if (!EditorUtility.IsPersistent(template.leafMaterial)) return "Save the leaf material as an asset before creating a foliage prefab.";
            if (template.leafMaterial.GetTexture("_LeafTexture") == null) return "Assign a Leaf cluster texture to the template's leaf material.";
            if (template.targetCount < 1 || template.targetCount > 16000) return "Target Count must be between 1 and 16,000 cards.";
            if (!Finite(template.minimumSpacing) || template.minimumSpacing < .01f) return "Minimum Spacing must be finite and at least 0.01 canopy-local units.";
            if (!Finite(template.cardSize) || template.cardSize < .01f) return "Card Size must be finite and at least 0.01.";
            if (!Finite(template.maximumWind) || template.maximumWind < 0 || template.maximumWind > .5f) return "Maximum Wind must be between 0 and 0.5.";
            if (!Uniform(source.transform.localToWorldMatrix) || !Uniform(canopy.transform.localToWorldMatrix))
                return "The source root and canopy need positive uniform effective scale with no shear. Check their parent transforms.";
            // Every intermediate transform is retained, so a compensating scale higher up cannot hide unsupported foliage scaling.
            for (var current = canopy.transform; current != null; current = current == source.transform ? null : current.parent)
                if (current.localScale.x <= 0 || current.localScale.y <= 0 || current.localScale.z <= 0 ||
                    !Uniform(Matrix4x4.TRS(current.localPosition, current.localRotation, current.localScale)))
                    return "Use positive uniform local scale throughout the root-to-canopy hierarchy.";
            foreach (var group in source.GetComponentsInChildren<LODGroup>(true))
                foreach (var lod in group.GetLODs())
                    foreach (var item in lod.renderers)
                        if (item == null || !item.transform.IsChildOf(source.transform))
                            return "Every LOD renderer must reference a renderer inside the selected source hierarchy. Repair missing or external LOD references first.";
            foreach (var transform in source.GetComponentsInChildren<Transform>(true))
                if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(transform.gameObject) != 0)
                    return "Repair missing scripts in the source hierarchy before creating its foliage prefab.";
            return ValidateGeometry(canopy.sharedMesh);
        }

        public static string ValidateDestination(string folder, string name)
        {
            if (string.IsNullOrWhiteSpace(folder) || (folder != "Assets" && !folder.StartsWith("Assets/", StringComparison.Ordinal)) ||
                folder.Contains("\\") || folder.Contains("/../") || folder.EndsWith("/..", StringComparison.Ordinal) ||
                !AssetDatabase.IsValidFolder(folder)) return "Choose an existing output folder inside this project's Assets folder.";
            if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name == "." || name == ".." ||
                name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.IndexOfAny(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }) >= 0 ||
                name.EndsWith(".", StringComparison.Ordinal) ||
                System.Text.RegularExpressions.Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                return "Enter a prefab name without path separators, reserved characters/names or trailing periods/spaces.";
            string full = Path.GetFullPath(folder);
            string assets = Path.GetFullPath(Application.dataPath);
            if (full != assets && !full.StartsWith(assets + Path.DirectorySeparatorChar, StringComparison.Ordinal)) return "The output folder must be inside Assets.";
            // Do not follow a linked folder into a package or an unrelated location.
            for (var directory = new DirectoryInfo(full); directory != null && directory.FullName != assets; directory = directory.Parent)
                if ((directory.Attributes & FileAttributes.ReparsePoint) != 0) return "Choose an output folder that is not a symbolic link.";
            if ((File.GetAttributes(full) & FileAttributes.ReadOnly) != 0) return "Choose a writable output folder.";
            return null;
        }

        public static GameObject Create(GameObject source, MeshFilter canopy, PixelTreeBake template, string folder, string name)
            => Create(source, canopy, template, folder, name, null);

        // The observer also lets validation exercise rollback after each asset write.
        internal static GameObject Create(GameObject source, MeshFilter canopy, PixelTreeBake template, string folder, string name, Action<string> assetCreated)
        {
            string error = Validate(source, canopy, template) ?? ValidateDestination(folder, name);
            if (error != null) throw new ArgumentException(error);
            var indices = new List<int>();
            // Unity omits DontSaveInEditor siblings when it serializes the snapshot. Scene indices
            // (for example, after generated terrain chunks) are not indices into that saved hierarchy.
            for (var current = canopy.transform; current != source.transform; current = current.parent)
            {
                int savedIndex = 0;
                for (int i = 0; i < current.GetSiblingIndex(); i++)
                {
                    var sibling = current.parent.GetChild(i);
                    if (!ExcludedFromPrefab(sibling.gameObject) && !ExcludedFromPrefab(sibling)) savedIndex++;
                }
                indices.Add(savedIndex);
            }
            GameObject clone = null;
            string ownedFolder = null;
            var transient = new List<Object>();
            try
            {
                string proposed = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + name);
                string guid = AssetDatabase.CreateFolder(folder, Path.GetFileName(proposed));
                if (string.IsNullOrEmpty(guid)) throw new IOException("Could not create the foliage output folder. Check folder permissions.");
                ownedFolder = AssetDatabase.GUIDToAssetPath(guid);
                // A prefab snapshot preserves nested prefab links and internal renderer/script references.
                // Object.Instantiate loses nested prefab connections on a scene hierarchy.
                string snapshotPath = ownedFolder + "/" + name + ".source.prefab";
                if (PrefabUtility.SaveAsPrefabAsset(source, snapshotPath) == null) throw new IOException("Could not copy the source hierarchy into a prefab.");
                clone = PrefabUtility.LoadPrefabContents(snapshotPath);
                clone.name = name;
                if (PrefabUtility.IsPartOfPrefabInstance(clone)) PrefabUtility.UnpackPrefabInstance(clone, PrefabUnpackMode.OutermostRoot, InteractionMode.AutomatedAction);
                var selected = clone.transform;
                for (int i = indices.Count - 1; i >= 0; i--)
                {
                    if (indices[i] >= selected.childCount)
                        throw new InvalidOperationException("The source hierarchy changed during prefab preparation. Choose the foliage hierarchy itself as the source and try again.");
                    selected = selected.GetChild(indices[i]);
                }
                var filter = selected.GetComponent<MeshFilter>();
                var renderer = selected.GetComponent<MeshRenderer>();
                if (filter == null || renderer == null || filter.sharedMesh != template.canopySurface)
                    throw new InvalidOperationException("The source changed while cloning. No foliage prefab was created.");

                var bake = Object.Instantiate(template);
                transient.Add(bake);
                bake.name = name + " Bake";
                bake.bakedLeaves = null;
                bake.achievedCount = 0;
                var material = new Material(template.leafMaterial) { name = name + " Leaves" };
                transient.Add(material);
                bake.leafMaterial = material;
                Write(material, ownedFolder + "/" + name + " Leaves.mat");
                Write(bake, ownedFolder + "/" + name + " Bake.asset");
                // Bake only helper-owned assets. The source template's mesh and material are never passed to Bake.
                PixelTreeBaker.Bake(bake);
                assetCreated?.Invoke(AssetDatabase.GetAssetPath(bake.bakedLeaves));
                filter.sharedMesh = bake.bakedLeaves;
                renderer.sharedMaterials = new[] { material };
                var bounds = selected.GetComponent<PixelTreeBounds>();
                if (bounds == null) bounds = selected.gameObject.AddComponent<PixelTreeBounds>();
                bounds.bake = bake;
                // Initialize bounds even when the source canopy is disabled.
                float sizeVariation = material.HasProperty("_SizeVariation") ? Mathf.Clamp01(material.GetFloat("_SizeVariation")) : .2f;
                float expansion = bake.cardSize * (1 + sizeVariation) * .707107f + bake.maximumWind * 1.08f;
                var localBounds = bake.bakedLeaves.bounds;
                localBounds.Expand(2 * expansion);
                renderer.localBounds = localBounds;
                RecordOverrides(filter); RecordOverrides(renderer); RecordOverrides(bounds);
                string path = ownedFolder + "/" + name + ".prefab";
                var prefab = PrefabUtility.SaveAsPrefabAsset(clone, path, out bool success);
                if (!success || prefab == null) throw new IOException("Unity could not save the foliage prefab. Check the source hierarchy and folder permissions.");
                assetCreated?.Invoke(path);
                AssetDatabase.SaveAssetIfDirty(bake);
                AssetDatabase.SaveAssetIfDirty(material);
                PrefabUtility.UnloadPrefabContents(clone);
                clone = null;
                if (!AssetDatabase.DeleteAsset(snapshotPath)) throw new IOException("Could not remove the temporary foliage source snapshot.");
                return prefab;

                void Write(Object asset, string assetPath)
                {
                    AssetDatabase.CreateAsset(asset, assetPath);
                    if (!EditorUtility.IsPersistent(asset)) throw new IOException("Could not save " + assetPath);
                    assetCreated?.Invoke(assetPath);
                }
            }
            catch
            {
                if (clone != null) { PrefabUtility.UnloadPrefabContents(clone); clone = null; }
                // This unique folder belongs to this attempt alone. Never remove source or pre-existing paths.
                if (!string.IsNullOrEmpty(ownedFolder) && !AssetDatabase.DeleteAsset(ownedFolder))
                    Debug.LogError("Foliage creation failed, and Unity could not remove its new output folder: " + ownedFolder);
                throw;
            }
            finally
            {
                if (clone != null) PrefabUtility.UnloadPrefabContents(clone);
                foreach (var item in transient) if (item != null && !EditorUtility.IsPersistent(item)) Object.DestroyImmediate(item);
            }
        }

        static void RecordOverrides(Object item)
        {
            if (PrefabUtility.IsPartOfPrefabInstance(item)) PrefabUtility.RecordPrefabInstancePropertyModifications(item);
        }

        static bool ExcludedFromPrefab(Object item) => (item.hideFlags & HideFlags.DontSaveInEditor) != 0;

        static string ValidateGeometry(Mesh mesh)
        {
            if (!mesh.isReadable) return "Enable Read/Write on the canopy mesh's import settings.";
            var vertices = mesh.vertices;
            foreach (var vertex in vertices)
                if (!Finite(vertex.x) || !Finite(vertex.y) || !Finite(vertex.z)) return "The canopy mesh contains nonfinite vertex positions.";
            foreach (var normal in mesh.normals)
                if (!Finite(normal.x) || !Finite(normal.y) || !Finite(normal.z)) return "The canopy mesh contains nonfinite normals.";
            double area = 0;
            for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
            {
                if (mesh.GetTopology(submesh) != MeshTopology.Triangles) return "The canopy must contain triangle submeshes only.";
                var triangles = mesh.GetTriangles(submesh);
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    var cross = Vector3.Cross(vertices[triangles[i + 1]] - vertices[triangles[i]], vertices[triangles[i + 2]] - vertices[triangles[i]]);
                    if (!Finite(cross.sqrMagnitude)) return "The canopy geometry is too large to bake safely. Reduce its mesh-local coordinates.";
                    area += cross.magnitude * .5;
                }
            }
            return area < .000001 ? "The canopy has no nondegenerate triangles to sample." : null;
        }

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool Uniform(Matrix4x4 matrix)
        {
            Vector3 x = matrix.GetColumn(0), y = matrix.GetColumn(1), z = matrix.GetColumn(2), p = matrix.GetColumn(3);
            float size = x.magnitude;
            if (!Finite(size) || size < .00001f || !Finite(p.x) || !Finite(p.y) || !Finite(p.z)) return false;
            x /= size; y /= size; z /= size;
            return Finite(y.sqrMagnitude) && Finite(z.sqrMagnitude) &&
                Mathf.Abs(y.sqrMagnitude - 1) < .0001f && Mathf.Abs(z.sqrMagnitude - 1) < .0001f &&
                Mathf.Abs(Vector3.Dot(x, y)) < .0001f && Mathf.Abs(Vector3.Dot(x, z)) < .0001f && Mathf.Abs(Vector3.Dot(y, z)) < .0001f &&
                Vector3.Dot(Vector3.Cross(x, y), z) > .9999f;
        }
    }
}
