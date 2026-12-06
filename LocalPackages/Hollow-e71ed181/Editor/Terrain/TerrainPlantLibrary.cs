using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace TerrainAuthoring.Editor
{
    /// <summary>Included tintable meadow silhouettes, resolved by GUID so package relocation is safe.</summary>
    public static class TerrainPlantLibrary
    {
        readonly struct Preset
        {
            internal readonly string guid, name;
            internal readonly Color tint;
            internal readonly Vector2 size;
            internal readonly float bottomPadding;
            internal Preset(string guid, string name, Color tint, Vector2 size, float bottomPadding)
            { this.guid = guid; this.name = name; this.tint = tint; this.size = size; this.bottomPadding = bottomPadding; }
        }
        static readonly Preset[] meadow =
        {
            new Preset("9e4bda45aca56554dae02a438c2fb5ae", "Three Leaf Sprig", new Color32(155, 177, 90, 255), new Vector2(.8f, .85f), .1895f),
            new Preset("5f529d575fd38e5488b674f71fa5949e", "Meadow Leaf Sprig", new Color32(185, 197, 120, 255), new Vector2(.55f, 1), .1484f),
            new Preset("f849316985767cc41b9e38c0e5fcb671", "Pale Seed Sprig", new Color32(224, 228, 153, 255), new Vector2(.5f, .9f), .1129f),
            new Preset("a118ae8530296404bac07c01801a92aa", "Violet Petal Cluster", new Color32(166, 113, 200, 255), new Vector2(.9f, .85f), .1751f),
            new Preset("57f3b16e91313eb4f834334fbdbcf285", "Tiny Daisies", new Color32(244, 235, 194, 255), new Vector2(.8f, .95f), .1353f),
            new Preset("edd6d7a6b099f684082cbf8883b4ce14", "Bellflower Sprig", new Color32(145, 142, 202, 255), new Vector2(.55f, 1.05f), .1992f),
            new Preset("c66b5dc63c2599446b54829cce96d600", "Clover Tuft", new Color32(125, 159, 84, 255), new Vector2(.85f, .65f), .1602f),
            new Preset("fd23a711d0b1c874494a75ac364461e1", "Tiny Star Flowers", new Color32(225, 186, 210, 255), new Vector2(.85f, .95f), .2594f)
        };
        static List<(Preset preset, Texture2D texture)> Missing(TerrainPlants plants)
        {
            var missing = new List<(Preset, Texture2D)>();
            foreach (var preset in meadow)
            {
                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GUIDToAssetPath(preset.guid));
                if (!texture) throw new InvalidOperationException("The included meadow texture '" + preset.name + "' is missing. Reimport the terrain package to restore it.");
                if (!plants.types.Any(type => type != null && type.texture == texture)) missing.Add((preset, texture));
            }
            return missing;
        }
        public static int MissingCount(TerrainPlants plants) => Missing(plants).Count;
        public static int AddMeadowSet(TerrainPlants plants)
        {
            if (!plants || EditorUtility.IsPersistent(plants) || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Select an editable terrain in Edit Mode to add meadow plants.");
            var missing = Missing(plants);
            if (plants.types.Count + missing.Count > TerrainPlants.MaxTypes)
                throw new InvalidOperationException($"The meadow set needs {missing.Count} free plant slots. Remove unused types before adding it.");
            if (missing.Count == 0) return 0;
            Undo.RecordObject(plants, "Add Meadow Sprite Set");
            foreach (var item in missing)
            {
                var preset = item.preset;
                plants.types.Add(new TerrainPlantType { name = preset.name, texture = item.texture, tint = preset.tint,
                    useTextureColor = false, size = preset.size, groundOffset = -preset.bottomPadding * preset.size.y });
            }
            plants.Invalidate(); TerrainPlantBrush.Dirty(plants);
            return missing.Count;
        }
    }
}
