using System.Collections.Generic;
using UnityEngine;

namespace Hollow.Combat
{
    public sealed class RangeSkills : MonoBehaviour
    {
        public RangeSkill[] loadout;
        public Material carved;
        public Mesh footprint;
        public SpellbookRig spellbook=new();
        public bool springFollow=true;
        public int Selected { get; private set; }
        public RangeSkill Current => loadout[Selected];
        public float ReadyFraction => 1-Mathf.Clamp01((ReadyAt(Current)-Time.time)/Current.interval);

        sealed class Stroke
        {
            public Transform view, shadow;
            public MeshFilter mesh;
            public RangeSkill skill;
            public Vector3 origin, forward, side, previous, end, target, fixedOrigin, chargeStart;
            public float spreadAngle;
            public int bookGeneration;
            public int damage;
            public bool detached, fromBook;
            public float age, distance, convergence, lane, delay, pause, hopOffset;
            public bool released, returning;
            public int bounces;
            public readonly HashSet<PracticeDummy> struck = new();
        }

        readonly List<Stroke> active = new();
        readonly Stack<Stroke> free = new();
        readonly Transform[] held = new Transform[2];
        PracticeMotor wielder;
        CombatRange arena;
        readonly Dictionary<RangeSkill,float> cooldowns=new();
        float nextAction;
        float ReadyAt(RangeSkill skill) => cooldowns.TryGetValue(skill,out float at) ? at : 0;
        float handedness = 1;
        readonly EquipmentSpring carrier=new();
        readonly SpringSettings defaultSpring=new();
        RangeArts arts;
        Transform focus;
        MeshFilter focusMesh;

        internal void Initialize(CombatRange range)
        {
            arena = range;
            wielder = range.player;
            for (int i=0;i<held.Length;i++) held[i]=NewModel("Readied weapon").transform;
            spellbook.Initialize(NewModel("Flying grimoire").transform,NewModel("Readied spell").transform);
            arts=new RangeArts(this,range);
            focus=NewModel("Carried focus").transform;
            focusMesh=focus.GetComponent<MeshFilter>();
            Follow(0);
        }

        internal GameObject NewModel(string label)
        {
            var obj=new GameObject(label,typeof(MeshFilter),typeof(MeshRenderer));
            obj.transform.SetParent(transform,false);
            obj.GetComponent<MeshRenderer>().sharedMaterial=carved;
            return obj;
        }

        public void Select(int index)
        {
            if (index<0 || index>=loadout.Length) return;
            Selected=index;
        }

        public bool TryCast(Vector3 heading, float aimDistance)
        {
            heading.y=0;
            if (Time.time<nextAction || Time.time<ReadyAt(Current) || heading.sqrMagnitude<.0001f) return false;
            // A held input starts the next melee cast as soon as both hands have docked.
            if (Current is MeleeSkill)
                foreach (var stroke in active)
                    if (stroke.skill==Current) return false;
            heading.Normalize();
            var skill=Current;
            nextAction=Time.time+Mathf.Min(skill.windup,.09f);
            if(skill is FieldSkill mirror && mirror.art==FieldArt.Mirror && arts.IsActive(mirror) && mirror.shot)
            {
                Launch(mirror.shot,heading,aimDistance,null);
                arts.Echo(mirror.shot,heading,aimDistance);
                cooldowns[skill]=Time.time+mirror.shot.interval;
                wielder.CastPose(); arena.sound.Cast(mirror.shot.trajectory);
                return true;
            }
            cooldowns[skill]=Time.time+skill.interval;
            if (skill is FieldSkill field)
                arts.Cast(field,heading,aimDistance);
            else
            {
                Launch(skill,heading,aimDistance,null);
                if (skill is ProjectileSkill projectile) arts.Echo(projectile,heading,aimDistance);
            }
            if (skill is AxeSkill) handedness=-handedness;
            wielder.CastPose();
            arena.sound.Cast(skill.trajectory);
            return true;
        }

        internal void Launch(RangeSkill skill,Vector3 heading,float distance,Vector3? origin,int? damage=null)
        {
            var volley=skill as VolleySkill;
            bool pair=(skill is SwordSkill sword && sword.paired) || skill is WeaveSkill;
            int count=volley ? volley.count : pair ? 2 : 1;
            for (int i=0;i<count;i++)
            {
                float lane=count==1 ? handedness : 2f*i/(count-1)-1;
                float angle=volley && count>1 ? lane*volley.spread*.5f : 0;
                Begin(skill,heading,distance,lane,i*(volley ? volley.stagger : skill.SecondDelay),angle,origin,damage??skill.damage);
            }
        }

