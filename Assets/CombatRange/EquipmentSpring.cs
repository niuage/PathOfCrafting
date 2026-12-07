using System;
using UnityEngine;

namespace Hollow.Combat
{
    [Serializable]
    public class SpringSettings
    {
        [Range(.6f,8)] public float positionFrequency = 3.6f;
        [Range(.6f,8)] public float turnFrequency = 2.9f;
        [Range(.35f,1.2f)] public float damping = .73f;
        [Min(0)] public float maxPositionLag = .55f;
    }

    // Spring the carrier in world space, then place each hand on its own side of it.
    // A 180-degree turn consequently takes the weapons around the body.
    internal sealed class EquipmentSpring
    {
        public Vector3 Position { get; private set; }
        public Vector3 Forward => Quaternion.Euler(0,yaw,0)*Vector3.forward;
        Vector3 velocity;
        float yaw, angularVelocity;
        bool initialized;

        public void Step(Vector3 target, Vector3 heading, SpringSettings settings, float dt, bool enabled)
        {
            float aim=Mathf.Atan2(heading.x,heading.z)*Mathf.Rad2Deg;
            if (!initialized || !enabled || (Position-target).sqrMagnitude>25)
            {
                initialized=true;
                Position=target; yaw=aim; velocity=Vector3.zero; angularVelocity=0;
                return;
            }
            float linear=2*Mathf.PI*settings.positionFrequency, turn=2*Mathf.PI*settings.turnFrequency;
            int steps=Mathf.Max(1,Mathf.CeilToInt(dt*160));
            float h=dt/steps;
            for (int i=0;i<steps;i++)
            {
                velocity+=((target-Position)*linear*linear-2*settings.damping*linear*velocity)*h;
                Position=target+Vector3.ClampMagnitude(Position+velocity*h-target,settings.maxPositionLag);
                angularVelocity+=(Mathf.DeltaAngle(yaw,aim)*turn*turn-2*settings.damping*turn*angularVelocity)*h;
                yaw=Mathf.Repeat(yaw+angularVelocity*h,360f);
            }
        }
    }
}
