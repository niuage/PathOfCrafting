using UnityEngine;

[ExecuteInEditMode]
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public class DayNightCycleManager : MonoBehaviour
{
    [Header("Time Control")]
    [Range(0f, 1f)]
    public float timeOfDay = 0.5f; // 0.25 = Amanhecer, 0.5 = Meio-dia, 0.75 = Pôr do sol, 0.0 = Meia-noite
    public float dayDurationInSeconds = 120f;
    public bool isTimePassing = true;

    [Header("Cycle Settings")]
    [Range(0f, 24f)]
    public float sunriseTime = 6f;
    [Range(0f, 24f)]
    public float sunsetTime = 18f;

    [Header("Orbit Settings")]
    [Tooltip("Define a rotação do eixo orbital em Y. Para câmeras isométricas, ajuste este valor (ex: 45 ou -45) para que o arco do sol fique alinhado ou na diagonal perfeita da sua câmera, controlando a direção predominante das sombras.")]
    public float orbitAxisY = 45f;
    
    [Tooltip("Direção fixa para projeção das sombras de nuvem. Independente do ângulo do sol.")]
    public Vector3 cloudShadowDirection = new Vector3(0.2f, -1f, 0.2f);

    [Header("Light Sources")]
    public Light sunLight;
    public Light moonLight;

    [Header("Intensity Control")]
    public float maxSunIntensity = 1.2f;
    public float maxMoonIntensity = 0.2f;
    [Tooltip("Avaliada pelo Dot Product do sol (0 = horizonte, 1 = zênite). Define a curva de intensidade da luz baseada na altura do sol.")]
    public AnimationCurve lightIntensityCurve = AnimationCurve.Linear(0, 0, 1, 1);

    [Header("Visual Settings (Dot Product Based)")]
    [Tooltip("ATENÇÃO: As cores não são avaliadas pelo timeOfDay, mas sim pelo Dot Product do sol (0 = luz no horizonte, 1 = luz no zênite). O lado esquerdo do gradient (0) dita a cor do amanhecer/pôr do sol, e o direito (1) dita a cor do meio-dia. Ative [HDR].")]
    public Gradient sunColor;
    
    [Tooltip("ATENÇÃO: Avaliado pelo Dot Product da LUA. Esquerda (0) = lua no horizonte, Direita (1) = lua no zênite.")]
    public Gradient moonColor;
    
    [Tooltip("ATENÇÃO: Avaliado pelo Dot Product do sol. O lado esquerdo (0) afeta o horizonte (e toda a noite), o direito (1) afeta o meio-dia/zênite.")]
    public Gradient ambientColor;

    [Header("Cloud Settings")]
    public CloudShadowManager cloudShadowManager;

    private Light _previousMainLight;
    private Light _assignedMainLight;
    private bool _ownsMainLight;

    private void OnDisable()
    {
        if (_ownsMainLight && RenderSettings.sun == _assignedMainLight)
            RenderSettings.sun = _previousMainLight;
        _ownsMainLight = false;
    }

    private void SelectMainLight()
    {
        Light selected = sunLight;
        if (selected == null || !selected.isActiveAndEnabled ||
            (moonLight != null && moonLight.isActiveAndEnabled && moonLight.intensity > selected.intensity))
            selected = moonLight;
        if (selected == null || !selected.isActiveAndEnabled) return;
        if (!_ownsMainLight)
        {
            _previousMainLight = RenderSettings.sun;
            _ownsMainLight = true;
        }
        _assignedMainLight = selected;
        RenderSettings.sun = selected;
    }

    void Update()
    {
#if UNITY_EDITOR
        if (!Application.isPlaying) 
        { 
            UpdateCycle(timeOfDay); 
            return; 
        }
#endif

        if (Application.isPlaying && isTimePassing && dayDurationInSeconds > 0)
        {
            timeOfDay += Time.deltaTime / dayDurationInSeconds;
            timeOfDay = Mathf.Repeat(timeOfDay, 1f);
        }

        UpdateCycle(timeOfDay);
    }

    private void UpdateCycle(float time)
    {
        float currentHour = time * 24f;
        
        // Verifica se é dia ou noite
        bool isDay = currentHour >= sunriseTime && currentHour < sunsetTime;
        
        // Calcula a rotação principal sem gimbal lock (Mathf.Lerp por percentage)
        float sunAngle = CalculateSunAngle(isDay, currentHour);
        float moonAngle = sunAngle + 180f;

        // Aplica as rotações usando quaternions separados para o eixo principal (right) e o offset isomátrico (up)
        if (sunLight != null)
        {
            sunLight.transform.rotation = Quaternion.Euler(0, orbitAxisY, 0) * Quaternion.AngleAxis(sunAngle, Vector3.right);
        }

        if (moonLight != null)
        {
            moonLight.transform.rotation = Quaternion.Euler(0, orbitAxisY, 0) * Quaternion.AngleAxis(moonAngle, Vector3.right);
        }

        // Calcula a intensidade baseada na inclinação do sol em relação ao zênite
        // Dot Product retorna: 1 (apontando direto pro chão), 0 (no horizonte), -1 (apontando pro céu)
        // O Clamp01 previne valores negativos que quebrariam a AnimationCurve durante a noite
        float sunDotProduct = 0f;
        if (sunLight != null)
        {
            sunDotProduct = Mathf.Clamp01(Vector3.Dot(sunLight.transform.forward, Vector3.down));
        }

        // Dot product isolado da lua para avaliar o moonColor corretamente
        float moonDotProduct = 0f;
        if (moonLight != null)
        {
            moonDotProduct = Mathf.Clamp01(Vector3.Dot(moonLight.transform.forward, Vector3.down));
        }

        // Avalia a curva de intensidade (baseada puramente na geometria do sol)
        float lightIntensity = lightIntensityCurve.Evaluate(sunDotProduct);

        if (sunLight != null)
        {
            sunLight.intensity = Mathf.Lerp(0f, maxSunIntensity, lightIntensity);
            sunLight.color = sunColor.Evaluate(sunDotProduct);
            sunLight.shadows = sunLight.intensity < 0.01f ? LightShadows.None : LightShadows.Soft;
        }

        if (moonLight != null)
        {
            // A lua usa o inverso da intensidade mapeada do sol de forma automática
            moonLight.intensity = Mathf.Lerp(maxMoonIntensity, 0f, lightIntensity);
            moonLight.color = moonColor.Evaluate(moonDotProduct);
            moonLight.shadows = moonLight.intensity < 0.01f ? LightShadows.None : LightShadows.Soft;
        }

        // Toon shaders evaluate URP's main light, so explicitly hand ownership to the moon at night.
        SelectMainLight();

        if (cloudShadowManager != null) cloudShadowManager.dayNightCycle = this;
    }

    private float CalculateSunAngle(bool isDay, float currentHour)
    {
        if (isDay)
        {
            float dayDuration = sunsetTime - sunriseTime;
            float timePassed = currentHour - sunriseTime;
            float percentage = timePassed / dayDuration;
            
            return Mathf.Lerp(0f, 180f, percentage);
        }
        else
        {
            float nightDuration = (24f - sunsetTime) + sunriseTime;
            float timePassed;
            
            if (currentHour >= sunsetTime)
            {
                timePassed = currentHour - sunsetTime;
            }
            else
            {
                timePassed = (24f - sunsetTime) + currentHour;
            }
            
            float percentage = timePassed / nightDuration;
            return Mathf.Lerp(180f, 360f, percentage);
        }
    }
}