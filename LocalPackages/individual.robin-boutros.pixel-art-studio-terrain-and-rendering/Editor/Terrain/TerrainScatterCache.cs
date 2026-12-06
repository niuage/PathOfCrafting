using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Splines;
using Object = UnityEngine.Object;

namespace TerrainAuthoring.Editor
{
    /// <summary>Transient editor query snapshots. Reading a cache never writes assets or regenerates scene objects.</summary>
    [InitializeOnLoad]
    internal static class TerrainScatterCache
    {
        sealed class SurfaceEntry
        {
            internal MeshTerrain terrain;
            internal UnityEngine.SceneManagement.Scene scene;
            internal TerrainScatterSurface surface;
        }
        sealed class GeometryEntry
        {
            internal TerrainScatterOwner owner;
            internal UnityEngine.SceneManagement.Scene scene;
            internal ulong key;
            internal TerrainScatterGeometry geometry;
            internal string error;
        }
        sealed class BoundsEntry
        {
            internal ulong key;
            internal Bounds bounds;
        }
        static readonly Dictionary<Object,SurfaceEntry> surfaces=new Dictionary<Object,SurfaceEntry>();
        static readonly Dictionary<TerrainScatterRegion,GeometryEntry> geometries=new Dictionary<TerrainScatterRegion,GeometryEntry>();
        static readonly Dictionary<GameObject,BoundsEntry> prefabBounds=new Dictionary<GameObject,BoundsEntry>();
        internal static int GeometryBuildCount { get; private set; }
        internal static int PrefabBoundsBuildCount { get; private set; }

