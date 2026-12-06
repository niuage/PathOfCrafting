using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace TerrainAuthoring.WaterRendering
{
    /// <summary>Camera-local graph resources. Never retained across camera graphs or frames.</summary>
    public sealed class WaterFrameResources : ContextItem
    {
        public TextureHandle preWaterColor, visibleOpaqueDepth, waterCoverage;
        public bool outlinedOpaque, scheduled;
        public Vector2Int pixelResolution;
        public override void Reset() { preWaterColor = visibleOpaqueDepth = waterCoverage = default; outlinedOpaque = scheduled = false; pixelResolution = default; }
    }

    /// <summary>Required in both plain URP and the optional pixel renderer. Owns the unique water draw stage.</summary>
    public sealed class WaterRendererFeature : ScriptableRendererFeature
    {
        [Tooltip("Maximum freshly captured reflection planes per camera. Other planes use the profile tint.")]
        [Range(0, 4)] public int reflectionPlaneBudget = 1;
        [Tooltip("Fresh captures on each actual Scene View repaint, within the same plane/resolution budget. Does not request extra repaints.")]
        public bool sceneViewReflections = true;
        [Tooltip("Renderer used by planar cameras. -1 uses the URP default; choose the pixel renderer index for outlined reflections.")]
        [Min(-1)] public int reflectionRendererIndex = -1;
        WaterPass pass;
        CameraSetupPass setup;
        WaterReflectionService reflections;
        Material resources;
        public static bool IsAvailable
        {
            get
            {
                var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                if (!pipeline) return false;
                foreach (var data in pipeline.rendererDataList)
                    if (data) foreach (var feature in data.rendererFeatures)
                        if (feature is WaterRendererFeature && feature.isActive) return true;
                return false;
            }
        }
        public int ActiveCaptureCount => reflections?.CaptureCount ?? 0;
        public int CompletedCaptureCount => reflections?.CompletedCaptureCount ?? 0;
        public int ReflectionCallbackCount => reflections?.ReflectionCallbackCount ?? 0;
        public Camera LastReflectionCamera => reflections?.LastReflectionCamera;
        static readonly Dictionary<Camera, int> lastDrawCounts = new Dictionary<Camera, int>();
        public static int LastDrawnSurfaceCount(Camera camera) => camera && lastDrawCounts.TryGetValue(camera, out int count) ? count : 0;
        public override void Create()
        {
            reflections?.Dispose();
            reflections = new WaterReflectionService(() => Mathf.Clamp(reflectionPlaneBudget, 0, 4), () => sceneViewReflections, () => reflectionRendererIndex, () => isActive);
            CoreUtils.Destroy(resources);
            var shader = Resources.Load<Shader>("TerrainAuthoring/Water/WaterResources");
            if (shader) resources = CoreUtils.CreateEngineMaterial(shader);
            setup = new CameraSetupPass { renderPassEvent = RenderPassEvent.BeforeRenderingShadows };
            pass = new WaterPass(resources, reflections) { renderPassEvent = RenderPassEvent.BeforeRenderingTransparents };
        }
        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (pass == null) Create();
            var camera = renderingData.cameraData.camera;
            var expired = new List<Camera>();
            foreach (var existing in lastDrawCounts.Keys) if (!existing) expired.Add(existing);
            foreach (var existing in expired) lastDrawCounts.Remove(existing);
            lastDrawCounts[camera] = 0;
            reflections?.TrackRenderer(renderer);
            if (renderingData.cameraData.renderType != CameraRenderType.Base) return;
            if ((camera.cameraType != CameraType.Game && camera.cameraType != CameraType.SceneView) || WaterReflectionService.IsReflection(camera)) return;
            if (!HasVisibleWater(camera)) return;
            renderer.EnqueuePass(setup);
            renderer.EnqueuePass(pass);
        }
        protected override void Dispose(bool disposing)
        {
            lastDrawCounts.Clear();
            reflections?.Dispose(); reflections = null;
            CoreUtils.Destroy(resources); resources = null;
        }
        public static bool HasVisibleWater(Camera camera)
        {
            if (!camera) return false;
            var planes = GeometryUtility.CalculateFrustumPlanes(camera);
            foreach (var source in WaterRenderSources.Collect())
                foreach (var renderer in source.renderers)
                    if (IsVisible(renderer, camera, planes)) return true;
            return false;
        }
        internal static bool IsVisible(MeshRenderer renderer, Camera camera, Plane[] planes)
        {
            if (!renderer || !renderer.enabled || renderer.forceRenderingOff || !renderer.gameObject.activeInHierarchy || (camera.cullingMask & (1 << renderer.gameObject.layer)) == 0) return false;
#if UNITY_EDITOR
            if (!UnityEditor.SceneManagement.StageUtility.IsGameObjectRenderedByCamera(renderer.gameObject, camera)) return false;
#endif
            return GeometryUtility.TestPlanesAABB(planes, renderer.bounds);
        }
        sealed class CameraSetupPass : ScriptableRenderPass
        {
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame) => frame.GetOrCreate<WaterFrameResources>().scheduled = true;
        }
        sealed class CopyPass { public TextureHandle source; public Material material; public MaterialPropertyBlock properties; }
        sealed class FoamDepthPass { public RendererListHandle renderers; }
        sealed class Draw
        {
            public Mesh mesh; public Matrix4x4 matrix; public Material material; public MaterialPropertyBlock properties;
            public TextureHandle reflection;
        }
        sealed class SurfacePass
        {
            public TextureHandle color, depth, foamDepth, foamBackDepth;
            public Camera camera;
            public readonly List<Draw> draws = new List<Draw>();
        }
        sealed class WaterPass : ScriptableRenderPass
        {
            readonly Material resourceMaterial;
            readonly WaterReflectionService reflections;
            public WaterPass(Material resourceMaterial, WaterReflectionService reflections)
            {
                this.resourceMaterial = resourceMaterial; this.reflections = reflections;
                requiresIntermediateTexture = true;
                ConfigureInput(ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Color);
            }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                if (!resourceMaterial) return;
                var cameraData = frame.Get<UniversalCameraData>();
                var camera = cameraData.camera;
                var sources = WaterRenderSources.Collect();
                var resources = frame.Get<UniversalResourceData>();
                var state = frame.GetOrCreate<WaterFrameResources>();
                var colorDesc = graph.GetTextureDesc(resources.activeColorTexture);
                var pixelGrid = state.pixelResolution.x > 0 && state.pixelResolution.y > 0
                    ? new Vector4(Mathf.Min(colorDesc.width, state.pixelResolution.x), Mathf.Min(colorDesc.height, state.pixelResolution.y), 0, 0)
                    : new Vector4(colorDesc.width, colorDesc.height, 0, 0);
                colorDesc.name = "Water / scene-linear pre-water color";
                colorDesc.msaaSamples = MSAASamples.None; colorDesc.bindTextureMS = false;
                colorDesc.depthBufferBits = DepthBits.None; colorDesc.clearBuffer = false;
                state.preWaterColor = graph.CreateTexture(colorDesc);
                using (var builder = graph.AddRasterRenderPass<CopyPass>(colorDesc.name, out var data))
                {
                    data.source = resources.activeColorTexture;
                    builder.UseTexture(data.source, AccessFlags.Read);
                    builder.SetRenderAttachment(state.preWaterColor, 0, AccessFlags.Write);
                    builder.SetRenderFunc((CopyPass d, RasterGraphContext ctx) => Blitter.BlitTexture(ctx.cmd, d.source, new Vector4(1,1,0,0), 0, false));
                }
                bool actualDepthAvailable = cameraData.cameraTargetDescriptor.msaaSamples == 1;
                state.visibleOpaqueDepth = resources.cameraDepthTexture;
                if (actualDepthAvailable)
                {
                    var desc = colorDesc; desc.name = "Water / actual opaque and alpha-tested raw depth";
                    desc.colorFormat = GraphicsFormat.R32_SFloat; desc.filterMode = FilterMode.Point;
                    state.visibleOpaqueDepth = graph.CreateTexture(desc);
                    using (var builder = graph.AddRasterRenderPass<CopyPass>(desc.name, out var data))
                    {
                        data.source = resources.activeDepthTexture; data.material = resourceMaterial;
                        data.properties = new MaterialPropertyBlock();
                        builder.UseTexture(data.source, AccessFlags.Read);
                        builder.SetRenderAttachment(state.visibleOpaqueDepth, 0, AccessFlags.Write);
                        builder.SetRenderFunc((CopyPass d, RasterGraphContext ctx) =>
                        {
                            RTHandle depth = d.source;
                            d.properties.SetTexture("_WaterDepthSource", depth.rt, RenderTextureSubElement.Depth);
                            DrawFullscreen(ctx, d.material, 0, d.properties);
                        });
                    }
                }
                // Foam needs the solid shore behind grass, not the blades that
                // write the visible opaque depth. Use the materials' DepthOnly
                // passes, deliberately omitted by our grass and leaf shaders.
                // Keep the actual depth above for refraction and visibility.
                TextureHandle foamDepth = default, foamBackDepth = default;
                if (actualDepthAvailable && sources.Exists(source => !source.profile || source.profile.foamWidth > 0 ||
                    (source.profile.intersectionWidth > 0 && source.profile.contactMaxDistance > 0)))
                {
                    var desc = graph.GetTextureDesc(resources.activeDepthTexture);
                    desc.name = "Water / solid shoreline depth without grass";
                    desc.msaaSamples = MSAASamples.None; desc.bindTextureMS = false;
                    desc.depthBufferBits = DepthBits.Depth32; desc.filterMode = FilterMode.Point; desc.clearBuffer = true;
                    foamDepth = graph.CreateTexture(desc);
                    using (var builder = graph.AddRasterRenderPass<FoamDepthPass>(desc.name, out var data))
                    {
                        var drawing = RenderingUtils.CreateDrawingSettings(new ShaderTagId("DepthOnly"),
                            frame.Get<UniversalRenderingData>(), cameraData, frame.Get<UniversalLightData>(), cameraData.defaultOpaqueSortFlags);
                        drawing.perObjectData = PerObjectData.None;
                        var parameters = new RendererListParams(frame.Get<UniversalRenderingData>().cullResults, drawing,
                            new FilteringSettings(RenderQueueRange.opaque, camera.cullingMask));
                        data.renderers = graph.CreateRendererList(parameters);
                        builder.UseRendererList(data.renderers);
                        builder.SetRenderAttachmentDepth(foamDepth, AccessFlags.ReadWrite);
                        builder.SetRenderFunc((FoamDepthPass d, RasterGraphContext ctx) => ctx.cmd.DrawRendererList(d.renderers));
                    }
                    // Capture solid exits as well as entrances. A suspended
                    // prop's back face is still in front of the water plane;
                    // its silhouette must not be mistaken for an intersection.
                    // Reuse DepthOnly so alpha clipping/deformation and the
                    // exclusion of grass remain identical to the front capture.
                    desc.name = "Water / solid back-face depth";
                    foamBackDepth = graph.CreateTexture(desc);
                    using (var builder = graph.AddRasterRenderPass<FoamDepthPass>(desc.name, out var data))
                    {
                        var drawing = RenderingUtils.CreateDrawingSettings(new ShaderTagId("DepthOnly"),
                            frame.Get<UniversalRenderingData>(), cameraData, frame.Get<UniversalLightData>(), cameraData.defaultOpaqueSortFlags);
                        drawing.perObjectData = PerObjectData.None;
                        var tags = new NativeArray<ShaderTagId>(1, Allocator.Temp);
                        var states = new NativeArray<RenderStateBlock>(1, Allocator.Temp);
                        tags[0] = ShaderTagId.none;
                        states[0] = new RenderStateBlock(RenderStateMask.Raster) { rasterState = new RasterState(CullMode.Front) };
                        var parameters = new RendererListParams(frame.Get<UniversalRenderingData>().cullResults, drawing,
                            new FilteringSettings(RenderQueueRange.opaque, camera.cullingMask))
                        { tagValues = tags, stateBlocks = states, isPassTagName = false };
                        // RenderGraph retains these arrays until execution.
                        // Allocator.Temp releases them at the end of the frame,
                        // matching URP's renderer-list state override lifetime.
                        data.renderers = graph.CreateRendererList(parameters);
                        builder.UseRendererList(data.renderers);
                        builder.SetRenderAttachmentDepth(foamBackDepth, AccessFlags.ReadWrite);
                        builder.SetRenderFunc((FoamDepthPass d, RasterGraphContext ctx) => ctx.cmd.DrawRendererList(d.renderers));
                    }
                }
                var coverageDesc = graph.GetTextureDesc(resources.activeColorTexture);
                coverageDesc.name = "Water / surface eye depth and coverage";
                coverageDesc.colorFormat = GraphicsFormat.R32G32_SFloat;
                coverageDesc.depthBufferBits = DepthBits.None; coverageDesc.filterMode = FilterMode.Point;
                coverageDesc.clearBuffer = true; coverageDesc.clearColor = Color.clear;
                state.waterCoverage = graph.CreateTexture(coverageDesc);
                using (var builder = graph.AddRasterRenderPass<SurfacePass>("Water / forward surfaces before transparent effects", out var data))
                {
                    data.draws.Clear(); data.camera = camera;
                    builder.UseAllGlobalTextures(true);
                    if (resources.mainShadowsTexture.IsValid()) builder.UseTexture(resources.mainShadowsTexture, AccessFlags.Read);
                    if (resources.additionalShadowsTexture.IsValid()) builder.UseTexture(resources.additionalShadowsTexture, AccessFlags.Read);
                    data.color = state.preWaterColor; data.depth = state.visibleOpaqueDepth; data.foamDepth = foamDepth; data.foamBackDepth = foamBackDepth;
                    builder.UseTexture(data.color, AccessFlags.Read); builder.UseTexture(data.depth, AccessFlags.Read);
                    if (foamDepth.IsValid()) builder.UseTexture(foamDepth, AccessFlags.Read);
                    if (foamBackDepth.IsValid()) builder.UseTexture(foamBackDepth, AccessFlags.Read);
                    builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                    builder.SetRenderAttachment(state.waterCoverage, 1, AccessFlags.Write);
                    builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.ReadWrite);
                    var planes = GeometryUtility.CalculateFrustumPlanes(camera);
                    foreach (var source in sources)
                    {
                        var capture = reflections != null ? reflections.For(camera, source) : null;
                        TextureHandle reflection = default;
                        if (capture != null)
                        {
                            // The request renders to a depth-backed target; only its distinct sampled color enters this graph.
                            reflection=graph.ImportTexture(capture.handle);
                            builder.UseTexture(reflection, AccessFlags.Read);
                        }
                        foreach (var renderer in source.renderers)
                        {
                            if (!IsVisible(renderer, camera, planes)) continue;
                            var filter = renderer.GetComponent<MeshFilter>();
                            if (!filter || !filter.sharedMesh || !renderer.sharedMaterial || !renderer.sharedMaterial.shader || renderer.sharedMaterial.shader.name != WaterProfile.ShaderName) continue;
                            var properties = new MaterialPropertyBlock(); renderer.GetPropertyBlock(properties);
                            if (source.profile) source.profile.ApplyTo(properties);
                            properties.SetVector("_WaterInputState", new Vector4(actualDepthAvailable ? 1 : 0, capture != null ? 1 : 0, SystemInfo.graphicsUVStartsAtTop ? 1 : 0, foamDepth.IsValid() ? 1 : 0));
                            properties.SetVector("_WaterCameraClock", new Vector4(Time.time, 0, 0, 0));
                            properties.SetVector("_WaterPixelGrid", pixelGrid);
                            if (capture != null) properties.SetMatrix("_WaterReflectionVP", capture.viewProjection);
                            var mesh = source.surface ? source.surface.GetRenderMesh(renderer) : filter.sharedMesh;
                            if (!mesh) continue;
                            data.draws.Add(new Draw { mesh = mesh, matrix = renderer.localToWorldMatrix, material = renderer.sharedMaterial, properties = properties, reflection = reflection });
                        }
                    }
                    builder.SetRenderFunc((SurfacePass d, RasterGraphContext ctx) =>
                    {
                        RTHandle color = d.color, depth = d.depth;
                        lastDrawCounts[d.camera] = d.draws.Count;
                        foreach (var draw in d.draws)
                        {
                            draw.properties.SetTexture("_WaterSceneColor", color.rt);
                            draw.properties.SetTexture("_WaterOpaqueDepth", depth.rt);
                            if (d.foamDepth.IsValid())
                            {
                                RTHandle solid = d.foamDepth;
                                draw.properties.SetTexture("_WaterFoamDepth", solid.rt, RenderTextureSubElement.Depth);
                                RTHandle back = d.foamBackDepth;
                                draw.properties.SetTexture("_WaterFoamBackDepth", back.rt, RenderTextureSubElement.Depth);
                            }
                            if (draw.reflection.IsValid()) { RTHandle reflection = draw.reflection; draw.properties.SetTexture("_WaterReflectionTexture", reflection.rt); }
                            ctx.cmd.DrawMesh(draw.mesh, draw.matrix, draw.material, 0, 0, draw.properties);
                        }
                    });
                }
            }
        }
        public static void DrawFullscreen(RasterGraphContext context, Material material, int pass, MaterialPropertyBlock properties)
        {
            properties.SetVector("_BlitScaleBias", new Vector4(1,1,0,0));
            context.cmd.DrawProcedural(Matrix4x4.identity, material, pass, MeshTopology.Triangles, 3, 1, properties);
        }
        /// <summary>Resolve water surface depth after foliage, leaving the opaque/bed input untouched.</summary>
        public static TextureHandle ResolveAtmosphereDepth(RenderGraph graph, ContextContainer frame, TextureHandle atmosphereDepth, TextureDesc desc, Material material)
        {
            if (!frame.Contains<WaterFrameResources>()) return atmosphereDepth;
            var coverage = frame.Get<WaterFrameResources>().waterCoverage;
            if (!coverage.IsValid() || !material) return atmosphereDepth;
            desc.name = "Water / resolved atmosphere visible depth"; desc.colorFormat = GraphicsFormat.R32G32_SFloat; desc.filterMode = FilterMode.Point;
            var result = graph.CreateTexture(desc);
            using (var builder = graph.AddRasterRenderPass<DepthResolve>(desc.name, out var data))
            {
                data.source = atmosphereDepth; data.coverage = coverage; data.material = material; data.properties = new MaterialPropertyBlock();
                builder.UseTexture(atmosphereDepth, AccessFlags.Read); builder.UseTexture(coverage, AccessFlags.Read);
                builder.SetRenderAttachment(result, 0, AccessFlags.Write);
                builder.SetRenderFunc((DepthResolve d, RasterGraphContext ctx) =>
                {
                    RTHandle source = d.source, water = d.coverage;
                    d.properties.SetTexture("_BlitTexture", source.rt); d.properties.SetTexture("_WaterCoverage", water.rt);
                    DrawFullscreen(ctx, d.material, 1, d.properties);
                });
            }
            return result;
        }
        sealed class DepthResolve { public TextureHandle source, coverage; public Material material; public MaterialPropertyBlock properties; }
    }
    internal sealed class WaterRenderSource
    {
        public Object owner; public WaterSurface surface; public WaterProfile profile; public float level; public IReadOnlyList<MeshRenderer> renderers;
    }
    internal static class WaterRenderSources
    {
        public static List<WaterRenderSource> Collect()
        {
            var result = new List<WaterRenderSource>();
            foreach (var surface in WaterSurface.ActiveSurfaces)
                if (surface && surface.isActiveAndEnabled && surface.IsValid) result.Add(new WaterRenderSource { owner = surface, surface = surface, profile = surface.profile, level = surface.WorldLevel, renderers = surface.surfaceRenderers ?? System.Array.Empty<MeshRenderer>() });
            return result;
        }
    }
}
