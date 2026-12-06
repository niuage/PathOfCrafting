using System;
using System.Collections.Generic;
using UnityEngine;

namespace TerrainAuthoring
{
    [CreateAssetMenu(menuName="Terrain Authoring/Scatter Profile", fileName="Scatter Profile")]
    public sealed class TerrainScatterProfile : ScriptableObject
    {
        [Min(0), Tooltip("Attempted candidates per square terrain-local unit. Filtering and spacing reduce the achieved count.")]
        public float Density = .1f;
        public List<TerrainScatterEntry> Entries = new List<TerrainScatterEntry>();
        void OnValidate()
        {
            if(Entries==null)return;
            var ids=new HashSet<string>();
            foreach(var entry in Entries)
                if(entry!=null&&(string.IsNullOrEmpty(entry.Id)||!ids.Add(entry.Id)))
                {entry.Id=Guid.NewGuid().ToString("N");ids.Add(entry.Id);}
        }
    }

    [Serializable]
    public sealed class TerrainScatterEntry
    {
        [HideInInspector] public string Id = Guid.NewGuid().ToString("N");
        public GameObject Prefab;
        public bool Enabled = true;
        [Min(0), Tooltip("Relative candidate frequency; final proportions can change after filtering.")] public float Weight = 1;
        [Min(0), Tooltip("Horizontal clearance radius in terrain-local units, multiplied by uniform scale.")] public float Radius = 1;
        public Vector2 Scale = Vector2.one;
        public Vector2 Yaw = new Vector2(0,360);
        public Vector2 Tilt = Vector2.zero;
        [Range(0,1)] public float Alignment;
        public float GroundOffset;
        public Vector2 Slope = new Vector2(0,45);
        public bool LimitHeight;
        public Vector2 Height;
        [Tooltip("Allowed authored ground material slots (bits 0–14). Void is always excluded.")] public int MaterialSlots = 0x7fff;
        public bool OverrideVerticalBounds;
        public Vector2 VerticalBounds = new Vector2(0,2);
    }
}
