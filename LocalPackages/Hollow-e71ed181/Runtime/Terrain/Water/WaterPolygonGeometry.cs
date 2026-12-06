using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Splines;

namespace TerrainAuthoring
{
    /// <summary>Small, bounded triangulation of one simple polygon. No terrain or basin discovery.</summary>
    public static class WaterPolygonGeometry
    {
        public const int MaxPoints=256;
        public const int MinCurveSegments=2,MaxCurveSegments=16;
        public const int MaxOutlinePoints=MaxPoints*MaxCurveSegments;
        const double Epsilon=1e-8;
        public static bool Finite(float value)=>!float.IsNaN(value)&&!float.IsInfinity(value);
        static double Cross(Vector2 a,Vector2 b,Vector2 c)=>((double)b.x-a.x)*((double)c.y-a.y)-((double)b.y-a.y)*((double)c.x-a.x);
        static bool OnSegment(Vector2 a,Vector2 b,Vector2 p)=>Math.Abs(Cross(a,b,p))<=Epsilon&&p.x>=Math.Min(a.x,b.x)-Epsilon&&p.x<=Math.Max(a.x,b.x)+Epsilon&&p.y>=Math.Min(a.y,b.y)-Epsilon&&p.y<=Math.Max(a.y,b.y)+Epsilon;
        static bool Intersects(Vector2 a,Vector2 b,Vector2 c,Vector2 d)
        {
            double abC=Cross(a,b,c),abD=Cross(a,b,d),cdA=Cross(c,d,a),cdB=Cross(c,d,b);
            return (abC>Epsilon&&abD< -Epsilon||abC< -Epsilon&&abD>Epsilon)&&(cdA>Epsilon&&cdB< -Epsilon||cdA< -Epsilon&&cdB>Epsilon)||OnSegment(a,b,c)||OnSegment(a,b,d)||OnSegment(c,d,a)||OnSegment(c,d,b);
        }
        public static bool TryTriangulate(IReadOnlyList<Vector2> points,out int[] triangles,out string message)
            =>TryTriangulate(points,MaxPoints,out triangles,out message);

        /// <summary>Creates a closed Unity spline; no separate custom curve representation.</summary>
        public static Spline CreateSpline(IReadOnlyList<Vector2> points,bool smoothEdges)
        {
            var spline=new Spline(points.Count,true);
            for(int i=0;i<points.Count;i++)spline.Add(new BezierKnot(new Vector3(points[i].x,0,points[i].y)),smoothEdges?TangentMode.AutoSmooth:TangentMode.Linear);
            return spline;
        }
        public static bool ValidSampling(int curveSegments,out string message)
        {
            bool valid=curveSegments>=MinCurveSegments&&curveSegments<=MaxCurveSegments;
            message=valid?"":"Use 2–16 curve segments.";return valid;
        }
        public static bool TryBuildSpline(IReadOnlyList<Vector2> points,bool smoothEdges,int curveSegments,out Spline spline,out Vector2[] outline,out int[] triangles,out string message)
        {
            spline=null;outline=Array.Empty<Vector2>();triangles=Array.Empty<int>();
            if(!ValidSampling(curveSegments,out message)||!TryTriangulate(points,out _,out message))return false;
            var candidate=CreateSpline(points,smoothEdges);
            if(!TryBuildOutline(candidate,curveSegments,out outline,out triangles,out message))return false;
            spline=candidate;return true;
        }
        // Creation/validation convenience API. All curve evaluation goes through Unity Splines.
        public static bool TryBuildOutline(IReadOnlyList<Vector2> points,bool smoothEdges,int curveSegments,out Vector2[] outline,out int[] triangles,out string message)
            =>TryBuildSpline(points,smoothEdges,curveSegments,out _,out outline,out triangles,out message);
        public static bool TryBuildOutline(Spline spline,int curveSegments,out Vector2[] outline,out int[] triangles,out string message)
        {
            outline=Array.Empty<Vector2>();triangles=Array.Empty<int>();message="";
            if(spline==null||!spline.Closed||spline.Count<3||spline.Count>MaxPoints)
            {message="Use one closed water spline with 3–256 points.";return false;}
            if(curveSegments<MinCurveSegments||curveSegments>MaxCurveSegments)
            {message="Use 2–16 curve segments.";return false;}
            var control=new Vector2[spline.Count];
            for(int i=0;i<spline.Count;i++)
            {
                Vector3 point=spline[i].Position;
                if(!Finite(point.y)||Mathf.Abs(point.y)>.00001f){message="Water spline points must stay flat at local Y = 0. Move the water object to change height.";return false;}
                control[i]=new Vector2(point.x,point.z);
            }
            if(!TryTriangulate(control,out var controlTriangles,out message))return false;
            var samples=new List<Vector2>(spline.Count*curveSegments);bool curved=false;
            for(int i=0;i<spline.Count;i++)
            {
                var curve=spline.GetCurve(i);
                bool straight=((Vector3)curve.P1-(Vector3)curve.P0).sqrMagnitude<1e-12f&&((Vector3)curve.P2-(Vector3)curve.P3).sqrMagnitude<1e-12f;
                int segments=straight?1:curveSegments;curved|=!straight;
                for(int step=0;step<segments;step++)
                {
                    Vector3 p=CurveUtility.EvaluatePosition(curve,(float)step/segments);
                    if(!Finite(p.y)||Mathf.Abs(p.y)>.00001f){message="Water spline tangents must stay in the horizontal plane.";return false;}
                    samples.Add(new Vector2(p.x,p.z));
                }
            }
            if(!curved){outline=control;triangles=controlTriangles;return true;}
            if(!TryTriangulate(samples,MaxOutlinePoints,out triangles,out message))
            {message="Auto Smooth cannot produce a simple outline here. Turn off Smooth Edges or separate nearby points. "+message;triangles=Array.Empty<int>();return false;}
            outline=samples.ToArray();return true;
        }

