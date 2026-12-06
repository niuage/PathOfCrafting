using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TerrainAuthoring
{
    /// <summary>Transient per-chunk path masks, shared by source, runtime atlas and export rendering.</summary>
    [ExecuteAlways, DisallowMultipleComponent, AddComponentMenu("")]
    public sealed class TerrainPathRenderer : MonoBehaviour
    {
        sealed class Entry
        {
            public Texture2DArray layers;
            public Vector4[] data;
            public Texture2D metadata;
            public int signature;
            public Vector4 mapping;
            public float distanceBand;
            public bool seen;
            public MeshRenderer boundRenderer;
        }
        readonly Dictionary<Vector2Int,Entry> chunks = new Dictionary<Vector2Int,Entry>();
        readonly List<Vector2Int> removed = new List<Vector2Int>();
        readonly List<TerrainPath> paths = new List<TerrainPath>();
        readonly List<TerrainPath> terrainPaths = new List<TerrainPath>();
        struct Footprint { public TerrainPath path; public Rect bounds; public uint revision; public int id; }
        readonly List<Footprint> footprints = new List<Footprint>();
        readonly List<TerrainChunkView> views = new List<TerrainChunkView>();
        const int UniformPathCount=32;
        static readonly IComparer<TerrainPath> pathOrder=Comparer<TerrainPath>.Create((a,b)=>
        {int order=b.priority.CompareTo(a.priority);return order!=0?order:b.GetEntityId().CompareTo(a.GetEntityId());});
        readonly HashSet<Vector2Int> capacityWarnings=new HashSet<Vector2Int>();
        MaterialPropertyBlock properties;
        [System.NonSerialized] Vector4[] scales, tints;
        MeshTerrain terrain;
        public int MaskBuildCount { get; private set; }
        public int MaskCount => chunks.Count;
        public int ChunkVisitCount { get; private set; }
        public int PropertyBlockWriteCount { get; private set; }
        void OnEnable() { terrain=GetComponent<MeshTerrain>();RenderPipelineManager.beginCameraRendering+=Draw; }
        void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering-=Draw;ReleaseAll();
            views.Clear();paths.Clear();terrainPaths.Clear();footprints.Clear();capacityWarnings.Clear();
        }
        static void Release(Entry entry) { TerrainAtlasResult.DisposeObject(entry.layers);TerrainAtlasResult.DisposeObject(entry.metadata);entry.metadata=null; }
        void ClearBinding(Entry entry)
        {
            if(!entry.boundRenderer)return;
            if(properties==null)properties=new MaterialPropertyBlock();
            entry.boundRenderer.GetPropertyBlock(properties);properties.SetFloat("_TerrainPathEnabled",0);
            entry.boundRenderer.SetPropertyBlock(properties);PropertyBlockWriteCount++;entry.boundRenderer=null;
        }
        void Remove(Vector2Int coordinate)
        {
            if(!chunks.TryGetValue(coordinate,out var entry))return;
            ClearBinding(entry);Release(entry);chunks.Remove(coordinate);
        }
        void ReleaseAll()
        {
            foreach(var entry in chunks.Values){ClearBinding(entry);Release(entry);}chunks.Clear();
        }
        void Draw(ScriptableRenderContext context,Camera camera)
        {
            if(camera.cameraType==CameraType.Preview)return;
            if(!terrain||!terrain.isActiveAndEnabled){ReleaseAll();return;}
            // Snapshot ownership/validity once per camera, before touching the hierarchy.
            SnapshotPaths();
            if(terrainPaths.Count==0||!terrain.palette)
            {
                // Only previously bound renderers need cleanup. Later idle cameras do no
                // chunk traversal, property-block access, mask work, or list allocation.
                ReleaseAll();return;
            }
            bool appearancePrepared=false;
            foreach(var entry in chunks.Values)entry.seen=false;
            views.Clear();terrain.GetComponentsInChildren(true,views);
            foreach(var view in views)
            {
                if(view.transform.parent!=terrain.transform)continue;ChunkVisitCount++;
                var entry=Prepare(view.coordinate);if(entry==null)continue;
                if(!appearancePrepared){PrepareAppearance();appearancePrepared=true;}
                var renderer=view.GetComponent<MeshRenderer>();if(!renderer)continue;
                if(entry.boundRenderer&&entry.boundRenderer!=renderer)ClearBinding(entry);
                if(properties==null)properties=new MaterialPropertyBlock();
                renderer.GetPropertyBlock(properties);Bind(entry,properties);renderer.SetPropertyBlock(properties);
                entry.boundRenderer=renderer;PropertyBlockWriteCount++;
            }
            removed.Clear();foreach(var pair in chunks)if(!pair.Value.seen)removed.Add(pair.Key);
            foreach(var key in removed)Remove(key);
        }
        public void Apply(Vector2Int coordinate,MaterialPropertyBlock block)
        {
            if(!terrain)terrain=GetComponent<MeshTerrain>();block.SetFloat("_TerrainPathEnabled",0);
            if(!isActiveAndEnabled||!terrain||!terrain.palette)return;
            SnapshotPaths();
            var entry=Prepare(coordinate);if(entry==null)return;
            PrepareAppearance();Bind(entry,block);
        }
        void SnapshotPaths()
        {
            TerrainPath.CollectSurfacePaths(terrain,terrainPaths);footprints.Clear();
            foreach(var path in terrainPaths)footprints.Add(new Footprint{path=path,bounds=path.WorldBounds,revision=path.Revision,id=path.GetEntityId().GetHashCode()});
        }
        Entry Prepare(Vector2Int coordinate)
        {
            var size=new Vector2(terrain.Stride.x*terrain.cellSize.x,terrain.Stride.y*terrain.cellSize.y);
            var minimum=new Vector2(coordinate.x*size.x,coordinate.y*size.y);
            var matrix=terrain.transform.localToWorldMatrix;
            Vector2 low=new Vector2(float.PositiveInfinity,float.PositiveInfinity),high=-low;
            for(int i=0;i<4;i++)
            {
                var p=TerrainPath.XZ(matrix.MultiplyPoint3x4(new Vector3(minimum.x+(i%2)*size.x,0,minimum.y+(i/2)*size.y)));
                low=Vector2.Min(low,p);high=Vector2.Max(high,p);
            }
            var bounds=Rect.MinMaxRect(low.x,low.y,high.x,high.y);paths.Clear();int signature=17;
            foreach(var footprint in footprints)
            {
                if(!TerrainPath.Overlaps(bounds,footprint.bounds))continue;paths.Add(footprint.path);
                unchecked{signature=signature*31+footprint.id;signature=signature*31+(int)footprint.revision;}
            }
            if(paths.Count==0){Remove(coordinate);capacityWarnings.Remove(coordinate);return null;}
            if(paths.Count>SystemInfo.maxTextureArraySlices)
            {
                if(capacityWarnings.Add(coordinate))Debug.LogWarning($"Chunk {coordinate} has {paths.Count} overlapping paths; this device supports {SystemInfo.maxTextureArraySlices} distance-field layers. Split the paths across smaller terrain chunks.",terrain);
                Remove(coordinate);return null;
            }
            capacityWarnings.Remove(coordinate);
            unchecked{signature=signature*31+matrix.GetHashCode();signature=signature*31+size.GetHashCode();signature=signature*31+terrain.Stride.GetHashCode();}
            if(!chunks.TryGetValue(coordinate,out var entry)){entry=new Entry();chunks.Add(coordinate,entry);}
            entry.seen=true;
            if(!entry.layers||signature!=entry.signature){Build(entry,minimum,size,matrix);entry.signature=signature;}
            return entry;
        }
        void PrepareAppearance()
        {
            terrain.EnsureAppearance();
            if(scales==null)scales=new Vector4[4];if(tints==null)tints=new Vector4[6];
            for(int group=0;group<4;group++){scales[group]=Vector4.one;for(int j=0;j<4;j++)if(group*4+j<15)scales[group][j]=terrain.appearance.scales[group*4+j];}
            for(int i=0;i<6;i++)tints[i]=terrain.appearance.surfaceTints[i].linear;
        }
        void Bind(Entry entry,MaterialPropertyBlock block)
        {
            var size=new Vector2(terrain.Stride.x*terrain.cellSize.x,terrain.Stride.y*terrain.cellSize.y);
            block.SetFloat("_TerrainPathEnabled",1);block.SetTexture("_TerrainPathDistances",entry.layers);
            block.SetFloat("_TerrainPathCount",entry.layers.depth);block.SetFloat("_TerrainPathDistanceBand",entry.distanceBand);block.SetVectorArray("_TerrainPathData",entry.data);
            block.SetTexture("_TerrainPathMetadata",entry.metadata?entry.metadata:Texture2D.blackTexture);
            block.SetVector("_TerrainPathMapping",entry.mapping);block.SetMatrix("_TerrainPathWorldToLocal",terrain.transform.worldToLocalMatrix);
            block.SetVector("_TerrainPathTiling",new Vector4(1/size.x,1/size.y,0,0));
            block.SetFloat("_TerrainPathWallThreshold",terrain.wallThreshold);block.SetTexture("_TerrainPathTextures",terrain.palette.albedoArray);
            block.SetVectorArray("_TerrainPathScales",scales);block.SetVectorArray("_TerrainPathSurfaceTints",tints);
        }
        void Build(Entry entry,Vector2 minimum,Vector2 size,Matrix4x4 matrix)
        {
            // One scalar distance field per path. Color/priority composition happens after
            // reconstructing each edge, so crossings cannot inherit the coarse cache grid.
            int nx=Mathf.Clamp(terrain.Stride.x*4,32,256)+1,nz=Mathf.Clamp(terrain.Stride.y*4,32,256)+1;
            paths.Sort(pathOrder);int count=paths.Count;
            if(!entry.layers||entry.layers.width!=nx||entry.layers.height!=nz||entry.layers.depth!=count)
            {
                Release(entry);
                entry.layers=new Texture2DArray(nx,nz,count,TextureFormat.RHalf,false,true)
                {name="Terrain path signed distances",hideFlags=HideFlags.HideAndDontSave,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
            }
            TerrainPathRasterizer.Build(paths,nx,nz,minimum,size,matrix,entry.layers);entry.layers.Apply();
            entry.distanceBand=TerrainPathRasterizer.FieldPadding(nx,nz,size,matrix);
            if(entry.data==null)entry.data=new Vector4[UniformPathCount*2];
            Color[] metadata=count>UniformPathCount?new Color[count*2]:null;
            for(int start=0;start<count;)
            {
                int end=start+1;while(end<count&&paths[end].priority==paths[start].priority)end++;
                for(int i=start;i<end;i++)
                {
                    var path=paths[i];var shape=new Vector4(path.edgeSoftness,Mathf.Clamp(path.surface,0,14),start,end);var tint=(Vector4)path.tint.linear;
                    if(metadata!=null){metadata[i*2]=shape;metadata[i*2+1]=tint;}
                    else{entry.data[i*2]=shape;entry.data[i*2+1]=tint;}
                }
                start=end;
            }
            if(metadata!=null)
            {
                if(!entry.metadata||entry.metadata.height!=count)
                {
                    TerrainAtlasResult.DisposeObject(entry.metadata);
                    entry.metadata=new Texture2D(2,count,TextureFormat.RGBAFloat,false,true)
                    {name="Terrain path styles",hideFlags=HideFlags.HideAndDontSave,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Point};
                }
                entry.metadata.SetPixels(metadata);entry.metadata.Apply();
            }
            else if(entry.metadata){TerrainAtlasResult.DisposeObject(entry.metadata);entry.metadata=null;}
            float sx=(nx-1f)/(nx*size.x),sz=(nz-1f)/(nz*size.y);
            entry.mapping=new Vector4(sx,sz,.5f/nx-minimum.x*sx,.5f/nz-minimum.y*sz);
            MaskBuildCount++;
        }
        public static void Apply(MeshTerrain target,Vector2Int coordinate,MaterialPropertyBlock block)
        {
            var renderer=target.GetComponent<TerrainPathRenderer>();
            if (!renderer) { block.SetFloat("_TerrainPathEnabled",0);return; }
            renderer.Apply(coordinate,block);
        }
    }
}
