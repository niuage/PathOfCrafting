using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TerrainAuthoring.Editor
{
    /// <summary>Grass water-filter equivalence and stable packing across owner/lifecycle changes.</summary>
    public static class GrassBatchChecks
    {
        [Serializable] public sealed class Result { public bool passed; public int assertions; public string details; }
        static readonly BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Instance;
        public static Result Run()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Grass batch checks require Edit Mode.");
            for(int i=0;i<SceneManager.sceneCount;i++)if(SceneManager.GetSceneAt(i).isDirty)throw new InvalidOperationException("Save modified scenes first.");
            var result=new Result();var scene=EditorSceneManager.NewPreviewScene();var foreignScene=EditorSceneManager.NewPreviewScene();TerrainBakeCache cache=null;
            var grassProfile=ScriptableObject.CreateInstance<WaterProfile>();
            long native=TerrainPerformance.NativeBytes;var originalMode=TerrainGrassBatchMath.ExecutionMode;
            void Require(bool okay,string message){result.assertions++;if(!okay)throw new InvalidOperationException(message);}
            try
            {
                var terrain=Terrain(scene);terrain.chunks.Add(new TerrainChunkData(Vector2Int.zero,17*17,0));
                cache=ScriptableObject.CreateInstance<TerrainBakeCache>();cache.hideFlags=HideFlags.HideAndDontSave;cache.ownerTerrain=terrain;terrain.Cache=cache;
                var chunk=new TerrainCachedChunk{coordinate=Vector2Int.zero,grassHash="grass-batch-check"};cache.chunks.Add(chunk);
                for(int i=0;i<2305;i++)chunk.grass.Add(new TerrainGrassInstance{position=new Vector3((i%61)*.2f,(i%5-2)*.001f,(i/61)*.2f),normal=i%13==0?Vector3.one*.000001f:Vector3.up,shadingNormal=i%3==0?Vector3.zero:new Vector3(.2f,1,.1f).normalized,color=new Color(.2f,.4f,.3f,1),index=i,style=i%3,forced=i%7==0});
                var a=Water(terrain,new Rect(0,0,6,8),.001f);var b=Water(terrain,new Rect(0,0,6,8),.001f);
                var foreignTerrain=Terrain(foreignScene);
                for(int i=0;i<16;i++)Water(foreignTerrain,new Rect(i*20,0,10,10),1);
                var unusable=Water(terrain,new Rect(0,0,12,12),-1);unusable.surfaceRenderers=Array.Empty<MeshRenderer>();unusable.RefreshGeometry();
                var disabled=Water(terrain,new Rect(0,0,12,12),2);disabled.enabled=false;
                Tick(a,b,unusable);var snapshot=new List<WaterSurface>();TerrainWaterOccupancy.CollectBodies(terrain,snapshot);
                Require(snapshot.Count==2&&snapshot[0].SharesWorld(terrain),"Snapshot must exclude unrelated owner/stage, disabled and empty surfaces; overlaps stay active bodies.");
                var renderer=terrain.gameObject.AddComponent<TerrainGrassRenderer>();var rebuild=typeof(TerrainGrassRenderer).GetMethod("Rebuild",Private);
                void Check(string label)
                {
                    TerrainWaterOccupancy.CollectBodies(terrain,snapshot);var expected=new List<Vector3>();var indices=new List<int>();bool parity=true;
                    foreach(var g in chunk.grass){var root=terrain.transform.localToWorldMatrix.MultiplyPoint3x4(g.position);bool legacy=TerrainWaterOccupancy.IsSubmerged(terrain,root);parity&=legacy==TerrainWaterOccupancy.IsSubmerged(snapshot,root);if(!legacy){expected.Add(root);indices.Add(g.index);}}
                    foreach(var root in new[]{new Vector3(0,-1,0),new Vector3(-.000009f,-1,1),new Vector3(-.00002f,-1,1),new Vector3(1,0,1),new Vector3(1,-.000001f,1),new Vector3(float.NaN,-1,0)})parity&=TerrainWaterOccupancy.IsSubmerged(terrain,root)==TerrainWaterOccupancy.IsSubmerged(snapshot,root);
                    Require(parity,label+": snapshot and public query must agree at every root, tolerance boundary and nonfinite input.");
                    foreach(var execution in new[]{TerrainExecutionMode.Managed,TerrainExecutionMode.Burst,TerrainExecutionMode.Parallel,TerrainExecutionMode.Automatic})
                    {
                    TerrainGrassBatchMath.ExecutionMode=execution;
                    var boundaries=new[]{new Vector3(0,-1,0),new Vector3(-.000009f,-1,1),new Vector3(-.00002f,-1,1),new Vector3(1,0,1),new Vector3(1,-.000001f,1),new Vector3(float.NaN,-1,0),new Vector3(float.PositiveInfinity,-1,0),new Vector3(1,float.NaN,1),new Vector3(1,float.NegativeInfinity,1)};
                    var wantedVisible=Enumerable.Range(0,boundaries.Length).Where(i=>!TerrainWaterOccupancy.IsSubmerged(terrain,boundaries[i])).ToArray();var filtered=new List<int>();TerrainGrassBatchMath.Filter(snapshot,boundaries,filtered);
                    Require(filtered.SequenceEqual(wantedVisible),label+execution+": numerical job agrees at tolerance, height and nonfinite boundaries.");
                    TerrainGrassBatchMath.Filter(snapshot,Array.Empty<Vector3>(),filtered);Require(filtered.Count==0,"Zero-root filtering is empty.");
                    TerrainGrassBatchMath.Filter(snapshot,new[]{boundaries[0]},filtered);Require(filtered.Count==(TerrainWaterOccupancy.IsSubmerged(terrain,boundaries[0])?0:1),"Single-root filtering agrees.");
                    var normalCases=new List<TerrainGrassInstance>();foreach(float magnitude in new[]{0f,.000009f,.00001f,.000011f,1f})normalCases.Add(new TerrainGrassInstance{normal=new Vector3(magnitude,0,0),shadingNormal=Vector3.zero});
                    var normalRoots=new Vector3[normalCases.Count];var normalOutput=new Vector4[normalCases.Count];TerrainGrassBatchMath.Prepare(normalCases,Matrix4x4.identity,Vector3.zero,normalRoots,normalOutput);
                    Require(normalOutput.Select((n,i)=>(new Vector3(n.x,n.y,n.z)-normalCases[i].normal.normalized).sqrMagnitude<1e-12f).All(v=>v),"Normalization preserves Unity's zero/tiny cutoff.");
                    TerrainGrassBatchMath.Prepare(new List<TerrainGrassInstance>(),Matrix4x4.identity,Vector3.zero,Array.Empty<Vector3>(),Array.Empty<Vector4>());
                    TerrainGrassBatchMath.Prepare(new List<TerrainGrassInstance>{normalCases[4]},Matrix4x4.identity,Vector3.zero,new Vector3[1],new Vector4[1]);
                    renderer.Invalidate();rebuild.Invoke(renderer,null);Require(renderer.InstanceCount==expected.Count,label+": filtered root count must agree.");
                    var entries=(IDictionary)typeof(TerrainGrassRenderer).GetField("chunks",Private).GetValue(renderer);int at=0;bool ordered=true;
                    foreach(DictionaryEntry pair in entries)
                    {
                        var batches=(IEnumerable)pair.Value.GetType().GetField("batches").GetValue(pair.Value);
                        foreach(var batch in batches){var type=batch.GetType();int count=(int)type.GetField("count").GetValue(batch);var matrices=(Matrix4x4[])type.GetField("matrices").GetValue(batch);var styles=(Vector4[])type.GetField("styles").GetValue(batch);var normals=(Vector4[])type.GetField("normals").GetValue(batch);var colors=(Vector4[])type.GetField("colors").GetValue(batch);ordered&=count>0&&count<=1023;for(int i=0;i<count;i++,at++)
                        {
                            if(at>=expected.Count){ordered=false;continue;}var g=chunk.grass[indices[at]];var transform=terrain.transform.localToWorldMatrix;
                            var face=transform.MultiplyVector(g.normal).normalized;var normal=transform.MultiplyVector(g.shadingNormal.sqrMagnitude>.5f?g.shadingNormal:g.normal).normalized;
                            var wanted=new Vector4(normal.x,normal.y,normal.z,face.y);var wantedStyle=new Vector4(g.style,terrain.chunks[0].shape>=TerrainShape.SemiRound?1:0,g.index,g.forced?1:0);
                            ordered&=((Vector3)matrices[i].GetColumn(3)).Equals(expected[at])&&(normals[i]-wanted).sqrMagnitude<1e-10f&&styles[i].Equals(wantedStyle)&&colors[i].Equals((Vector4)g.color);
                        }}
                    }
                    Require(ordered&&at==expected.Count,label+": preserve original root order/index and 1023-instance batches.");
                    Require(((ICollection)typeof(TerrainGrassRenderer).GetField("waterBodies",Private).GetValue(renderer)).Count==0,label+": release the short-lived owner snapshot after filtering.");
                    int countBefore=renderer.BatchRebuildCount;rebuild.Invoke(renderer,null);Require(renderer.BatchRebuildCount==countBefore,label+": unchanged camera callbacks reuse batches.");
                    Require(renderer.CachedAttributeBytes==chunk.grass.Count*60L,label+": attribute cache accounts for60bytes per root.");
                    }
                }
                Check("Overlapping water");
                Require(a.GrassCutoffLevel==a.WorldLevel-.5f-TerrainWaterOccupancy.SubmergenceTolerance,"Unassigned water keeps the first half-unit of shallow grass.");
                a.profile=b.profile=grassProfile;
                int shallowCount=renderer.InstanceCount,shallowPrepared=renderer.AttributePreparationCount;
                int shallowSignature=TerrainWaterOccupancy.Signature(terrain);uint geometryRevision=a.OccupancyRevision;
                grassProfile.grassSubmergenceDepth=0;rebuild.Invoke(renderer,null);
                Require(renderer.InstanceCount<shallowCount,"Zero depth restores the immediate submerged-root cutoff without explicit renderer invalidation.");
                Require(renderer.AttributePreparationCount==shallowPrepared&&a.OccupancyRevision==geometryRevision,"Depth edits reuse grass attributes and water geometry.");
                Require(TerrainWaterOccupancy.Signature(terrain)!=shallowSignature,"Profile-only depth edits invalidate cached visibility.");
                grassProfile.grassSubmergenceDepth=.5f;rebuild.Invoke(renderer,null);
                Require(renderer.InstanceCount==shallowCount,"Increasing depth restores the original shallow grass placements.");
                float cutoff=a.GrassCutoffLevel;
                var depthRoots=new[]{new Vector3(1,a.WorldLevel-.25f,1),new Vector3(1,cutoff,1),new Vector3(1,cutoff-.00001f,1),new Vector3(20,cutoff-1,20)};
                Require(!TerrainWaterOccupancy.IsSubmerged(terrain,depthRoots[0])&&!TerrainWaterOccupancy.IsSubmerged(terrain,depthRoots[1])&&TerrainWaterOccupancy.IsSubmerged(terrain,depthRoots[2])&&!TerrainWaterOccupancy.IsSubmerged(terrain,depthRoots[3]),"Depth is vertical and only hides roots strictly below the cutoff inside water.");
                foreach(var execution in new[]{TerrainExecutionMode.Managed,TerrainExecutionMode.Burst,TerrainExecutionMode.Parallel,TerrainExecutionMode.Automatic})
                {
                    TerrainGrassBatchMath.ExecutionMode=execution;TerrainWaterOccupancy.CollectBodies(terrain,snapshot);var actual=new List<int>();TerrainGrassBatchMath.Filter(snapshot,depthRoots,actual);
                    Require(actual.SequenceEqual(new[]{0,1,3}),"Every filtering mode honors the configured depth and its exact boundary.");
                }
                a.profile=null;grassProfile.grassSubmergenceDepth=0;
                Require(TerrainWaterOccupancy.IsSubmerged(terrain,new Vector3(1,a.WorldLevel-.25f,1)),"An overlapping body's independent smaller depth can hide shallow roots.");
                grassProfile.grassSubmergenceDepth=-2;
                Require(b.GrassCutoffLevel==b.WorldLevel-TerrainWaterOccupancy.SubmergenceTolerance,"Negative scripted depths clamp to zero.");
                b.profile=null;rebuild.Invoke(renderer,null);
                Require(renderer.InstanceCount==shallowCount,"Removing a profile restores the default depth and visibility.");
                a.ownerTerrain=null;Check("Unowned polygon in the same world");a.ownerTerrain=terrain;
                a.surfaceRenderers[0].enabled=false;Tick(a);Require(!a.TryGetOccupancyBounds(out _),"Disabled mesh renderer contributes no water occupancy.");a.surfaceRenderers[0].enabled=true;Tick(a);Require(a.TryGetOccupancyBounds(out _),"Re-enabled mesh renderer restores occupancy.");
                int prepared=renderer.AttributePreparationCount;a.transform.position=Vector3.up*.002f;b.transform.position=Vector3.up*.002f;Tick(a,b);rebuild.Invoke(renderer,null);
                Require(renderer.AttributePreparationCount==prepared,"Water-only occupancy changes reuse prepared root/render attributes.");
                a.enabled=false;Tick(b);Check("Owner disabled; hidden peer revealed");
                b.enabled=false;Check("No eligible water with unrelated bodies present");
                terrain.transform.SetPositionAndRotation(new Vector3(512,-2,-128),Quaternion.Euler(23,71,14));terrain.transform.localScale=new Vector3(1.2f,.9f,1.4f);a.enabled=true;SetBounds(a,new Rect(511,-130,8,12));a.transform.position=Vector3.up*5;Check("Transformed terrain roots");
                // At512 one representable X step exceeds the query tolerance. Filter the exact
                // managed root positions against a translated shoreline and height threshold.
                var translated=Water(terrain,new Rect(512,0,1,1),1);TerrainWaterOccupancy.CollectBodies(terrain,snapshot);
                var boundaryRoots=new[]{new Vector3(512,-1,.5f),new Vector3(512-.00006103515625f,-1,.5f),new Vector3(512+.00006103515625f,-1,.5f),new Vector3(512.5f,1-TerrainWaterOccupancy.SubmergenceTolerance,.5f),new Vector3(512.5f,1-TerrainWaterOccupancy.SubmergenceTolerance-.000001f,.5f),new Vector3(512.5f,-1,-.000009f),new Vector3(512.5f,-1,-.00002f)};
                var boundaryExpected=Enumerable.Range(0,boundaryRoots.Length).Where(i=>!TerrainWaterOccupancy.IsSubmerged(terrain,boundaryRoots[i])).ToArray();
                foreach(var execution in new[]{TerrainExecutionMode.Managed,TerrainExecutionMode.Burst,TerrainExecutionMode.Parallel,TerrainExecutionMode.Automatic})
                {TerrainGrassBatchMath.ExecutionMode=execution;var actual=new List<int>();TerrainGrassBatchMath.Filter(snapshot,boundaryRoots,actual);Require(actual.SequenceEqual(boundaryExpected),"Translated shoreline and height-threshold filtering preserves managed-root visibility.");}
                UnityEngine.Object.DestroyImmediate(translated.gameObject);
                int prior=renderer.AttributePreparationCount;chunk.grassRevision++;rebuild.Invoke(renderer,null);Require(renderer.AttributePreparationCount==prior+1,"Grass revision invalidates render attributes.");
                prior=renderer.AttributePreparationCount;terrain.chunks[0].shape=TerrainShape.SemiRound;rebuild.Invoke(renderer,null);Require(renderer.AttributePreparationCount==prior+1,"Terrain shape invalidates cached style attributes.");
                prior=renderer.AttributePreparationCount;terrain.grassSize*=1.1f;rebuild.Invoke(renderer,null);Require(renderer.AttributePreparationCount==prior+1,"Grass size invalidates prepared rendering state.");
                prior=renderer.AttributePreparationCount;terrain.cellSize*=1.1f;rebuild.Invoke(renderer,null);Require(renderer.AttributePreparationCount==prior+1,"Cell size invalidates cached offsets and scale.");
                prior=renderer.AttributePreparationCount;terrain.samplesX++;rebuild.Invoke(renderer,null);Require(renderer.AttributePreparationCount==prior+1,"Stride changes invalidate chunk offsets even with unchanged grass lists.");
                prior=renderer.AttributePreparationCount;chunk.coordinate=terrain.chunks[0].coordinate=new Vector2Int(1,0);rebuild.Invoke(renderer,null);Require(renderer.AttributePreparationCount==prior+1,"Moving chunk coordinates invalidates positions and accent identity.");
                TerrainGrassBatchMath.ExecutionMode=TerrainExecutionMode.Burst;TerrainWaterOccupancy.CollectBodies(terrain,snapshot);
                var largeRoots=new Vector3[262145];var largeVisible=new List<int>();TerrainGrassBatchMath.Filter(snapshot,largeRoots,largeVisible);
                Require(largeVisible.Count==(TerrainWaterOccupancy.IsSubmerged(terrain,Vector3.zero)?0:largeRoots.Length),"Over-budget root count uses the public-query fallback with identical output.");
                renderer.enabled=false;Require(((ICollection)typeof(TerrainGrassRenderer).GetField("waterBodies",Private).GetValue(renderer)).Count==0,"Disable releases temporary body references.");
                Require(TerrainPerformance.NativeBytes==native,"Every temporary Burst buffer is released after filtering/preparation/fallback.");
                result.passed=true;result.details="Configurable grass depth, default/zero/negative depths, exact cutoff, overlapping profiles, live visibility invalidation and restoration, Managed/Burst/Parallel/Automatic parity, boundary/nonfinite roots, tiny-normal cutoff, owner/visibility isolation, attribute cache invalidation/reuse, stable1023packing, over-budget fallback and native cleanup passed.";return result;
            }
            finally{TerrainGrassBatchMath.ExecutionMode=originalMode;EditorSceneManager.ClosePreviewScene(scene);EditorSceneManager.ClosePreviewScene(foreignScene);if(cache)cache.Release();UnityEngine.Object.DestroyImmediate(grassProfile);}
        }
        public static Result RunSpatial()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Spatial grass checks require Edit Mode.");
            var scene=EditorSceneManager.NewPreviewScene();var result=new Result();
            void Require(bool value,string message){result.assertions++;if(!value)throw new InvalidOperationException(message);}
            try
            {
                var terrain=Terrain(scene);terrain.chunks.Add(new TerrainChunkData(Vector2Int.zero,17*17,0));
                var cache=terrain.CreateWorkingCache("Spatial grass checks");
                var chunk=new TerrainCachedChunk{coordinate=Vector2Int.zero,grassHash="spatial"};cache.chunks.Add(chunk);
                // Deliberately interleave distant roots. Authored order must not determine visibility.
                for(int i=0;i<16384;i++)chunk.grass.Add(new TerrainGrassInstance{position=new Vector3(((i*73)%128)*.125f,(i%7)*.03f,(((i*73)%16384)/128)*.125f),normal=Vector3.up,shadingNormal=new Vector3(.2f,1,.1f).normalized,color=new Color((i%17)/17f,.4f,.3f,1),index=i,style=i%3,forced=i%7==0});
                var renderer=terrain.gameObject.AddComponent<TerrainGrassRenderer>();var rebuild=typeof(TerrainGrassRenderer).GetMethod("Rebuild",Private);
                foreach(var rotation in new[]{Quaternion.identity,Quaternion.Euler(0,71,0),Quaternion.Euler(23,71,14)})
                {
                    terrain.transform.SetPositionAndRotation(rotation==Quaternion.identity?Vector3.zero:new Vector3(512,-2,-128),rotation);
                    terrain.transform.localScale=rotation==Quaternion.identity?Vector3.one:new Vector3(1.2f,.9f,1.4f);
                    rebuild.Invoke(renderer,null);
                    Require(renderer.InstanceCount==chunk.grass.Count&&renderer.BatchCount==(chunk.grass.Count+1022)/1023,"Spatial packing keeps every root and the minimum total batch count.");
                    var entries=(IDictionary)typeof(TerrainGrassRenderer).GetField("chunks",Private).GetValue(renderer);
                    var seen=new bool[chunk.grass.Count];bool parity=true;var bounds=new List<Bounds>();var counts=new List<int>();
                    foreach(DictionaryEntry pair in entries)
                    {
                        foreach(var batch in (IEnumerable)pair.Value.GetType().GetField("batches").GetValue(pair.Value))
                        {
                            var type=batch.GetType();int count=(int)type.GetField("count").GetValue(batch);var box=(Bounds)type.GetField("bounds").GetValue(batch);
                            var matrices=(Matrix4x4[])type.GetField("matrices").GetValue(batch);var styles=(Vector4[])type.GetField("styles").GetValue(batch);var colors=(Vector4[])type.GetField("colors").GetValue(batch);var normals=(Vector4[])type.GetField("normals").GetValue(batch);
                            bounds.Add(box);counts.Add(count);Require(count>0&&count<=1023,"Batch capacity");
                            for(int i=0;i<count;i++)
                            {
                                int index=(int)styles[i].z;if(index<0||index>=seen.Length||seen[index]){parity=false;continue;}seen[index]=true;
                                var g=chunk.grass[index];var matrix=terrain.transform.localToWorldMatrix;var root=matrix.MultiplyPoint3x4(g.position);
                                var normal=matrix.MultiplyVector(g.shadingNormal).normalized;var face=matrix.MultiplyVector(g.normal).normalized;
                                parity&=((Vector3)matrices[i].GetColumn(3)).Equals(root)&&colors[i].Equals((Vector4)g.color)&&styles[i].Equals(new Vector4(g.style,0,g.index,g.forced?1:0))&&(normals[i]-new Vector4(normal.x,normal.y,normal.z,face.y)).sqrMagnitude<1e-10f&&box.Contains(root);
                            }
                        }
                    }
                    Require(parity&&seen.All(v=>v),"Reordering preserves exact root position, identity, color, style, normals and conservative batch bounds without duplication.");
                    int before=renderer.BatchRebuildCount;rebuild.Invoke(renderer,null);Require(renderer.BatchRebuildCount==before,"Unchanged cameras reuse spatial packing.");
                    if(rotation==Quaternion.identity)
                    {
                        var view=Matrix4x4.Scale(new Vector3(1,1,-1))*Matrix4x4.TRS(new Vector3(3,40,3),Quaternion.Euler(90,0,0),Vector3.one).inverse;
                        var planes=GeometryUtility.CalculateFrustumPlanes(Matrix4x4.Ortho(-1.5f,1.5f,-1.5f,1.5f,.1f,100)*view);
                        int spatial=Enumerable.Range(0,bounds.Count).Where(i=>GeometryUtility.TestPlanesAABB(planes,bounds[i])).Sum(i=>counts[i]);int legacy=0;
                        for(int first=0;first<chunk.grass.Count;first+=1023)
                        {
                            int count=Mathf.Min(1023,chunk.grass.Count-first);var box=new Bounds(chunk.grass[first].position,Vector3.zero);
                            for(int i=1;i<count;i++)box.Encapsulate(chunk.grass[first+i].position);box.Expand(2.4f);
                            if(GeometryUtility.TestPlanesAABB(planes,box))legacy+=count;
                        }
                        Require(spatial<legacy*.8f,"A narrow camera submits at least 20% fewer blades than independent legacy source-order bounds.");
                    }
                }
                foreach(int count in new[]{4093,4092,1000,0})
                {
                    chunk.grass.RemoveRange(count,chunk.grass.Count-count);rebuild.Invoke(renderer,null);
                    Require(renderer.InstanceCount==count&&renderer.BatchCount==(count+1022)/1023,"Shrinking across the spatial threshold and empty lists removes stale batches.");
                }
                terrain.enabled=true;terrain.palette=TerrainPaletteBuilder.DefaultPalette();terrain.grassEnabled=true;
                var cameraObject=new GameObject("Excluded grass camera");SceneManager.MoveGameObjectToScene(cameraObject,scene);var camera=cameraObject.AddComponent<Camera>();camera.scene=scene;camera.cullingMask=0;
                renderer.Invalidate();int prior=renderer.BatchRebuildCount;
                typeof(TerrainGrassRenderer).GetMethod("Draw",Private).Invoke(renderer,new object[]{default(UnityEngine.Rendering.ScriptableRenderContext),camera});
                Require(renderer.BatchRebuildCount==prior&&(bool)typeof(TerrainGrassRenderer).GetField("dirty",Private).GetValue(renderer),"Excluded camera layers skip grass preparation.");
                renderer.enabled=false;
                var tiles=(List<int>[])typeof(TerrainGrassRenderer).GetField("spatialTiles",Private).GetValue(renderer);
                Require(tiles.All(tile=>tile==null)&&renderer.CachedAttributeBytes==0,"Disable releases spatial workspace and attribute caches.");
                result.passed=true;result.details="Dense interleaved roots, exact per-root attributes, transformed terrain, minimum draw count, conservative bounds, narrow-camera reduction, no-op reuse, sparse/empty transitions and workspace cleanup passed.";return result;
            }
            finally{EditorSceneManager.ClosePreviewScene(scene);}
        }
        public static Result RunIncremental()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Incremental checks require Edit Mode.");
            var scene=EditorSceneManager.NewPreviewScene();var result=new Result();long native=TerrainPerformance.NativeBytes;
            void Require(bool value,string message){result.assertions++;if(!value)throw new InvalidOperationException(message);}
            try
            {
                var terrain=Terrain(scene);var source=new TerrainChunkData(Vector2Int.zero,17*17,0);terrain.chunks.Add(source);
                var cache=terrain.CreateWorkingCache("Incremental grass checks");var chunk=new TerrainCachedChunk{coordinate=Vector2Int.zero,grassHash="incremental"};cache.chunks.Add(chunk);
                for(int i=0;i<16384;i++)chunk.grass.Add(new TerrainGrassInstance{position=new Vector3(((i*73)%128)*.125f,0,(((i*73)%16384)/128)*.125f),normal=Vector3.up,shadingNormal=new Vector3(.2f,1,.1f).normalized,color=new Color((i%17)/17f,.4f,.3f,1),index=i,style=i%3});
                Water(terrain,new Rect(0,0,6,8),1);
                var renderer=terrain.gameObject.AddComponent<TerrainGrassRenderer>();var rebuild=typeof(TerrainGrassRenderer).GetMethod("Rebuild",Private);rebuild.Invoke(renderer,null);
                var entries=(IDictionary)typeof(TerrainGrassRenderer).GetField("chunks",Private).GetValue(renderer);object reference=entries[chunk];var entryType=reference.GetType();
                var method=typeof(TerrainGrassRenderer).GetMethod("BuildChunkSteps",Private);
                var data=Activator.CreateInstance(entryType,true);var cancelled=((IEnumerable)method.Invoke(renderer,new[]{(object)chunk,source,data,true,true})).GetEnumerator();
                Require(cancelled.MoveNext(),"Runtime preparation yields before finishing all attributes");(cancelled as IDisposable)?.Dispose();
                Require(TerrainPerformance.NativeBytes==native,"Cancelling at a yield leaves no native allocation");
                data=Activator.CreateInstance(entryType,true);var steps=((IEnumerable)method.Invoke(renderer,new[]{(object)chunk,source,data,true,true})).GetEnumerator();int count=0;bool checkedPending=false;
                try
                {
                    while(steps.MoveNext())
                    {
                        count++;Require(TerrainPerformance.NativeBytes==native,"No TempJob buffer survives across preparation frames");
                        var scratch=(List<int>)typeof(TerrainGrassRenderer).GetField("visibleInstances",Private).GetValue(renderer);
                        if(!checkedPending&&scratch.Count>0)
                        {
                            int before=scratch.Count;var workType=typeof(TerrainGrassRenderer).GetNestedType("GrassWork",BindingFlags.NonPublic);
                            var pending=Activator.CreateInstance(workType,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new[]{(object)renderer,chunk,source,reference,true,0,0},null);
                            workType.GetMethod("Suspend").Invoke(pending,null);
                            Require(scratch.Count==before,"Cancelling a never-started request preserves another chunk's active preparation workspace");checkedPending=true;
                        }
                    }
                }
                finally{(steps as IDisposable)?.Dispose();}
                Require(checkedPending,"Pending-request cancellation exercised during active filtering/packing");
                Require(count>30,"Dense preparation exposes multiple attribute, grouping and batch units");
                var expected=(IList)entryType.GetField("batches").GetValue(reference);var actual=(IList)entryType.GetField("batches").GetValue(data);
                Require(actual.Count==expected.Count,"Stepped and synchronous preparation have equal batch count");
                bool same=true;
                for(int b=0;b<actual.Count;b++)
                {
                    var type=actual[b].GetType();int n=(int)type.GetField("count").GetValue(actual[b]);same&=n==(int)type.GetField("count").GetValue(expected[b]);
                    foreach(string field in new[]{"matrices","colors","styles","normals"})
                    {
                        var a=(Array)type.GetField(field).GetValue(actual[b]);var e=(Array)type.GetField(field).GetValue(expected[b]);
                        for(int i=0;i<n;i++)same&=a.GetValue(i).Equals(e.GetValue(i));
                    }
                    same&=((Bounds)type.GetField("bounds").GetValue(actual[b])).Equals((Bounds)type.GetField("bounds").GetValue(expected[b]));
                }
                Require(same,"Stepped preparation matches every synchronous matrix, color, style, normal and bound exactly, including water filtering");
                result.passed=true;result.details="Dense stepped/synchronous exact parity, bounded units, cancellation, water filtering and native disposal at every yield passed.";return result;
            }
            finally{EditorSceneManager.ClosePreviewScene(scene);}
        }
        static MeshTerrain Terrain(Scene scene)
        {
            var go=new GameObject("Grass batch check terrain");go.SetActive(false);SceneManager.MoveGameObjectToScene(go,scene);var t=go.AddComponent<MeshTerrain>();t.enabled=false;t.samplesX=t.samplesZ=17;t.cellSize=Vector2.one;t.grassEnabled=false;t.collision=false;t.runtimeAtlasEnabled=false;t.storage=TerrainStorage.RegenerateOnLoad;go.SetActive(true);return t;
        }
        static WaterSurface Water(MeshTerrain terrain,Rect bounds,float level)
        {
            var go=new GameObject("Grass batch check water");go.SetActive(false);SceneManager.MoveGameObjectToScene(go,terrain.gameObject.scene);go.transform.position=Vector3.up*level;go.AddComponent<WaterPolygon>();var surface=go.GetComponent<WaterSurface>();surface.ownerTerrain=terrain;go.SetActive(true);SetBounds(surface,bounds);return surface;
        }
        static void SetBounds(WaterSurface surface,Rect bounds)=>surface.GetComponent<WaterPolygon>().TrySetPoints(new[]{new Vector2(bounds.xMin,bounds.yMin),new Vector2(bounds.xMax,bounds.yMin),new Vector2(bounds.xMax,bounds.yMax),new Vector2(bounds.xMin,bounds.yMax)},out _);
        static void Tick(params WaterSurface[] bodies){foreach(var body in bodies)if(body&&body.isActiveAndEnabled)body.EnsureGeometry();}
    }
}
