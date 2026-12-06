using System;
using System.Collections.Generic;
using UnityEngine;

namespace Eloise.Grass
{
    [Serializable]
    public struct GrassRoot
    {
        public Vector3 position;
        public Vector3 normal;
        public uint seed;
        public int surface;
        public int cellX, cellZ;
    }

    [CreateAssetMenu(menuName = "Eloise/Grass/Paint Data")]
    public sealed class GrassPaintData : ScriptableObject
    {
        [SerializeField, HideInInspector] List<GrassRoot> roots = new List<GrassRoot>();
        public IReadOnlyList<GrassRoot> Roots => roots;
        public int Count => roots.Count;
        public int Revision { get; private set; }
        public int FullRevision { get; private set; }
        readonly Dictionary<Vector2Int, int> chunkRevisions = new Dictionary<Vector2Int, int>();
        public int ChunkRevision(Vector2Int key) => chunkRevisions.TryGetValue(key, out var revision) ? revision : 0;
        public void Replace(IEnumerable<GrassRoot> values)
        {
            roots.Clear(); roots.AddRange(values); Invalidate();
        }
        void Touch(Vector3 point) { Revision++; chunkRevisions[GrassMath.Chunk(point)] = Revision; }
        public void Add(GrassRoot root) { roots.Add(root); Touch(root.position); }
        public void RemoveAt(int index)
        {
            Touch(roots[index].position);
            int last = roots.Count - 1; roots[index] = roots[last]; roots.RemoveAt(last);
        }
        public void Set(int index, GrassRoot root) { Touch(roots[index].position); roots[index] = root; Touch(root.position); }
        public void Invalidate() { Revision++; FullRevision++; chunkRevisions.Clear(); }
        void OnValidate() { Invalidate(); }
    }

    public static class GrassMath
    {
        public const float ChunkSize = 8;
        public static uint Hash(uint value)
        {
            value ^= value >> 16; value *= 0x7feb352du;
            value ^= value >> 15; value *= 0x846ca68bu;
            return value ^ (value >> 16);
        }
        public static float Unit(uint value) => (Hash(value) & 0x00ffffffu) / 16777216f;
        public static Vector2Int Chunk(Vector3 root) => new Vector2Int(
            Mathf.FloorToInt(root.x / ChunkSize), Mathf.FloorToInt(root.z / ChunkSize));
        public static float Density(float distance, GrassStyle style, float distanceScale = 1)
        {
            float end = Mathf.Max(1, style.drawDistance * distanceScale);
            if (distance >= end) return 0;
            float start = Mathf.Min(style.thinningStart * distanceScale, end - .01f);
            float thinEnd = Mathf.Clamp(style.thinningEnd * distanceScale, start + .001f, end);
            float t = Mathf.InverseLerp(start, thinEnd, distance);
            return Mathf.Lerp(1, style.distantDensity, t) * style.densityScale;
        }
        public static Bounds TransformBounds(Bounds local, Matrix4x4 matrix)
        {
            var e = local.extents;
            Vector3 a = matrix.MultiplyVector(new Vector3(e.x, 0, 0));
            Vector3 b = matrix.MultiplyVector(new Vector3(0, e.y, 0));
            Vector3 c = matrix.MultiplyVector(new Vector3(0, 0, e.z));
            return new Bounds(matrix.MultiplyPoint3x4(local.center), new Vector3(
                Mathf.Abs(a.x) + Mathf.Abs(b.x) + Mathf.Abs(c.x),
                Mathf.Abs(a.y) + Mathf.Abs(b.y) + Mathf.Abs(c.y),
                Mathf.Abs(a.z) + Mathf.Abs(b.z) + Mathf.Abs(c.z)) * 2);
        }
    }
}
