using UnityEngine;

namespace Hollow
{
    public sealed class HollowDrift : MonoBehaviour
    {
        public float lift = .1f;
        public float sway = 4;
        public float frequency = 1.2f;
        public float phase;
        Vector3 rest;
        Quaternion facing;

        void OnEnable()
        {
            rest = transform.localPosition;
            facing = transform.localRotation;
        }

        void Update()
        {
            float t = Time.time * frequency + phase;
            transform.localPosition = rest + Vector3.up * (lift * Mathf.Sin(t));
            transform.localRotation = Quaternion.AngleAxis(sway * Mathf.Sin(t * .83f), Vector3.forward) * facing;
        }

        void OnDisable()
        {
            transform.localPosition = rest;
            transform.localRotation = facing;
        }
    }
}
