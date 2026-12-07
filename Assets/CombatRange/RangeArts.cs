using System.Collections.Generic;
using UnityEngine;

namespace Hollow.Combat
{
    // Field skills have their own lifetime, so a sentry or mirror survives a weapon swap.
    internal sealed class RangeArts
    {
        sealed class Figure
        {
            public Transform root;
            public MeshFilter mesh;
            public MeshRenderer skin;
            public LineRenderer cord;
            public Vector3 previous;
            public PracticeDummy target;
            public readonly HashSet<PracticeDummy> struck=new();
        }

        sealed class FieldCast
        {
            public FieldSkill skill;
            public Vector3 start, aim, end;
            public float age, next;
            public Figure[] figures;
            public Figure mantle;
        }

        struct Venom
        {
            public PracticeDummy target;
            public RangeSkill skill;
            public int left;
            public float next;
        }

        readonly RangeSkills skills;
        readonly CombatRange range;
        readonly List<FieldCast> casts=new();
        readonly List<Venom> poisons=new();
        readonly Stack<Figure> pool=new();
        readonly MaterialPropertyBlock tint=new();
        FieldCast ambush;
        Vector3 Hand=>range.player.Hand;

        internal RangeArts(RangeSkills system,CombatRange arena) { skills=system; range=arena; }

        public bool IsActive(FieldSkill skill)
        {
            foreach(var c in casts) if(c.skill==skill) return true;
            return false;
        }

