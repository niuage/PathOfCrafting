using UnityEngine;

namespace Hollow.Combat
{
    [CreateAssetMenu(menuName="Combat Range/Skipping projectile")]
    public sealed class SkipstoneSkill : ProjectileSkill
    {
        public override Trajectory trajectory => Trajectory.Skip;
        [Header("Hop and ricochet")]
        [Min(.01f)] public float hopLength = 3.3f;
        [Min(.01f)] public float hopHeight = 1.03f;
        [Min(0)] public float groundClearance = .17f;
        [Min(.05f)] public float bounceLength = .67f;
        [Range(.01f,.5f)] public float bounceRecoveryFraction = .11f;
        [Min(0)] public int redirects = 2;
        [Min(0)] public float redirectRadius = 5.5f;
        [Header("Ground mark")]
        [Min(0)] public float shadowAtGround = .42f;
        [Min(0)] public float shadowAtApex = .27f;
        [Min(0)] public float landingRingRadius = .62f;

        internal float AscendingPhase(float height)
        {
            return (1-Mathf.Sqrt(1-Mathf.Clamp01((height-groundClearance)/hopHeight)))*.5f;
        }
    }
}
