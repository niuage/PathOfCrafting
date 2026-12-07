using UnityEngine;

namespace Hollow.Combat
{
    public abstract class MeleeSkill : RangeSkill
    {
        public SpringSettings carrySpring = new();
        [Header("Rest and recovery")]
        [Min(0)] public float restSideOffset = .64f;
        public float restForwardOffset = .08f;
        [Range(0,120)] public float restAngle = 18f;
        [Min(0)] public float bobHeight = .045f;
        [Tooltip("Cycles per second.")] [Min(0)] public float bobFrequency = .8f;
        [Min(.01f)] public float recovery = .19f;
        [Min(.1f)] public float minimumReach = 1;
    }
}
