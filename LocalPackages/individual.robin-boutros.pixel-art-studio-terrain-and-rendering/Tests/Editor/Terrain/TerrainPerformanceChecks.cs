using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;

namespace TerrainAuthoring.Editor
{
    public static class TerrainPerformanceChecks
    {
        [MenuItem("Tools/Terrain Authoring/Run Editing Performance Checks")]
        public static void Run() => RunTo("Temp/TerrainPerformance.txt", false);

        public static void RunModes()
        {
            var previous=TerrainGeneration.ExecutionMode;
            try
            {
                foreach(var mode in new[]{TerrainExecutionMode.Managed,TerrainExecutionMode.Burst,TerrainExecutionMode.Parallel,TerrainExecutionMode.Automatic})
                {TerrainGeneration.ExecutionMode=mode;RunTo("Temp/TerrainPerformance-"+mode+".txt",false);}
            }
            finally{TerrainGeneration.ExecutionMode=previous;}
        }

        // Capacity cases run one chunk at a time. Never allocate a 4x4 maximum-density fixture.
        public static void RunMatrix() => RunTo("Temp/TerrainPerformanceMatrix.txt", true);

        public static void RunTo(string path, bool matrix)
        {
            TerrainValidation.Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Stop Play Mode before performance checks.");
            var original = SceneManager.GetActiveScene(); Scene fixture = default;
            var report = new StringBuilder("Terrain editing measurements ").Append(DateTime.UtcNow.ToString("O"))
                .AppendLine("\nInclusive CPU timings; camera.Render includes CPU draw submission, not GPU completion. Managed allocation counter may be unavailable. Memory snapshots are not whole-process peaks.");
            try
            {
                fixture = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                SceneManager.SetActiveScene(fixture);
                MeasureFixture(report, 33, 3, 4, true);
                if (matrix)
                    foreach (int samples in new[] { 33, 129 }) foreach (int sub in new[] { 1, 3, 8 }) foreach (bool collision in new[] { false, true })
                        MeasureFixture(report, samples, sub, 1, collision);
                report.AppendLine("PASS; Play Mode stopped: " + !EditorApplication.isPlaying);
            }
            catch (Exception error) { report.AppendLine("FAIL " + error); throw; }
            finally
            {
                TerrainPerformance.EndCapture();
                if (fixture.IsValid()) EditorSceneManager.CloseScene(fixture, true);
                if (original.IsValid()) SceneManager.SetActiveScene(original);
                File.WriteAllText(path, report.ToString());
            }
        }

        static void MeasureFixture(StringBuilder report, int samples, int sub, int side, bool collision)
        {
            var root = new GameObject("Performance fixture"); root.transform.position = Vector3.one * 100000;
            var t = root.AddComponent<MeshTerrain>(); t.samplesX = t.samplesZ = samples; t.grassSubdivisions = sub; t.collision = collision;
            var palette = ScriptableObject.CreateInstance<TerrainPalette>();
            var material = new Material(Shader.Find("Terrain Authoring/Grass")) { enableInstancing = true };
            palette.grassMaterial = material; t.palette = palette;
            var cameraObject = new GameObject("Performance camera"); var camera = cameraObject.AddComponent<Camera>(); camera.enabled = false;
            var target = new RenderTexture(64, 64, 24); camera.targetTexture = target;
            camera.transform.position = root.transform.position + new Vector3(samples, samples * 2, -samples);
            camera.transform.LookAt(root.transform.position + new Vector3(samples, 0, samples));
            report.AppendLine($"\n{side}x{side} chunks; {samples}x{samples} samples; subdivision {sub}; collision {collision}");
            try
            {
                Measure(report, "cold create + rebuild + draw", () =>
                {
                    for (int z = 0; z < side; z++) for (int x = 0; x < side; x++) t.AddChunk(new Vector2Int(x, z));
                    TerrainPersistence.Reconcile(t); camera.Render();
                });
                for (int pass = 0; pass < 3; pass++)
                {
                    Measure(report, "no-op + draw " + pass, () => { TerrainPersistence.Reconcile(t); camera.Render(); });
                    Measure(report, "local stroke + draw " + pass, () =>
                    {
                        using (var stroke = new TerrainStroke(t))
                        {
                            var settings = new TerrainBrushSettings { radius = 4, amount = .1f };
                            TerrainBrush.Apply(t, TerrainBrush.Selection(t, new Vector3(8, 0, 8), settings), settings); stroke.Finish();
                        }
                        camera.Render();
                    });
                    if (side > 1) Measure(report, "seam stroke + draw " + pass, () =>
                    {
                        using (var stroke = new TerrainStroke(t))
                        {
                            var settings = new TerrainBrushSettings { radius = 4, amount = .1f };
                            TerrainBrush.Apply(t, TerrainBrush.Selection(t, new Vector3((samples - 1) * t.cellSize.x, 0, 8), settings), settings); stroke.Finish();
                        }
                        camera.Render();
                    });
                    Measure(report, "100 surface picks " + pass, () =>
                    {
                        for (int i = 0; i < 100; i++) TerrainSurfacePicker.Raycast(t, new Ray(root.transform.position + new Vector3(8 + i * .01f, 100, 8), Vector3.down), out _);
                    });
                }
                int grass = 0; foreach (var chunk in t.Cache.chunks) grass += chunk.grass.Count;
                var renderer = t.GetComponent<TerrainGrassRenderer>();
                report.AppendLine($"grass={grass}; batches={renderer.BatchCount}; terrain native workspace remaining={TerrainPerformance.NativeBytes}");
                TerrainValidation.Require(TerrainPerformance.NativeBytes == 0, "Transient native buffers leaked after synchronous work.");
            }
            finally
            {
                camera.targetTexture = null; UnityEngine.Object.DestroyImmediate(cameraObject); target.Release(); UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(root); UnityEngine.Object.DestroyImmediate(material); UnityEngine.Object.DestroyImmediate(palette);
            }
        }

        static void Measure(StringBuilder report, string label, Action work)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread(), memory = Profiler.GetTotalAllocatedMemoryLong();
            int collections = GC.CollectionCount(0); TerrainPerformance.BeginCapture(); var clock = Stopwatch.StartNew();
            try { work(); }
            finally
            {
                clock.Stop(); string phases = TerrainPerformance.EndCapture();
                long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
                report.Append(label).Append(": ").Append(clock.Elapsed.TotalMilliseconds.ToString("F2", CultureInfo.InvariantCulture)).Append("ms; managed=")
                    .Append(bytes > 0 ? bytes.ToString() : "unavailable/zero").Append("; GC0=").Append(GC.CollectionCount(0) - collections)
                    .Append("; Unity allocated delta=").Append(Profiler.GetTotalAllocatedMemoryLong() - memory).Append("; ").AppendLine(phases);
            }
        }
    }
}
