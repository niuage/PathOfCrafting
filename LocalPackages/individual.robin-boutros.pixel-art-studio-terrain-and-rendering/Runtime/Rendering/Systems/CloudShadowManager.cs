using UnityEngine;

// Supplies the environment for cameras in this scene. Shader writes are scoped to each render.
[ExecuteAlways]
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public class CloudShadowManager : MonoBehaviour
{
    [Header("Settings assets")]
    public CloudShadowSettings cloudShadowSettings;
    [Header("References")]
    public Light directionalLight;
    [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("cloudNoise")]
    Texture2D legacy_cloudNoise;
    public Texture2D cloudNoise { get => cloudShadowSettings != null ? cloudShadowSettings.cloudNoise : legacy_cloudNoise; set { if (cloudShadowSettings != null) cloudShadowSettings.cloudNoise = value; else legacy_cloudNoise = value; } }
    public DayNightCycleManager dayNightCycle;
    [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("ambientColor")]
    Color legacy_ambientColor = new Color(.23f,.27f,.34f);
    public Color ambientColor { get => cloudShadowSettings != null ? cloudShadowSettings.ambientColor : legacy_ambientColor; set { if (cloudShadowSettings != null) cloudShadowSettings.ambientColor = value; else legacy_ambientColor = value; } }

    [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("cloudScale")]
    float legacy_cloudScale = 50;
    public float cloudScale { get => cloudShadowSettings != null ? cloudShadowSettings.cloudScale : legacy_cloudScale; set { if (cloudShadowSettings != null) cloudShadowSettings.cloudScale = value; else legacy_cloudScale = value; } }
    [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("cloudWorldY")]
    float legacy_cloudWorldY = 20;
    public float cloudWorldY { get => cloudShadowSettings != null ? cloudShadowSettings.cloudWorldY : legacy_cloudWorldY; set { if (cloudShadowSettings != null) cloudShadowSettings.cloudWorldY = value; else legacy_cloudWorldY = value; } }
    [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("cloudSpeed")]
    float legacy_cloudSpeed = .02f;
    public float cloudSpeed { get => cloudShadowSettings != null ? cloudShadowSettings.cloudSpeed : legacy_cloudSpeed; set { if (cloudShadowSettings != null) cloudShadowSettings.cloudSpeed = value; else legacy_cloudSpeed = value; } }
    [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("cloudContrast")]
    float legacy_cloudContrast = 2;
    public float cloudContrast { get => cloudShadowSettings != null ? cloudShadowSettings.cloudContrast : legacy_cloudContrast; set { if (cloudShadowSettings != null) cloudShadowSettings.cloudContrast = value; else legacy_cloudContrast = value; } }
    [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("cloudThreshold")]
    float legacy_cloudThreshold = .3f;
    public float cloudThreshold { get => cloudShadowSettings != null ? cloudShadowSettings.cloudThreshold : legacy_cloudThreshold; set { if (cloudShadowSettings != null) cloudShadowSettings.cloudThreshold = value; else legacy_cloudThreshold = value; } }
    [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("cloudDirection")]
    Vector2 legacy_cloudDirection = Vector2.right;
    public Vector2 cloudDirection { get => cloudShadowSettings != null ? cloudShadowSettings.cloudDirection : legacy_cloudDirection; set { if (cloudShadowSettings != null) cloudShadowSettings.cloudDirection = value; else legacy_cloudDirection = value; } }
    [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("cloudShadowMin")]
    float legacy_cloudShadowMin = .3f;
    public float cloudShadowMin { get => cloudShadowSettings != null ? cloudShadowSettings.cloudShadowMin : legacy_cloudShadowMin; set { if (cloudShadowSettings != null) cloudShadowSettings.cloudShadowMin = value; else legacy_cloudShadowMin = value; } }
    [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("cloudDivergeAngle")]
    float legacy_cloudDivergeAngle = 10;
    public float cloudDivergeAngle { get => cloudShadowSettings != null ? cloudShadowSettings.cloudDivergeAngle : legacy_cloudDivergeAngle; set { if (cloudShadowSettings != null) cloudShadowSettings.cloudDivergeAngle = value; else legacy_cloudDivergeAngle = value; } }
    [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("cloudPower")]
    float legacy_cloudPower = 1;
    public float cloudPower { get => cloudShadowSettings != null ? cloudShadowSettings.cloudPower : legacy_cloudPower; set { if (cloudShadowSettings != null) cloudShadowSettings.cloudPower = value; else legacy_cloudPower = value; } }
    public float CloudTime { get; private set; }

    void OnEnable() => PixelEnvironmentGlobals.Register(this);
    void OnDisable() { PixelEnvironmentGlobals.Unregister(this); }
    void Update()
    {
        // Accumulate phase instead of multiplying elapsed time by a changing speed.
        // Pausing or changing cycle duration therefore cannot teleport cloud shadows.
        if (!Application.IsPlaying(gameObject)) return;
        AdvancePhase(Time.deltaTime);
    }
    void AdvancePhase(float deltaTime)
    {
        float speed = cloudSpeed;
        if (dayNightCycle != null && dayNightCycle.isActiveAndEnabled)
            speed = dayNightCycle.isTimePassing && dayNightCycle.dayDurationInSeconds > 0
                ? cloudSpeed / dayNightCycle.dayDurationInSeconds : 0;
        CloudTime += Mathf.Max(0,deltaTime) * speed;
    }
}
