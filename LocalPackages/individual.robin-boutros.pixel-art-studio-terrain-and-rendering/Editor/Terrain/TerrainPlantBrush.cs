using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace TerrainAuthoring.Editor
{
    public static class TerrainPlantBrush
    {
        static bool Inside(Vector2 delta, TerrainBrushSettings settings)
            => settings.square ? Mathf.Max(Mathf.Abs(delta.x), Mathf.Abs(delta.y)) <= settings.radius : delta.sqrMagnitude <= settings.radius * settings.radius;

        public static int Apply(TerrainPlants plants, Vector3 point, TerrainBrushSettings settings, bool erase)
        {
            if (!plants || !plants.enabled) return 0;
            var terrain = plants.GetComponent<MeshTerrain>(); var center = new Vector2(point.x, point.z);
            int changed = 0;
            if (erase)
            {
                foreach (var chunk in plants.chunks)
                    changed += chunk.placements.RemoveAll(p => Inside(p.position - center, settings));
                if (changed > 0) { plants.chunks.RemoveAll(c => c.placements.Count == 0); plants.Invalidate(); }
            }
            else
            {
                var type = plants.FindType(settings.plantType);
                if (type == null || !type.enabled || !type.texture) return 0;
                var surface = new TerrainPlantSurface(terrain); var occupied = plants.Occupied;
                uint typeSeed = TerrainPlants.TypeSeed(type.id);
                int x0 = Mathf.FloorToInt((center.x - settings.radius) * 2), x1 = Mathf.FloorToInt((center.x + settings.radius) * 2);
                int z0 = Mathf.FloorToInt((center.y - settings.radius) * 2), z1 = Mathf.FloorToInt((center.y + settings.radius) * 2);
                using (terrain.UseChunkLookup()) for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++)
                {
                    var key = (type.id, x, z); if (occupied.Contains(key)) continue;
                    uint seed = TerrainPlants.Hash(unchecked((uint)x * 73856093u ^ (uint)z * 19349663u ^ typeSeed));
                    var position = new Vector2((x + .3f + .4f * TerrainPlants.Random(seed)) * .5f,
                        (z + .3f + .4f * TerrainPlants.Random(seed ^ 0x7139u)) * .5f);
                    var delta = position - center; if (!Inside(delta, settings)) continue;
                    float influence = TerrainBrush.RawInfluence(delta.x, delta.y, settings);
                    if (TerrainPlants.Random(seed ^ 0xa511e9b3u) >= Mathf.Clamp01(settings.plantDensity / 4) * Mathf.Clamp01(influence)) continue;
                    if (!surface.TryProject(position, out _, out _)) continue;
                    var coordinate = TerrainSceneTool.ChunkAt(terrain, new Vector3(position.x, 0, position.y));
                    var chunk = plants.chunks.Find(c => c.coordinate == coordinate);
                    if (chunk == null) { chunk = new TerrainPlantChunk { coordinate = coordinate }; plants.chunks.Add(chunk); }
                    chunk.placements.Add(new TerrainPlantPlacement { typeId = type.id, position = position, seed = (int)(seed & 0xffffff),
                        scale = 1 + (TerrainPlants.Random(seed ^ 0x9e3779b9u) * 2 - 1) * Mathf.Clamp01(settings.plantSizeVariation) });
                    chunk.revision++;
                    occupied.Add(key); changed++;
                }
                if (changed > 0) plants.Added();
            }
            if (changed > 0) Dirty(plants);
            return changed;
        }
        internal static void Dirty(TerrainPlants plants)
        {
            EditorUtility.SetDirty(plants); PrefabUtility.RecordPrefabInstancePropertyModifications(plants);
            if (plants.gameObject.scene.IsValid()) EditorSceneManager.MarkSceneDirty(plants.gameObject.scene);
        }
    }
}
