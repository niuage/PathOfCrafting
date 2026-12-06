using UnityEngine;

[CreateAssetMenu(menuName="Pixel Art/Settings/Cloud Shadow Settings")]
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class CloudShadowSettings : ScriptableObject
{
    public Texture2D cloudNoise;
    [ColorUsage(false,true)]
    public Color ambientColor = new Color(.23f,.27f,.34f);

    [Min(.001f)]
    public float cloudScale = 50;
    public float cloudWorldY = 20;
    public float cloudSpeed = .02f;
    public float cloudContrast = 2;
    [Range(-1,1)]
    public float cloudThreshold = .3f;
    public Vector2 cloudDirection = Vector2.right;
    [Range(0,1)]
    public float cloudShadowMin = .3f;
    [Range(0,45)]
    public float cloudDivergeAngle = 10;
    [Range(1,5)]
    public float cloudPower = 1;
}
