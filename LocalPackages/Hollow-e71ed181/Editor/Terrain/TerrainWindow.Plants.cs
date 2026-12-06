using System;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace TerrainAuthoring.Editor
{
    public sealed partial class TerrainWindow
    {
        [SerializeField] bool lockPlantSize;

        internal static void OpenPlants(MeshTerrain terrain)
        {
            var window = GetWindow<TerrainWindow>("Terrain Authoring"); window.page = 1;
            TerrainSceneTool.Settings.mode = TerrainBrushMode.Plants;
            TerrainSceneTool.SetAction(TerrainSceneAction.Brush); window.SetTerrain(terrain);
        }
        internal void AddPlantSizeControls(VisualElement parent, TerrainPlantType selected, Action<string, Action> edit)
        {
            var size = new Vector2Field("Width / height") { name = "plant-size", value = selected.size, tooltip = "Terrain-local dimensions, independent of Grass Size. X is width; Y is height." };
            size.RegisterValueChangedCallback(e =>
            {
                if (float.IsNaN(e.newValue.x) || float.IsInfinity(e.newValue.x) || float.IsNaN(e.newValue.y) || float.IsInfinity(e.newValue.y))
                { size.SetValueWithoutNotify(selected.size); return; }
                var next = Vector2.Max(e.newValue, Vector2.one * .01f);
                if (lockPlantSize)
                {
                    var previous = Vector2.Max(selected.size, Vector2.one * .01f);
                    float scale = e.newValue.x != e.previousValue.x ? next.x / previous.x : next.y / previous.y;
                    // Stop at the smaller dimension's minimum without distorting the ratio.
                    scale = Mathf.Max(scale, .01f / Mathf.Min(previous.x, previous.y));
                    next = previous * scale;
                }
                if (float.IsInfinity(next.x) || float.IsInfinity(next.y))
                { size.SetValueWithoutNotify(selected.size); return; }
                if (next != selected.size) edit("Resize plant type", () => selected.size = next);
                size.SetValueWithoutNotify(selected.size);
            }); parent.Add(size);
            var sizeLock = new Toggle("Lock proportions") { name = "plant-size-lock", value = lockPlantSize, tooltip = "Keep the current width-to-height ratio when editing either dimension. Applies to the selected plant type; remembered by this window." };
            sizeLock.RegisterValueChangedCallback(e => lockPlantSize = e.newValue); parent.Add(sizeLock);
        }
        void BuildPlantSettings()
        {
            var s = TerrainSceneTool.Settings;
            var card = Element(settings, "card"); card.name = "plant-palette";
            Title(card, "Painted plants", "Texture plants mix together. Erase Plants clears every type and leaves grass untouched.");
            if (!terrain) return;
            var plants = terrain.GetComponent<TerrainPlants>();
            if (!plants)
            {
                Button(card, "Enable Plant Painting", () => { Undo.AddComponent<TerrainPlants>(terrain.gameObject); BuildSettings(); });
                return;
            }
            if (!plants.enabled)
            {
                card.Add(new HelpBox("Painted Plants is disabled on this terrain.", HelpBoxMessageType.Info));
                Button(card, "Enable Plants", () => { Undo.RecordObject(plants, "Enable plants"); plants.enabled = true; TerrainPlantBrush.Dirty(plants); BuildSettings(); });
                return;
            }
            var actions = Element(card, "preset-row");
            var paint = Button(actions, "Paint Plants", () => { s.erasePlants = false; BuildSettings(); }); paint.name = "paint-plants";
            var erase = Button(actions, "Erase Plants", () => { s.erasePlants = true; BuildSettings(); }); erase.name = "erase-plants";
            paint.EnableInClassList("selected", !s.erasePlants); erase.EnableInClassList("selected", s.erasePlants);
            if (plants.FindType(s.plantType) == null && plants.types.Count > 0) s.plantType = plants.types[0].id;
            var palette = Element(card, "preset-row"); palette.style.flexWrap = Wrap.Wrap;
            foreach (var type in plants.types)
            {
                if (type == null) continue;
                var button = new Button(() => { s.plantType = type.id; s.erasePlants = false; BuildSettings(); }) { tooltip = type.name };
                button.style.width = 94; button.style.height = 94; button.style.paddingTop = 4; button.style.paddingBottom = 4;
                button.EnableInClassList("selected", type.id == s.plantType && !s.erasePlants);
                var image = new Image { name = "plant-sprite-" + type.id, image = type.texture, tintColor = type.tint, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
                image.style.height = 58; image.style.flexShrink = 0; button.Add(image);
                var label = new Label(string.IsNullOrWhiteSpace(type.name) ? "Unnamed plant" : type.name) { pickingMode = PickingMode.Ignore };
                label.style.unityTextAlign = TextAnchor.MiddleCenter; label.style.overflow = Overflow.Hidden; label.style.textOverflow = TextOverflow.Ellipsis;
                button.Add(label); palette.Add(button);
            }
            void Edit(string label, Action action)
            {
                Undo.RecordObject(plants, label); action(); plants.Invalidate(); TerrainPlantBrush.Dirty(plants); SceneView.RepaintAll();
            }
            var add = Button(card, "Add Plant Type", () =>
            {
                Edit("Add plant type", () => { var type = new TerrainPlantType { name = "Plant " + (plants.types.Count + 1) }; plants.types.Add(type); s.plantType = type.id; s.erasePlants = false; });
                BuildSettings();
            });
            add.SetEnabled(plants.types.Count < TerrainPlants.MaxTypes); add.tooltip = "Up to 32 plant types per terrain. Assign a texture to each type.";
            try
            {
                int missing = TerrainPlantLibrary.MissingCount(plants);
                var meadow = Button(card, missing == 0 ? "Meadow Sprite Set Added" : "Add Meadow Sprite Set", () =>
                {
                    TerrainPlantLibrary.AddMeadowSet(plants); s.erasePlants = false; BuildSettings(); SceneView.RepaintAll();
                });
                meadow.name = "add-meadow-plants"; meadow.SetEnabled(missing > 0 && plants.types.Count + missing <= TerrainPlants.MaxTypes);
                meadow.tooltip = "Add eight simple leaf and flower textures with preset colors, sizes and ground offsets. Existing types and painted plants are preserved.";
                if (plants.types.Count + missing > TerrainPlants.MaxTypes)
                    card.Add(new HelpBox($"The meadow set needs {missing} free plant slots. Remove unused types to add the set.", HelpBoxMessageType.Info));
            }
            catch (InvalidOperationException libraryError) { card.Add(new HelpBox(libraryError.Message, HelpBoxMessageType.Warning)); }
            var density = new Slider("Density / unit²", .05f, 4) { value = s.plantDensity, showInputField = true, tooltip = "Target plants per square terrain-local unit before brush falloff. Repainting fills the same stable positions." };
            density.RegisterValueChangedCallback(e => s.plantDensity = Mathf.Clamp(e.newValue, .05f, 4)); card.Add(density); density.SetEnabled(!s.erasePlants);
            var variation = new Slider("Size variation", 0, .8f) { value = s.plantSizeVariation, showInputField = true, tooltip = "Random size variation for newly painted plants. Existing plants retain their variation." };
            variation.RegisterValueChangedCallback(e => s.plantSizeVariation = Mathf.Clamp(e.newValue, 0, .8f)); card.Add(variation); variation.SetEnabled(!s.erasePlants);
            var selected = plants.FindType(s.plantType);
            if (selected != null)
            {
                var details = new Foldout { text = "Selected plant settings", value = true }; card.Add(details);
                var name = new TextField("Name") { value = selected.name, isDelayed = true };
                name.RegisterValueChangedCallback(e => { Edit("Rename plant", () => selected.name = e.newValue); BuildSettings(); }); details.Add(name);
                var texture = new ObjectField("Texture") { objectType = typeof(Texture2D), allowSceneObjects = false, value = selected.texture };
                texture.RegisterValueChangedCallback(e => { Edit("Change plant texture", () => selected.texture = e.newValue as Texture2D); BuildSettings(); }); details.Add(texture);
                var enabled = new Toggle("Visible") { value = selected.enabled, tooltip = "Hide this type without deleting its painted placements." };
                enabled.RegisterValueChangedCallback(e => { Edit("Toggle plant visibility", () => selected.enabled = e.newValue); BuildSettings(); }); details.Add(enabled);
                var tint = new ColorField("Tint") { value = selected.tint, showAlpha = false };
                tint.RegisterValueChangedCallback(e => { Edit("Change plant tint", () => selected.tint = e.newValue); var thumbnail = palette.Q<Image>("plant-sprite-" + selected.id); if (thumbnail != null) thumbnail.tintColor = e.newValue; }); details.Add(tint);
                var sourceColor = new Toggle("Use texture color") { value = selected.useTextureColor };
                sourceColor.RegisterValueChangedCallback(e => Edit("Change plant coloring", () => selected.useTextureColor = e.newValue)); details.Add(sourceColor);
                AddPlantSizeControls(details, selected, Edit);
                var offset = new FloatField("Ground offset") { value = selected.groundOffset, isDelayed = true, tooltip = "Vertical offset in terrain-local units. Use a negative value to bury transparent bottom padding." };
                offset.RegisterValueChangedCallback(e => Edit("Change plant offset", () => selected.groundOffset = e.newValue)); details.Add(offset);
                if (!selected.texture) details.Add(new HelpBox("Assign a texture with alpha transparency to start painting this type. Read/Write is not required.", HelpBoxMessageType.Info));
                else if (!selected.enabled) details.Add(new HelpBox("Enable Visible to paint this type. Its saved placements are retained while hidden.", HelpBoxMessageType.Info));
                var ordering = Element(details, "preset-row"); int index = plants.types.IndexOf(selected);
                void Move(int delta) { Edit("Reorder plant types", () => { plants.types.RemoveAt(index); plants.types.Insert(index + delta, selected); }); BuildSettings(); }
                Button(ordering, "Move Left", () => Move(-1)).SetEnabled(index > 0);
                Button(ordering, "Move Right", () => Move(1)).SetEnabled(index < plants.types.Count - 1);
                Button(details, "Remove Type & Its Plants", () =>
                {
                    Edit("Remove plant type", () => { plants.types.Remove(selected); foreach (var chunk in plants.chunks) chunk.placements.RemoveAll(p => p.typeId == selected.id); plants.chunks.RemoveAll(c => c.placements.Count == 0); });
                    BuildSettings();
                });
            }
            var count = new Label(); count.AddToClassList("muted"); card.Add(count);
            var error = new HelpBox("", HelpBoxMessageType.Warning); card.Add(error);
            var retry = Button(card, "Retry Plant Textures", () => { plants.RetryTextures(); SceneView.RepaintAll(); });
            void Status()
            {
                if (!plants) return;
                count.text = $"{plants.PlacementCount:N0} painted plants · {plants.types.Count} / {TerrainPlants.MaxTypes} types";
                error.text = plants.RenderError; error.style.display = string.IsNullOrEmpty(plants.RenderError) ? DisplayStyle.None : DisplayStyle.Flex;
                retry.style.display = error.style.display;
            }
            Status(); card.schedule.Execute(Status).Every(500);
        }
    }

    [CustomEditor(typeof(TerrainPlants))]
    internal sealed class TerrainPlantsInspector : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
        {
            var root = new VisualElement(); var plants = (TerrainPlants)target;
            root.Add(new HelpBox("Paint texture plants and manage their appearance in Terrain Authoring → Paint → Plants. Shift erases all painted types while preserving grass.", HelpBoxMessageType.Info));
            root.Add(new Button(() => TerrainWindow.OpenPlants(plants.GetComponent<MeshTerrain>())) { text = "Open Plant Painting" });
            return root;
        }
    }

    [InitializeOnLoad]
    internal static class TerrainPlantsUndo
    {
        static TerrainPlantsUndo()
        {
            Undo.undoRedoPerformed += () =>
            {
                foreach (var plants in Resources.FindObjectsOfTypeAll<TerrainPlants>()) if (!EditorUtility.IsPersistent(plants)) plants.Invalidate();
                SceneView.RepaintAll();
            };
        }
    }
}
