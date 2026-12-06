using System;
using System.Collections.Generic;
using UnityEngine;

namespace TerrainAuthoring
{
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class MeshTerrain : MonoBehaviour
    {
        public const int SourceVersion = 3;
        [SerializeField, HideInInspector] string identity;
        [Range(3,129)] public int samplesX = 33, samplesZ = 33;
        public Vector2 cellSize = new Vector2(2,2);
        [Min(2), Tooltip("Vertical dimension used for initial noise amplitude and wall texture units. Sculpted heights are unrestricted.")]
        public int verticalSize = 32;
        public TerrainShape defaultShape = TerrainShape.Polyhedron;
        public TerrainStorage storage = TerrainStorage.Baked;
        public bool bakeGrass=true,bakeCollision=true;
        [Header("Runtime surface baking")]
        public bool runtimeAtlasEnabled=true;
        [Min(0),Tooltip("World-space margin outside each game camera frustum used to prepare surface atlases and grass ahead of movement. Completed data stays cached; colliders and gameplay objects stay active.")]
        public float runtimePreparationBuffer=24;
        [Min(1)] public int atlasPolygonResolution=32;
        [Min(0),Tooltip("Estimated peak CPU/GPU memory including resident atlases. 0 uses platform limits only.")]
        public int atlasMemoryBudgetMB;
        public Material atlasMaterialOverride;
        public uint SourceRevision {get;private set;}
        [Tooltip("Optional project folder under Assets. Empty uses a folder beside the scene or prefab.")]
        public string dataDirectory="";
        public TerrainPalette palette;
        public TerrainAppearance appearance;
        [Tooltip("Two noise masks that vary painted colors before lighting. Strength zero leaves colors unchanged.")]
        public TerrainColorNoise colorNoise=new TerrainColorNoise();
        [SerializeField,HideInInspector] TerrainPalette appearancePalette;
        [SerializeField,HideInInspector] TerrainAppearance paletteAppearanceDefaults;
        [SerializeField,HideInInspector] int appearancePaletteRevision=-1;
        [Header("Material blending")]
        public TerrainBlend blendMode = TerrainBlend.SmoothedTriangles;
        [Range(0,10)] public float blendSharpness = 5;
        [Range(0,50)] public float blendNoiseScale = 10;
        [Range(0,1)] public float blendNoiseStrength;
        [Range(0,.5f)] public float wallThreshold;

        [Header("Toon lighting")]
        public TerrainToonSettings surfaceLighting=TerrainToonSettings.NativeDefaults;
        [Range(0,1),Tooltip("Minimum ambient strength on wall faces classified by Wall Threshold. Increase this to reveal cliffs in shadow.")]
        public float wallAmbientStrength;
        public TerrainToonSettings grassLighting=TerrainToonSettings.NativeDefaults;
        [Tooltip("Receive moving cloud shadows on both the ground and grass from the scene's Cloud Shadow Manager. Shared with the original pixel pipeline; neutral when no controller is present.")]
        public bool cloudShadows;
        public TerrainNoiseSource initialNoise;
        [Range(0,14)] public int defaultWall = 5;
        public int seed = 1947;
        public bool collision = true;
        [Range(0,31)] public int terrainLayer;
        [Range(0,1)] public float ridgeThreshold = 1, ledgeThreshold = 1;
        public Texture2D ridgeNoise;
        [Range(.01f,1)] public float ridgeNoiseTileSize = .075f;
        [Range(0,10)] public float ridgeNoiseStrength = 10;
        static Texture2D defaultRidgeNoise;
        public bool useRidgeTexture = true, useLedgeTexture = true;
        [Header("Grass")]
        public bool grassEnabled = true;
        [Tooltip("Keep the painted surface tint and color variation where grass can grow. Paint Disabled with the grass brush to reveal the ground texture.")]
        public bool showGroundTextureOnlyOnBareSoil;
        internal bool BareSoilTexturing => showGroundTextureOnlyOnBareSoil && grassEnabled;
        [Range(1,8)] public int grassSubdivisions = 3;
        public Vector2 grassSize = Vector2.one;
        [Range(0,1),Tooltip("Fraction of each blade's height buried below its terrain root. 0 keeps the native base pivot; 0.5 matches the original pixel pipeline's centered quad.")]
        public float grassGroundInset;
        [Range(0,30)] public int grassAnimationFps;
        public bool grassAnimate=true;
        public Texture2D grassWindTexture;
        public Vector2 grassWindDirection=Vector2.one;
        public float grassWindScale=.1f;
        public float grassWindSpeed = 1;
        public TerrainGrassAccents decorativeAccents = new TerrainGrassAccents();
        [HideInInspector] public List<TerrainChunkData> chunks = new List<TerrainChunkData>();
        [HideInInspector] public TerrainBakedData bakedData;
        [NonSerialized] TerrainBakeCache working;
        public TerrainBakeCache Cache {get=>working;set=>working=value;}
        public static event Action<MeshTerrain> SourceChanged;
        public string Identity { get { if(string.IsNullOrEmpty(identity)) identity=Guid.NewGuid().ToString("N"); return identity; } }
        public Vector2Int Stride => new Vector2Int(samplesX-1,samplesZ-1);
        public bool SupportedTransform
        {
            get { var s=transform.lossyScale; return s.x>0 && s.y>0 && s.z>0 && Mathf.Abs(s.x-s.y)<.001f && Mathf.Abs(s.x-s.z)<.001f && transform.localToWorldMatrix.determinant>0; }
        }
        public void EnsureAppearance()
        {
            if(appearance==null||appearancePalette!=palette){ResetAppearance();return;}
            int revision=palette?palette.revision:0;
            if(paletteAppearanceDefaults==null||appearancePaletteRevision!=revision)
            {
                var next=TerrainAppearance.FromPalette(palette);appearance.EnsureSlots(next);
                if(paletteAppearanceDefaults!=null){paletteAppearanceDefaults.EnsureSlots(next);appearance.MergeDefaults(paletteAppearanceDefaults,next);}
                paletteAppearanceDefaults=next;appearancePaletteRevision=revision;
            }
        }
        public void ResetAppearance()
        {
            appearance=TerrainAppearance.FromPalette(palette);appearancePalette=palette;
            paletteAppearanceDefaults=TerrainAppearance.FromPalette(palette);appearancePaletteRevision=palette?palette.revision:0;
        }
        public void SetSurfaceTint(int slot,Color color)
        {EnsureAppearance();appearance.surfaceTints[slot]=appearance.grassTints[slot]=color;NotifyChanged();}
        public void RenewIdentity() { identity=Guid.NewGuid().ToString("N"); }
        public void NotifyChanged() { SourceRevision++;SourceChanged?.Invoke(this); }
        void OnValidate()
        {
            samplesX=Mathf.Clamp(samplesX,3,129); samplesZ=Mathf.Clamp(samplesZ,3,129);
            verticalSize=Mathf.Max(2,verticalSize);
            cellSize=new Vector2(Mathf.Max(.01f,cellSize.x),Mathf.Max(.01f,cellSize.y));
            NotifyChanged();
        }
        void OnEnable()
        {
            if(Application.isPlaying)InitializeRuntime();else NotifyChanged();
            var grass=GetComponent<TerrainGrassRenderer>();if(!grass)grass=gameObject.AddComponent<TerrainGrassRenderer>();grass.Invalidate();
            if(!GetComponent<TerrainPathRenderer>())gameObject.AddComponent<TerrainPathRenderer>();
        }
        void OnDestroy()
        {
            if(working&&working.ownerTerrain==this)working.Release();working=null;
        }
        public TerrainBakeCache CreateWorkingCache(string owner)
        {
            working=ScriptableObject.CreateInstance<TerrainBakeCache>();working.name=name+" Working Terrain";working.hideFlags=HideFlags.HideAndDontSave;working.owner=owner;working.ownerTerrain=this;return working;
        }
        public void InitializeRuntime()
        {
            using var generation=TerrainGeneration.BeginPass();
            if(working&&working.ownerTerrain==this)working.Release();
            CreateWorkingCache("Runtime|"+Identity);EnsureAppearance();
            foreach(var source in chunks)
            {
                var saved=storage==TerrainStorage.Baked&&bakedData?bakedData.chunks.Find(c=>c.coordinate==source.coordinate):null;
                bool valid=saved!=null&&saved.sourceHash==SourceHash(source)&&saved.surface;
                if(!valid){RebuildChunk(source);continue;}
                var chunk=new TerrainCachedChunk{coordinate=source.coordinate,mesh=saved.surface,sourceHash=saved.sourceHash,ownsMesh=false,
                    collisionMesh=collision&&bakeCollision&&saved.collision?saved.collision:saved.surface};
                working.chunks.Add(chunk);
                if(grassEnabled&&bakeGrass&&saved.grass&&saved.grassHash==TerrainGrass.SourceHash(this,source))
                {chunk.grass=saved.grass.ReadInstances();chunk.grassHash=saved.grassHash;}
                else TerrainGrass.Generate(this,source,chunk);
                ApplyChunk(source,chunk,true);
            }
        }
        readonly Dictionary<Vector2Int, IndexedChunk> chunkLookup = new Dictionary<Vector2Int, IndexedChunk>();
        int lookupDepth;
        bool duplicateCoordinates;
        struct IndexedChunk { public TerrainChunkData chunk; public int order; }
        // Scope the index to an operation: public chunk lists/coordinates may be edited directly or restored by Undo.
        public ChunkLookupScope UseChunkLookup() => new ChunkLookupScope(this);
        public readonly struct ChunkLookupScope : IDisposable
        {
            readonly MeshTerrain terrain;
            public ChunkLookupScope(MeshTerrain terrain)
            {
                this.terrain = terrain;
                if (terrain.lookupDepth++ == 0) terrain.RefreshChunkLookup();
            }
            public void Dispose() { if (!ReferenceEquals(terrain,null)) terrain.lookupDepth--; }
        }
        void RefreshChunkLookup()
        {
            chunkLookup.Clear(); duplicateCoordinates = false;
            for (int i = 0; i < chunks.Count; i++)
            {
                var c = chunks[i];
                if (chunkLookup.ContainsKey(c.coordinate)) { duplicateCoordinates = true; continue; }
                chunkLookup.Add(c.coordinate, new IndexedChunk { chunk = c, order = i });
            }
        }
        public TerrainChunkData Find(Vector2Int coordinate)
            => lookupDepth > 0 ? (chunkLookup.TryGetValue(coordinate, out var value) ? value.chunk : null) : chunks.Find(c=>c.coordinate==coordinate);
        static int ChunkAxis(int value, int stride) => value / stride - (value % stride < 0 ? 1 : 0);
        public TerrainChunkData AddChunk(Vector2Int coordinate)
        {
            using(var lookup=UseChunkLookup())
            using(var timing=TerrainPerformance.Measure(TerrainWorkPhase.ChunkCreation))
            {
            if(Find(coordinate)!=null) return Find(coordinate);
            var c=new TerrainChunkData(coordinate,samplesX*samplesZ,(byte)defaultWall) {shape=defaultShape};
            var noise=initialNoise?initialNoise.CreateSampler():null;
            for(int z=0;z<samplesZ;z++) for(int x=0;x<samplesX;x++)
            {
                int gx=coordinate.x*Stride.x+x,gz=coordinate.y*Stride.y+z;
                c.heights[z*samplesX+x]=noise!=null?noise.Sample(gx,gz)*verticalSize:0;
                if(TrySample(gx,gz,out var other,out int i))
                { int j=z*samplesX+x; c.heights[j]=other.heights[i]; c.ground[j]=other.ground[i]; c.walls[j]=other.walls[i]; c.grass[j]=other.grass[i]; }
            }
            chunks.Add(c);if(lookupDepth>0)RefreshChunkLookup();SourceRevision++;return c;

            }
        }
        public bool TrySample(int gx,int gz,out TerrainChunkData chunk,out int index)
        {
            if(lookupDepth>0)
            {
                int cx=ChunkAxis(gx,Stride.x),cz=ChunkAxis(gz,Stride.y),best=int.MaxValue;
                chunk=null;index=-1;
                for(int z=cz-(gz%Stride.y==0?1:0);z<=cz;z++)for(int x=cx-(gx%Stride.x==0?1:0);x<=cx;x++)
                    if(chunkLookup.TryGetValue(new Vector2Int(x,z),out var candidate)&&candidate.order<best)
                    {best=candidate.order;chunk=candidate.chunk;index=(gz-z*Stride.y)*samplesX+gx-x*Stride.x;}
                return chunk!=null;
            }
            foreach(var c in chunks)
            {
                int x=gx-c.coordinate.x*Stride.x,z=gz-c.coordinate.y*Stride.y;
                if(x<0 || z<0 || x>=samplesX || z>=samplesZ) continue;
                chunk=c; index=z*samplesX+x; return true;
            }
            chunk=null; index=-1; return false;
        }
        public void SetSample(int gx,int gz,float? height=null,int? ground=null,int? wall=null,GrassRule? grass=null)
        {
            bool touched=false;
            if(lookupDepth>0&&!duplicateCoordinates)
            {
                int cx=ChunkAxis(gx,Stride.x),cz=ChunkAxis(gz,Stride.y);
                for(int z=cz-(gz%Stride.y==0?1:0);z<=cz;z++)for(int x=cx-(gx%Stride.x==0?1:0);x<=cx;x++)
                {
                    if(!chunkLookup.TryGetValue(new Vector2Int(x,z),out var candidate))continue;
                    WriteSample(candidate.chunk,(gz-z*Stride.y)*samplesX+gx-x*Stride.x,height,ground,wall,grass);touched=true;
                }
                if(touched)SourceRevision++;return;
            }
            foreach(var c in chunks)
            {
                int x=gx-c.coordinate.x*Stride.x,z=gz-c.coordinate.y*Stride.y;
                if(x<0 || z<0 || x>=samplesX || z>=samplesZ) continue;
                int i=z*samplesX+x;touched=true;
                WriteSample(c,i,height,ground,wall,grass);
            }
            if(touched)SourceRevision++;
        }
        static void WriteSample(TerrainChunkData c,int i,float? height,int? ground,int? wall,GrassRule? grass)
        {
            if(height.HasValue)c.heights[i]=height.Value;
            if(ground.HasValue)c.ground[i]=(byte)Mathf.Clamp(ground.Value,0,15);
            if(wall.HasValue)c.walls[i]=(byte)Mathf.Clamp(wall.Value,0,15);
            if(grass.HasValue)c.grass[i]=grass.Value;
        }
        public float EffectiveThreshold(TerrainChunkData chunk)
            =>TerrainMesher.ScaleThreshold(TerrainMesher.Threshold(chunk.shape),samplesX,samplesZ,cellSize);
        public string SourceHash(TerrainChunkData c)
        {
            using(TerrainPerformance.Measure(TerrainWorkPhase.Hashing))return Hash128.Compute(JsonUtility.ToJson(c)+"|"+samplesX+"|"+samplesZ+"|"+cellSize.x.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"|"+cellSize.y.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"|"+EffectiveThreshold(c).ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"|"+defaultWall+"|"+blendMode+"|"+SourceVersion).ToString();
        }
        public void RebuildAll()
        {
            using var generation=TerrainGeneration.BeginPass();
            using var lookup=UseChunkLookup();
            if(!working)CreateWorkingCache("Working|"+Identity);
            foreach(var c in chunks) RebuildChunk(c);
        }
        public TerrainCachedChunk RebuildChunk(TerrainChunkData c) => RebuildChunk(c,SourceHash(c));
        public TerrainCachedChunk RebuildChunk(TerrainChunkData c,string sourceHash)
        {
            if(!working)CreateWorkingCache("Working|"+Identity);
            var baked=working.chunks.Find(b=>b.coordinate==c.coordinate);
            if(baked==null) { baked=new TerrainCachedChunk {coordinate=c.coordinate}; working.chunks.Add(baked); }
            if(!baked.mesh||!baked.ownsMesh){baked.mesh=new Mesh {name="Terrain "+c.coordinate,hideFlags=HideFlags.HideAndDontSave};baked.ownsMesh=true;}
            TerrainGeneration.Build(this,c,baked.mesh,baked);baked.collisionMesh=baked.mesh;baked.sourceHash=sourceHash;
            baked.grassHash=TerrainGrass.SourceHash(this,c,sourceHash);
            ApplyChunk(c,baked,true); return baked;
        }
        public void ApplyChunk(TerrainChunkData c,TerrainCachedChunk baked,bool refreshCollider=false)
        {
            TerrainChunkView view=null;
            foreach(var v in GetComponentsInChildren<TerrainChunkView>(true)) if(v.transform.parent==transform && v.coordinate==c.coordinate) {view=v;break;}
            if(!view) { var go=new GameObject("Chunk "+c.coordinate.x+", "+c.coordinate.y,typeof(MeshFilter),typeof(MeshRenderer),typeof(TerrainChunkView)); go.transform.SetParent(transform,false); view=go.GetComponent<TerrainChunkView>(); view.coordinate=c.coordinate; }
            view.gameObject.hideFlags=HideFlags.DontSaveInEditor|HideFlags.DontSaveInBuild;
            view.transform.localPosition=new Vector3(c.coordinate.x*Stride.x*cellSize.x,0,c.coordinate.y*Stride.y*cellSize.y);
            view.gameObject.layer=terrainLayer;
            ApplySourceRendering(view,baked);
            var col=view.GetComponent<MeshCollider>();
            if(collision)
            {
                if(!col) col=view.gameObject.AddComponent<MeshCollider>();
                if(refreshCollider || col.sharedMesh!=(baked.collisionMesh?baked.collisionMesh:baked.mesh)) using(TerrainPerformance.Measure(TerrainWorkPhase.Collider)) {col.sharedMesh=null;col.sharedMesh=baked.collisionMesh?baked.collisionMesh:baked.mesh;view.colliderRevision++;}
            }
            else if(col) { if(Application.isPlaying) Destroy(col); else DestroyImmediate(col); }
            if(!GetComponent<TerrainGrassRenderer>())gameObject.AddComponent<TerrainGrassRenderer>();
            if(Application.isPlaying)TerrainRuntimeAtlas.Bind(this,view,baked);
        }
        public void ApplySourceRendering(TerrainChunkView view,TerrainCachedChunk baked)
        {
            view.GetComponent<MeshFilter>().sharedMesh=baked.mesh;
            var renderer=view.GetComponent<MeshRenderer>(); renderer.sharedMaterial=palette?palette.terrainMaterial:null;
            var properties=new MaterialPropertyBlock();
            ApplySurfaceProperties(properties);
#if UNITY_EDITOR
            ApplyEditorSurfacePreview(properties);
#endif
            properties.SetVector("_ChunkOffset",view.transform.localPosition);properties.SetVector("_CellSize",new Vector4(cellSize.x,cellSize.y,0,0));
            renderer.SetPropertyBlock(properties);
        }
#if UNITY_EDITOR
        public static event Action<MeshTerrain, MaterialPropertyBlock> EditorSurfacePreview;
        internal void ApplyEditorSurfacePreview(MaterialPropertyBlock properties) => EditorSurfacePreview?.Invoke(this, properties);
#endif
        internal void ApplySurfaceLighting(MaterialPropertyBlock properties)
        {
            surfaceLighting.Apply(properties);
            properties.SetFloat("_WallAmbientStrength",wallAmbientStrength);
            properties.SetFloat("_WallThreshold",wallThreshold);
            properties.SetFloat("_UseCloudShadows",cloudShadows?1:0);
        }
        public void ApplySurfaceProperties(MaterialPropertyBlock properties)
        {
            EnsureAppearance();appearance.ApplySurface(properties);
            int grassSlots = 0;
            if (BareSoilTexturing)
            {
                grassSlots = 1; // The base slot always supports automatic grass.
                for (int slot = 1; slot < appearance.grassTextures.Length; slot++)
                    if (appearance.grassTextures[slot]) grassSlots |= 1 << slot;
            }
            properties.SetInteger("_BareSoilGrassSlots", grassSlots);
            colorNoise?.Apply(properties);
            ApplySurfaceLighting(properties);
            if(!defaultRidgeNoise)defaultRidgeNoise=Resources.Load<Texture2D>("TerrainAuthoring/RidgeNoise");
            properties.SetTexture("_RidgeNoise",ridgeNoise?ridgeNoise:defaultRidgeNoise);
            properties.SetFloat("_RidgeNoiseTileSize",ridgeNoiseTileSize);properties.SetFloat("_RidgeNoiseStrength",ridgeNoiseStrength);
            properties.SetFloat("_RidgeThreshold",ridgeThreshold);properties.SetFloat("_LedgeThreshold",ledgeThreshold);
            properties.SetFloat("_UseRidge",useRidgeTexture?1:0);properties.SetFloat("_UseLedge",useLedgeTexture?1:0);
            properties.SetVector("_ChunkDimensions",new Vector4(samplesX-1,verticalSize-1,samplesZ-1,0));
            properties.SetFloat("_BlendMode",(int)blendMode);properties.SetFloat("_Sharpness",blendSharpness);
            properties.SetFloat("_BlendNoiseScale",blendNoiseScale);properties.SetFloat("_BlendNoise",blendNoiseStrength);
            properties.SetFloat("_DefaultWall",defaultWall);
        }
        public bool Raycast(Ray worldRay,out RaycastHit hit)
        {
            hit=default; float distance=float.PositiveInfinity; bool found=false;
            foreach(var col in GetComponentsInChildren<MeshCollider>()) if(col.Raycast(worldRay,out var h,float.MaxValue)&&h.distance<distance) {hit=h;distance=h.distance;found=true;}
            return found;
        }
    }
}
