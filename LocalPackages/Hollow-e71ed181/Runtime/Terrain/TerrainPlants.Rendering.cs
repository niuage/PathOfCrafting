using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TerrainAuthoring
{
    public sealed partial class TerrainPlants
    {
        sealed class PlantBatch
        {
            public readonly Matrix4x4[] matrices = new Matrix4x4[1023];
            public readonly Vector4[] colors = new Vector4[1023], styles = new Vector4[1023], normals = new Vector4[1023];
            public int count;
            public Bounds bounds;
        }
        sealed class RenderChunk
        {
            public uint revision;
            public Matrix4x4 transform;
            public Hash128 settingsHash, projectionHash;
            public readonly Dictionary<Vector2Int, ProjectionSource> sources = new Dictionary<Vector2Int, ProjectionSource>();
            public readonly List<PlantBatch> batches = new List<PlantBatch>();
        }
        sealed class ProjectionSource
        {
            public TerrainChunkData source;
            public string sourceHash;
            public uint terrainRevision;
            public TerrainShape shape;
            public Hash128 hash;
        }
        readonly Dictionary<TerrainPlantChunk, RenderChunk> rendered = new Dictionary<TerrainPlantChunk, RenderChunk>();
        readonly List<TerrainPlantChunk> removed = new List<TerrainPlantChunk>();
        readonly Dictionary<string, int> slices = new Dictionary<string, int>();
        readonly TerrainGrassAccentCache sprites = new TerrainGrassAccentCache();
        readonly Plane[] planes = new Plane[6];
        MeshTerrain terrain;
        Mesh quad;
        Material material;
        MaterialPropertyBlock properties;
        static Texture2D defaultWind;
        bool renderDirty = true;
        TerrainGrassAccents renderSettings;
        public string RenderError { get; private set; }
        public int InstanceCount { get; private set; }
        public int BatchCount { get; private set; }
        public int BatchRebuildCount { get; private set; }
        public void RetryTextures() { sprites.Dispose(); renderDirty = true; }
        void OnEnable()
        {
            terrain = GetComponent<MeshTerrain>(); renderDirty = true;
            RenderPipelineManager.beginCameraRendering += DrawPlants;
        }
        void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= DrawPlants;
            rendered.Clear(); sprites.Dispose(); Release(quad); Release(material); quad = null; material = null;
            InstanceCount = BatchCount = 0;
        }
        static void Release(Object value)
        { if (value) { if (Application.isPlaying) Destroy(value); else DestroyImmediate(value); } }

        internal void PrepareRendering()
        {
            if (!terrain) terrain = GetComponent<MeshTerrain>();
            if (!terrain || !terrain.Cache) return;
            // The accent uploader handles non-readable source images, point filtering and GPU resource disposal.
            if (renderDirty || renderSettings == null)
            {
                renderSettings = new TerrainGrassAccents { enabled = true }; slices.Clear();
                foreach (var type in types)
                {
                    if (type == null || !type.enabled || !type.texture || string.IsNullOrEmpty(type.id) || slices.ContainsKey(type.id)) continue;
                    if (renderSettings.types.Count == MaxTypes) break;
                    slices.Add(type.id, renderSettings.types.Count);
                    renderSettings.types.Add(new TerrainGrassAccent { texture = type.texture, frequency = 1 });
                }
            }
            bool imagesChanged = sprites.Update(renderSettings, 0);
            RenderError = sprites.Error;
            if (RenderError != null) RenderError = RenderError.Replace("Decorative accents", "Painted plants").Replace(" Regular grass is shown.", "");
            if (!material)
            {
                var shader = Resources.Load<Shader>("TerrainAuthoring/TerrainPlants");
                if (!shader || !SystemInfo.supportsInstancing)
                { RenderError = "Painted plants require the plant shader and a device with GPU instancing support."; return; }
                material = new Material(shader) { name = "Painted terrain plants", enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
            }
            if (!quad)
            {
                quad = new Mesh { name = "Plant billboard", hideFlags = HideFlags.HideAndDontSave };
                quad.vertices = new[] { new Vector3(-.5f, 0, 0), new Vector3(.5f, 0, 0), new Vector3(-.5f, 1, 0), new Vector3(.5f, 1, 0) };
                quad.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
                quad.triangles = new[] { 0, 1, 2, 1, 3, 2 };
                // Billboard rotation and wind occur in the shader. A local cube enclosing every orientation
                // also keeps Unity's own instanced-draw culling conservative for narrow/tall plants.
                quad.bounds = new Bounds(Vector3.zero, Vector3.one * 4);
            }
            InstanceCount = BatchCount = 0;
            var matrix = transform.localToWorldMatrix;
            var settingsHash = ProjectionSettingsHash();
            using (terrain.UseChunkLookup()) foreach (var chunk in chunks)
            {
                var source = terrain.Find(chunk.coordinate);
                var cached = terrain.Cache.chunks.Find(c => c.coordinate == chunk.coordinate);
                if (source == null || cached == null) { rendered.Remove(chunk); continue; }
                bool added = !rendered.TryGetValue(chunk, out var entry);
                if (added) { entry = new RenderChunk(); rendered.Add(chunk, entry); }
                if (added || renderDirty || entry.revision != chunk.revision || entry.settingsHash != settingsHash)
                {
                    entry.sources.Clear();
                    // Placements retain terrain-local positions when cell dimensions change, so their
                    // projection dependencies can move outside the originally painted chunk.
                    foreach (var plant in chunk.placements)
                    {
                        int gx = Mathf.FloorToInt(plant.position.x / terrain.cellSize.x), gz = Mathf.FloorToInt(plant.position.y / terrain.cellSize.y);
                        var coordinate = new Vector2Int(Mathf.FloorToInt((float)gx / terrain.Stride.x), Mathf.FloorToInt((float)gz / terrain.Stride.y));
                        if (!entry.sources.ContainsKey(coordinate)) entry.sources.Add(coordinate, new ProjectionSource());
                    }
                }
                var projectionHash = ProjectionHash(entry, settingsHash);
                if (added || renderDirty || imagesChanged || entry.revision != chunk.revision ||
                    entry.transform != matrix || entry.projectionHash != projectionHash)
                {
                    BuildPlantChunk(chunk, entry);
                }
                entry.revision = chunk.revision; entry.transform = matrix; entry.settingsHash = settingsHash; entry.projectionHash = projectionHash;
                foreach (var batch in entry.batches) { InstanceCount += batch.count; BatchCount++; }
            }
            removed.Clear(); foreach (var chunk in rendered.Keys) if (!chunks.Contains(chunk)) removed.Add(chunk);
            foreach (var chunk in removed) rendered.Remove(chunk);
            renderDirty = false;
        }
        Hash128 ProjectionSettingsHash()
        {
            var hash = new Hash128();
            hash.Append(terrain.samplesX); hash.Append(terrain.samplesZ);
            hash.Append(terrain.cellSize.x); hash.Append(terrain.cellSize.y);
            hash.Append((int)terrain.blendMode); hash.Append(terrain.wallThreshold);
            hash.Append(terrain.blendNoiseStrength); hash.Append(terrain.blendNoiseScale);
            return hash;
        }
        Hash128 ProjectionHash(RenderChunk entry, Hash128 hash)
        {
            foreach (var pair in entry.sources)
            {
                var state = pair.Value;
                var source = terrain.Find(pair.Key);
                var cached = terrain.Cache.chunks.Find(c => c.coordinate == pair.Key);
                hash.Append(pair.Key.x); hash.Append(pair.Key.y);
                if (source == null || cached == null) { state.source = null; hash.Append(0); continue; }
                hash.Append(1);
                // SourceRevision and the terrain mesh hash are change signals, not plant dependencies:
                // both can change for grass alone. Only projection inputs may invalidate batches.
                if (state.source != source || state.sourceHash != cached.sourceHash ||
                    state.terrainRevision != terrain.SourceRevision || state.shape != source.shape)
                {
                    state.hash = Hash128.Compute(source.heights); state.hash.Append(source.ground); state.hash.Append((int)source.shape);
                    state.source = source; state.sourceHash = cached.sourceHash; state.terrainRevision = terrain.SourceRevision; state.shape = source.shape;
                }
                hash.Append(ref state.hash);
            }
            return hash;
        }
        void BuildPlantChunk(TerrainPlantChunk chunk, RenderChunk entry)
        {
            BatchRebuildCount++; int usedBatches = 0;
            var surface = new TerrainPlantSurface(terrain);
            // Four terrain cells per tile: a draw group never stretches across a large chunk.
            var tiles = new Dictionary<Vector2Int, PlantBatch>();
            foreach (var plant in chunk.placements)
            {
                if (!slices.TryGetValue(plant.typeId, out int slice)) continue;
                var type = FindType(plant.typeId);
                if (!surface.TryProject(plant.position, out var root, out var normal)) continue;
                var tile = new Vector2Int(Mathf.FloorToInt(root.x / (terrain.cellSize.x * 4)), Mathf.FloorToInt(root.z / (terrain.cellSize.y * 4)));
                if (!tiles.TryGetValue(tile, out var batch) || batch.count == 1023)
                {
                    if (usedBatches < entry.batches.Count) batch = entry.batches[usedBatches];
                    else { batch = new PlantBatch(); entry.batches.Add(batch); }
                    usedBatches++; batch.count = 0; tiles[tile] = batch;
                }
                var world = transform.TransformPoint(root);
                var size = new Vector2(Mathf.Max(.01f, type.size.x), Mathf.Max(.01f, type.size.y)) * Mathf.Max(.01f, plant.scale) * transform.lossyScale.x;
                world += Vector3.up * type.groundOffset * transform.lossyScale.x;
                int index = batch.count++;
                // Uniform matrices enclose shader-side billboard rotation, including very narrow plants.
                float enclosing = Mathf.Max(size.x, size.y) + .25f * transform.lossyScale.x;
                batch.matrices[index] = Matrix4x4.TRS(world, Quaternion.identity, Vector3.one * enclosing);
                batch.colors[index] = type.tint.linear;
                batch.styles[index] = new Vector4(slice, type.useTextureColor ? 1 : 0, plant.seed, size.y);
                var n = transform.localToWorldMatrix.inverse.transpose.MultiplyVector(normal).normalized;
                batch.normals[index] = new Vector4(n.x, n.y, n.z, size.x);
                var bounds = new Bounds(world + Vector3.up * size.y * .5f, new Vector3(size.x + .5f * transform.lossyScale.x, size.y, size.x + .5f * transform.lossyScale.x));
                if (index == 0) batch.bounds = bounds; else batch.bounds.Encapsulate(bounds);
            }
            if (usedBatches < entry.batches.Count) entry.batches.RemoveRange(usedBatches, entry.batches.Count - usedBatches);
        }
        void DrawPlants(ScriptableRenderContext context, Camera camera)
        {
            if (!terrain || !terrain.isActiveAndEnabled || !terrain.SupportedTransform || camera.cameraType == CameraType.Preview ||
                (camera.cullingMask & (1 << terrain.terrainLayer)) == 0) return;
#if UNITY_EDITOR
            if (!UnityEditor.SceneManagement.StageUtility.IsGameObjectRenderedByCamera(gameObject, camera)) return;
#endif
            PrepareRendering();
            if (!material || !sprites.Sprites || InstanceCount == 0) return;
            GeometryUtility.CalculateFrustumPlanes(camera, planes);
            if (properties == null) properties = new MaterialPropertyBlock();
            properties.Clear();
            properties.SetTexture("_PlantSprites", sprites.Sprites);
            properties.SetVector("_GrassCameraBack", -camera.transform.forward); properties.SetVector("_GrassCameraRight", camera.transform.right);
            properties.SetFloat("_AnimationFps", terrain.grassAnimationFps); properties.SetFloat("_AnimateGrass", terrain.grassAnimate ? 1 : 0);
            properties.SetVector("_WindDirection", terrain.grassWindDirection); properties.SetFloat("_WindScale", terrain.grassWindScale);
            properties.SetFloat("_WindSpeed", terrain.grassWindSpeed);
            if (!defaultWind) defaultWind = Resources.Load<Texture2D>("TerrainAuthoring/Wind");
            properties.SetTexture("_WindTexture", terrain.grassWindTexture ? terrain.grassWindTexture : defaultWind);
            properties.SetFloat("_PlantWindScale", transform.lossyScale.x);
            terrain.grassLighting.Apply(properties); properties.SetFloat("_UseCloudShadows", terrain.cloudShadows ? 1 : 0);
            foreach (var entry in rendered.Values) foreach (var batch in entry.batches)
            {
                if (!GeometryUtility.TestPlanesAABB(planes, batch.bounds)) continue;
                properties.SetVectorArray("_InstanceColor", batch.colors); properties.SetVectorArray("_InstanceStyle", batch.styles); properties.SetVectorArray("_InstanceNormal", batch.normals);
                Graphics.DrawMeshInstanced(quad, 0, material, batch.matrices, batch.count, properties, ShadowCastingMode.Off, true, terrain.terrainLayer, camera, LightProbeUsage.Off);
            }
        }
    }
}
