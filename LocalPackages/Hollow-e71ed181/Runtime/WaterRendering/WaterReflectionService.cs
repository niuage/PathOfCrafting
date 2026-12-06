using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace TerrainAuthoring.WaterRendering
{
    /// <summary>Owns one fresh scene-linear capture per selected camera/plane/settings group.</summary>
    internal sealed class WaterReflectionService : IDisposable
    {
        internal sealed class Capture : IDisposable
        {
            public GameObject cameraObject;
            public Camera camera;
            public RTHandle handle;
            public RenderTexture renderTarget;
            public Matrix4x4 viewProjection;
            public int serial;
            public bool IsValid => camera && cameraObject && renderTarget && renderTarget.IsCreated() && handle != null && handle.rt && handle.rt.IsCreated();
            public void Dispose()
            {
                if (camera) camera.targetTexture = null;
                if (handle != null) { var target = handle.rt; handle.Release(); if (target) { target.Release(); CoreUtils.Destroy(target); } handle = null; }
                if (renderTarget) { renderTarget.Release(); CoreUtils.Destroy(renderTarget); }
                if (cameraObject) CoreUtils.Destroy(cameraObject);
                renderTarget = null; camera = null; cameraObject = null; serial = 0;
            }
        }
        readonly struct Key : IEquatable<Key>
        {
            public readonly Camera camera; public readonly float level, far; public readonly int size, layers, renderer; public readonly GraphicsFormat format;
            public Key(Camera camera, WaterRenderSource source, int renderer)
            {
                this.camera = camera; level = source.level; far = Mathf.Min(camera.farClipPlane, source.profile.reflectionDistance);
                size = source.profile.reflectionQuality == WaterReflectionQuality.High ? 512 : 256;
                layers = source.profile.reflectionLayers.value; this.renderer = renderer;
                format = camera.allowHDR && SystemInfo.IsFormatSupported(GraphicsFormat.R16G16B16A16_SFloat, GraphicsFormatUsage.Render) ? GraphicsFormat.R16G16B16A16_SFloat : GraphicsFormat.R8G8B8A8_UNorm;
            }
            public bool Equals(Key other) => camera == other.camera && level.Equals(other.level) && far.Equals(other.far) && size == other.size && layers == other.layers && renderer == other.renderer && format == other.format;
            public override bool Equals(object obj) => obj is Key other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(camera, level, far, size, layers, renderer, format);
        }
        sealed class Candidate { public Key key; public float score; }
        readonly Dictionary<Key, Capture> captures = new Dictionary<Key, Capture>();
        readonly Dictionary<Camera, HashSet<Key>> previous = new Dictionary<Camera, HashSet<Key>>();
        readonly Dictionary<Camera, int> cameraSerial = new Dictionary<Camera, int>();
        readonly Func<int> budget;
        readonly Func<bool> sceneEnabled;
        readonly Func<int> rendererIndex;
        readonly Func<bool> enabled;
        readonly HashSet<ScriptableRenderer> renderers = new HashSet<ScriptableRenderer>();
        bool rendering, disposed, warned;
        int serial;
        public int CaptureCount => captures.Count;
        public int CompletedCaptureCount { get; private set; }
        public int ReflectionCallbackCount { get; private set; }
        public Camera LastReflectionCamera { get; private set; }
        RenderPipelineAsset pipeline;
        public WaterReflectionService(Func<int> budget, Func<bool> sceneEnabled, Func<int> rendererIndex = null, Func<bool> enabled = null)
        {
            this.budget = budget; this.sceneEnabled = sceneEnabled; this.rendererIndex = rendererIndex ?? (() => -1);
            this.enabled = enabled ?? (() => true);
            pipeline = GraphicsSettings.currentRenderPipeline;
            RenderPipelineManager.beginCameraRendering += BeginCamera;
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += Dispose;
#endif
        }
        public void TrackRenderer(ScriptableRenderer renderer) { renderers.Add(renderer); }
        public static bool IsReflection(Camera camera) => camera && (camera.cameraType == CameraType.Reflection || camera.GetComponent<WaterReflectionCamera>());
        void BeginCamera(ScriptableRenderContext context, Camera camera)
        {
            if (disposed || !camera) return;
            if (IsReflection(camera)) { if (rendering) ReflectionCallbackCount++; return; }
            if (!enabled()) { ReleaseCaptures(); return; }
            PruneDestroyedCameras();
            if (rendering || (camera.cameraType != CameraType.Game && camera.cameraType != CameraType.SceneView)) return;
            // Renderer ownership is learned during normal AddRenderPasses. The first frame
            // safely falls back rather than rendering captures for unrelated renderer assets.
            var additional = camera.GetComponent<UniversalAdditionalCameraData>();
            if (additional != null && additional.renderType != CameraRenderType.Base) { ReleaseCamera(camera); return; }
            var selectedRenderer = additional != null ? additional.scriptableRenderer : UniversalRenderPipeline.asset.scriptableRenderer;
            if (!renderers.Contains(selectedRenderer)) return;
            serial++; cameraSerial[camera] = serial;
            if (camera.cameraType == CameraType.SceneView && !sceneEnabled()) { ReleaseCamera(camera); return; }
            if (pipeline != GraphicsSettings.currentRenderPipeline) { ReleaseCaptures(); pipeline = GraphicsSettings.currentRenderPipeline; }
            var candidates = new Dictionary<Key, Candidate>();
            var planes = GeometryUtility.CalculateFrustumPlanes(camera);
            foreach (var source in WaterRenderSources.Collect())
            {
                if (!source.profile || source.profile.reflectionQuality == WaterReflectionQuality.Disabled || camera.transform.position.y <= source.level + .001f) continue;
                float area = 0;
                foreach (var renderer in source.renderers)
                    if (WaterRendererFeature.IsVisible(renderer, camera, planes)) area += ProjectedArea(camera, renderer.bounds);
                if (area <= 0) continue;
                var key = new Key(camera, source, rendererIndex());
                float score = area * Mathf.Pow(2, source.profile.reflectionPriority);
                if (previous.TryGetValue(camera, out var old) && old.Contains(key)) score *= 1.2f;
                if (!candidates.TryGetValue(key, out var candidate)) candidates.Add(key, new Candidate { key = key, score = score });
                else candidate.score += score;
            }
            var selected = new List<Candidate>(candidates.Values);
            selected.Sort((a,b) => { int compare = b.score.CompareTo(a.score); return compare != 0 ? compare : a.key.level.CompareTo(b.key.level); });
            var selectedKeys = new HashSet<Key>();
            int count = Mathf.Min(budget(), selected.Count);
            for (int i = 0; i < count; i++) selectedKeys.Add(selected[i].key);
            previous[camera] = selectedKeys;
            var expired = new List<Key>();
            foreach (var pair in captures)
                if (!pair.Key.camera || pair.Key.camera == camera && !selectedKeys.Contains(pair.Key)) expired.Add(pair.Key);
            foreach (var key in expired) { captures[key].Dispose(); captures.Remove(key); }
            foreach (var key in selectedKeys)
            {
                if (!captures.TryGetValue(key, out var capture)) { capture = CreateCapture(key); captures.Add(key, capture); }
                Render(key, capture, camera);
            }
        }
        static float ProjectedArea(Camera camera, Bounds bounds)
        {
            Vector2 min = Vector2.one, max = Vector2.zero;
            bool any = false;
            for (int i = 0; i < 8; i++)
            {
                var p = camera.WorldToViewportPoint(bounds.center + Vector3.Scale(bounds.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                if (p.z <= camera.nearClipPlane) continue;
                any = true; min = Vector2.Min(min, p); max = Vector2.Max(max, p);
            }
            // The frustum test already established visibility. Very large sea bounds can
            // surround the viewport while every projected corner misses it; retain a
            // small candidate weight rather than incorrectly disabling their capture.
            return any ? Mathf.Max(.0001f, Mathf.Max(0, Mathf.Clamp01(max.x) - Mathf.Clamp01(min.x)) * Mathf.Max(0, Mathf.Clamp01(max.y) - Mathf.Clamp01(min.y))) : .0001f;
        }
        static Capture CreateCapture(Key key)
        {
            var obj = new GameObject("Water reflection (private)", typeof(Camera), typeof(UniversalAdditionalCameraData), typeof(WaterReflectionCamera));
            obj.hideFlags = HideFlags.HideAndDontSave;
            var camera = obj.GetComponent<Camera>(); camera.enabled = false;
            var target = new RenderTexture(new RenderTextureDescriptor(key.size, key.size)
            {
                graphicsFormat = key.format, depthStencilFormat = SystemInfo.GetGraphicsFormat(DefaultFormat.DepthStencil), msaaSamples = 1,
                useMipMap = false, autoGenerateMips = false, sRGB = false
            }) { name = "Water / fresh planar scene-linear capture", hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            target.Create();
            var sampled=new RenderTexture(target.descriptor){name="Water / planar sampled color",hideFlags=HideFlags.HideAndDontSave,filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
            var sampledDescriptor=target.descriptor;sampledDescriptor.depthStencilFormat=GraphicsFormat.None;sampled.descriptor=sampledDescriptor;sampled.Create();
            return new Capture { cameraObject = obj, camera = camera, renderTarget=target, handle = RTHandles.Alloc(sampled) };
        }
        void Render(Key key, Capture capture, Camera source)
        {
            if (!source || !capture.IsValid) return;
            var reflection = capture.camera;
            reflection.CopyFrom(source);
            // The skybox horizon creates a broad stripe across flat water, especially
            // with orthographic cameras. Keep object reflections over the camera's flat background.
            reflection.clearFlags = CameraClearFlags.SolidColor;
            var providerScene=source.cameraType==CameraType.SceneView?UnityEngine.SceneManagement.SceneManager.GetActiveScene():source.gameObject.scene;
            if(reflection.gameObject.scene!=providerScene)
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(reflection.gameObject,providerScene);
            reflection.scene = source.scene;
#if UNITY_EDITOR
            reflection.overrideSceneCullingMask = source.overrideSceneCullingMask;
#endif
            reflection.enabled = false; reflection.cameraType = CameraType.Reflection;
            reflection.targetTexture = capture.renderTarget; reflection.aspect = source.aspect;
            reflection.allowMSAA = false; reflection.allowDynamicResolution = false;
            reflection.cullingMask = source.cullingMask & key.layers; reflection.farClipPlane = Mathf.Max(source.nearClipPlane + .1f, key.far);
            var settings = reflection.GetUniversalAdditionalCameraData();
            settings.SetRenderer(key.renderer); settings.renderType = CameraRenderType.Base;
            settings.renderPostProcessing = false; settings.requiresColorTexture = false; settings.requiresDepthTexture = true;
            settings.allowXRRendering = false;
            var sourceSettings = source.GetComponent<UniversalAdditionalCameraData>();
            settings.renderShadows = sourceSettings == null || sourceSettings.renderShadows;
            var mirror = Matrix4x4.identity; mirror.m11 = -1; mirror.m13 = 2 * key.level;
            Vector3 position = mirror.MultiplyPoint(source.transform.position);
            Vector3 forward = mirror.MultiplyVector(source.transform.forward);
            Vector3 up = -mirror.MultiplyVector(source.transform.up);
            reflection.transform.SetPositionAndRotation(position, Quaternion.LookRotation(forward, up));
            var view = source.worldToCameraMatrix * mirror;
            reflection.worldToCameraMatrix = view;
            // Rebuild the copied lens projection with the requested far distance, for both camera types.
            reflection.ResetProjectionMatrix();
            Vector3 clipPoint = new Vector3(0, key.level + .025f, 0);
            Vector3 cameraPoint = view.MultiplyPoint(clipPoint);
            Vector3 cameraNormal = view.MultiplyVector(Vector3.up).normalized;
            var plane = new Vector4(cameraNormal.x, cameraNormal.y, cameraNormal.z, -Vector3.Dot(cameraPoint, cameraNormal));
            reflection.projectionMatrix = reflection.CalculateObliqueMatrix(plane);
            reflection.cullingMatrix = reflection.projectionMatrix * view;
            bool invert = GL.invertCulling;
            try
            {
                rendering = true; GL.invertCulling = !invert;
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = capture.renderTarget };
                if (!RenderPipeline.SupportsRenderRequest(reflection, request)) return;
                RenderPipeline.SubmitRenderRequest(reflection, request);
                Graphics.CopyTexture(capture.renderTarget,0,0,capture.handle.rt,0,0);
                CompletedCaptureCount++; LastReflectionCamera = reflection;
                capture.viewProjection = GL.GetGPUProjectionMatrix(reflection.projectionMatrix, true) * view;
                capture.serial = serial;
            }
            catch (Exception exception)
            {
                if (!warned) { warned = true; Debug.LogWarning("Water planar capture unavailable; using the profile reflection tint. " + exception.Message, source); }
            }
            finally { GL.invertCulling = invert; rendering = false; }
        }
        public Capture For(Camera camera, WaterRenderSource source)
        {
            if (disposed || !camera || !source.profile || source.profile.reflectionQuality == WaterReflectionQuality.Disabled || !cameraSerial.TryGetValue(camera, out int current)) return null;
            var key = new Key(camera, source, rendererIndex());
            return captures.TryGetValue(key, out var capture) && capture.serial == current && capture.IsValid ? capture : null;
        }
        void PruneDestroyedCameras()
        {
            var destroyed = new List<Camera>();
            foreach (var known in cameraSerial.Keys) if (!known) destroyed.Add(known);
            foreach (var known in destroyed) { cameraSerial.Remove(known); previous.Remove(known); }
            var expired = new List<Key>();
            // Scene View cameras can outlive the scene containing their private reflection camera.
            // Texture resources can also be lost independently; recreate the whole owned capture.
            foreach (var pair in captures) if (!pair.Key.camera || !pair.Value.IsValid) expired.Add(pair.Key);
            foreach (var key in expired) { captures[key].Dispose(); captures.Remove(key); }
            if (!LastReflectionCamera) LastReflectionCamera = null;
        }
        void ReleaseCamera(Camera camera)
        {
            var expired = new List<Key>();
            foreach (var pair in captures) if (!pair.Key.camera || pair.Key.camera == camera) expired.Add(pair.Key);
            foreach (var key in expired) { captures[key].Dispose(); captures.Remove(key); }
            previous.Remove(camera); cameraSerial.Remove(camera);
        }
        void ReleaseCaptures()
        {
            foreach (var capture in captures.Values) capture.Dispose();
            captures.Clear(); previous.Clear(); cameraSerial.Clear(); LastReflectionCamera = null;
        }
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= Dispose;
#endif
            ReleaseCaptures();
        }
    }
}
