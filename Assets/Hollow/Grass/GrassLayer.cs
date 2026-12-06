using System.Collections.Generic;

using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace Eloise.Grass
{
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class GrassLayer : MonoBehaviour
    {
        public GrassStyle style;
        public GrassPaintData paintData;
        [HideInInspector] public GrassBrushSettings brushSettings = new GrassBrushSettings();
        [Tooltip("Explicit paint receivers. Keep their order after painting; roots remember the receiver slot.")]
        public Collider[] surfaces = new Collider[0];
        [Range(.05f, 1)] public float densityMultiplier = 1;
        [Range(.1f, 1)] public float distanceMultiplier = 1;
        public bool renderGrass = true;
        public int TotalCount => paintData ? paintData.Count : 0;
        public int VisibleCount { get; private set; }
        public int VisibleChunks { get; private set; }
        public int UploadCount { get; private set; }

        public long BufferBytes { get; private set; }
        public string RenderingIssue => !SystemInfo.supportsInstancing || SystemInfo.graphicsShaderLevel < 45
            ? "Grass needs GPU instancing and shader model 4.5 buffer support."
            : !style ? "Assign a grass style." : !paintData ? "Create or assign paint data."
            : !style.shader || !style.shader.isSupported ? "Assign a supported Eloise grass shader."
            : !style.sprite ? "Assign a grass sprite to the style." : null;

        struct Instance
        {
            public Vector4 root;
            public Vector4 normal;
            public Vector4 variation;
        }
        sealed class Chunk
        {
            public GraphicsBuffer buffer;
            public int count;
            public Bounds localBounds;
            public int revision;
            public readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
        }
        readonly Dictionary<Vector2Int, Chunk> chunks = new Dictionary<Vector2Int, Chunk>();
        readonly List<Vector2Int> removedChunks = new List<Vector2Int>();

        readonly Plane[] planes = new Plane[6];
        Material material;
        Mesh card;
        Texture2D gradient;
        GraphicsBuffer gradientSettings;
        GrassPaintData uploadedData;
        GrassStyle appliedStyle;
        int dataRevision = -1, fullDataRevision = -1, styleRevision = -1;

        static readonly ProfilerMarker DrawMarker = new ProfilerMarker("Eloise.Grass.Draw");
        static readonly int InstancesId = Shader.PropertyToID("_GrassInstances");
        static readonly int TransformId = Shader.PropertyToID("_GrassLocalToWorld");
        static readonly int NormalTransformId = Shader.PropertyToID("_GrassNormalToWorld");
        static readonly int RightId = Shader.PropertyToID("_GrassRight");
        static readonly int BudgetId = Shader.PropertyToID("_InstanceBudget");
        static readonly int FadeId = Shader.PropertyToID("_DistanceFade");
        public void Invalidate() { dataRevision = -1; styleRevision = -1; }
        void OnValidate() { Invalidate(); }
        void OnEnable() { RenderPipelineManager.beginCameraRendering += Draw; Invalidate(); }
        void OnDisable() { RenderPipelineManager.beginCameraRendering -= Draw; Release(); }
        void ReleaseBuffers()
        {
            foreach (var chunk in chunks.Values) chunk.buffer?.Dispose();
            chunks.Clear(); BufferBytes = 0; VisibleChunks = VisibleCount = 0;
            uploadedData = null; dataRevision = -1;
        }
        void Release()
        {
            ReleaseBuffers();
            DestroyOwned(material); DestroyOwned(card); DestroyOwned(gradient);
            gradientSettings?.Dispose(); gradientSettings = null;
            material = null; card = null; gradient = null; uploadedData = null; appliedStyle = null;
            Invalidate();
        }
        static void DestroyOwned(Object value)
        {
            if (!value) return;
            if (Application.isPlaying) Destroy(value); else DestroyImmediate(value);
        }
        void Prepare()
        {
            if (appliedStyle != style || !material || material.shader != style.shader)
            {
                DestroyOwned(material); material = new Material(style.shader) { hideFlags = HideFlags.HideAndDontSave, enableInstancing = true };
                appliedStyle = style; styleRevision = -1;
            }
            if (!card) card = CreateCard();
            if (styleRevision != style.Revision)
            {
                style.BuildGradientPalette(out var palette, out var settings);
                if (!gradient || gradient.height != palette.Length)
                {
                    DestroyOwned(gradient);
                    gradient = new Texture2D(256, palette.Length, TextureFormat.RGBA32, false, false) {
                        name = "Grass gradient palette", hideFlags = HideFlags.HideAndDontSave,
                        wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point };
                }
                var colours = new Color[gradient.width * gradient.height];
                for (int row = 0; row < palette.Length; row++)
                    for (int x = 0; x < gradient.width; x++)
                        colours[row * gradient.width + x] = palette[row].Evaluate(x / (float)(gradient.width - 1));
                gradient.SetPixels(colours); gradient.Apply(false, false);
                if (gradientSettings == null || gradientSettings.count != settings.Length)
                {
                    gradientSettings?.Dispose();
                    gradientSettings = new GraphicsBuffer(GraphicsBuffer.Target.Structured, settings.Length, 16);
                }
                gradientSettings.SetData(settings);
                material.SetInt("_GradientCount", settings.Length);
                material.SetTexture("_GrassSprite", style.sprite); material.SetTexture("_Gradient", gradient);
                material.SetFloat("_Cutoff", style.alphaCutoff);
                material.SetVector("_SizeRange", new Vector4(Mathf.Max(.01f, Mathf.Min(style.width.x, style.width.y)), style.MaxWidth,
                    Mathf.Max(.01f, Mathf.Min(style.height.x, style.height.y)), style.MaxHeight));
                material.SetVector("_ColourSettings", new Vector4(style.tintVariation, Mathf.Max(.1f, style.colourPatchSize), style.lightingStrength, style.receiveShadows ? 1 : 0));
                Vector2 wind = style.windDirection.sqrMagnitude > .001f ? style.windDirection.normalized : Vector2.right;
                material.SetVector("_Wind", new Vector4(wind.x, wind.y, style.windAmplitude, style.windSpeed));
                material.SetFloat("_WindWavelength", Mathf.Max(.1f, style.windWavelength));
                material.SetFloat("_GroundInset", style.groundInset);
                material.SetFloat("_BendStrength", style.bendStrength);
                material.SetFloat("_RecoverySeconds", style.recoverySeconds);
                styleRevision = style.Revision;
            }
            // GraphicsBuffer bindings do not survive Editor material serialization/Undo.
            material.SetBuffer("_GradientSettings", gradientSettings);
            if (uploadedData == paintData && dataRevision == paintData.Revision) return;
            if (uploadedData != paintData || fullDataRevision != paintData.FullRevision) ReleaseBuffers();

            var groups = new Dictionary<Vector2Int, List<GrassRoot>>();
            foreach (var root in paintData.Roots)
            {
                var key = GrassMath.Chunk(root.position);
                if (!groups.TryGetValue(key, out var list)) groups.Add(key, list = new List<GrassRoot>());
                list.Add(root);
            }
            foreach (var pair in groups)
            {
                var list = pair.Value;
                int revision = paintData.ChunkRevision(pair.Key);
                if (chunks.TryGetValue(pair.Key, out var existing) && existing.revision == revision && existing.count == list.Count) continue;
                if (existing != null) { existing.buffer.Dispose(); BufferBytes -= (long)existing.count * 48; }
                list.Sort((a, b) => GrassMath.Hash(a.seed).CompareTo(GrassMath.Hash(b.seed)));
                var instances = new Instance[list.Count];
                var chunk = new Chunk { count = list.Count, revision = revision, localBounds = new Bounds(list[0].position, Vector3.zero) };
                for (int i = 0; i < instances.Length; i++)
                {
                    var root = list[i];
                    instances[i] = new Instance { root = new Vector4(root.position.x, root.position.y, root.position.z, GrassMath.Unit(root.seed)),
                        normal = new Vector4(root.normal.x, root.normal.y, root.normal.z, GrassMath.Unit(root.seed + 5)),
                        variation = new Vector4(GrassMath.Unit(root.seed + 1), GrassMath.Unit(root.seed + 2), GrassMath.Unit(root.seed + 3), GrassMath.Unit(root.seed + 4)) };
                    chunk.localBounds.Encapsulate(root.position);
                }
                chunk.buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, instances.Length, 48);
                chunk.buffer.SetData(instances); chunk.properties.SetBuffer(InstancesId, chunk.buffer);
                chunks[pair.Key] = chunk; BufferBytes += (long)instances.Length * 48; UploadCount++;
            }
            removedChunks.Clear();
            foreach (var key in chunks.Keys) if (!groups.ContainsKey(key)) removedChunks.Add(key);
            foreach (var key in removedChunks) { var chunk = chunks[key]; chunk.buffer.Dispose(); BufferBytes -= (long)chunk.count * 48; chunks.Remove(key); }
            uploadedData = paintData; dataRevision = paintData.Revision; fullDataRevision = paintData.FullRevision;
        }
        void Draw(ScriptableRenderContext context, Camera camera)
        {
            if (!renderGrass || !camera || camera.cameraType == CameraType.Preview || (camera.cullingMask & (1 << gameObject.layer)) == 0) return;
#if UNITY_EDITOR
            if (!UnityEditor.SceneManagement.StageUtility.IsGameObjectRenderedByCamera(gameObject, camera)
                || UnityEditor.SceneVisibilityManager.instance.IsHidden(gameObject)) return;
#endif
            if (RenderingIssue != null) { if (chunks.Count != 0) ReleaseBuffers(); return; }
            using (DrawMarker.Auto())
            {
                Prepare(); VisibleCount = VisibleChunks = 0;
                GrassInteractor.Publish();
                GeometryUtility.CalculateFrustumPlanes(camera, planes);
                var matrix = transform.localToWorldMatrix;
                var normalMatrix = matrix.inverse.transpose;
                var right = Vector3.Cross(Vector3.up, -camera.transform.forward);
                if (right.sqrMagnitude < .0001f) right = Vector3.ProjectOnPlane(camera.transform.right, Vector3.up);
                right.Normalize();
                float maxDistance = Mathf.Max(1, style.drawDistance * distanceMultiplier);
                var rp = new RenderParams(material) { camera = camera, layer = gameObject.layer,
                    shadowCastingMode = ShadowCastingMode.Off, receiveShadows = style.receiveShadows,
                    lightProbeUsage = LightProbeUsage.Off, motionVectorMode = MotionVectorGenerationMode.ForceNoMotion };
                foreach (var chunk in chunks.Values)
                {
                    var bounds = GrassMath.TransformBounds(chunk.localBounds, matrix);
                    // Sizes/deformation are in world metres. Include every possible vertex position.
                    bounds.Expand(2 * (style.MaxHeight + style.MaxWidth + style.windAmplitude + style.groundInset));
                    if (!GeometryUtility.TestPlanesAABB(planes, bounds) || bounds.SqrDistance(camera.transform.position) >= maxDistance * maxDistance) continue;
                    float distance = Vector3.Distance(camera.transform.position, bounds.center);
                    float density = GrassMath.Density(distance, style, distanceMultiplier) * densityMultiplier;
                    float fadeStart = Mathf.Min(style.thinningEnd * distanceMultiplier, maxDistance - .1f);
                    float fade = 1 - Mathf.InverseLerp(fadeStart, maxDistance, distance);
                    float budget = chunk.count * density;
                    int count = Mathf.CeilToInt(budget);
                    if (count == 0 || fade <= 0) continue;
                    var props = chunk.properties;
                    props.SetMatrix(TransformId, matrix); props.SetMatrix(NormalTransformId, normalMatrix);
                    props.SetVector(RightId, right); props.SetFloat(BudgetId, budget); props.SetFloat(FadeId, fade);
                    rp.worldBounds = bounds; rp.matProps = props;
                    Graphics.RenderMeshPrimitives(rp, card, 0, count);
                    VisibleCount += count; VisibleChunks++;
                }
            }
        }
        public static Mesh CreateCard()
        {
            const int sections = 3;
            var vertices = new Vector3[(sections + 1) * 2]; var uv = new Vector2[vertices.Length]; var triangles = new int[sections * 6];
            for (int row = 0; row <= sections; row++)
            {
                float y = row / (float)sections;
                vertices[row * 2] = new Vector3(-.5f, y, 0); vertices[row * 2 + 1] = new Vector3(.5f, y, 0);
                uv[row * 2] = new Vector2(0, y); uv[row * 2 + 1] = new Vector2(1, y);
                if (row == sections) continue;
                int a = row * 2, t = row * 6;
                triangles[t] = a; triangles[t + 1] = a + 2; triangles[t + 2] = a + 1;
                triangles[t + 3] = a + 1; triangles[t + 4] = a + 2; triangles[t + 5] = a + 3;
            }
            var mesh = new Mesh { name = "Grass bending card", hideFlags = HideFlags.HideAndDontSave, vertices = vertices, uv = uv, triangles = triangles };
            mesh.RecalculateNormals(); mesh.RecalculateBounds(); return mesh;
        }
    }
}

