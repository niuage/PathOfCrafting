using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Hollow.Combat
{
    // One dynamic mesh for camera-facing ink, world-space trails and floor marks.
    public sealed class ImpactInk : MonoBehaviour
    {
        enum Shape { Ring, Cut, Fleck, Smoke, Ribbon, GroundRing }
        struct Mark
        {
            public Shape shape;
            public Vector3 origin, axis, travel;
            public Color tint;
            public float age, life, length, width;
        }

        readonly List<Mark> marks = new(384);
        readonly List<Vector3> vertices = new(4096);
        readonly List<Color> colors = new(4096);
        readonly List<int> triangles = new(8192);
        Mesh mesh;
        Camera view;
        readonly System.Random random = new(218);
        static readonly Color Paper = new(1f, .94f, .76f);
        static readonly Color Dust = new(.48f, .38f, .4f);

        public void Initialize(Camera cameraView, Material material)
        {
            view = cameraView;
            mesh = new Mesh { name = "Moving ink" };
            mesh.MarkDynamic();
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        float Range(float min, float max) => Mathf.Lerp(min, max, (float)random.NextDouble());

        void Add(Shape shape, Vector3 origin, Vector3 axis, Vector3 travel,
                 Color color, float life, float length, float width, float delay = 0)
        {
            marks.Add(new Mark { shape = shape, origin = origin, axis = axis, travel = travel,
                tint = color.linear, age = -delay, life = life, length = length, width = width });
        }

        public void Hit(Vector3 center, Vector3 incoming, RangeSkill skill, bool heavy)
        {
            Vector3 front = center - view.transform.forward * .50f;
            Vector3 along = Vector3.ProjectOnPlane(incoming, view.transform.forward).normalized;
            if (along.sqrMagnitude < .1f) along = view.transform.right;
            along = Quaternion.AngleAxis(Range(-23, 23), view.transform.forward) * along;
            Color tint=skill.ink;
            float size=skill.impactSize;
            Add(Shape.Ring, front, along, default, tint, .22f, 1.13f * size, .16f);
            Add(Shape.Cut, front, along, default, Paper, .095f, size * 1.32f, .14f, .012f);
            Add(Shape.Cut, front, Quaternion.AngleAxis(73, view.transform.forward) * along,
                default, Paper, .065f, size * .54f, .11f, .018f);
            int count=skill.impactFlecks;
            for (int i = 0; i < count; i++)
            {
                Vector3 dir = Quaternion.AngleAxis(360f * i / count + Range(-14,14), view.transform.forward) * along;
                Add(Shape.Fleck, front + dir * .19f, dir, dir * Range(.65f, 1.5f) * size,
                    i % 3 == 0 ? tint : Paper, Range(.12f,.24f), Range(.14f,.34f), Range(.04f,.09f), .025f);
            }
            Puff(center - Vector3.up * .42f, -incoming, heavy ? 5 : 3);
        }

        public void Ring(Vector3 point, Color tint, float radius)
        {
            Add(Shape.GroundRing, point, Vector3.right, default, tint, .19f, radius, .08f);
        }

        public void Puff(Vector3 point, Vector3 drift, int count)
        {
            for (int i=0; i<count; i++)
            {
                Vector3 travel = drift * Range(.06f,.32f) +
                    new Vector3(Range(-.35f,.35f),Range(.10f,.46f),Range(-.30f,.30f));
                Add(Shape.Smoke, point, view.transform.right, travel, Dust, Range(.20f,.35f), Range(.09f,.16f), .12f);
            }
        }

        public void Trail(Vector3 from, Vector3 to, Color tint, float width, float life)
        {
            if ((from-to).sqrMagnitude < .00001f) return;
            Add(Shape.Ribbon, from, to-from, default, tint, life, 1f, width);
        }

        void Vertex(Vector3 position, Color color) { vertices.Add(position); colors.Add(color); }
        void Quad(int a, int b, int c, int d)
        {
            triangles.Add(a); triangles.Add(b); triangles.Add(c);
            triangles.Add(a); triangles.Add(c); triangles.Add(d);
        }

        void LateUpdate()
        {
            vertices.Clear(); colors.Clear(); triangles.Clear();
            int live = 0;
            for (int i=0; i<marks.Count; i++)
            {
                var mark = marks[i];
                float t = mark.age / mark.life;
                if (t >= 1) continue;
                if (t>=0) Draw(mark, t);
                mark.age += Time.deltaTime;
                marks[live++] = mark;
            }
            marks.RemoveRange(live, marks.Count-live);
            mesh.Clear();
            mesh.SetVertices(vertices); mesh.SetColors(colors); mesh.SetTriangles(triangles, 0);
        }

        void Draw(Mark m, float t)
        {
            float ease = 1-(1-t)*(1-t);
            Vector3 center = m.origin + m.travel * ease;
            Color c = m.tint;
            c.a *= 1-t*t;
            int first = vertices.Count;
            switch (m.shape)
            {
                case Shape.Ring:
                case Shape.GroundRing:
                    bool ground = m.shape == Shape.GroundRing;
                    Vector3 up = ground ? Vector3.forward : view.transform.up;
                    float radius = m.length * Mathf.Lerp(.20f,1,ease);
                    float inner = Mathf.Max(0, radius - m.width * (1-t) * (1-t));
                    if (!ground) c = Color.Lerp(Paper.linear, c, Mathf.Clamp01(t*4));
                    c.a *= 1-ease;
                    const int steps = 36;
                    for (int j=0; j<steps; j++)
                    {
                        float a = 2*Mathf.PI*j/steps;
                        Vector3 radial = view.transform.right*Mathf.Cos(a)+up*Mathf.Sin(a);
                        Vertex(center+radial*inner,c); Vertex(center+radial*radius,c);
                        int k=first+j*2, next=first+((j+1)%steps)*2;
                        Quad(k,k+1,next+1,next);
                    }
                    break;
                case Shape.Ribbon:
                    Vector3 side = Vector3.Cross(view.transform.forward,m.axis).normalized * (m.width*(1-t));
                    c.a *= .68f*(1-t);
                    Vertex(center-side,c); Vertex(center+side,c);
                    Vertex(center+m.axis+side,c); Vertex(center+m.axis-side,c);
                    Quad(first,first+1,first+2,first+3);
                    break;
                case Shape.Smoke:
                    c.a *= .39f*(1-t);
                    float radiusSmoke=m.length*(.68f+.72f*ease);
                    Vertex(center,c);
                    for (int j=0;j<7;j++)
                    {
                        float a=j*(2*Mathf.PI/7);
                        Vertex(center+radiusSmoke*(view.transform.right*Mathf.Cos(a)+view.transform.up*Mathf.Sin(a)*.87f),c);
                        triangles.Add(first); triangles.Add(first+1+j); triangles.Add(first+1+(j+1)%7);
                    }
                    break;
                default:
                    Vector3 lateral = Vector3.Cross(view.transform.forward,m.axis).normalized;
                    float size = 1-t;
                    Vector3 longAxis = m.axis * (m.length*size);
                    Vector3 shortAxis = lateral * (m.width*size);
                    Vector3 belly = m.shape==Shape.Fleck ? longAxis*.46f : -longAxis*.18f;
                    Vertex(center-longAxis,c); Vertex(center+belly+shortAxis,c);
                    Vertex(center+longAxis,c); Vertex(center+belly-shortAxis,c);
                    Quad(first, first+1, first+2, first+3);
                    break;
            }
        }

        void OnDestroy() { if (mesh) Destroy(mesh); }
    }
}
