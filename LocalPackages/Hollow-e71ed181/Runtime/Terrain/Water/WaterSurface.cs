using System;
using System.Collections.Generic;
using UnityEngine;

namespace TerrainAuthoring
{
    /// <summary>Registers ordinary flat meshes with the water render pass and grass visibility queries.</summary>
    [ExecuteAlways,DisallowMultipleComponent]
    public sealed class WaterSurface:MonoBehaviour
    {
        public WaterProfile profile;
        [HideInInspector] public MeshTerrain ownerTerrain;
        [HideInInspector] public MeshRenderer[] surfaceRenderers=Array.Empty<MeshRenderer>();
        static readonly List<WaterSurface> active=new List<WaterSurface>();
        public static IReadOnlyList<WaterSurface> ActiveSurfaces=>active;
        public float WorldLevel=>transform.position.y;
        // Use one threshold expression for public queries and Burst snapshots, including
        // the same rounding at large world coordinates. Appearance waves never change it.
        public float GrassCutoffLevel=>WorldLevel-Mathf.Max(0,profile?profile.grassSubmergenceDepth:.5f)-TerrainWaterOccupancy.SubmergenceTolerance;
        public uint OccupancyRevision {get;private set;}
        public string ValidationMessage {get;private set;}="";
        public bool IsValid {get{EnsureGeometry();return string.IsNullOrEmpty(ValidationMessage);}}
        public sealed class Footprint
        {
            public readonly Vector3[] vertices;
            public Footprint(Vector3 a,Vector3 b,Vector3 c){vertices=new[]{a,b,c};}
        }
        readonly List<Footprint> polygons=new List<Footprint>();
        public IReadOnlyList<Footprint> AcceptedPolygons{get{EnsureGeometry();return polygons;}}
        readonly List<Mesh> meshes=new List<Mesh>();
        readonly List<Matrix4x4> matrices=new List<Matrix4x4>();
        readonly List<MeshRenderer> renderers=new List<MeshRenderer>();
        readonly List<bool> visible=new List<bool>();
        Rect bounds;
        bool dirty=true;
        float previousLevel=float.NaN;
        void OnEnable(){if(!gameObject.scene.IsValid())return;if(!active.Contains(this))active.Add(this);dirty=true;}
        void OnDisable(){active.Remove(this);polygons.Clear();meshes.Clear();matrices.Clear();renderers.Clear();visible.Clear();OccupancyRevision++;}
        void OnValidate(){dirty=true;}
        public void RefreshGeometry(){dirty=true;EnsureGeometry();}
        public static bool SupportedTransform(Transform value)=>Quaternion.Angle(value.rotation,Quaternion.identity)<.001f&&(value.lossyScale-Vector3.one).sqrMagnitude<.000001f;
        public void EnsureGeometry()
        {
            if(!isActiveAndEnabled)return;
            int count=surfaceRenderers?.Length??0;bool changed=dirty||previousLevel!=WorldLevel||renderers.Count!=count;
            if(!changed)for(int i=0;i<count;i++)
            {
                var renderer=surfaceRenderers[i];var filter=renderer?renderer.GetComponent<MeshFilter>():null;
                if(visible[i]!=(renderer&&renderer.enabled&&renderer.gameObject.activeInHierarchy)||renderers[i]!=renderer||meshes[i]!=(filter?filter.sharedMesh:null)||matrices[i]!=(renderer?renderer.localToWorldMatrix:Matrix4x4.identity)){changed=true;break;}
            }
            if(!changed)return;dirty=false;previousLevel=WorldLevel;OccupancyRevision++;polygons.Clear();meshes.Clear();matrices.Clear();renderers.Clear();visible.Clear();
            ValidationMessage=SupportedTransform(transform)?"":"Water uses world rotation 0 and world scale 1. Move its points to change the shape; use Position Y to change height.";
            var min=new Vector2(float.PositiveInfinity,float.PositiveInfinity);var max=new Vector2(float.NegativeInfinity,float.NegativeInfinity);
            for(int i=0;i<count;i++)
            {
                var renderer=surfaceRenderers[i];var filter=renderer?renderer.GetComponent<MeshFilter>():null;var mesh=filter?filter.sharedMesh:null;var matrix=renderer?renderer.localToWorldMatrix:Matrix4x4.identity;
                bool shown=renderer&&renderer.enabled&&renderer.gameObject.activeInHierarchy;renderers.Add(renderer);meshes.Add(mesh);matrices.Add(matrix);visible.Add(shown);
                if(!shown||!mesh||!string.IsNullOrEmpty(ValidationMessage))continue;
                var vertices=mesh.vertices;var indices=mesh.triangles;
                for(int j=0;j<indices.Length;j+=3)
                {
                    var a=matrix.MultiplyPoint3x4(vertices[indices[j]]);var b=matrix.MultiplyPoint3x4(vertices[indices[j+1]]);var c=matrix.MultiplyPoint3x4(vertices[indices[j+2]]);
                    if(!Valid(a)||!Valid(b)||!Valid(c)||Mathf.Abs(a.y-WorldLevel)>.001f||Mathf.Abs(b.y-WorldLevel)>.001f||Mathf.Abs(c.y-WorldLevel)>.001f)
                    {ValidationMessage="Water meshes must be flat at this object's Position Y.";polygons.Clear();break;}
                    if(Math.Abs(SignedArea(new[]{a,b,c}))<1e-10)continue;
                    polygons.Add(new Footprint(a,b,c));foreach(var v in new[]{a,b,c}){var p=XZ(v);min=Vector2.Min(min,p);max=Vector2.Max(max,p);}
                }
            }
            bounds=polygons.Count>0?Rect.MinMaxRect(min.x,min.y,max.x,max.y):default;
        }
        static bool Valid(Vector3 point)=>WaterPolygonGeometry.Finite(point.x)&&WaterPolygonGeometry.Finite(point.y)&&WaterPolygonGeometry.Finite(point.z);
        public Mesh GetRenderMesh(MeshRenderer renderer)=>IsValid&&renderer?renderer.GetComponent<MeshFilter>()?.sharedMesh:null;
        public bool TryGetOccupancyBounds(out Rect value){EnsureGeometry();value=bounds;return isActiveAndEnabled&&string.IsNullOrEmpty(ValidationMessage)&&polygons.Count>0;}
        public bool Contains(Vector3 point)
        {
            if(!WaterPolygonGeometry.Finite(point.x)||!WaterPolygonGeometry.Finite(point.z)||!TryGetOccupancyBounds(out var box)||point.x<box.xMin-.00001f||point.x>box.xMax+.00001f||point.z<box.yMin-.00001f||point.z>box.yMax+.00001f)return false;
            foreach(var polygon in polygons)if(Contains(polygon.vertices,XZ(point)))return true;return false;
        }
        public bool IsSubmerged(Vector3 point,float tolerance=.001f)=>point.y<WorldLevel-tolerance&&Contains(point);
        public bool SharesWorld(MeshTerrain terrain)
        {
#if UNITY_EDITOR
            var scene=gameObject.scene;if(UnityEditor.SceneManagement.EditorSceneManager.IsPreviewScene(scene)||UnityEditor.SceneManagement.EditorSceneManager.IsPreviewScene(terrain.gameObject.scene))return scene==terrain.gameObject.scene;
            return UnityEditor.SceneManagement.StageUtility.GetStageHandle(gameObject)==UnityEditor.SceneManagement.StageUtility.GetStageHandle(terrain.gameObject);
#else
            return true;
#endif
        }
        public static Vector2 XZ(Vector3 point)=>new Vector2(point.x,point.z);
        public static float SignedArea(IReadOnlyList<Vector3> points)
        {if(points.Count<3)return 0;double area=0;var origin=points[0];for(int i=1;i<points.Count-1;i++)area+=((double)points[i].x-origin.x)*((double)points[i+1].z-origin.z)-((double)points[i].z-origin.z)*((double)points[i+1].x-origin.x);return (float)(area*.5);}
        public static bool OutsideEdge(Vector2 start,Vector2 direction,Vector2 point,float sign,float toleranceLength)=>sign*(direction.x*(point.y-start.y)-direction.y*(point.x-start.x))< -toleranceLength;
        public static bool Contains(IReadOnlyList<Vector3> points,Vector2 point)
        {float sign=SignedArea(points)>=0?1:-1;for(int i=0;i<points.Count;i++){var a=XZ(points[i]);var direction=XZ(points[(i+1)%points.Count])-a;if(OutsideEdge(a,direction,point,sign,.00001f*direction.magnitude))return false;}return points.Count>=3;}
    }
}
