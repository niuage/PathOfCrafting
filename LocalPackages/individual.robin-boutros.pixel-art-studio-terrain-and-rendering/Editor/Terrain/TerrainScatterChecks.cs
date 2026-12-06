using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;

namespace TerrainAuthoring.Editor
{
    public static class TerrainScatterChecks
    {
        [Serializable] public sealed class Result { public bool passed;public int assertions;public string details; }
        public static Result Run()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Stop Play Mode before checks.");
            for(int i=0;i<SceneManager.sceneCount;i++)if(SceneManager.GetSceneAt(i).isDirty)throw new InvalidOperationException("Save modified scenes before checks.");
            var result=new Result();void Require(bool value,string message){result.assertions++;if(!value)throw new InvalidOperationException(message);}
            Require(TerrainScatterSolver.SplitMix64(0)==0xe220a8397b1dcdafUL,"SplitMix64 golden value.");
            Require(TerrainScatterSolver.CandidateHash("layout",1947,-2,3,0,1)==0xa2e86077b98c331dUL,"Signed tile/position-channel golden tuple.");
            Require(TerrainScatterSolver.CandidateHash("layout",1947,-2,3,-1,0)==0x7ad02f0bdf1ddef1UL,"Tile-count ordinal golden tuple.");
            Require(TerrainScatterSolver.CandidateHash("a",0,0,0,0,9)==0x47b89e417985e397UL,"Priority-channel golden tuple.");
            // A regular scene participates in the Editor Undo stack in Unity 6.6.
            var original=SceneManager.GetActiveScene();
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
            SceneManager.SetActiveScene(scene);
            var other=EditorSceneManager.NewPreviewScene();var selected=Selection.objects;
            string folder="Assets/__TerrainScatterChecks_"+Guid.NewGuid().ToString("N");AssetDatabase.CreateFolder("Assets",folder.Substring(7));
            TerrainScatterProfile profile=null;Mesh floor=null;TerrainBakeCache cache=null;
            Undo.IncrementCurrentGroup();int undo=Undo.GetCurrentGroup();
            try
            {
                var source=GameObject.CreatePrimitive(PrimitiveType.Cube);SceneManager.MoveGameObjectToScene(source,scene);source.name="Scatter check prefab";
                var prefab=PrefabUtility.SaveAsPrefabAsset(source,folder+"/Prop.prefab");UnityEngine.Object.DestroyImmediate(source);
                var go=new GameObject("Scatter checks terrain");SceneManager.MoveGameObjectToScene(go,scene);var terrain=go.AddComponent<MeshTerrain>();terrain.samplesX=17;terrain.samplesZ=17;terrain.cellSize=Vector2.one;terrain.blendMode=TerrainBlend.HardTriangles;terrain.AddChunk(Vector2Int.zero);
                floor=new Mesh{name="Scatter checks emitted floor"};floor.vertices=new[]{Vector3.zero,new Vector3(0,0,16),new Vector3(16,0,16),new Vector3(16,0,0)};floor.triangles=new[]{0,1,2,0,2,3};floor.colors=Enumerable.Repeat(Color.red,4).ToArray();
                floor.SetUVs(2,Enumerable.Repeat(Vector4.zero,4).ToList());floor.SetUVs(3,Enumerable.Repeat(new Vector4(1,0,0,0),4).ToList());floor.SetUVs(4,Enumerable.Repeat(Vector4.zero,4).ToList());floor.SetUVs(5,Enumerable.Repeat(Vector4.zero,4).ToList());floor.RecalculateBounds();
                cache=terrain.CreateWorkingCache("scatter-checks");cache.chunks.Add(new TerrainCachedChunk{coordinate=Vector2Int.zero,mesh=floor});
                profile=ScriptableObject.CreateInstance<TerrainScatterProfile>();profile.Density=.2f;profile.Entries.Add(new TerrainScatterEntry{Prefab=prefab,Radius=0,Id="fixture"});
                var owner=TerrainScatterAuthoring.GetOrCreateOwner(terrain);var region=TerrainScatterAuthoring.CreateRegion(owner,TerrainScatterMode.Brush,profile);region.LayoutId="layout";region.Mask.Paint(new Vector2(8,8),20,1,0,false);
                Require(TerrainScatterAuthoring.Regenerate(owner),"Initial complete solve: "+owner.StatusMessage);
                var initial=owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>().ToDictionary(i=>i.CandidateKey,i=>i.gameObject.GetEntityId());
                Require(initial.Count>20,"Fixture produces a useful population.");Require(TerrainScatterAuthoring.ValidateFreshness(owner,out var reason),"Fresh completed result verifies: "+reason);
                Require(TerrainScatterAuthoring.Regenerate(owner),"Repeated solve succeeds.");Require(owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>().All(i=>initial[i.CandidateKey]==i.gameObject.GetEntityId()),"Unchanged candidates reuse prefab objects.");
                profile.Density=.4f;Require(TerrainScatterAuthoring.Regenerate(owner),"Higher density succeeds.");var dense=owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>();Require(initial.Keys.All(key=>dense.Any(i=>i.CandidateKey==key)),"Density changes preserve candidate prefix when clearance is zero.");
                string before=owner.CompletedSignature;int count=owner.PlacementCount;owner.CandidateBudget=1;Require(!TerrainScatterAuthoring.Regenerate(owner),"Over-budget operation fails.");Require(owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>().Length==count&&owner.CompletedSignature==before,"Budget failure preserves the last complete hierarchy and signature.");owner.CandidateBudget=250000;
                var entry=profile.Entries[0];entry.Prefab=null;Require(!TerrainScatterAuthoring.Regenerate(owner),"Missing active prefab rejects before mutation.");Require(owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>().Length==count,"Missing active prefab preserves previous output.");entry.Prefab=prefab;entry.Radius=.5f;Require(TerrainScatterAuthoring.Regenerate(owner),"Radius solve succeeds.");
                var spaced=owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>();for(int a=0;a<spaced.Length;a++)for(int b=a+1;b<spaced.Length;b++){var d=spaced[a].transform.localPosition-spaced[b].transform.localPosition;Require(d.x*d.x+d.z*d.z>=.9999f,"Accepted variable-radius points respect circular clearance.");}
                var moved=spaced[0];var old=moved.transform.localPosition;moved.transform.localPosition+=Vector3.right;Require(!TerrainScatterAuthoring.ValidateFreshness(owner,out _),"Manual managed-root movement invalidates freshness.");moved.transform.localPosition=old;
                var foreign=new GameObject("Ignored foreign obstacle");SceneManager.MoveGameObjectToScene(foreign,other);foreign.AddComponent<ScatterObstacle>().LocalBounds=new Bounds(new Vector3(8,0,8),new Vector3(100,100,100));
                Require(TerrainScatterAuthoring.ValidateFreshness(owner,out _),"Other loaded scenes do not enter obstacle signatures.");
                Require(TerrainScatterAuthoring.Detach(moved),"Detach succeeds.");Require(moved==null&&owner.DetachedRoot.childCount==1,"Detach removes ownership and preserves the ordinary prefab.");var detached=owner.DetachedRoot.GetChild(0);Require(PrefabUtility.IsPartOfPrefabInstance(detached.gameObject)&&detached.GetComponent<ScatterObstacle>(),"Detached prefab connection and explicit obstacle are retained.");
                Require(TerrainScatterAuthoring.Regenerate(owner),"Managed population regenerates around detached obstacle.");Require(detached&&detached.parent==owner.DetachedRoot,"Regeneration preserves detached objects.");
                var obstacle=new GameObject("Blocking local marker");SceneManager.MoveGameObjectToScene(obstacle,scene);obstacle.AddComponent<ScatterObstacle>().LocalBounds=new Bounds(new Vector3(8,0,8),new Vector3(100,100,100));Require(!TerrainScatterAuthoring.ValidateFreshness(owner,out _),"Same-scene obstacle changes invalidate freshness.");Require(TerrainScatterAuthoring.Regenerate(owner)&&owner.PlacementCount==0,"Explicit obstacle blocks all candidates.");
                UnityEngine.Object.DestroyImmediate(obstacle);entry.Enabled=false;Require(TerrainScatterAuthoring.Regenerate(owner)&&owner.PlacementCount==0,"Intentionally disabled entries publish an empty complete population.");
                // Exercise actual terrain reconstruction and the originating TerrainStroke Undo group.
                entry.Enabled=true;terrain.runtimeAtlasEnabled=false;terrain.grassEnabled=false;terrain.collision=false;
                TerrainPersistence.Reconcile(terrain);Require(TerrainScatterAuthoring.Regenerate(owner),"Actual generated terrain prepares the stroke fixture.");
                var baseline=owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>().ToDictionary(i=>i.CandidateKey,i=>i.transform.position);
                Require(baseline.Count>0,"Actual mesher provides supporting floors with collision disabled.");
                string sourceBefore=JsonUtility.ToJson(terrain.chunks[0]);
                using(var stroke=new TerrainStroke(terrain,"Scatter integration height stroke"))
                {for(int z=0;z<terrain.samplesZ;z++)for(int x=0;x<terrain.samplesX;x++)terrain.SetSample(x,z,.75f);stroke.Finish();}
                Require(owner.Status==TerrainScatterStatus.Current&&TerrainScatterAuthoring.ValidateFreshness(owner,out _),"TerrainStroke reconstructs before synchronously updating scatter.");
                var raised=owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>();
                Require(raised.Length==baseline.Count&&raised.All(i=>Mathf.Abs(i.transform.position.y-baseline[i.CandidateKey].y-.75f)<.001f),"Finished stroke moves the complete population to the reconstructed surface.");
                string raisedSource=JsonUtility.ToJson(terrain.chunks[0]);
                Undo.PerformUndo();TerrainPersistence.Reconcile(terrain);
                Require(JsonUtility.ToJson(terrain.chunks[0])==sourceBefore,"One Undo restores authored height samples.");
                Require(owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>().All(i=>(i.transform.position-baseline[i.CandidateKey]).sqrMagnitude<1e-8f),"The same Undo restores ordinary prefab root transforms.");
                Require(TerrainScatterAuthoring.ValidateFreshness(owner,out _),"Undo read-only verification accepts the restored source and output.");
                Undo.PerformRedo();TerrainPersistence.Reconcile(terrain);
                Require(JsonUtility.ToJson(terrain.chunks[0])==raisedSource&&owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>().All(i=>Mathf.Abs(i.transform.position.y-.75f)<.001f),"One Redo restores source and generated prefab transforms together.");
                owner.CandidateBudget=1;var retained=owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>().ToDictionary(i=>i.CandidateKey,i=>i.transform.position);
                using(var stroke=new TerrainStroke(terrain,"Scatter invalid budget stroke"))
                {for(int z=0;z<terrain.samplesZ;z++)for(int x=0;x<terrain.samplesX;x++)terrain.SetSample(x,z,1.5f);stroke.Finish();}
                Require(terrain.chunks[0].heights.All(h=>Mathf.Abs(h-1.5f)<.001f)&&owner.Status==TerrainScatterStatus.Error,"A failed scatter solve retains the committed authored terrain intent and records an actionable error.");
                Require(owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>().All(i=>(i.transform.position-retained[i.CandidateKey]).sqrMagnitude<1e-8f),"Failed terrain gesture preserves the previous complete ordinary props.");
                owner.CandidateBudget=250000;Require(TerrainScatterAuthoring.Regenerate(owner),"Regeneration recovers after correcting the budget.");
                string profileSignature=TerrainScatterAuthoring.ComputeSourceSignature(owner);entry.Weight=2;
                Require(TerrainScatterAuthoring.ComputeSourceSignature(owner)!=profileSignature,"Shared profile setting edits invalidate the canonical fingerprint.");entry.Weight=1;
                var curve=TerrainScatterAuthoring.CreateRegion(owner,TerrainScatterMode.Corridor,profile);curve.gameObject.SetActive(false);
                curve.Container.Spline=new Spline(new[]{new BezierKnot(new Vector3(2,0,2)),new BezierKnot(new Vector3(10,0,2))});
                string curveSignature=TerrainScatterAuthoring.ComputeSourceSignature(owner);var knot=curve.Container.Spline[1];knot.Position=new Vector3(10,0,7);curve.Container.Spline[1]=knot;
                Require(TerrainScatterAuthoring.ComputeSourceSignature(owner)!=curveSignature,"Unity spline knot edits enter the fingerprint through serialized m_Splines.");
                result.passed=true;result.details="Golden hashing, signed tiles, density prefix, prefab reuse, budgets, missing assets, spacing, freshness, same-scene obstacle isolation and persistent Detach, actual TerrainStroke source/output Undo and Redo, failed-gesture retention and spline/profile fingerprints passed.";
            }
            finally
            {
                Undo.RevertAllDownToGroup(undo);Selection.objects=selected;SceneManager.SetActiveScene(original);EditorSceneManager.CloseScene(scene,true);EditorSceneManager.ClosePreviewScene(other);if(profile)UnityEngine.Object.DestroyImmediate(profile);if(floor)UnityEngine.Object.DestroyImmediate(floor);if(cache)UnityEngine.Object.DestroyImmediate(cache);AssetDatabase.DeleteAsset(folder);
            }
            return result;
        }
    }
}
