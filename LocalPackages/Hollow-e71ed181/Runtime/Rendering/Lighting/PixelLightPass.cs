using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.Universal.Internal;

namespace PixelDemo.Rendering
{
    // Draw bounded volumes before water, transparents, outlines and the final pixel upscale.
    // No Unity Light components, per-light shadow maps, or fullscreen loop over lights.
    internal sealed class PixelLightPass : ScriptableRenderPass, System.IDisposable
    {
        static readonly int VisibleDepth = Shader.PropertyToID("_PixelLightVisibleDepth");
        static readonly int FoliageNormals = Shader.PropertyToID("_PixelLightFoliageNormals");
        readonly CopyDepthPass copyDepth;
        sealed class DrawData { public RendererListHandle renderers; public TextureHandle visibleDepth, foliageNormals; public bool depthAttachment; }
        sealed class ReceiverData { public RendererListHandle renderers; }

        public PixelLightPass()
        {
            renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingTransparents - 2);
            ConfigureInput(ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Normal);
            requiresIntermediateTexture = true;
            var resources = GraphicsSettings.GetRenderPipelineSettings<UniversalRendererResources>();
            copyDepth = new CopyDepthPass(renderPassEvent, resources.copyDepthPS, customPassName: "Pixel lights / visible opaque depth");
        }

        public void Dispose() => copyDepth.Dispose();

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
        {
            var resources = frame.Get<UniversalResourceData>();
            // The normal prepass deliberately excludes grass/leaf cards to preserve
            // their outline treatment. Resolve the real opaque depth separately,
            // including alpha-tested and instanced foliage, without replacing it.
            var visibleDepth = resources.activeDepthTexture;
            bool depthAttachment = graph.GetTextureDesc(visibleDepth).msaaSamples == MSAASamples.None;
            if (!depthAttachment)
            {
                var descriptor = graph.GetTextureDesc(resources.activeColorTexture);
                descriptor.name = "Pixel lights / visible opaque depth";
                descriptor.depthBufferBits = DepthBits.None;
                descriptor.colorFormat = GraphicsFormat.R32_SFloat;
                descriptor.msaaSamples = MSAASamples.None;
                descriptor.bindTextureMS = false;
                descriptor.filterMode = FilterMode.Point;
                descriptor.clearBuffer = false;
                visibleDepth = graph.CreateTexture(descriptor);
                copyDepth.Render(graph, frame, visibleDepth, resources.activeDepthTexture, false, descriptor.name);
            }
            var foliageNormals = DrawFoliageNormals(graph, frame);
            Draw(graph, frame, visibleDepth, foliageNormals, depthAttachment, "PixelVolumeLight", "Pixel lights / surfaces");
            Draw(graph, frame, visibleDepth, foliageNormals, depthAttachment, "PixelVolumeHalo", "Pixel lights / halos");
        }

        static TextureHandle DrawFoliageNormals(RenderGraph graph, ContextContainer frame)
        {
            var camera = frame.Get<UniversalCameraData>();
            var resources = frame.Get<UniversalResourceData>();
            var descriptor = graph.GetTextureDesc(resources.activeColorTexture);
            descriptor.name = "Pixel lights / foliage receiver normals";
            descriptor.depthBufferBits = DepthBits.None;
            descriptor.colorFormat = GraphicsFormat.R16G16B16A16_SFloat;
            descriptor.msaaSamples = graph.GetTextureDesc(resources.activeDepthTexture).msaaSamples;
            descriptor.bindTextureMS = false;
            descriptor.filterMode = FilterMode.Point;
            descriptor.clearBuffer = true;
            descriptor.clearColor = Color.clear;
            var normals = graph.CreateTexture(descriptor);
            var drawing = RenderingUtils.CreateDrawingSettings(new ShaderTagId("PixelLightReceiver"),
                frame.Get<UniversalRenderingData>(), camera, frame.Get<UniversalLightData>(), camera.defaultOpaqueSortFlags);
            drawing.perObjectData = PerObjectData.None;
            drawing.enableInstancing = true;
            var parameters = new RendererListParams(frame.Get<UniversalRenderingData>().cullResults, drawing,
                new FilteringSettings(RenderQueueRange.opaque, camera.camera.cullingMask));
            using var builder = graph.AddRasterRenderPass<ReceiverData>(descriptor.name, out var data);
            data.renderers = graph.CreateRendererList(parameters);
            builder.UseRendererList(data.renderers);
            builder.AllowPassCulling(false);
            builder.SetRenderAttachment(normals, 0, AccessFlags.Write);
            // Equal depth in each receiver shader selects only visible cutout samples.
            // The original depth and normals used by outlines are never written here.
            builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.Read);
            builder.SetRenderFunc((ReceiverData d, RasterGraphContext context) => context.cmd.DrawRendererList(d.renderers));
            return normals;
        }

        static void Draw(RenderGraph graph, ContextContainer frame, TextureHandle visibleDepth, TextureHandle foliageNormals, bool depthAttachment, string tag, string label)
        {
            var camera = frame.Get<UniversalCameraData>();
            var resources = frame.Get<UniversalResourceData>();
            var drawing = RenderingUtils.CreateDrawingSettings(new ShaderTagId(tag),
                frame.Get<UniversalRenderingData>(), camera, frame.Get<UniversalLightData>(), SortingCriteria.CommonTransparent);
            drawing.perObjectData = PerObjectData.None;
            // Dynamic batching loses the per-volume object transform used to find its center.
            drawing.enableInstancing = true;
            var parameters = new RendererListParams(frame.Get<UniversalRenderingData>().cullResults, drawing,
                new FilteringSettings(RenderQueueRange.transparent, camera.camera.cullingMask));
            using var builder = graph.AddRasterRenderPass<DrawData>(label, out var data);
            data.renderers = graph.CreateRendererList(parameters);
            data.visibleDepth = visibleDepth;
            data.depthAttachment = depthAttachment;
            data.foliageNormals = foliageNormals;
            builder.UseRendererList(data.renderers);
            builder.UseTexture(visibleDepth, AccessFlags.Read);
            builder.UseTexture(foliageNormals, AccessFlags.Read);
            builder.UseTexture(resources.cameraDepthTexture, AccessFlags.Read);
            builder.UseTexture(resources.cameraNormalsTexture, AccessFlags.Read);
            builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
            builder.AllowGlobalStateModification(true);
            builder.SetRenderFunc((DrawData d, RasterGraphContext context) =>
            {
                context.cmd.SetGlobalTexture(VisibleDepth, d.visibleDepth, d.depthAttachment ? RenderTextureSubElement.Depth : RenderTextureSubElement.Color);
                context.cmd.SetGlobalTexture(FoliageNormals, d.foliageNormals);
                context.cmd.DrawRendererList(d.renderers);
            });
        }
    }
}
