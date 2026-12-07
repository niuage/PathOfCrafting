using UnityEngine;

namespace Hollow.Combat
{
    public sealed class PracticeDummy : MonoBehaviour
    {
        [SerializeField] internal Transform body;
        [SerializeField, Min(1)] int durability = 100;
        internal const float Radius = .43f;
        public int Health { get; private set; }
        public int Hits { get; private set; }
        float stunUntil;
        internal bool Stunned => Ready && Time.time<stunUntil;
        internal void Stun(float seconds) { stunUntil=Time.time+seconds; }
        internal bool Ready => Health > 0;
        internal float HealthFraction => (float)Health / durability;
        internal Vector3 Chest => transform.position + Vector3.up * .86f;
        internal float LastHit { get; private set; } = -100;
        internal int LastDamage { get; private set; }

        static readonly int Flash = Shader.PropertyToID("_Flash");
        Renderer skin;
        MaterialPropertyBlock block;
        Vector3 kick;
        Quaternion rest;
        float strength, reviveAt;

        void Awake()
        {
            rest = body.localRotation;
            skin = body.GetComponent<Renderer>();
            block = new MaterialPropertyBlock();
            Health = durability;
        }

        internal void Strike(int damage, Vector3 direction, bool heavy)
        {
            Hits++;
            LastHit = Time.time;
            LastDamage = damage;
            Health = Mathf.Max(0,Health-damage);
            kick = Vector3.ProjectOnPlane(direction,Vector3.up).normalized;
            strength = heavy ? 1f : .72f;
            if (!Ready) reviveAt = Time.time + .8f;
            Pose(0);
        }

        void Update()
        {
            if (!Ready && Time.time >= reviveAt) Health = durability;
            Pose(Time.time - LastHit);
        }

        void Pose(float age)
        {
            float recoil = Mathf.Sin(Mathf.Min(age,.45f)*29) * Mathf.Exp(-age*11) * strength;
            float press = strength * Mathf.Clamp01(1-age/.08f);
            float stretch = Mathf.Sin(Mathf.Clamp01((age-.045f)/.16f)*Mathf.PI)*strength;
            float scale = Ready ? Mathf.Lerp(.15f,1,Mathf.Clamp01((Time.time-reviveAt)/.13f)) :
                1-Mathf.SmoothStep(0,1,Mathf.Clamp01((age-.10f)/.20f));
            if (reviveAt == 0) scale = 1;
            body.localScale = scale * new Vector3(1+.42f*press-.12f*stretch,1-.46f*press+.30f*stretch,1+.26f*press);
            body.position = transform.position + kick * (.27f*recoil);
            body.rotation = Quaternion.AngleAxis(29*recoil,Vector3.Cross(Vector3.up,kick)) * transform.rotation * rest;
            if(Stunned) body.rotation*=Quaternion.Euler(0,0,7*Mathf.Sin(Time.time*20));
            block.SetFloat(Flash, Mathf.Clamp01(1-(age-.041f)/.045f));
            skin.SetPropertyBlock(block);
        }
    }
}
