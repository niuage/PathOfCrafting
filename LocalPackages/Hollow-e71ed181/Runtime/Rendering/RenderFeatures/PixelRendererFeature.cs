using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.Experimental.Rendering;
using PixelDemo.Atmosphere;
using TerrainAuthoring.WaterRendering;
using PixelDemo.Rendering;

[UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public class PixelRendererFeature : ScriptableRendererFeature
{
    [System.Serializable]
    public class PixelSettings
    {
        [Header("Internal Resolution")]
        [Min(1)] public int width = 640;
        [Min(1)] public int height = 360;

        [Header("Materials")]
        [Tooltip("Hidden/OutlineShader material (Pass 2).")]
        public Material outlineMaterial;
        [Tooltip("Hidden/CompositeShader material (Pass 3).")]
        public Material compositeMaterial;
        [Tooltip("Hidden/SharpUpscale material (Pass 4).")]
        public Material upscaleMaterial;
        [Tooltip("Optional showcase atmosphere shader. No provider means no additional passes.")]
        public Material atmosphereMaterial;

        [Header("Volume Lights")]
        [Tooltip("Draw Pixel Art/Volume Light materials, including mesh particles, before pixel outlines. Requires depth and normals.")]
        public bool volumeLights = true;

        [Header("Outline - Adaptive Colors")]
        [Tooltip("Draw opaque outlines before transparent objects so fog, clouds and particles cover them with their own opacity.")]
        public bool outlineBeforeTransparents;
        internal bool UseEarlyOutlines => outlineBeforeTransparents && outlineMaterial && compositeMaterial;

        [Range(0, 1)] public float lineDarken = 0.4f;
        [Range(0, 1)] public float creaseBrighten = 0.3f;

        [Header("Outline - Silhouette")]
        [Range(0, 1)] public float lineAlpha = 1.0f;

        [Header("Outline - Crease Opacity")]
        [Range(0, 1)] public float creaseAlpha = 1.0f;

        [Header("Outline - Sampling")]
        [Range(0.5f, 4f)] public float kernelRadius = 1.0f;

        [Header("Outline - Silhouette Detection")]
        [Range(0, 1)] public float zDeltaCutoff = 0.25f;
        [Range(0, 1)] public float angleZCutoff = 0.50f;
        [Range(0, 4)] public float angleZScale = 2.0f;

        [Header("Outline - Crease")]
        [Range(0, 2)] public float normalSmoothLow = 0.2f;
        [Range(0, 2)] public float normalSmoothHigh = 0.8f;

        public void Validate()
        {
            int limit = Mathf.Max(1, SystemInfo.maxTextureSize);
            width = Mathf.Clamp(width, 1, limit);
            height = Mathf.Clamp(height, 1, limit);
        }
    }

    private void OnValidate()
    {
        if (settings == null) settings = new PixelSettings();
        settings.Validate();
    }

    public PixelSettings settings = new PixelSettings();
    private PixelRenderPass _pixelPass;
    private PixelRenderPass _waterOpaquePass;
    private PixelLightPass _lightPass;

    public override void Create()
    {
        if (settings == null) settings = new PixelSettings();

        _pixelPass?.DisposeResources();
        _waterOpaquePass?.DisposeResources();
        _lightPass?.Dispose();
        _waterOpaquePass = new PixelRenderPass(settings, true)
        {
            renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingTransparents - 1)
        };
        _pixelPass = new PixelRenderPass(settings)
        {
            renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing
        };
        _lightPass = new PixelLightPass();
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (settings == null) Create();
        settings.Validate();
        var camera = renderingData.cameraData.camera;
        // Reflection requests get opaque outlines in their own camera space, scene-linear,
        // with no post grade, atmosphere or main-camera pan correction.
        if (WaterReflectionServiceCamera(camera))
        {
            _waterOpaquePass.Prepare(true);
            renderer.EnqueuePass(_waterOpaquePass);
            return;
        }
        if (renderingData.cameraData.cameraType == CameraType.Game || renderingData.cameraData.cameraType == CameraType.SceneView)
        {
            if (settings.volumeLights && renderingData.cameraData.renderType == CameraRenderType.Base)
                renderer.EnqueuePass(_lightPass);
            if (settings.UseEarlyOutlines || WaterRendererFeature.HasVisibleWater(camera))
            {
                _waterOpaquePass.Prepare(true);
                renderer.EnqueuePass(_waterOpaquePass);
            }
            var controller = renderingData.cameraData.camera.GetComponentInParent<IsometricCameraController>();
            if (controller != null && controller.isActiveAndEnabled)
                controller.ApplyPixelSnap(settings.width, settings.height);
            _pixelPass.Prepare(PixelAtmosphere.ForCamera(renderingData.cameraData.camera) != null);
            renderer.EnqueuePass(_pixelPass);
        }
    }

    static bool WaterReflectionServiceCamera(Camera camera) => camera != null && camera.GetComponent<WaterReflectionCamera>() != null;

    protected override void Dispose(bool disposing)
    {
        _pixelPass?.DisposeResources();
        _waterOpaquePass?.DisposeResources();
        _lightPass?.Dispose();
    }

    private class PixelRenderPass : ScriptableRenderPass
    {
        private PixelSettings _settings;
        readonly bool earlyWater;
        Material waterDepthMaterial;
        Material waterFoliageMaterial;
        readonly PixelAtmosphereGraph atmosphereGraph = new();
#if UNITY_EDITOR
        Material sceneViewAtmosphere;
#endif
        public void DisposeResources()
        {
            atmosphereGraph.Dispose();
            CoreUtils.Destroy(waterDepthMaterial); waterDepthMaterial = null;
            CoreUtils.Destroy(waterFoliageMaterial); waterFoliageMaterial = null;
#if UNITY_EDITOR
            CoreUtils.Destroy(sceneViewAtmosphere); sceneViewAtmosphere = null;
#endif
        }

        public PixelRenderPass(PixelSettings settings, bool earlyWater = false)
        {
            _settings = settings;
            this.earlyWater = earlyWater;
            requiresIntermediateTexture = true;

            Prepare();
        }

        public void Prepare(bool atmosphere = false)
        {
            // Color comes from the active graph texture, not URP's extra opaque-color copy.
            // Atmosphere also needs the prepass depth that excludes grass and leaf cards.
            // A depth-only request can instead copy opaque color-pass depth, including those cards.
            ConfigureInput(atmosphere || (_settings.outlineMaterial != null && _settings.compositeMaterial != null)
                ? ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Normal
                : ScriptableRenderPassInput.None);
        }

        private static class ShaderIds
        {
            public static readonly int AngleZCutoff = Shader.PropertyToID("_AngleZCutoff");
            public static readonly int AngleZScale = Shader.PropertyToID("_AngleZScale");
            public static readonly int CreaseAlpha = Shader.PropertyToID("_CreaseAlpha");
            public static readonly int CreaseBrighten = Shader.PropertyToID("_CreaseBrighten");
            public static readonly int KernelRadius = Shader.PropertyToID("_KernelRadius");
            public static readonly int LineAlpha = Shader.PropertyToID("_LineAlpha");
            public static readonly int LineDarken = Shader.PropertyToID("_LineDarken");
            public static readonly int NormalSmoothHigh = Shader.PropertyToID("_NormalSmoothHigh");
            public static readonly int NormalSmoothLow = Shader.PropertyToID("_NormalSmoothLow");
            public static readonly int OutlineTexture = Shader.PropertyToID("_OutlineTexture");
            public static readonly int PixelPanOffset = Shader.PropertyToID("_PixelPanOffset");
            public static readonly int ZDeltaCutoff = Shader.PropertyToID("_ZDeltaCutoff");
        }

        private class PassData
        {
            public TextureHandle source;
            public TextureHandle destination;
            public Material material;
            public Vector4 panOffset;
            public TextureHandle foliage;
            public MaterialPropertyBlock properties;
            public bool bilinear;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var cameraWater = frameData.GetOrCreate<WaterFrameResources>();
            if (earlyWater && !_settings.UseEarlyOutlines && !cameraWater.scheduled && !WaterReflectionServiceCamera(frameData.Get<UniversalCameraData>().camera)) return;
            if (earlyWater) cameraWater.pixelResolution = new Vector2Int(_settings.width, _settings.height);
            UniversalResourceData resourceData = frameData.Get<UniversalResourceData>();
            TextureHandle cameraTarget = resourceData.activeColorTexture;

            if (!cameraTarget.IsValid()) return;

            UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();

            // Texture and Descriptor Creation

            // Keep the low-resolution texture bilinear for Sharp Upscale. The downsample
            // itself uses point sampling when outlines need matching color/depth visibility.
            TextureDesc lowResDesc = new TextureDesc(_settings.width, _settings.height)
            {
                colorFormat = cameraData.cameraTargetDescriptor.graphicsFormat,
                depthBufferBits = DepthBits.None,
                useMipMap = false,
                filterMode = FilterMode.Bilinear,
                name = "_LowResColor"
            };
            TextureHandle lowResColor = renderGraph.CreateTexture(lowResDesc);

            // Low resolution outline mask. Point filter and R8G8B8A8_UNorm are required for crisp pixel art.
            TextureDesc lowResPointDesc = lowResDesc;
            lowResPointDesc.filterMode = FilterMode.Point;
            lowResPointDesc.colorFormat = earlyWater ? GraphicsFormat.R16G16B16A16_SFloat : GraphicsFormat.R8G8B8A8_UNorm;
            lowResPointDesc.name = "_LowResOutline";
            TextureHandle lowResOutline = renderGraph.CreateTexture(lowResPointDesc);

            // Composite of the low resolution color and outline.
            lowResDesc.name = "_LowResComposite";
            TextureHandle lowResComposite = renderGraph.CreateTexture(lowResDesc);

            var waterState = frameData.GetOrCreate<WaterFrameResources>();
            bool outlinedEarlier = !earlyWater && waterState.outlinedOpaque;
            bool hasOutline = !outlinedEarlier && _settings.outlineMaterial != null && _settings.compositeMaterial != null;
            var atmosphere = PixelAtmosphere.ForCamera(cameraData.camera);
            Material atmosphereMaterial = _settings.atmosphereMaterial;
#if UNITY_EDITOR
            // Scene View uses the default renderer, not the game camera's explicit renderer index.
            if (atmosphere != null && atmosphereMaterial == null && cameraData.cameraType == CameraType.SceneView)
            {
                if (sceneViewAtmosphere == null)
                {
                    var shader = Shader.Find("Hidden/PixelDemo/Atmosphere");
                    if (shader != null && shader.isSupported) sceneViewAtmosphere = CoreUtils.CreateEngineMaterial(shader);
                }
                atmosphereMaterial = sceneViewAtmosphere;
            }
#endif
            if (earlyWater && atmosphereMaterial == null)
            {
                if (waterFoliageMaterial == null)
                {
                    var shader = Shader.Find("Hidden/PixelDemo/Atmosphere");
                    if (shader != null && shader.isSupported) waterFoliageMaterial = CoreUtils.CreateEngineMaterial(shader);
                }
                atmosphereMaterial = waterFoliageMaterial;
            }
            TextureHandle foliage = default;
            if ((earlyWater || atmosphere != null) && atmosphereMaterial != null && cameraData.renderType == CameraRenderType.Base)
                {
                TextureHandle actual = earlyWater && cameraData.cameraTargetDescriptor.msaaSamples == 1
                    ? resourceData.activeDepthTexture
                    : outlinedEarlier ? waterState.visibleOpaqueDepth : default;
                foliage = PixelAtmosphereGraph.PrepareDepth(renderGraph, frameData, atmosphereMaterial, _settings.width, _settings.height,
                    actual, earlyWater && actual.IsValid());
            }

            // Downsample directly: the final upscale writes cameraTarget in a later pass,
            // so no pass reads and writes the same texture and no full-resolution copy is needed.
            using (var builder = renderGraph.AddRasterRenderPass<PassData>("Downsample_Color", out var passData))
            {
                passData.source = cameraTarget;
                passData.destination = lowResColor;
                passData.bilinear = !hasOutline && !outlinedEarlier;

                builder.UseTexture(passData.source, AccessFlags.Read);
                builder.SetRenderAttachment(passData.destination, 0, AccessFlags.Write);

                builder.SetRenderFunc((PassData data, RasterGraphContext context) =>
                {
                    // Depth and normals use point sampling at these same pixel centers.
                    // Filtering color across a silhouette pulls ground into the object/line.
                    Blitter.BlitTexture(context.cmd, data.source, new Vector4(1, 1, 0, 0), 0, data.bilinear);
                });
            }

            // Pass 2: Generate outline at internal resolution.
            if (hasOutline)
            {
                var outlineProperties = new MaterialPropertyBlock();
                // Constants belong to this camera draw, never to a shared material.
                outlineProperties.SetFloat(ShaderIds.LineDarken, _settings.lineDarken);
                outlineProperties.SetFloat(ShaderIds.CreaseBrighten, _settings.creaseBrighten * (atmosphere != null ? Mathf.Lerp(1, .5f, atmosphere.NightBlend) : 1));

                // Apply opacities and overlays.
                outlineProperties.SetFloat(ShaderIds.LineAlpha, _settings.lineAlpha);
                outlineProperties.SetFloat(ShaderIds.CreaseAlpha, _settings.creaseAlpha);

                // Apply silhouette and sampling parameters.
                outlineProperties.SetFloat(ShaderIds.KernelRadius, _settings.kernelRadius);
                outlineProperties.SetFloat(ShaderIds.ZDeltaCutoff, _settings.zDeltaCutoff);
                outlineProperties.SetFloat(ShaderIds.AngleZCutoff, _settings.angleZCutoff);
                outlineProperties.SetFloat(ShaderIds.AngleZScale, _settings.angleZScale);

                // Apply crease detection parameters.
                outlineProperties.SetFloat(ShaderIds.NormalSmoothLow, _settings.normalSmoothLow);
                outlineProperties.SetFloat(ShaderIds.NormalSmoothHigh, _settings.normalSmoothHigh);

                using (var builder = renderGraph.AddRasterRenderPass<PassData>("Outline_LowRes", out var passData))
                {
                    passData.source = lowResColor;
                    passData.destination = lowResOutline;
                    passData.material = _settings.outlineMaterial;
                    passData.properties = outlineProperties;
                    passData.foliage = foliage;
                    passData.properties.SetFloat("_AtmosphereCoverageEnabled", foliage.IsValid() ? 1 : 0);
                    if (foliage.IsValid()) builder.UseTexture(foliage, AccessFlags.Read);

                    builder.UseTexture(passData.source, AccessFlags.Read);
                    builder.UseTexture(resourceData.cameraDepthTexture, AccessFlags.Read);
                    builder.UseTexture(resourceData.cameraNormalsTexture, AccessFlags.Read);
                    builder.SetRenderAttachment(passData.destination, 0, AccessFlags.Write);

                    // Expose the outline texture globally for the Composite shader.
                    builder.SetGlobalTextureAfterPass(passData.destination, ShaderIds.OutlineTexture);

                    // Prevent Unity from culling this pass.
                    builder.AllowPassCulling(false);

                    builder.SetRenderFunc((PassData data, RasterGraphContext context) =>
                    {
                        if (data.foliage.IsValid())
                        {
                            RTHandle coverage = data.foliage;
                            data.properties.SetTexture("_AtmosphereDepth", coverage.rt);
                        }
                        PixelAtmosphereGraph.DrawFullscreen(context, data.source, data.material, 0, data.properties);
                    });
                }

                // Pass 3: Composite the outline over the color.

                using (var builder = renderGraph.AddRasterRenderPass<PassData>("Composite_Outline", out var compositeData))
                {
                    compositeData.source = lowResColor;
                    compositeData.material = _settings.compositeMaterial;
                    builder.UseTexture(lowResColor, AccessFlags.Read);
                    builder.UseTexture(lowResOutline, AccessFlags.Read);
                    builder.UseGlobalTexture(ShaderIds.OutlineTexture);
                    builder.SetRenderAttachment(lowResComposite, 0, AccessFlags.Write);
                    builder.SetRenderFunc((PassData data, RasterGraphContext context) =>
                        Blitter.BlitTexture(context.cmd, data.source, new Vector4(1, 1, 0, 0), data.material, 0));
                }
            }
            else
            {
                // Fallback to bypass outline if materials are missing.
                using (var builder = renderGraph.AddRasterRenderPass<PassData>("Composite_Fallback", out var passData))
                {
                    passData.source = lowResColor;
                    passData.destination = lowResComposite;

                    builder.UseTexture(passData.source, AccessFlags.Read);
                    builder.SetRenderAttachment(passData.destination, 0, AccessFlags.Write);

                    builder.SetRenderFunc((PassData data, RasterGraphContext context) =>
                    {
                        Blitter.BlitTexture(context.cmd, data.source, new Vector4(1, 1, 0, 0), 0, false);
                    });
                }
            }

            if (earlyWater)
            {
                // Opaque outlines are authored at pixel resolution, then copied back to
                // the matching full-resolution camera color/depth geometry stage.
                // Water and native particles therefore receive hardware-correct occlusion.
                using (var builder = renderGraph.AddRasterRenderPass<PassData>("Water pixel / scene-linear outlined opaque", out var data))
                {
                    data.source = lowResComposite;
                    builder.UseTexture(data.source, AccessFlags.Read);
                    builder.SetRenderAttachment(cameraTarget, 0, AccessFlags.Write);
                    builder.SetRenderFunc((PassData pass, RasterGraphContext context) =>
                        Blitter.BlitTexture(context.cmd, pass.source, new Vector4(1,1,0,0), 0, false));
                }
                waterState.outlinedOpaque = true;
                return;
            }

            TextureHandle finalColor = lowResComposite;
            if (atmosphere != null && foliage.IsValid())
            {
                if (waterState.waterCoverage.IsValid())
                {
                    if (waterDepthMaterial == null)
                    {
                        var shader = Resources.Load<Shader>("TerrainAuthoring/Water/WaterResources");
                        if (shader) waterDepthMaterial = CoreUtils.CreateEngineMaterial(shader);
                    }
                    foliage = WaterRendererFeature.ResolveAtmosphereDepth(renderGraph, frameData, foliage, lowResDesc, waterDepthMaterial);
                }
                finalColor = atmosphereGraph.AddRays(renderGraph, frameData, atmosphere, atmosphereMaterial, finalColor, foliage, lowResDesc);
                finalColor = atmosphereGraph.AddRain(renderGraph, cameraData.camera, atmosphere, atmosphereMaterial,
                    finalColor, foliage, waterState.waterCoverage, lowResDesc);
                finalColor = atmosphereGraph.AddNight(renderGraph, atmosphere, atmosphereMaterial, finalColor, lowResDesc);
            }

#if UNITY_EDITOR
            if (foliage.IsValid() && PixelAtmosphereGraph.CoverageProbeMaterial != null)
                finalColor = PixelAtmosphereGraph.AddCoverageProbe(renderGraph, foliage, lowResDesc);
#endif
            // Pass 4: Upscale to full resolution.
            using (var builder = renderGraph.AddRasterRenderPass<PassData>("Upsample_Sharp", out var passData))
            {
                passData.source = finalColor;
                passData.destination = cameraTarget;
                passData.material = _settings.upscaleMaterial;
                var controller = cameraData.camera.GetComponentInParent<IsometricCameraController>();
                Vector2 offset = controller != null && controller.isActiveAndEnabled ? controller.PixelPanOffset : Vector2.zero;
                passData.panOffset = new Vector4(offset.x,offset.y,0,0);
                builder.AllowGlobalStateModification(true);

                builder.UseTexture(passData.source, AccessFlags.Read);
                builder.SetRenderAttachment(passData.destination, 0, AccessFlags.Write);

                builder.SetRenderFunc((PassData data, RasterGraphContext context) =>
                {
                    context.cmd.SetGlobalVector(ShaderIds.PixelPanOffset, data.panOffset);
                    if (data.material != null)
                        Blitter.BlitTexture(context.cmd, data.source, new Vector4(1, 1, 0, 0), data.material, 0);
                    else
                        Blitter.BlitTexture(context.cmd, data.source, new Vector4(1, 1, 0, 0), 0, false);
                    context.cmd.SetGlobalVector(ShaderIds.PixelPanOffset, Vector4.zero);
                });
            }
        }
    }
}
