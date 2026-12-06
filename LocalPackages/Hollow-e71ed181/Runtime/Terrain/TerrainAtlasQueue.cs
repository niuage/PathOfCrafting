using System;
using UnityEngine;
namespace TerrainAuthoring
{
    // Atlas-facing diagnostics and ownership; the shared worker also schedules grass.
    [AddComponentMenu("")]
    public sealed class TerrainAtlasQueue : MonoBehaviour
    {
        public static int PendingCount=>TerrainRenderPreparationQueue.PendingAtlases;
        public static int CompletedThisFrame=>TerrainRenderPreparationQueue.CompletedAtlases;
        public static int MaximumCompletedPerFrame=>TerrainRenderPreparationQueue.MaximumCompletedAtlases;
        internal static void Enqueue(TerrainRuntimeAtlas.Entry entry)
        {
            if(entry.pending)return;entry.pending=true;TerrainRenderPreparationQueue.Enqueue(new Work(entry));
        }
        internal static void Cancel(TerrainRuntimeAtlas owner)
            =>TerrainRenderPreparationQueue.Cancel(work=>work is Work atlas&&atlas.entry.owner==owner);
        sealed class Work : ITerrainRenderWork
        {
            internal readonly TerrainRuntimeAtlas.Entry entry;
            TerrainAtlasGpu.Operation operation;
            int version;
            internal Work(TerrainRuntimeAtlas.Entry entry){this.entry=entry;}
            public bool IsAtlas=>true;
            public string Stage=>operation?.Stage??"Atlas commit";
            public bool IsCurrent=>TerrainRuntimeAtlas.Current(entry);
            public float Priority
            {
                get
                {
                    if(!IsCurrent)return float.PositiveInfinity;
                    var terrain=entry.owner.Terrain;
                    float rank=TerrainCameraInterest.Rank(TerrainCameraInterest.ChunkBounds(terrain,entry.source),1<<entry.view.gameObject.layer,terrain.runtimePreparationBuffer);
                    return rank+1; // Visible grass first; an unbaked surface remains fully functional.
                }
            }
            public bool Step()
            {
                try
                {
                    if(operation!=null&&version!=entry.version)Suspend();
                    if(operation==null)
                    {
                        version=entry.version;var terrain=entry.owner.Terrain;
                        entry.view.atlasStatus=TerrainAtlasStatus.Baking;
                        operation=TerrainAtlasGpu.BeginRuntimeBake(terrain,entry.source,terrain.atlasPolygonResolution,(long)terrain.atlasMemoryBudgetMB*1048576,entry.owner.ResidentBytes);
                    }
                    if(operation.MoveNext())return false;
                    var result=operation.TakeResult();operation.Dispose();operation=null;
                    TerrainRuntimeAtlas.Commit(entry,result,version);
                    return entry.version==version;
                }
                catch(Exception error)
                {
                    Suspend();
                    if(IsCurrent){entry.view.atlasStatus=TerrainAtlasStatus.Failed;entry.view.atlasError=error.Message;Debug.LogError("Terrain atlas "+entry.view.coordinate+": "+error.Message,entry.owner);}
                    return true;
                }
            }
            public void Suspend(){operation?.Dispose();operation=null;if(IsCurrent&&entry.view.atlasStatus==TerrainAtlasStatus.Baking)entry.view.atlasStatus=TerrainAtlasStatus.Queued;}
            public void Dispose(){Suspend();entry.pending=false;}
        }
    }
}
