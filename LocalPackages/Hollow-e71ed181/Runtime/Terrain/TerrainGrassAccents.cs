using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace TerrainAuthoring
{
    [Serializable]
    public sealed class TerrainGrassAccent
    {
        public string name = "Accent";
        public bool enabled = true;
        [Tooltip("Alpha mask for this accent. Source textures do not need Read/Write enabled.")]
        public Texture2D texture;
        [ColorUsage(false)] public Color tint = Color.white;
        [Tooltip("Multiply the sprite's RGB by Tint. Off matches the original terrain's tinted alpha masks.")]
        public bool useTextureColor;
        [Range(0, 1), Tooltip("Fraction of eligible grass blades replaced by this type. 0.01 means 1%. Totals above 100% are normalized.")]
        public float frequency = .01f;
        [Min(.01f), Tooltip("Size relative to the terrain's Grass Size.")]
        public float scale = 1;
        [Tooltip("Vertical offset as a fraction of this accent's scaled height. 0.5 matches the original accents.")]
        public float heightOffset = .5f;
        [Range(0, .3f)] public float brightnessVariation;
    }

    [Serializable]
    public sealed class TerrainGrassAccents
    {
        public const int MaxTypes = 32;
        public bool enabled;
        public int seed;
        [Tooltip("Sprites are point-resized to this square resolution. Higher values use more texture memory.")]
        public int textureResolution = 128;
        [Tooltip("Also apply the terrain's Color Variation layers to accent tints.")]
        public bool affectColorVariation;
        public List<TerrainGrassAccent> types = new List<TerrainGrassAccent>();
    }

    // Render-only replacement: the authored/baked grass payload and instance count stay intact.
    // Pack the selected type above the existing Forced bit in _InstanceStyle.w.
    internal sealed class TerrainGrassAccentCache : IDisposable
    {
        struct Entry
        {
            public Texture2D texture;
            public Color tint;
            public float cumulative, variation;
        }
        readonly List<Entry> entries = new List<Entry>();
        public readonly Vector4[] geometry = new Vector4[TerrainGrassAccents.MaxTypes];
        public Texture2DArray Sprites { get; private set; }
        public int Count => entries.Count;
        public float BoundsMultiplier { get; private set; } = 1;
        public string Error { get; private set; }
        ulong settingsStamp, textureStamp;
        uint seed;
        bool initialized;
        static ulong Add(ulong hash, int value) => unchecked((hash ^ (uint)value) * 1099511628211ul);
        static ulong Add(ulong hash, float value) => Add(hash, value.GetHashCode());
        static uint Hash(uint value)
        {
            value ^= value >> 16; value = unchecked(value * 0x7feb352du);
            value ^= value >> 15; value = unchecked(value * 0x846ca68bu); return value ^ (value >> 16);
        }
        public static float Random(Vector2Int chunk, int index, uint seed)
            => (Hash(unchecked((uint)chunk.x * 73856093u ^ (uint)chunk.y * 19349663u ^ (uint)index * 83492791u ^ seed)) & 0xffffff) / 16777216f;
        public int Select(Vector2Int chunk, int index)
        {
            if (entries.Count == 0) return -1;
            float sample = Random(chunk, index, seed);
            int low = 0, high = entries.Count;
            while (low < high)
            { int mid = (low + high) / 2; if (sample < entries[mid].cumulative) high = mid; else low = mid + 1; }
            return low < entries.Count ? low : -1;
        }
        public Color Tint(int type, Vector2Int chunk, int index)
        {
            var entry = entries[type];
            if (entry.variation <= 0) return entry.tint;
            float brightness = Mathf.Lerp(1 - entry.variation, 1 + entry.variation, Random(chunk, index, seed ^ 0xa511e9b3u));
            return entry.tint * brightness;
        }
        public bool Update(TerrainGrassAccents settings, int terrainSeed)
        {
            bool enabled = settings != null && settings.enabled && settings.types != null;
            int size = Mathf.Clamp(Mathf.NextPowerOfTwo(settings != null ? Mathf.Clamp(settings.textureResolution, 16, 512) : 128), 16, 512);
            ulong stamp = Add(14695981039346656037ul, enabled ? 1 : 0), images = Add(14695981039346656037ul, size);
            if (enabled)
            {
                stamp = Add(Add(stamp, terrainSeed), settings.seed);
                for (int i = 0; i < Mathf.Min(settings.types.Count, TerrainGrassAccents.MaxTypes); i++)
                {
                    var type = settings.types[i];
                    if (type == null || !type.enabled || !type.texture || type.frequency <= 0) continue;
                    images = Add(Add(Add(images, type.texture.GetEntityId().GetHashCode()), unchecked((int)type.texture.updateCount)), type.texture.width ^ type.texture.height << 16);
                    stamp = Add(Add(Add(Add(Add(stamp, type.frequency), type.scale), type.heightOffset), type.brightnessVariation), type.useTextureColor ? 1 : 0);
                    stamp = Add(Add(Add(Add(stamp, type.tint.r), type.tint.g), type.tint.b), type.tint.a);
                }
            }
            stamp = Add(Add(stamp, unchecked((int)images)), unchecked((int)(images >> 32)));
            if (initialized && stamp == settingsStamp) return false;
            initialized = true; settingsStamp = stamp;
            entries.Clear(); Array.Clear(geometry, 0, geometry.Length); BoundsMultiplier = 1; Error = null;
            seed = unchecked((uint)(terrainSeed ^ (settings != null ? settings.seed : 0)));
            float total = 0;
            if (enabled) for (int i = 0; i < Mathf.Min(settings.types.Count, TerrainGrassAccents.MaxTypes); i++)
            {
                var type = settings.types[i];
                if (type == null || !type.enabled || !type.texture || type.frequency <= 0) continue;
                total += Mathf.Clamp01(type.frequency);
                geometry[entries.Count] = new Vector4(Mathf.Max(.01f, type.scale), type.heightOffset, type.useTextureColor ? 1 : 0, 0);
                BoundsMultiplier = Mathf.Max(BoundsMultiplier, Mathf.Max(.01f, type.scale) * (1 + Mathf.Abs(type.heightOffset)));
                entries.Add(new Entry { texture = type.texture, tint = type.tint.linear, cumulative = total, variation = Mathf.Clamp(type.brightnessVariation, 0, .3f) });
            }
            if (total > 1) for (int i = 0; i < entries.Count; i++) { var entry = entries[i]; entry.cumulative /= total; entries[i] = entry; }
            if (entries.Count == 0) { ReleaseSprites(); textureStamp = images; return true; }
            if (Sprites && textureStamp == images) return true;
            ReleaseSprites(); textureStamp = images;
            try { BuildSprites(size); }
            catch (Exception error)
            {
                ReleaseSprites(); entries.Clear(); BoundsMultiplier = 1;
                Error = "Decorative accents could not build their sprite array. Regular grass is shown. " + error.Message;
                Debug.LogWarning(Error);
            }
            return true;
        }
        void BuildSprites(int size)
        {
            if (!SystemInfo.supports2DArrayTextures) throw new NotSupportedException("This device does not support texture arrays.");
            var previous = RenderTexture.active;
            var target = RenderTexture.GetTemporary(new RenderTextureDescriptor(size, size) { graphicsFormat = GraphicsFormat.R8G8B8A8_SRGB, depthBufferBits = 0, msaaSamples = 1 });
            Texture2D readback = null;
            try
            {
                Sprites = new Texture2DArray(size, size, entries.Count, TextureFormat.RGBA32, false, false)
                    { name = "Terrain decorative accents", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
                var required = CopyTextureSupport.RTToTexture | CopyTextureSupport.DifferentTypes;
                bool copy = (SystemInfo.copyTextureSupport & required) == required;
                if (copy) Sprites.Apply(false, true);
                else readback = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
                for (int i = 0; i < entries.Count; i++)
                {
                    var source = entries[i].texture; var filter = source.filterMode;
                    try { source.filterMode = FilterMode.Point; Graphics.Blit(source, target); }
                    finally { source.filterMode = filter; }
                    if (copy) Graphics.CopyTexture(target, 0, 0, Sprites, i, 0);
                    else
                    {
                        RenderTexture.active = target; readback.ReadPixels(new Rect(0, 0, size, size), 0, 0); readback.Apply();
                        Sprites.SetPixels32(readback.GetPixels32(), i);
                    }
                }
                if (!copy) Sprites.Apply(false, true);
            }
            finally { RenderTexture.active = previous; RenderTexture.ReleaseTemporary(target); Destroy(readback); }
        }
        static void Destroy(UnityEngine.Object value)
        { if (!value) return; if (Application.isPlaying) UnityEngine.Object.Destroy(value); else UnityEngine.Object.DestroyImmediate(value); }
        void ReleaseSprites() { Destroy(Sprites); Sprites = null; }
        public void Dispose() { ReleaseSprites(); entries.Clear(); initialized = false; }
    }
}
