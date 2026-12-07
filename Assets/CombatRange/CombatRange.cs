using UnityEngine;
using UnityEngine.InputSystem;

namespace Hollow.Combat
{
    public sealed class CombatRange : MonoBehaviour
    {
        public PracticeMotor player;
        public PracticeDummy[] targets;
        public RangeSkills skills;
        public Camera view;
        public Material impactMaterial;
        internal ImpactInk ink;
        internal RangeSound sound;

        static readonly Key[] Slots = { Key.Digit1,Key.Digit2,Key.Digit3,Key.Digit4,Key.Digit5 };
        Vector3 follow, shake;
        float bufferedUntil = -1;
        GUIStyle nameStyle, keyStyle, hintStyle, numberStyle;
        struct DamageNumber
        {
            public Vector3 origin;
            public string label;
            public float began;
        }
        readonly DamageNumber[] numbers = new DamageNumber[32];
        int nextNumber;
        static readonly Color Ivory = new(.98f,.93f,.83f);
        static readonly Color Muted = new(.77f,.72f,.71f);
        static readonly Color Panel = new(.105f,.085f,.126f,.94f);

        void Awake()
        {
            var effects=new GameObject("Impact ink");
            effects.transform.SetParent(transform,false);
            ink=effects.AddComponent<ImpactInk>();
            ink.Initialize(view,impactMaterial);
            sound=new RangeSound(gameObject.AddComponent<AudioSource>());
            skills.Initialize(this);
            follow=player.transform.position*.57f;
            PlaceCamera();
        }

        void Update()
        {
            var kb=Keyboard.current;
            var mouse=Mouse.current;
            if (kb!=null)
            {
                if(kb.tabKey.wasPressedThisFrame)
                {
                    int pages=(skills.loadout.Length+Slots.Length-1)/Slots.Length;
                    int step=kb.shiftKey.isPressed ? -1 : 1;
                    skills.Select(((skills.Selected/Slots.Length+step+pages)%pages)*Slots.Length);
                }
                if(kb.fKey.wasPressedThisFrame) skills.springFollow=!skills.springFollow;
                for (int i=0;i<Slots.Length;i++)
                    if (kb[Slots[i]].wasPressedThisFrame) skills.Select(skills.Selected/Slots.Length*Slots.Length+i);
            }
            if (mouse!=null && mouse.scroll.y.ReadValue()!=0)
            {
                int count=skills.loadout.Length;
                int step=mouse.scroll.y.ReadValue()>0 ? -1 : 1;
                skills.Select((skills.Selected+step+count)%count);
            }

            player.ReadAim(view);
            player.Move(Time.deltaTime,targets,ink);
            follow=Vector3.Lerp(follow,player.transform.position*.57f,1-Mathf.Exp(-Time.deltaTime*9));
            shake=Vector3.Lerp(shake,Vector3.zero,1-Mathf.Exp(-Time.deltaTime*31));
            PlaceCamera();
            player.ReadAim(view);
            player.FaceAim();
            skills.Follow(Time.deltaTime);
            if (mouse!=null && mouse.leftButton.wasPressedThisFrame) bufferedUntil=Time.time+.11f;
            if ((mouse!=null && mouse.leftButton.isPressed) || Time.time<=bufferedUntil)
                if (skills.TryCast(player.Aim,player.AimDistance)) bufferedUntil=-1;
            skills.Advance(Time.deltaTime);
        }

        void PlaceCamera()
        {
            view.orthographicSize=Mathf.Max(5.8f,7.5f/Mathf.Max(.6f,view.aspect));
            view.transform.position=follow+new Vector3(0,13.5f,-9)+shake;
        }

        internal void Contact(PracticeDummy target,Vector3 incoming,RangeSkill skill,bool heavy)
        {
            ink.Hit(target.Chest,incoming,skill,heavy);
            sound.Impact(heavy);
            // Stagger the two blades' numbers so a second hit can't erase the first.
            float side = target.Hits%2==0 ? -.18f : .18f;
            numbers[nextNumber] = new DamageNumber {
                origin=target.transform.position+Vector3.up*1.67f+view.transform.right*side,
                label=target.LastDamage.ToString(), began=Time.time
            };
            nextNumber=(nextNumber+1)%numbers.Length;
            shake=Vector3.ClampMagnitude(shake+incoming.normalized*skill.cameraKick,skill.cameraKick);
        }

        static void Fill(Rect area,Color color)
        {
            GUI.color=color; GUI.DrawTexture(area,Texture2D.whiteTexture); GUI.color=Color.white;
        }

