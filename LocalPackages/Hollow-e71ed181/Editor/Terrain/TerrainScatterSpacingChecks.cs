using System;
using System.Collections.Generic;
using System.Diagnostics;
using Unity.Burst;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TerrainAuthoring.Editor
{
    /// <summary>Scene-free parity and end-to-end spacing measurements, including native setup/disposal.</summary>
    public static class TerrainScatterSpacingChecks
    {
        [Serializable] public sealed class Measurement
        {
            public int candidates;
            public long comparisons;
            public double managedMs, burstMs;
            public long managedAllocatedBytes, burstAllocatedBytes;
        }
        [Serializable] public sealed class Report
        {
            public bool passed, burstEnabled;
            public int assertions, autoBurstThreshold;
            public double burstFirstCallMs;
            public string details;
            public List<Measurement> measurements = new List<Measurement>();
        }
        [Serializable] public sealed class IntegratedReport
        {
            public bool passed, autoUsedBurst;
            public int assertions, candidates, eligible, placements, spacingRejected;
            public double managedMs, burstMs;
            public string details;
        }

        public static IntegratedReport RunIntegrated()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Stop Play Mode before scatter checks.");
            for(int i = 0; i < SceneManager.sceneCount; i++)if(SceneManager.GetSceneAt(i).isDirty)throw new InvalidOperationException("Save modified scenes before scatter checks.");
            var report = new IntegratedReport();
            void Require(bool condition, string message){report.assertions++;if(!condition)throw new InvalidOperationException(message);}
            var execution = TerrainScatterSolver.SpacingExecution;
            var original = SceneManager.GetActiveScene();var selection = Selection.objects;
            var scene = EditorSceneManager.NewPreviewScene();TerrainScatterProfile profile = null;
            string folder = "Assets/__ScatterSpacing_" + Guid.NewGuid().ToString("N");AssetDatabase.CreateFolder("Assets", folder.Substring(7));
            Undo.IncrementCurrentGroup();int undo = Undo.GetCurrentGroup();
            try
            {
                var source = GameObject.CreatePrimitive(PrimitiveType.Cube);SceneManager.MoveGameObjectToScene(source, scene);
                source.transform.localRotation = Quaternion.Euler(4, 11, -3);source.transform.localScale = new Vector3(1, .7f, 1.3f);
                var prefab = PrefabUtility.SaveAsPrefabAsset(source, folder + "/Prop.prefab");UnityEngine.Object.DestroyImmediate(source);
                var go = new GameObject("Integrated spacing terrain");SceneManager.MoveGameObjectToScene(go, scene);
                var terrain = go.AddComponent<MeshTerrain>();terrain.samplesX = terrain.samplesZ = 33;terrain.cellSize = Vector2.one;
                terrain.collision = false;terrain.grassEnabled = false;terrain.runtimeAtlasEnabled = false;terrain.AddChunk(Vector2Int.zero);
                for(int z = 0; z < 33; z++)for(int x = 0; x < 33; x++)terrain.SetSample(x, z, (x + z) * .015f, ground: 0, grass: GrassRule.Disabled);
                TerrainPersistence.Reconcile(terrain);
                profile = ScriptableObject.CreateInstance<TerrainScatterProfile>();profile.Density = 3;
                profile.Entries.Add(new TerrainScatterEntry { Id = "a", Prefab = prefab, Radius = .12f, Weight = 2, Scale = new Vector2(.65f, 1.4f),
                    Yaw = new Vector2(-140, 170), Tilt = new Vector2(-8, 11), Alignment = .7f, GroundOffset = .08f, Slope = new Vector2(0, 90) });
                profile.Entries.Add(new TerrainScatterEntry { Id = "b", Prefab = prefab, Radius = .35f, Weight = 1, Scale = new Vector2(.8f, 1.5f),
                    Yaw = new Vector2(15, 310), Tilt = new Vector2(-5, 7), Alignment = .3f, GroundOffset = .12f, Slope = new Vector2(0, 90) });
                var owner = TerrainScatterAuthoring.GetOrCreateOwner(terrain);owner.ObstacleLayers = 0;
                var region = TerrainScatterAuthoring.CreateRegion(owner, TerrainScatterMode.Brush, profile);region.LayoutId = "integrated-spacing";region.Seed = 729;
                region.Mask.Paint(new Vector2(16, 16), 30, 1, 0, false);
                TerrainScatterSolver.Result Solve(TerrainScatterSpacing.Execution mode)
                {TerrainScatterSolver.SpacingExecution = mode;return TerrainScatterSolver.Prepare(owner);}
                var timer = Stopwatch.StartNew();var managed = Solve(TerrainScatterSpacing.Execution.Managed);report.managedMs = timer.Elapsed.TotalMilliseconds;
                timer.Restart();var burst = Solve(TerrainScatterSpacing.Execution.Burst);report.burstMs = timer.Elapsed.TotalMilliseconds;
                report.candidates = managed.Candidates;report.eligible = managed.Placements.Count + managed.SpacingRejected;
                report.placements = managed.Placements.Count;report.spacingRejected = managed.SpacingRejected;
                Require(report.eligible > TerrainScatterSpacing.BurstThreshold && report.placements > 0 && report.spacingRejected > 0,
                    "Actual source must exercise more than the Auto threshold with both accepted and spacing-rejected candidates.");
                Require(managed.Placements.Exists(p => p.Position.y > .15f && p.Radius > 0 && !p.Rotation.Equals(Quaternion.identity)),
                    "Fixture must ground and transform positive-radius prefab candidates on the actual nonzero surface.");
                Require(SamePrepared(managed, burst), "Managed and Burst complete desired placements, rejections, or signatures differ.");
                using(var operation = TerrainScatterPerformance.Begin())
                {
                    var automatic = Solve(TerrainScatterSpacing.Execution.Auto);
                    report.autoUsedBurst = operation.Metrics.UsedBurstSpacing;operation.Complete(true);
                    Require(SamePrepared(managed, automatic), "Auto complete desired output differs from the managed reference.");
                    Require(report.autoUsedBurst == BurstCompiler.IsEnabled, "Auto must use Burst for this large eligible snapshot when Burst is enabled.");
                }
                int previousChildren = owner.PropsRoot.childCount;string previousSignature = owner.CompletedSignature;
                owner.ComparisonBudget = 1;
                foreach(var mode in new[] { TerrainScatterSpacing.Execution.Managed, TerrainScatterSpacing.Execution.Burst, TerrainScatterSpacing.Execution.Auto })
                {
                    bool failed = false;
                    try { Solve(mode); }
                    catch(InvalidOperationException ex) { failed = ex.Message == TerrainScatterSpacing.BudgetError; }
                    Require(failed, "Integrated spacing must report the same actionable global comparison-budget failure in every execution mode.");
                    Require(owner.PropsRoot.childCount == previousChildren && owner.CompletedSignature == previousSignature,
                        "A failed preparation must not publish prefab output or a completion signature.");
                }
                owner.ComparisonBudget = 5000000;
                Require(SamePrepared(managed, Solve(TerrainScatterSpacing.Execution.Burst)), "Correcting the budget must reproduce the complete desired result.");
                Require(owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>(true).Length == 0, "Prepare-only parity checks must not instantiate scene props.");
                report.passed = true;
                report.details = "Actual reconstructed sloped terrain, authored mask, weighted prefab choices and varied scale/yaw/tilt/alignment produce identical candidate keys, local TRS, radii, bounds, priorities, rejection totals and signatures across managed, Burst and Auto preparation. All paths fail identically with an exhausted global budget, retain unpublished scene output, and recover after budget correction.";
            }
            finally
            {
                TerrainScatterSolver.SpacingExecution = execution;Undo.RevertAllDownToGroup(undo);Selection.objects = selection;
                EditorSceneManager.ClosePreviewScene(scene);if(profile)UnityEngine.Object.DestroyImmediate(profile);AssetDatabase.DeleteAsset(folder);
                if(original.IsValid() && original.isLoaded)SceneManager.SetActiveScene(original);
            }
            return report;
        }

        static bool SamePrepared(TerrainScatterSolver.Result a, TerrainScatterSolver.Result b)
        {
            if(a.Candidates != b.Candidates || a.SurfaceRejected != b.SurfaceRejected || a.FilterRejected != b.FilterRejected ||
                a.ObstacleRejected != b.ObstacleRejected || a.SpacingRejected != b.SpacingRejected || a.Signature != b.Signature || a.Placements.Count != b.Placements.Count)return false;
            for(int i = 0; i < a.Placements.Count; i++)
            {
                var p = a.Placements[i];var q = b.Placements[i];
                if(p.Key != q.Key || p.Region != q.Region || p.Entry != q.Entry || !p.Position.Equals(q.Position) || !p.Rotation.Equals(q.Rotation) ||
                    !p.Scale.Equals(q.Scale) || p.Radius != q.Radius || !p.Bounds.Equals(q.Bounds) || p.Priority != q.Priority)return false;
            }
            return true;
        }

        public static Report Run()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Stop Play Mode before scatter checks.");
            var report = new Report { burstEnabled = BurstCompiler.IsEnabled, autoBurstThreshold = TerrainScatterSpacing.BurstThreshold };
            void Require(bool condition, string message){report.assertions++;if(!condition)throw new InvalidOperationException(message);}
            var timer = Stopwatch.StartNew();
            TerrainScatterSpacing.Solve(new TerrainScatterSpacing.Candidate[0], long.MaxValue, execution: TerrainScatterSpacing.Execution.Burst);
            report.burstFirstCallMs = timer.Elapsed.TotalMilliseconds;

            Check(new TerrainScatterSpacing.Candidate[0], Require);
            var chain = new[] { Candidate(0, 0, 1, 1, 2), Candidate(1.5f, 0, 1, 2, 1), Candidate(3, 0, 1, 3, 0) };
            Check(chain, Require);
            var chainResult = TerrainScatterSpacing.Solve(chain, long.MaxValue);
            Require(chainResult.Accepted[0] && !chainResult.Accepted[1] && !chainResult.Accepted[2], "An independently eligible suppressed candidate must still suppress its neighbor.");
            Check(new[] { Candidate(0, 0, 1, 7, 1), Candidate(0, 0, 1, 7, 0), Candidate(2, 0, 1, 8, 2), Candidate(-2, 0, 1, 9, 3) }, Require);
            Check(new[] { Candidate(-.01f, -.01f, 0, 4, 0), Candidate(-.01f, -.01f, 0, 3, 1), Candidate(0, 0, 0, 2, 2), Candidate(8000000, -8000000, 0, 1, 3) }, Require);
            var disparate = RandomCandidates(240, 19, .001f);
            disparate[0] = Candidate(0, 0, 10000, 100, 0);
            Check(disparate, Require);
            for(int seed = 0; seed < 12; seed++)Check(RandomCandidates(180 + seed * 7, seed, 1.4f), Require);

            foreach(int count in new[] { 64, 256, 1024, 2048, 8192, 32768 })
            {
                var input = RandomCandidates(count, 413, .7f);
                var managed = TerrainScatterSpacing.Solve(input, long.MaxValue, execution: TerrainScatterSpacing.Execution.Managed);
                var burst = TerrainScatterSpacing.Solve(input, long.MaxValue, execution: TerrainScatterSpacing.Execution.Burst);
                Require(Equal(managed.Accepted, burst.Accepted) && managed.Comparisons == burst.Comparisons, "Measured managed/Burst layouts or comparison counts differ.");
                var measurement = new Measurement { candidates = count, comparisons = managed.Comparisons };
                Measure(input, TerrainScatterSpacing.Execution.Managed, out measurement.managedMs, out measurement.managedAllocatedBytes);
                Measure(input, TerrainScatterSpacing.Execution.Burst, out measurement.burstMs, out measurement.burstAllocatedBytes);
                report.measurements.Add(measurement);
            }
            report.passed = true;
            report.details = "Managed and serial Burst match an independent all-pairs Matérn-II oracle, each other, and exact global comparison-budget boundaries; covers negative/edge coordinates, zero and disparate radii, ties, tangent contacts and suppressed suppressors. Measurements are median of five complete solves after warmup and include grid/native allocation, snapshot copy, output copy and disposal; allocation fields count managed heap bytes only (-1 means the platform counter is unavailable), and first-call compilation is reported separately. Serial execution preserves deterministic global budget early-outs without parallel atomics or wasted batches.";
            return report;
        }

        static TerrainScatterSpacing.Candidate Candidate(float x, float z, float radius, ulong priority, int rank)
            => new TerrainScatterSpacing.Candidate { X = x, Z = z, Radius = radius, Priority = priority, KeyRank = rank };

        static TerrainScatterSpacing.Candidate[] RandomCandidates(int count, int seed, float radius)
        {
            var random = new System.Random(seed);var result = new TerrainScatterSpacing.Candidate[count];float side = Mathf.Sqrt(count) * 2;
            for(int i = 0; i < count; i++)result[i] = Candidate(((float)random.NextDouble() - .5f) * side, ((float)random.NextDouble() - .5f) * side,
                i % 9 == 0 ? 0 : radius * (float)random.NextDouble(), (ulong)random.Next(0, Math.Max(2, count / 4)), count - i);
            return result;
        }

        static void Check(TerrainScatterSpacing.Candidate[] input, Action<bool, string> require)
        {
            var expected = Oracle(input);
            var managed = TerrainScatterSpacing.Solve(input, long.MaxValue, 37, TerrainScatterSpacing.Execution.Managed);
            var burst = TerrainScatterSpacing.Solve(input, long.MaxValue, 37, TerrainScatterSpacing.Execution.Burst);
            require(Equal(expected, managed.Accepted), "Spatial grid differs from the independent all-pairs spacing oracle.");
            require(Equal(managed.Accepted, burst.Accepted) && managed.Comparisons == burst.Comparisons, "Managed and Burst spacing paths differ.");
            foreach(var execution in new[] { TerrainScatterSpacing.Execution.Managed, TerrainScatterSpacing.Execution.Burst })
            {
                var exact = TerrainScatterSpacing.Solve(input, managed.Comparisons, 37, execution);
                require(Equal(exact.Accepted, expected), "Exact remaining comparison budget must succeed.");
                if(managed.Comparisons > 37)
                {
                    bool failed = false;
                    try { TerrainScatterSpacing.Solve(input, managed.Comparisons - 1, 37, execution); }
                    catch(InvalidOperationException ex) { failed = ex.Message == TerrainScatterSpacing.BudgetError; }
                    require(failed, "Exhausted global budget must fail before publishing partial output.");
                }
            }
        }

        static bool[] Oracle(TerrainScatterSpacing.Candidate[] input)
        {
            var result = new bool[input.Length];
            for(int i = 0; i < input.Length; i++)
            {
                result[i] = true;var p = input[i];
                for(int j = 0; j < input.Length; j++)
                {
                    var other = input[j];
                    if(i == j || other.Priority > p.Priority || (other.Priority == p.Priority && other.KeyRank >= p.KeyRank))continue;
                    float rx = other.X - p.X, rz = other.Z - p.Z, sum = p.Radius + other.Radius;
                    if(rx * rx + rz * rz < sum * sum){result[i] = false;break;}
                }
            }
            return result;
        }

        static bool Equal(bool[] a, bool[] b)
        {
            if(a.Length != b.Length)return false;
            for(int i = 0; i < a.Length; i++)if(a[i] != b[i])return false;
            return true;
        }

        static void Measure(TerrainScatterSpacing.Candidate[] input, TerrainScatterSpacing.Execution execution, out double ms, out long bytes)
        {
            var times = new double[5];var allocations = new long[5];var timer = new Stopwatch();
            for(int i = 0; i < times.Length; i++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();timer.Restart();
                TerrainScatterSpacing.Solve(input, long.MaxValue, execution: execution);
                timer.Stop();times[i] = timer.Elapsed.TotalMilliseconds;long after = GC.GetAllocatedBytesForCurrentThread();
                allocations[i] = before == 0 && after == 0 ? -1 : after - before;
            }
            Array.Sort(times);Array.Sort(allocations);ms = times[2];bytes = allocations[2];
        }
    }
}
