using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Splines;

namespace TerrainAuthoring
{
    /// <summary>An immutable, adaptively tessellated region query in the owning terrain's local XZ frame.</summary>
    public sealed class TerrainScatterGeometry
    {
        const float Tolerance = .05f;
        const int SegmentBudget = 4096;
        readonly List<Vector2> points = new List<Vector2>();
        readonly List<Segment> segments = new List<Segment>();
        readonly List<Node> nodes = new List<Node>();
        readonly TerrainScatterMode mode;
        readonly TerrainScatterMask mask;
        readonly float radius, falloff;
        struct Segment { public Vector2 a,b; public Rect bounds; }
        struct Node { public Rect bounds; public int start,count,left,right; }
        public Rect Bounds { get; private set; }
        public IReadOnlyList<Vector2> Points => points;
        TerrainScatterGeometry(TerrainScatterRegion region)
        { mode=region.Mode;mask=region.Mode==TerrainScatterMode.Brush?region.Mask?.Clone():null;radius=region.Width*.5f;falloff=region.EdgeFalloff; }

        public static bool TryCreate(TerrainScatterRegion region,out TerrainScatterGeometry geometry,out string error)
        {
            geometry=null;error=null;
            if(!region||!region.Owner){error="Assign this region to its terrain scatter owner.";return false;}
            if(!region.Owner.HasSupportedTransform(out error))return false;
            if(!Finite(region.DensityMultiplier)||region.DensityMultiplier<0||!Finite(region.Width)||region.Width<=0||!Finite(region.EdgeFalloff)||region.EdgeFalloff<0)
            {error="Use a positive corridor width and finite, nonnegative density and edge falloff.";return false;}
            if(region.Mode!=TerrainScatterMode.Brush&&region.Mode!=TerrainScatterMode.Corridor&&region.Mode!=TerrainScatterMode.FilledLoop)
            {error="This scatter region has an unsupported mode.";return false;}
            var result=new TerrainScatterGeometry(region);
            if(region.Mode==TerrainScatterMode.Brush)
            {
                if(region.Mask==null||region.Mask.Version!=TerrainScatterMask.FormatVersion)
                {error="The region mask format is unsupported.";return false;}
                region.Mask.TryGetBounds(out var bounds);result.Bounds=bounds;geometry=result;return true;
            }
            var container=region.Container;
            if(!container||container.Splines.Count!=1||container.Spline==null)
            {error="Use exactly one Unity spline for this scatter region.";return false;}
            var spline=container.Spline;bool loop=region.Mode==TerrainScatterMode.FilledLoop;
            int minimum=loop?3:2;
            if(spline.Count<minimum||spline.Count>256)
            {error=$"Use {minimum}–256 distinct spline knots for this region.";return false;}
            if(loop&&!spline.Closed){error="Close the spline to scatter inside a filled loop.";return false;}
            var matrix=region.Owner.transform.worldToLocalMatrix*container.transform.localToWorldMatrix;
            var knots=new Vector2[spline.Count];
            for(int i=0;i<knots.Length;i++)
            {
                var p=matrix.MultiplyPoint3x4((Vector3)spline[i].Position);knots[i]=XZ(p);
                if(!Finite(p.x)||!Finite(p.y)||!Finite(p.z)){error="Spline points and transforms must be finite.";return false;}
                if(i>0&&(knots[i]-knots[i-1]).sqrMagnitude<.00000001f)
                {error="Separate consecutive spline knots by at least 0.0001 terrain-local unit.";return false;}
            }
            if(spline.Closed&&(knots[0]-knots[knots.Length-1]).sqrMagnitude<.00000001f)
            {error="Separate the first and last spline knots; closing the spline connects them automatically.";return false;}
            int curves=spline.Closed?spline.Count:spline.Count-1;
            for(int i=0;i<curves;i++)
            {
                var c=spline.GetCurve(i);
                Vector2 a=XZ(matrix.MultiplyPoint3x4((Vector3)c.P0)),b=XZ(matrix.MultiplyPoint3x4((Vector3)c.P1)),
                    d=XZ(matrix.MultiplyPoint3x4((Vector3)c.P2)),e=XZ(matrix.MultiplyPoint3x4((Vector3)c.P3));
                if(!Finite(a)||!Finite(b)||!Finite(d)||!Finite(e)){error="Spline control points and transforms must be finite.";return false;}
                if(result.points.Count==0)result.points.Add(a);
                if(!result.Tessellate(a,b,d,e,0))
                {error="The spline exceeds the 4,096-segment safety limit at 0.05-unit accuracy. Simplify its knots or tangents.";return false;}
            }
            if(result.points.Count<2){error="Separate spline points horizontally to give the region an area.";return false;}
            if(loop)
            {
                if((result.points[0]-result.points[result.points.Count-1]).sqrMagnitude>.00000001f)
                    result.points.Add(result.points[0]);
                if(!result.ValidateLoop(out error))return false;
            }
            for(int i=1;i<result.points.Count;i++)
            {
                Vector2 a=result.points[i-1],b=result.points[i];if((a-b).sqrMagnitude<1e-12f)continue;
                result.segments.Add(new Segment{a=a,b=b,bounds=Box(a,b)});
            }
            if(result.segments.Count==0){error="The spline has no horizontal extent.";return false;}
            result.BuildNode(0,result.segments.Count);
            var box=result.nodes[0].bounds;
            result.Bounds=loop?box:Rect.MinMaxRect(box.xMin-result.radius,box.yMin-result.radius,box.xMax+result.radius,box.yMax+result.radius);
            geometry=result;return true;
        }
        bool Tessellate(Vector2 a,Vector2 b,Vector2 c,Vector2 d,int depth)
        {
            // A cubic lies inside its control hull. Distance to the finite chord also catches collinear overshoots.
            if(DistanceSquared(b,a,d)<=Tolerance*Tolerance&&DistanceSquared(c,a,d)<=Tolerance*Tolerance)
            {
                if(points.Count>SegmentBudget)return false;
                if((points[points.Count-1]-d).sqrMagnitude>1e-12f)points.Add(d);
                return true;
            }
            if(depth>=24||points.Count>SegmentBudget)return false;
            Vector2 ab=(a+b)*.5f,bc=(b+c)*.5f,cd=(c+d)*.5f,abc=(ab+bc)*.5f,bcd=(bc+cd)*.5f,mid=(abc+bcd)*.5f;
            return Tessellate(a,ab,abc,mid,depth+1)&&Tessellate(mid,bcd,cd,d,depth+1);
        }
        bool ValidateLoop(out string error)
        {
            error=null;int count=points.Count-1;double area=0;
            for(int i=0;i<count;i++)area+=(double)points[i].x*points[i+1].y-(double)points[i+1].x*points[i].y;
            if(Math.Abs(area)<.00000001){error="The filled loop needs a nonzero interior area.";return false;}
            for(int i=0;i<count;i++)
            {
                Vector2 previous=points[(i+count-1)%count],current=points[i],next=points[(i+1)%count];
                if(Math.Abs(Cross(previous,current,next))<=1e-9&&Vector2.Dot(previous-current,next-current)>0)
                {error="The filled loop doubles back along an edge. Move or remove the overlapping knots.";return false;}
            }
            for(int i=0;i<count;i++)for(int j=i+1;j<count;j++)
            {
                if(j==i+1||(i==0&&j==count-1))continue;
                if(Intersects(points[i],points[i+1],points[j],points[j+1]))
                {error="The filled loop crosses or touches itself. Move or remove the overlapping knots.";return false;}
            }
            return true;
        }
        public float Sample(Vector2 point)
        {
            if(mode==TerrainScatterMode.Brush)return mask.Sample(point);
            if(!Contains(Bounds,point))return 0;
            bool inside=mode==TerrainScatterMode.FilledLoop;
            if(inside&&!Inside(0,point))return 0;
            if(inside&&falloff<=0)return 1;
            float nearest=inside?falloff*falloff:radius*radius;
            Nearest(0,point,ref nearest);
            float depth=inside?Mathf.Sqrt(nearest):radius-Mathf.Sqrt(nearest);
            if(depth<=0)return 0;
            return falloff<=0?1:Mathf.SmoothStep(0,1,Mathf.Clamp01(depth/falloff));
        }
        int BuildNode(int start,int count)
        {
            Rect box=segments[start].bounds;for(int i=start+1;i<start+count;i++)box=Union(box,segments[i].bounds);
            int index=nodes.Count;nodes.Add(default);
            if(count<=8)nodes[index]=new Node{bounds=box,start=start,count=count};
            else
            {
                bool horizontal=box.width>=box.height;
                segments.Sort(start,count,Comparer<Segment>.Create((a,b)=>horizontal?a.bounds.center.x.CompareTo(b.bounds.center.x):a.bounds.center.y.CompareTo(b.bounds.center.y)));
                int half=count/2,left=BuildNode(start,half),right=BuildNode(start+half,count-half);
                nodes[index]=new Node{bounds=box,left=left,right=right};
            }
            return index;
        }
        void Nearest(int index,Vector2 point,ref float nearest)
        {
            var node=nodes[index];if(BoxDistanceSquared(node.bounds,point)>=nearest)return;
            if(node.count==0){Nearest(node.left,point,ref nearest);Nearest(node.right,point,ref nearest);return;}
            for(int i=node.start;i<node.start+node.count;i++)nearest=Mathf.Min(nearest,DistanceSquared(point,segments[i].a,segments[i].b));
        }
        bool Inside(int index,Vector2 p)
        {
            var node=nodes[index];if(p.y<node.bounds.yMin||p.y>=node.bounds.yMax||p.x>node.bounds.xMax)return false;
            if(node.count==0)return Inside(node.left,p)^Inside(node.right,p);
            bool inside=false;
            for(int i=node.start;i<node.start+node.count;i++)
            {var s=segments[i];if((s.a.y>p.y)!=(s.b.y>p.y)&&p.x<(s.b.x-s.a.x)*(p.y-s.a.y)/(s.b.y-s.a.y)+s.a.x)inside=!inside;}
            return inside;
        }
        static bool Intersects(Vector2 a,Vector2 b,Vector2 c,Vector2 d)
        {
            if(!Overlaps(Box(a,b),Box(c,d)))return false;
            double abC=Cross(a,b,c),abD=Cross(a,b,d),cdA=Cross(c,d,a),cdB=Cross(c,d,b);
            const double epsilon=1e-9;
            if(Math.Abs(abC)<=epsilon&&OnSegment(a,b,c)||Math.Abs(abD)<=epsilon&&OnSegment(a,b,d)||
               Math.Abs(cdA)<=epsilon&&OnSegment(c,d,a)||Math.Abs(cdB)<=epsilon&&OnSegment(c,d,b))return true;
            return (abC>0)!=(abD>0)&&(cdA>0)!=(cdB>0);
        }
        static bool OnSegment(Vector2 a,Vector2 b,Vector2 p)=>p.x>=Mathf.Min(a.x,b.x)-1e-6f&&p.x<=Mathf.Max(a.x,b.x)+1e-6f&&p.y>=Mathf.Min(a.y,b.y)-1e-6f&&p.y<=Mathf.Max(a.y,b.y)+1e-6f;
        static double Cross(Vector2 a,Vector2 b,Vector2 p)=>((double)b.x-a.x)*(p.y-a.y)-((double)b.y-a.y)*(p.x-a.x);
        static float DistanceSquared(Vector2 p,Vector2 a,Vector2 b)
        {var d=b-a;float t=d.sqrMagnitude<1e-20f?0:Mathf.Clamp01(Vector2.Dot(p-a,d)/d.sqrMagnitude);return (p-a-d*t).sqrMagnitude;}
        static float BoxDistanceSquared(Rect r,Vector2 p)
        {float x=Mathf.Max(0,Mathf.Max(r.xMin-p.x,p.x-r.xMax)),z=Mathf.Max(0,Mathf.Max(r.yMin-p.y,p.y-r.yMax));return x*x+z*z;}
        static Rect Box(Vector2 a,Vector2 b)=>Rect.MinMaxRect(Mathf.Min(a.x,b.x),Mathf.Min(a.y,b.y),Mathf.Max(a.x,b.x),Mathf.Max(a.y,b.y));
        static Rect Union(Rect a,Rect b)=>Rect.MinMaxRect(Mathf.Min(a.xMin,b.xMin),Mathf.Min(a.yMin,b.yMin),Mathf.Max(a.xMax,b.xMax),Mathf.Max(a.yMax,b.yMax));
        static bool Overlaps(Rect a,Rect b)=>a.xMin<=b.xMax&&a.xMax>=b.xMin&&a.yMin<=b.yMax&&a.yMax>=b.yMin;
        static bool Contains(Rect r,Vector2 p)=>p.x>=r.xMin&&p.x<=r.xMax&&p.y>=r.yMin&&p.y<=r.yMax;
        static Vector2 XZ(Vector3 p)=>new Vector2(p.x,p.z);
        static bool Finite(float f)=>!float.IsNaN(f)&&!float.IsInfinity(f);
        static bool Finite(Vector2 p)=>Finite(p.x)&&Finite(p.y);
    }
}
