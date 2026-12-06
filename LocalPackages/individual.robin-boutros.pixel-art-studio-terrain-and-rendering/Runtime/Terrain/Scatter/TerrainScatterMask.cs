using System;
using System.Collections.Generic;
using UnityEngine;

namespace TerrainAuthoring
{
    /// <summary>Versioned sparse density samples independent of terrain resolution. No scene or asset writes.</summary>
    [Serializable]
    public sealed class TerrainScatterMask : ISerializationCallbackReceiver
    {
        public const int FormatVersion = 1, TileSize = 16;
        public const float Spacing = .5f;
        [Serializable] public sealed class Tile
        {
            public Vector2Int Coordinate;
            public byte[] Samples = new byte[TileSize*TileSize];
        }
        [SerializeField] int version = FormatVersion;
        [SerializeField] List<Tile> tiles = new List<Tile>();
        [NonSerialized] Dictionary<Vector2Int,Tile> lookup;
        [NonSerialized] int indexedCount = -1;
        public int Version => version;
        public void OnBeforeSerialize() { }
        public void OnAfterDeserialize() { lookup=null;indexedCount=-1; }
        public IReadOnlyList<Tile> Tiles => tiles;
        void Index()
        {
            if (lookup != null && indexedCount == tiles.Count) return;
            lookup = new Dictionary<Vector2Int,Tile>();
            foreach (var tile in tiles) if(tile != null) lookup[tile.Coordinate] = tile;
            indexedCount = tiles.Count;
        }
        static int FloorDiv(int n) => n/TileSize-(n%TileSize<0?1:0);
        byte Get(int x,int z)
        {
            Index();int tx=FloorDiv(x),tz=FloorDiv(z);
            if (!lookup.TryGetValue(new Vector2Int(tx,tz),out var tile) || tile.Samples == null || tile.Samples.Length != TileSize*TileSize) return 0;
            return tile.Samples[(z-tz*TileSize)*TileSize+x-tx*TileSize];
        }
        void Set(int x,int z,byte value)
        {
            Index();int tx=FloorDiv(x),tz=FloorDiv(z);var key=new Vector2Int(tx,tz);
            if(!lookup.TryGetValue(key,out var tile))
            {
                if(value==0)return;
                tile=new Tile{Coordinate=key};tiles.Add(tile);lookup.Add(key,tile);indexedCount=tiles.Count;
            }
            if(tile.Samples==null||tile.Samples.Length!=TileSize*TileSize)tile.Samples=new byte[TileSize*TileSize];
            tile.Samples[(z-tz*TileSize)*TileSize+x-tx*TileSize]=value;
        }
        public float Sample(Vector2 point)
        {
            double sx=(double)point.x/Spacing,sz=(double)point.y/Spacing;
            if(!Finite(point.x)||!Finite(point.y)||Math.Abs(sx)>int.MaxValue-1024d||Math.Abs(sz)>int.MaxValue-1024d)return 0;
            float x=point.x/Spacing,z=point.y/Spacing;int ix=Mathf.FloorToInt(x),iz=Mathf.FloorToInt(z);
            return Mathf.Lerp(Mathf.Lerp(Get(ix,iz),Get(ix+1,iz),x-ix),Mathf.Lerp(Get(ix,iz+1),Get(ix+1,iz+1),x-ix),z-iz)/255f;
        }
        public void Paint(Vector2 center,float radius,float strength,float falloff,bool erase)
        {
            if(!Finite(center.x)||!Finite(center.y)||!Finite(radius)||!Finite(strength)||!Finite(falloff)||radius<=0||strength<=0)return;
            // Refuse accidental enormous allocations; normal authoring uses short, distance-resampled dabs.
            if((Math.Abs((double)center.x)+radius)/Spacing>int.MaxValue-1024d||(Math.Abs((double)center.y)+radius)/Spacing>int.MaxValue-1024d)
                throw new ArgumentOutOfRangeException(nameof(center),"Brush coordinates exceed the mask grid range. Move closer to the terrain origin.");
            double side=Math.Ceiling((double)radius*2/Spacing)+3;
            if(side*side>4000000)throw new ArgumentOutOfRangeException(nameof(radius),"Brush dab exceeds four million mask samples. Reduce the radius.");
            int x0=Mathf.FloorToInt((center.x-radius)/Spacing),x1=Mathf.CeilToInt((center.x+radius)/Spacing);
            int z0=Mathf.FloorToInt((center.y-radius)/Spacing),z1=Mathf.CeilToInt((center.y+radius)/Spacing);
            float inner=radius*(1-Mathf.Clamp01(falloff));
            for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++)
            {
                float distance=Vector2.Distance(new Vector2(x*Spacing,z*Spacing),center);if(distance>radius)continue;
                float influence=distance<=inner?1:1-Mathf.SmoothStep(0,1,(distance-inner)/Mathf.Max(.00001f,radius-inner));
                float next=Get(x,z)/255f+(erase?-1:1)*Mathf.Clamp01(strength)*influence;
                Set(x,z,(byte)Mathf.RoundToInt(Mathf.Clamp01(next)*255));
            }
            if(erase)Prune();
        }
        void Prune()
        {
            tiles.RemoveAll(t=>t==null||t.Samples==null||Array.TrueForAll(t.Samples,b=>b==0));indexedCount=-1;
        }
        public bool TryGetBounds(out Rect bounds)
        {
            int minX=int.MaxValue,minZ=int.MaxValue,maxX=int.MinValue,maxZ=int.MinValue;
            foreach(var tile in tiles)
            {
                if(tile==null||tile.Samples==null||tile.Samples.Length!=TileSize*TileSize)continue;
                for(int i=0;i<tile.Samples.Length;i++)if(tile.Samples[i]>0)
                {int x=tile.Coordinate.x*TileSize+i%TileSize,z=tile.Coordinate.y*TileSize+i/TileSize;minX=Math.Min(minX,x);maxX=Math.Max(maxX,x);minZ=Math.Min(minZ,z);maxZ=Math.Max(maxZ,z);}
            }
            bounds=minX==int.MaxValue?default:Rect.MinMaxRect((minX-1)*Spacing,(minZ-1)*Spacing,(maxX+1)*Spacing,(maxZ+1)*Spacing);
            return minX!=int.MaxValue;
        }
        public TerrainScatterMask Clone()
        {
            var clone=new TerrainScatterMask{version=version};
            foreach(var tile in tiles)if(tile!=null)clone.tiles.Add(new Tile{Coordinate=tile.Coordinate,Samples=tile.Samples==null?null:(byte[])tile.Samples.Clone()});
            return clone;
        }
        static bool Finite(float f)=>!float.IsNaN(f)&&!float.IsInfinity(f);
    }
}