        static TerrainScatterCache()
        {
            Undo.undoRedoPerformed+=Clear;
            AssemblyReloadEvents.beforeAssemblyReload+=Clear;
            EditorSceneManager.sceneClosed+=scene=>Clear();
            EditorApplication.playModeStateChanged+=state=>Clear();
            EditorApplication.hierarchyChanged+=Prune;
            ObjectChangeEvents.changesPublished+=ObjectsChanged;
        }
        internal static TerrainScatterSurface GetSurface(TerrainScatterOwner owner)
        {
            if(!owner||!owner.Terrain)throw new ArgumentException("Scatter needs a terrain owner.",nameof(owner));
            return GetSurface(owner,owner.Terrain);
        }
        internal static TerrainScatterSurface GetSurface(MeshTerrain terrain)
        {
            if(!terrain)throw new ArgumentNullException(nameof(terrain));
            return GetSurface(terrain,terrain);
        }
        static TerrainScatterSurface GetSurface(Object scope,MeshTerrain terrain)
        {
            var scene=terrain.gameObject.scene;
            if(!surfaces.TryGetValue(scope,out var entry)||entry.terrain!=terrain||entry.scene!=scene)
            {
                var surface=new TerrainScatterSurface(terrain);
                surfaces[scope]=new SurfaceEntry{terrain=terrain,scene=scene,surface=surface};return surface;
            }
            entry.surface.Refresh();return entry.surface;
        }
        internal static bool TryGetGeometry(TerrainScatterRegion region,out TerrainScatterGeometry geometry,out string error)
        {
            if(!region){geometry=null;error="Assign a scatter region.";return false;}
            ulong key=GetGeometryKey(region);var scene=region.gameObject.scene;
            if(geometries.TryGetValue(region,out var entry)&&entry.owner==region.Owner&&entry.scene==scene&&entry.key==key)
            {geometry=entry.geometry;error=entry.error;return geometry!=null;}
            bool valid=TerrainScatterGeometry.TryCreate(region,out geometry,out error);
            geometries[region]=new GeometryEntry{owner=region.Owner,scene=scene,key=key,geometry=geometry,error=error};GeometryBuildCount++;
            return valid;
        }
        /// <summary>Hashes source values, including mutable mask samples and spline knots, rather than object identity alone.</summary>
        internal static ulong GetGeometryKey(TerrainScatterRegion region)
        {
            var hash=new Stamp();if(!region)return hash.Value;
            hash.Add(region.Owner);hash.Add(region.gameObject.scene.GetHashCode());hash.Add((int)region.Mode);hash.Add(region.Width);hash.Add(region.EdgeFalloff);
            hash.Add(region.DensityMultiplier);hash.Add(region.transform.localToWorldMatrix);
            if(region.Owner)hash.Add(region.Owner.transform.worldToLocalMatrix);
            if(region.Mode==TerrainScatterMode.Brush)
            {
                var mask=region.Mask;hash.Add(mask==null?-1:mask.Version);
                if(mask!=null)
                {
                    hash.Add(mask.Tiles.Count);
                    foreach(var tile in mask.Tiles)
                    {
                        hash.Add(tile==null?0:1);if(tile==null)continue;
                        hash.Add(tile.Coordinate.x);hash.Add(tile.Coordinate.y);hash.Add(tile.Samples==null?-1:tile.Samples.Length);
                        if(tile.Samples!=null)foreach(byte sample in tile.Samples)hash.Add(sample);
                    }
                }
            }
            else
            {
                var container=region.Container;hash.Add(container);
                if(container)
                {
                    hash.Add(container.transform.localToWorldMatrix);hash.Add(container.Splines.Count);
                    foreach(var spline in container.Splines)
                    {
                        hash.Add(spline==null?-1:spline.Count);if(spline==null)continue;hash.Add(spline.Closed?1:0);
                        for(int i=0;i<spline.Count;i++)
                        {
                            var knot=spline[i];hash.Add((Vector3)knot.Position);hash.Add((Vector3)knot.TangentIn);hash.Add((Vector3)knot.TangentOut);
                            hash.Add(knot.Rotation.value.x);hash.Add(knot.Rotation.value.y);hash.Add(knot.Rotation.value.z);hash.Add(knot.Rotation.value.w);
                            hash.Add((int)spline.GetTangentMode(i));
                        }
                    }
                }
            }
            return hash.Value;
        }
        internal static Bounds GetPrefabBounds(GameObject prefab)
        {
            if(!prefab)throw new ArgumentNullException(nameof(prefab));
            ulong key=PrefabKey(prefab);
            if(prefabBounds.TryGetValue(prefab,out var entry)&&entry.key==key)return entry.bounds;
            var bounds=TerrainScatterSolver.PrefabBounds(prefab);
            prefabBounds[prefab]=new BoundsEntry{key=key,bounds=bounds};PrefabBoundsBuildCount++;return bounds;
        }
        static ulong PrefabKey(GameObject prefab)
        {
            var hash=new Stamp();hash.Add(prefab);hash.Add(EditorUtility.GetDirtyCount(prefab));
            string path=AssetDatabase.GetAssetPath(prefab);if(!string.IsNullOrEmpty(path))hash.Add(AssetDatabase.GetAssetDependencyHash(path).ToString());
            // Also cover unsaved/direct component edits. These inexpensive source stamps avoid recalculating transformed bounds.
            foreach(var transform in prefab.GetComponentsInChildren<Transform>(true)){hash.Add(transform);hash.Add(transform.localToWorldMatrix);}
            foreach(var filter in prefab.GetComponentsInChildren<MeshFilter>(true)){hash.Add(filter.sharedMesh);if(filter.sharedMesh)hash.Add(filter.sharedMesh.bounds);}
            foreach(var renderer in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true)){hash.Add(renderer);hash.Add(renderer.localBounds);}
            foreach(var collider in prefab.GetComponentsInChildren<Collider>(true))
            {
                hash.Add(collider);
                if(collider is BoxCollider box){hash.Add(box.center);hash.Add(box.size);}
                else if(collider is SphereCollider sphere){hash.Add(sphere.center);hash.Add(sphere.radius);}
                else if(collider is CapsuleCollider capsule){hash.Add(capsule.center);hash.Add(capsule.radius);hash.Add(capsule.height);hash.Add(capsule.direction);}
                else if(collider is MeshCollider mesh){hash.Add(mesh.sharedMesh);if(mesh.sharedMesh)hash.Add(mesh.sharedMesh.bounds);}
            }
            return hash.Value;
        }
        internal static void Invalidate(TerrainScatterOwner owner)
        {
            if(!owner)return;surfaces.Remove(owner);
            var removed=new List<TerrainScatterRegion>();foreach(var pair in geometries)if(pair.Value.owner==owner)removed.Add(pair.Key);
            foreach(var region in removed)geometries.Remove(region);
        }
        internal static void InvalidateSurface(MeshTerrain terrain)
        {
            if(!terrain)return;var removed=new List<Object>();foreach(var pair in surfaces)if(pair.Value.terrain==terrain)removed.Add(pair.Key);
            foreach(var scope in removed)surfaces.Remove(scope);
        }
        internal static void InvalidateRegion(TerrainScatterRegion region){if(region)geometries.Remove(region);}
        internal static void Clear(){surfaces.Clear();geometries.Clear();prefabBounds.Clear();}
        static void Prune()
        {
            var scopes=new List<Object>();foreach(var pair in surfaces)if(!pair.Key||!pair.Value.terrain)scopes.Add(pair.Key);
            foreach(var scope in scopes)surfaces.Remove(scope);
            var regions=new List<TerrainScatterRegion>();foreach(var pair in geometries)if(!pair.Key||!pair.Value.owner)regions.Add(pair.Key);
            foreach(var region in regions)geometries.Remove(region);
            var prefabs=new List<GameObject>();foreach(var pair in prefabBounds)if(!pair.Key)prefabs.Add(pair.Key);
            foreach(var prefab in prefabs)prefabBounds.Remove(prefab);
        }
        static void ObjectsChanged(ref ObjectChangeEventStream stream)
        {
            for(int i=0;i<stream.length;i++)if(stream.GetEventType(i)==ObjectChangeKind.ChangeAssetObjectProperties)
            {
                stream.GetChangeAssetObjectPropertiesEvent(i,out var change);
                foreach(var entry in surfaces.Values)entry.surface.InvalidateMesh(change.entityId);
            }
        }
        struct Stamp
        {
            ulong value;
            internal ulong Value=>value==0?14695981039346656037UL:value;
            internal void Add(int number){unchecked{value=(Value^(uint)number)*1099511628211UL;}}
            internal void Add(float number)=>Add(number.GetHashCode());
            internal void Add(Object obj)=>Add(obj?obj.GetEntityId().GetHashCode():0);
            internal void Add(string text){Add(text==null?-1:text.Length);if(text!=null)foreach(char c in text)Add(c);}
            internal void Add(Vector3 v){Add(v.x);Add(v.y);Add(v.z);}
            internal void Add(Bounds bounds){Add(bounds.center);Add(bounds.size);}
            internal void Add(Matrix4x4 matrix){for(int i=0;i<16;i++)Add(matrix[i]);}
        }
    }
}
