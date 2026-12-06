using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;

namespace TerrainAuthoring.Editor
{
    /// <summary>Undo-aware authoring operations. Preparation is complete before the first prefab mutation.</summary>
    public static class TerrainScatterAuthoring
    {
        public static event Action Changed;
        public static TerrainScatterMetrics LastMetrics=>TerrainScatterPerformance.LastMetrics;
        static readonly HashSet<TerrainScatterOwner> applying=new HashSet<TerrainScatterOwner>();
        public static bool IsApplying=>applying.Count!=0;
        public static TerrainScatterOwner GetOrCreateOwner(MeshTerrain terrain)
        {
            if(!terrain||EditorUtility.IsPersistent(terrain)||EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Select a scene terrain and stop Play Mode before authoring scattering.");
            var owner=terrain.GetComponent<TerrainScatterOwner>();
            if(!owner){owner=Undo.AddComponent<TerrainScatterOwner>(terrain.gameObject);owner.OwnershipId=Guid.NewGuid().ToString("N");}
            EnsureRoots(owner);return owner;
        }
        static Transform CreateRoot(Transform parent,string name)
        {
            var go=new GameObject(GameObjectUtility.GetUniqueNameForSibling(parent,name));
            SceneManager.MoveGameObjectToScene(go,parent.gameObject.scene);go.transform.SetParent(parent,false);
            Undo.RegisterCreatedObjectUndo(go,"Create scatter hierarchy");return go.transform;
        }
        static void EnsureRoots(TerrainScatterOwner owner)
        {
            if(owner.PropsRoot&&owner.PropsRoot.IsChildOf(owner.transform)&&owner.DetachedRoot&&owner.DetachedRoot.IsChildOf(owner.PropsRoot))return;
            Undo.RecordObject(owner,"Create scatter hierarchy");
            if(!owner.PropsRoot||!owner.PropsRoot.IsChildOf(owner.transform))owner.PropsRoot=CreateRoot(owner.transform,"Props");
            if(!owner.DetachedRoot||!owner.DetachedRoot.IsChildOf(owner.PropsRoot))owner.DetachedRoot=CreateRoot(owner.PropsRoot,"Detached");
        }
        public static TerrainScatterRegion CreateRegion(TerrainScatterOwner owner,TerrainScatterMode mode,TerrainScatterProfile profile)
        {
            if(!owner)throw new ArgumentNullException(nameof(owner));EnsureRoots(owner);
            var root=CreateRoot(owner.PropsRoot,mode==TerrainScatterMode.Brush?"Brush region":mode==TerrainScatterMode.Corridor?"Spline corridor":"Filled loop");
            var region=Undo.AddComponent<TerrainScatterRegion>(root.gameObject);region.Owner=owner;region.Mode=mode;region.Profile=profile;region.LayoutId=Guid.NewGuid().ToString("N");
            if(mode!=TerrainScatterMode.Brush)Undo.AddComponent<SplineContainer>(root.gameObject);
            Undo.RecordObject(owner,"Add scatter region");owner.Regions.Add(region);MarkStale(owner,"New region: author its area, then Regenerate.");Persist(region);return region;
        }
        public static void NotifyChanged(TerrainScatterOwner owner)
        {
            if(TerrainScatterAutoRegenerate.ShouldIgnoreNotification(owner))return;
            MarkStale(owner,"Scatter source changed. Regenerate to update managed props.");
            TerrainScatterAutoRegenerate.Request(owner);
        }
        public static void MarkStale(TerrainScatterOwner owner,string reason)
        {
            if(!owner)return;
            if(owner.Status!=TerrainScatterStatus.Stale||owner.StatusMessage!=reason)Undo.RecordObject(owner,"Mark terrain scattering stale");
            owner.Status=TerrainScatterStatus.Stale;owner.StatusMessage=reason;Persist(owner);Changed?.Invoke();
        }
        public static bool Regenerate(TerrainScatterOwner owner)=>RegenerateCore(owner,false);
        internal static bool RegenerateReconciled(TerrainScatterOwner owner)=>RegenerateCore(owner,true);
        static bool RegenerateCore(TerrainScatterOwner owner,bool terrainAlreadyReconciled)
        {
            if(!owner)return false;
            TerrainScatterAutoRegenerate.Cancel(owner);
            if(EditorApplication.isPlayingOrWillChangePlaymode){MarkStale(owner,"Stop Play Mode before regenerating scattering.");return false;}
            if(!applying.Add(owner))return false;
            using var measurement=TerrainScatterPerformance.Begin();
            var metrics=measurement.Metrics;
            try
            {
                TerrainScatterSolver.Result prepared;
                try
                {
                    // Explicit regeneration must see source edits even before the queued terrain update runs.
                    if(!terrainAlreadyReconciled)
                        using(TerrainScatterPerformance.Measure(TerrainScatterPerformance.Phase.Reconcile))TerrainPersistence.Reconcile(owner.Terrain);
                    prepared=TerrainScatterSolver.Prepare(owner);
                }
                catch(Exception e){TerrainScatterSolver.Forget(owner);measurement.Complete(false,e.Message);Failure(owner,e.Message);return false;}
                metrics.Candidates=prepared.Candidates;metrics.Placements=prepared.Placements.Count;
                Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("Regenerate terrain scattering");
                try
                {
                    using var applyTiming=TerrainScatterPerformance.Measure(TerrainScatterPerformance.Phase.Apply);
                    EnsureRoots(owner);
                    var existing=new Dictionary<string,TerrainScatterInstance>(StringComparer.Ordinal);var remove=new List<TerrainScatterInstance>();
                    using(TerrainScatterPerformance.Measure(TerrainScatterPerformance.Phase.HierarchyScan))
                    foreach(var instance in owner.GetComponentsInChildren<TerrainScatterInstance>(true))
                        if(instance.Owner==owner)
                        {if((!instance.GeneratedRoot||instance.GeneratedRoot==instance.gameObject)&&!string.IsNullOrEmpty(instance.CandidateKey)&&!existing.ContainsKey(instance.CandidateKey))existing.Add(instance.CandidateKey,instance);else remove.Add(instance);}
                    foreach(var placement in prepared.Placements)
                    {
                        existing.TryGetValue(placement.Key,out var instance);
                        if(instance&&!MatchesPrefab(instance,placement.Entry.Prefab)){remove.Add(instance);instance=null;}
                        bool created=!instance;
                        GameObject go;
                        if(created)
                        {
                            go=(GameObject)PrefabUtility.InstantiatePrefab(placement.Entry.Prefab,owner.gameObject.scene);
                            if(!go)throw new InvalidOperationException("Could not instantiate prefab '"+placement.Entry.Prefab.name+"'.");
                            Undo.RegisterCreatedObjectUndo(go,"Create scattered prefab");
                            instance=Undo.AddComponent<TerrainScatterInstance>(go);metrics.Created++;
                        }
                        else go=instance.GeneratedRoot?instance.GeneratedRoot:instance.gameObject;
                        existing.Remove(placement.Key);
                        if(!placement.Region||!placement.Region.transform.IsChildOf(owner.PropsRoot))throw new InvalidOperationException("The region hierarchy changed during prefab creation. Restore it and Regenerate.");
                        var parent=placement.Region.transform;
                        var desiredPosition=parent.InverseTransformPoint(owner.transform.TransformPoint(placement.Position));
                        var desiredRotation=Quaternion.Inverse(parent.rotation)*owner.transform.rotation*placement.Rotation;
                        var parentScale=parent.lossyScale;var terrainScale=owner.transform.lossyScale;
                        var desiredScale=Vector3.Scale(placement.Scale,new Vector3(terrainScale.x/parentScale.x,terrainScale.y/parentScale.y,terrainScale.z/parentScale.z));
                        bool transformChanged=go.transform.parent!=parent||!Same(go.transform.localPosition,desiredPosition)||!Same(go.transform.localRotation,desiredRotation)||!Same(go.transform.localScale,desiredScale);
                        bool metadataChanged=instance.Owner!=owner||instance.Region!=placement.Region||instance.CandidateKey!=placement.Key||instance.EntryId!=placement.Entry.Id||instance.GeneratedRoot!=go||instance.Radius!=placement.Radius||!instance.ClearanceBounds.Equals(placement.Bounds)||!Same(instance.GeneratedLocalPosition,desiredPosition)||!Same(instance.GeneratedLocalRotation,desiredRotation)||!Same(instance.GeneratedLocalScale,desiredScale);
                        if(!created&&!transformChanged&&!metadataChanged){metrics.Unchanged++;continue;}
                        if(!created)metrics.Changed++;
                        if(transformChanged)
                        {
                            if(go.transform.parent!=parent)Undo.SetTransformParent(go.transform,parent,"Parent scattered prefab");
                            Undo.RecordObject(go.transform,"Place scattered prefab");
                            go.transform.SetLocalPositionAndRotation(desiredPosition,desiredRotation);go.transform.localScale=desiredScale;
                            Persist(go.transform);
                        }
                        if(metadataChanged)
                        {
                            Undo.RecordObject(instance,"Record scatter ownership");instance.Owner=owner;instance.Region=placement.Region;instance.CandidateKey=placement.Key;instance.EntryId=placement.Entry.Id;instance.GeneratedRoot=go;instance.Radius=placement.Radius;instance.ClearanceBounds=placement.Bounds;instance.GeneratedLocalPosition=desiredPosition;instance.GeneratedLocalRotation=desiredRotation;instance.GeneratedLocalScale=desiredScale;
                            Persist(instance);
                        }
                    }
                    remove.AddRange(existing.Values);
                    foreach(var instance in remove)if(instance){Undo.DestroyObjectImmediate(instance.gameObject);metrics.Destroyed++;}
                    string message="Current. "+prepared.Placements.Count+" managed props.";
                    if(owner.CompletedSignature!=prepared.Signature||owner.Status!=TerrainScatterStatus.Current||owner.StatusMessage!=message||owner.CandidateCount!=prepared.Candidates||owner.PlacementCount!=prepared.Placements.Count||owner.SurfaceRejected!=prepared.SurfaceRejected||owner.FilterRejected!=prepared.FilterRejected||owner.ObstacleRejected!=prepared.ObstacleRejected||owner.SpacingRejected!=prepared.SpacingRejected)
                    {
                        Undo.RecordObject(owner,"Complete terrain scattering");
                        owner.CompletedSignature=prepared.Signature;owner.Status=TerrainScatterStatus.Current;owner.StatusMessage=message;
                        owner.CandidateCount=prepared.Candidates;owner.PlacementCount=prepared.Placements.Count;owner.SurfaceRejected=prepared.SurfaceRejected;owner.FilterRejected=prepared.FilterRejected;owner.ObstacleRejected=prepared.ObstacleRejected;owner.SpacingRejected=prepared.SpacingRejected;
                        Persist(owner);
                    }
                    Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(group);
                    TerrainScatterSolver.Commit(owner,prepared);
                    measurement.Complete(true);
                    Changed?.Invoke();SceneView.RepaintAll();return true;
                }
                catch(Exception e)
                {
                    Undo.FlushUndoRecordObjects();Undo.RevertAllDownToGroup(group);
                    TerrainScatterSolver.Forget(owner);measurement.Complete(false,e.Message,true);
                    Failure(owner,"Scatter apply failed; the previous complete output was restored. "+e.Message);return false;
                }
            }
            finally{applying.Remove(owner);}
        }
        static bool Same(Vector3 a,Vector3 b)=>(a-b).sqrMagnitude<=1e-10f;
        static bool Same(Quaternion a,Quaternion b)=>Quaternion.Angle(a,b)<=.0001f;
        static bool MatchesPrefab(TerrainScatterInstance instance,GameObject prefab)
        {
            var root=instance.GeneratedRoot?instance.GeneratedRoot:instance.gameObject;
            return PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root)==AssetDatabase.GetAssetPath(prefab);
        }
        static void Failure(TerrainScatterOwner owner,string message)
        {
            Undo.RecordObject(owner,"Record scatter error");owner.Status=TerrainScatterStatus.Error;owner.StatusMessage=message;Persist(owner);Changed?.Invoke();
        }
        public static bool Detach(TerrainScatterInstance instance)
        {
            if(!instance||!instance.Owner||EditorApplication.isPlayingOrWillChangePlaymode||(instance.GeneratedRoot&&instance.GeneratedRoot!=instance.gameObject))return false;
            var owner=instance.Owner;var root=instance.GeneratedRoot?instance.GeneratedRoot:instance.gameObject;
            Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("Detach scattered prop");
            try
            {
                EnsureRoots(owner);
                var local=TerrainScatterObstacles.TransformBounds(root.transform.worldToLocalMatrix*owner.transform.localToWorldMatrix,instance.ClearanceBounds);
                Undo.SetTransformParent(root.transform,owner.DetachedRoot,"Detach scattered prop");
                var obstacle=root.GetComponent<ScatterObstacle>();if(!obstacle)obstacle=Undo.AddComponent<ScatterObstacle>(root);
                Undo.RecordObject(obstacle,"Preserve detached clearance");obstacle.Active=true;obstacle.LocalBounds=local;
                Undo.DestroyObjectImmediate(instance);MarkStale(owner,"A prop was detached. Regenerate to update managed spacing around it.");
                Persist(obstacle);Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(group);return true;
            }
            catch(Exception e){Undo.RevertAllDownToGroup(group);Debug.LogError("Could not detach scattered prop: "+e.Message,owner);return false;}
        }
        public static bool ValidateFreshness(TerrainScatterOwner owner,out string reason)
        {
            if(!owner){reason="Missing scatter owner.";return false;}
            if(owner.Status!=TerrainScatterStatus.Current){reason=owner.StatusMessage;return false;}
            try
            {
                if(!owner.HasSupportedTransform(out reason))return false;
                string signature=ComputeSourceSignature(owner);
                if(string.IsNullOrEmpty(owner.CompletedSignature)||signature!=owner.CompletedSignature){reason="Scatter dependencies changed. Select '"+owner.name+"' and Regenerate on the Scatter page.";return false;}
                var keys=new HashSet<string>(StringComparer.Ordinal);int count=0;
                if(owner.PropsRoot)foreach(var instance in owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>(true))
                {
                    if(instance.Owner!=owner)continue;count++;
                    var root=instance.GeneratedRoot?instance.GeneratedRoot:instance.gameObject;
                    if((instance.GeneratedRoot&&instance.GeneratedRoot!=instance.gameObject)||string.IsNullOrEmpty(instance.CandidateKey)||!keys.Add(instance.CandidateKey)||!instance.Region||instance.Region.Owner!=owner||root.transform.parent!=instance.Region.transform||(root.transform.localPosition-instance.GeneratedLocalPosition).sqrMagnitude>1e-10f||(root.transform.localScale-instance.GeneratedLocalScale).sqrMagnitude>1e-10f||Quaternion.Angle(root.transform.localRotation,instance.GeneratedLocalRotation)>.0001f)
                    {reason="A managed prop was moved or reparented. Detach props before hand editing, or Regenerate.";return false;}
                }
                if(count!=owner.PlacementCount){reason="Managed props were changed. Select '"+owner.name+"' and Regenerate on the Scatter page.";return false;}
                reason=null;return true;
            }
            catch(Exception e){reason="Scatter validation failed: "+e.Message;return false;}
        }
        public static string ComputeSourceSignature(TerrainScatterOwner owner)=>ComputeSourceSignature(owner,new TerrainScatterObstacles(owner));
        internal static string ComputeSourceSignature(TerrainScatterOwner owner,TerrainScatterObstacles obstacles)
            =>TerrainScatterFingerprint.Compute(owner,obstacles);
        internal static string AssetKey(UnityEngine.Object value)
        {
            if(!value)return "null";
            if(EditorUtility.IsPersistent(value)&&AssetDatabase.TryGetGUIDAndLocalFileIdentifier(value,out string guid,out long local))return guid+":"+local+":"+AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(value));
            if(value is Component component)return value.GetType().FullName+":"+HierarchyKey(component.transform);
            if(value is GameObject go)return "object:"+HierarchyKey(go.transform);
            return value.GetType().FullName+":"+value.name;
        }
        internal static string HierarchyKey(Transform value)
        {
            var result=new List<string>();for(var current=value;current;current=current.parent)result.Add(current.name+"["+current.GetSiblingIndex()+"]");result.Reverse();return string.Join("/",result);
        }
        static string F(float v)=>v.ToString("R",CultureInfo.InvariantCulture);
        static string VectorKey(Vector3 v)=>F(v.x)+","+F(v.y)+","+F(v.z);
        internal static string BoundsKey(Bounds b)=>VectorKey(b.center)+";"+VectorKey(b.size);
        internal static string MatrixKey(Matrix4x4 m){var s=new StringBuilder();for(int i=0;i<16;i++)s.Append(F(m[i])).Append(',');return s.ToString();}
        static void Persist(UnityEngine.Object value)
        {
            EditorUtility.SetDirty(value);PrefabUtility.RecordPrefabInstancePropertyModifications(value);
            var component=value as Component;if(component&&component.gameObject.scene.IsValid())EditorSceneManager.MarkSceneDirty(component.gameObject.scene);
        }
    }
}
