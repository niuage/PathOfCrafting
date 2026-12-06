using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace TerrainAuthoring
{
    internal enum TerrainExecutionMode { Automatic, Managed, Burst, Parallel }

    // All jobs finish inside the call. No native buffers or unfinished jobs belong to a scene/cache.
    internal static class TerrainGeneration
    {
        internal static TerrainExecutionMode ExecutionMode = TerrainExecutionMode.Automatic;
        const int GrassCellsPerBatch = 128;
        static int passDepth;
        static readonly Dictionary<TerrainPalette, PaletteSnapshot> palettes = new Dictionary<TerrainPalette, PaletteSnapshot>();
        internal static Pass BeginPass() => new Pass(true);
        internal readonly struct Pass : IDisposable
        {
            internal Pass(bool _) { passDepth++; }
            public void Dispose()
            {
                if (--passDepth != 0) return;
                foreach (var snapshot in palettes.Values) snapshot.Dispose();
                palettes.Clear();
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Vertex
        {
            public Vector3 position, normal;
            public Color color;
            public Vector2 edge, uv;
            public Vector4 color1, geometry, blend, mask;
        }
        static readonly VertexAttributeDescriptor[] layout = {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.Float32, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 2),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord2, VertexAttributeFormat.Float32, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord3, VertexAttributeFormat.Float32, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord4, VertexAttributeFormat.Float32, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord5, VertexAttributeFormat.Float32, 4)
        };

        sealed class Buffer<T> : IDisposable where T : unmanaged
        {
            public NativeArray<T> array;
            readonly long bytes;
            public Buffer(int length)
            {
                array = new NativeArray<T>(length, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
                bytes = (long)length * UnsafeUtility.SizeOf<T>(); TerrainPerformance.NativeAllocated(bytes);
            }
            public Buffer(T[] source) : this(source.Length) { array.CopyFrom(source); }
            public void Dispose() { if (!array.IsCreated) return; array.Dispose(); TerrainPerformance.NativeReleased(bytes); }
        }
        sealed class PaletteSnapshot : IDisposable
        {
            public readonly Buffer<byte> pixels;
            public readonly Buffer<int3> images = new Buffer<int3>(15);
            public readonly Buffer<float> linear = new Buffer<float>(256);
            public PaletteSnapshot(TerrainPalette palette)
            {
                try
                {
                for(int i=0;i<256;i++)linear.array[i]=Mathf.GammaToLinearSpace(i/255f);
                int length = 0;
                for (int i = 0; i < 15; i++)
                {
                    var image = palette.grassColorImages != null && i < palette.grassColorImages.Length ? palette.grassColorImages[i] : null;
                    if (image == null || image.srgbPixels == null || image.srgbPixels.Length == 0) { images.array[i] = default; continue; }
                    if (image.width < 1 || image.height < 1 || (long)image.width * image.height * 4 != image.srgbPixels.Length)
                        throw new InvalidOperationException("Invalid terrain grass color image: " + palette.name);
                    images.array[i] = new int3(length, image.width, image.height); length = checked(length + image.srgbPixels.Length);
                }
                pixels = new Buffer<byte>(length);
                for (int i = 0; i < 15; i++) if (images.array[i].y > 0)
                {
                    var image = palette.grassColorImages[i];
                    NativeArray<byte>.Copy(image.srgbPixels, 0, pixels.array, images.array[i].x, image.srgbPixels.Length);
                }
                }
                catch { Dispose(); throw; }
            }
            public void Dispose() { pixels?.Dispose(); images.Dispose(); linear.Dispose(); }
        }

        internal static void Build(MeshTerrain terrain, TerrainChunkData chunk, Mesh mesh, TerrainCachedChunk grass = null)
        {
            using var pass = BeginPass();
            using var timing = TerrainPerformance.Measure(TerrainWorkPhase.Meshing);
            int sx = terrain.samplesX, cells = (sx - 1) * (terrain.samplesZ - 1);
            using var heights = new Buffer<float>(chunk.heights);
            using var ground = new Buffer<byte>(chunk.ground);
            using var walls = new Buffer<byte>(chunk.walls);
            using var rules = new Buffer<GrassRule>(chunk.grass);
            using var counts = new Buffer<int>(cells);
            using var offsets = new Buffer<int>(cells + 1);
            float threshold = terrain.EffectiveThreshold(chunk);
            Run(new CountJob { heights = heights.array, sx = sx, threshold = threshold, counts = counts.array }, cells);
            int count = 0;
            for (int i = 0; i < cells; i++) { offsets.array[i] = count; count = checked(count + counts.array[i]); }
            offsets.array[cells] = count;
            var meshData = Mesh.AllocateWritableMeshData(1); bool applied = false;
            // Payload accounting excludes engine allocation overhead and hash-map bookkeeping.
            long meshBytes = (long)count * (UnsafeUtility.SizeOf<Vertex>() + sizeof(int)); TerrainPerformance.NativeAllocated(meshBytes);
            try
            {
                var data = meshData[0]; data.SetVertexBufferParams(count, layout); data.SetIndexBufferParams(count, IndexFormat.UInt32);
                var vertices = data.GetVertexData<Vertex>();
                Run(new EmitJob { heights = heights.array, ground = ground.array, walls = walls.array, rules = rules.array,
                    sx = sx, cellSize = terrain.cellSize, threshold = threshold, mode = terrain.blendMode, coordinate = chunk.coordinate,
                    strideZ = terrain.Stride.y, offsets = offsets.array, vertices = vertices }, cells);
                Run(new IndexJob { indices = data.GetIndexData<int>() });
                using var bounds = new Buffer<Bounds>(1);
                using (TerrainPerformance.Measure(TerrainWorkPhase.Normals))
                {
                    using var sums = new NativeParallelHashMap<PositionKey, float3>(count, Allocator.TempJob);
                    long sumBytes = (long)sums.Capacity * 24; TerrainPerformance.NativeAllocated(sumBytes);
                    try { Run(new NormalJob { vertices = vertices, sums = sums, bounds = bounds.array }); }
                    finally { TerrainPerformance.NativeReleased(sumBytes); }
                }
                if (grass != null) GenerateGrass(terrain, chunk, grass, vertices, offsets.array, rules.array);
                if (mesh)
                {
                    data.subMeshCount = 1;
                    data.SetSubMesh(0, new SubMeshDescriptor(0, count) { bounds = bounds.array[0], vertexCount = count }, MeshUpdateFlags.DontRecalculateBounds);
                    Mesh.ApplyAndDisposeWritableMeshData(meshData, mesh, MeshUpdateFlags.DontRecalculateBounds);
                    applied = true; mesh.bounds = bounds.array[0]; TerrainMeshRevision.Changed(mesh);
                }
            }
            finally { if (!applied) meshData.Dispose(); TerrainPerformance.NativeReleased(meshBytes); }
        }

        static void Run<T>(T job, int count, int workPerItem=1) where T : struct, IJobParallelFor
        {
            if (ExecutionMode == TerrainExecutionMode.Managed) { for (int i = 0; i < count; i++) job.Execute(i); }
            else if (ExecutionMode == TerrainExecutionMode.Burst || (ExecutionMode == TerrainExecutionMode.Automatic && (long)count*workPerItem < 512)) job.Run(count);
            else job.Schedule(count, 32).Complete();
        }
        static void Run<T>(T job) where T : struct, IJob
        {
            if (ExecutionMode == TerrainExecutionMode.Managed) job.Execute(); else job.Run();
        }

        [BurstCompile(CompileSynchronously = true)]
        struct CountJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float> heights;
            public int sx; public float threshold;
            [WriteOnly] public NativeArray<int> counts;
            public void Execute(int index)
            {
                int a = index / (sx - 1) * sx + index % (sx - 1);
                var cell = new TerrainCellKernel(heights[a], heights[a + 1], heights[a + sx], heights[a + sx + 1], threshold);
                cell.Generate(); counts[index] = cell.vertices.Length;
            }
        }
        [BurstCompile(CompileSynchronously = true)]
        struct EmitJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float> heights;
            [ReadOnly] public NativeArray<byte> ground, walls;
            [ReadOnly] public NativeArray<GrassRule> rules;
            [ReadOnly] public NativeArray<int> offsets;
            public int sx, strideZ; public Vector2 cellSize; public Vector2Int coordinate; public float threshold; public TerrainBlend mode;
            // Prefix offsets give each cell a disjoint range, including all its triangles/attributes.
            [NativeDisableParallelForRestriction] public NativeArray<Vertex> vertices;
            public void Execute(int index)
            {
                int x = index % (sx - 1), z = index / (sx - 1), a = z * sx + x;
                var h = new float4(heights[a], heights[a + 1], heights[a + sx], heights[a + sx + 1]);
                var cell = new TerrainCellKernel(h.x, h.y, h.z, h.w, threshold); cell.Generate();
                var materials = new TerrainMaterialKernel(mode, threshold, h,
                    new int4(ground[a], ground[a + 1], ground[a + sx], ground[a + sx + 1]),
                    new int4(walls[a], walls[a + 1], walls[a + sx], walls[a + sx + 1]));
                var rule = rules[a]; int first = offsets[index];
                for (int i = 0; i < cell.vertices.Length; i++)
                {
                    var v = cell.vertices[i]; var p = v.position; bool floor = v.floor != 0;
                    var position = new Vector3((x + p.x) * cellSize.x, p.y, (z + p.z) * cellSize.y);
                    materials.Evaluate(p, v.edge, floor, out var c0, out var c1, out var flags, out var blend);
                    var global = position + new Vector3(coordinate.x * (sx - 1) * cellSize.x, 0, coordinate.y * strideZ * cellSize.y);
                    vertices[first + i] = new Vertex { position = position, edge = v.edge, color = (Color)c0, color1 = c1, geometry = flags, blend = blend,
                        mask = new Vector4(rule == GrassRule.Disabled ? 0 : 1, rule == GrassRule.Forced ? 1 : 0, TerrainMaterialKernel.Decode(c0, c1), 0),
                        uv = floor ? new Vector2(position.x / cellSize.x, position.z / cellSize.y) : new Vector2(global.x + global.z, global.y * 2) };
                }
                for (int i = first; i < first + cell.vertices.Length; i += 3)
                {
                    var a0 = vertices[i]; var b = vertices[i + 1]; var c = vertices[i + 2];
                    var normal = Vector3.Cross(c.position - a0.position, b.position - a0.position).normalized;
                    a0.normal = b.normal = c.normal = normal;
                    b.mask.z = c.mask.z = a0.mask.z; b.geometry.w = c.geometry.w = a0.geometry.w;
                    vertices[i] = a0; vertices[i + 1] = b; vertices[i + 2] = c;
                }
            }
        }
        [BurstCompile(CompileSynchronously = true)]
        struct IndexJob : IJob
        {
            [WriteOnly] public NativeArray<int> indices;
            public void Execute()
            {
                for(int i=0;i<indices.Length;i+=3){indices[i]=i;indices[i+1]=i+2;indices[i+2]=i+1;}
            }
        }
        struct PositionKey : IEquatable<PositionKey>
        {
            public float3 value;
            public bool Equals(PositionKey other)=>value.Equals(other.value);
            public override int GetHashCode()
            {
                // Grid coordinates have many zero mantissa bits. Avalanche before the power-of-two hash table masks the low bits.
                uint h=math.hash(value);h^=h>>16;h*=0x7feb352d;h^=h>>15;h*=0x846ca68b;return (int)(h^(h>>16));
            }
        }
        [BurstCompile(CompileSynchronously = true)]
        struct NormalJob : IJob
        {
            public NativeArray<Vertex> vertices;
            public NativeParallelHashMap<PositionKey, float3> sums;
            [WriteOnly] public NativeArray<Bounds> bounds;
            static PositionKey Key(Vector3 p) => new PositionKey { value=new float3(p.x==0?0:p.x,p.y==0?0:p.y,p.z==0?0:p.z) };
            public void Execute()
            {
                var min = Vector3.positiveInfinity; var max = Vector3.negativeInfinity;
                // Original vertex order keeps the reduction deterministic. Walls never enter the floor groups.
                for (int i = 0; i < vertices.Length; i++)
                {
                    var v = vertices[i]; min = Vector3.Min(min, v.position); max = Vector3.Max(max, v.position);
                    if (v.geometry.x == 0) continue;
                    var key=Key(v.position);sums.TryGetValue(key, out var sum); sums[key] = sum + (float3)v.normal;
                }
                for (int i = 0; i < vertices.Length; i++)
                {
                    var v = vertices[i]; if (v.geometry.x == 0) continue;
                    v.normal = ((Vector3)sums[Key(v.position)]).normalized; vertices[i] = v;
                }
                bounds[0] = vertices.Length == 0 ? new Bounds() : new Bounds((min + max) * .5f, max - min);
            }
        }

        static void GenerateGrass(MeshTerrain terrain, TerrainChunkData chunk, TerrainCachedChunk cache, NativeArray<Vertex> vertices, NativeArray<int> offsets, NativeArray<GrassRule> rules)
        {
            using var timing = TerrainPerformance.Measure(TerrainWorkPhase.Grass);
            cache.grass.Clear(); cache.grassRevision++;
            if (!terrain.grassEnabled || !terrain.palette) { cache.grass.TrimExcess(); return; }
            terrain.EnsureAppearance();
            if (!palettes.TryGetValue(terrain.palette, out var palette))
            {
                palette = new PaletteSnapshot(terrain.palette); palettes.Add(terrain.palette, palette);
            }
            int sub = Mathf.Clamp(terrain.grassSubdivisions, 1, 8), cells = offsets.Length - 1;
            using var eligible = new Buffer<byte>(15); using var scales = new Buffer<float>(15);
            for (int i = 0; i < 15; i++) { eligible.array[i] = terrain.appearance.grassTextures[i] ? (byte)1 : (byte)0; scales.array[i] = terrain.appearance.scales[i]; }
            using var output = new Buffer<TerrainGrassInstance>(Math.Min(GrassCellsPerBatch, cells) * sub * sub);
            using var counts = new Buffer<int>(Math.Min(GrassCellsPerBatch, cells));
            var job = new GrassJob { vertices = vertices, offsets = offsets, rules = rules, eligible = eligible.array, scales = scales.array,
                pixels = palette.pixels.array, images = palette.images.array, linear = palette.linear.array, sx = terrain.samplesX, strideZ = terrain.Stride.y, sub = sub, seed = terrain.seed,
                coordinate = chunk.coordinate, cellSize = terrain.cellSize, mode=terrain.blendMode, blendStrength=terrain.blendNoiseStrength, blendScale=terrain.blendNoiseScale, output = output.array, counts = counts.array };
            for (int first = 0; first < cells; first += GrassCellsPerBatch)
            {
                int length = Math.Min(GrassCellsPerBatch, cells - first); job.firstCell = first;
                for(int cell=0;cell<length;cell++)counts.array[cell]=0;
                Run(job, length, sub*sub);
                for (int cell = 0; cell < length; cell++)
                {
                    int accepted=counts.array[cell];
                    if((uint)accepted>(uint)(sub*sub))throw new InvalidOperationException("Invalid grass candidate count.");
                    for (int i = 0; i < accepted; i++) cache.grass.Add(output.array[cell * sub * sub + i]);
                }
            }
        }
        [BurstCompile(CompileSynchronously = true)]
        struct GrassJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<Vertex> vertices;
            [ReadOnly] public NativeArray<int> offsets;
            [ReadOnly] public NativeArray<GrassRule> rules;
            [ReadOnly] public NativeArray<byte> eligible, pixels;
            [ReadOnly] public NativeArray<float> scales, linear;
            [ReadOnly] public NativeArray<int3> images;
            public int sx, strideZ, sub, seed, firstCell; public Vector2Int coordinate; public Vector2 cellSize;
            public TerrainBlend mode;public float blendStrength,blendScale;
            [WriteOnly, NativeDisableParallelForRestriction] public NativeArray<TerrainGrassInstance> output;
            [WriteOnly] public NativeArray<int> counts;
            static uint Hash(uint v) { v ^= v >> 16; v *= 0x7feb352d; v ^= v >> 15; v *= 0x846ca68b; return v ^ (v >> 16); }
            static float Random(uint v) => (Hash(v) & 0xffffff) / 16777216f;
            public void Execute(int batchCell)
            {
                int cell = firstCell + batchCell, x = cell % (sx - 1), z = cell / (sx - 1), count = 0;
                if((uint)cell>=(uint)(offsets.Length-1))throw new InvalidOperationException("Invalid grass cell range.");
                int firstVertex=offsets[cell],lastVertex=offsets[cell+1];
                var rule = rules[z * sx + x];
                if (rule != GrassRule.Disabled) for (int j = 0; j < sub; j++) for (int i = 0; i < sub; i++)
                {
                    int gx = coordinate.x * (sx - 1) + x, gz = coordinate.y * strideZ + z;
                    uint key = unchecked((uint)(seed ^ gx * 73856093 ^ gz * 19349663 ^ i * 83492791 ^ j * 15485863));
                    float px = (x + (i + Random(key)) / sub) * cellSize.x, pz = (z + (j + Random(key + 1)) / sub) * cellSize.y;
                    for (int k = firstVertex; k < lastVertex; k += 3)
                    {
                        var a = vertices[k]; if (a.geometry.x == 0) continue;
                        var b = vertices[k + 1]; var c = vertices[k + 2];
                        if (!TerrainGrass.Barycentric(px, pz, a.position, b.position, c.position, out var w)) continue;
                        var edge = a.edge * w.x + b.edge * w.y + c.edge * w.z;
                        if (edge.y > 0 || edge.x > .5f) break;
                        Vector4 c0 = (Vector4)a.color * w.x + (Vector4)b.color * w.y + (Vector4)c.color * w.z;
                        var c1 = a.color1 * w.x + b.color1 * w.y + c.color1 * w.z;
                        int slot = TerrainMaterialKernel.Decode(c0, c1);
                        if(mode==TerrainBlend.CrispPatches)
                        {
                            var blend=a.blend*w.x+b.blend*w.y+c.blend*w.z;
                            var local=new float2(px+coordinate.x*(sx-1)*cellSize.x,pz+coordinate.y*strideZ*cellSize.y);
                            slot=TerrainCrispPatches.Select(TerrainCrispPatches.Unpack(a.blend.x,a.blend.y),new float2(blend.z,blend.w),local,blendStrength,blendScale);
                        }
                        if (rule != GrassRule.Forced && (slot >= 15 || (slot != 0 && eligible[slot] == 0))) break;
                        var position = new Vector3(px, a.position.y * w.x + b.position.y * w.y + c.position.y * w.z, pz);
                        output[batchCell * sub * sub + count++] = new TerrainGrassInstance { position = position,
                            normal = Vector3.Cross(c.position - a.position, b.position - a.position).normalized,
                            shadingNormal = (a.normal * w.x + b.normal * w.y + c.normal * w.z).normalized,
                            color = SampleColor(position, slot), style = slot < 15 ? slot : 5, index = cell * sub * sub + j * sub + i, forced = rule == GrassRule.Forced };
                        break;
                    }
                }
                counts[batchCell] = count;
            }
            Color SampleColor(Vector3 position, int slot)
            {
                var image = images[slot < 15 ? slot : 0]; if (image.y == 0) return Color.white;
                float scale = scales[slot < 15 ? slot : 5];
                float u = Mathf.Abs(Mathf.Clamp01(position.x / ((sx - 1) * cellSize.x)) * scale % 1);
                float v = Mathf.Abs(Mathf.Clamp01(position.z / (strideZ * cellSize.y)) * scale % 1);
                int p = image.x + ((int)(v * (image.z - 1)) * image.y + (int)(u * (image.y - 1))) * 4;
                // Same sRGB transfer as Color.linear, without calling engine objects inside Burst.
                return new Color(linear[pixels[p]], linear[pixels[p + 1]], linear[pixels[p + 2]], pixels[p + 3] / 255f);
            }
        }
    }
}