        void Begin(RangeSkill skill, Vector3 heading, float aimDistance, float lane, float delay,float angle,Vector3? origin,int damage)
        {
            Stroke s;
            if (free.Count>0) s=free.Pop();
            else
            {
                var obj=NewModel("Attack");
                var shade=NewModel("Skipstone shadow");
                shade.GetComponent<MeshFilter>().sharedMesh=footprint;
                shade.GetComponent<MeshRenderer>().sharedMaterial=arena.impactMaterial;
                s=new Stroke { view=obj.transform, mesh=obj.GetComponent<MeshFilter>(), shadow=shade.transform };
            }
            s.skill=skill; s.age=s.distance=s.pause=0;
            s.released=s.returning=false; s.bounces=0; s.struck.Clear();
            s.forward=heading; s.side=Vector3.Cross(Vector3.up,heading); s.lane=lane;
            s.detached=origin.HasValue;
            s.damage=damage;
            s.fixedOrigin=origin.GetValueOrDefault();
            s.spreadAngle=angle;
            s.target=(origin??wielder.Hand)+heading*aimDistance;
            s.fromBook=!s.detached && skill is ProjectileSkill shot && shot.spellbook;
            if (s.fromBook)
            {
                s.bookGeneration=spellbook.Generation; s.chargeStart=spellbook.ChargePosition;
                s.fixedOrigin=spellbook.Mouth; spellbook.Take(skill);
            }
            s.convergence=Mathf.Clamp(aimDistance,.05f,skill.reach); s.delay=delay;
            s.mesh.sharedMesh=skill.model;
            s.view.gameObject.SetActive(true);
            s.shadow.gameObject.SetActive(false);
            Prepare(s,0);
            active.Add(s);
        }

        internal void Advance(float dt)
        {
            arts.Advance(dt);
            // Subdivide angular and curved sweeps too. A thin target remains hittable at low frame rates.
            int steps=Mathf.Max(1,Mathf.CeilToInt(dt*120));
            for (int n=0;n<steps;n++)
            {
                for (int i=active.Count-1;i>=0;i--)
                {
                    Stroke s=active[i];
                    if (!Step(s,dt/steps))
                    {
                        s.view.gameObject.SetActive(false);
                        s.shadow.gameObject.SetActive(false);
                        active.RemoveAt(i);
                        free.Push(s);
                    }
                }
            }
            UpdateHeld();
        }

        internal void Follow(float dt)
        {
            var melee=Current as MeleeSkill;
            carrier.Step(wielder.Hand,wielder.Aim,melee ? melee.carrySpring : defaultSpring,dt,springFollow && melee);
            spellbook.Step(wielder,Current,dt,springFollow);
            focus.gameObject.SetActive(Current.focusModel);
            if(Current.focusModel)
            {
                focusMesh.sharedMesh=Current.focusModel;
                focus.SetPositionAndRotation(carrier.Position+carrier.Forward*.64f,Quaternion.LookRotation(carrier.Forward));
            }
        }

        struct WeaponPose
        {
            // Offset is measured from the moving hand. Rotation is in world space.
            public Vector3 offset, scale;
            public Quaternion rotation;

            public static WeaponPose Blend(WeaponPose from,WeaponPose to,float t)
            {
                return new WeaponPose {
                    offset=Vector3.Slerp(from.offset,to.offset,t),
                    rotation=Quaternion.Slerp(from.rotation,to.rotation,t),
                    scale=Vector3.Lerp(from.scale,to.scale,t)
                };
            }
        }

        void Apply(Transform model, WeaponPose pose)
        {
            model.SetPositionAndRotation(wielder.Hand+pose.offset,pose.rotation);
            model.localScale=pose.scale;
        }

        void UpdateHeld()
        {
            var melee=Current as MeleeSkill;
            int count=melee is SwordSkill sword && sword.paired ? 2 : melee ? 1 : 0;
            for (int i=0;i<held.Length;i++)
            {
                float lane=count==1 ? handedness : i==0 ? -1 : 1;
                bool visible=i<count;
                foreach (var stroke in active)
                    if (stroke.skill==melee && (count==1 || stroke.lane==lane)) visible=false;
                var model=held[i];
                model.gameObject.SetActive(visible);
                if (!visible) continue;
                model.GetComponent<MeshFilter>().sharedMesh=melee.model;
                Apply(model,Dock(melee,lane));
            }
        }

