using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Serialization;
using UnityEngine.Splines;

namespace TerrainAuthoring
{
    /// <summary>A closed Unity spline supplying an editable flat water surface.</summary>
    [ExecuteAlways,DisallowMultipleComponent,RequireComponent(typeof(MeshFilter),typeof(MeshRenderer),typeof(WaterSurface))]
    [AddComponentMenu("Terrain Authoring/Polygon Water")]
    public sealed class WaterPolygon:MonoBehaviour
    {
        [SerializeField,HideInInspector] Spline spline;
        [SerializeField,HideInInspector] int splineVersion;
        // Read once from older scenes/prefabs. These fields never author the migrated outline.
        [SerializeField,HideInInspector,FormerlySerializedAs("points")] List<Vector2> legacyPoints;
        [SerializeField,HideInInspector,FormerlySerializedAs("smoothEdges")] bool legacySmoothEdges;
        [SerializeField,Range(WaterPolygonGeometry.MinCurveSegments,WaterPolygonGeometry.MaxCurveSegments)] int curveSegments=6;
        sealed class PointView:IReadOnlyList<Vector2>
        {
            readonly WaterPolygon owner;
            public PointView(WaterPolygon owner){this.owner=owner;}
            public int Count=>owner.spline?.Count??0;
            public Vector2 this[int index]{get{Vector3 p=owner.spline[index].Position;return new Vector2(p.x,p.z);}}
            public IEnumerator<Vector2> GetEnumerator(){for(int i=0;i<Count;i++)yield return this[i];}
            IEnumerator IEnumerable.GetEnumerator()=>GetEnumerator();
        }
        PointView pointView;
        public Spline SourceSpline { get { EnsureSpline();return spline; } }
        public IReadOnlyList<Vector2> Points { get { EnsureSpline();return pointView??(pointView=new PointView(this)); } }
        public bool SmoothEdges { get { EnsureSpline();return spline!=null&&spline.Count>0&&spline.GetTangentMode(0)==TangentMode.AutoSmooth; } }
        public int CurveSegments=>curveSegments;
        public IReadOnlyList<Vector2> Outline=>outline;
        Vector2[] outline=Array.Empty<Vector2>();
        public string ValidationMessage {get;private set;}="";
        public string MigrationMessage {get;private set;}="";
        public int MeshBuildCount {get;private set;}
        Mesh mesh;
        Material material;
        WaterProfile previousProfile;
        bool dirty=true;
        void EnsureSpline()
        {
            if(splineVersion>=1)return;
            bool migrated=legacyPoints!=null;
            IReadOnlyList<Vector2> source=migrated?legacyPoints:new[]{new Vector2(-3,-3),new Vector2(3,-3),new Vector2(3,3),new Vector2(-3,3)};
            curveSegments=Mathf.Clamp(curveSegments,WaterPolygonGeometry.MinCurveSegments,WaterPolygonGeometry.MaxCurveSegments);
            if(!WaterPolygonGeometry.TryBuildSpline(source,legacySmoothEdges,curveSegments,out var converted,out _,out _,out _))
            {
                // An old rounded shoreline may cross under Auto Smooth. Preserve the pond's
                // authored knots as a straight Unity spline rather than losing its surface.
                converted=WaterPolygonGeometry.CreateSpline(source,false);
                MigrationMessage="Auto Smooth would cross this outline. The pond was migrated with straight edges; adjust its points before enabling Smooth Edges.";
            }
            spline=converted;splineVersion=1;legacyPoints=null;legacySmoothEdges=false;dirty=true;
#if UNITY_EDITOR
            if(migrated&&!Application.isPlaying)UnityEditor.EditorApplication.delayCall+=()=>
            {
                if(!this||Application.isPlaying||UnityEditor.EditorUtility.IsPersistent(this)||UnityEditor.SceneManagement.EditorSceneManager.IsPreviewScene(gameObject.scene))return;
                UnityEditor.EditorUtility.SetDirty(this);UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(this);
                if(gameObject.scene.IsValid()&&gameObject.scene.isLoaded)UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(gameObject.scene);
            };
#endif
        }
        public bool TrySetPoints(IReadOnlyList<Vector2> value,out string message)
        {
            if(!WaterPolygonGeometry.TryBuildSpline(value,SmoothEdges,curveSegments,out var candidate,out var generated,out var triangles,out message))return false;
            spline=candidate;splineVersion=1;legacyPoints=null;MigrationMessage="";dirty=true;
            if(isActiveAndEnabled)ApplyMesh(generated,triangles);return true;
        }
        public bool TrySetSmoothing(bool enabled,int segments,out string message)
        {
            if(!WaterPolygonGeometry.TryBuildSpline(Points,enabled,segments,out var candidate,out var generated,out var triangles,out message))return false;
            spline=candidate;splineVersion=1;legacyPoints=null;curveSegments=segments;MigrationMessage="";dirty=true;
            if(isActiveAndEnabled)ApplyMesh(generated,triangles);return true;
        }
        void OnEnable(){UnityEngine.Splines.Spline.Changed+=OnSplineChanged;dirty=true;Rebuild();}
        void OnSplineChanged(Spline changed,int knot,SplineModification change){if(ReferenceEquals(spline,changed))dirty=true;}
        void OnValidate(){dirty=true;}
        void Update()
        {
            if(dirty)Rebuild();
            var surface=GetComponent<WaterSurface>();
            if(previousProfile!=surface.profile){ReleaseMaterial();ApplyMaterial();}
            if(material&&surface.profile)surface.profile.ApplyTo(material);
        }
        public void Rebuild()
        {
            if(!isActiveAndEnabled)return;EnsureSpline();dirty=false;
            if(!WaterPolygonGeometry.TryBuildOutline(spline,curveSegments,out var generated,out var triangles,out string message))
            {ValidationMessage=message;outline=Array.Empty<Vector2>();ReleaseMesh();GetComponent<WaterSurface>().RefreshGeometry();return;}
            ApplyMesh(generated,triangles);
        }
        void ApplyMesh(Vector2[] generated,int[] triangles)
        {
            dirty=false;ValidationMessage="";outline=generated;
            if(!mesh)mesh=new Mesh{name=name+" water spline",hideFlags=HideFlags.HideAndDontSave};else mesh.Clear();
            var vertices=new Vector3[outline.Length];var normals=new Vector3[outline.Length];
            for(int i=0;i<outline.Length;i++){vertices[i]=new Vector3(outline[i].x,0,outline[i].y);normals[i]=Vector3.up;}
            mesh.vertices=vertices;mesh.normals=normals;mesh.uv=outline;mesh.triangles=triangles;mesh.RecalculateBounds();MeshBuildCount++;
            GetComponent<MeshFilter>().sharedMesh=mesh;ApplyMaterial();
            var renderer=GetComponent<MeshRenderer>();renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
            var surface=GetComponent<WaterSurface>();surface.surfaceRenderers=new[]{renderer};surface.RefreshGeometry();
        }
        void ApplyMaterial()
        {
            var surface=GetComponent<WaterSurface>();
            if(!material||previousProfile!=surface.profile){ReleaseMaterial();previousProfile=surface.profile;material=surface.profile?surface.profile.CreateMaterial():WaterProfile.CreateDefaultMaterial();material.hideFlags=HideFlags.HideAndDontSave;}
            GetComponent<MeshRenderer>().sharedMaterial=material;
        }
        void OnDisable(){UnityEngine.Splines.Spline.Changed-=OnSplineChanged;ReleaseMesh();ReleaseMaterial();}
        void OnDestroy(){ReleaseMesh();ReleaseMaterial();}
        void ReleaseMesh(){if(!mesh)return;if(GetComponent<MeshFilter>().sharedMesh==mesh)GetComponent<MeshFilter>().sharedMesh=null;DestroyOwned(mesh);mesh=null;}
        void ReleaseMaterial(){if(!material)return;if(GetComponent<MeshRenderer>().sharedMaterial==material)GetComponent<MeshRenderer>().sharedMaterial=null;DestroyOwned(material);material=null;}
        static void DestroyOwned(UnityEngine.Object value){if(Application.isPlaying)Destroy(value);else DestroyImmediate(value);}
    }
}
