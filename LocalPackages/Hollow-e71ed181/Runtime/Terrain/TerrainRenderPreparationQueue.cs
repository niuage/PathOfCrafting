using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;

namespace TerrainAuthoring
{
    internal interface ITerrainRenderWork : IDisposable
    {
        bool IsCurrent { get; }
        bool IsAtlas { get; }
        float Priority { get; }
        string Stage { get; }
        // One bounded preparation unit. Return true only after committing complete output.
        bool Step();
        void Suspend();
    }

    /// <summary>Shares a CPU preparation budget across all runtime terrain roots and cameras.</summary>
    [DefaultExecutionOrder(10000), AddComponentMenu("")]
    public sealed class TerrainRenderPreparationQueue : MonoBehaviour
    {
        internal const double BudgetMilliseconds=3;
        static readonly List<ITerrainRenderWork> requests=new List<ITerrainRenderWork>();
        static TerrainRenderPreparationQueue worker;
        static ITerrainRenderWork active;
        public static double WorkMilliseconds {get;private set;}
        public static double MaximumWorkMilliseconds {get;private set;}
        public static double MaximumStepMilliseconds {get;private set;}
        public static double LastStepMilliseconds {get;private set;}
        public static string LastStepStage {get;private set;}
        public static string MaximumStepStage {get;private set;}
        internal static int CompletedAtlases {get;private set;}
        internal static int MaximumCompletedAtlases {get;private set;}
        internal static int PendingAtlases
        {get{int count=0;foreach(var request in requests)if(request.IsAtlas&&request.IsCurrent)count++;return count;}}
        internal static void Enqueue(ITerrainRenderWork request)
        {
            requests.Add(request);
            if(worker)return;
            var go=new GameObject("Terrain render preparation"){hideFlags=HideFlags.HideAndDontSave};
            DontDestroyOnLoad(go);worker=go.AddComponent<TerrainRenderPreparationQueue>();
        }
        void OnEnable(){RenderPipelineManager.beginCameraRendering+=TerrainCameraInterest.Remember;}
        void LateUpdate(){Tick();}
        internal static void Tick()
        {
            long frameStart=Stopwatch.GetTimestamp();int selected=-1;
            WorkMilliseconds=LastStepMilliseconds=0;LastStepStage=null;CompletedAtlases=0;
            for(int i=requests.Count-1;i>=0;i--)if(!requests[i].IsCurrent)Remove(i);
            // Engine uploads and draw submission are indivisible. The budget stops starting
            // another unit; telemetry reports any overrun rather than promising a hard GPU cap.
            while(WorkMilliseconds<BudgetMilliseconds)
            {
                if(selected<0)
                {
                    float best=float.PositiveInfinity;
                    for(int i=0;i<requests.Count;i++)
                    {
                        var request=requests[i];if(request.IsAtlas&&CompletedAtlases>0)continue;
                        float score=request.Priority;
                        if(score<best){best=score;selected=i;}
                    }
                    if(selected<0){active?.Suspend();active=null;break;}
                    // Finish work in the same priority band before chasing small camera-distance
                    // changes. Visible grass outranks visible atlases, then buffered work follows.
                    if(active!=null&&active.IsCurrent&&(!active.IsAtlas||CompletedAtlases==0))
                    {
                        float score=active.Priority;
                        if(!float.IsInfinity(score)&&Mathf.FloorToInt(score)==Mathf.FloorToInt(best))selected=requests.IndexOf(active);
                    }
                    var chosen=requests[selected];if(active!=chosen){active?.Suspend();active=chosen;}
                }
                var next=requests[selected];
                long start=Stopwatch.GetTimestamp();bool complete=false;
                try{complete=next.Step();}
                catch(Exception error){complete=true;UnityEngine.Debug.LogException(error);}
                double elapsed=(Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency;
                WorkMilliseconds=(Stopwatch.GetTimestamp()-frameStart)*1000.0/Stopwatch.Frequency;
                LastStepMilliseconds=elapsed;LastStepStage=next.Stage;
                if(elapsed>MaximumStepMilliseconds){MaximumStepMilliseconds=elapsed;MaximumStepStage=next.Stage;}
                if(complete)
                {
                    int index=requests.IndexOf(next);
                    if(index>=0){if(next.IsAtlas)CompletedAtlases++;Remove(index);}
                    selected=-1;
                }
                else if(active!=next)selected=-1;
            }
            WorkMilliseconds=(Stopwatch.GetTimestamp()-frameStart)*1000.0/Stopwatch.Frequency;
            MaximumWorkMilliseconds=Math.Max(MaximumWorkMilliseconds,WorkMilliseconds);
            MaximumCompletedAtlases=Math.Max(MaximumCompletedAtlases,CompletedAtlases);
        }
        static void Remove(int index)
        {
            var request=requests[index];requests.RemoveAt(index);if(active==request)active=null;request.Dispose();
        }
        internal static void Cancel(Predicate<ITerrainRenderWork> match)
        {for(int i=requests.Count-1;i>=0;i--)if(match(requests[i]))Remove(i);}
        void OnDestroy()
        {
            RenderPipelineManager.beginCameraRendering-=TerrainCameraInterest.Remember;
            for(int i=requests.Count-1;i>=0;i--)Remove(i);
            worker=null;active=null;TerrainCameraInterest.Clear();
            WorkMilliseconds=MaximumWorkMilliseconds=MaximumStepMilliseconds=LastStepMilliseconds=0;
            LastStepStage=MaximumStepStage=null;
            CompletedAtlases=MaximumCompletedAtlases=0;
        }
    }