        static Vector3 Yaw(Vector3 heading,float angle) => Quaternion.AngleAxis(angle,Vector3.up)*heading;
        static float Smooth(float x) => x*x*(3-2*x);

        static Vector3 Scale(RangeSkill skill,float length)
        {
            float width=Mathf.Pow(length,-skill.widthCompensation);
            return new Vector3(width,width,length);
        }

        static Quaternion Orientation(Vector3 heading,float lane,bool axe)
        {
            var rotation=Quaternion.LookRotation(heading,Vector3.up);
            // Turn over the axe during recovery so its bevel leads the next sweep.
            if (axe && lane<0) rotation*=Quaternion.AngleAxis(180,Vector3.forward);
            return rotation;
        }

        static WeaponPose RestPose(MeleeSkill skill,Vector3 forward,float lane)
        {
            float bob=skill.bobHeight*Mathf.Sin(Time.time*2*Mathf.PI*skill.bobFrequency+lane);
            Vector3 side=Vector3.Cross(Vector3.up,forward);
            Vector3 scale=Scale(skill,skill.restLength);
            if (skill is AxeSkill axe) scale.x=axe.idleBladeWidth;
            return new WeaponPose {
                offset=side*(lane*skill.restSideOffset)+forward*skill.restForwardOffset+Vector3.up*bob,
                rotation=Orientation(Yaw(forward,lane*skill.restAngle),lane,skill is AxeSkill),
                scale=scale
            };
        }

        WeaponPose Dock(MeleeSkill skill,float lane)
        {
            var pose=RestPose(skill,carrier.Forward,lane);
            pose.offset+=carrier.Position-wielder.Hand;
            Vector3 flat=Vector3.ProjectOnPlane(pose.offset,Vector3.up);
            float clearance=skill.restSideOffset*.82f;
            if(flat.sqrMagnitude<clearance*clearance && flat.sqrMagnitude>.00001f)
                pose.offset+=flat.normalized*(clearance-flat.magnitude);
            return pose;
        }

        static WeaponPose AxePose(Stroke s,AxeSkill axe,float t)
        {
            float accent=Mathf.Sin(Mathf.PI*t);
            Vector3 dir=Yaw(s.forward,Mathf.Lerp(axe.windupAngle,-axe.followThroughAngle,Smooth(t))*s.lane);
            float reach=Mathf.Clamp(s.convergence,Mathf.Min(axe.minimumReach,axe.reach),axe.reach);
            float radius=Mathf.Lerp(axe.tuckedRadius,reach,accent);
            var rotation=Orientation(dir,s.lane,true);
            Vector3 scale=Scale(axe,Mathf.Lerp(axe.windupLength,axe.attackLength,accent));
            scale.x=Mathf.Lerp(axe.idleBladeWidth,axe.swingBladeWidth,accent);
            // Drive the cutting edge along the arc. Handle length has no bearing on reach.
            return new WeaponPose { offset=dir*radius-rotation*Vector3.Scale(axe.bladeContact,scale),
                rotation=rotation, scale=scale };
        }

        static void Pose(Stroke s,Vector3 at,Vector3 facing,float length)
        {
            s.view.SetPositionAndRotation(at,Quaternion.LookRotation(facing,Vector3.up));
            s.view.localScale=Scale(s.skill,length);
        }

        void Prepare(Stroke s,float t)
        {
            float compression=Smooth(Mathf.Clamp01(t/(1-s.skill.squashHold)));
            if (s.skill is AxeSkill axe)
            {
                Apply(s.view,WeaponPose.Blend(Dock(axe,s.lane),AxePose(s,axe,0),compression));
                return;
            }
            if (s.skill is SwordSkill sword)
            {
                var rest=Dock(sword,s.lane);
                var loaded=new WeaponPose {
                    offset=s.side*(s.lane*sword.restSideOffset)+s.forward*(sword.restForwardOffset-sword.pullback),
                    rotation=Quaternion.LookRotation(s.forward), scale=Scale(sword,sword.windupLength)
                };
                Apply(s.view,WeaponPose.Blend(rest,loaded,compression));
                return;
            }
            var shot=(ProjectileSkill)s.skill;
            float side=shot is WeaveSkill weave ? weave.shoulderOffset*s.lane : 0;
            Vector3 at=wielder.Hand+s.side*side+s.forward*(shot.muzzleOffset-shot.pullback*compression);
            if (s.fromBook)
            {
                if(s.bookGeneration==spellbook.Generation) s.fixedOrigin=spellbook.Mouth;
                at=Vector3.Lerp(s.chargeStart,s.fixedOrigin+s.side*side,compression);
            }
            if (s.detached) at=s.fixedOrigin+s.side*side;
            Pose(s,at,s.forward,Mathf.Lerp(shot.restLength,shot.windupLength,compression));
        }

