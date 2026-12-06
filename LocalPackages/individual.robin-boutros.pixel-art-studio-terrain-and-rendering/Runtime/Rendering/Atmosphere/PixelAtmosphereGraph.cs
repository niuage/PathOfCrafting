using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace PixelDemo.Atmosphere
{
    // Every TextureHandle lives only in this camera's graph. Every draw owns its property block.
    public sealed class PixelAtmosphereGraph : System.IDisposable
    {
        public static readonly ProfilingSampler RayProfile = new("Pixel atmosphere / rays");
#if UNITY_EDITOR
        public static Material CoverageProbeMaterial;
        public static TextureHandle AddCoverageProbe(RenderGraph graph, TextureHandle depth, TextureDesc descriptor)
        {
            descriptor.name = "Atmosphere / editor coverage probe";
            var output = graph.CreateTexture(descriptor);
            using (var builder = graph.AddRasterRenderPass<FullscreenPass>(descriptor.name, out var pass))
            {
                pass.source = depth; pass.material = CoverageProbeMaterial; pass.properties = new MaterialPropertyBlock();
                builder.UseTexture(depth, AccessFlags.Read); builder.SetRenderAttachment(output, 0, AccessFlags.Write);
                builder.SetRenderFunc((FullscreenPass data, RasterGraphContext context) => DrawFullscreen(context, data.source, data.material, 0, data.properties));
            }
            return output;
        }
#endif
        readonly System.Collections.Generic.Dictionary<Texture, RTHandle> importedTextures = new();
        public void Dispose()
        {
            foreach (var wrapper in importedTextures.Values) wrapper.Release();
            importedTextures.Clear();
        }
        TextureHandle Import(RenderGraph graph, Texture texture)
        {
            if (!importedTextures.TryGetValue(texture, out var wrapper))
            { wrapper = RTHandles.Alloc(texture); importedTextures.Add(texture, wrapper); }
            return graph.ImportTexture(wrapper);
        }
        sealed class LeafPass { public RendererListHandle renderers; }
        sealed class FullscreenPass
        {
            public TextureHandle source, leaves, depth, shadows, mask, actualDepth;
            public bool actualIsAttachment;
            public int instances;
            public Material material;
            public MaterialPropertyBlock properties;
        }
        public static void DrawFullscreen(RasterGraphContext context, TextureHandle source, Material material, int pass, MaterialPropertyBlock properties)
        {
            RTHandle texture = source;
            properties.SetTexture("_BlitTexture", texture.rt);
            properties.SetVector("_BlitScaleBias", new Vector4(1, 1, 0, 0));
            properties.SetVector("_BlitTexture_TexelSize", new Vector4(1f / texture.rt.width, 1f / texture.rt.height, texture.rt.width, texture.rt.height));
            context.cmd.DrawProcedural(Matrix4x4.identity, material, pass, MeshTopology.Triangles, 3, 1, properties);
        }
        public TextureHandle AddNight(RenderGraph graph, PixelAtmosphere atmosphere, Material material, TextureHandle color, TextureDesc descriptor)
        {
            if (!atmosphere.nightFinish || atmosphere.NightBlend <= .001f) return color;
            var properties = new MaterialPropertyBlock();
            var settings = atmosphere.atmosphereNightSettings;
            float grainRate = settings != null ? Mathf.Clamp(settings.nightGrainRate, 0, 60) : 24;
            int grainSize = settings != null ? Mathf.Clamp(settings.nightGrainSize, 1, 4) : 1;
            properties.SetVector("_AtmoNightSettings", new Vector4(atmosphere.NightBlend, Mathf.Clamp01(atmosphere.nightGrain), Mathf.Floor(atmosphere.AnimationTime * grainRate), Mathf.Clamp01(atmosphere.nightVignette)));
            properties.SetVector("_AtmoNightGrain", new Vector4(grainSize, 0, 0, 0));
            descriptor.name = "Atmosphere / moonlit pixel finish";
            var output = graph.CreateTexture(descriptor);
            using (var builder = graph.AddRasterRenderPass<FullscreenPass>(descriptor.name, out var pass))
            {
                pass.source = color; pass.material = material; pass.properties = properties;
                builder.UseTexture(color, AccessFlags.Read); builder.SetRenderAttachment(output, 0, AccessFlags.Write);
                builder.SetRenderFunc((FullscreenPass data, RasterGraphContext context) => DrawFullscreen(context, data.source, data.material, 2, data.properties));
            }
            return output;
        }
        // Absolute camera coordinates avoid per-frame integration drift and keep
        // separate cameras, teleports and rain toggles independent of one another.
        public static Vector2 RainCameraOffset(Camera camera, int pixelHeight)
        {
            if (camera == null) return Vector2.zero;
            float pixelsPerUnit = pixelHeight * .5f * Mathf.Abs(camera.projectionMatrix.m11)
                / (camera.orthographic ? 1 : 20);
            var position = camera.transform.position;
            return new Vector2(Vector3.Dot(position, camera.transform.right),
                Vector3.Dot(position, camera.transform.up)) * pixelsPerUnit;
        }
        public TextureHandle AddRain(RenderGraph graph, Camera camera, PixelAtmosphere atmosphere, Material material,
            TextureHandle color, TextureHandle depth, TextureHandle water, TextureDesc descriptor)
        {
            if (!atmosphere.rain || atmosphere.rainIntensity <= 0) return color;
            if (camera != null && camera.cameraType == CameraType.SceneView && !atmosphere.showRainInSceneView) return color;
            var streaks = atmosphere.rainStreakTexture != null ? atmosphere.rainStreakTexture : Texture2D.blackTexture;
            var texture = Import(graph, streaks);
            var properties = new MaterialPropertyBlock();
            properties.SetTexture("_AtmoRainTexture", streaks);
            properties.SetVector("_AtmoRainTexture_TexelSize", new Vector4(1f / streaks.width, 1f / streaks.height, streaks.width, streaks.height));
            var cameraOffset = RainCameraOffset(camera, descriptor.height);
            properties.SetVector("_AtmoRainCameraOffset", new Vector4(cameraOffset.x, cameraOffset.y, 0, 0));
            properties.SetVector("_AtmoRainSettings", new Vector4(Mathf.Floor(atmosphere.AnimationTime * 12), atmosphere.rainIntensity, atmosphere.NightBlend, atmosphere.rainStreakTexture != null ? 0 : 1));
            var settings = atmosphere.atmosphereRainSettings;
            properties.SetVector("_AtmoRainStreaks", new Vector4(
                settings != null ? Mathf.Max(0, settings.streakSpeed) : 1,
                settings != null ? settings.streakDirection * Mathf.Deg2Rad : 0,
                settings != null ? Mathf.Clamp(settings.streakScale, .25f, 4) : 1, 0));
            properties.SetVector("_RainSurface", depth.IsValid() ? new Vector4(
                settings != null ? Mathf.Clamp01(settings.splashStrength) : .55f,
                settings != null ? Mathf.Clamp01(settings.spatterStrength) : .65f,
                settings != null ? Mathf.Clamp01(settings.rippleStrength) : .5f,
                Mathf.Cos((settings != null ? Mathf.Clamp(settings.maximumSplashSlope, 0, 75) : 50) * Mathf.Deg2Rad)) : Vector4.zero);
            properties.SetVector("_RainImpact", new Vector4(settings != null ? Mathf.Clamp(settings.impactDensity, .25f, 8) : 2,
                settings != null ? Mathf.Clamp(settings.splashRadius, .04f, .3f) : .12f,
                settings != null ? Mathf.Clamp(settings.rippleRadius, .08f, .6f) : .28f,
                settings != null ? Mathf.Clamp(settings.spatterHeight, 1, 6) : 3));
            properties.SetVector("_RainClock", new Vector4(Mathf.Floor(atmosphere.AnimationTime * 24) / 24, water.IsValid() ? 1 : 0,
                camera != null ? camera.farClipPlane : 1000, 0));
            descriptor.name = "Atmosphere / rain streaks and surface impacts";
            var output = graph.CreateTexture(descriptor);
            using (var builder = graph.AddRasterRenderPass<FullscreenPass>(descriptor.name, out var pass))
            {
                pass.source = color; pass.depth = depth; pass.mask = water; pass.material = material; pass.properties = properties;
                builder.UseTexture(color, AccessFlags.Read); builder.UseTexture(texture, AccessFlags.Read);
                if (depth.IsValid()) builder.UseTexture(depth, AccessFlags.Read);
                if (water.IsValid()) builder.UseTexture(water, AccessFlags.Read);
                builder.SetRenderAttachment(output, 0, AccessFlags.Write);
                builder.SetRenderFunc((FullscreenPass data, RasterGraphContext context) =>
                {
                    if (data.depth.IsValid()) { RTHandle surface = data.depth; data.properties.SetTexture("_AtmosphereDepth", surface.rt); }
                    if (data.mask.IsValid()) { RTHandle coverage = data.mask; data.properties.SetTexture("_RainWaterCoverage", coverage.rt); }
                    else data.properties.SetTexture("_RainWaterCoverage", Texture2D.blackTexture);
                    DrawFullscreen(context, data.source, data.material, 1, data.properties);
                });
            }
            return output;
        }
        // Each instance projects one light-aligned sheet into screen space.
        public TextureHandle AddRays(RenderGraph graph, ContextContainer frame, PixelAtmosphere atmosphere,
            Material material, TextureHandle color, TextureHandle depth, TextureDesc descriptor)
        {
            var resources = frame.Get<UniversalResourceData>();
            var lights = frame.Get<UniversalLightData>();
            if (!atmosphere.lightRays || !depth.IsValid() || !resources.mainShadowsTexture.IsValid() || lights.mainLightIndex < 0) return color;
            var light = lights.visibleLights[lights.mainLightIndex].light;
            if (light == null || light.shadows == LightShadows.None || light.intensity < .01f) return color;
            var camera = frame.Get<UniversalCameraData>().camera;
            var volume = atmosphere.RayBoundsForCamera(camera);
            var normal = ProjectedSheetNormal(camera.transform.forward, light.transform.forward);
            var properties = new MaterialPropertyBlock();
            int count = Mathf.Clamp(atmosphere.projectedSliceCount, 1, 16);
            var anchor = new Vector3(volume.center.x, atmosphere.rayVolume.center.y, volume.center.z);
            float spacing = Mathf.Max(.1f, atmosphere.projectedSliceSpacing), anchorN = Vector3.Dot(normal, anchor);
            int drawCount = count == 1 ? 1 : count + 2;
            float phase = count == 1 ? anchorN : Mathf.Floor(anchorN / spacing) * spacing;
            // Keep sheets on a world-space lattice during translation. Two guard
            // sheets fade in/out at the range ends so crossing a grid cell cannot pop.
            properties.SetVector("_SheetPlane", new Vector4(normal.x, normal.y, normal.z, phase));
            properties.SetVector("_SheetRange", new Vector4(anchorN, count * spacing * .5f, spacing, count == 1 ? 0 : 1));
            properties.SetVector("_SheetBoundsMin", volume.min); properties.SetVector("_SheetBoundsMax", volume.max);
            float opacity = Mathf.Clamp01(atmosphere.projectedSliceOpacity)
                * Mathf.Lerp(1, Mathf.Max(0, atmosphere.projectedNightMultiplier), atmosphere.NightBlend)
                * Mathf.Lerp(1, Mathf.Max(0, atmosphere.projectedRainMultiplier), atmosphere.rain ? Mathf.Clamp01(atmosphere.rainIntensity) : 0)
                * Mathf.Lerp(1, Vector3.Cross(camera.transform.forward, light.transform.forward).magnitude, atmosphere.projectedAngleResponse);
            properties.SetVector("_SheetSettings", new Vector4(drawCount, spacing, opacity,
                Mathf.Max(0, atmosphere.projectedContactFade)));
            properties.SetVector("_SheetFade", new Vector4(Mathf.Max(.0001f, atmosphere.rayHorizontalFeather),
                Mathf.Max(.0001f, atmosphere.rayVerticalFeather), atmosphere.projectedObjectShadows ? 1 : 0, Mathf.Clamp01(atmosphere.projectedMaxOpacity)));
            properties.SetVector("_SheetLightRight", light.transform.right); properties.SetVector("_SheetLightUp", light.transform.up);
            properties.SetVector("_SheetPattern", new Vector4(Mathf.Max(.001f, atmosphere.projectedPatternScale),
                Mathf.Clamp01(atmosphere.projectedPatternCutoff), Mathf.Max(0, atmosphere.projectedEdgeWidth), atmosphere.projectedPatternEnabled ? 1 : 0));
            properties.SetVector("_SheetMotion", atmosphere.projectedPatternVelocity * atmosphere.AnimationTime);
            var compositeProperties = new MaterialPropertyBlock();
            compositeProperties.SetColor("_SheetColor", Color.Lerp(atmosphere.projectedDayColor, atmosphere.projectedNightColor, atmosphere.NightBlend));
            compositeProperties.SetVector("_SheetFade", new Vector4(0, 0, 0, Mathf.Clamp01(atmosphere.projectedMaxOpacity)));
            compositeProperties.SetFloat("_SheetPreview", (float)atmosphere.rayPreview);
            Texture texture = atmosphere.projectedPattern != null ? atmosphere.projectedPattern
                : atmosphere.clouds != null && atmosphere.clouds.cloudNoise != null ? atmosphere.clouds.cloudNoise : Texture2D.whiteTexture;
            var pattern = Import(graph, texture);
            properties.SetTexture("_SheetPatternTexture", texture);
            var mask = graph.CreateTexture(new TextureDesc(descriptor.width, descriptor.height)
            {
                name = "Atmosphere / projected sheet coverage", colorFormat = GraphicsFormat.R16_SFloat,
                clearBuffer = true, clearColor = Color.clear, filterMode = FilterMode.Point
            });
            using (var builder = graph.AddRasterRenderPass<FullscreenPass>("Atmosphere / shadow-map projected quads", out var pass, RayProfile))
            {
                pass.depth = depth; pass.shadows = resources.mainShadowsTexture; pass.material = material;
                pass.properties = properties; pass.instances = drawCount;
                builder.UseTexture(depth, AccessFlags.Read); builder.UseTexture(pass.shadows, AccessFlags.Read); builder.UseTexture(pattern, AccessFlags.Read);
                builder.SetRenderAttachment(mask, 0, AccessFlags.Write);
                builder.SetRenderFunc((FullscreenPass data, RasterGraphContext context) =>
                {
                    RTHandle merged = data.depth, shadows = data.shadows;
                    data.properties.SetTexture("_AtmosphereDepth", merged.rt);
                    data.properties.SetTexture("_MainLightShadowmapTexture", shadows.rt);
                    context.cmd.DrawProcedural(Matrix4x4.identity, data.material, 3, MeshTopology.Triangles, 6, data.instances, data.properties);
                });
            }
            descriptor.name = "Atmosphere / crisp sunbeam composite";
            var output = graph.CreateTexture(descriptor);
            using (var builder = graph.AddRasterRenderPass<FullscreenPass>(descriptor.name, out var pass))
            {
                pass.source = color; pass.mask = mask; pass.material = material; pass.properties = compositeProperties;
                builder.UseTexture(color, AccessFlags.Read); builder.UseTexture(mask, AccessFlags.Read);
                builder.SetRenderAttachment(output, 0, AccessFlags.Write);
                builder.SetRenderFunc((FullscreenPass data, RasterGraphContext context) =>
                {
                    RTHandle maskTexture = data.mask; data.properties.SetTexture("_SheetMask", maskTexture.rt);
                    DrawFullscreen(context, data.source, data.material, 4, data.properties);
                });
            }
            return output;
        }
        public static Vector3 ProjectedSheetNormal(Vector3 view, Vector3 light)
        {
            view.Normalize(); light.Normalize();
            var perpendicular = Vector3.ProjectOnPlane(view, light);
            float length = perpendicular.magnitude;
            // Maximize facing while keeping the sheets parallel to the sun. Near
            // a sun-facing view, smoothly relax towards camera-facing sheets so
            // no division by a glancing angle or abrupt orientation flip occurs.
            float facing = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.2f, .45f, length));
            return Vector3.Lerp(view, length > .00001f ? perpendicular / length : view, facing).normalized;
        }
        public static TextureHandle PrepareDepth(RenderGraph graph, ContextContainer frame, Material material, int width, int height, TextureHandle visibleOpaqueDepth = default, bool actualIsAttachment = false)
        {
            var camera = frame.Get<UniversalCameraData>();
            var resources = frame.Get<UniversalResourceData>();
            var leafDepth = graph.CreateTexture(new TextureDesc(width, height)
            {
                name = "Atmosphere / leaf distance", colorFormat = GraphicsFormat.R32_SFloat,
                // Match AtmosphereEyeDepth's no-hit distance; a finite million-
                // unit cap can itself look like geometry to a long-range camera.
                clearBuffer = true, clearColor = new Color(1e20f, 0, 0, 0), filterMode = FilterMode.Point
            });
            var zBuffer = graph.CreateTexture(new TextureDesc(width, height)
            {
                name = "Atmosphere / leaf Z", depthBufferBits = DepthBits.Depth32, clearBuffer = true
            });
            using (var builder = graph.AddRasterRenderPass<LeafPass>("Atmosphere / alpha-tested leaf depth", out var pass))
            {
                var drawing = RenderingUtils.CreateDrawingSettings(new ShaderTagId("PixelFoliageDepth"),
                    frame.Get<UniversalRenderingData>(), camera, frame.Get<UniversalLightData>(), camera.defaultOpaqueSortFlags);
                drawing.perObjectData = PerObjectData.None;
                var parameters = new RendererListParams(frame.Get<UniversalRenderingData>().cullResults, drawing,
                    new FilteringSettings(RenderQueueRange.opaque, camera.camera.cullingMask));
                pass.renderers = graph.CreateRendererList(parameters);
                builder.UseRendererList(pass.renderers);
                builder.SetRenderAttachment(leafDepth, 0, AccessFlags.Write);
                builder.SetRenderAttachmentDepth(zBuffer, AccessFlags.ReadWrite);
                builder.SetRenderFunc((LeafPass data, RasterGraphContext context) => context.cmd.DrawRendererList(data.renderers));
            }
            var merged = graph.CreateTexture(new TextureDesc(width, height)
            {
                name = "Atmosphere / sharp distance and visible leaf mask", colorFormat = GraphicsFormat.R32G32_SFloat,
                filterMode = FilterMode.Point
            });
            using (var builder = graph.AddRasterRenderPass<FullscreenPass>("Atmosphere / resolve depth and coverage", out var pass))
            {
                pass.source = resources.cameraDepthTexture; pass.leaves = leafDepth; pass.material = material;
                pass.actualDepth = visibleOpaqueDepth; pass.actualIsAttachment = actualIsAttachment;
                pass.properties = new MaterialPropertyBlock();
                builder.UseTexture(pass.source, AccessFlags.Read); builder.UseTexture(leafDepth, AccessFlags.Read);
                if (visibleOpaqueDepth.IsValid()) builder.UseTexture(visibleOpaqueDepth, AccessFlags.Read);
                builder.SetRenderAttachment(merged, 0, AccessFlags.Write);
                builder.SetRenderFunc((FullscreenPass data, RasterGraphContext context) =>
                {
                    RTHandle leaves = data.leaves;
                    data.properties.SetTexture("_AtmosphereLeaves", leaves.rt);
                    data.properties.SetFloat("_AtmosphereActualCoverage", data.actualDepth.IsValid() ? 1 : 0);
                    if (data.actualDepth.IsValid())
                    {
                        RTHandle actual = data.actualDepth;
                        data.properties.SetTexture("_AtmosphereActualDepth", actual.rt, data.actualIsAttachment ? RenderTextureSubElement.Depth : RenderTextureSubElement.Color);
                    }
                    DrawFullscreen(context, data.source, data.material, 0, data.properties);
                });
            }
            return merged;
        }
    }
}
