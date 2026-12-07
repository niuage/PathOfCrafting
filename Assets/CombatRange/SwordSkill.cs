using UnityEngine;

namespace Hollow.Combat
{
    [CreateAssetMenu(menuName="Combat Range/Twin stab")]
    public sealed class SwordSkill : MeleeSkill
    {
        public override Trajectory trajectory => Trajectory.Thrust;
        public override float SecondDelay => stagger;
        [Header("Sword thrust")]
        public bool paired=true;
        [Min(0)] public float stagger = .115f;
        [Min(0)] public float pullback = .66f;
        [Min(0)] public float minimumThrustTime = .115f;
        [Range(.01f,.49f)] public float stretchRiseFraction = .25f;
        [Range(.5f,.99f)] public float stretchReleaseFraction = .76f;
        [Min(.05f)] public float finishLength = 1.12f;
        [Min(0)] public float returnArc = .63f;
        [Range(0,90)] public float returnAngle = 24;
        [Tooltip("Tip position along the unscaled blade mesh.")] [Min(0)] public float tipOffset = 1.1f;
    }
}
