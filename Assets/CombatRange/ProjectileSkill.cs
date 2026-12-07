using UnityEngine;

namespace Hollow.Combat
{
    [CreateAssetMenu(menuName="Combat Range/Straight projectile")]
    public class ProjectileSkill : RangeSkill
    {
        public override Trajectory trajectory => Trajectory.Bolt;

        [Header("Projectile launch")]
        public bool spellbook = true;
        [Min(0)] public float muzzleOffset = .38f;
        [Min(0)] public float pullback = .18f;
    }
}
