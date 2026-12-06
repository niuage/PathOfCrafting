using System;
using System.Collections.Generic;
using UnityEngine;

namespace TerrainAuthoring
{
    [Serializable]
    public sealed class TerrainPlantType
    {
        [HideInInspector] public string id = Guid.NewGuid().ToString("N");
        public string name = "New plant";
        public bool enabled = true;
        public Texture2D texture;
        public Color tint = Color.white;
        public bool useTextureColor = true;
        public Vector2 size = Vector2.one;
        public float groundOffset;
    }

    [Serializable]
    public struct TerrainPlantPlacement
    {
        public string typeId;
        public Vector2 position;
        public float scale;
        public int seed;
    }

    [Serializable]
    public sealed class TerrainPlantChunk
    {
        public Vector2Int coordinate;
        public List<TerrainPlantPlacement> placements = new List<TerrainPlantPlacement>();
        [NonSerialized] public uint revision;
    }

    /// <summary>Authored sprite plants. Placement is independent of terrain grass eligibility and density.</summary>
    [ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(MeshTerrain))]
    [AddComponentMenu("Terrain Authoring/Painted Plants")]
    public sealed partial class TerrainPlants : MonoBehaviour
    {
        public const int MaxTypes = 32;
        public List<TerrainPlantType> types = new List<TerrainPlantType>();
        [HideInInspector] public List<TerrainPlantChunk> chunks = new List<TerrainPlantChunk>();
        [NonSerialized] public uint revision;
        [NonSerialized] HashSet<(string, int, int)> occupied;
        public int PlacementCount
        {
            get { int count = 0; foreach (var chunk in chunks) count += chunk.placements.Count; return count; }
        }
        public TerrainPlantType FindType(string id) => types.Find(type => type != null && type.id == id);
        public void Invalidate() { revision++; occupied = null; renderDirty = true; }
        void OnValidate() { Invalidate(); }
        internal HashSet<(string, int, int)> Occupied
        {
            get
            {
                if (occupied == null)
                {
                    occupied = new HashSet<(string, int, int)>();
                    foreach (var chunk in chunks) foreach (var plant in chunk.placements)
                        occupied.Add((plant.typeId, Mathf.FloorToInt(plant.position.x * 2), Mathf.FloorToInt(plant.position.y * 2)));
                }
                return occupied;
            }
        }
        internal void Added() { revision++; }
        internal static uint Hash(uint value)
        {
            value ^= value >> 16; value = unchecked(value * 0x7feb352du);
            value ^= value >> 15; value = unchecked(value * 0x846ca68bu); return value ^ (value >> 16);
        }
        internal static uint TypeSeed(string id)
        {
            uint value = 2166136261;
            foreach (char c in id) value = unchecked((value ^ c) * 16777619);
            return value;
        }
        internal static float Random(uint seed) => (Hash(seed) & 0xffffff) / 16777216f;
    }

    /// <summary>Terrain-local floor projection using the same topology and materials as terrain generation.</summary>
    public sealed class TerrainPlantSurface
    {
        readonly MeshTerrain terrain;
        readonly Dictionary<(Vector2Int, int), (TerrainCell cell, TerrainMaterialAssignment materials)> cells =
            new Dictionary<(Vector2Int, int), (TerrainCell, TerrainMaterialAssignment)>();
        public TerrainPlantSurface(MeshTerrain terrain) { this.terrain = terrain; }
        public bool TryProject(Vector2 position, out Vector3 root, out Vector3 normal)
        {
            root = normal = default;
            int gx = Mathf.FloorToInt(position.x / terrain.cellSize.x), gz = Mathf.FloorToInt(position.y / terrain.cellSize.y);
            var coordinate = new Vector2Int(Mathf.FloorToInt((float)gx / terrain.Stride.x), Mathf.FloorToInt((float)gz / terrain.Stride.y));
            var chunk = terrain.Find(coordinate); if (chunk == null) return false;
            int x = gx - coordinate.x * terrain.Stride.x, z = gz - coordinate.y * terrain.Stride.y;
            var key = (coordinate, z * terrain.samplesX + x);
            if (!cells.TryGetValue(key, out var entry))
            {
                entry = (TerrainGrass.Cell(terrain, chunk, x, z), new TerrainMaterialAssignment(terrain, chunk, x, z));
                cells.Add(key, entry);
            }
            float px = position.x / terrain.cellSize.x - gx, pz = position.y / terrain.cellSize.y - gz;
            bool found = false; float highest = float.NegativeInfinity;
            var cell = entry.cell;
            for (int k = 0; k < cell.points.Count; k += 3)
            {
                if (!cell.floors[k]) continue;
                var a = cell.points[k]; var b = cell.points[k + 1]; var c = cell.points[k + 2];
                if (!TerrainGrass.Barycentric(px, pz, a, b, c, out var w)) continue;
                float height = a.y * w.x + b.y * w.y + c.y * w.z;
                if (height <= highest) continue;
                Vector4 first = Vector4.zero, second = Vector4.zero, blend = Vector4.zero, flatBlend = Vector4.zero, flatMasks = Vector4.zero;
                for (int j = 0; j < 3; j++)
                {
                    entry.materials.Evaluate(cell.points[k + j], cell.edges[k + j], true, out var f, out var s, out _, out var b0);
                    first += f * w[j]; second += s * w[j]; blend += b0 * w[j];
                    // Terrain generation copies the first vertex's material mask to the whole triangle.
                    if (j == 0) { flatBlend = b0; flatMasks.z = TerrainMaterialAssignment.Decode(f, s); }
                }
                int slot = TerrainScatterSurfaceClassification.MaterialSlot(terrain, position, first, second, flatBlend, blend, flatMasks);
                if (slot == 15) continue;
                var n = Vector3.Cross(Vector3.Scale(c - a, new Vector3(terrain.cellSize.x, 1, terrain.cellSize.y)),
                    Vector3.Scale(b - a, new Vector3(terrain.cellSize.x, 1, terrain.cellSize.y))).normalized;
                if (!TerrainGrass.Visible(terrain, chunk, n)) continue;
                highest = height; normal = n; root = new Vector3(position.x, height, position.y); found = true;
            }
            return found;
        }
    }
}