        bool Step(Stroke s,float dt)
        {
            if (s.pause>0) { s.pause-=dt; return true; }
            float release=s.delay+s.skill.windup;
            s.age+=dt;
            if (s.age<release)
            {
                Prepare(s,Mathf.Clamp01((s.age-s.delay)/s.skill.windup));
                return true;
            }
            if (!s.released)
            {
                Prepare(s,1);
                s.released=true;
                s.origin=s.view.position;
                if (s.skill is ProjectileSkill)
                {
                    Vector3 center=s.origin;
                    if (s.skill is WeaveSkill weave) center-=s.side*(weave.shoulderOffset*s.lane);
                    Vector3 delta=Vector3.ProjectOnPlane(s.target-center,Vector3.up);
                    if (delta.sqrMagnitude>.0025f)
                    {
                        s.forward=Yaw(delta.normalized,s.spreadAngle);
                        s.side=Vector3.Cross(Vector3.up,s.forward);
                        s.convergence=Mathf.Clamp(delta.magnitude,.05f,s.skill.reach);
                    }
                    if(s.fromBook && s.bookGeneration==spellbook.Generation) spellbook.Release(s.skill);
                }
                if (s.skill is SkipstoneSkill skip) s.hopOffset=skip.AscendingPhase(s.origin.y);
                s.previous=s.origin;
                if (s.skill is SwordSkill sword) s.previous=s.view.TransformPoint(Vector3.forward*sword.tipOffset);
                if (s.skill is AxeSkill axe) s.previous=s.view.TransformPoint(axe.bladeContact);
                dt=Mathf.Min(dt,s.age-release);
            }
            float elapsed=s.age-release;
            switch (s.skill.trajectory)
            {
                case Trajectory.Cleave: return Swing(s,elapsed);
                case Trajectory.Thrust: return Stab(s,elapsed);
                default: return Fly(s,dt);
            }
        }

        bool Swing(Stroke s,float elapsed)
        {
            var axe=(AxeSkill)s.skill;
            float duration=(axe.windupAngle+axe.followThroughAngle)/axe.speed;
            float t=Mathf.Clamp01(elapsed/duration);
            var pose=AxePose(s,axe,t);
            // Include the final swept segment even if the simulation step crosses the phase boundary.
            if (!s.returning)
            {
                Apply(s.view,pose);
                Vector3 head=s.view.TransformPoint(axe.bladeContact);
                Vector3 tangent=Vector3.Cross(Vector3.up,s.view.forward)*-s.lane;
                HitAll(s,s.previous,head,axe.hitRadius,tangent);
                arena.ink.Trail(s.previous,head,axe.ink,axe.trailWidth,axe.trailLifetime);
                s.previous=head;
                if (t<1) return true;
                s.returning=true;
            }
            float back=Mathf.Clamp01((elapsed-duration)/axe.recovery);
            var dock=Dock(axe,-s.lane);
            Apply(s.view,WeaponPose.Blend(pose,dock,Smooth(back)));
            return back<1;
        }

