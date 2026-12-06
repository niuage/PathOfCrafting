using System;
using System.Collections.Generic;
using UnityEngine;
namespace TerrainAuthoring
{
    [CreateAssetMenu(menuName="Terrain Authoring/Quick Paint")]
    public sealed class TerrainQuickPaint : ScriptableObject
    {
        [Range(0,15)] public int ground;
        [Range(0,15)] public int wall = 5;
        public GrassRule grass;
        [Tooltip("Show this preset in every terrain palette’s Quick Paint list.")]
        public bool globalPreset;
    }
}
