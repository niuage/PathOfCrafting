using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
namespace TerrainAuthoring
{
    public enum TerrainAtlasStatus { Disabled,Queued,Baking,Ready,Empty,Failed }
    [DisallowMultipleComponent,AddComponentMenu("")]
    public sealed class TerrainRuntimeAtlas : MonoBehaviour
    {
        [Serializable] sealed class RenderState
        {
            public TerrainAppearance appearance;public Material source,materialOverride;public Texture2DArray textures;public Texture2D ridgeNoise;
            public bool bareSoilTexturing;
            public TerrainColorNoise colorNoise;public uint colorNoiseUpdates1,colorNoiseUpdates2;
            public int paletteRevision,resolution,budget,blendMode,samplesX,samplesZ,vertical,materialCrc,sourceCrc;public uint textureUpdates,noiseUpdates;public Vector2 cellSize;public float sharpness,blendNoise,blendScale,wall,ridge,ledge,noiseScale,noiseStrength;public bool useRidge,useLedge;
            public Matrix4x4 transform;
        }
        internal sealed class Entry
        {
            public TerrainRuntimeAtlas owner;public TerrainChunkView view;public TerrainCachedChunk source;
            public string stamp;public int version;public bool pending;public TerrainAtlasResult result;public Material material;
        }
        MeshTerrain terrain;
        internal MeshTerrain Terrain=>terrain;
        readonly Dictionary<Vector2Int,Entry> entries=new Dictionary<Vector2Int,Entry>();
        string renderStamp,geometryStamp;
        uint sourceRevision;
        bool released, directBareSoilTexturing;
        public long ResidentBytes=>entries.Values.Sum(entry=>entry.result?.residentBytes??0);
        public static event Action<MeshTerrain,Vector2Int> BeforeCommit;
        internal bool WaitingForCamera(TerrainChunkView view)
            =>entries.TryGetValue(view.coordinate,out var entry)&&float.IsInfinity(TerrainCameraInterest.Rank(TerrainCameraInterest.ChunkBounds(terrain,entry.source),1<<view.gameObject.layer,terrain.runtimePreparationBuffer));
        public static int PendingCount=>TerrainAtlasQueue.PendingCount;
        public static int CompletedThisFrame=>TerrainAtlasQueue.CompletedThisFrame;
        public static int MaximumCompletedPerFrame=>TerrainAtlasQueue.MaximumCompletedPerFrame;
        public static void Bind(MeshTerrain terrain,TerrainChunkView view,TerrainCachedChunk source)
        {
            var component=terrain.GetComponent<TerrainRuntimeAtlas>();
            if(!terrain.isActiveAndEnabled){if(component)component.Remove(view.coordinate,true);view.atlasStatus=TerrainAtlasStatus.Disabled;return;}
            if(!component)component=terrain.gameObject.AddComponent<TerrainRuntimeAtlas>();
            component.terrain=terrain;
            if(!terrain.runtimeAtlasEnabled){component.Remove(view.coordinate,true);view.atlasStatus=TerrainAtlasStatus.Disabled;return;}
            component.Schedule(view,source);
        }
        void OnEnable(){terrain=GetComponent<MeshTerrain>();released=false;}
        void OnDisable(){ReleaseAll();}
        void OnDestroy(){ReleaseAll();}
        void ReleaseAll()
        {
            if(released)return;released=true;TerrainAtlasQueue.Cancel(this);
            foreach(var key in entries.Keys.ToArray())Remove(key,true);renderStamp=geometryStamp=null;
        }
        public void Retry()
        {
            foreach(var entry in entries.Values.ToArray())if(entry.view)Schedule(entry.view,entry.source,true);
        }
        string RenderStamp()
        {
            terrain.EnsureAppearance();var p=terrain.palette;
            return Hash128.Compute(JsonUtility.ToJson(new RenderState{appearance=terrain.appearance,source=p?p.terrainMaterial:null,textures=p?p.albedoArray:null,paletteRevision=p?p.revision:0,
                bareSoilTexturing=terrain.BareSoilTexturing,
                colorNoise=terrain.colorNoise,colorNoiseUpdates1=terrain.colorNoise?.layer1?.texture?terrain.colorNoise.layer1.texture.updateCount:0,colorNoiseUpdates2=terrain.colorNoise?.layer2?.texture?terrain.colorNoise.layer2.texture.updateCount:0,
                materialCrc=terrain.atlasMaterialOverride?terrain.atlasMaterialOverride.ComputeCRC():0,sourceCrc=p&&p.terrainMaterial?p.terrainMaterial.ComputeCRC():0,textureUpdates=p&&p.albedoArray?p.albedoArray.updateCount:0,noiseUpdates=terrain.ridgeNoise?terrain.ridgeNoise.updateCount:0,samplesX=terrain.samplesX,samplesZ=terrain.samplesZ,vertical=terrain.verticalSize,cellSize=terrain.cellSize,materialOverride=terrain.atlasMaterialOverride,resolution=terrain.atlasPolygonResolution,budget=terrain.atlasMemoryBudgetMB,blendMode=(int)terrain.blendMode,sharpness=terrain.blendSharpness,blendNoise=terrain.blendNoiseStrength,blendScale=terrain.blendNoiseScale,
                wall=terrain.wallThreshold,ridge=terrain.ridgeThreshold,ledge=terrain.ledgeThreshold,noiseScale=terrain.ridgeNoiseTileSize,noiseStrength=terrain.ridgeNoiseStrength,ridgeNoise=terrain.ridgeNoise,useRidge=terrain.useRidgeTexture,useLedge=terrain.useLedgeTexture,transform=terrain.transform.localToWorldMatrix})).ToString();
        }
        string GeometryStamp()=>terrain.samplesX+"|"+terrain.samplesZ+"|"+terrain.cellSize.x.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"|"+terrain.cellSize.y.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"|"+terrain.verticalSize+"|"+terrain.defaultWall+"|"+terrain.blendMode+"|"+string.Join("|",terrain.chunks.Select(c=>c.coordinate+":"+c.shape));
        void LateUpdate()
        {
            if(!Application.isPlaying||!terrain)return;
            if(!terrain.isActiveAndEnabled){ReleaseAll();return;}
            if(!terrain.runtimeAtlasEnabled)
            {
                ReleaseAll();
                // Direct rendering still needs to pick up Inspector edits and brush strokes.
                // Idle unbaked terrains need only a revision and a toggle comparison.
                if(sourceRevision==terrain.SourceRevision && directBareSoilTexturing==terrain.BareSoilTexturing)return;
            }
            if(!terrain.Cache)return;
            string currentGeometry=terrain.runtimeAtlasEnabled?GeometryStamp():null,currentRender=terrain.runtimeAtlasEnabled?RenderStamp():null;
            bool sourceChanged=sourceRevision!=terrain.SourceRevision||currentGeometry!=geometryStamp;
            if(sourceChanged||currentRender!=renderStamp||directBareSoilTexturing!=terrain.BareSoilTexturing)
            {
                try
                {
                    foreach(var source in terrain.chunks.ToArray())
                    {
                        if(source.heights.Length!=terrain.samplesX*terrain.samplesZ)throw new InvalidOperationException("Sample dimensions cannot change while terrain chunks exist.");
                        var cached=terrain.Cache.chunks.Find(c=>c.coordinate==source.coordinate);
                        if(cached==null||!cached.mesh||cached.sourceHash!=terrain.SourceHash(source))terrain.RebuildChunk(source);
                        else
                        {
                            string grassHash=TerrainGrass.SourceHash(terrain,source,cached.sourceHash);
                            if(cached.grassHash!=grassHash)TerrainGrass.Generate(terrain,source,cached,grassHash);
                            terrain.ApplyChunk(source,cached);
                        }
                    }
                    foreach(var key in entries.Keys.Where(key=>terrain.Find(key)==null).ToArray())Remove(key,false);
                    foreach(var cached in terrain.Cache.chunks.Where(c=>terrain.Find(c.coordinate)==null).ToArray())
                    {if(cached.ownsMesh)TerrainAtlasResult.DisposeObject(cached.mesh);terrain.Cache.chunks.Remove(cached);}
                    foreach(var view in terrain.GetComponentsInChildren<TerrainChunkView>(true).Where(v=>v.transform.parent==terrain.transform&&terrain.Find(v.coordinate)==null))Destroy(view.gameObject);
                }
                catch(Exception error)
                {
                    foreach(var entry in entries.Values){DisposeOutput(entry);if(entry.view){terrain.ApplySourceRendering(entry.view,entry.source);entry.view.atlasStatus=TerrainAtlasStatus.Failed;entry.view.atlasError=error.Message;}}
                    Debug.LogError("Terrain could not refresh its current surface: "+error.Message,terrain);
                }
                renderStamp=currentRender;geometryStamp=currentGeometry;sourceRevision=terrain.SourceRevision;
                directBareSoilTexturing=terrain.BareSoilTexturing;
            }
            foreach(var entry in entries.Values)if(entry.view&&entry.view.atlasStatus==TerrainAtlasStatus.Ready)
            {
                // Render textures can lose their contents after a graphics-context reset.
                if(entry.result==null||!entry.result.SurfaceValid)Schedule(entry.view,entry.source,true);
                else ApplyLighting(entry.view);
            }
        }
        void Schedule(TerrainChunkView view,TerrainCachedChunk source,bool force=false)
        {
            released=false;string stamp=source.sourceHash+"|"+RenderStamp();
            if(!entries.TryGetValue(view.coordinate,out var entry)){entry=new Entry{owner=this,view=view,source=source};entries.Add(view.coordinate,entry);}
            entry.view=view;entry.source=source;
            if(!force&&entry.stamp==stamp)
            {if(view.atlasStatus==TerrainAtlasStatus.Ready&&entry.result!=null)BindOutput(entry);return;}
            entry.stamp=stamp;entry.version++;DisposeOutput(entry);terrain.ApplySourceRendering(view,source);view.atlasError="";view.atlasStatus=TerrainAtlasStatus.Queued;
            TerrainAtlasQueue.Enqueue(entry);
        }
        void Remove(Vector2Int coordinate,bool restore)
        {
            if(!entries.TryGetValue(coordinate,out var entry))return;
            entry.version++;DisposeOutput(entry);
            if(entry.view){if(restore&&terrain&&entry.source.mesh)terrain.ApplySourceRendering(entry.view,entry.source);entry.view.atlasStatus=TerrainAtlasStatus.Disabled;entry.view.atlasError="";}
            entries.Remove(coordinate);
        }
        static void DisposeOutput(Entry entry)
        {entry.result?.Dispose();entry.result=null;TerrainAtlasResult.DisposeObject(entry.material);entry.material=null;}
        void ApplyLighting(TerrainChunkView view)
        {
            var properties=new MaterialPropertyBlock();
            terrain.ApplySurfaceLighting(properties);
            view.GetComponent<MeshRenderer>().SetPropertyBlock(properties);
        }
        void BindOutput(Entry entry)
        {entry.view.GetComponent<MeshFilter>().sharedMesh=entry.result.mesh;entry.view.GetComponent<MeshRenderer>().sharedMaterial=entry.material;ApplyLighting(entry.view);}
        internal static bool Current(Entry entry)=>entry.owner&&entry.owner.isActiveAndEnabled&&entry.owner.terrain&&entry.owner.terrain.isActiveAndEnabled&&entry.owner.terrain.runtimeAtlasEnabled&&entry.view&&entry.view.transform.parent==entry.owner.terrain.transform&&entry.owner.terrain.Find(entry.view.coordinate)!=null&&entry.owner.entries.TryGetValue(entry.view.coordinate,out var current)&&current==entry;
        internal static void Commit(Entry entry,TerrainAtlasResult result,int version)
        {
            var owner=entry.owner;var terrain=owner.terrain;Material material=null;
            try
            {
                BeforeCommit?.Invoke(terrain,entry.view.coordinate);
                if(Current(entry))
                {
                    var model=terrain.Find(entry.view.coordinate);
                    if(terrain.SourceHash(model)!=entry.source.sourceHash)terrain.RebuildChunk(model);
                    else if(entry.stamp!=entry.source.sourceHash+"|"+owner.RenderStamp())owner.Schedule(entry.view,entry.source);
                }
                if(!Current(entry)||entry.version!=version){result.Dispose();result=null;return;}
                if(result.Empty){entry.view.atlasStatus=TerrainAtlasStatus.Empty;result.Dispose();result=null;return;}
                material=TerrainBakedMaterial.Create(terrain,result.SurfaceTexture,terrain.atlasMaterialOverride);
                entry.result=result;entry.material=material;result=null;material=null;owner.BindOutput(entry);entry.view.atlasStatus=TerrainAtlasStatus.Ready;
            }
            catch(Exception error)
            {
                if(Current(entry)&&entry.version==version)
                {terrain.ApplySourceRendering(entry.view,entry.source);entry.view.atlasStatus=TerrainAtlasStatus.Failed;entry.view.atlasError=error.Message;Debug.LogError("Terrain atlas "+entry.view.coordinate+": "+error.Message,terrain);}
            }
            finally
            {
                result?.Dispose();TerrainAtlasResult.DisposeObject(material);
                if(Current(entry)&&entry.version!=version)entry.view.atlasStatus=TerrainAtlasStatus.Queued;
            }
        }
    }
}
