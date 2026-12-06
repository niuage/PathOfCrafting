using System;
using System.Collections.Generic;
using System.Linq;
using TerrainAuthoring;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEditor.SceneManagement;
using UnityEditor.ShortcutManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hollow.Editor
{
    [InitializeOnLoad]
    internal static class HollowTextureComparison
    {
        const string Paints = "Assets/Hollow/Materials/October paints.asset";
        const string PalettePath = "Assets/TerrainAuthoring/Presets/Hollow Dusk.asset";
        const string TextureFolder = "Assets/Hollow/Textures/";
        const string Key = "Hollow.CompareFlatSurfaces";
        const string Menu = "Tools/Hollow/Compare Flat Colors";
        static readonly Dictionary<(MeshRenderer renderer, int index), MaterialPropertyBlock> originalBlocks = new();
        static TerrainPalette palette;
        static Texture2D earth;
        static Texture2DArray flatGround, sourceGround;
        static int revision;
        public static bool Flat => SessionState.GetBool(Key, false);
        public static event Action Changed;

        static HollowTextureComparison()
        {
            MeshTerrain.EditorSurfacePreview += OverrideGround;
            EditorApplication.delayCall += RefreshIfFlat;
            EditorApplication.hierarchyChanged += RefreshModelsIfFlat;
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.EnteredEditMode || state == PlayModeStateChange.EnteredPlayMode)
                    EditorApplication.delayCall += RefreshIfFlat;
            };
            AssemblyReloadEvents.beforeAssemblyReload += () =>
            {
                MeshTerrain.EditorSurfacePreview -= OverrideGround;
                RestoreModels();
                if (flatGround) UnityEngine.Object.DestroyImmediate(flatGround);
            };
        }

        [MenuItem(Menu)]
        [Shortcut("Hollow/Compare Flat Colors", KeyCode.T, ShortcutModifiers.Alt | ShortcutModifiers.Shift)]
        public static void Toggle()
        {
            SessionState.SetBool(Key, !Flat);
            Refresh();
            Changed?.Invoke();
        }

        [MenuItem(Menu, true)]
        static bool ValidateMenu()
        {
            UnityEditor.Menu.SetChecked(Menu, Flat);
            return true;
        }

        static void RefreshIfFlat() { if (Flat) Refresh(); }
        static void RefreshModelsIfFlat() { if (Flat) ApplyModels(); }

        static void Refresh()
        {
            if (Flat) ApplyModels();
            else RestoreModels();
            palette = AssetDatabase.LoadAssetAtPath<TerrainPalette>(PalettePath);
            earth = AssetDatabase.LoadAssetAtPath<Texture2D>(TextureFolder + "Earth.png");
            foreach (var terrain in UnityEngine.Object.FindObjectsByType<MeshTerrain>())
            {
                if (!palette || terrain.palette != palette || !terrain.Cache || EditorSceneManager.IsPreviewSceneObject(terrain)) continue;
                var atlas = terrain.GetComponent<TerrainRuntimeAtlas>();
                if (Application.isPlaying && terrain.runtimeAtlasEnabled && atlas)
                    atlas.Retry();
                else
                    foreach (var view in terrain.GetComponentsInChildren<TerrainChunkView>())
                    {
                        if (view.transform.parent != terrain.transform) continue;
                        var chunk = terrain.Cache.chunks.Find(c => c.coordinate == view.coordinate);
                        if (chunk == null) continue;
                        terrain.ApplySourceRendering(view, chunk);
                        var renderer = view.GetComponent<MeshRenderer>();
                        var block = new MaterialPropertyBlock();
                        renderer.GetPropertyBlock(block);
                        TerrainPathRenderer.Apply(terrain, view.coordinate, block);
                        renderer.SetPropertyBlock(block);
                    }
            }
            if (!Flat && flatGround) UnityEngine.Object.DestroyImmediate(flatGround);
            EditorApplication.QueuePlayerLoopUpdate();
            SceneView.RepaintAll();
        }

        static void ApplyModels()
        {
            var inks = new Dictionary<Material, Color>();
            foreach (var mat in AssetDatabase.LoadAllAssetsAtPath(Paints).OfType<Material>())
            {
                if (!mat.name.StartsWith("Paint_") || mat.name.Length < 12 || !mat.HasProperty("_BaseMap")) continue;
                string map = AssetDatabase.GetAssetPath(mat.GetTexture("_BaseMap"));
                if (map.StartsWith(TextureFolder, StringComparison.Ordinal) &&
                    ColorUtility.TryParseHtmlString("#" + mat.name.Substring(6, 6), out var ink))
                    inks.Add(mat, ink);
            }
            foreach (var renderer in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include))
            {
                if (EditorSceneManager.IsPreviewSceneObject(renderer)) continue;
                var materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    var mat = materials[i];
                    if (!mat || !inks.TryGetValue(mat, out var ink) || originalBlocks.ContainsKey((renderer, i))) continue;
                    var previous = new MaterialPropertyBlock();
                    renderer.GetPropertyBlock(previous, i);
                    originalBlocks.Add((renderer, i), previous.isEmpty ? null : previous);
                    var preview = new MaterialPropertyBlock();
                    if (previous.isEmpty) renderer.GetPropertyBlock(preview);
                    else renderer.GetPropertyBlock(preview, i);
                    preview.SetColor("_BaseColor", ink);
                    preview.SetTexture("_BaseMap", Texture2D.whiteTexture);
                    if (mat.IsKeywordEnabled("_EMISSION")) preview.SetTexture("_EmissionMap", Texture2D.whiteTexture);
                    renderer.SetPropertyBlock(preview, i);
                }
            }
        }

        static void RestoreModels()
        {
            foreach (var (slot, block) in originalBlocks)
                if (slot.renderer && slot.index < slot.renderer.sharedMaterials.Length)
                    slot.renderer.SetPropertyBlock(block, slot.index);
            originalBlocks.Clear();
        }

        static void OverrideGround(MeshTerrain terrain, MaterialPropertyBlock block)
        {
            if (!Flat || !palette || !earth || terrain.palette != palette || !palette.albedoArray) return;
            if (!flatGround || sourceGround != palette.albedoArray || revision != palette.revision)
            {
                if (flatGround) UnityEngine.Object.DestroyImmediate(flatGround);
                sourceGround = palette.albedoArray;
                revision = palette.revision;
                flatGround = UnityEngine.Object.Instantiate(sourceGround);
                flatGround.hideFlags = HideFlags.HideAndDontSave;
                var white = new Color32[flatGround.width * flatGround.height];
                Array.Fill(white, new Color32(255, 255, 255, 255));
                for (int i = 0; i < palette.slots.Length; i++)
                    if (palette.slots[i].texture == earth) flatGround.SetPixels32(white, i);
                flatGround.Apply(false, true);
            }
            block.SetTexture("_TerrainTextures", flatGround);
        }
    }

    [Overlay(typeof(SceneView), "hollow-texture-comparison", "Hollow Textures", defaultDisplay: true)]
    internal sealed class HollowTextureOverlay : Overlay
    {
        public override VisualElement CreatePanelContent()
        {
            var toggle = new Toggle("Show textures") { tooltip = "Compare the Hollow surface textures with their original paint colors (Alt+Shift+T)." };
            void Sync() => toggle.SetValueWithoutNotify(!HollowTextureComparison.Flat);
            toggle.RegisterCallback<AttachToPanelEvent>(_ => { Sync(); HollowTextureComparison.Changed += Sync; });
            toggle.RegisterCallback<DetachFromPanelEvent>(_ => HollowTextureComparison.Changed -= Sync);
            toggle.RegisterValueChangedCallback(_ => HollowTextureComparison.Toggle());
            return toggle;
        }
    }
}
