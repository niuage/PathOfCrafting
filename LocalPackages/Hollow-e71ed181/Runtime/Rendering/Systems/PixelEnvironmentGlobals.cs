using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

// One owner for toon ambient and cloud uniforms. Nested camera renders restore in LIFO order.
public static class PixelEnvironmentGlobals
{
    static readonly List<CloudShadowManager> Providers = new List<CloudShadowManager>();
    static readonly Stack<State> States = new Stack<State>();
    static readonly int Ambient = Shader.PropertyToID("_GlobalAmbientColor");
    static readonly int Noise = Shader.PropertyToID("_CloudNoise");
    static readonly int Scale = Shader.PropertyToID("_CloudScale");
    static readonly int WorldY = Shader.PropertyToID("_CloudWorldY");
    static readonly int Speed = Shader.PropertyToID("_CloudSpeed");
    static readonly int Phase = Shader.PropertyToID("_CloudTime");
    static readonly int Contrast = Shader.PropertyToID("_CloudContrast");
    static readonly int Threshold = Shader.PropertyToID("_CloudThreshold");
    static readonly int Minimum = Shader.PropertyToID("_CloudShadowMin");
    static readonly int Diverge = Shader.PropertyToID("_CloudDivergeAngle");
    static readonly int Power = Shader.PropertyToID("_CloudPower");
    static readonly int Direction = Shader.PropertyToID("_CloudDirection");
    static readonly int LightDirection = Shader.PropertyToID("_CloudLightDirection");

    struct State
    {
        public Color ambient, renderAmbient;
        public Texture noise;
        public Vector4 direction, lightDirection;
        public float scale, worldY, speed, phase, contrast, threshold, minimum, diverge, power;
        public State(bool capture)
        {
            ambient=Shader.GetGlobalColor(Ambient); renderAmbient=RenderSettings.ambientLight;
            noise=Shader.GetGlobalTexture(Noise); direction=Shader.GetGlobalVector(Direction);
            lightDirection=Shader.GetGlobalVector(LightDirection);
            scale=Shader.GetGlobalFloat(Scale); worldY=Shader.GetGlobalFloat(WorldY);
            speed=Shader.GetGlobalFloat(Speed); phase=Shader.GetGlobalFloat(Phase);
            contrast=Shader.GetGlobalFloat(Contrast); threshold=Shader.GetGlobalFloat(Threshold);
            minimum=Shader.GetGlobalFloat(Minimum); diverge=Shader.GetGlobalFloat(Diverge); power=Shader.GetGlobalFloat(Power);
        }
        public void Restore()
        {
            Shader.SetGlobalColor(Ambient,ambient); RenderSettings.ambientLight=renderAmbient;
            Shader.SetGlobalTexture(Noise,noise); Shader.SetGlobalVector(Direction,direction);
            Shader.SetGlobalVector(LightDirection,lightDirection);
            Shader.SetGlobalFloat(Scale,scale); Shader.SetGlobalFloat(WorldY,worldY);
            Shader.SetGlobalFloat(Speed,speed); Shader.SetGlobalFloat(Phase,phase);
            Shader.SetGlobalFloat(Contrast,contrast); Shader.SetGlobalFloat(Threshold,threshold);
            Shader.SetGlobalFloat(Minimum,minimum); Shader.SetGlobalFloat(Diverge,diverge); Shader.SetGlobalFloat(Power,power);
        }
    }

    public static void Register(CloudShadowManager provider)
    {
        if (Providers.Contains(provider)) return;
        if (Providers.Count == 0)
        {
            RenderPipelineManager.beginCameraRendering += Begin;
            RenderPipelineManager.endCameraRendering += End;
        }
        Providers.Add(provider);
    }
    public static void Unregister(CloudShadowManager provider)
    {
        Providers.Remove(provider);
        if (Providers.Count != 0) return;
        RenderPipelineManager.beginCameraRendering -= Begin;
        RenderPipelineManager.endCameraRendering -= End;
        while (States.Count > 0) States.Pop().Restore();
    }
    static void Begin(ScriptableRenderContext context, Camera camera) => BeginCamera(camera);
    static void End(ScriptableRenderContext context, Camera camera) => EndCamera();

    public static void BeginCamera(Camera camera)
    {
        States.Push(new State(true));
        Scene scene = camera.cameraType == CameraType.SceneView ? SceneManager.GetActiveScene() : camera.gameObject.scene;
        CloudShadowManager provider = null;
        for (int i=Providers.Count-1;i>=0;i--)
            if (Providers[i] != null && Providers[i].isActiveAndEnabled && Providers[i].gameObject.scene == scene)
            { provider=Providers[i]; break; }
        // Cameras in scenes without a provider receive neutral clouds, never another scene's settings.
        var cycle = provider != null ? provider.dayNightCycle : null;
        if (cycle != null && !cycle.isActiveAndEnabled) cycle=null;
        Color ambient = provider != null ? provider.ambientColor : RenderSettings.ambientLight;
        if (cycle != null && cycle.ambientColor != null)
        {
            float sunHeight = cycle.sunLight != null ? Mathf.Clamp01(Vector3.Dot(cycle.sunLight.transform.forward,Vector3.down)) : 0;
            ambient=cycle.ambientColor.Evaluate(sunHeight);
        }
        Shader.SetGlobalColor(Ambient,ambient); RenderSettings.ambientLight=ambient;
        Shader.SetGlobalTexture(Noise,provider != null ? provider.cloudNoise : null);
        Shader.SetGlobalFloat(Scale,provider != null ? Mathf.Max(.001f,provider.cloudScale) : 1);
        Shader.SetGlobalFloat(WorldY,provider != null ? provider.cloudWorldY : 20);
        Shader.SetGlobalFloat(Speed,provider != null ? provider.cloudSpeed : 0);
        Shader.SetGlobalFloat(Phase,provider != null ? provider.CloudTime : 0);
        Shader.SetGlobalFloat(Contrast,provider != null ? provider.cloudContrast : 1);
        Shader.SetGlobalFloat(Threshold,provider != null ? provider.cloudThreshold : 0);
        Shader.SetGlobalFloat(Minimum,provider != null ? provider.cloudShadowMin : 1);
        Shader.SetGlobalFloat(Diverge,provider != null ? provider.cloudDivergeAngle : 0);
        Shader.SetGlobalFloat(Power,provider != null ? Mathf.Max(.001f,provider.cloudPower) : 1);
        Vector2 direction=provider != null ? provider.cloudDirection : Vector2.right;
        if (direction.sqrMagnitude<.0001f) direction=Vector2.right;
        Shader.SetGlobalVector(Direction,new Vector4(direction.x,direction.y,0,0));
        Vector3 light = Vector3.zero;
        if (provider != null && provider.cloudNoise != null)
            light = cycle != null ? cycle.cloudShadowDirection : provider.directionalLight != null ? -provider.directionalLight.transform.forward : Vector3.zero;
        Shader.SetGlobalVector(LightDirection,light.normalized);
    }
    public static void EndCamera()
    {
        if (States.Count > 0) States.Pop().Restore();
    }
}
