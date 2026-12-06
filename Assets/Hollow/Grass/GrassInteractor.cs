using System.Collections.Generic;
using UnityEngine;

namespace Eloise.Grass
{
    public sealed class GrassTrail
    {
        public const int Capacity = 16;
        public struct Segment { public Vector3 start, end; public float time, radius; }
        readonly Segment[] segments = new Segment[Capacity];
        int head, count;
        bool connected;
        Vector3 previous;
        float sampledAt = float.NegativeInfinity;
        public int Count => count;
        public Segment Get(int index) => segments[(head - count + index + Capacity) % Capacity];
        public void Clear() { head = count = 0; connected = false; sampledAt = float.NegativeInfinity; }
        public void Step(Vector3 point, bool touchingGround, float time, float radius)
        {
            if (time < sampledAt) Clear();
            while (count > 0 && time - Get(0).time > 2) count--;
            if (!touchingGround) { connected = false; return; }
            if (connected && (point - previous).sqrMagnitude > 9) Clear();
            if (connected && time - sampledAt < 1f / 15) return;
            if (count > 0 && connected && (point - previous).sqrMagnitude < .000004f)
            {
                int latest = (head - 1 + Capacity) % Capacity;
                if ((segments[latest].end - segments[latest].start).sqrMagnitude < .000004f)
                { segments[latest].time = time; sampledAt = time; return; }
            }
            segments[head] = new Segment { start = connected ? previous : point, end = point, time = time, radius = Mathf.Max(.01f, radius) };
            head = (head + 1) % Capacity; count = Mathf.Min(Capacity, count + 1);
            previous = point; sampledAt = time; connected = true;
        }
        public float Influence(Vector3 root, float time, float recovery)
        {
            float strongest = 0;
            for (int i = 0; i < count; i++)
            {
                var segment = Get(i);
                Vector2 a = new Vector2(segment.start.x, segment.start.z), b = new Vector2(segment.end.x, segment.end.z);
                Vector2 ab = b - a, point = new Vector2(root.x, root.z);
                float t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / Mathf.Max(.00001f, ab.sqrMagnitude));
                float distance = Vector2.Distance(point, Vector2.Lerp(a, b, t));
                float force = Mathf.Clamp01(1 - distance / segment.radius)
                    * Mathf.Clamp01(1 - Mathf.Max(0, time - segment.time) / Mathf.Max(.1f, recovery))
                    * Mathf.Clamp01(1 - Mathf.Abs(root.y - Mathf.Lerp(segment.start.y, segment.end.y, t)) / .45f);
                strongest = Mathf.Max(strongest, force);
            }
            return strongest;
        }
    }

    [DefaultExecutionOrder(1000), DisallowMultipleComponent]
    public sealed class GrassInteractor : MonoBehaviour
    {
        public Transform anchor;
        public Vector3 worldOffset;
        [Range(.05f, 2)] public float radius = .65f;
        public bool touchingGround = true;
        public GrassTrail Trail { get; } = new GrassTrail();
        static readonly List<GrassInteractor> active = new List<GrassInteractor>();
        static readonly Vector4[] starts = new Vector4[GrassTrail.Capacity], ends = new Vector4[GrassTrail.Capacity];
        static readonly int StartId = Shader.PropertyToID("_GrassTrailStart"), EndId = Shader.PropertyToID("_GrassTrailEnd"), CountId = Shader.PropertyToID("_GrassTrailCount");
        static int publishedFrame = -1;
        void OnEnable() { if (!active.Contains(this)) active.Add(this); ClearTrail(); }
        void OnDisable() { active.Remove(this); ClearTrail(); Shader.SetGlobalInt(CountId, 0); }
        void LateUpdate() { Trail.Step((anchor ? anchor.position : transform.position) + worldOffset, touchingGround, Time.time, radius); publishedFrame = -1; }
        public void ClearTrail() { Trail.Clear(); publishedFrame = -1; }
        internal static void Publish()
        {
            if (!Application.isPlaying) { Shader.SetGlobalInt(CountId, 0); return; }
            if (publishedFrame == Time.frameCount) return;
            publishedFrame = Time.frameCount;
            int count = 0;
            foreach (var interactor in active)
            {
                if (!interactor || !interactor.isActiveAndEnabled) continue;
                for (int i = 0; i < interactor.Trail.Count; i++)
                {
                    var s = interactor.Trail.Get(i);
                    if (Time.time - s.time > 2) continue;
                    int at = count;
                    if (at == GrassTrail.Capacity) { if (s.time <= ends[at - 1].w) continue; at--; }
                    while (at > 0 && ends[at - 1].w < s.time)
                    {
                        if (at < GrassTrail.Capacity) { starts[at] = starts[at - 1]; ends[at] = ends[at - 1]; }
                        at--;
                    }
                    starts[at] = new Vector4(s.start.x,s.start.y,s.start.z,s.radius);
                    ends[at] = new Vector4(s.end.x,s.end.y,s.end.z,s.time);
                    count = Mathf.Min(GrassTrail.Capacity,count + 1);
                }
            }
            Shader.SetGlobalInt(CountId,count);
            if (count > 0) { Shader.SetGlobalVectorArray(StartId,starts); Shader.SetGlobalVectorArray(EndId,ends); }
        }
    }
}
