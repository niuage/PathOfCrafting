using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace TerrainAuthoring.Editor
{
    /// <summary>Deterministic preparation with committed tile reuse and bounded local spacing. Does not mutate scene objects.</summary>
    public static partial class TerrainScatterSolver
    {
        public const float TileSize=8;
        internal static TerrainScatterSpacing.Execution SpacingExecution=TerrainScatterSpacing.Execution.Auto;
        internal sealed class Placement
        {
            internal TerrainScatterRegion Region;
            internal TerrainScatterEntry Entry;
            internal string Key;
            internal Vector3 Position, Scale;
            internal Quaternion Rotation;
            internal float Radius;
            internal Bounds Bounds;
            internal ulong Priority;
        }
        internal sealed class Result
        {
            internal readonly List<Placement> Placements=new List<Placement>();
            internal int Candidates, SurfaceRejected, FilterRejected, ObstacleRejected, SpacingRejected;
            internal string Signature;
            internal SolveState NextState;
        }
        sealed class RegionInput
        {
            internal TerrainScatterRegion Region;
            internal TerrainScatterGeometry Geometry;
            internal TerrainScatterEntry[] Entries;
            internal double Density,Weight;
            internal int X0,X1,Z0,Z1;
        }
        // Tuple encoding is fixed: UTF-16 layout ID hash, unsigned seed, signed tile bits,
        // ordinal, then channel; each member is absorbed through SplitMix64 in that order.
        public static ulong SplitMix64(ulong value)
        {unchecked{value+=0x9e3779b97f4a7c15UL;value=(value^(value>>30))*0xbf58476d1ce4e5b9UL;value=(value^(value>>27))*0x94d049bb133111ebUL;return value^(value>>31);}}
        public static ulong CandidateHash(string layoutId,int seed,int x,int z,int ordinal,ulong channel)
        {
            unchecked
            {
                ulong h=14695981039346656037UL;
                foreach(char c in layoutId??string.Empty){h^=c;h*=1099511628211UL;}
                h=SplitMix64(h^(uint)seed);h=SplitMix64(h^(uint)x);h=SplitMix64(h^(uint)z);h=SplitMix64(h^(uint)ordinal);return SplitMix64(h^channel);
            }
        }
        static double Unit(ulong value)=>(value>>11)*(1.0/9007199254740992.0);
        static float Range(Vector2 range,ulong hash)=>(float)(range.x+(range.y-range.x)*Unit(hash));
        public static bool Finite(float v)=>!float.IsNaN(v)&&!float.IsInfinity(v);
        internal static void ValidateCoordinates(params float[] coordinates)
        {foreach(float value in coordinates)if(!Finite(value)||Mathf.Abs(value)>8000000)throw new InvalidOperationException("Scatter bounds exceed the supported terrain-local range (±8,000,000 units). Correct region or obstacle bounds.");}
        static void Require(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
        static void RangeValid(Vector2 v,string label,bool positive=false)
        {Require(Finite(v.x)&&Finite(v.y)&&v.y>=v.x&&(!positive||v.x>0),positive?"Set "+label+" to two numbers above 0, with Min <= Max. Use 1, 1 to keep the prefab's original size.":label+" must contain a finite, ordered range.");}
        internal static Result Prepare(TerrainScatterOwner owner)
        {
            Require(owner&&owner.Terrain,"Scatter needs a terrain owner.");
            Require(owner.HasSupportedTransform(out string transformError),transformError);
            Require(owner.CandidateBudget>0&&owner.InstanceBudget>0&&owner.ComparisonBudget>0,"Scatter budgets must be positive.");
            TerrainScatterSurface surface;
            using(TerrainScatterPerformance.Measure(TerrainScatterPerformance.Phase.Surface))surface=TerrainScatterCache.GetSurface(owner);
            if(TerrainScatterPerformance.Current!=null){TerrainScatterPerformance.Current.SurfaceCacheHits=surface.ReusedChunkCount;TerrainScatterPerformance.Current.SurfaceCacheMisses=surface.BuiltChunkCount;}
            var inputs=new List<RegionInput>();var ids=new HashSet<string>(StringComparer.Ordinal);long estimated=0;
            using(TerrainScatterPerformance.Measure(TerrainScatterPerformance.Phase.InputsGeometry))
            {
            foreach(var region in owner.Regions.Where(r=>r&&r.enabled&&r.gameObject.activeInHierarchy).OrderBy(r=>r.LayoutId,StringComparer.Ordinal))
            {
                Require(region.Owner==owner&&region.transform.IsChildOf(owner.transform),"A scatter region is outside its owner's hierarchy. Recreate the region or restore its parent.");
                Require(!string.IsNullOrEmpty(region.LayoutId)&&ids.Add(region.LayoutId),"Scatter region layout IDs must be unique. Duplicate a region through the Scatter page.");
                var regionMatrix=owner.transform.worldToLocalMatrix*region.transform.localToWorldMatrix;
                var rx=(Vector3)regionMatrix.GetColumn(0);var ry=(Vector3)regionMatrix.GetColumn(1);var rz=(Vector3)regionMatrix.GetColumn(2);float rs=rx.magnitude;
                Require(Finite(rs)&&rs>0&&Mathf.Abs(ry.magnitude-rs)<rs*.0001f&&Mathf.Abs(rz.magnitude-rs)<rs*.0001f&&Mathf.Abs(Vector3.Dot(rx,ry))<rs*rs*.0001f&&Mathf.Abs(Vector3.Dot(rx,rz))<rs*rs*.0001f&&Mathf.Abs(Vector3.Dot(ry,rz))<rs*rs*.0001f&&regionMatrix.determinant>0,"Scatter region roots require positive uniform scale without shear.");
                Require(region.Profile,"Region '"+region.name+"' needs a Scatter Profile.");
                Require(Finite(region.DensityMultiplier)&&region.DensityMultiplier>=0&&Finite(region.Profile.Density)&&region.Profile.Density>=0,"Candidate density must be finite and nonnegative.");
                Require(region.Profile.Entries!=null,"Scatter Profile entries are missing.");
                var entries=region.Profile.Entries.Where(e=>e!=null&&e.Enabled&&e.Weight!=0).OrderBy(e=>e.Id,StringComparer.Ordinal).ToArray();
                var entryIds=new HashSet<string>(StringComparer.Ordinal);double weight=0;
                foreach(var entry in entries)
                {
                    try{ValidateEntry(entry);}
                    catch(InvalidOperationException invalid)
                    {
                        string prefab=entry.Prefab?entry.Prefab.name:"no prefab assigned";
                        throw new InvalidOperationException("Profile '"+region.Profile.name+"', entry "+(region.Profile.Entries.IndexOf(entry)+1)+" ("+prefab+"): "+invalid.Message,invalid);
                    }
                    Require(!string.IsNullOrEmpty(entry.Id)&&entryIds.Add(entry.Id),"Profile entry IDs must be nonempty and unique.");weight+=entry.Weight;
                }
                Require(TerrainScatterCache.TryGetGeometry(region,out var geometry,out string error),"Region '"+region.name+"': "+error);
                var b=geometry.Bounds;var support=surface.SupportBounds;ValidateCoordinates(b.xMin,b.xMax,b.yMin,b.yMax,support.xMin,support.xMax,support.yMin,support.yMax);
                float minX=Mathf.Max(b.xMin,support.xMin),maxX=Mathf.Min(b.xMax,support.xMax),minZ=Mathf.Max(b.yMin,support.yMin),maxZ=Mathf.Min(b.yMax,support.yMax);
                if(entries.Length==0||weight==0||minX>=maxX||minZ>=maxZ)continue;
                var input=new RegionInput{Region=region,Geometry=geometry,Entries=entries,Weight=weight,Density=(double)region.Profile.Density*region.DensityMultiplier,X0=Mathf.FloorToInt(minX/TileSize),X1=Mathf.FloorToInt(maxX/TileSize),Z0=Mathf.FloorToInt(minZ/TileSize),Z1=Mathf.FloorToInt(maxZ/TileSize)};
                double perTile=input.Density*TileSize*TileSize;Require(perTile<=owner.CandidateBudget,"Candidate budget exceeded by one tile. Reduce density or increase Candidate Budget.");
                long tiles=checked(((long)input.X1-input.X0+1)*((long)input.Z1-input.Z0+1));
                // Exact counts are evaluated before projection. The conservative bound avoids huge empty tile walks.
                Require(tiles<=Math.Max(1000000L,(long)owner.CandidateBudget*16),"Scatter source spans too many tiles. Reduce its bounds.");
                for(int z=input.Z0;z<=input.Z1;z++)for(int x=input.X0;x<=input.X1;x++)
                {estimated=checked(estimated+TileCount(input,x,z));Require(estimated<=owner.CandidateBudget,"Candidate budget exceeded. Reduce density or region size, or increase Candidate Budget.");}
                inputs.Add(input);
            }
            }
            TerrainScatterObstacles obstacles;
            using(TerrainScatterPerformance.Measure(TerrainScatterPerformance.Phase.Obstacles))obstacles=new TerrainScatterObstacles(owner);
            if(TerrainScatterPerformance.Current!=null)TerrainScatterPerformance.Current.Candidates=(int)estimated;
            var result=PrepareIncremental(owner,surface,inputs,(int)estimated,obstacles);
            using(TerrainScatterPerformance.Measure(TerrainScatterPerformance.Phase.Signature))result.Signature=TerrainScatterAuthoring.ComputeSourceSignature(owner,obstacles);
            return result;
        }
        static int TileCount(RegionInput input,int x,int z)
        {double n=input.Density*TileSize*TileSize;return checked((int)Math.Floor(n)+(Unit(CandidateHash(input.Region.LayoutId,input.Region.Seed,x,z,-1,0))<n-Math.Floor(n)?1:0));}
        static void ValidateEntry(TerrainScatterEntry e)
        {
            Require(Finite(e.Weight)&&e.Weight>0,"Active prefab frequency must be finite and nonnegative.");
            Require(e.Prefab&&PrefabUtility.IsPartOfPrefabAsset(e.Prefab)&&AssetDatabase.IsMainAsset(e.Prefab),"Active scatter entries require a prefab asset from the Project window.");
            Require(!e.Prefab.GetComponentInChildren<TerrainScatterInstance>(true),"Prefabs containing scatter-instance bookkeeping cannot be scattered. Export or detach them first.");
            Require(!e.Prefab.GetComponentInChildren<MeshTerrain>(true)&&!e.Prefab.GetComponentInChildren<TerrainScatterOwner>(true),"Terrain and scatter-owner prefabs cannot be scattered recursively.");
            Require(Finite(e.Radius)&&e.Radius>=0&&Finite(e.GroundOffset)&&Finite(e.Alignment)&&e.Alignment>=0&&e.Alignment<=1,"Clearance and placement settings must be finite; clearance must be nonnegative and alignment between zero and one.");
            RangeValid(e.Scale,"Uniform scale",true);RangeValid(e.Yaw,"Yaw");RangeValid(e.Tilt,"Tilt");RangeValid(e.Slope,"Slope");if(e.LimitHeight)RangeValid(e.Height,"Height");if(e.OverrideVerticalBounds)RangeValid(e.VerticalBounds,"Vertical bounds");
            var q=e.Prefab.transform.localRotation;Require(Finite(q.x)&&Finite(q.y)&&Finite(q.z)&&Finite(q.w)&&q.x*q.x+q.y*q.y+q.z*q.z+q.w*q.w>.000001f,"Prefab root rotation must be finite and supported.");
            var s=e.Prefab.transform.localScale;Require(Finite(s.x)&&Finite(s.y)&&Finite(s.z)&&s.x>0&&s.y>0&&s.z>0,"Prefab root scale must be finite and positive.");
        }
        internal static Bounds PrefabBounds(GameObject prefab)
        {
            var result=new Bounds(Vector3.zero,Vector3.zero);var inverse=prefab.transform.worldToLocalMatrix;
            foreach(var filter in prefab.GetComponentsInChildren<MeshFilter>(true))if(filter.sharedMesh)result.Encapsulate(TerrainScatterObstacles.TransformBounds(inverse*filter.transform.localToWorldMatrix,filter.sharedMesh.bounds));
            foreach(var renderer in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))result.Encapsulate(TerrainScatterObstacles.TransformBounds(inverse*renderer.transform.localToWorldMatrix,renderer.localBounds));
            foreach(var collider in prefab.GetComponentsInChildren<Collider>(true))
            {
                Bounds b;
                if(collider is BoxCollider box)b=new Bounds(box.center,box.size);
                else if(collider is SphereCollider sphere)b=new Bounds(sphere.center,Vector3.one*sphere.radius*2);
                else if(collider is CapsuleCollider capsule){var size=Vector3.one*capsule.radius*2;size[capsule.direction]=Mathf.Max(capsule.height,size[capsule.direction]);b=new Bounds(capsule.center,size);}
                else if(collider is MeshCollider mesh&&mesh.sharedMesh)b=mesh.sharedMesh.bounds;
                else continue;
                result.Encapsulate(TerrainScatterObstacles.TransformBounds(inverse*collider.transform.localToWorldMatrix,b));
            }
            return result;
        }
    }
}
