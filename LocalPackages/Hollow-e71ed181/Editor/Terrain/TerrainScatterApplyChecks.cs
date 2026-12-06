using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TerrainAuthoring.Editor
{
    public static class TerrainScatterApplyChecks
    {
        [Serializable] public sealed class Result {public bool passed;public int assertions;public string details;}
        public static Result Run()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Stop Play Mode before scatter apply checks.");
            for(int i=0;i<SceneManager.sceneCount;i++)if(SceneManager.GetSceneAt(i).isDirty)throw new InvalidOperationException("Save open scenes before scatter apply checks.");
            var result=new Result();void Require(bool condition,string message){result.assertions++;if(!condition)throw new InvalidOperationException(message);}
            var original=SceneManager.GetActiveScene();var selected=Selection.objects;Scene scene=default;
            string folder="Assets/__ScatterApply_"+Guid.NewGuid().ToString("N");AssetDatabase.CreateFolder("Assets",folder.Substring(7));
            Undo.IncrementCurrentGroup();int undo=Undo.GetCurrentGroup();
            try
            {
                scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);SceneManager.SetActiveScene(scene);
                var source=GameObject.CreatePrimitive(PrimitiveType.Cube);var prefab=PrefabUtility.SaveAsPrefabAsset(source,folder+"/Prop.prefab");UnityEngine.Object.DestroyImmediate(source);
                var profile=ScriptableObject.CreateInstance<TerrainScatterProfile>();profile.Density=.4f;profile.Entries.Add(new TerrainScatterEntry{Prefab=prefab,Radius=0});AssetDatabase.CreateAsset(profile,folder+"/Profile.asset");
                var terrain=new GameObject("Scatter apply terrain").AddComponent<MeshTerrain>();terrain.samplesX=terrain.samplesZ=17;terrain.cellSize=Vector2.one;
                terrain.storage=TerrainStorage.RegenerateOnLoad;terrain.collision=false;terrain.grassEnabled=false;terrain.runtimeAtlasEnabled=false;terrain.AddChunk(Vector2Int.zero);
                terrain.transform.SetPositionAndRotation(new Vector3(8,3,-4),Quaternion.Euler(0,27,0));terrain.transform.localScale=Vector3.one*1.7f;TerrainPersistence.Reconcile(terrain);
                var owner=TerrainScatterAuthoring.GetOrCreateOwner(terrain);owner.ObstacleLayers=0;var region=TerrainScatterAuthoring.CreateRegion(owner,TerrainScatterMode.Brush,profile);region.Mask.Paint(new Vector2(8,8),16,1,0,false);
                Require(TerrainScatterAuthoring.Regenerate(owner)&&owner.PlacementCount>2,"Initial population succeeds: "+owner.StatusMessage);
                var metrics=TerrainScatterAuthoring.LastMetrics;
                Require(metrics.Succeeded&&metrics.Created==owner.PlacementCount&&metrics.Changed==0&&metrics.Unchanged==0,"Initial metrics count created ordinary prefab roots.");
                var instances=owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>().ToDictionary(i=>i.CandidateKey,i=>i);
                var chosen=instances.Values.First();var collider=chosen.GetComponent<BoxCollider>();collider.enabled=false;PrefabUtility.RecordPrefabInstancePropertyModifications(collider);
                Require(EditorSceneManager.SaveScene(scene,folder+"/Scene.unity"),"Fixture saves before no-op dirty-state verification.");
                var overrides=EditorJsonUtility.ToJson(collider);int dirty=EditorUtility.GetDirtyCount(chosen.transform);int metadataDirty=EditorUtility.GetDirtyCount(chosen);
                Require(TerrainScatterAuthoring.Regenerate(owner),"No-op regeneration succeeds.");metrics=TerrainScatterAuthoring.LastMetrics;
                Require(metrics.Succeeded&&metrics.Unchanged==instances.Count&&metrics.Created==0&&metrics.Changed==0&&metrics.Destroyed==0,"No-op regeneration commits zero prefab changes.");
                Require(!scene.isDirty&&EditorUtility.GetDirtyCount(chosen.transform)==dirty&&EditorUtility.GetDirtyCount(chosen)==metadataDirty,"No-op regeneration leaves saved scenes and managed objects clean.");
                Require(EditorJsonUtility.ToJson(collider)==overrides&&!collider.enabled,"Component overrides survive unchanged output.");
                Require(owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>().All(i=>instances[i.CandidateKey]==i),"No-op output preserves every original instance identity.");
                var marker=new GameObject("Undo sentinel");Undo.RecordObject(marker.transform,"Apply check sentinel");marker.transform.localPosition=Vector3.one;Undo.FlushUndoRecordObjects();
                Require(TerrainScatterAuthoring.Regenerate(owner),"No-op regeneration after sentinel succeeds.");Undo.PerformUndo();
                Require(marker.transform.localPosition==Vector3.zero,"No-op regeneration does not insert an Undo action before an existing edit.");UnityEngine.Object.DestroyImmediate(marker);
                var expectedPosition=chosen.transform.position;var expectedRotation=chosen.transform.rotation;var expectedScale=chosen.transform.localScale;
                var wrongParent=new GameObject("Manual group").transform;wrongParent.SetParent(terrain.transform,false);wrongParent.localScale=Vector3.one*.7f;
                chosen.transform.SetParent(wrongParent,true);chosen.transform.position+=Vector3.up*3;chosen.transform.localScale*=2;
                Require(TerrainScatterAuthoring.Regenerate(owner),"Moved and reparented managed root is repaired.");metrics=TerrainScatterAuthoring.LastMetrics;
                Require(chosen.transform.parent==region.transform&&(chosen.transform.position-expectedPosition).sqrMagnitude<1e-8f&&Quaternion.Angle(chosen.transform.rotation,expectedRotation)<.001f&&(chosen.transform.localScale-expectedScale).sqrMagnitude<1e-8f,"Regeneration restores the desired parent and root TRS under transformed terrain.");
                Require(metrics.Changed==1&&metrics.Unchanged==instances.Count-1&&metrics.Created==0&&metrics.Destroyed==0&&!collider.enabled,"Only the moved root changes and its component override survives.");
                chosen.EntryId="incorrect bookkeeping";Require(TerrainScatterAuthoring.Regenerate(owner),"Managed metadata can be repaired without replacing its prefab.");
                Require(TerrainScatterAuthoring.LastMetrics.Changed==1&&chosen.EntryId==profile.Entries[0].Id,"Metadata repair counts exactly one changed root.");
                string signature=owner.CompletedSignature;owner.CandidateBudget=1;
                Require(!TerrainScatterAuthoring.Regenerate(owner),"Preparation failure is reported.");metrics=TerrainScatterAuthoring.LastMetrics;
                Require(!metrics.Succeeded&&!string.IsNullOrEmpty(metrics.Error)&&metrics.Created==0&&metrics.Changed==0&&metrics.Destroyed==0,"Failure publishes complete operation metrics with no committed prefab mutations.");
                Require(owner.CompletedSignature==signature&&owner.GetComponentsInChildren<TerrainScatterInstance>().Length==instances.Count,"Failed preparation preserves the last complete population and signature.");
                result.passed=true;result.details="No-op scene cleanliness, Undo history, ordinary prefab identities and component overrides; transformed-root repair, reparenting, metadata repair and failure metrics passed.";
            }
            finally
            {
                if(scene.IsValid()&&scene.isLoaded)EditorSceneManager.CloseScene(scene,true);
                if(original.IsValid()&&original.isLoaded)SceneManager.SetActiveScene(original);Selection.objects=selected;
                Undo.RevertAllDownToGroup(undo);AssetDatabase.DeleteAsset(folder);
            }
            return result;
        }
    }
}
