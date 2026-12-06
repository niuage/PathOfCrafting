using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace TerrainAuthoring
{
    public sealed partial class TerrainGrassRenderer
    {
        uint preparationGeneration;
        public int PendingChunkCount
        {get{int count=0;foreach(var entry in chunks.Values)if(entry.pending!=null)count++;return count;}}
        public int PreparedChunkCount
        {get{int count=0;foreach(var entry in chunks.Values)if(entry.runtimeReady&&entry.preparedGeneration==preparationGeneration)count++;return count;}}
        public string RuntimeError
        {get{foreach(var entry in chunks.Values)if(entry.failed!=null)return entry.failed.Error;return null;}}
        void LateUpdate()
        {
            if(!Application.isPlaying)return;
            if(!terrain||!terrain.isActiveAndEnabled||!terrain.palette||!terrain.palette.grassMaterial||!terrain.grassEnabled)
            {
                if(chunks.Count>0){CancelRuntimeWork();chunks.Clear();InstanceCount=BatchCount=0;CachedAttributeBytes=0;}
                return;
            }
            Rebuild();
        }
        void CancelRuntimeWork()
        {
            TerrainRenderPreparationQueue.Cancel(work=>work is GrassWork grass&&grass.owner==this);
            visibleInstances.Clear();waterBodies.Clear();pathBodies.Clear();
        }
        static void CancelRuntimeChunk(ChunkBatches entry)
        {
            if(entry.pending!=null){var request=entry.pending;TerrainRenderPreparationQueue.Cancel(work=>ReferenceEquals(work,request));}
            entry.failed=null;
        }
        Rect RuntimeRegion(TerrainCachedChunk chunk)
        {
            var box=TerrainCameraInterest.ChunkBounds(terrain,chunk);
            return Rect.MinMaxRect(box.min.x,box.min.z,box.max.x,box.max.z);
        }
        Bounds RuntimeGrassBounds(TerrainCachedChunk chunk)
        {
            float scale=(terrain.cellSize.x+terrain.cellSize.y)/4;
            var lossy=transform.lossyScale;float maximum=Mathf.Max(Mathf.Abs(lossy.x),Mathf.Abs(lossy.y),Mathf.Abs(lossy.z));
            float expansion=(Mathf.Max(Mathf.Abs(terrain.grassSize.x),Mathf.Abs(terrain.grassSize.y))*scale*4+.4f)*maximum*accents.BoundsMultiplier;
            return TerrainCameraInterest.ChunkBounds(terrain,chunk,expansion);
        }
        void ScheduleRuntime(TerrainCachedChunk chunk,TerrainChunkData source,ChunkBatches entry)
        {
            bool prepare=!entry.runtimeReady||entry.preparedGeneration!=preparationGeneration||entry.roots==null||entry.coordinate!=chunk.coordinate||entry.instances!=chunk.grass||entry.hash!=chunk.grassHash||entry.revision!=chunk.grassRevision||entry.shape!=source.shape||entry.sourceCount!=chunk.grass.Count;
            var region=RuntimeRegion(chunk);int water=TerrainWaterOccupancy.Signature(terrain,region),paths=TerrainPath.Signature(terrain,region,true);
            if(entry.pending!=null)
            {
                // Visibility can keep changing (moving water, animated paths). Complete a
                // coherent visibility snapshot, then refresh it, rather than starving forever.
                if(entry.pending.Matches())return;
                CancelRuntimeChunk(entry);
            }
            if(!prepare&&entry.waterSignature==water&&entry.pathSignature==paths)return;
            if(entry.failed!=null&&entry.failed.Matches()&&entry.failed.Water==water&&entry.failed.Paths==paths)return;
            entry.failed=null;
            // Geometry/settings changes invalidate old blade positions. A visibility-only
            // refresh can keep displaying the last complete batch snapshot until replacement.
            if(prepare){entry.runtimeReady=false;entry.visibleCount=0;entry.batches.Clear();}
            entry.pending=new GrassWork(this,chunk,source,entry,prepare,water,paths);
            TerrainRenderPreparationQueue.Enqueue(entry.pending);
        }
        void UpdateRuntimeStats()
        {
            InstanceCount=BatchCount=0;CachedAttributeBytes=0;
            foreach(var entry in chunks.Values)
            {InstanceCount+=entry.visibleCount;BatchCount+=entry.batches.Count;CachedAttributeBytes+=(long)(entry.roots?.Length??0)*60;}
        }
        sealed class GrassWork : ITerrainRenderWork
        {
            internal readonly TerrainGrassRenderer owner;
            readonly TerrainCachedChunk chunk;
            readonly TerrainChunkData source;
            readonly ChunkBatches target;
            readonly bool prepare;
            readonly uint generation,revision;
            readonly int count;
            readonly string hash;
            readonly List<TerrainGrassInstance> instances;
            readonly Vector2Int coordinate;
            readonly TerrainShape shape;
            internal readonly int Water,Paths;
            internal string Error;
            IEnumerator steps;
            ChunkBatches data;
            internal GrassWork(TerrainGrassRenderer owner,TerrainCachedChunk chunk,TerrainChunkData source,ChunkBatches target,bool prepare,int water,int paths)
            {
                this.owner=owner;this.chunk=chunk;this.source=source;this.target=target;this.prepare=prepare;
                generation=owner.preparationGeneration;revision=chunk.grassRevision;count=chunk.grass.Count;hash=chunk.grassHash;instances=chunk.grass;coordinate=chunk.coordinate;shape=source.shape;Water=water;Paths=paths;
            }
            internal bool Matches()=>owner&&generation==owner.preparationGeneration&&chunk.grass==instances&&chunk.grass.Count==count&&chunk.grassRevision==revision&&chunk.grassHash==hash&&chunk.coordinate==coordinate&&source.shape==shape;
            public bool IsAtlas=>false;
            public string Stage=>steps?.Current as string??"Grass commit";
            public bool IsCurrent=>owner&&owner.isActiveAndEnabled&&owner.terrain&&owner.terrain.isActiveAndEnabled&&owner.terrain.grassEnabled&&owner.chunks.TryGetValue(chunk,out var entry)&&entry==target&&target.pending==this&&Matches();
            public float Priority=>IsCurrent?TerrainCameraInterest.Rank(owner.RuntimeGrassBounds(chunk),1<<owner.terrain.terrainLayer,owner.terrain.runtimePreparationBuffer):float.PositiveInfinity;
            public bool Step()
            {
                try
                {
                    if(steps==null)
                    {
                        data=new ChunkBatches{instances=target.instances,hash=target.hash,revision=target.revision,shape=target.shape,coordinate=target.coordinate,sourceCount=target.sourceCount,
                            roots=target.roots,rootColors=target.rootColors,rootStyles=target.rootStyles,rootNormals=target.rootNormals,hasRootBounds=target.hasRootBounds,rootBounds=target.rootBounds};
                        steps=owner.BuildChunkSteps(chunk,source,data,prepare,true).GetEnumerator();
                    }
                    using(TerrainPerformance.Measure(TerrainWorkPhase.GrassBatches))if(steps.MoveNext())return false;
                    if(!IsCurrent)return true;
                    data.preparedGeneration=generation;data.runtimeReady=true;data.seen=true;target.pending=null;
                    owner.chunks[chunk]=data;data=null;owner.UpdateRuntimeStats();return true;
                }
                catch(Exception error)
                {
                    Error="Grass preparation failed for chunk "+coordinate+". "+error.Message;
                    target.failed=this;Debug.LogError(Error,owner);return true;
                }
            }
            public void Suspend()
            {
                bool started=steps!=null;
                (steps as IDisposable)?.Dispose();steps=null;data=null;
                if(started&&owner){owner.visibleInstances.Clear();owner.waterBodies.Clear();owner.pathBodies.Clear();foreach(var tile in owner.spatialTiles)tile?.Clear();}
            }
            public void Dispose(){Suspend();if(target.pending==this)target.pending=null;}
        }
    }
}
