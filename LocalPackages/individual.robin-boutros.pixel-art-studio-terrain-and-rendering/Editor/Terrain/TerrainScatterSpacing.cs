using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace TerrainAuthoring.Editor
{
    /// <summary>Numeric, deterministic Matérn-II thinning. Scene eligibility is resolved before this snapshot.</summary>
    internal static class TerrainScatterSpacing
    {
        internal enum Execution { Auto, Managed, Burst }
        internal struct Candidate
        {
            internal float X, Z, Radius;
            internal ulong Priority;
            // Ordinal rank of the ORIGINAL candidate key; never a hash or priority-sort index.
            internal int KeyRank;
        }
        internal sealed class Result
        {
            internal bool[] Accepted;
            internal long Comparisons;
            internal Execution Execution;
        }

        // Includes snapshot copies, native allocations, grid construction, and synchronous completion.
        // Small solves avoid those fixed costs. Validation benchmarks report both complete paths.
        internal const int BurstThreshold = 2048;
        internal const string BudgetError = "Scatter comparison budget exceeded. Reduce density or clearance, or increase Comparison Budget.";

        internal static Result Solve(Candidate[] candidates, long comparisonBudget, long initialComparisons = 0, Execution execution = Execution.Auto)
        {
            if(candidates == null)throw new ArgumentNullException(nameof(candidates));
            if(initialComparisons < 0 || initialComparisons > comparisonBudget)throw new InvalidOperationException(BudgetError);
            float maxRadius = 0;
            foreach(var p in candidates)
            {
                if(!math.isfinite(p.X) || !math.isfinite(p.Z) || !math.isfinite(p.Radius) || p.Radius < 0 || math.abs(p.X) > 8000000 || math.abs(p.Z) > 8000000)
                    throw new InvalidOperationException("Scatter spacing snapshot contains unsupported coordinates or clearance.");
                maxRadius = math.max(maxRadius, p.Radius);
            }
            float cellSize = math.max(.01f, maxRadius * 2);
            if(execution == Execution.Auto)execution = candidates.Length >= BurstThreshold && BurstCompiler.IsEnabled ? Execution.Burst : Execution.Managed;
            return execution == Execution.Burst
                ? SolveBurst(candidates, cellSize, comparisonBudget, initialComparisons)
                : SolveManaged(candidates, cellSize, comparisonBudget, initialComparisons);
        }

        static long CellKey(int x, int z) => ((long)x << 32) | (uint)z;

        static Result SolveManaged(Candidate[] candidates, float cellSize, long budget, long comparisons)
        {
            var grid = new Dictionary<long, List<int>>();
            var accepted = new bool[candidates.Length];
            for(int i = 0; i < candidates.Length; i++)
            {
                var p = candidates[i];long key = CellKey(Mathf.FloorToInt(p.X / cellSize), Mathf.FloorToInt(p.Z / cellSize));
                if(!grid.TryGetValue(key, out var list))grid.Add(key, list = new List<int>());
                list.Add(i);
            }
            for(int i = 0; i < candidates.Length; i++)
            {
                var p = candidates[i];int cx = Mathf.FloorToInt(p.X / cellSize), cz = Mathf.FloorToInt(p.Z / cellSize);bool rejected = false;
                for(int dz = -1; dz <= 1 && !rejected; dz++)for(int dx = -1; dx <= 1 && !rejected; dx++)
                    if(grid.TryGetValue(CellKey(cx + dx, cz + dz), out var list))foreach(int j in list)
                    {
                        if(i == j)continue;
                        if(comparisons == budget)throw new InvalidOperationException(BudgetError);
                        comparisons++;
                        var other = candidates[j];
                        if(other.Priority > p.Priority || (other.Priority == p.Priority && other.KeyRank >= p.KeyRank))continue;
                        float rx = other.X - p.X, rz = other.Z - p.Z, sum = p.Radius + other.Radius;
                        if(rx * rx + rz * rz < sum * sum){rejected = true;break;}
                    }
                accepted[i] = !rejected;
            }
            return new Result { Accepted = accepted, Comparisons = comparisons, Execution = Execution.Managed };
        }

        static Result SolveBurst(Candidate[] candidates, float cellSize, long budget, long initialComparisons)
        {
            // Open addressing stores only occupied cells; ordered linked lists retain the reference
            // traversal (input order within each cell, then z/x neighbors), including budget failures.
            int capacity = 1;
            while(capacity < (long)candidates.Length * 2)
            {
                if(capacity > 1 << 28)throw new InvalidOperationException("Scatter spacing snapshot exceeds the supported capacity.");
                capacity <<= 1;
            }
            using(var input = new NativeArray<Candidate>(candidates, Allocator.TempJob))
            using(var heads = new NativeArray<int>(capacity, Allocator.TempJob, NativeArrayOptions.UninitializedMemory))
            using(var tails = new NativeArray<int>(capacity, Allocator.TempJob, NativeArrayOptions.UninitializedMemory))
            using(var keys = new NativeArray<int2>(capacity, Allocator.TempJob, NativeArrayOptions.UninitializedMemory))
            using(var next = new NativeArray<int>(candidates.Length, Allocator.TempJob, NativeArrayOptions.UninitializedMemory))
            using(var accepted = new NativeArray<byte>(candidates.Length, Allocator.TempJob))
            using(var state = new NativeArray<long>(2, Allocator.TempJob))
            {
                new SpacingJob { Input = input, Heads = heads, Tails = tails, Keys = keys, Next = next, Accepted = accepted, State = state,
                    CellSize = cellSize, Budget = budget, InitialComparisons = initialComparisons }.Run();
                if(state[1] != 0)throw new InvalidOperationException(BudgetError);
                var output = new bool[candidates.Length];
                for(int i = 0; i < output.Length; i++)output[i] = accepted[i] != 0;
                return new Result { Accepted = output, Comparisons = state[0], Execution = Execution.Burst };
            }
        }

        // FloatMode.Strict deliberately prevents reassociation/FMA from changing near-tangent decisions.
        // A serial job also retains the global comparison budget and early-out order without atomics.
        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard)]
        struct SpacingJob : IJob
        {
            [ReadOnly] public NativeArray<Candidate> Input;
            public NativeArray<int> Heads, Tails, Next;
            public NativeArray<int2> Keys;
            public NativeArray<byte> Accepted;
            public NativeArray<long> State;
            public float CellSize;
            public long Budget, InitialComparisons;

            int Find(int x, int z)
            {
                uint hash;
                unchecked { hash = (uint)x * 0x9e3779b9u ^ (uint)z * 0x85ebca6bu;hash ^= hash >> 16; }
                int slot = (int)(hash & (uint)(Heads.Length - 1));
                while(Heads[slot] != -1 && (Keys[slot].x != x || Keys[slot].y != z))slot = (slot + 1) & (Heads.Length - 1);
                return slot;
            }

            public void Execute()
            {
                for(int i = 0; i < Heads.Length; i++)Heads[i] = -1;
                for(int i = 0; i < Input.Length; i++)
                {
                    var p = Input[i];int x = (int)math.floor(p.X / CellSize), z = (int)math.floor(p.Z / CellSize), slot = Find(x, z);
                    Next[i] = -1;
                    if(Heads[slot] == -1){Keys[slot] = new int2(x, z);Heads[slot] = i;}
                    else Next[Tails[slot]] = i;
                    Tails[slot] = i;
                }
                long comparisons = InitialComparisons;
                for(int i = 0; i < Input.Length; i++)
                {
                    var p = Input[i];int cx = (int)math.floor(p.X / CellSize), cz = (int)math.floor(p.Z / CellSize);bool rejected = false;
                    for(int dz = -1; dz <= 1 && !rejected; dz++)for(int dx = -1; dx <= 1 && !rejected; dx++)
                        for(int j = Heads[Find(cx + dx, cz + dz)]; j != -1; j = Next[j])
                        {
                            if(i == j)continue;
                            if(comparisons == Budget){State[0] = comparisons;State[1] = 1;return;}
                            comparisons++;
                            var other = Input[j];
                            if(other.Priority > p.Priority || (other.Priority == p.Priority && other.KeyRank >= p.KeyRank))continue;
                            float rx = other.X - p.X, rz = other.Z - p.Z, sum = p.Radius + other.Radius;
                            if(rx * rx + rz * rz < sum * sum){rejected = true;break;}
                        }
                    Accepted[i] = rejected ? (byte)0 : (byte)1;
                }
                State[0] = comparisons;
            }
        }
    }
}
