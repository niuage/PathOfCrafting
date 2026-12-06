# Painted plants

Open **Terrain Authoring → Paint → Plants**, then **Enable Plant Painting**.
Add a plant type, give it a name, and assign a texture with alpha transparency.
Choose its thumbnail, activate the tool in the Scene view, and drag to paint.
Up to 32 texture types can share one terrain. Source textures do not need Read/Write enabled.

Click **Add Meadow Sprite Set** to load eight included simple leaf and flower
silhouettes with green, cream, purple and pink tints, independent sizes, and ground
offsets. Existing custom types and placements are preserved; already registered
textures are skipped. The addition supports one Undo and requires enough free
palette slots for all missing types. Thumbnails show each type's current tint.

**Erase Plants** removes every painted plant type under the brush. Holding **Shift**
while painting uses the same eraser. It leaves ordinary grass, highlight grass,
automatic decorative accents, terrain paint, and Scatter props untouched.
The eraser clears its full circle or square footprint, including hidden types.

## Brush and appearance

- **Radius**, **Footprint**, **Soft edges**, and **Falloff profile** use the terrain brush controls.
- **Density / unit²** controls new placements in terrain-local square units, from 0.05 to 4 per type.
  Soft edges reduce density toward the brush edge. Repainting fills stable positions;
  it cannot stack duplicates. Lowering density does not remove existing plants.
- **Size variation** affects newly painted placements. Types mix additively;
  painting flowers over reeds preserves both populations.
- **Width / height**, **Tint**, **Use texture color**, and **Ground offset** affect
  all placements of that type. Dimensions are independent of Grass Size.
  Negative ground offsets bury transparent bottom padding.
- **Lock proportions**, below **Width / height**, scales both dimensions by the
  same factor when you edit either value. It preserves the selected type's current
  ratio, including when the 0.01-unit minimum is reached. The lock starts off and
  is remembered by the Terrain Authoring window when switching plant types.
- **Visible** hides a type without deleting placements. Reordering the thumbnails
  keeps their identities intact. **Remove Type & Its Plants** deletes that type and
  its placements; Undo restores them.

Each drag is one Undo action. **Esc** cancels an active stroke. The shared eraser
can clear an area before repainting it with different density or size variation.

## Storage and rendering

The **Painted Plants** component stores definitions and placements grouped by
terrain chunk. It is saved with the scene or prefab. Terrain duplication creates
independent placement data. Plants can be painted on eligible terrain floors with
grass disabled; void surfaces and walls reject placement. Roots follow subsequent
terrain sculpting, and placements on removed chunks stay dormant until that chunk returns.

Plants are upright camera-facing quads, with GPU instancing, point-filtered texture
arrays, and spatial culling. They share the terrain's grass wind, lighting, and cloud
shadow settings. Wind and tall silhouettes are included in culling bounds. Additional
plant instances add draw batches and transparent overdraw; they do not create a
GameObject for each plant. Painting does not rebuild terrain geometry or grass.

The package shader lives in Resources so it remains available in player builds.
Build processing adds a single hidden, disabled rendering support object to the
disposable build scene to preserve instancing variants under Unity's automatic
shader stripping. Authored scenes and project shader settings are not changed.

Like grass, this layer belongs to editable terrain scenes and saved terrain prefabs.
The **Export** page's static mesh/prefab and GLB exporters do not include painted plants.

## Scripting

`TerrainPlants.types` contains `TerrainPlantType` definitions. Their `id` values are
stable identifiers, independent of list order. `TerrainPlants.chunks` contains
`TerrainPlantPlacement` records with terrain-local XZ positions, type IDs, random
seeds, and size multipliers. After changing these collections or definitions through
code, call `TerrainPlants.Invalidate()` to refresh transient placement/render caches.
Use `TerrainPlantSurface` for floor projection; create a new query after terrain changes.
`PlacementCount`, `InstanceCount`, `BatchCount`, and `RenderError` expose authoring
and rendering diagnostics. Runtime placement edits use the same invalidation method.

Editor scripts can use `TerrainPlantBrush.Apply` inside a `TerrainStroke` with
`plantsOnly: true` for the same brush behavior and Undo grouping as the UI.
