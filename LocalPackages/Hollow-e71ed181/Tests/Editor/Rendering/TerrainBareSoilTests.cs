using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TerrainAuthoring.Tests
{
    public sealed class TerrainBareSoilTests
    {
        [TestCase(TerrainBlend.SmoothedTriangles)]
        [TestCase(TerrainBlend.HardSquares)]
        [TestCase(TerrainBlend.HardTriangles)]
        [TestCase(TerrainBlend.CrispPatches)]
        public void AtlasFollowsAuthoredGrassRules(TerrainBlend blend)
        {
            const int slot = 14;
            var terrain = new GameObject("Bare soil test").AddComponent<MeshTerrain>();
            var palette = ScriptableObject.CreateInstance<TerrainPalette>();
            var texture = new Texture2DArray(1, 1, 15, TextureFormat.RGBA32, false);
            var material = new Material(Shader.Find("Terrain Authoring/Terrain"));
            bool asyncCompilation = ShaderUtil.allowAsyncCompilation;
            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                texture.SetPixels(new[] { new Color(1, 0, 1) }, slot);
                texture.Apply();
                material.SetTexture("_TerrainTextures", texture);
                palette.terrainMaterial = material;
                palette.slots[slot].tint = new Color(1, 1, 0);
                palette.slots[slot].grass = true;
                terrain.palette = palette;
                terrain.blendMode = blend;
                terrain.cellSize = Vector2.one;
                terrain.samplesX = terrain.samplesZ = 3;
                var source = terrain.AddChunk(Vector2Int.zero);
                Array.Fill(source.ground, (byte)slot);
                source.grass[1] = GrassRule.Disabled;
                source.grass[terrain.samplesX] = GrassRule.Forced;
                terrain.RebuildAll();
                var chunk = terrain.Cache.chunks[0];

                void Check(bool automaticTint, bool forcedTint)
                {
                    using var atlas = TerrainAtlasGpu.Bake(terrain, chunk, 8);
                    var positions = atlas.mesh.vertices;
                    var indices = atlas.mesh.triangles;
                    var uv = atlas.mesh.uv;
                    for (int i = 0; i < indices.Length; i += 3)
                    {
                        int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                        Vector3 center = (positions[a] + positions[b] + positions[c]) / 3;
                        var rule = source.grass[Mathf.FloorToInt(center.z) * terrain.samplesX + Mathf.FloorToInt(center.x)];
                        bool tintOnly = rule == GrassRule.Forced ? forcedTint : rule == GrassRule.Automatic && automaticTint;
                        Vector2 sample = (uv[a] + uv[b] + uv[c]) / 3;
                        Color pixel = atlas.texture.GetPixelBilinear(sample.x, sample.y);
                        Assert.That(pixel.r, Is.GreaterThan(.95f), rule.ToString());
                        Assert.That(pixel.g, Is.EqualTo(tintOnly ? 1f : 0f).Within(.02f), rule.ToString());
                        Assert.That(pixel.b, Is.LessThan(.02f), "The painted yellow tint must still apply.");
                        Assert.That(pixel.a, Is.GreaterThan(.95f));
                    }
                }

                Check(false, false); // Legacy default
                terrain.showGroundTextureOnlyOnBareSoil = true;
                Check(true, true);
                terrain.appearance.grassBaseColors[slot] = false;
                Check(true, true);
                terrain.appearance.grassTextures[slot] = false;
                Check(false, true);
                terrain.grassEnabled = false;
                Check(false, false);
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = asyncCompilation;
                Object.DestroyImmediate(terrain.gameObject);
                Object.DestroyImmediate(material);
                Object.DestroyImmediate(texture);
                Object.DestroyImmediate(palette);
            }
        }
    }
}
