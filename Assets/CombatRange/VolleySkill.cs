using UnityEngine;

namespace Hollow.Combat
{
    [CreateAssetMenu(menuName="Combat Range/Spell or missile volley")]
    public sealed class VolleySkill : ProjectileSkill
    {
        [Min(1)] public int count=1;
        [Range(0,120)] public float spread=28;
        [Min(0)] public float stagger=.028f;
        [Tooltip("Sideways bend on the approach, in world units.")] public float bend;
        [Min(0)] public float lobHeight;
        [Min(0)] public float burstRadius;
        public bool pierce;
    }
}
