using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace TerrainAuthoring.Editor
{
    /// <summary>A frozen, same-scene obstacle snapshot. Bounds are conservative in terrain-local space.</summary>
    internal sealed class TerrainScatterObstacles
    {
        readonly List<Bounds> bounds = new List<Bounds>();
        readonly List<string> orderedDescriptors = new List<string>();
        SpatialIndex index;
        internal static int IndexBuildCount { get; private set; }
        internal bool HasIndex=>index!=null;
        sealed class SpatialIndex
        {
            internal readonly Dictionary<Vector2Int,List<int>> Cells=new Dictionary<Vector2Int,List<int>>();
            internal readonly List<int> Large=new List<int>();
            internal SpatialIndex(List<Bounds> bounds)
            {
                for(int i=0;i<bounds.Count;i++)
                {
                    var b=bounds[i];
                    int x0=Mathf.FloorToInt(b.min.x/CellSize),x1=Mathf.FloorToInt(b.max.x/CellSize),z0=Mathf.FloorToInt(b.min.z/CellSize),z1=Mathf.FloorToInt(b.max.z/CellSize);
                    long count=((long)x1-x0+1)*((long)z1-z0+1);
                    if(count>4096||count<=0){Large.Add(i);continue;}
                    for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++)
                    {var key=new Vector2Int(x,z);if(!Cells.TryGetValue(key,out var list))Cells[key]=list=new List<int>();list.Add(i);}
                }
            }
        }
        readonly HashSet<int> visited = new HashSet<int>();
        internal readonly List<string> Descriptors = new List<string>();
        internal readonly Dictionary<EntityId,Bounds> SourceBounds = new Dictionary<EntityId,Bounds>();
        const float CellSize = 8;

        internal TerrainScatterObstacles(TerrainScatterOwner owner)
        {
            Physics.SyncTransforms();
            var markers = new List<ScatterObstacle>();
            foreach (var root in owner.gameObject.scene.GetRootGameObjects())
                foreach (var marker in root.GetComponentsInChildren<ScatterObstacle>(false))
                    if (Eligible(marker,owner) && !Managed(marker.transform,owner)) markers.Add(marker);
            bool UnderMarker(Transform t)
            {
                foreach(var marker in markers) if(t==marker.transform || t.IsChildOf(marker.transform)) return true;
                return false;
            }
            foreach(var marker in markers)
            {
                bool nested=false;
                foreach(var other in markers) if(other!=marker && marker.transform.IsChildOf(other.transform)){nested=true;break;}
                if(nested)continue;
                Add(marker.GetEntityId(),TransformBounds(owner.transform.worldToLocalMatrix*marker.transform.localToWorldMatrix,marker.LocalBounds),"marker|"+TerrainScatterAuthoring.HierarchyKey(marker.transform)+"|"+TerrainScatterAuthoring.BoundsKey(marker.LocalBounds)+"|"+TerrainScatterAuthoring.MatrixKey(owner.transform.worldToLocalMatrix*marker.transform.localToWorldMatrix));
            }
            foreach(var root in owner.gameObject.scene.GetRootGameObjects())
                foreach(var collider in root.GetComponentsInChildren<Collider>(false))
                {
                    if(!collider.enabled || collider.isTrigger || !LayerAllowed(collider.gameObject,owner) || Managed(collider.transform,owner) || UnderMarker(collider.transform)) continue;
                    if(collider.GetComponentInParent<TerrainChunkView>() is TerrainChunkView chunk && chunk.GetComponentInParent<MeshTerrain>()==owner.Terrain)continue;
                    if(StageUtility.GetStageHandle(collider.gameObject)!=StageUtility.GetStageHandle(owner.gameObject))continue;
                    var b=TransformBounds(owner.transform.worldToLocalMatrix,collider.bounds);
                    string shape=collider.GetType().FullName;
                    if(collider is MeshCollider mesh)shape+="|"+TerrainScatterAuthoring.AssetKey(mesh.sharedMesh)+"|"+mesh.convex;
                    Add(collider.GetEntityId(),b,"collider|"+TerrainScatterAuthoring.HierarchyKey(collider.transform)+"|"+shape+"|"+TerrainScatterAuthoring.BoundsKey(b));
                }
            Descriptors.Sort(StringComparer.Ordinal);
        }
        static bool Eligible(ScatterObstacle marker,TerrainScatterOwner owner) => marker.enabled && marker.Active && LayerAllowed(marker.gameObject,owner) && StageUtility.GetStageHandle(marker.gameObject)==StageUtility.GetStageHandle(owner.gameObject);
        static bool LayerAllowed(GameObject go,TerrainScatterOwner owner) => (owner.ObstacleLayers.value & (1<<go.layer))!=0;
        static bool Managed(Transform t,TerrainScatterOwner owner)
        {
            var instance=t.GetComponentInParent<TerrainScatterInstance>();
            return instance && instance.Owner==owner;
        }
        void Add(EntityId source,Bounds b,string descriptor)
        {
            if(!Finite(b.center)||!Finite(b.size))throw new InvalidOperationException("An obstacle has nonfinite bounds. Correct its transform before regenerating.");
            bounds.Add(b);Descriptors.Add(descriptor);orderedDescriptors.Add(descriptor);SourceBounds[source]=b;
            TerrainScatterSolver.ValidateCoordinates(b.min.x,b.max.x,b.min.z,b.max.z);
        }
        /// <summary>Only immutable index data is shared; ordered indices retain comparison traversal and budgets.</summary>
        internal bool TryReuseIndex(TerrainScatterObstacles previous)
        {
            if(previous?.index==null||previous.bounds.Count!=bounds.Count)return false;
            for(int i=0;i<bounds.Count;i++)
                if(!bounds[i].Equals(previous.bounds[i])||orderedDescriptors[i]!=previous.orderedDescriptors[i])return false;
            index=previous.index;return true;
        }
        void EnsureIndex()
        {
            if(index!=null)return;
            index=new SpatialIndex(bounds);IndexBuildCount++;
        }

        internal bool Intersects(Bounds candidate,ref long comparisons,int budget)
        {
            TerrainScatterSolver.ValidateCoordinates(candidate.min.x,candidate.max.x,candidate.min.z,candidate.max.z);
            EnsureIndex();visited.Clear();long work=comparisons;
            bool Test(int i)
            {
                if(!visited.Add(i))return false;
                work++;if(work>budget)throw new InvalidOperationException("Scatter comparison budget exceeded. Reduce density, clearance, or obstacle complexity, or increase Comparison Budget.");
                return candidate.Intersects(bounds[i]);
            }
            try
            {
            foreach(int obstacle in index.Large)if(Test(obstacle))return true;
            int x0=Mathf.FloorToInt(candidate.min.x/CellSize),x1=Mathf.FloorToInt(candidate.max.x/CellSize),z0=Mathf.FloorToInt(candidate.min.z/CellSize),z1=Mathf.FloorToInt(candidate.max.z/CellSize);
            if(((long)x1-x0+1)*((long)z1-z0+1)>4096)
            {for(int i=0;i<bounds.Count;i++)if(Test(i))return true;return false;}
            for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++)if(index.Cells.TryGetValue(new Vector2Int(x,z),out var list))foreach(int i in list)if(Test(i))return true;
            return false;
            }
            finally{comparisons=work;}
        }
        internal static Bounds TransformBounds(Matrix4x4 matrix,Bounds value)
        {
            Vector3 c=matrix.MultiplyPoint3x4(value.center),e=value.extents;
            Vector3 x=matrix.MultiplyVector(new Vector3(e.x,0,0)),y=matrix.MultiplyVector(new Vector3(0,e.y,0)),z=matrix.MultiplyVector(new Vector3(0,0,e.z));
            return new Bounds(c,2*(Abs(x)+Abs(y)+Abs(z)));
        }
        static Vector3 Abs(Vector3 v)=>new Vector3(Mathf.Abs(v.x),Mathf.Abs(v.y),Mathf.Abs(v.z));
        static bool Finite(Vector3 v)=>TerrainScatterSolver.Finite(v.x)&&TerrainScatterSolver.Finite(v.y)&&TerrainScatterSolver.Finite(v.z);
    }
}
