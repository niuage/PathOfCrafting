using System;
using System.Collections.Generic;
using UnityEngine;
namespace TerrainAuthoring
{
    [CreateAssetMenu(menuName="Terrain Authoring/Palette")]
    public sealed class TerrainPalette : ScriptableObject
    {
        public TerrainTextureSlot[] slots = CreateSlots();
        [Tooltip("Sprite used by grass styles without a per-slot override. Included in portable palette exports.")]
        public Texture2D defaultGrassSprite;
        [Range(32,1024), Tooltip("Baked width and height of each palette texture. Larger source images are resampled to this resolution. Increase it to retain fine detail.")] public int resolution = 128;
        [HideInInspector] public Texture2DArray albedoArray, grassArray;
        [HideInInspector] public Material terrainMaterial, grassMaterial;
        [HideInInspector] public TerrainTextureReadback[] grassColorImages=new TerrainTextureReadback[15];
        [HideInInspector] public int revision;
        [HideInInspector] public string buildInputHash;
        public List<TerrainQuickPaint> quickPaints = new List<TerrainQuickPaint>();
        static TerrainTextureSlot[] CreateSlots()
        {
            var result = new TerrainTextureSlot[15];
            for (int i=0; i<15; i++) result[i] = new TerrainTextureSlot { name = "Surface " + (i+1), grass = i<6 };
            return result;
        }
    }
}
