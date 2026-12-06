using System;
using System.Diagnostics;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace TerrainAuthoring.Editor
{
    public static class TerrainPlantChecks
    {
        [Serializable] public sealed class Result { public bool passed; public int assertions, denseCount, denseBatches; public double paintMilliseconds, prepareMilliseconds; public string details; }
        public static Result Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play Mode before plant checks.");
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty) throw new InvalidOperationException("Save open scenes before plant checks.");
            var result = new Result();
            void Require(bool condition, string message) { result.assertions++; if (!condition) throw new InvalidOperationException(message); }
            var scene = EditorSceneManager.NewPreviewScene();
            var palette = ScriptableObject.CreateInstance<TerrainPalette>();
            var texture = Resources.Load<Texture2D>("TerrainAuthoring/GrassSprite");
            Require(texture, "Included grass silhouette is available for testing non-readable plant textures.");
            GameObject go = null;
            try
            {
                go = new GameObject("Plant checks"); go.SetActive(false); SceneManager.MoveGameObjectToScene(go, scene);
                var terrain = go.AddComponent<MeshTerrain>(); terrain.samplesX = terrain.samplesZ = 9; terrain.cellSize = Vector2.one;
                terrain.palette = palette; terrain.collision = false; terrain.grassEnabled = true; terrain.storage = TerrainStorage.RegenerateOnLoad;
                terrain.AddChunk(new Vector2Int(-1, 0)); terrain.AddChunk(Vector2Int.zero); terrain.AddChunk(Vector2Int.right);
                terrain.RebuildAll();
                CheckMixedMaterials(terrain, Require);
                var plants = go.AddComponent<TerrainPlants>();
                var first = new TerrainPlantType { name = "Flowers", texture = texture };
                var second = new TerrainPlantType { name = "Reeds", texture = texture, size = new Vector2(.3f, 3) };
                plants.types.Add(first); plants.types.Add(second);
                var brush = new TerrainBrushSettings { mode = TerrainBrushMode.Plants, radius = 3, falloff = false, plantDensity = 4, plantSizeVariation = .2f, plantType = first.id };
                var point = new Vector3(0, 0, 4);
                string source = EditorJsonUtility.ToJson(terrain);
                var meshes = terrain.Cache.chunks.Select(c => (c.mesh, TerrainMeshRevision.Get(c.mesh), c.grassHash, c.grass.Count)).ToArray();
                using (var stroke = new TerrainStroke(terrain, "Plant test stroke", true))
                {
                    Require(TerrainPlantBrush.Apply(plants, point, brush, false) > 0, "Painting adds plants.");
                    brush.plantType = second.id; Require(TerrainPlantBrush.Apply(plants, point, brush, false) > 0, "A second type mixes into the same patch.");
                    stroke.Finish();
                }
                int count = plants.PlacementCount;
                Require(plants.chunks.Count == 2 && plants.chunks.Any(c => c.coordinate.x == -1), "Painting crosses negative chunk boundaries.");
                Require(TerrainPlantBrush.Apply(plants, point, brush, false) == 0 && plants.PlacementCount == count, "Repeated passes cannot duplicate a type at the same candidate.");
                Require(source == EditorJsonUtility.ToJson(terrain), "Plant strokes preserve every terrain setting, grass rule and decorative accent.");
                Require(meshes.All(c => TerrainMeshRevision.Get(c.mesh) == c.Item2) && terrain.Cache.chunks.Select(c => (c.mesh, TerrainMeshRevision.Get(c.mesh), c.grassHash, c.grass.Count)).SequenceEqual(meshes), "Plant strokes do not rebuild terrain or grass.");
                Undo.PerformUndo(); Require(plants.PlacementCount == 0, "One Undo reverses the entire multi-stamp plant stroke.");
                Undo.PerformRedo(); Require(plants.PlacementCount == count, "Redo restores both types.");
                using (var stroke = new TerrainStroke(terrain, "Erase test stroke", true))
                {
                    Require(TerrainPlantBrush.Apply(plants, point, brush, true) == count && plants.PlacementCount == 0, "One eraser clears every type in the footprint."); stroke.Finish();
                }
                Undo.PerformUndo(); Require(plants.PlacementCount == count, "Erasing supports Undo.");
                using (var stroke = new TerrainStroke(terrain, "Cancelled plant stroke", true))
                { TerrainPlantBrush.Apply(plants, point, brush, true); stroke.Cancel(); }
                Require(plants.PlacementCount == count, "Cancelling a stroke restores its original plants.");
                foreach (var chunk in plants.chunks) foreach (var p in chunk.placements)
                    Require(p.scale >= .8f && p.scale <= 1.2f && p.typeId != null, "Placement variation and stable type references are serialized.");
                plants.Invalidate(); plants.PrepareRendering();
                Require(plants.RenderError == null && plants.InstanceCount == count && plants.BatchCount > 0, "Independent plant batches and non-readable texture upload prepare successfully.");
                int builds = plants.BatchRebuildCount; plants.PrepareRendering();
                Require(plants.BatchRebuildCount == builds, "Idle cameras reuse prepared plant batches.");
                plants.types.Reverse(); plants.Invalidate(); plants.PrepareRendering();
                int firstCount = plants.chunks.SelectMany(c => c.placements).Count(p => p.typeId == first.id);
                Require(plants.InstanceCount == count && firstCount > 0 && firstCount < count, "Reordering types preserves their placements.");
                first.enabled = false; plants.Invalidate(); plants.PrepareRendering();
                Require(plants.InstanceCount == count - firstCount && plants.PlacementCount == count, "Hiding a type retains its authored placements.");
                first.enabled = true; plants.Invalidate();
                var clone = Object.Instantiate(go); SceneManager.MoveGameObjectToScene(clone, scene);
                try
                {
                    var copy = clone.GetComponent<TerrainPlants>();
                    Require(copy.PlacementCount == count && copy.types[0].id == plants.types[0].id, "Terrain duplication deep-copies plant records with stable IDs.");
                    copy.chunks[0].placements.Clear(); Require(plants.PlacementCount == count, "Editing a duplicate cannot affect the source terrain.");
                }
                finally { Object.DestroyImmediate(clone); }
                CheckSaveReload(go, count, Require);
                var projection = new TerrainPlantSurface(terrain);
                Require(projection.TryProject(new Vector2(2, 2), out var root, out _) && Mathf.Abs(root.y) < .001f, "Plants project onto the original ground.");
                foreach (var chunk in terrain.chunks) for (int i = 0; i < chunk.heights.Length; i++) chunk.heights[i] = 2;
                terrain.RebuildAll(); plants.PrepareRendering();
                Require(new TerrainPlantSurface(terrain).TryProject(new Vector2(2, 2), out root, out _) && Mathf.Abs(root.y - 2) < .001f && plants.BatchRebuildCount > builds, "Sculpted terrain reprojects plant roots.");
                foreach (TerrainShape shape in Enum.GetValues(typeof(TerrainShape)))
                {
                    foreach (var chunk in terrain.chunks) chunk.shape = shape;
                    terrain.RebuildAll();
                    var floors = new TerrainPlantSurface(terrain);
                    Require(floors.TryProject(new Vector2(1.3f, 2.7f), out root, out _) &&
                        TerrainSurfacePicker.RaycastSurface(terrain, new Ray(root + Vector3.up * 50, Vector3.down), out var hit) && Mathf.Abs(hit.point.y - root.y) < .001f,
                        "Floor projection matches emitted terrain for " + shape);
                }
                terrain.grassEnabled = false; foreach (var chunk in terrain.chunks) Array.Fill(chunk.grass, GrassRule.Disabled);
                terrain.RebuildAll(); plants.Invalidate(); plants.PrepareRendering();
                Require(plants.InstanceCount == count && terrain.Cache.chunks.All(c => c.grass.Count == 0), "Plants render with grass globally and locally disabled.");
                foreach (var chunk in terrain.chunks) Array.Fill(chunk.ground, (byte)15);
                Require(!new TerrainPlantSurface(terrain).TryProject(new Vector2(2, 2), out _, out _), "Void surfaces reject plants.");
                foreach (var chunk in terrain.chunks) Array.Fill(chunk.ground, (byte)0);
                plants.chunks.Clear(); plants.Invalidate(); brush.plantType = first.id; brush.falloff = true;
                int soft = TerrainPlantBrush.Apply(plants, point, brush, false);
                plants.chunks.Clear(); plants.Invalidate(); brush.falloff = false;
                int hard = TerrainPlantBrush.Apply(plants, point, brush, false);
                Require(soft > 0 && soft < hard, "Falloff creates a softer, lower-density edge.");
                brush.square = true; plants.chunks.Clear(); plants.Invalidate();
                int square = TerrainPlantBrush.Apply(plants, point, brush, false);
                Require(square > hard, "Square brush includes its corners.");
                brush.radius = 50; var clock = Stopwatch.StartNew();
                TerrainPlantBrush.Apply(plants, new Vector3(4, 0, 4), brush, false); clock.Stop(); result.paintMilliseconds = clock.Elapsed.TotalMilliseconds;
                clock.Restart(); plants.PrepareRendering(); clock.Stop(); result.prepareMilliseconds = clock.Elapsed.TotalMilliseconds;
                result.denseCount = plants.InstanceCount; result.denseBatches = plants.BatchCount;
                Require(result.denseCount > 700 && result.denseBatches < 50, "A dense patch uses bounded spatial batches, without per-plant GameObjects.");
                Require(go.GetComponentsInChildren<Transform>(true).Length <= 4, "Plant count does not grow the scene hierarchy.");
                var shader = Resources.Load<Shader>("TerrainAuthoring/TerrainPlants");
                Require(shader && !ShaderUtil.ShaderHasError(shader), "Plant shader compiles without errors.");
                CheckBatchInvalidation(scene, palette, texture, Require);
                CheckSizeControls(Require);
                result.passed = true; result.details = "Paint/mix/deduplication, grass isolation, multi-stamp Undo/Redo and cancellation, negative chunk seams, stable IDs/reordering, hidden types, duplication isolation, scene/prefab reload, terrain reprojection and shapes, void rejection, brush footprints/falloff, dense instanced preparation, proportional size controls and shader checks passed.";
            }
            finally
            {
                if (go) { Undo.ClearUndo(go.GetComponent<TerrainPlants>()); Object.DestroyImmediate(go); }
                EditorSceneManager.ClosePreviewScene(scene); Object.DestroyImmediate(palette);
            }
            return result;
        }
        static void CheckSizeControls(Action<bool, string> require)
        {
            var window = ScriptableObject.CreateInstance<TerrainWindow>();
            try
            {
                window.Show();
                var root = window.rootVisualElement; root.Clear();
                var type = new TerrainPlantType { size = new Vector2(.3f, 3) };
                int edits = 0;
                void Edit(string label, Action action) { edits++; action(); }
                window.AddPlantSizeControls(root, type, Edit);
                var size = root.Q<UnityEngine.UIElements.Vector2Field>("plant-size");
                var sizeLock = root.Q<Toggle>("plant-size-lock");
                require(size != null && sizeLock != null && !sizeLock.value, "Plant sizes start unlocked with an adjacent proportion toggle.");
                size.value = new Vector2(.6f, 3);
                require(type.size == new Vector2(.6f, 3), "Unlocked width edits leave height unchanged.");
                sizeLock.value = true;
                require(edits == 1 && type.size == size.value, "Enabling the lock does not resize plants or create a terrain edit.");
                size.value = new Vector2(1.2f, 3);
                require(Vector2.Distance(type.size, new Vector2(1.2f, 6)) < .0001f && size.value == type.size, "Locked width edits scale height and refresh both displayed values.");
                size.value = new Vector2(1.2f, 3);
                require(Vector2.Distance(type.size, new Vector2(.6f, 3)) < .0001f && size.value == type.size, "Locked height edits scale width without feedback callbacks.");
                size.value = new Vector2(0, 3);
                require(Vector2.Distance(type.size, new Vector2(.01f, .05f)) < .0001f && size.value == type.size, "Minimum-size clamping preserves tall plant proportions and the displayed values.");
                size.value = new Vector2(.01f, 0);
                require(Vector2.Distance(type.size, new Vector2(.01f, .05f)) < .0001f, "The smaller dimension prevents shrinking below the minimum from either axis.");
                size.value = new Vector2(float.NaN, 1);
                require(size.value == type.size, "Invalid numeric input is rejected without corrupting the size.");
                size.value = new Vector2(float.MaxValue, type.size.y);
                require(size.value == type.size && !float.IsInfinity(type.size.y), "Proportional scaling rejects overflow instead of storing infinite dimensions.");
                sizeLock.value = false;
                size.value = new Vector2(.01f, 2);
                require(type.size == new Vector2(.01f, 2), "Unlocking restores independent height edits.");
                sizeLock.value = true;
                root.Clear();
                type = new TerrainPlantType { size = new Vector2(4, 2) };
                window.AddPlantSizeControls(root, type, Edit);
                size = root.Q<UnityEngine.UIElements.Vector2Field>("plant-size");
                require(root.Q<Toggle>("plant-size-lock").value, "Rebuilding the controls for another plant retains the lock.");
                size.value = new Vector2(4, .5f);
                require(type.size == new Vector2(1, .5f), "A different plant uses its own wide proportions, not the preceding plant's ratio.");
            }
            finally { Object.DestroyImmediate(window); }
        }
        static void CheckMixedMaterials(MeshTerrain terrain, Action<bool, string> require)
        {
            var chunk = terrain.Find(Vector2Int.zero);
            var originalMode = terrain.blendMode;
            float originalNoise = terrain.blendNoiseStrength;
            int[] samples = { 0, 1, terrain.samplesX, terrain.samplesX + 1 };
            byte[] original = samples.Select(i => chunk.ground[i]).ToArray();
            Vector2[] corners = { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
            int[] cornerIds = { 0, 1, 3, 2 };
            try
            {
                terrain.blendNoiseStrength = 0;
                // All mixed solid/void arrangements, including majority and equal-count ties.
                for (int mask = 1; mask < 15; mask++)
                {
                    for (int i = 0; i < 4; i++) chunk.ground[samples[i]] = (byte)((mask & (1 << i)) != 0 ? 15 : 0);
                    int voidCount = samples.Count(i => chunk.ground[i] == 15);
                    bool majorityVoid = voidCount > 2 || (voidCount == 2 && chunk.ground[0] == 15);
                    foreach (TerrainBlend mode in Enum.GetValues(typeof(TerrainBlend)))
                    {
                        terrain.blendMode = mode;
                        var surface = new TerrainPlantSurface(terrain);
                        for (int triangle = 0; triangle < 4; triangle++)
                        {
                            int next = (triangle + 1) % 4;
                            // Deliberately favor the second vertex, exposing interpolated-vs-flat selection.
                            var position = corners[triangle] * .1f + corners[next] * .8f + Vector2.one * .05f;
                            bool firstVoid = chunk.ground[samples[cornerIds[triangle]]] == 15;
                            bool nextVoid = chunk.ground[samples[cornerIds[next]]] == 15;
                            float voidWeight = (firstVoid ? .1f : 0) + (nextVoid ? .8f : 0) + voidCount * .025f;
                            bool expectedVoid = mode == TerrainBlend.HardSquares ? majorityVoid :
                                mode == TerrainBlend.HardTriangles ? firstVoid :
                                mode == TerrainBlend.CrispPatches ? nextVoid : voidWeight > .5f;
                            require(surface.TryProject(position, out _, out _) != expectedVoid,
                                $"{mode} plant eligibility matches rendered solid/void selection (corners {mask}, triangle {triangle}).");
                        }
                    }
                }
            }
            finally
            {
                for (int i = 0; i < 4; i++) chunk.ground[samples[i]] = original[i];
                terrain.blendMode = originalMode; terrain.blendNoiseStrength = originalNoise;
            }
        }
        static Matrix4x4[][] PlantMatrices(TerrainPlants plants, TerrainPlantChunk chunk)
        {
            var rendered = (System.Collections.IDictionary)typeof(TerrainPlants).GetField("rendered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(plants);
            var entry = rendered[chunk];
            var batches = (System.Collections.IEnumerable)entry.GetType().GetField("batches").GetValue(entry);
            return batches.Cast<object>().Select(b => (Matrix4x4[])b.GetType().GetField("matrices").GetValue(b)).ToArray();
        }
        static void CheckBatchInvalidation(Scene scene, TerrainPalette palette, Texture2D texture, Action<bool, string> require)
        {
            var go = new GameObject("Plant batch invalidation checks"); go.SetActive(false); SceneManager.MoveGameObjectToScene(go, scene);
            try
            {
                var terrain = go.AddComponent<MeshTerrain>(); terrain.samplesX = terrain.samplesZ = 9; terrain.cellSize = Vector2.one;
                terrain.palette = palette; terrain.collision = false; terrain.grassEnabled = false; terrain.storage = TerrainStorage.RegenerateOnLoad;
                var plants = go.AddComponent<TerrainPlants>();
                var type = new TerrainPlantType { name = "Batch fixture", texture = texture }; plants.types.Add(type);
                for (int x = 0; x < 3; x++)
                {
                    terrain.AddChunk(new Vector2Int(x, 0));
                    var chunk = new TerrainPlantChunk { coordinate = new Vector2Int(x, 0) };
                    chunk.placements.Add(new TerrainPlantPlacement { typeId = type.id, position = new Vector2(x * 8 + 2.25f, 2.25f), scale = 1 });
                    plants.chunks.Add(chunk);
                }
                terrain.RebuildAll(); plants.PrepareRendering();
                require(plants.InstanceCount == 3 && plants.BatchCount == 3, "Cache fixture prepares one plant batch per terrain chunk.");
                var source = terrain.Find(Vector2Int.zero);
                var edited = plants.chunks[0]; var untouched = plants.chunks[1];
                var editedMatrices = PlantMatrices(plants, edited); var untouchedMatrices = PlantMatrices(plants, untouched);
                var untouchedRoot = untouchedMatrices[0][0].GetColumn(3);
                void Change(Action action, int expectedBuilds, string message)
                {
                    int before = plants.BatchRebuildCount; action(); plants.PrepareRendering();
                    require(plants.BatchRebuildCount == before + expectedBuilds, message);
                }
                Change(() => { terrain.SetSample(2, 2, height: .2f); terrain.RebuildChunk(source); }, 1,
                    "A local height edit rebuilds only its supported plant chunk.");
                require(PlantMatrices(plants, untouched).SequenceEqual(untouchedMatrices) && untouchedMatrices[0][0].GetColumn(3) == untouchedRoot,
                    "An unaffected chunk retains its exact matrix arrays and projected roots.");
                require(PlantMatrices(plants, edited).SequenceEqual(editedMatrices) && editedMatrices[0][0].m13 > .01f,
                    "A necessary rebuild reuses batch arrays and updates the actual projected root.");
                string oldSourceHash = terrain.Cache.chunks.Find(c => c.coordinate == source.coordinate).sourceHash;
                Change(() => { terrain.SetSample(2, 2, grass: GrassRule.Forced); terrain.RebuildChunk(source); }, 0,
                    "A grass mask edit rebuilds no plant chunks, even after terrain mesh regeneration.");
                require(oldSourceHash != terrain.Cache.chunks.Find(c => c.coordinate == source.coordinate).sourceHash &&
                    PlantMatrices(plants, edited).SequenceEqual(editedMatrices), "Grass changes the terrain source hash while preserving plant arrays.");
                Change(() => terrain.SetSample(2, 2, grass: GrassRule.Disabled), 0, "Grass-only source revisions before mesh regeneration retain all plant batches.");
                Change(() => { terrain.grassEnabled = true; terrain.grassSubdivisions = 1; terrain.NotifyChanged(); terrain.RebuildAll(); }, 0,
                    "Global grass settings and regenerated grass leave plant batches intact.");
                Change(() => { terrain.SetSample(2, 2, wall: 7); terrain.RebuildChunk(source); }, 0, "Wall texture painting does not reproject floor plants.");
                Change(() => { source.heights[2 * terrain.samplesX + 2] = .4f; terrain.RebuildChunk(source); }, 1,
                    "A changed mesh source hash detects direct height edits without a global revision.");
                Change(() => { Array.Fill(source.ground, (byte)15); terrain.RebuildChunk(source); }, 1, "Ground material changes invalidate only the affected plant chunk.");
                require(plants.InstanceCount == 2, "Painting void removes the affected rendered plant.");
                Change(() => { Array.Fill(source.ground, (byte)0); terrain.RebuildChunk(source); }, 1, "Restoring solid ground restores its plant chunk.");
                require(plants.InstanceCount == 3, "Solid ground restores the plant without changing authored placements.");
                Change(() => { source.shape = TerrainShape.Cubic; terrain.RebuildChunk(source); }, 1, "Shape changes invalidate only their own supported plant chunk.");
                Change(() => terrain.wallThreshold = 1.1f, 3, "The global floor visibility threshold invalidates every plant chunk.");
                require(plants.InstanceCount == 0, "Updated visibility settings remove ineligible plants from the rendered batches.");
                Change(() => terrain.wallThreshold = 0, 3, "Restoring floor visibility restores all plant chunks.");
                Change(() => terrain.blendMode = TerrainBlend.CrispPatches, 3, "Blend mode changes invalidate projection without requiring a source revision.");
                Change(() => terrain.blendNoiseStrength = .8f, 3, "Blend noise strength participates in the global projection signature.");
                Change(() => terrain.blendNoiseScale = 3, 3, "Blend noise scale participates in the global projection signature.");
                Change(() => terrain.cellSize = Vector2.one * .5f, 3, "Changing cell dimensions re-evaluates plant positions and their source dependencies.");
                require(plants.InstanceCount == 2, "Plants outside resized terrain stop rendering.");
                var movedMatrices = PlantMatrices(plants, untouched); float movedHeight = movedMatrices[0][0].m13;
                Change(() => { terrain.SetSample(20, 4, height: .1f); terrain.RebuildChunk(terrain.Find(new Vector2Int(2, 0))); }, 1,
                    "After resizing, an edit rebuilds only plants supported by the new source chunk.");
                require(PlantMatrices(plants, untouched).SequenceEqual(movedMatrices) && movedMatrices[0][0].m13 > movedHeight + .01f,
                    "Remapped dependencies update the plant root while retaining its batch arrays.");
                Change(() => terrain.cellSize = Vector2.one, 3, "Restoring cell dimensions reprojects all plant chunks.");
                var beforeMove = PlantMatrices(plants, untouched)[0][0].GetColumn(3);
                Change(() => go.transform.position = new Vector3(3, 4, 5), 3, "Terrain transform changes refresh world-space plant batches.");
                require(PlantMatrices(plants, untouched)[0][0].GetColumn(3) == beforeMove + new Vector4(3, 4, 5, 0), "World-space roots follow the terrain transform.");
                Change(() => { }, 0, "Repeated preparation reuses all updated batches.");
            }
            finally { Object.DestroyImmediate(go); }
        }
        static void CheckSaveReload(GameObject source, int count, Action<bool, string> require)
        {
            string prefix = "Assets/PlantValidation_" + Guid.NewGuid().ToString("N");
            string prefabPath = prefix + ".prefab", scenePath = prefix + ".unity";
            Scene savedScene = default; var active = SceneManager.GetActiveScene();
            try
            {
                var prefab = PrefabUtility.SaveAsPrefabAsset(source, prefabPath);
                require(prefab && prefab.GetComponent<TerrainPlants>().PlacementCount == count, "Prefab save retains plant definitions, textures and placements.");
                savedScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, savedScene);
                require(instance.GetComponent<TerrainPlants>().PlacementCount == count, "Prefab instantiation restores plants.");
                require(EditorSceneManager.SaveScene(savedScene, scenePath), "Plant scene saves successfully.");
                EditorSceneManager.CloseScene(savedScene, true); savedScene = default;
                savedScene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                require(savedScene.GetRootGameObjects().Single().GetComponent<TerrainPlants>().PlacementCount == count, "Scene reload restores painted plants.");
            }
            finally
            {
                if (savedScene.IsValid() && savedScene.isLoaded) EditorSceneManager.CloseScene(savedScene, true);
                if (active.IsValid() && active.isLoaded) SceneManager.SetActiveScene(active);
                AssetDatabase.DeleteAsset(scenePath); AssetDatabase.DeleteAsset(prefabPath);
            }
        }
    }
}
