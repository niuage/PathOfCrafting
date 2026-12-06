# Foliage prefab helper

Create leaf-card foliage for bushes, shrubs, hedges and trees from an existing static canopy mesh. The helper copies a source hierarchy into a new prefab and replaces one selected canopy renderer with baked, camera-facing leaf cards. The result is an ordinary prefab that can be placed by hand or added to a Terrain Authoring Scatter profile.

## Prepare a bake template

1. In the Project window, choose **Create > Pixel Demo > Foliage Surface Bake**.
2. Set **Canopy Surface** to the mesh used by the source canopy's Mesh Filter. Imported meshes need **Read/Write** enabled in their import settings.
3. Assign a saved material using **PixelDemo/Leaf Cards**, with a **Leaf cluster** texture. Set the leaf color and alpha cutoff on this material.
4. Set **Target Count**, **Minimum Spacing**, **Card Size**, **Maximum Wind** and **Seed**. Spacing and card size use canopy-local units. Spacing can prevent the full target count from fitting; the achieved count is reported after baking. The maximum supported target is 16,000 cards.

The helper uses these settings as a template. You do not need to bake the template first.

## Create a prefab

1. Click **Create Foliage Prefab…** in the bake inspector, or open **Tools > Pixel Rendering > Create Foliage Prefab**.
2. Choose the source **Hierarchy**, a saved **Bake template**, and the **Canopy renderer** to replace. The source can be a scene hierarchy, prefab or imported model asset. Choose the root for prefab/model assets. Multiple canopies using the same mesh require an explicit renderer selection.
3. Choose an existing **Parent folder** under `Assets` and enter a **Prefab name**.
4. Click **Create Foliage Prefab**. The helper validates the source and settings, then creates a uniquely named subfolder containing the prefab, copied bake settings, copied leaf material and newly baked leaf mesh. Repeating the same name creates another independent output.
5. Use **Select Prefab** to find the result, or **Edit Created Bake** to refine it. Add the resulting prefab to a Scatter profile to populate terrain.

Select the model hierarchy you want copied. A single canopy GameObject is a valid source for a bush; a complete plant hierarchy can also include stems or branches. Selecting a containing terrain copies that terrain's saved hierarchy too. Temporary objects marked `DontSaveInEditor` are omitted by Unity; they do not affect canopy selection. The selected canopy and its ancestors must be eligible for prefab saving.

Only the selected canopy's mesh and materials are replaced in the copy. Its local transform and renderer identity are retained. Other meshes, children, scripts, colliders, active states and existing LOD renderer references are copied. Nested prefab connections are retained, with canopy changes stored as overrides. The source hierarchy, source assets and template remain unchanged. A failed creation removes only that attempt's new output folder.

## Rebake and sharing

Open the **created** bake asset, adjust its settings and click **Bake leaf cards**. Rebaking updates its leaf mesh in place, preserving prefab references and refreshing geometry on existing renderers. Card size and wind are written to its leaf material. All instances of the created prefab intentionally share those assets; create another foliage prefab for independently editable settings. The template's original baked mesh and material are separate.

The helper adds or reuses a foliage-bounds component on the selected renderer and assigns the created bake. It expands render bounds for billboard rotation and wind. Existing serialized implementation types retain the names `PixelTreeBake` and `PixelTreeBounds` for compatibility; the authoring workflow is named Foliage.

## Tune leaf variation

Select the foliage's **leaf material** and adjust **Leaf Variation**. Changes apply immediately to all foliage sharing that material, including existing bakes; no rebake is needed.

- **Rotation variation (degrees)** sets the maximum random tilt in either direction within the camera-facing card. The default is 25 degrees; zero keeps every card upright.
- **Horizontal mirror chance** is the fraction of cards whose texture is flipped horizontally. The default is 0.5 (about half); zero disables mirroring, and one mirrors every card.
- **Size variation** sets the proportional size range around **Card size**. The default is 0.2 (80–120%); zero makes all cards the same size. Foliage bounds expand with this control to keep larger, rotated cards visible.
- **Color brightness variation** sets the proportional brightness range around **Canopy green**, before lighting. The default is 0.12 (88–112%); zero gives all cards the base color. Size and brightness use separate random channels, so larger cards are no longer systematically brighter.

Rotation, mirroring and brightness also use separate random channels. Variation stays fixed on each card as cameras and foliage move. The bake's **Seed** can be changed and rebaked to generate another arrangement. Set all four variation controls to zero for uniform cards. These controls do not change card placement or density.

## Supported sources and limits

- The selected canopy must be a static Mesh Filter/Mesh Renderer pair with readable, finite, nondegenerate triangle geometry. Skinned canopies are outside this workflow.
- Use positive uniform scale throughout the source-root-to-canopy hierarchy, including effective parent transforms. Nonuniform scale, reflection and shear are rejected.
- The helper converts one renderer per creation. It preserves existing LODs; additional LOD renderers keep their source geometry. It does not generate LOD meshes.
- Existing canopy colliders are retained with their source geometry. Leaf cards have no generated physics geometry; review retained colliders for your intended gameplay.
- Leaf cards animate and face the rendering camera in the shader. Saved meshes need no runtime baking. Existing scripts on the source retain their normal Unity behavior.
- With Pixel Atmosphere rain enabled, upward-facing clusters also receive sparse
  downward dips and small rebounds. Adjust the Rain Settings **Leaf response**
  section and the material's **Rain Dip at Strength 1**; zero dip excludes a material.
  Response strength is a multiplier up to 5 for stronger movement.
  See [Rain controls](Rain.md#leaf-response). Existing bakes need no regeneration.
- Lightning adds a separate blue-white directional highlight to exposed clusters,
  preserving dark green patches between them. Use Rain Settings' **Lightning leaf
  highlights** controls or the material's **Directional highlight response**.
  The highlight uses the baked canopy normals and stable cluster variation.
  Rain Settings expose blue, pale-blue and near-white palette colors plus a
  separate **Lightning Leaf Tone Variation** control. Existing meshes need no rebake.
- Shared mesh/material assets do not remove ordinary renderer or GameObject costs. The current leaf shader has no GPU-instancing variant. Measure representative foliage before building a large forest.