        bool Stab(Stroke s,float elapsed)
        {
            var sword=(SwordSkill)s.skill;
            float reach=Mathf.Clamp(s.convergence,Mathf.Min(sword.minimumReach,sword.reach),sword.reach);
            float duration=Mathf.Max(sword.minimumThrustTime,reach/sword.speed);
            float t=Mathf.Clamp01(elapsed/duration);
            if (!s.returning)
            {
                Vector3 at=s.origin+s.forward*(reach*t*t*(2-t))-s.side*(s.lane*sword.restSideOffset*Smooth(t));
                float rise=Smooth(Mathf.Clamp01(t/sword.stretchRiseFraction));
                float release=Smooth(Mathf.InverseLerp(sword.stretchReleaseFraction,1,t));
                float length=Mathf.Lerp(Mathf.Lerp(sword.windupLength,sword.attackLength,rise),sword.finishLength,release);
                Pose(s,at,s.forward,length);
                Vector3 tip=s.view.TransformPoint(Vector3.forward*sword.tipOffset);
                HitAll(s,s.previous,tip,sword.hitRadius,s.forward);
                arena.ink.Trail(s.previous,tip,sword.ink,sword.trailWidth,sword.trailLifetime);
                s.previous=tip;
                if (t<1) return true;
                s.end=at;
                s.returning=true;
            }
            float back=Mathf.Clamp01((elapsed-duration)/sword.recovery);
            float arc=Mathf.Sin(back*Mathf.PI)*s.lane;
            var dock=Dock(sword,s.lane);
            Vector3 p=Vector3.Lerp(s.end,wielder.Hand+dock.offset,Smooth(back))+s.side*(arc*sword.returnArc);
            var facing=Quaternion.Slerp(Quaternion.LookRotation(s.forward),dock.rotation,Smooth(back));
            s.view.SetPositionAndRotation(p,Quaternion.AngleAxis(arc*sword.returnAngle,Vector3.up)*facing);
            s.view.localScale=Scale(sword,Mathf.Lerp(sword.finishLength,sword.restLength,Smooth(back)));
            return back<1;
        }

        bool Fly(Stroke s,float dt)
        {
            var volley=s.skill as VolleySkill;
            float limit=volley && volley.lobHeight>0 ? s.convergence : s.skill.reach;
            float travel=Mathf.Min(s.skill.speed*dt,limit-s.distance);
            s.distance+=travel;
            Vector3 p=s.origin+s.forward*s.distance;
            float length=s.skill.attackLength;
            if (s.skill is WeaveSkill weave)
            {
                // Starts on either shoulder and crosses exactly on the aimed distance.
                float wave=Mathf.PI*s.distance/Mathf.Max(weave.minimumCrossingDistance,s.convergence);
                p+=s.side*(s.lane*(weave.waveWidth*Mathf.Sin(wave)-weave.shoulderOffset*(1-Mathf.Cos(wave))*.5f));
            }
            else if (s.skill is SkipstoneSkill skip)
            {
                float stride=skip.hopLength;
                float hop=s.distance/stride+s.hopOffset;
                float phase=hop-Mathf.Floor(hop);
                p.y=skip.groundClearance+4*phase*(1-phase)*skip.hopHeight;
                length=Mathf.Lerp(skip.bounceLength,skip.attackLength,Mathf.Clamp01(Mathf.Min(phase,1-phase)/skip.bounceRecoveryFraction));
                s.shadow.gameObject.SetActive(true);
                s.shadow.position=new Vector3(p.x,.027f,p.z);
                float shadowWidth=Mathf.Lerp(skip.shadowAtGround,skip.shadowAtApex,(p.y-skip.groundClearance)/skip.hopHeight);
                s.shadow.localScale=new Vector3(shadowWidth,1,shadowWidth);
                if (Mathf.Floor(hop)>Mathf.Floor((s.distance-travel)/stride+s.hopOffset))
                    arena.ink.Ring(new Vector3(p.x,.025f,p.z),s.skill.ink,skip.landingRingRadius);
            }
            if (volley)
            {
                float phase=Mathf.Clamp01(s.distance/s.convergence);
                p+=s.side*(volley.bend*s.lane*Mathf.Sin(phase*Mathf.PI));
                if (volley.lobHeight>0) p.y=Mathf.Lerp(s.origin.y,.22f,phase)+4*phase*(1-phase)*volley.lobHeight;
            }
            Vector3 delta=p-s.previous;
            if (delta.sqrMagnitude<.000001f && s.distance<limit) return true;
            Vector3 tangent=delta.normalized;
            if(tangent.sqrMagnitude<.01f) tangent=s.forward;
            Pose(s,p,tangent,length);
            arena.ink.Trail(s.previous,p,s.skill.ink,s.skill.trailWidth,s.skill.trailLifetime);
            if (volley && volley.pierce) HitAll(s,s.previous,p,s.skill.hitRadius,tangent);
            float entry=0;
            var hit=volley && volley.pierce ? null : FirstHit(s,s.previous,p,s.skill.hitRadius,out entry);
            if (hit!=null)
            {
                Vector3 contact=Vector3.Lerp(s.previous,p,entry);
                Strike(s,hit,tangent);
                if (volley && volley.burstRadius>0) Burst(s,contact,volley.burstRadius);
                if (!(s.skill is SkipstoneSkill bounce) || s.bounces>=bounce.redirects) return false;
                PracticeDummy next=null;
                float best=bounce.redirectRadius*bounce.redirectRadius;
                foreach (var dummy in arena.targets)
                {
                    float sq=(dummy.Chest-contact).sqrMagnitude;
                    if (dummy.Ready && !s.struck.Contains(dummy) && sq<best) { next=dummy; best=sq; }
                }
                if (next==null) return false;
                s.forward=Vector3.ProjectOnPlane(next.Chest-contact,Vector3.up).normalized;
                s.side=Vector3.Cross(Vector3.up,s.forward);
                s.origin=contact; s.distance=0; s.bounces++;
                s.hopOffset=bounce.AscendingPhase(contact.y);
                Pose(s,contact,s.forward,bounce.bounceLength);
                p=contact;
            }
            s.previous=p;
            if (s.distance<limit) return true;
            if (volley && volley.burstRadius>0) Burst(s,p,volley.burstRadius);
            return false;
        }