    internal static class TerrainCameraInterest
    {
        sealed class View {internal Camera camera;internal int lastSeen;internal readonly Plane[] planes=new Plane[6];}
        static readonly List<View> views=new List<View>();
        static Camera[] cameras=new Camera[4];
        static int frame=-1,cameraCount=-1;
        internal static void Remember(ScriptableRenderContext context,Camera camera)
        {
            if(!Eligible(camera))return;
            var view=Find(camera);view.lastSeen=Time.frameCount;frame=-1;
        }
        static bool Eligible(Camera camera)=>camera&&camera.gameObject.activeInHierarchy&&(camera.cameraType==CameraType.Game||camera.cameraType==CameraType.Reflection);
        static View Find(Camera camera)
        {
            foreach(var view in views)if(view.camera==camera)return view;
            var created=new View{camera=camera,lastSeen=Time.frameCount};views.Add(created);return created;
        }
        static void Refresh()
        {
            int count=Camera.allCamerasCount;if(frame==Time.frameCount&&cameraCount==count)return;
            frame=Time.frameCount;cameraCount=count;
            if(cameras.Length<count)cameras=new Camera[Mathf.NextPowerOfTwo(count)];
            int found=Camera.GetAllCameras(cameras);
            for(int i=0;i<found;i++)if(Eligible(cameras[i]))Find(cameras[i]).lastSeen=frame;
            Array.Clear(cameras,0,cameras.Length);
            for(int i=views.Count-1;i>=0;i--)
            {
                var view=views[i];if(!Eligible(view.camera)||frame-view.lastSeen>2){views.RemoveAt(i);continue;}
                GeometryUtility.CalculateFrustumPlanes(view.camera.cullingMatrix,view.planes);
            }
        }
        internal static float Rank(Bounds bounds,int layers,float buffer)
        {
            Refresh();float best=float.PositiveInfinity;
            buffer=float.IsNaN(buffer)||float.IsInfinity(buffer)?24:Mathf.Max(0,buffer);
            foreach(var view in views)
            {
                if((view.camera.cullingMask&layers)==0)continue;
                bool visible=Test(view.planes,bounds,0);
                if(!visible&&!Test(view.planes,bounds,buffer))continue;
                float distance=bounds.SqrDistance(view.camera.transform.position);
                best=Mathf.Min(best,(visible?0:2)+.5f*distance/(distance+1000));
            }
            return best;
        }
        static bool Test(Plane[] planes,Bounds bounds,float buffer)
        {
            var center=bounds.center;var extents=bounds.extents;
            foreach(var plane in planes)
            {
                var n=plane.normal;
                if(plane.GetDistanceToPoint(center)+buffer+Mathf.Abs(n.x)*extents.x+Mathf.Abs(n.y)*extents.y+Mathf.Abs(n.z)*extents.z<0)return false;
            }
            return true;
        }
        internal static Bounds ChunkBounds(MeshTerrain terrain,TerrainCachedChunk chunk,float expansion=0)
        {
            var size=new Vector3(terrain.Stride.x*terrain.cellSize.x,0,terrain.Stride.y*terrain.cellSize.y);
            var bounds=chunk.mesh?chunk.mesh.bounds:new Bounds(size*.5f,new Vector3(size.x,terrain.verticalSize*2,size.z));
            bounds.center+=new Vector3(chunk.coordinate.x*size.x,0,chunk.coordinate.y*size.z);
            var matrix=terrain.transform.localToWorldMatrix;var e=bounds.extents;
            var x=matrix.MultiplyVector(new Vector3(e.x,0,0));var y=matrix.MultiplyVector(new Vector3(0,e.y,0));var z=matrix.MultiplyVector(new Vector3(0,0,e.z));
            bounds=new Bounds(matrix.MultiplyPoint3x4(bounds.center),2*new Vector3(Mathf.Abs(x.x)+Mathf.Abs(y.x)+Mathf.Abs(z.x),Mathf.Abs(x.y)+Mathf.Abs(y.y)+Mathf.Abs(z.y),Mathf.Abs(x.z)+Mathf.Abs(y.z)+Mathf.Abs(z.z)));
            bounds.Expand(expansion*2);return bounds;
        }
        internal static void Clear(){views.Clear();Array.Clear(cameras,0,cameras.Length);frame=cameraCount=-1;}
    }
}
