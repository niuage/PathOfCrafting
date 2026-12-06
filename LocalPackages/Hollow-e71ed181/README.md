# 3D Pixel Art Studio - Terrain & Rendering

Mesh terrain authoring and pixel rendering for Unity 6000.4 / URP 17.4.

Install from disk by selecting this folder's `package.json` in Package Manager,
or install from Git with `?path=/Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering` after the repository URL.
Dependencies are declared in the package manifest and resolved by UPM.

Use **GameObject > Terrain Authoring > Terrain** to create editable mesh terrain,
then **Tools > Terrain Authoring > Open Authoring**. Example palettes are generated
under `Assets/TerrainAuthoring/Presets`; authoring never needs to write into this package.

The **Water** page draws editable flat polygons with shared appearance profiles,
contact foam, glints, refraction and planar reflections. Drag outline points,
click an edge **+** to insert, and use **Delete** to remove a selected point.
Water does not excavate terrain or search for basins; surfaces can overlap.
Use Transform Position Y for height. Enable **Water Renderer Feature** on the
camera's Universal Renderer. See [Water controls and rendering setup](Documentation~/Water.md).
The pond sample and sample generator use editable polygon water. Prefab exports
retain static polygon geometry and the same scene-depth rendering. Development checks use macOS/Metal.

For sharp, curved paint borders, select **Mesh Terrain > Material blending >
Blend Mode > Crisp Patches**. **Edge irregularity** and **Edge noise scale** add
organic border detail without mixing surface colors. Grass follows those borders.

Enable **Mesh Terrain > Grass > Show ground texture only on bare soil** to keep
the painted surface tint and color variation wherever grass can grow. Paint
**Disabled** with the grass brush to reveal the tinted ground texture in one
stroke. **Automatic** restores the painted slot’s grass eligibility, and
**Forced** uses the tint-only appearance even on a normally grass-free slot.
Disabling grass on the terrain restores textured ground everywhere. The
checkbox defaults to off and applies to baked atlases.

**Mesh Terrain > Color variation** supports two layers of procedural noise or an
optional texture. A seamless grayscale texture is included at
`Runtime/Terrain/Textures/GrassColorVariationNoise.png`. Assign it to a layer's
**Texture**, raise **Strength**, and enable **Affect Grass** for matching ground
and blade variation. Empty texture slots automatically use procedural noise;
Strength 0 disables the layer. Set **Edge Softness** to 0 for crisp color patches.
Walls and wall-colored ridge/ledge strips are excluded by default. Enable
**Affect Walls** to apply the variation to those surfaces too.

**Mesh Terrain > Decorative accents > Add Original Leaf and Flower Accents** adds
the original two tinted sprite accents. The reorderable list supports up to 32
types with individual frequency, tint, scale and height controls. Accents replace
eligible grass in the existing instanced draws and inherit its wind, lighting
and clouds. They add texture-array memory (about 64 KiB/type at resolution 128)
and a one-time packing/upload cost; they add no billboard instances or per-type draw calls.
Accents are disabled by default on existing terrains.

**Terrain Authoring > Paint > Plants** paints independent instanced texture plants.
Choose a thumbnail to mix flowers, reeds, or tufts. **Erase Plants**, or Shift while
painting, clears all painted types beneath the brush while preserving grass and
automatic accents. Each stroke supports Undo. See [Painted plants](Documentation~/Plants.md).

For pixel rendering, select an editable URP Universal Renderer Data asset and use
**Assets > Pixel Rendering > Configure Selected URP Renderer**. This assigns the
package materials, forward rendering and an intermediate texture.
Use an intermediate texture, forward rendering, depth and depth/normals support.
With outline and composite materials assigned, scene color is point-sampled onto
the internal pixel grid to match depth/normals and keep silhouettes connected.
Final Sharp Upscale filtering is retained. This adds no render passes or targets,
but very thin or distant details can alias or shimmer more during motion. Without
outline/composite materials the original filtered downsample is retained. Sampling
alignment does not remove color mixing already introduced by post-processing,
anti-aliasing or transparency in the source image.
Add **Pixel Art > Pixel Atmosphere** through Add Component in the scene.
Create **Pixel Art > Settings > Ray Settings** and assign it to the component's
**Ray Settings** field, or create it directly through the component Inspector.
This one asset contains the ray enable toggle, projected slices, pattern, color,
contact fade, mask preview and coverage controls.
Use a directional main light with shadows enabled. A projected pattern texture or
the scene's cloud noise provides beam breakup; scene-object shadows also mask the rays.
Rain and night effects have their own optional settings assets.
Rain includes camera-compensated streaks, surface splashes, upper-edge spatter
and water impact rings. See [Rain controls and limitations](Documentation~/Rain.md).
Settings assets belong in your project's Assets folder. No sample import is required.

Import **Showcases** from this package's Samples tab for complete configured scenes.
See `Documentation~/GettingStarted.md` for sample rendering configuration and migration details.

Existing script namespaces, type names, shader names, asset GUIDs and subasset IDs
are retained for scene compatibility. The legacy `PixelDemo.Atmosphere` namespace
is a compatibility name; its implementation now lives in the distributable Runtime.
