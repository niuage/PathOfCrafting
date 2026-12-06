using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TerrainAuthoring.Editor
{
    public static class TerrainScatterObstacleCacheChecks
    {
        [Serializable] public sealed class Result { public bool passed;public int assertions;public string details; }
        public static Result Run()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Stop Play Mode before obstacle cache checks.");
            for(int i=0;i<SceneManager.sceneCount;i++)if(SceneManager.GetSceneAt(i).isDirty)throw new InvalidOperationException("Save modified scenes before obstacle cache checks.");
            var result=new Result();void Require(bool condition,string message){result.assertions++;if(!condition)throw new InvalidOperationException(message);}
            var scene=EditorSceneManager.NewPreviewScene();
            try
            {
                var go=new GameObject("Obstacle cache owner");go.SetActive(false);SceneManager.MoveGameObjectToScene(go,scene);go.AddComponent<MeshTerrain>();var owner=go.AddComponent<TerrainScatterOwner>();
                ScatterObstacle Marker(string name,Vector3 position,Vector3 size)
                {
                    var markerGo=new GameObject(name);SceneManager.MoveGameObjectToScene(markerGo,scene);markerGo.transform.position=position;
                    var marker=markerGo.AddComponent<ScatterObstacle>();marker.LocalBounds=new Bounds(Vector3.zero,size);return marker;
                }
                var first=Marker("First obstacle",new Vector3(-4,0,-4),Vector3.one*2);
                var second=Marker("Second obstacle",new Vector3(4,0,4),Vector3.one*2);
                Marker("Large remote obstacle",new Vector3(2000,0,2000),new Vector3(600,2,600));
                int builds=TerrainScatterObstacles.IndexBuildCount;
                var original=new TerrainScatterObstacles(owner);var unqueried=new TerrainScatterObstacles(owner);
                Require(!original.HasIndex&&!unqueried.TryReuseIndex(original)&&TerrainScatterObstacles.IndexBuildCount==builds,"Fresh snapshots and unqueried reuse do not construct spatial cells.");
                long comparisons=0;var oldPosition=new Bounds(first.transform.position,Vector3.one*.5f);
                Require(original.Intersects(oldPosition,ref comparisons,100)&&comparisons==2,"Lazy query keeps large-first then ordered-cell comparison traversal.");
                Require(original.HasIndex&&TerrainScatterObstacles.IndexBuildCount==builds+1,"First eligibility query builds the frozen spatial index exactly once.");
                var reused=new TerrainScatterObstacles(owner);
                Require(reused.TryReuseIndex(original)&&reused.HasIndex&&TerrainScatterObstacles.IndexBuildCount==builds+1,"An identical fresh capture reuses a built spatial index without rebuilding cells.");
                var reference=new TerrainScatterObstacles(owner);
                for(int z=-16;z<=16;z+=4)for(int x=-16;x<=16;x+=4)
                {
                    var candidate=new Bounds(new Vector3(x,0,z),Vector3.one);long a=0,b=0;
                    bool hit=reused.Intersects(candidate,ref a,100),expected=reference.Intersects(candidate,ref b,100);
                    Require(hit==expected&&a==b,"Shared and independently built indexes retain identical hits and comparison traversal.");
                    if(a>0)
                    {
                        long failedA=0,failedB=0;bool refusedA=false,refusedB=false;
                        try{reused.Intersects(candidate,ref failedA,(int)a-1);}catch(InvalidOperationException){refusedA=true;}
                        try{reference.Intersects(candidate,ref failedB,(int)b-1);}catch(InvalidOperationException){refusedB=true;}
                        Require(refusedA&&refusedB&&failedA==failedB,"Reuse preserves comparison-budget refusal and consumed-work counts.");
                    }
                }
                comparisons=0;Require(original.Intersects(oldPosition,ref comparisons,100)&&comparisons==2,"Interleaved snapshot queries retain independent per-query scratch state.");
                first.transform.position+=Vector3.right*24;
                var moved=new TerrainScatterObstacles(owner);
                Require(!moved.TryReuseIndex(original)&&!moved.HasIndex,"A moved source refuses the previous frozen index before any query.");
                comparisons=0;Require(!moved.Intersects(oldPosition,ref comparisons,100),"Fresh obstacle bounds see the moved marker's former position clear.");
                comparisons=0;Require(original.Intersects(oldPosition,ref comparisons,100),"Moving a source cannot mutate a previously frozen obstacle snapshot.");
                var currentPosition=new Bounds(first.transform.position,Vector3.one*.5f);comparisons=0;
                Require(moved.Intersects(currentPosition,ref comparisons,100),"Rebuilt cells include the moved marker at its new position.");
                second.transform.SetAsFirstSibling();var reordered=new TerrainScatterObstacles(owner);
                Require(!reordered.TryReuseIndex(moved),"Ordered source descriptors prevent unsafe reuse after hierarchy traversal changes.");
                second.Active=false;var disabled=new TerrainScatterObstacles(owner);
                Require(!disabled.TryReuseIndex(moved)&&disabled.SourceBounds.Count==2,"Disabled sources are excluded from fresh captures and invalidate reuse.");
                result.passed=true;result.details="Lazy index creation, unchanged reuse, exact hit/comparison/budget parity, private query scratch, frozen old bounds, moved/disabled sources and source ordering passed.";
            }
            finally{EditorSceneManager.ClosePreviewScene(scene);}
            return result;
        }
    }
}
