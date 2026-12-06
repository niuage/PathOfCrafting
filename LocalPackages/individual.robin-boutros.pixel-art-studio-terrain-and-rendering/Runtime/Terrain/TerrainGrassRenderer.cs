using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
namespace TerrainAuthoring
{
    [ExecuteAlways, DisallowMultipleComponent, AddComponentMenu("")]
    public sealed partial class TerrainGrassRenderer : MonoBehaviour
    {
        sealed class Batch
        {
            public Matrix4x4[] matrices;
            public readonly Vector4[] colors = new Vector4[1023], styles = new Vector4[1023], normals = new Vector4[1023];
            public int count;
            public Bounds bounds;
        }
        sealed class ChunkBatches
        {
            public readonly List<Batch> batches = new List<Batch>();
            public List<TerrainGrassInstance> instances;
            public string hash;
            public uint revision;
            public TerrainShape shape;
            public bool seen;
            public int sourceCount, visibleCount, waterSignature, pathSignature;
            public bool hasRootBounds;
            public Rect rootBounds;
            public Vector2Int coordinate;
            public uint preparedGeneration;
            public bool runtimeReady;
            public GrassWork pending,failed;
            // 60 managed bytes per authored root; matrices remain only in the visible draw batches.
            public Vector3[] roots;
            public Vector4[] rootColors,rootStyles,rootNormals;
        }
        readonly Dictionary<TerrainCachedChunk, ChunkBatches> chunks = new Dictionary<TerrainCachedChunk, ChunkBatches>();
        readonly List<TerrainCachedChunk> removed = new List<TerrainCachedChunk>();
        readonly TerrainGrassAccentCache accents = new TerrainGrassAccentCache();
        MeshTerrain terrain;
        Mesh blade;
        static Texture2D defaultWind;
        Matrix4x4 lastTransform;
        Vector2 lastSize, lastCellSize;
        Vector2Int lastStride;
        bool dirty = true;
        readonly List<int> visibleInstances = new List<int>();
        // Compact tiles prevent a row-major draw group spanning the full chunk width.
        // Small populations keep the original packing to avoid sorting overhead.
        const int SpatialAxis = 4;
        readonly List<int>[] spatialTiles = new List<int>[SpatialAxis * SpatialAxis];
        readonly List<WaterSurface> waterBodies = new List<WaterSurface>();
        readonly List<TerrainPath> pathBodies = new List<TerrainPath>();
        MaterialPropertyBlock properties;
        readonly Plane[] frustum = new Plane[6];
        public int InstanceCount { get; private set; }
        public int BatchCount { get; private set; }
        public int BatchRebuildCount { get; private set; }
        public int AttributePreparationCount { get; private set; }
        public long CachedAttributeBytes { get; private set; }
        public string AccentError => accents.Error;
        public int AccentTypeCount => accents.Count;
        public void RetryAccents() { accents.Dispose(); dirty = true; }
        public void Invalidate() { dirty = true; }
        void OnEnable() { terrain = GetComponent<MeshTerrain>(); RenderPipelineManager.beginCameraRendering += Draw; dirty = true; }
        void OnDisable() { CancelRuntimeWork(); RenderPipelineManager.beginCameraRendering -= Draw; chunks.Clear(); waterBodies.Clear(); System.Array.Clear(spatialTiles,0,spatialTiles.Length); accents.Dispose(); InstanceCount = BatchCount = 0; CachedAttributeBytes=0; }
        void OnDestroy() { if (blade) { if (Application.isPlaying) Destroy(blade); else DestroyImmediate(blade); } }
        void Rebuild()
        {
            if (!blade)
            {
                blade = new Mesh { name = "Terrain grass blade", hideFlags = HideFlags.DontSave };
                blade.vertices = new[] { new Vector3(-.5f, 0, 0), new Vector3(.5f, 0, 0), new Vector3(-.5f, 1, 0), new Vector3(.5f, 1, 0) };
                blade.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
                blade.triangles = new[] { 0, 1, 2, 1, 3, 2 }; blade.RecalculateNormals(); blade.RecalculateBounds();
            }
            var matrix = transform.localToWorldMatrix;
            bool accentsChanged = accents.Update(terrain.decorativeAccents, terrain.seed);
            bool all = dirty || accentsChanged || !lastTransform.Equals(matrix) || !lastSize.Equals(terrain.grassSize) || !lastCellSize.Equals(terrain.cellSize) || lastStride!=terrain.Stride;
            if(all)preparationGeneration++;
            dirty = false; lastTransform = matrix; lastSize = terrain.grassSize; lastCellSize = terrain.cellSize;lastStride=terrain.Stride;
            if(all)
            {
                // DrawMeshInstanced also culls its own group from mesh.bounds, after
                // our batch test. Include shader-side scale, offset, wind and billboard
                // rotation there too. A sphere inside the transformed cube works for
                // all supported terrain rotations and positive grass aspect ratios.
                float cellScale=(terrain.cellSize.x+terrain.cellSize.y)/4;
                float x=Mathf.Abs(terrain.grassSize.x*cellScale),y=Mathf.Abs(terrain.grassSize.y*cellScale);
                float radius=Mathf.Max(x,y)*accents.BoundsMultiplier*1.5f+.4f;
                blade.bounds=new Bounds(Vector3.zero,new Vector3(radius/Mathf.Max(.0001f,x),radius/Mathf.Max(.0001f,y),radius)*2);
            }
            InstanceCount = BatchCount = 0;CachedAttributeBytes=0;
            foreach (var entry in chunks.Values) entry.seen = false;
            if (terrain.Cache) using (terrain.UseChunkLookup()) foreach (var chunk in terrain.Cache.chunks)
            {
                var source = terrain.Find(chunk.coordinate); if (source == null) continue;
                if (!chunks.TryGetValue(chunk, out var entry)) { entry = new ChunkBatches(); chunks.Add(chunk, entry); }
                entry.seen = true;
                if(Application.isPlaying)
                {
                    ScheduleRuntime(chunk,source,entry);
                    InstanceCount+=entry.visibleCount;BatchCount+=entry.batches.Count;CachedAttributeBytes+=(long)(entry.roots?.Length??0)*60;
                    continue;
                }
                int waterSignature=entry.hasRootBounds?TerrainWaterOccupancy.Signature(terrain,entry.rootBounds):17;
                bool prepare=all||entry.roots==null||entry.coordinate!=chunk.coordinate||entry.instances!=chunk.grass||entry.hash!=chunk.grassHash||entry.revision!=chunk.grassRevision||entry.shape!=source.shape||entry.sourceCount!=chunk.grass.Count;
                int pathSignature=entry.hasRootBounds?TerrainPath.Signature(terrain,entry.rootBounds,true):17;
                if(prepare||entry.waterSignature!=waterSignature||entry.pathSignature!=pathSignature)
                {
                    using (TerrainPerformance.Measure(TerrainWorkPhase.GrassBatches)) BuildChunk(chunk, source, entry,prepare);
                }
                InstanceCount += entry.visibleCount; BatchCount += entry.batches.Count;CachedAttributeBytes+=(long)entry.sourceCount*60;
            }
            removed.Clear(); foreach (var pair in chunks) if (!pair.Value.seen) removed.Add(pair.Key);
            foreach (var chunk in removed){CancelRuntimeChunk(chunks[chunk]);chunks.Remove(chunk);}
        }
        IEnumerable PrepareChunkSteps(TerrainCachedChunk chunk,TerrainChunkData source,ChunkBatches entry,bool sliced)
        {
            AttributePreparationCount++;
            entry.instances=chunk.grass;entry.hash=chunk.grassHash;entry.revision=chunk.grassRevision;entry.shape=source.shape;entry.coordinate=chunk.coordinate;entry.sourceCount=chunk.grass.Count;
            int count=chunk.grass.Count;
            if(entry.roots==null||entry.roots.Length!=count)
            {entry.roots=new Vector3[count];entry.rootNormals=new Vector4[count];entry.rootColors=new Vector4[count];entry.rootStyles=new Vector4[count];}
            var offset=new Vector3(chunk.coordinate.x*terrain.Stride.x*terrain.cellSize.x,0,chunk.coordinate.y*terrain.Stride.y*terrain.cellSize.y);
            Vector2 minimum=default,maximum=default;entry.hasRootBounds=false;
            if(sliced)yield return "Grass attributes";
            int step=sliced?1024:Mathf.Max(1,count);
            for(int first=0;first<count;first+=step)
            {
                int length=Mathf.Min(step,count-first);
                TerrainGrassBatchMath.PrepareRange(chunk.grass,lastTransform,offset,first,length,entry.roots,entry.rootNormals);
                for(int i=first;i<first+length;i++)
                {
                    var root=entry.roots[i];var xz=WaterSurface.XZ(root);
                    if(!entry.hasRootBounds){minimum=maximum=xz;entry.hasRootBounds=true;}else{minimum=Vector2.Min(minimum,xz);maximum=Vector2.Max(maximum,xz);}
                    var g=chunk.grass[i];int accent=accents.Select(chunk.coordinate,g.index);
                    entry.rootColors[i]=accent>=0?accents.Tint(accent,chunk.coordinate,g.index):g.color;
                    entry.rootStyles[i]=new Vector4(g.style,source.shape>=TerrainShape.SemiRound?1:0,g.index,(g.forced?1:0)+(accent+1)*2);
                }
                if(sliced)yield return "Grass attributes";
            }
            entry.rootBounds=Rect.MinMaxRect(minimum.x,minimum.y,maximum.x,maximum.y);
        }
        IEnumerable OrderSpatiallySteps(TerrainCachedChunk chunk,bool sliced)
        {
            if(visibleInstances.Count<=4*1023)yield break;
            const int axis=SpatialAxis;
            for(int i=0;i<spatialTiles.Length;i++)spatialTiles[i]?.Clear();
            float tileX=axis/(terrain.Stride.x*terrain.cellSize.x),tileZ=axis/(terrain.Stride.y*terrain.cellSize.y);
            for(int at=0;at<visibleInstances.Count;at++)
            {
                int index=visibleInstances[at];
                var position=chunk.grass[index].position;
                int tile=Mathf.Clamp(Mathf.FloorToInt(position.z*tileZ),0,axis-1)*axis+Mathf.Clamp(Mathf.FloorToInt(position.x*tileX),0,axis-1);
                if(spatialTiles[tile]==null)spatialTiles[tile]=new List<int>();
                spatialTiles[tile].Add(index);
                if(sliced&&(at+1)%2048==0)yield return "Grass spatial ordering";
            }
            visibleInstances.Clear();
            // Morton order keeps neighboring tiles close, including across tile rows.
            // Pack continuously so spatial culling never increases the total draw count.
            for(int i=0;i<axis*axis;i++)
            {
                int x=(i&1)|((i>>1)&2),z=((i>>1)&1)|((i>>2)&2);
                var tile=spatialTiles[z*axis+x];if(tile==null)continue;
                visibleInstances.AddRange(tile);tile.Clear();if(sliced)yield return "Grass spatial packing";
            }
        }
        void BuildChunk(TerrainCachedChunk chunk,TerrainChunkData source,ChunkBatches entry,bool prepare)
        {
            try{foreach(var step in BuildChunkSteps(chunk,source,entry,prepare,false)){}}
            catch{entry.roots=null;dirty=true;throw;}
        }
        IEnumerable BuildChunkSteps(TerrainCachedChunk chunk,TerrainChunkData source,ChunkBatches entry,bool prepare,bool sliced)
        {
            BatchRebuildCount++;
            if(prepare)foreach(var step in PrepareChunkSteps(chunk,source,entry,sliced))yield return step;
            TerrainWaterOccupancy.CollectBodies(terrain,waterBodies);
            try{TerrainGrassBatchMath.Filter(waterBodies,entry.roots,visibleInstances);}
            finally{waterBodies.Clear();}
            entry.waterSignature=sliced?TerrainWaterOccupancy.Signature(terrain,RuntimeRegion(chunk)):entry.hasRootBounds?TerrainWaterOccupancy.Signature(terrain,entry.rootBounds):17;
            TerrainPath.CollectGrassPaths(terrain,pathBodies);
            try{TerrainPathRasterizer.FilterGrass(pathBodies,entry.roots,visibleInstances);}
            finally{pathBodies.Clear();}
            entry.pathSignature=sliced?TerrainPath.Signature(terrain,RuntimeRegion(chunk),true):entry.hasRootBounds?TerrainPath.Signature(terrain,entry.rootBounds,true):17;
            if(sliced)yield return "Grass visibility filtering";
            entry.visibleCount=visibleInstances.Count;
            foreach(var step in OrderSpatiallySteps(chunk,sliced))yield return step;
            int needed=(visibleInstances.Count+1022)/1023;
            if (entry.batches.Count > needed) entry.batches.RemoveRange(needed, entry.batches.Count - needed);
            float scale = (terrain.cellSize.x + terrain.cellSize.y) / 4;
            var bladeScale = new Vector3(terrain.grassSize.x * scale, terrain.grassSize.y * scale, 1);
            // Every blade has the same orientation/scale. Only its translation changes.
            var instanceTransform = lastTransform;
            instanceTransform.SetColumn(0, lastTransform.GetColumn(0) * bladeScale.x);
            instanceTransform.SetColumn(1, lastTransform.GetColumn(1) * bladeScale.y);
            float expansion = Mathf.Max(terrain.grassSize.x, terrain.grassSize.y) * scale * transform.lossyScale.x * 4 + .4f * transform.lossyScale.x;
            expansion *= accents.BoundsMultiplier;
            for (int first = 0, b = 0; first < visibleInstances.Count; first += 1023, b++)
            {
                if (b == entry.batches.Count) entry.batches.Add(new Batch());
                var batch = entry.batches[b]; int count = Mathf.Min(1023, visibleInstances.Count - first); batch.count = count;
                if (batch.matrices == null || batch.matrices.Length != count) batch.matrices = new Matrix4x4[count];
                for (int i = 0; i < count; i++)
                {
                    int index=visibleInstances[first+i];var world=entry.roots[index];
                    var matrix=instanceTransform;matrix.SetColumn(3,new Vector4(world.x,world.y,world.z,1));
                    batch.matrices[i]=matrix;batch.colors[i]=entry.rootColors[index];batch.styles[i]=entry.rootStyles[index];batch.normals[i]=entry.rootNormals[index];
                    if (i == 0) batch.bounds = new Bounds(world, Vector3.zero); else batch.bounds.Encapsulate(world);
                }
                batch.bounds.Expand(expansion);
                if(sliced)yield return "Grass draw batch";
            }
        }
        void Draw(ScriptableRenderContext context,Camera camera)
        {
            if(!terrain||!terrain.isActiveAndEnabled||camera.cameraType==CameraType.Preview||(camera.cullingMask&(1<<terrain.terrainLayer))==0)return;
#if UNITY_EDITOR
            // Instanced draws bypass Unity's scene/stage filtering. Hidden scene
            // previews can retain old terrain heights while the real terrain is sculpted.
            if(!UnityEditor.SceneManagement.StageUtility.IsGameObjectRenderedByCamera(gameObject,camera))return;
#endif
            if(!terrain.palette||!terrain.palette.grassMaterial||!terrain.grassEnabled)
            {CancelRuntimeWork();chunks.Clear();InstanceCount=BatchCount=0;CachedAttributeBytes=0;return;}
            if(!Application.isPlaying)Rebuild();
            GeometryUtility.CalculateFrustumPlanes(camera,frustum);
            if(properties==null)properties=new MaterialPropertyBlock();var props=properties;props.Clear();props.SetVector("_GrassCameraBack",-camera.transform.forward);props.SetVector("_GrassCameraRight",camera.transform.right);props.SetFloat("_WallThreshold",terrain.wallThreshold);props.SetFloat("_AnimationFps",terrain.grassAnimationFps);props.SetFloat("_AnimateGrass",terrain.grassAnimate?1:0);props.SetVector("_WindDirection",terrain.grassWindDirection);props.SetFloat("_WindScale",terrain.grassWindScale);if(!defaultWind)defaultWind=Resources.Load<Texture2D>("TerrainAuthoring/Wind");props.SetTexture("_WindTexture",terrain.grassWindTexture?terrain.grassWindTexture:defaultWind);props.SetFloat("_WindSpeed",terrain.grassWindSpeed);
            props.SetFloat("_GrassGroundInset",Mathf.Clamp01(terrain.grassGroundInset));
            props.SetFloat("_AccentCount",accents.Count);
            if(accents.Count>0){props.SetTexture("_AccentSprites",accents.Sprites);props.SetVectorArray("_AccentGeometry",accents.geometry);}
            props.SetFloat("_AccentColorNoise",terrain.decorativeAccents!=null&&terrain.decorativeAccents.affectColorVariation?1:0);
            terrain.EnsureAppearance();terrain.appearance.ApplyGrass(props);
            terrain.colorNoise?.Apply(props,true);props.SetMatrix("_GrassWorldToTerrain",terrain.transform.worldToLocalMatrix);
            terrain.grassLighting.Apply(props);props.SetFloat("_UseCloudShadows",terrain.cloudShadows?1:0);
            foreach(var entry in chunks.Values)
            {
                if(entry.visibleCount==0)continue;
                foreach(var batch in entry.batches)
                {
                    if(!GeometryUtility.TestPlanesAABB(frustum,batch.bounds))continue;
                    props.SetVectorArray("_InstanceColor",batch.colors);props.SetVectorArray("_InstanceStyle",batch.styles);props.SetVectorArray("_InstanceNormal",batch.normals);
                    Graphics.DrawMeshInstanced(blade,0,terrain.palette.grassMaterial,batch.matrices,batch.count,props,ShadowCastingMode.Off,true,terrain.terrainLayer,camera,LightProbeUsage.Off);
                }
            }
        }
    }
}
