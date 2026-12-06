using UnityEngine;

namespace Hollow.Combat
{
    [CreateAssetMenu(menuName="Combat Range/Paired weaving projectile")]
    public sealed class WeaveSkill : ProjectileSkill
    {
        public override Trajectory trajectory => Trajectory.Weave;
        public override float SecondDelay => stagger;
        [Header("Weave")]
        [Min(0)] public float stagger = .038f;
        [Min(0)] public float shoulderOffset = .29f;
        [Min(0)] public float waveWidth = .85f;
        [Min(.1f)] public float minimumCrossingDistance = 1;
    }
}
