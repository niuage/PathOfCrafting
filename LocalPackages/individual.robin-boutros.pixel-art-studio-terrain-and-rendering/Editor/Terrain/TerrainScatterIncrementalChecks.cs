using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;

namespace TerrainAuthoring.Editor
{
    public static class TerrainScatterIncrementalChecks
    {
        [Serializable] public sealed class Result {public bool passed;public int assertions,cases;public string details;}
        public static Result Run()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Stop Play Mode before incremental checks.");
            for(int i=0;i<SceneManager.sceneCount;i++)if(SceneManager.GetSceneAt(i).isDirty)throw new InvalidOperationException("Save modified scenes before incremental checks.");
            var result=new Result();void Require(bool value,string message){result.assertions++;if(!value)throw new InvalidOperationException(message);}
            var scene=EditorSceneManager.NewPreviewScene();var foreign=EditorSceneManager.NewPreviewScene();var selection=Selection.objects;
            string folder="Assets/__ScatterIncremental_"+Guid.NewGuid().ToString("N");AssetDatabase.CreateFolder("Assets",folder.Substring(7));
            TerrainScatterProfile profile=null;bool force=TerrainScatterSolver.ForceFullSolve;
            Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();
            try
            {
                TerrainScatterSolver.ForceFullSolve=false;
                var source=GameObject.CreatePrimitive(PrimitiveType.Cube);SceneManager.MoveGameObjectToScene(source,scene);source.transform.localScale=Vector3.one*.6f;
                var prefab=PrefabUtility.SaveAsPrefabAsset(source,folder+"/Prop.prefab");UnityEngine.Object.DestroyImmediate(source);
                var go=new GameObject("Incremental terrain");SceneManager.MoveGameObjectToScene(go,scene);var terrain=go.AddComponent<MeshTerrain>();
                terrain.samplesX=terrain.samplesZ=17;terrain.cellSize=Vector2.one;terrain.grassEnabled=false;terrain.collision=false;terrain.runtimeAtlasEnabled=false;
                for(int z=-1;z<2;z++)for(int x=-1;x<2;x++)terrain.AddChunk(new Vector2Int(x,z));TerrainPersistence.Reconcile(terrain);
                profile=ScriptableObject.CreateInstance<TerrainScatterProfile>();profile.Density=.3f;
                profile.Entries.Add(new TerrainScatterEntry{Id="small",Prefab=prefab,Radius=.18f,Scale=new Vector2(.7f,1.2f),Weight=2,GroundOffset=.3f});
                profile.Entries.Add(new TerrainScatterEntry{Id="large",Prefab=prefab,Radius=.55f,Scale=new Vector2(.8f,1.6f),Weight=1,GroundOffset=.3f,Alignment=.6f,Tilt=new Vector2(-5,5)});
                var owner=TerrainScatterAuthoring.GetOrCreateOwner(terrain);var brush=TerrainScatterAuthoring.CreateRegion(owner,TerrainScatterMode.Brush,profile);brush.LayoutId="incremental-brush";brush.Mask.Paint(new Vector2(8,8),40,1,0,false);

                TerrainScatterMetrics Generate(string label,bool compare=true)
                {
                    Require(TerrainScatterAuthoring.Regenerate(owner),label+": "+owner.StatusMessage);
                    var metrics=TerrainScatterAuthoring.LastMetrics;if(compare)Compare(label);return metrics;
                }
                void Compare(string label)
                {
                    TerrainScatterSolver.ForceFullSolve=true;TerrainScatterSolver.Result reference;
                    try{reference=TerrainScatterSolver.Prepare(owner);}finally{TerrainScatterSolver.ForceFullSolve=false;}
                    var actual=owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>(true).Where(i=>i.Owner==owner).ToDictionary(i=>i.CandidateKey);
                    Require(actual.Count==reference.Placements.Count,label+": local/full population counts differ.");
                    Require(owner.CandidateCount==reference.Candidates&&owner.SurfaceRejected==reference.SurfaceRejected&&owner.FilterRejected==reference.FilterRejected&&owner.ObstacleRejected==reference.ObstacleRejected&&owner.SpacingRejected==reference.SpacingRejected,label+": local/full rejection totals differ.");
                    Require(owner.CompletedSignature==reference.Signature,label+": local/full signatures differ.");
                    foreach(var desired in reference.Placements)
                    {
                        Require(actual.TryGetValue(desired.Key,out var instance),label+": local/full candidate key differs: "+desired.Key);
                        var parent=desired.Region.transform;var position=parent.InverseTransformPoint(owner.transform.TransformPoint(desired.Position));var rotation=Quaternion.Inverse(parent.rotation)*owner.transform.rotation*desired.Rotation;
                        var scale=Vector3.Scale(desired.Scale,Vector3.one*(owner.transform.lossyScale.x/parent.lossyScale.x));
                        Require((instance.transform.localPosition-position).sqrMagnitude<1e-8f&&(instance.transform.localScale-scale).sqrMagnitude<1e-8f&&Quaternion.Angle(instance.transform.localRotation,rotation)<.1f&&instance.Radius==desired.Radius&&instance.ClearanceBounds.Equals(desired.Bounds),label+": local/full transform or clearance differs: "+desired.Key);
                    }
                    result.cases++;
                }
                Generate("Initial full solve");var warm=Generate("Warm no-op");
                Require(warm.IncrementalSolve&&warm.RecomputedTiles==0&&warm.ReusedTiles==warm.TotalTiles&&warm.SpacingCompetitors==0&&warm.Changed==0,"Warm no-op must reuse independent eligibility and accepted spacing without rewriting props.");
                terrain.SetSample(-8,4,.4f);var local=Generate("Local terrain sample");
                Require(local.IncrementalSolve&&local.RecomputedTiles>0&&local.ReusedTiles>0&&local.SurfaceCacheMisses==1,"A local terrain edit must reuse untouched tile and chunk queries.");
                brush.Mask.Paint(new Vector2(-8,-4),2,1,.5f,true);local=Generate("Erase painted source");Require(local.ReusedTiles>0&&local.RecomputedTiles<local.TotalTiles,"Small painted source edits must retain distant eligibility.");
                brush.Mask.Paint(new Vector2(-8,-4),2,1,.5f,false);Generate("Restore painted source");
                owner.ExclusionMask.Paint(new Vector2(8,8),2,1,0,false);Generate("Persistent exclusion");
                owner.ExclusionMask.Paint(new Vector2(8,8),2,1,0,true);Generate("Restore excluded candidates");
                var obstacleObject=new GameObject("Local clearance marker");SceneManager.MoveGameObjectToScene(obstacleObject,scene);var obstacle=obstacleObject.AddComponent<ScatterObstacle>();obstacle.LocalBounds=new Bounds(new Vector3(6,0,6),new Vector3(4,4,4));
                Generate("New obstacle");obstacle.transform.position=new Vector3(8,0,0);local=Generate("Moved obstacle");Require(local.ReusedTiles>0,"Moving an obstacle should preserve distant independent candidates.");
                obstacle.Active=false;Generate("Disabled obstacle");UnityEngine.Object.DestroyImmediate(obstacleObject);Generate("Removed obstacle");
                var foreignObstacle=new GameObject("Ignored other scene");SceneManager.MoveGameObjectToScene(foreignObstacle,foreign);foreignObstacle.AddComponent<BoxCollider>().size=Vector3.one*1000;
                local=Generate("Other scene obstacle");Require(local.RecomputedTiles==0,"Other scenes must not invalidate the owner's independent population.");
                var corridor=TerrainScatterAuthoring.CreateRegion(owner,TerrainScatterMode.Corridor,profile);corridor.LayoutId="incremental-corridor";corridor.Width=2;
                corridor.Container.Spline=new Spline(new[]{new BezierKnot(new Vector3(-12,0,0)),new BezierKnot(new Vector3(0,0,6)),new BezierKnot(new Vector3(12,0,0)),new BezierKnot(new Vector3(28,0,6))});corridor.Container.Spline.SetTangentMode(TangentMode.AutoSmooth);
                Generate("Overlapping spline population");var knot=corridor.Container.Spline[0];knot.Position+=new Unity.Mathematics.float3(0,0,2);corridor.Container.Spline[0]=knot;
                local=Generate("Local corridor knot");Require(local.IncrementalSolve&&local.ReusedTiles>0,"A local corridor edit must preserve unaffected region tiles.");
                corridor.Width=5;Generate("Corridor width");
                var loop=TerrainScatterAuthoring.CreateRegion(owner,TerrainScatterMode.FilledLoop,profile);loop.LayoutId="incremental-loop";
                loop.Container.Spline=new Spline(new[]{new BezierKnot(new Vector3(1,0,1)),new BezierKnot(new Vector3(12,0,1)),new BezierKnot(new Vector3(12,0,12)),new BezierKnot(new Vector3(1,0,12))},true);loop.Container.Spline.SetTangentMode(TangentMode.Linear);
                Generate("Filled loop added");knot=loop.Container.Spline[1];knot.Position+=new Unity.Mathematics.float3(2,0,0);loop.Container.Spline[1]=knot;Generate("Filled loop boundary");
                profile.Entries[1].Radius=1.1f;Generate("Increased variable clearance");profile.Entries[1].Radius=.12f;Generate("Reduced clearance recovers suppressed candidates");
                profile.Density=.37f;Generate("Changed candidate density");brush.Seed++;Generate("Changed region seed");
                var removed=terrain.Find(new Vector2Int(1,1));terrain.chunks.Remove(removed);Generate("Chunk removal");terrain.AddChunk(new Vector2Int(1,1));Generate("Chunk restoration");
                // Exercise deterministic local/full equivalence after several accumulated edits, not only the first edit.
                var random=new System.Random(19);
                for(int i=0;i<8;i++)
                {
                    var point=new Vector2(random.Next(-12,29),random.Next(-12,29));
                    if(i%2==0)owner.ExclusionMask.Paint(point,1.5f,1,.5f,i%4==0);else terrain.SetSample(Mathf.RoundToInt(point.x),Mathf.RoundToInt(point.y),random.Next(1,5)*.1f);
                    Generate("Accumulated local edit "+i);
                }
                var retained=owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>().ToDictionary(i=>i.CandidateKey,i=>i.gameObject);int retainedCount=owner.PlacementCount;
                owner.CandidateBudget=1;Require(!TerrainScatterAuthoring.Regenerate(owner)&&owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>().Length==retainedCount,"Failed preparation must retain the last complete prefab population.");
                owner.CandidateBudget=250000;local=Generate("Recover failed preparation");Require(!local.IncrementalSolve,"After preparation failure, recovery must start from a complete solve.");
                var snapshots=owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>().ToDictionary(i=>i.CandidateKey,i=>i.transform.position);
                using(var stroke=new TerrainStroke(terrain,"Incremental Undo fixture")){terrain.SetSample(2,2,1);stroke.Finish();}
                Compare("Terrain gesture");Undo.PerformUndo();TerrainPersistence.Reconcile(terrain);
                Require(owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>().All(i=>(i.transform.position-snapshots[i.CandidateKey]).sqrMagnitude<1e-8f),"One Undo must restore ordinary output without regeneration.");
                local=Generate("After Undo cache invalidation");Require(!local.IncrementalSolve,"Undo must invalidate committed independent eligibility snapshots.");
                terrain.transform.SetPositionAndRotation(new Vector3(40,3,-10),Quaternion.Euler(10,25,4));terrain.transform.localScale=Vector3.one*1.5f;Generate("Terrain frame changed");
                profile.Entries[0].GroundOffset=5;Generate("Large ground offset");terrain.SetSample(-8,4,1.2f);Generate("Local terrain edit with lateral offset");
                var singleObject=new GameObject("Single chunk locality");SceneManager.MoveGameObjectToScene(singleObject,scene);var single=singleObject.AddComponent<MeshTerrain>();single.transform.position=Vector3.right*1000;
                single.samplesX=single.samplesZ=33;single.cellSize=Vector2.one;single.grassEnabled=false;single.collision=false;single.runtimeAtlasEnabled=false;single.AddChunk(Vector2Int.zero);TerrainPersistence.Reconcile(single);
                owner=TerrainScatterAuthoring.GetOrCreateOwner(single);owner.ObstacleLayers=0;var singleRegion=TerrainScatterAuthoring.CreateRegion(owner,TerrainScatterMode.Brush,profile);singleRegion.LayoutId="single-chunk-locality";singleRegion.Mask.Paint(new Vector2(16,16),30,1,0,false);
                Generate("Single chunk baseline");single.SetSample(16,16,.2f);local=Generate("One sample within one chunk");
                Require(local.IncrementalSolve&&local.RecomputedTiles>0&&local.RecomputedTiles<local.TotalTiles&&local.ReusedTiles>0,"One sample must not reevaluate the entire population even when the terrain has only one chunk.");
                uint revision=single.SourceRevision;single.chunks[0].heights[8*33+8]=.35f;local=Generate("Direct sample array mutation");
                Require(single.SourceRevision==revision&&local.RecomputedTiles>0&&local.RecomputedTiles<local.TotalTiles,"Direct source array edits without notifications must use actual source diffs and remain local.");
                single.chunks[0].ground[9*33+8]=1;Generate("Direct ground material mutation");single.chunks[0].walls[9*33+8]=3;Generate("Direct wall material mutation");single.chunks[0].grass[9*33+8]=GrassRule.Disabled;Generate("Direct grass source mutation");
                single.chunks[0].shape=TerrainShape.Spherical;Generate("Whole chunk shape fallback");
                result.passed=true;result.details="Full/local exact candidate, rejection, signature, pose and clearance equivalence across warm reuse, source/exclusion edits, moved/disabled/removed obstacles, overlapping corridors and loops, density/seed/variable-radius changes, missing/restored chunks, accumulated edits, failure recovery, Undo, owner transforms and lateral ground offsets passed.";
            }
            finally
            {
                TerrainScatterSolver.ForceFullSolve=force;Undo.RevertAllDownToGroup(group);Selection.objects=selection;EditorSceneManager.ClosePreviewScene(scene);EditorSceneManager.ClosePreviewScene(foreign);if(profile)UnityEngine.Object.DestroyImmediate(profile);AssetDatabase.DeleteAsset(folder);
            }
            return result;
        }
    }
}
