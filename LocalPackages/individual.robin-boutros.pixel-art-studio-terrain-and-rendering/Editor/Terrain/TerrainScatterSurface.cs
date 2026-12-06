using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace TerrainAuthoring.Editor
{
    /// <summary>Reusable terrain-only floor query. Each chunk owns an independent immutable triangle index.</summary>
    public sealed class TerrainScatterSurface
    {
        public struct Hit
        {
            public Vector3 Position, Normal, Barycentric;
            public int MaterialSlot, TriangleIndex;
            public Vector2Int ChunkCoordinate;
        }
        sealed class Chunk
        {
            public Mesh mesh;
            public uint revision;
            public int dirty, vertexCount, order;
            public ulong content;
            public string sourceHash;
            public Matrix4x4 matrix;
            public Vector3[] vertices;
            public Color[] colors;
            public readonly List<Vector4> color1=new List<Vector4>(),geometry=new List<Vector4>(),blend=new List<Vector4>(),masks=new List<Vector4>();
            public readonly List<Triangle> triangles=new List<Triangle>();
            public readonly Dictionary<Vector2Int,List<int>> buckets=new Dictionary<Vector2Int,List<int>>();
            public Vector2Int coordinate;
            public Rect bounds;
        }
        struct Triangle
        {
            public Chunk chunk;
            public int a,b,c,index;
            public Vector3 normal;
            public Rect bounds;
        }
        readonly MeshTerrain terrain;
        readonly Dictionary<Vector2Int,Chunk> chunks=new Dictionary<Vector2Int,Chunk>();
        readonly Dictionary<Vector2Int,List<Chunk>> buckets=new Dictionary<Vector2Int,List<Chunk>>();
        readonly List<Rect> changedBounds=new List<Rect>();
        float binSize;
        public Rect SupportBounds { get; private set; }
        public int TriangleCount { get; private set; }
        /// <summary>Old and new support bounds of chunks changed by the latest refresh.</summary>
        public IReadOnlyList<Rect> ChangedBounds => changedBounds;
        internal int BuiltChunkCount { get; private set; }
        internal int ReusedChunkCount { get; private set; }
        internal static int TotalChunkBuilds { get; private set; }

        /// <summary>Detached value snapshots for comparing against the last committed solve, independent of refresh history.</summary>
        internal Dictionary<Vector2Int,string> GetDependencyKeys()
        {
            var snapshot=new Dictionary<Vector2Int,string>(chunks.Count);
            foreach(var pair in chunks)
            {
                var chunk=pair.Value;var key=new StringBuilder();
                key.Append(chunk.mesh?chunk.mesh.GetEntityId().GetRawData():0UL).Append('|').Append(chunk.revision).Append('|').Append(chunk.dirty).Append('|').Append(chunk.content);
                key.Append('|').Append(chunk.vertexCount).Append('|').Append(chunk.order).Append('|').Append(chunk.triangles.Count);
                key.Append('|').Append(chunk.sourceHash==null?-1:chunk.sourceHash.Length).Append(':').Append(chunk.sourceHash);
                for(int i=0;i<16;i++)key.Append('|').Append(chunk.matrix[i].ToString("R",CultureInfo.InvariantCulture));
                var bounds=chunk.bounds;
                key.Append('|').Append(bounds.x.ToString("R",CultureInfo.InvariantCulture)).Append('|').Append(bounds.y.ToString("R",CultureInfo.InvariantCulture));
                key.Append('|').Append(bounds.width.ToString("R",CultureInfo.InvariantCulture)).Append('|').Append(bounds.height.ToString("R",CultureInfo.InvariantCulture));
                snapshot.Add(pair.Key,Hash128.Compute(key.ToString()).ToString());
            }
            return snapshot;
        }
        /// <summary>Actual floor support only; chunks without a supporting triangle have no bounds entry.</summary>
        internal Dictionary<Vector2Int,Rect> GetSupportBounds()
        {
            var snapshot=new Dictionary<Vector2Int,Rect>(chunks.Count);
            foreach(var pair in chunks)if(pair.Value.triangles.Count>0)snapshot.Add(pair.Key,pair.Value.bounds);
            return snapshot;
        }

        public TerrainScatterSurface(MeshTerrain terrain)
        {
            if(!terrain)throw new ArgumentNullException(nameof(terrain));
            this.terrain=terrain;Refresh();
        }
        internal void Refresh()
        {
            changedBounds.Clear();BuiltChunkCount=ReusedChunkCount=0;
            float nextSize=Mathf.Max(8,terrain.cellSize.x,terrain.cellSize.y);
            if(binSize!=nextSize){foreach(var chunk in chunks.Values)if(chunk.triangles.Count>0)changedBounds.Add(chunk.bounds);chunks.Clear();buckets.Clear();binSize=nextSize;}
            var seen=new HashSet<Vector2Int>();int order=0;
            // Working meshes are authoritative in both storage modes after reconciliation.
            if(terrain.Cache)
            {
                foreach(var cache in terrain.Cache.chunks)
                    if(cache!=null&&cache.mesh&&terrain.Find(cache.coordinate)!=null&&seen.Add(cache.coordinate))
                        Update(cache.mesh,cache.coordinate,Matrix4x4.Translate(new Vector3(cache.coordinate.x*terrain.Stride.x*terrain.cellSize.x,0,cache.coordinate.y*terrain.Stride.y*terrain.cellSize.y)),cache.sourceHash,order++);
            }
            else
            {
                foreach(var view in terrain.GetComponentsInChildren<TerrainChunkView>(true))
                {
                    if(view.GetComponentInParent<MeshTerrain>()!=terrain||terrain.Find(view.coordinate)==null)continue;
                    var filter=view.GetComponent<MeshFilter>();if(!filter||!filter.sharedMesh||!seen.Add(view.coordinate))continue;
                    Update(filter.sharedMesh,view.coordinate,terrain.transform.worldToLocalMatrix*view.transform.localToWorldMatrix,null,order++);
                }
            }
            var removed=new List<Vector2Int>();
            foreach(var pair in chunks)if(!seen.Contains(pair.Key))removed.Add(pair.Key);
            foreach(var coordinate in removed){Remove(chunks[coordinate]);chunks.Remove(coordinate);}
            foreach(var list in buckets.Values)list.Sort((a,b)=>a.order.CompareTo(b.order));
            bool first=true;TriangleCount=0;SupportBounds=default;
            foreach(var chunk in chunks.Values)
            {
                TriangleCount+=chunk.triangles.Count;if(chunk.triangles.Count==0)continue;
                SupportBounds=first?chunk.bounds:Union(SupportBounds,chunk.bounds);first=false;
            }
        }
        internal void InvalidateMesh(EntityId entityId)
        {foreach(var chunk in chunks.Values)if(chunk.mesh&&chunk.mesh.GetEntityId()==entityId)chunk.revision=uint.MaxValue;}
        void Update(Mesh mesh,Vector2Int coordinate,Matrix4x4 matrix,string sourceHash,int order)
        {
            if(!mesh.isReadable)throw new InvalidOperationException("The generated terrain surface mesh is unreadable. Rebuild the terrain before regenerating scatter.");
            uint revision=TerrainMeshRevision.Get(mesh);int dirty=EditorUtility.GetDirtyCount(mesh);
            // Only generated working chunks with a source stamp have a trusted cheap revision key.
            // Saved/external or unstamped meshes use a conservative, zero-copy buffer fingerprint.
            ulong content=revision==0||string.IsNullOrEmpty(sourceHash)?ContentHash(mesh):0;
            if(chunks.TryGetValue(coordinate,out var previous)&&previous.mesh==mesh&&previous.revision==revision&&previous.dirty==dirty&&previous.content==content&&previous.sourceHash==sourceHash&&previous.matrix==matrix&&previous.vertexCount==mesh.vertexCount)
            {previous.order=order;ReusedChunkCount++;return;}
            var chunk=Build(mesh,coordinate,matrix);
            chunk.revision=revision;chunk.dirty=dirty;chunk.content=content;chunk.sourceHash=sourceHash;chunk.order=order;
            if(previous!=null)Remove(previous);
            chunks[coordinate]=chunk;
            foreach(var pair in chunk.buckets)
            {if(!buckets.TryGetValue(pair.Key,out var list))buckets.Add(pair.Key,list=new List<Chunk>());list.Add(chunk);}
            if(chunk.triangles.Count>0)changedBounds.Add(chunk.bounds);
            BuiltChunkCount++;TotalChunkBuilds++;
        }
        void Remove(Chunk chunk)
        {
            if(chunk.triangles.Count>0)changedBounds.Add(chunk.bounds);
            foreach(var key in chunk.buckets.Keys)if(buckets.TryGetValue(key,out var list)){list.Remove(chunk);if(list.Count==0)buckets.Remove(key);}
        }
        Chunk Build(Mesh mesh,Vector2Int coordinate,Matrix4x4 matrix)
        {
            var chunk=new Chunk{mesh=mesh,coordinate=coordinate,matrix=matrix,vertexCount=mesh.vertexCount,vertices=mesh.vertices,colors=mesh.colors};
            mesh.GetUVs(2,chunk.color1);mesh.GetUVs(3,chunk.geometry);mesh.GetUVs(4,chunk.blend);mesh.GetUVs(5,chunk.masks);
            int count=chunk.vertices.Length;
            if(chunk.colors.Length!=count||chunk.color1.Count!=count||chunk.geometry.Count!=count||chunk.blend.Count!=count||chunk.masks.Count!=count)
                throw new InvalidOperationException("The terrain mesh is missing authored surface channels. Rebuild the terrain before regenerating scatter.");
            for(int i=0;i<count;i++)chunk.vertices[i]=matrix.MultiplyPoint3x4(chunk.vertices[i]);
            int[] indices=mesh.triangles;
            for(int i=0;i+2<indices.Length;i+=3)
            {
                int a=indices[i],b=indices[i+1],c=indices[i+2];
                if(chunk.geometry[a].x<.5f||chunk.geometry[b].x<.5f||chunk.geometry[c].x<.5f)continue;
                Vector3 p=chunk.vertices[a],q=chunk.vertices[b],r=chunk.vertices[c];Vector3 cross=Vector3.Cross(q-p,r-p);
                if(!Finite(p)||!Finite(q)||!Finite(r)||cross.sqrMagnitude<1e-14f||cross.y<=1e-8f)continue;
                var box=Rect.MinMaxRect(Mathf.Min(p.x,q.x,r.x),Mathf.Min(p.z,q.z,r.z),Mathf.Max(p.x,q.x,r.x),Mathf.Max(p.z,q.z,r.z));
                int index=chunk.triangles.Count;chunk.triangles.Add(new Triangle{chunk=chunk,a=a,b=b,c=c,index=i/3,normal=cross.normalized,bounds=box});
                chunk.bounds=index==0?box:Union(chunk.bounds,box);
                int x0=Mathf.FloorToInt(box.xMin/binSize),x1=Mathf.FloorToInt(box.xMax/binSize),z0=Mathf.FloorToInt(box.yMin/binSize),z1=Mathf.FloorToInt(box.yMax/binSize);
                if((long)(x1-x0+1)*(z1-z0+1)>65536)throw new InvalidOperationException("A terrain triangle exceeds the scatter query index limits. Check the generated terrain mesh.");
                for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++)
                {var key=new Vector2Int(x,z);if(!chunk.buckets.TryGetValue(key,out var list))chunk.buckets.Add(key,list=new List<int>());list.Add(index);}
            }
            return chunk;
        }
        static Rect Union(Rect a,Rect b)=>Rect.MinMaxRect(Mathf.Min(a.xMin,b.xMin),Mathf.Min(a.yMin,b.yMin),Mathf.Max(a.xMax,b.xMax),Mathf.Max(a.yMax,b.yMax));
        static ulong ContentHash(Mesh mesh)
        {
            unchecked
            {
                ulong hash=14695981039346656037UL;
                hash=(hash^(uint)mesh.vertexCount)*1099511628211UL;hash=(hash^(uint)mesh.subMeshCount)*1099511628211UL;
                for(int sub=0;sub<mesh.subMeshCount;sub++)
                {
                    var descriptor=mesh.GetSubMesh(sub);
                    hash=(hash^(uint)descriptor.indexStart)*1099511628211UL;hash=(hash^(uint)descriptor.indexCount)*1099511628211UL;
                    hash=(hash^(uint)descriptor.baseVertex)*1099511628211UL;hash=(hash^(uint)descriptor.topology)*1099511628211UL;
                }
                using(var data=Mesh.AcquireReadOnlyMeshData(mesh))
                {
                    for(int stream=0;stream<data[0].vertexBufferCount;stream++)Hash(data[0].GetVertexData<byte>(stream),ref hash);
                    Hash(data[0].GetIndexData<byte>(),ref hash);
                }
                return hash;
            }
        }
        static void Hash(NativeArray<byte> bytes,ref ulong hash)
        {unchecked{for(int i=0;i<bytes.Length;i++){hash^=bytes[i];hash*=1099511628211UL;}}}
        public bool TryProject(Vector2 localXZ,out Hit hit)
        {
            hit=default;if(!Finite(localXZ.x)||!Finite(localXZ.y))return false;
            var key=new Vector2Int(Mathf.FloorToInt(localXZ.x/binSize),Mathf.FloorToInt(localXZ.y/binSize));
            if(!buckets.TryGetValue(key,out var chunksAtPoint))return false;
            bool found=false;float top=float.NegativeInfinity;
            foreach(var indexedChunk in chunksAtPoint)
            {
                if(!indexedChunk.buckets.TryGetValue(key,out var list))continue;
                foreach(int index in list)
                {
                    var triangle=indexedChunk.triangles[index];var box=triangle.bounds;
                    if(localXZ.x<box.xMin||localXZ.x>box.xMax||localXZ.y<box.yMin||localXZ.y>box.yMax)continue;
                    var chunk=triangle.chunk;int a=triangle.a,b=triangle.b,c=triangle.c;
                    if(!Barycentric(localXZ,chunk.vertices[a],chunk.vertices[b],chunk.vertices[c],out var w))continue;
                    float y=chunk.vertices[a].y*w.x+chunk.vertices[b].y*w.y+chunk.vertices[c].y*w.z;
                    if(y<=top)continue;
                    Vector4 color0=(Vector4)chunk.colors[a]*w.x+(Vector4)chunk.colors[b]*w.y+(Vector4)chunk.colors[c]*w.z;
                    Vector4 color1=chunk.color1[a]*w.x+chunk.color1[b]*w.y+chunk.color1[c]*w.z;
                    Vector4 blend=chunk.blend[a]*w.x+chunk.blend[b]*w.y+chunk.blend[c]*w.z;
                    int slot=TerrainScatterSurfaceClassification.MaterialSlot(terrain,localXZ,color0,color1,chunk.blend[a],blend,chunk.masks[a]);
                    // A void topmost floor is a hole; it must not uncover some unrelated lower floor.
                    top=y;found=slot>=0&&slot<15;
                    hit=new Hit{Position=new Vector3(localXZ.x,y,localXZ.y),Normal=triangle.normal,Barycentric=w,MaterialSlot=slot,TriangleIndex=triangle.index,ChunkCoordinate=chunk.coordinate};
                }
            }
            return found;
        }
        static bool Barycentric(Vector2 p,Vector3 a,Vector3 b,Vector3 c,out Vector3 w)
        {
            double denominator=((double)b.z-c.z)*(a.x-c.x)+((double)c.x-b.x)*(a.z-c.z);
            if(Math.Abs(denominator)<1e-12){w=default;return false;}
            double u=(((double)b.z-c.z)*(p.x-c.x)+((double)c.x-b.x)*(p.y-c.z))/denominator;
            double v=(((double)c.z-a.z)*(p.x-c.x)+((double)a.x-c.x)*(p.y-c.z))/denominator;
            double q=1-u-v;w=new Vector3((float)u,(float)v,(float)q);
            return u>=-1e-7&&v>=-1e-7&&q>=-1e-7;
        }
        static bool Finite(Vector3 p)=>Finite(p.x)&&Finite(p.y)&&Finite(p.z);
        static bool Finite(float f)=>!float.IsNaN(f)&&!float.IsInfinity(f);
    }
}