        static bool TryTriangulate(IReadOnlyList<Vector2> points,int limit,out int[] triangles,out string message)
        {
            triangles=Array.Empty<int>();message="";
            if(points==null||points.Count<3||points.Count>limit){message=$"Use 3–{limit} points for one closed water polygon.";return false;}
            double area=0;var origin=points[0];
            for(int i=0;i<points.Count;i++)
            {
                var a=points[i];var b=points[(i+1)%points.Count];
                if(!Finite(a.x)||!Finite(a.y)){message="Water points must have finite coordinates.";return false;}
                if((a-b).sqrMagnitude<1e-10f){message="Two neighboring points are too close. Move or delete one of them.";return false;}
                var previous=points[(i+points.Count-1)%points.Count];
                if(Math.Abs(Cross(previous,a,b))<=Epsilon&&Vector2.Dot(previous-a,b-a)>0){message="An edge doubles back on itself. Move or delete the middle point.";return false;}
                area+=Cross(origin,a,b);
                for(int j=i+1;j<points.Count;j++)
                {
                    if(j==i+1||i==0&&j==points.Count-1)continue;
                    if(Intersects(a,b,points[j],points[(j+1)%points.Count])){message="Polygon edges cross or touch. Move the highlighted point to keep one simple outline.";return false;}
                }
            }
            if(Math.Abs(area)<=Epsilon){message="The polygon needs a visible area. Move its points apart.";return false;}
            double sign=area>0?1:-1;var remaining=new List<int>();for(int i=0;i<points.Count;i++)remaining.Add(i);
            // Collinear editing points stay authored; they need no extra degenerate triangle.
            for(int i=remaining.Count-1;i>=0&&remaining.Count>3;i--)
            {
                int previous=remaining[(i+remaining.Count-1)%remaining.Count],next=remaining[(i+1)%remaining.Count];
                if(Math.Abs(Cross(points[previous],points[remaining[i]],points[next]))<=Epsilon)remaining.RemoveAt(i);
            }
            var result=new List<int>((points.Count-2)*3);
            while(remaining.Count>3)
            {
                bool found=false;
                for(int i=0;i<remaining.Count;i++)
                {
                    int a=remaining[(i+remaining.Count-1)%remaining.Count],b=remaining[i],c=remaining[(i+1)%remaining.Count];
                    if(sign*Cross(points[a],points[b],points[c])<=Epsilon)continue;
                    bool contains=false;
                    foreach(int candidate in remaining)
                        if(candidate!=a&&candidate!=b&&candidate!=c&&sign*Cross(points[a],points[b],points[candidate])>=-Epsilon&&sign*Cross(points[b],points[c],points[candidate])>=-Epsilon&&sign*Cross(points[c],points[a],points[candidate])>=-Epsilon){contains=true;break;}
                    if(contains)continue;
                    Add(a,b,c);remaining.RemoveAt(i);found=true;break;
                }
                if(!found){message="This outline cannot be triangulated safely. Separate close points or simplify the outline.";return false;}
            }
            Add(remaining[0],remaining[1],remaining[2]);triangles=result.ToArray();return true;
            void Add(int a,int b,int c){result.Add(a);result.Add(sign>0?c:b);result.Add(sign>0?b:c);}
        }
    }
}