        static GUIStyle Label(int size,FontStyle weight,TextAnchor anchor,Color color)
        {
            var style=new GUIStyle(GUI.skin.label) { fontSize=size,fontStyle=weight,alignment=anchor,
                padding=new RectOffset(), clipping=TextClipping.Clip };
            style.normal.textColor=color;
            return style;
        }

        void OnGUI()
        {
            if (Event.current.type!=EventType.Repaint) return;
            if (nameStyle==null)
            {
                nameStyle=Label(14,FontStyle.Bold,TextAnchor.MiddleLeft,Ivory);
                keyStyle=Label(12,FontStyle.Bold,TextAnchor.MiddleCenter,Ivory);
                hintStyle=Label(12,FontStyle.Normal,TextAnchor.MiddleCenter,Muted);
                numberStyle=Label(21,FontStyle.Bold,TextAnchor.MiddleCenter,Ivory);
            }
            var saved=GUI.matrix;
            float scale=Mathf.Clamp(Screen.width/990f,.5f,1.6f);
            GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1));
            float w=Screen.width/scale, h=Screen.height/scale;
            foreach (var dummy in targets)
            {
                float age=Time.time-dummy.LastHit;
                if (age>1.35f) continue;
                Vector3 pos=view.WorldToScreenPoint(dummy.transform.position+Vector3.up*1.62f);
                float x=pos.x/scale,y=h-pos.y/scale;
                Fill(new Rect(x-17,y,34,4), Panel);
                Fill(new Rect(x-16,y+1,32*dummy.HealthFraction,2),new Color(.96f,.67f,.36f));
                if(dummy.Stunned) GUI.Label(new Rect(x-32,y-16,64,16),"Stunned",hintStyle);
            }
            foreach (var hit in numbers)
            {
                float age=Time.time-hit.began;
                if (hit.label==null || age>.46f) continue;
                Vector3 pos=view.WorldToScreenPoint(hit.origin);
                Rect number=new Rect(pos.x/scale-28,h-pos.y/scale-32-45*age,56,32);
                float opacity=Mathf.Clamp01((.46f-age)/.17f);
                numberStyle.normal.textColor=new Color(.12f,.08f,.13f,opacity);
                GUI.Label(number,hit.label,numberStyle);
                number.y-=2; number.x-=1;
                numberStyle.normal.textColor=new Color(1,.90f,.69f,opacity);
                GUI.Label(number,hit.label,numberStyle);
            }

            int page=skills.Selected/Slots.Length;
            int first=page*Slots.Length;
            int count=Mathf.Min(Slots.Length,skills.loadout.Length-first);
            float tile=Mathf.Min(146,(w-24)/Slots.Length);
            float left=(w-tile*Slots.Length)*.5f, top=h-76;
            for (int i=first;i<first+count;i++)
            {
                RangeSkill skill=skills.loadout[i];
                float x=left+(i-first)*tile;
                bool selected=skills.Selected==i;
                Fill(new Rect(x+1,top,tile-2,35),selected ? new Color(.23f,.19f,.24f,.97f) : Panel);
                Fill(new Rect(x+8,top+8,19,19),selected ? skill.ink*.76f : new Color(.28f,.24f,.29f));
                GUI.Label(new Rect(x+8,top+7,19,19),(i-first+1).ToString(),keyStyle);
                GUI.Label(new Rect(x+33,top,tile-35,34),skill.title,nameStyle);
                if (selected) Fill(new Rect(x+1,top+33,(tile-2)*skills.ReadyFraction,2),skill.ink);
            }
            string details=skills.Current.hint;
            if(player.Veiled) details="Stealth   ·   Land a hit to ambush and stun";
            else if(player.Sprinting) details="Sprint active   ·   Move with WASD";
            if(!string.IsNullOrEmpty(details)) GUI.Label(new Rect(0,top-25,w,22),details,hintStyle);
            Fill(new Rect(left+1,top+37,tile*Slots.Length-2,26),Panel);
            int total=(skills.loadout.Length+Slots.Length-1)/Slots.Length;
            GUI.Label(new Rect(0,top+37,w,26),$"WASD Move    Space Dash    LMB Cast    1–5 / Wheel Skill    Tab Page {page+1}/{total}    F Spring {(skills.springFollow ? "on" : "off")}",hintStyle);
            GUI.matrix=saved;
        }
        void OnDestroy() { sound?.Dispose(); }
    }
}