        Figure Rent(FieldSkill skill,Vector3 start)
        {
            Figure f;
            if(pool.Count>0) f=pool.Pop();
            else
            {
                var go=skills.NewModel("Summoned figure");
                f=new Figure {root=go.transform, mesh=go.GetComponent<MeshFilter>(),skin=go.GetComponent<MeshRenderer>()};
                var ribbon=new GameObject("Void strand");
                ribbon.transform.SetParent(go.transform,false);
                f.cord=ribbon.AddComponent<LineRenderer>();
                f.cord.sharedMaterial=range.impactMaterial;
                f.cord.useWorldSpace=true;
                f.cord.numCapVertices=2;
                f.cord.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            f.mesh.sharedMesh=skill.model;
            f.skin.enabled=skill.model!=null;
            tint.Clear();
            if(skill.art==FieldArt.Mirror || skill.art==FieldArt.Shades)
                tint.SetColor("_Pigment",skill.ink.linear);
            f.skin.SetPropertyBlock(tint);
            f.cord.enabled=skill.art==FieldArt.Tether || skill.art==FieldArt.Wings;
            if (f.cord.enabled)
            {
                f.cord.positionCount=19;
                f.cord.startWidth=skill.trailWidth*2.4f;
                f.cord.endWidth=skill.trailWidth*.55f;
                f.cord.startColor=new Color(.10f,.025f,.18f).linear;
                f.cord.endColor=skill.ink.linear;
            }
            f.previous=start; f.target=null; f.struck.Clear();
            f.root.SetPositionAndRotation(start,Quaternion.identity);
            f.root.localScale=Vector3.one;
            f.root.gameObject.SetActive(true);
            return f;
        }

        void Finish(FieldCast c)
        {
            foreach(var f in c.figures)
            {
                f.root.gameObject.SetActive(false);
                pool.Push(f);
            }
            if(ambush==c) ambush=null;
            if(c.mantle!=null) { c.mantle.root.gameObject.SetActive(false); pool.Push(c.mantle); }
        }

        public void Cast(FieldSkill skill,Vector3 aim,float distance)
        {
            for(int i=casts.Count-1;i>=0;i--)
                if(casts[i].skill==skill) { Finish(casts[i]); casts.RemoveAt(i); }

            float reach=Mathf.Min(distance,skill.reach);
            Vector3 end=Hand+aim*reach;
            FieldCast c=new FieldCast {skill=skill,start=Hand,end=end,aim=aim,next=skill.windup};
            int count=skill.art switch {
                FieldArt.Berserk or FieldArt.Sentry or FieldArt.Shades or FieldArt.Wings => skill.count,
                FieldArt.ReturnBow or FieldArt.Mirror or FieldArt.Tether or FieldArt.VoidPulse => 1,
                _=>0 };
            c.figures=new Figure[count];
            for(int i=0;i<count;i++) c.figures[i]=Rent(skill,Hand);
            if(skill.mantle)
            {
                c.mantle=Rent(skill,Hand);
                c.mantle.mesh.sharedMesh=skill.mantle;
                c.mantle.skin.enabled=true; c.mantle.cord.enabled=false;
            }
            casts.Add(c);
            switch(skill.art)
            {
                case FieldArt.Vault:
                    range.player.BeginVault(end,skill.duration,skill.jumpHeight);
                    GroundRing(end,skill,.55f);
                    break;
                case FieldArt.Blink:
                    GroundRing(c.start,skill,.94f);
                    range.player.Blink(end);
                    GroundRing(Hand,skill,skill.radius);
                    Area(Hand,skill,false);
                    break;
                case FieldArt.Sprint:
                    range.player.Boost(skill.duration,skill.moveMultiplier);
                    GroundRing(Hand,skill,.7f);
                    break;
                case FieldArt.Stealth:
                    ambush=c;
                    range.player.Veil(skill.duration);
                    range.player.Boost(skill.duration,skill.moveMultiplier);
                    range.ink.Puff(Hand,Vector3.zero,6);
                    break;
                case FieldArt.VoidPulse:
                    GroundRing(end,skill,skill.radius);
                    break;
                case FieldArt.Mirror:
                    c.start=Hand+Vector3.Cross(Vector3.up,aim)*skill.radius;
                    GroundRing(c.start,skill,.8f);
                    break;
            }
            Position(c,0);
        }

        public int ConsumeAmbush(PracticeDummy target)
        {
            if(ambush==null) return 0;
            FieldSkill skill=ambush.skill;
            ambush=null;
            range.player.Veil(0);
            target.Stun(skill.stunDuration);
            return skill.damage;
        }

        public void Poison(PracticeDummy dummy,RangeSkill skill)
        {
            // Refresh a single dose on repeat contact; each target keeps its own clock.
            for(int i=0;i<poisons.Count;i++)
                if(poisons[i].target==dummy)
                {
                    var dose=poisons[i]; dose.left=skill.poisonTicks; dose.skill=skill; poisons[i]=dose;
                    return;
                }
            poisons.Add(new Venom {target=dummy,skill=skill,left=skill.poisonTicks,next=Time.time+skill.tickInterval});
        }

        public void Echo(ProjectileSkill shot,Vector3 heading,float distance)
        {
            foreach(var c in casts)
                if(c.skill.art==FieldArt.Mirror)
                {
                    Vector3 point=Hand+heading*distance;
                    Fire(shot,MirrorMouth(c),point);
                    c.next=c.age+c.skill.pulseInterval;
                }
        }

        static Vector3 MirrorMouth(FieldCast c) =>
            c.mantle!=null ? c.mantle.root.position+Vector3.up*.12f : c.figures[0].root.position+Vector3.up*.83f;

        void Fire(ProjectileSkill shot,Vector3 from,Vector3 point,int? damage=null)
        {
            Vector3 d=Vector3.ProjectOnPlane(point-from,Vector3.up);
            if(shot && d.sqrMagnitude>.001f) skills.Launch(shot,d.normalized,d.magnitude,from,damage);
        }

        void GroundRing(Vector3 point,FieldSkill skill,float radius)
            =>range.ink.Ring(new Vector3(point.x,.035f,point.z),skill.ink,radius);

        void Area(Vector3 point,FieldSkill skill,bool stun)
        {
            foreach(var d in range.targets)
            {
                Vector3 delta=Vector3.ProjectOnPlane(d.Chest-point,Vector3.up);
                if(!d.Ready || delta.magnitude>skill.radius+PracticeDummy.Radius) continue;
                if(stun) d.Stun(skill.stunDuration);
                skills.Damage(d,skill,delta.sqrMagnitude>.0001f ? delta.normalized : Vector3.forward,skill.damage);
            }
        }

        PracticeDummy Nearest(Vector3 point,Vector3 source,float reach)
        {
            PracticeDummy best=null;
            float bestDistance=float.PositiveInfinity;
            foreach(var d in range.targets)
            {
                if(!d.Ready || (d.Chest-source).sqrMagnitude>reach*reach) continue;
                float distance=(d.Chest-point).sqrMagnitude;
                if(distance<bestDistance) { best=d; bestDistance=distance; }
            }
            return best;
        }

        public void Advance(float dt)
        {
            for(int i=poisons.Count-1;i>=0;i--)
            {
                var p=poisons[i];
                if(p.target.Ready && Time.time>=p.next)
                {
                    p.next+=p.skill.tickInterval; p.left--;
                    skills.Damage(p.target,p.skill,Vector3.up,p.skill.tickDamage,false);
                }
                if(!p.target.Ready || p.left<=0) poisons.RemoveAt(i); else poisons[i]=p;
            }

            // The returning bow and rotating axe heads use swept segments at the same rate as shots.
            int steps=Mathf.Max(1,Mathf.CeilToInt(dt*120));
            for(int i=casts.Count-1;i>=0;i--)
            {
                FieldCast c=casts[i];
                for(int step=0;step<steps && c.age<c.skill.duration;step++)
                {
                    float old=c.age;
                    c.age=Mathf.Min(c.age+dt/steps,c.skill.duration);
                    Position(c,c.age-old);
                    if(c.age>=c.next)
                    {
                        Pulse(c);
                        c.next+=c.skill.pulseInterval;
                    }
                }
                if(c.age>=c.skill.duration)
                {
                    if(c.skill.art==FieldArt.Vault)
                    {
                        GroundRing(Hand,c.skill,c.skill.radius); Area(Hand,c.skill,true);
                        range.ink.Puff(range.player.transform.position,Vector3.zero,8);
                    }
                    Finish(c); casts.RemoveAt(i);
                }
            }
        }

        void Pulse(FieldCast c)
        {
            FieldSkill s=c.skill;
            switch(s.art)
            {
                case FieldArt.Mirror:
                case FieldArt.Sentry:
                case FieldArt.Shades:
                    foreach(var f in c.figures)
                    {
                        Vector3 from=f.root.position+Vector3.up*(s.art==FieldArt.Sentry ? .08f : .70f);
                        if(s.art==FieldArt.Mirror) from=MirrorMouth(c);
                        var target=s.art==FieldArt.Sentry ? f.target :
                            Nearest(Hand+range.player.Aim*range.player.AimDistance,from,s.reach);
                        if(target) Fire(s.shot,from,target.Chest,s.damage);
                    }
                    break;
                case FieldArt.VoidPulse:
                    Area(c.end,s,false); GroundRing(c.end,s,s.radius);
                    break;
                case FieldArt.Tether:
                case FieldArt.Wings:
                    foreach(var f in c.figures) if(f.target && f.target.Ready)
                        skills.Damage(f.target,s,(f.target.Chest-Hand).normalized,s.damage);
                    break;
                case FieldArt.Berserk:
                    foreach(var f in c.figures) f.struck.Clear();
                    break;
                case FieldArt.Sprint:
                    range.ink.Puff(range.player.transform.position,-range.player.Aim,2);
                    break;
            }
        }

        void Position(FieldCast c,float dt)
        {
            var s=c.skill;
            float t=c.age/s.duration;
            if(c.mantle!=null && s.art!=FieldArt.Mirror)
            {
                c.mantle.root.SetPositionAndRotation(Hand,Quaternion.LookRotation(range.player.Aim));
                c.mantle.root.localScale=new Vector3(1+.18f*Mathf.Sin(c.age*13),1,1);
            }
            Vector3 side=Vector3.Cross(Vector3.up,c.aim);
            for(int i=0;i<c.figures.Length;i++)
            {
                var f=c.figures[i];
                float phase=2*Mathf.PI*i/c.figures.Length;
                Vector3 at=f.previous;
                switch(s.art)
                {
                    case FieldArt.Berserk:
                        Vector3 radial=Quaternion.AngleAxis(c.age*s.speed+phase*Mathf.Rad2Deg,Vector3.up)*c.aim;
                        at=Hand+radial*Mathf.Lerp(.75f,s.radius,Mathf.Clamp01(c.age/s.windup));
                        f.root.rotation=Quaternion.LookRotation(radial);
                        Sweep(f,c,at,dt);
                        break;
                    case FieldArt.ReturnBow:
                        float arc=Mathf.Sin(Mathf.PI*t);
                        at=Vector3.Lerp(c.start,Hand,t)+c.aim*(Vector3.Distance(c.start,c.end)*arc)
                            +side*(s.radius*Mathf.Sin(2*Mathf.PI*t));
                        f.root.rotation=Quaternion.Euler(0,c.age*s.speed,0);
                        if(t>=.5f && (c.age-dt)/s.duration<.5f) f.struck.Clear();
                        Sweep(f,c,at,dt);
                        break;
                    case FieldArt.Sentry:
                        at=c.end+side*((i-(c.figures.Length-1)*.5f)*s.radius);
                        at.y=.68f+.08f*Mathf.Sin(c.age*6+phase);
                        f.target=Nearest(at,at,s.reach);
                        if(f.target) f.root.rotation=Quaternion.LookRotation((f.target.Chest-at).normalized);
                        break;
                    case FieldArt.Mirror:
                        at=c.start-Vector3.up*.82f;
                        f.root.rotation=range.player.body.rotation;
                        if(c.mantle!=null)
                        {
                            c.mantle.root.SetPositionAndRotation(at+f.root.rotation*new Vector3(.52f,.96f,-.48f),
                                Quaternion.LookRotation(range.player.Aim)*Quaternion.Euler(-13,0,0));
                            c.mantle.root.localScale=Vector3.one*.85f;
                        }
                        break;
                    case FieldArt.Shades:
                        Vector3 goal=Hand+Quaternion.AngleAxis(phase*Mathf.Rad2Deg+c.age*28,Vector3.up)*Vector3.forward*s.radius;
                        at=Vector3.Lerp(at,goal,1-Mathf.Exp(-dt*7));
                        at.y=.22f+.14f*Mathf.Sin(c.age*6+phase);
                        f.root.localScale=Vector3.one*.68f;
                        break;
                    case FieldArt.VoidPulse:
                        at=c.end; at.y=.38f;
                        f.root.localScale=Vector3.one*(.3f+.22f*Mathf.Sin(Mathf.PI*t));
                        f.root.rotation=Quaternion.Euler(0,c.age*260,0);
                        break;
                    case FieldArt.Tether:
                    case FieldArt.Wings:
                        Vector3 aim=range.player.Aim;
                        float lane=i-(c.figures.Length-1)*.5f;
                        Vector3 focus=Hand+Quaternion.AngleAxis(lane*26,Vector3.up)*aim*Mathf.Min(s.reach,range.player.AimDistance);
                        var victim=Nearest(focus,Hand,s.reach);
                        f.target=victim && (victim.Chest-focus).sqrMagnitude<s.radius*s.radius ? victim : null;
                        Vector3 tip=f.target ? f.target.Chest : focus;
                        at=Vector3.Lerp(Hand,tip,Mathf.SmoothStep(0,1,Mathf.Min(c.age/s.windup,(s.duration-c.age)/s.windup)));
                        Vector3 lateral=Vector3.Cross(Vector3.up,(tip-Hand).normalized);
                        for(int j=0;j<f.cord.positionCount;j++)
                        {
                            float u=(float)j/(f.cord.positionCount-1);
                            float bend=Mathf.Sin(Mathf.PI*u)*(lane*.43f+.45f*Mathf.Sin(c.age*13-u*9+phase));
                            f.cord.SetPosition(j,Vector3.Lerp(Hand,at,u)+lateral*bend);
                        }
                        f.root.localScale=Vector3.one*.55f;
                        break;
                }
                f.root.position=at;
                f.previous=at;
            }
        }

        void Sweep(Figure f,FieldCast c,Vector3 at,float dt)
        {
            Vector3 delta=at-f.previous;
            if(dt<=0 || delta.sqrMagnitude<.000001f) return;
            range.ink.Trail(f.previous,at,c.skill.ink,c.skill.trailWidth,c.skill.trailLifetime);
            foreach(var d in range.targets)
            {
                if(!d.Ready || f.struck.Contains(d)) continue;
                float t=Mathf.Clamp01(Vector3.Dot(d.Chest-f.previous,delta)/delta.sqrMagnitude);
                if(Vector3.Distance(d.Chest,f.previous+delta*t)>c.skill.hitRadius+PracticeDummy.Radius) continue;
                f.struck.Add(d);
                skills.Damage(d,c.skill,delta.normalized,c.skill.damage);
            }
        }
    }
}

