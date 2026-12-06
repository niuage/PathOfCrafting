using System;
using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using UnityEngine;

namespace TerrainAuthoring
{
    internal static class TerrainMeshRevision
    {
        sealed class Stamp { public uint version; }
        static readonly ConditionalWeakTable<Mesh, Stamp> versions = new ConditionalWeakTable<Mesh, Stamp>();
        internal static uint Get(Mesh mesh) => versions.GetOrCreateValue(mesh).version;
        internal static void Changed(Mesh mesh) { versions.GetOrCreateValue(mesh).version++; }
    }

    // Owned by a working chunk, never by a shared saved mesh. Read-only geometry survives cursor movement, not reload/teardown.
    internal sealed class TerrainPickingCache : IDisposable
    {
        const int IndicesPerBlock = 96;
        readonly Mesh mesh;
        readonly uint revision;
        NativeArray<Vector3> positions;
        NativeArray<int> indices;
        NativeArray<Block> blocks;
        NativeArray<Hit> result;
        long bytes;
        internal static int BuildCount { get; private set; }
        internal bool IsCurrent(Mesh value) => value && mesh == value && revision == TerrainMeshRevision.Get(value) && positions.IsCreated &&
            positions.Length == value.vertexCount && indices.Length == IndexCount(value);
        static int IndexCount(Mesh mesh)
        {
            int count = 0; for (int i = 0; i < mesh.subMeshCount; i++) count = checked(count + (int)mesh.GetIndexCount(i)); return count;
        }
        internal TerrainPickingCache(Mesh mesh)
        {
            this.mesh = mesh; revision = TerrainMeshRevision.Get(mesh);
            try
            {
                positions = new NativeArray<Vector3>(mesh.vertexCount, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                indices = new NativeArray<int>(IndexCount(mesh), Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                blocks = new NativeArray<Block>((indices.Length + IndicesPerBlock - 1) / IndicesPerBlock, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                result = new NativeArray<Hit>(1, Allocator.Persistent);
                using (var data = Mesh.AcquireReadOnlyMeshData(mesh))
                {
                    data[0].GetVertices(positions);
                    int first = 0;
                    for (int sub = 0; sub < mesh.subMeshCount; sub++)
                    {
                        int count = (int)mesh.GetIndexCount(sub); data[0].GetIndices(indices.GetSubArray(first, count), sub); first += count;
                    }
                }
                new BoundsJob { positions = positions, indices = indices, blocks = blocks }.Run();
                bytes = (long)positions.Length * 12 + (long)indices.Length * 4 + (long)blocks.Length * 24 + UnsafeUtility.SizeOf<Hit>();
                TerrainPerformance.ResidentAllocated(bytes); BuildCount++;
            }
            catch { Dispose(); throw; }
        }
        internal bool Raycast(Ray ray, float closest, out Vector3 point, out Vector3 normal, out float distance)
        {
            new RayJob { positions = positions, indices = indices, blocks = blocks, result = result, ray = ray, closest = closest }.Run();
            var hit = result[0]; point = ray.GetPoint(hit.distance); normal = hit.normal; distance = hit.distance; return hit.found != 0;
        }
        public void Dispose()
        {
            if (positions.IsCreated) positions.Dispose(); if (indices.IsCreated) indices.Dispose();
            if (blocks.IsCreated) blocks.Dispose(); if (result.IsCreated) result.Dispose();
            if (bytes != 0) { TerrainPerformance.ResidentReleased(bytes); bytes = 0; }
        }
        struct Block { public Vector3 min,max; }
        struct Hit { public Vector3 normal; public float distance; public byte found; }
        [BurstCompile(CompileSynchronously = true)]
        struct BoundsJob : IJob
        {
            [ReadOnly] public NativeArray<Vector3> positions;
            [ReadOnly] public NativeArray<int> indices;
            [WriteOnly] public NativeArray<Block> blocks;
            public void Execute()
            {
                for (int block = 0; block < blocks.Length; block++)
                {
                    var min = Vector3.positiveInfinity; var max = Vector3.negativeInfinity;
                    int end = Math.Min((block + 1) * IndicesPerBlock, indices.Length);
                    for (int i = block * IndicesPerBlock; i < end; i++) { var p = positions[indices[i]]; min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
                    blocks[block] = new Block { min=min, max=max };
                }
            }
        }
        [BurstCompile(CompileSynchronously = true)]
        struct RayJob : IJob
        {
            [ReadOnly] public NativeArray<Vector3> positions;
            [ReadOnly] public NativeArray<int> indices;
            [ReadOnly] public NativeArray<Block> blocks;
            [WriteOnly] public NativeArray<Hit> result;
            public Ray ray; public float closest;
            public void Execute()
            {
                var hit = new Hit { distance = closest };
                for (int block = 0; block < blocks.Length; block++)
                {
                    if (!Intersects(blocks[block], ray, hit.distance)) continue;
                    int end = Math.Min((block + 1) * IndicesPerBlock, indices.Length);
                    for (int i = block * IndicesPerBlock; i < end; i += 3)
                    {
                        Vector3 a = positions[indices[i]], edge1 = positions[indices[i + 1]] - a, edge2 = positions[indices[i + 2]] - a;
                        var p = Vector3.Cross(ray.direction, edge2); float det = Vector3.Dot(edge1, p); if (Mathf.Abs(det) < 1e-8f) continue;
                        var delta = ray.origin - a; float u = Vector3.Dot(delta, p) / det; if (u < 0 || u > 1) continue;
                        var q = Vector3.Cross(delta, edge1); float v = Vector3.Dot(ray.direction, q) / det; if (v < 0 || u + v > 1) continue;
                        float distance = Vector3.Dot(edge2, q) / det; if (distance < 0 || distance >= hit.distance) continue;
                        hit = new Hit { found = 1, distance = distance, normal = Vector3.Cross(edge1, edge2).normalized };
                    }
                }
                result[0] = hit;
            }
            static bool Intersects(Block bounds, Ray ray, float closest)
            {
                var min = bounds.min; var max = bounds.max; float near = 0, far = closest;
                for (int axis = 0; axis < 3; axis++)
                {
                    float direction = ray.direction[axis], origin = ray.origin[axis];
                    if (direction == 0) { if (origin < min[axis] || origin > max[axis]) return false; continue; }
                    float a = (min[axis] - origin) / direction, b = (max[axis] - origin) / direction;
                    near = Mathf.Max(near, Mathf.Min(a, b)); far = Mathf.Min(far, Mathf.Max(a, b)); if (near > far) return false;
                }
                return true;
            }
        }
    }
}
