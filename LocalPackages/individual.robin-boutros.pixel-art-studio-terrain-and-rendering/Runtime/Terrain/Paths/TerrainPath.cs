using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Splines;

namespace TerrainAuthoring
{
    /// <summary>A reversible, downward-projected path. Authored terrain and grass data stay intact.</summary>
    [ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(SplineContainer))]
    [AddComponentMenu("Terrain Authoring/Terrain Path")]
    public sealed class TerrainPath : MonoBehaviour
    {
        public MeshTerrain terrain;
        [Min(.05f), Tooltip("Width of the solid path in world units.")] public float width = 2;
        [Min(0), Tooltip("Blend distance outside each side of the solid path.")] public float edgeSoftness = .35f;
        [Min(0), Tooltip("Maximum boundary displacement in world units. Zero keeps a regular path boundary.")] public float edgeNoise;
        [Min(.05f), Tooltip("World-space size of the edge noise. Larger values make broader irregularities.")] public float edgeNoiseSize=1.5f;
        public bool paintSurface = true;
        [Range(0,14)] public int surface = 1;
        [ColorUsage(false)] public Color tint = Color.white;
        public bool clearGrass = true;
        [Min(0), Tooltip("Additional grass clearance outside each side of the path.")] public float grassBorder = .15f;
        [Tooltip("Higher values appear above lower values where paths overlap.")] public int priority;

        static readonly List<TerrainPath> active = new List<TerrainPath>();
        public static IReadOnlyList<TerrainPath> ActivePaths => active;
        internal struct Segment { public Vector2 a, direction; public float inverseLengthSquared; public Rect bounds; }
        internal struct Node { public Rect bounds; public int left,right,start,count,end; }
        readonly List<Segment> segments = new List<Segment>();
        readonly List<Node> hierarchy = new List<Node>();
        internal IReadOnlyList<Segment> Segments=>segments;
        internal IReadOnlyList<Node> Nodes=>hierarchy;
        static readonly IComparer<Segment> compareX=Comparer<Segment>.Create((a,b)=>a.bounds.center.x.CompareTo(b.bounds.center.x));
        static readonly IComparer<Segment> compareZ=Comparer<Segment>.Create((a,b)=>a.bounds.center.y.CompareTo(b.bounds.center.y));
        readonly List<Vector3> centerline = new List<Vector3>();
        SplineContainer container;
        Spline sampledSpline;
        Matrix4x4 sampledTransform;
        int settingsHash;
        bool dirty = true;
        Rect bounds;
        uint revision;
        public string ValidationMessage { get; private set; }
        public SplineContainer Container => container ? container : container = GetComponent<SplineContainer>();
        public uint Revision { get { Refresh(); return revision; } }
        public IReadOnlyList<Vector3> Centerline { get { Refresh(); return centerline; } }
        public Rect WorldBounds { get { Refresh(); return bounds; } }
        public void Invalidate() => dirty = true;

        void OnEnable() { if (!active.Contains(this)) active.Add(this); Spline.Changed += OnSplineChanged; dirty = true; }
        void OnDisable() { active.Remove(this); Spline.Changed -= OnSplineChanged; }
        void OnValidate() { dirty = true; }
        void OnSplineChanged(Spline spline, int index, SplineModification change)
        { if (Container && Container.Spline == spline) dirty = true; }
        void Update() { Refresh(); }

        public bool Affects(MeshTerrain target)
        {
            return this && isActiveAndEnabled && terrain == target && target && target.isActiveAndEnabled &&
                gameObject.scene == target.gameObject.scene;
        }
        public void Refresh()
        {
            var matrix = transform.localToWorldMatrix;
            int hash;
            unchecked
            {
                hash = width.GetHashCode(); hash = hash * 31 + edgeSoftness.GetHashCode();
                hash = hash * 31 + edgeNoise.GetHashCode();hash = hash * 31 + edgeNoiseSize.GetHashCode();
                hash = hash * 31 + grassBorder.GetHashCode(); hash = hash * 31 + tint.GetHashCode();
                hash = hash * 31 + surface; hash = hash * 31 + priority;
                hash = hash * 31 + (Container?Container.Splines.Count:0);
                hash = hash * 31 + (paintSurface ? 1 : 0); hash = hash * 31 + (clearGrass ? 1 : 0);
                hash = hash * 31 + (terrain ? terrain.GetEntityId().GetHashCode() : 0);
                hash = hash * 31 + (terrain ? terrain.transform.localToWorldMatrix.GetHashCode() : 0);
            }
            var currentSpline=Container?Container.Spline:null;
            if (!dirty && matrix == sampledTransform && hash == settingsHash && ReferenceEquals(currentSpline,sampledSpline)) return;
            sampledSpline=currentSpline;
            dirty = false; sampledTransform = matrix; settingsHash = hash; revision++;
            segments.Clear(); hierarchy.Clear(); centerline.Clear(); bounds = default; ValidationMessage = null;
            if (!terrain) { ValidationMessage = "Assign the terrain this path should affect."; return; }
            if (Vector3.Dot(terrain.transform.up,Vector3.up)<.9999f) { ValidationMessage = "Terrain paths currently require upright terrain. Rotation around the vertical axis is supported."; return; }
            if (!Finite(width) || width < .05f || !Finite(edgeSoftness) || edgeSoftness < 0 ||
                !Finite(edgeNoise) || edgeNoise < 0 || !Finite(edgeNoiseSize) || edgeNoiseSize < .05f ||
                !Finite(grassBorder) || grassBorder < 0 || !Finite(tint.r) || !Finite(tint.g) || !Finite(tint.b))
            { ValidationMessage = "Use a positive width, nonnegative edge/grass distances and a noise size of at least 0.05. All values must be finite."; return; }
            if (!Container || Container.Splines.Count != 1 || Container.Spline == null || Container.Spline.Count < 2 || Container.Spline.Count > 256)
            { ValidationMessage = "Use one spline with 2–256 points for each terrain path."; return; }
            var spline = Container.Spline;
            int curves = spline.Closed ? spline.Count : spline.Count - 1;
            float radius = width * .5f + edgeSoftness + grassBorder + edgeNoise;
            bool first = true;
            for (int i = 0; i < curves; i++)
            {
                var curve = spline.GetCurve(i);
                // The control hull bounds the curve's length. Keep sampling independent of terrain density.
                var p0 = matrix.MultiplyPoint3x4(curve.P0); var p1 = matrix.MultiplyPoint3x4(curve.P1);
                var p2 = matrix.MultiplyPoint3x4(curve.P2); var p3 = matrix.MultiplyPoint3x4(curve.P3);
                float hull = Vector3.Distance(p0,p1) + Vector3.Distance(p1,p2) + Vector3.Distance(p2,p3);
                if (!Finite(hull)) { ValidationMessage = "Spline points and transforms must have finite coordinates."; segments.Clear(); centerline.Clear(); return; }
                int count = Mathf.Clamp(Mathf.CeilToInt(hull / .25f), 8, 256);
                for (int j = 0; j <= count; j++)
                {
                    var world = matrix.MultiplyPoint3x4(CurveUtility.EvaluatePosition(curve, (float)j / count));
                    if (first) { centerline.Add(world); first = false; }
                    else
                    {
                        var previous = centerline[centerline.Count - 1]; var a = XZ(previous); var b = XZ(world); var direction = b - a;
                        if (direction.sqrMagnitude < 1e-10f) continue;
                        var box = Rect.MinMaxRect(Mathf.Min(a.x,b.x)-radius, Mathf.Min(a.y,b.y)-radius, Mathf.Max(a.x,b.x)+radius, Mathf.Max(a.y,b.y)+radius);
                        if (segments.Count == 0) bounds = box;
                        else bounds = Rect.MinMaxRect(Mathf.Min(bounds.xMin,box.xMin),Mathf.Min(bounds.yMin,box.yMin),Mathf.Max(bounds.xMax,box.xMax),Mathf.Max(bounds.yMax,box.yMax));
                        segments.Add(new Segment { a = a, direction = direction, inverseLengthSquared = 1 / direction.sqrMagnitude, bounds = box });
                        centerline.Add(world);
                    }
                }
            }
            if (segments.Count == 0) ValidationMessage = "Separate the spline points horizontally to give the path a length.";
            else BuildNode(0,segments.Count);
        }
        public float Coverage(Vector2 worldXZ, bool grass = false)
        {
            Refresh(); return CoveragePrepared(worldXZ,grass);
        }
        internal float CoveragePrepared(Vector2 worldXZ, bool grass = false)
        {
            if(ValidationMessage!=null)return 0;
            float distance=SignedDistancePrepared(worldXZ,0,grass);
            if(distance<=0)return 1;
            return edgeSoftness<=0?0:1-Mathf.SmoothStep(0,1,Mathf.Clamp01(distance/edgeSoftness));
        }
        internal float SignedDistancePrepared(Vector2 worldXZ,float padding=0,bool grass=false)
        {
            if(ValidationMessage!=null||!Contains(bounds,worldXZ,padding))return float.PositiveInfinity;
            float nearest=float.PositiveInfinity;if(hierarchy.Count>0)Nearest(0,worldXZ,ref nearest,padding);
            float radius=Mathf.Max(0,width*.5f+TerrainPathRasterizer.EdgeOffset(worldXZ,edgeNoise,edgeNoiseSize)+(grass?grassBorder:0));
            return Mathf.Sqrt(nearest)-radius;
        }
        int BuildNode(int start,int count)
        {
            Rect box=segments[start].bounds;
            for(int i=start+1;i<start+count;i++){var b=segments[i].bounds;box=Rect.MinMaxRect(Mathf.Min(box.xMin,b.xMin),Mathf.Min(box.yMin,b.yMin),Mathf.Max(box.xMax,b.xMax),Mathf.Max(box.yMax,b.yMax));}
            int index=hierarchy.Count;hierarchy.Add(default);
            if(count<=8)hierarchy[index]=new Node{bounds=box,start=start,count=count,end=index+1};
            else
            {
                segments.Sort(start,count,box.width>=box.height?compareX:compareZ);int half=count/2;
                int left=BuildNode(start,half),right=BuildNode(start+half,count-half);
                hierarchy[index]=new Node{bounds=box,left=left,right=right,end=hierarchy.Count};
            }
            return index;
        }
        void Nearest(int index,Vector2 point,ref float nearest,float padding)
        {
            var node=hierarchy[index];if(!Contains(node.bounds,point,padding))return;
            if(node.count==0){Nearest(node.left,point,ref nearest,padding);Nearest(node.right,point,ref nearest,padding);return;}
            for(int i=node.start;i<node.start+node.count;i++)
            {
                var segment=segments[i];if(!Contains(segment.bounds,point,padding))continue;
                float t=Mathf.Clamp01(Vector2.Dot(point-segment.a,segment.direction)*segment.inverseLengthSquared);
                nearest=Mathf.Min(nearest,(point-segment.a-segment.direction*t).sqrMagnitude);
            }
        }
        internal static void CollectSurfacePaths(MeshTerrain target,List<TerrainPath> result)
        {
            result.Clear();
            foreach(var path in active)
            {
                if(!path||path.terrain!=target||!path.paintSurface||!path.Affects(target))continue;
                path.Refresh();if(path.ValidationMessage==null)result.Add(path);
            }
        }
        internal static void CollectGrassPaths(MeshTerrain target,List<TerrainPath> result)
        {
            result.Clear();foreach(var path in active)if(path.Affects(target)&&path.clearGrass){path.Refresh();if(path.ValidationMessage==null)result.Add(path);}
        }
        public static bool ClearsGrass(MeshTerrain target, Vector3 root)
        {
            foreach(var path in active)
                if(path.Affects(target)&&path.clearGrass&&ClearsGrass(path,root))return true;
            return false;
        }
        internal static bool ClearsGrass(List<TerrainPath> paths,Vector3 root)
        {
            for(int i=0;i<paths.Count;i++)if(ClearsGrassPrepared(paths[i],root))return true;return false;
        }
        static bool ClearsGrass(TerrainPath path,Vector3 root)
        {path.Refresh();return ClearsGrassPrepared(path,root);}
        static bool ClearsGrassPrepared(TerrainPath path,Vector3 root)
        {
                float amount = path.CoveragePrepared(XZ(root), true);
                // Stable spatial dither retains a natural edge without changing cached grass placements.
                return amount > TerrainPathRasterizer.GrassThreshold(root);
        }
        public static int Signature(MeshTerrain target, Rect worldBounds, bool grassOnly = false)
        {
            unchecked
            {
                int hash = 17;
                foreach (var path in active)
                {
                    if (!path.Affects(target) || (grassOnly && !path.clearGrass)) continue;
                    path.Refresh();
                    if (path.ValidationMessage != null || !Overlaps(worldBounds,path.bounds)) continue;
                    hash = hash * 31 + path.GetEntityId().GetHashCode(); hash = hash * 31 + (int)path.revision;
                }
                return hash;
            }
        }
        internal static Vector2 XZ(Vector3 point) => new Vector2(point.x,point.z);
        internal static bool Contains(Rect r,Vector2 p,float padding=0) => p.x >= r.xMin-padding && p.x <= r.xMax+padding && p.y >= r.yMin-padding && p.y <= r.yMax+padding;
        internal static bool Overlaps(Rect a,Rect b) => a.xMin <= b.xMax && a.xMax >= b.xMin && a.yMin <= b.yMax && a.yMax >= b.yMin;
        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
