# Getting started

## Requirements

Unity 6000.4 and Universal Render Pipeline 17.4. The package manifest declares the
Input System, Burst, Collections and Mathematics versions used for development.
Select Input System or Both under Active Input Handling for sample navigation.

## Samples

Use Package Manager > 3D Pixel Art Studio - Terrain & Rendering > Samples > Showcases > Import.
New samples are copied into `Assets/Samples/3D Pixel Art Studio - Terrain & Rendering/0.1.0/Showcases`.
The development project uses the same sample folder.
Sample tools resolve the imported location by GUID. Do not reimport over edited
sample scenes: Unity's sample import replaces sample content.

Open `Upstream/Scenes/Test/ShaderTest.unity` for pixel rendering.
`Upstream/Scenes/Test/ShaderTest_withterrain.unity` shows terrain, foliage, ruins
and water together. Importing **Showcases** includes the assets used by this scene.
`TerrainDemos` and `TerrainReference` contain terrain authoring demonstrations.

In a new URP project, assign the imported `RenderSettings/PC_RPAsset.asset` as the
render pipeline in Graphics and the active Quality level. This is an explicit
project choice: importing the package or samples does not overwrite project settings.
These sample pipeline assets contain the configured pixel renderer and material
references. Standalone terrain authoring also works with an existing URP renderer.

## Applying ray settings to a scene

1. Select the URP Universal Renderer Data asset used by your camera, then use
   **Assets > Pixel Rendering > Configure Selected URP Renderer**. The active URP
   pipeline must use this renderer, with depth and main-light shadows enabled.
2. Add **Pixel Art > Pixel Atmosphere** through Add Component on a scene object.
   Use one enabled Pixel Atmosphere component per scene.
3. Create **Assets > Create > Pixel Art > Settings > Ray Settings** and assign it
   to **Ray Settings** on the component. The component's **Create Atmosphere Ray
   Settings** button can also create and assign the asset in one step.
4. Keep **Enable Light Rays** enabled and adjust **Projected Slices**, **Projected
   Pattern** and **Coverage**. Set **Preview** to **Mask** to inspect beam coverage,
   then return it to **Scene** to see the final color.
5. Use a directional main light with shadows enabled. For patterned projected beams,
   assign a texture under **Projected Pattern**, or assign a **Cloud Shadow Manager**
   with cloud noise to the component's **Clouds** reference. Without either texture,
   the pattern is uniform and scene-object shadows provide the breakup.

The asset stores values; creating it alone does not activate an effect. The scene's
`PixelAtmosphere` references it, and `PixelRendererFeature` finds that enabled
component using the camera's scene. `PixelAtmosphereGraph` reads its values into
per-camera shader parameters each frame. Scene View uses the active scene's provider.
Changes to a shared asset affect every provider referencing it, including changes
made through the component's public settings properties at runtime. Duplicate the
asset for independent scene looks, or instantiate it at runtime for temporary overrides.

The **Cycle** reference supplies day/night blending, and the component's rain settings
supply rain attenuation. Cloud noise is optional. Rain and night settings
remain separate because they control other scene effects.

Pixel Atmosphere does not control tree visibility or grass accents. Configure
those on the scene objects and Grass Spawner directly. The former General Settings
asset and its demo-only controls have been removed; no replacement asset is needed.

Former ray section assets have been replaced by this one asset. Recreate those
settings in Ray Settings; old section assets are not migrated.

## Night finish

Assign a **Night Settings** asset to Pixel Atmosphere and enable **Night Finish**.
**Night Vignette** adds smooth edge darkening as the scene reaches night. Zero
disables it and one blacks out the far edges. The configured Pixel Renderer
Feature applies it in Scene and Game views, including Edit Mode. No post-processing
Volume assignment is required; an existing URP vignette remains independent.

**Night Grain** now changes local brightness by a fraction instead of adding a
fixed amount of light. Start around **0.05–0.1** for subtle grain, or use zero
for a clean image. Existing saved amounts are retained; old additive amounts
may be too subtle with this blend. Monochrome triangular noise preserves hue
and black, with reduced strength in deep shadows and highlights. **Night Grain
Size** is measured in rendered pixels before upscaling. **Night Grain Rate**
sets pattern updates per second in Play Mode (default 24); zero freezes the
pattern. Edit Mode holds the pattern still.

After the night tint, the blend is `C' = C * (1 + n * s * w(Y))`, where `n` is
centered triangular noise in `[-1,1]`, `s` is grain amount times night blend,
and `w(Y)` fades grain near black and white. It uses the existing night pass,
with no noise textures, extra draw calls or CPU particle updates.

## Rain

Assign a **Rain Settings** asset to Pixel Atmosphere, enable **Rain** on the asset,
and set **Rain Intensity** above zero. The upstream sample's asset already references
the included **Rain Streaks** texture. For a new Rain Settings asset, assign
`Runtime/Rendering/Textures/Rain Streaks.png` from this package to **Rain Streak Texture**.
The texture uses point filtering, repeat wrapping and no mipmaps for crisp pixel streaks.
The configured Pixel Renderer Feature is required, as for the other atmosphere effects.

Ground splashes, upper-edge spatter and water ripples are rendered by the atmosphere
shader. Adjust their strengths under **Surface Impacts**, **Upper-edge Spatter** and
**Water Ripples** in Rain Settings. No splash component or ground colliders are
required. See [Pixel rain](Rain.md) for setup and controls.

## Terrain paths

Open **Terrain Authoring > Paths** to draw spline paths that texture the ground and clear grass. Paths remain editable and restore the original ground and vegetation when moved or disabled. See [Spline terrain paths](Paths.md) for controls, runtime behavior and export details.

## Terrain scattering

Use **Terrain Authoring > Scatter** to paint prefab populations, draw spline corridors or fill closed loops. See [Persistent terrain scattering](Scatter.md) for profiles, exclusion painting, obstacles, Detach, saving and export.

## Foliage prefabs

Open **Tools > Pixel Rendering > Create Foliage Prefab** to convert an existing bush, shrub or tree canopy into baked leaf cards while preserving its source assets. See [Foliage prefab helper](Foliage.md) for template setup, prefab creation, rebaking and supported sources.

## Package structure

- Runtime/Terrain: terrain data, generation, grass, shaders and runtime resources.
- Runtime/Rendering: renderer feature, atmosphere, weather, foliage, environment and camera support.
- Editor/Terrain and Editor/Rendering: reusable authoring tools and settings inspectors.
- Tests/Editor: existing terrain validation commands and fixtures (Editor-only).
- Samples~/Showcases: optional example scenes, their settings, assets and supporting controls.

## Compatibility and editable content

File moves retain .meta GUIDs. Existing script namespaces and shader names remain
unchanged; rendering types include assembly migration metadata. Serialized terrain
ownership paths and build-scene paths are migrated with their scenes. New generated
content must be saved under Assets, never into a registry or Git package cache.

The UPM identifier is `individual.robin-boutros.pixel-art-studio-terrain-and-rendering`.
The display name is **3D Pixel Art Studio - Terrain & Rendering**. The UPM identifier
intentionally omits the leading 3D. Imported samples use the package display name;
serialized component types, shader names and asset GUIDs are preserved for compatibility.
