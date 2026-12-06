using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;

namespace TerrainAuthoring.Editor
{
    /// <summary>Focused regression checks for reuse, in-place source mutation and transient-cache lifecycle.</summary>
    public static class TerrainScatterCacheChecks
    {
        [Serializable] public sealed class Result { public bool passed;public int assertions;public string details; }
        public static Result Run()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Stop Play Mode before cache checks.");
            for(int i=0;i<SceneManager.sceneCount;i++)if(SceneManager.GetSceneAt(i).isDirty)throw new InvalidOperationException("Save modified scenes before cache checks.");
            var result=new Result();void Require(bool condition,string message){result.assertions++;if(!condition)throw new InvalidOperationException(message);}
            var scene=EditorSceneManager.NewPreviewScene();var otherScene=EditorSceneManager.NewPreviewScene();
            string folder="Assets/__TerrainScatterCacheChecks_"+Guid.NewGuid().ToString("N");AssetDatabase.CreateFolder("Assets",folder.Substring(7));
            Undo.IncrementCurrentGroup();int undo=Undo.GetCurrentGroup();TerrainScatterCache.Clear();
            try
            {
                var go=new GameObject("Scatter cache checks");go.SetActive(false);SceneManager.MoveGameObjectToScene(go,scene);
                var terrain=go.AddComponent<MeshTerrain>();terrain.samplesX=terrain.samplesZ=3;terrain.cellSize=Vector2.one;terrain.grassEnabled=false;terrain.collision=false;terrain.runtimeAtlasEnabled=false;
                var a=terrain.AddChunk(Vector2Int.zero);var b=terrain.AddChunk(Vector2Int.right);var working=terrain.CreateWorkingCache("Scatter cache checks");
                var meshA=new Mesh{name="Cache first chunk"};var meshB=new Mesh{name="Cache second chunk"};
                working.chunks.Add(new TerrainCachedChunk{coordinate=a.coordinate,mesh=meshA,ownsMesh=true});
                working.chunks.Add(new TerrainCachedChunk{coordinate=b.coordinate,mesh=meshB,ownsMesh=true});
                SetHeight(a,1);SetHeight(b,1);TerrainGeneration.Build(terrain,a,meshA);TerrainGeneration.Build(terrain,b,meshB);
                working.chunks[0].sourceHash=terrain.SourceHash(a);working.chunks[1].sourceHash=terrain.SourceHash(b);
                var owner=go.AddComponent<TerrainScatterOwner>();
                var first=TerrainScatterCache.GetSurface(owner);
                Require(first.BuiltChunkCount==2&&first.TryProject(new Vector2(.4f,.4f),out var hit)&&Mathf.Abs(hit.Position.y-1)<.001f,"Initial cache builds emitted floor indexes.");
                var firstKeys=first.GetDependencyKeys();var snapshotBounds=first.GetSupportBounds();
                Require(firstKeys.Count==2&&snapshotBounds.Count==2,"Surface dependency and support snapshots contain both supporting chunks.");
                snapshotBounds.Clear();Require(first.GetSupportBounds().Count==2,"Mutating a returned bounds dictionary cannot alter the surface index.");
                var same=TerrainScatterCache.GetSurface(owner);
                Require(ReferenceEquals(first,same)&&same.BuiltChunkCount==0&&same.ReusedChunkCount==2&&same.ChangedBounds.Count==0,"An unchanged query reuses both chunk indexes and performs no mesh copies.");
                Require(same.GetDependencyKeys()[a.coordinate]==firstKeys[a.coordinate],"Unchanged refreshes preserve immutable dependency keys.");
                SetHeight(a,3);TerrainGeneration.Build(terrain,a,meshA);
                var changed=TerrainScatterCache.GetSurface(owner);
                Require(ReferenceEquals(first,changed)&&changed.BuiltChunkCount==1&&changed.ReusedChunkCount==1,"A mesh rebuilt in place replaces only the changed chunk index.");
                Require(changed.TryProject(new Vector2(.4f,.4f),out hit)&&Mathf.Abs(hit.Position.y-3)<.001f&&changed.ChangedBounds.Count==2,"The refreshed query sees new heights and publishes old/new support bounds.");
                var changedKeys=changed.GetDependencyKeys();
                Require(changedKeys[a.coordinate]!=firstKeys[a.coordinate]&&changedKeys[b.coordinate]==firstKeys[b.coordinate],"Detached dependency snapshots identify only the rebuilt chunk.");
                TerrainScatterCache.GetSurface(owner);
                Require(changed.ChangedBounds.Count==0&&changed.GetDependencyKeys()[a.coordinate]==changedKeys[a.coordinate],"Committed dependency comparison survives intervening tool refreshes that clear ChangedBounds.");
                // An external mesh has no generator revision: mutate same-size buffers without SetDirty or a source hash change.
                var external=UnityEngine.Object.Instantiate(meshB);external.name="External cache mesh";
                working.chunks[1].mesh=external;UnityEngine.Object.DestroyImmediate(meshB);
                TerrainScatterCache.GetSurface(owner);var vertices=external.vertices;
                for(int i=0;i<vertices.Length;i++)vertices[i].y+=2;external.vertices=vertices;external.RecalculateBounds();
                var direct=TerrainScatterCache.GetSurface(owner);
                Require(direct.BuiltChunkCount==1&&direct.ReusedChunkCount==1&&direct.TryProject(new Vector2(2.4f,.4f),out hit)&&Mathf.Abs(hit.Position.y-3)<.001f,"Unversioned same-identity, same-size direct buffer edits invalidate via the conservative content stamp.");
                var foreign=new GameObject("Other cache owner");foreign.SetActive(false);SceneManager.MoveGameObjectToScene(foreign,otherScene);foreign.AddComponent<MeshTerrain>();var foreignOwner=foreign.AddComponent<TerrainScatterOwner>();
                Require(!ReferenceEquals(first,TerrainScatterCache.GetSurface(foreignOwner)),"Owner caches cannot bleed across scenes.");
                var regionGo=new GameObject("Cached brush region");regionGo.transform.SetParent(go.transform,false);var region=regionGo.AddComponent<TerrainScatterRegion>();region.Owner=owner;
                region.Mask.Paint(Vector2.zero,.1f,1,0,false);
                Require(TerrainScatterCache.TryGetGeometry(region,out var geometry,out _),"Brush geometry snapshot builds.");
                ulong beforeKey=TerrainScatterCache.GetGeometryKey(region);
                Require(TerrainScatterCache.TryGetGeometry(region,out var unchanged,out _)&&ReferenceEquals(geometry,unchanged),"Identical source data reuses region geometry.");
                region.Mask.Tiles[0].Samples[0]=0;
                TerrainScatterGeometry edited=null;
                Require(TerrainScatterCache.GetGeometryKey(region)!=beforeKey&&TerrainScatterCache.TryGetGeometry(region,out edited,out _)&&!ReferenceEquals(geometry,edited),"Direct mask-byte edits invalidate geometry without relying on tile count or object identity.");
                Require(geometry.Sample(Vector2.zero)==1&&edited.Sample(Vector2.zero)==0,"Previously returned brush geometry remains an immutable mask snapshot.");
                region.Mode=TerrainScatterMode.Corridor;region.Width=2;var container=regionGo.AddComponent<SplineContainer>();
                container.Spline=new Spline(new[]{new BezierKnot(Vector3.zero),new BezierKnot(new Vector3(8,0,0))});container.Spline.SetTangentMode(TangentMode.Linear);
                Require(TerrainScatterCache.TryGetGeometry(region,out geometry,out _),"Corridor geometry builds.");
                region.Width=6;Require(TerrainScatterCache.TryGetGeometry(region,out edited,out _)&&!ReferenceEquals(geometry,edited)&&edited.Bounds.height>geometry.Bounds.height,"Width changes replace corridor query geometry.");
                geometry=edited;var knot=container.Spline[1];knot.Position=new Vector3(12,0,2);container.Spline[1]=knot;
                Require(TerrainScatterCache.TryGetGeometry(region,out edited,out _)&&!ReferenceEquals(geometry,edited)&&edited.Bounds.xMax>geometry.Bounds.xMax,"Spline knot changes invalidate the tessellated query.");
                geometry=edited;regionGo.transform.localPosition=Vector3.right*20;
                Require(TerrainScatterCache.TryGetGeometry(region,out edited,out _)&&!ReferenceEquals(geometry,edited)&&edited.Bounds.xMin>geometry.Bounds.xMin+19,"Transform changes enter the geometry source key.");
                var source=new GameObject("Cached bounds prefab");SceneManager.MoveGameObjectToScene(source,scene);source.AddComponent<BoxCollider>().size=Vector3.one*2;
                string prefabPath=folder+"/Bounds.prefab";var prefab=PrefabUtility.SaveAsPrefabAsset(source,prefabPath);UnityEngine.Object.DestroyImmediate(source);
                var bounds=TerrainScatterCache.GetPrefabBounds(prefab);int boundsBuilds=TerrainScatterCache.PrefabBoundsBuildCount;
                Require(TerrainScatterCache.GetPrefabBounds(prefab)==bounds&&TerrainScatterCache.PrefabBoundsBuildCount==boundsBuilds,"Unchanged prefab revisions reuse calculated bounds.");
                var contents=PrefabUtility.LoadPrefabContents(prefabPath);
                try{contents.GetComponent<BoxCollider>().size=Vector3.one*6;PrefabUtility.SaveAsPrefabAsset(contents,prefabPath);}
                finally{PrefabUtility.UnloadPrefabContents(contents);}
                prefab=AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                Require(TerrainScatterCache.GetPrefabBounds(prefab).size.x>bounds.size.x+3,"Saved prefab asset revisions invalidate cached bounds.");
                var undoSurface=TerrainScatterCache.GetSurface(owner);TerrainScatterCache.TryGetGeometry(region,out var undoGeometry,out _);
                Undo.IncrementCurrentGroup();Undo.RecordObject(region,"Scatter cache Undo check");region.Width=10;EditorUtility.SetDirty(region);Undo.FlushUndoRecordObjects();Undo.PerformUndo();
                Require(!ReferenceEquals(undoSurface,TerrainScatterCache.GetSurface(owner)),"Undo clears scene query references without solving or writing output.");
                Require(TerrainScatterCache.TryGetGeometry(region,out geometry,out _)&&!ReferenceEquals(undoGeometry,geometry),"Undo invalidates geometry even when restored values match an earlier key.");
                var beforeInvalidate=TerrainScatterCache.GetSurface(owner);TerrainScatterCache.Invalidate(owner);Require(!ReferenceEquals(TerrainScatterCache.GetSurface(owner),beforeInvalidate),"Explicit owner invalidation discards cached scene references.");
                result.passed=true;result.details="Per-chunk reuse, in-place generator rebuild, direct unknown-mesh buffer mutation, scene/owner isolation, immutable brush masks, spline/width/transform source keys, prefab revision bounds and Undo invalidation passed.";
            }
            finally
            {
                Undo.RevertAllDownToGroup(undo);TerrainScatterCache.Clear();EditorSceneManager.ClosePreviewScene(scene);EditorSceneManager.ClosePreviewScene(otherScene);AssetDatabase.DeleteAsset(folder);
            }
            return result;
        }
        static void SetHeight(TerrainChunkData source,float height)
        {for(int i=0;i<source.heights.Length;i++){source.heights[i]=height;source.ground[i]=2;}}
    }
}