        void Burst(Stroke s,Vector3 point,float radius)
        {
            arena.ink.Ring(new Vector3(point.x,.04f,point.z),s.skill.ink,radius);
            foreach (var dummy in arena.targets)
            {
                Vector3 away=Vector3.ProjectOnPlane(dummy.Chest-point,Vector3.up);
                if (dummy.Ready && !s.struck.Contains(dummy) && away.magnitude<=radius+PracticeDummy.Radius)
                    Strike(s,dummy,away.normalized);
            }
        }

        // Entry into the target's padded footprint, not distance at the end of a frame.
        static bool Sweep(PracticeDummy dummy,Vector3 a,Vector3 b,float pad,out float entry)
        {
            entry=0;
            Vector3 offset=a-dummy.Chest; offset.y=0;
            Vector3 d=b-a; d.y=0;
            float r=PracticeDummy.Radius+pad;
            float c=offset.sqrMagnitude-r*r;
            if (c>0)
            {
                float speed=d.sqrMagnitude, dot=Vector3.Dot(offset,d);
                float disc=dot*dot-speed*c;
                if (speed<1e-9f || dot>=0 || disc<0) return false;
                entry=(-dot-Mathf.Sqrt(disc))/speed;
                if (entry>1) return false;
            }
            float height=Mathf.Lerp(a.y,b.y,entry)-dummy.transform.position.y;
            return height>=.08f-pad && height<=1.55f+pad;
        }

        PracticeDummy FirstHit(Stroke s,Vector3 a,Vector3 b,float pad,out float first)
        {
            first=float.PositiveInfinity;
            PracticeDummy result=null;
            foreach (var dummy in arena.targets)
                if (dummy.Ready && !s.struck.Contains(dummy) && Sweep(dummy,a,b,pad,out float t) && t<first)
                { first=t; result=dummy; }
            return result;
        }

        void HitAll(Stroke s,Vector3 a,Vector3 b,float pad,Vector3 incoming)
        {
            foreach (var dummy in arena.targets)
                if (dummy.Ready && !s.struck.Contains(dummy) && Sweep(dummy,a,b,pad,out _))
                    Strike(s,dummy,incoming);
        }

        void Strike(Stroke s,PracticeDummy dummy,Vector3 incoming)
        {
            s.struck.Add(dummy);
            Damage(dummy,s.skill,incoming,s.damage,!s.detached);
            if (s.skill.poisonTicks>0) arts.Poison(dummy,s.skill);
            s.pause=s.skill.hitPause;
        }

        internal void Damage(PracticeDummy dummy,RangeSkill skill,Vector3 incoming,int amount,bool ambush=true)
        {
            if (!dummy.Ready) return;
            bool heavy=skill is AxeSkill || skill is FieldSkill f && f.art==FieldArt.Vault;
            int bonus=ambush ? arts.ConsumeAmbush(dummy) : 0;
            dummy.Strike(amount+bonus,incoming,heavy || bonus>0);
            arena.Contact(dummy,incoming,skill,heavy || bonus>0);
        }
    }
}
