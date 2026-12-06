using UnityEngine;

namespace Hollow.Combat
{
    [CreateAssetMenu(menuName="Combat Range/Axe sweep")]
    public sealed class AxeSkill : MeleeSkill
    {
        public override Trajectory trajectory => Trajectory.Cleave;
        [Header("Axe arc")]
        [Range(1,175)] public float windupAngle = 112;
        [Range(1,175)] public float followThroughAngle = 109;
        [Tooltip("Distance from the wielder to the blade at either end of the arc.")]
        [Min(.5f)] public float tuckedRadius = 1.55f;
        [Min(.05f)] public float idleBladeWidth = .9f;
        [Min(.05f)] public float swingBladeWidth = 1.45f;
        [Tooltip("Contact point in the axe mesh's local coordinates, on the cutting edge.")]
        public Vector3 bladeContact = new(-.40f,0,.67f);
    }
}
