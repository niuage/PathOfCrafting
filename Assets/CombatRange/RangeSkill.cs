using UnityEngine;

namespace Hollow.Combat
{
    public enum Trajectory { Bolt, Skip, Weave, Cleave, Thrust, Field }

    public abstract class RangeSkill : ScriptableObject
    {
        public abstract Trajectory trajectory { get; }
        public virtual float SecondDelay => 0;
        public string title;
        [TextArea(1,2)] public string hint;
        public Mesh model;
        [Tooltip("Optional weapon carried while this skill is selected, such as a bow.")] public Mesh focusModel;
        public Color ink = Color.white;

        [Header("Cast")]
        [Min(.01f)] public float windup = .08f;
        [Min(.05f)] public float interval = .35f;
        [Min(.5f)] public float reach = 10;
        [Tooltip("Units per second for shots and thrusts. Degrees per second for the axe.")]
        [Min(1)] public float speed = 23;
        [Min(1)] public int damage = 15;

        [Header("Squash and stretch")]
        [Tooltip("Scales along the mesh's length. 1 is its authored length.")]
        [Min(.05f)] public float restLength = .86f;
        [Min(.05f)] public float windupLength = .55f;
        [Min(.05f)] public float attackLength = 1.37f;
        [Tooltip("Fraction of windup spent holding the fully compressed pose.")]
        [Range(0,.85f)] public float squashHold = .12f;
        [Tooltip("How much shortening widens the mesh. Zero keeps its width fixed.")]
        [Range(0,1)] public float widthCompensation = .5f;

        [Header("Trail and contact")]
        [Min(0)] public float trailWidth = .092f;
        [Min(.01f)] public float trailLifetime = .09f;
        [Min(0)] public float hitRadius = .18f;
        [Min(0)] public float hitPause = .022f;
        [Min(0)] public float impactSize = 1;
        [Range(0,24)] public int impactFlecks = 6;
        [Min(0)] public float cameraKick = .046f;

        [Header("Poison on hit")]
        [Min(0)] public int poisonTicks;
        [Min(1)] public int tickDamage=3;
        [Min(.05f)] public float tickInterval=.28f;
    }
}
