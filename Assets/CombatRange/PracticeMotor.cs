using UnityEngine;
using UnityEngine.InputSystem;

namespace Hollow.Combat
{
    public sealed class PracticeMotor : MonoBehaviour
    {
        public Transform body;
        [Min(1)] public float moveSpeed = 7.5f;
        [Min(1)] public float acceleration = 88;
        public Vector2 bounds = new(10.4f, 6.9f);
        public Vector3 Aim { get; private set; } = Vector3.forward;
        public float AimDistance { get; private set; } = 4;
        public Vector3 Hand => transform.position + Vector3.up*.83f;
        internal Vector3 Velocity { get; private set; }

        float dashTime, dashReady, footstep, gait;
        Vector3 dashHeading;
        float castPulse;

        internal void ReadAim(Camera view)
        {
            if (Mouse.current == null) return;
            Ray ray = view.ScreenPointToRay(Mouse.current.position.ReadValue());
            // Intersect at weapon height so the cursor can sit on the dummy's chest.
            Plane plane = new(Vector3.up, Hand);
            if (!plane.Raycast(ray,out float distance)) return;
            Vector3 delta = ray.GetPoint(distance)-Hand;
            AimDistance = delta.magnitude;
            if (AimDistance>.05f) Aim = delta/AimDistance;
        }

        internal void Move(float dt, PracticeDummy[] targets, ImpactInk ink)
        {
            var kb = Keyboard.current;
            Vector3 input = Vector3.zero;
            if (kb != null)
            {
                input.x = (kb.dKey.isPressed || kb.rightArrowKey.isPressed ? 1:0) -
                    (kb.aKey.isPressed || kb.leftArrowKey.isPressed ? 1:0);
                input.z = (kb.wKey.isPressed || kb.upArrowKey.isPressed ? 1:0) -
                    (kb.sKey.isPressed || kb.downArrowKey.isPressed ? 1:0);
                input = Vector3.ClampMagnitude(input,1);
                if (kb.spaceKey.wasPressedThisFrame && Time.time >= dashReady)
                {
                    dashHeading = input.sqrMagnitude>.01f ? input : Aim;
                    dashTime=.105f; dashReady=Time.time+.48f;
                    ink.Ring(transform.position+Vector3.up*.025f, new Color(.60f,.86f,.79f),.64f);
                }
            }

            Vector3 wanted = input * moveSpeed;
            Velocity = Vector3.MoveTowards(Velocity,wanted,dt*acceleration);
            float burst = Mathf.Min(dt,dashTime);
            dashTime -= burst;
            Vector3 travel = dashHeading*(burst*20.5f) + Velocity*(dt-burst);
            Vector3 pos = transform.position;
            int steps = Mathf.Max(1,Mathf.CeilToInt(travel.magnitude/.22f));
            for (int step=0;step<steps;step++)
            {
                pos += travel/steps;
                foreach (var dummy in targets)
                {
                    if (!dummy.Ready) continue;
                    Vector3 away = pos-dummy.transform.position;
                    float length = away.magnitude;
                    if (length < .73f)
                        pos = dummy.transform.position + (length>.001f ? away/length : -Aim)*.73f;
                }
                pos.x = Mathf.Clamp(pos.x,-bounds.x,bounds.x);
                pos.z = Mathf.Clamp(pos.z,-bounds.y,bounds.y);
            }
            float travelled = (pos-transform.position).magnitude;
            gait += travelled*8;
            footstep += travelled;
            if (footstep > (burst>0 ? .28f : 1.15f))
            {
                footstep=0; ink.Puff(pos+Vector3.up*.06f,-Velocity.normalized,burst>0 ? 3:1);
            }
            transform.position=pos;
            castPulse=Mathf.MoveTowards(castPulse,0,dt*7);
            float bob=Mathf.Abs(Mathf.Sin(gait)) * Mathf.Min(1,Velocity.magnitude/moveSpeed);
            body.localPosition=Vector3.up*(bob*.085f+.018f*Mathf.Sin(Time.time*3));
            body.localScale=new Vector3(1+castPulse*.12f,1-castPulse*.13f+bob*.04f,1+castPulse*.08f);
        }

        internal void FaceAim()
        {
            // The mesh's nose points along local -Z. Keep its yaw on the cast ray while strafing.
            Quaternion facing=Quaternion.LookRotation(-Aim,Vector3.up);
            Vector3 localVelocity=Quaternion.Inverse(facing)*Velocity;
            body.rotation=facing*Quaternion.Euler(localVelocity.z*1.1f,0,-localVelocity.x*1.25f);
        }

        internal void CastPose() { castPulse = 1; }
    }
}
