using UnityEngine;

namespace Hollow
{
    public sealed class ChimneySmoke : MonoBehaviour
    {
        public Transform[] puffs;
        [Min(.1f)] public float secondsToRise = 6.5f;
        Vector3[] centres, scales;
        float[] radii;
        float age;

        void Start()
        {
            centres = new Vector3[puffs.Length];
            scales = new Vector3[puffs.Length];
            radii = new float[puffs.Length];
            for (int i = 0; i < puffs.Length; i++)
            {
                centres[i] = puffs[i].localPosition;
                scales[i] = puffs[i].localScale;
                radii[i] = puffs[i].GetComponent<MeshRenderer>().bounds.extents.magnitude;
            }
        }

        void Update()
        {
            age += Time.deltaTime;
            int last = puffs.Length - 1;
            if (last < 1) return;
            for (int i = 0; i <= last; i++)
            {
                float t = Mathf.Repeat(age / Mathf.Max(.1f, secondsToRise) + i / (float)puffs.Length, 1);
                float at = t * last;
                int a = Mathf.Min((int)at, last - 1);
                float fraction = at - a;
                puffs[i].localPosition = Vector3.Lerp(centres[a], centres[a+1], fraction);
                float size = Mathf.Lerp(radii[a], radii[a+1], fraction);
                float envelope = Mathf.SmoothStep(0, 1, Mathf.Clamp01(t * 19))
                    * Mathf.SmoothStep(0, 1, Mathf.Clamp01((1 - t) * 11));
                puffs[i].localScale = scales[i] * (size * envelope / Mathf.Max(.001f, radii[i]));
            }
        }
    }
}
