using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TerrainAuthoring.Editor
{
    public static class TerrainPickingChecks
    {
        [MenuItem("Tools/Terrain Authoring/Run Picking Cache Checks")]
        public static void Run()
        {
            TerrainValidation.Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Stop Play Mode before picking checks.");
            var original = SceneManager.GetActiveScene(); Scene scene = default;
            long resident = TerrainPerformance.NativeResidentBytes;
            try
            {
                scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive); SceneManager.SetActiveScene(scene);
                var t = new GameObject("Picking oracle").AddComponent<MeshTerrain>(); t.samplesX = t.samplesZ = 17; t.cellSize = new Vector2(.75f, 1.5f); t.collision = false; t.grassEnabled = false;
                t.transform.SetPositionAndRotation(new Vector3(3, 7, -8), Quaternion.Euler(12, 40, -5)); t.transform.localScale = Vector3.one * 2;
                var source = t.AddChunk(new Vector2Int(-1, 0)); t.AddChunk(Vector2Int.zero);
                try
                {
                    var random = new System.Random(672);
                    foreach (var chunk in t.chunks) for (int i = 0; i < chunk.heights.Length; i++) chunk.heights[i] = (float)random.NextDouble() * 4 - 2;
                    foreach (TerrainShape shape in Enum.GetValues(typeof(TerrainShape)))
                    {
                        foreach (var chunk in t.chunks) chunk.shape = shape; TerrainPersistence.Reconcile(t);
                        for (int i = 0; i < 200; i++)
                        {
                            var origin = new Vector3((float)random.NextDouble() * 28 - 14, i % 3 == 0 ? -10 : 15, (float)random.NextDouble() * 30 - 3);
                            var direction = i % 3 == 0 ? Vector3.up : i % 3 == 1 ? Vector3.down : new Vector3(.15f, -1, -.2f).normalized;
                            Compare(t, new Ray(t.transform.TransformPoint(origin), t.transform.TransformDirection(direction)));
                        }
                        Compare(t, WorldRay(t, new Vector3(0, 20, 0))); Compare(t, WorldRay(t, new Vector3(0, 20, 24)));
                    }
                    int builds = TerrainPickingCache.BuildCount;
                    for (int i = 0; i < 100; i++) TerrainSurfacePicker.Raycast(t, WorldRay(t, new Vector3(-6, 20, 6)), out _);
                    TerrainValidation.Require(TerrainPickingCache.BuildCount == builds, "Unchanged cursor queries rebuilt picking data.");
                    var cached = t.Cache.chunks.Find(c => c.coordinate == source.coordinate);
                    source.heights[8 * 17 + 8] += 3; TerrainMesher.Build(t, source, cached.mesh);
                    Compare(t, WorldRay(t, new Vector3(-6, 20, 12)));
                    TerrainValidation.Require(TerrainPickingCache.BuildCount == builds + 1, "In-place mesh generation failed to invalidate picking data.");
                    var old = cached.mesh; cached.mesh = UnityEngine.Object.Instantiate(old); UnityEngine.Object.DestroyImmediate(old);
                    Compare(t, WorldRay(t, new Vector3(-6, 20, 12)));
                    TerrainValidation.Require(TerrainPickingCache.BuildCount == builds + 2, "Replacing a mesh failed to invalidate picking data.");
                    t.Cache.Release(); t.Cache = null;
                    TerrainValidation.Require(TerrainPerformance.NativeResidentBytes == resident, "Released cache retained native picking buffers.");
                    TerrainPersistence.Reconcile(t); Compare(t, WorldRay(t, new Vector3(-6, 20, 12)));
                    TerrainValidation.Require(t.GetComponentsInChildren<MeshCollider>().Length == 0, "Picking requires a gameplay collider.");
                }
                finally { UnityEngine.Object.DestroyImmediate(t.gameObject); }
                TerrainValidation.Require(TerrainPerformance.NativeResidentBytes == resident, "Destroyed terrain leaked native picking buffers.");
                File.WriteAllText("Temp/TerrainPickingChecks.txt", "PASS " + DateTime.UtcNow.ToString("O") + "; 1000+ independent transformed/cliff/seam/backface rays; unchanged reuse, in-place/replacement invalidation, cache recovery and disposal; Play Mode stopped: " + !EditorApplication.isPlaying);
            }
            catch (Exception error) { File.WriteAllText("Temp/TerrainPickingChecks.txt", "FAIL " + error); throw; }
            finally { if (scene.IsValid()) EditorSceneManager.CloseScene(scene, true); if (original.IsValid()) SceneManager.SetActiveScene(original); }
        }
        static Ray WorldRay(MeshTerrain terrain, Vector3 local) => new Ray(terrain.transform.TransformPoint(local), -terrain.transform.up);
        static void Compare(MeshTerrain terrain, Ray ray)
        {
            bool expected = TerrainReferencePicker.RaycastSurface(terrain, ray, out var a), actual = TerrainSurfacePicker.RaycastSurface(terrain, ray, out var b);
            TerrainValidation.Require(expected == actual && (!actual || (a.chunk == b.chunk && Vector3.Distance(a.point, b.point) < .0001f && Vector3.Distance(a.normal, b.normal) < .0001f)), "Cached picker differs from the independent triangle oracle.");
        }
    }
}
