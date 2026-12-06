using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace Hollow
{
    public sealed class HollowDepthFeature : ScriptableRendererFeature
    {
        [SerializeField] Shader depthShader;
        Material material;
        DepthPass pass;

        public override void Create()
        {
            CoreUtils.Destroy(material);
            material = depthShader ? CoreUtils.CreateEngineMaterial(depthShader) : null;
            pass = new DepthPass(material);
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData data)
        {
            var camera = data.cameraData.camera;
            if (material && camera.cameraType == CameraType.Game &&
                camera.TryGetComponent<HollowOrbitCamera>(out var orbit) && orbit.isActiveAndEnabled && orbit.HasDepthEffects)
                renderer.EnqueuePass(pass);
        }

        protected override void Dispose(bool disposing) => CoreUtils.Destroy(material);

        sealed class DepthPass : ScriptableRenderPass
        {
            readonly Material material;
            readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
            static readonly int Settings = Shader.PropertyToID("_FocusSettings");
            static readonly int HazeTint = Shader.PropertyToID("_HazeTint");

            public DepthPass(Material material)
            {
                this.material = material;
                // Early outlines are already in the color buffer. Clouds and local mist composite later.
                renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
                requiresIntermediateTexture = true;
                ConfigureInput(ScriptableRenderPassInput.Depth);
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                var resources = frame.Get<UniversalResourceData>();
                var camera = frame.Get<UniversalCameraData>().camera;
                var orbit = camera.GetComponent<HollowOrbitCamera>();
                properties.SetVector(Settings, orbit.DepthSettings(camera));
                properties.SetVector(HazeTint, orbit.HazeTint);

                var source = resources.activeColorTexture;
                var descriptor = graph.GetTextureDesc(source);
                descriptor.name = "Hollow focused color";
                descriptor.clearBuffer = false;
                var destination = graph.CreateTexture(descriptor);
                var blit = new RenderGraphUtils.BlitMaterialParameters(source, destination, material, 0)
                    { propertyBlock = properties };
                using (var builder = graph.AddBlitPass(blit, "Hollow depth blur and haze", returnBuilder: true))
                    builder.UseTexture(resources.cameraDepthTexture);
                resources.cameraColor = destination;
            }
        }
    }
}
