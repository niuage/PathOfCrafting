using UnityEngine;

namespace Hollow.Combat
{
    public enum FieldArt { Berserk, Vault, Sprint, Stealth, Sentry, ReturnBow, Mirror, Blink, VoidPulse, Tether, Wings, Shades }

    [CreateAssetMenu(menuName="Combat Range/Field skill")]
    public sealed class FieldSkill : RangeSkill
    {
        public FieldArt art;
        public override Trajectory trajectory => Trajectory.Field;
        public bool carriesBook;
        [Tooltip("Optional mesh worn for the lifetime of the effect.")] public Mesh mantle;
        [Min(.05f)] public float duration=1;
        [Min(.02f)] public float pulseInterval=.25f;
        [Min(.05f)] public float radius=2;
        [Range(1,8)] public int count=1;
        [Tooltip("Movement multiplier for sprint or stealth.")] [Min(1)] public float moveMultiplier=1.7f;
        [Tooltip("Stun on a vault landing or on the first strike from stealth.")] [Min(0)] public float stunDuration=.65f;
        [Min(0)] public float jumpHeight=1.9f;
        [Tooltip("Shot fired by a sentry, a mirror or a shade.")] public ProjectileSkill shot;
    }
}
