# Changelog

## Unreleased

- Include the terrain rendering scene, its six foliage prefabs, ruins and pond
  assets in the **Showcases** sample.

- Replace fixed additive night grain with hue-preserving relative contrast,
  triangular noise, shadow/highlight protection, and grain size/rate controls.
  Preserve black and average brightness; keep existing saved amounts for retuning.

- Fix Night Vignette doing nothing without an assigned post-processing Volume
  or outside Play Mode. Apply it in the night finish pass in Scene and Game views
  while preserving the Volume's own vignette and profile.

- Replace near-identical lightning leaf brightness bands with a controllable
  blue / pale-blue / near-white palette and stable per-cluster tone variation.
  Preserve the saved highlight color as Bright Color, green coverage gaps,
  directional wrap and cast shadows.

- Add a Lightning Leaf Wrap control to broaden canopy highlights while retaining
  cluster coverage gaps and hard cast shadows. Zero restores the original response.

- Add randomized directional lightning with hard shadows, configurable duration,
  quiet intervals, double-flash probability/gap/strength, elevation and seed.
  Add banded blue-white leaf highlights with stable cluster variation and retained
  dark canopy shading. Camera-local temporary lights preserve the sun/moon and
  nested reflections. Rain Settings and Pixel Atmosphere provide a preview button.

- Keep dense upper-edge rain spatter bands while staggering neighboring pixels'
  launch timing, flight duration and peak height. Preserve world anchoring and the
  render-pixel height limit without changing ground splashes or water ripples.

- Remove the legacy raycast splash component, shader, material and animation
  texture, including the obsolete splash object in the upstream terrain scene.
  Use the GPU surface layers in Rain Settings for all rain impacts.

- Reduce visible rain repetition with a larger, seamlessly wrapped random mask.
  Preserve streak density, length/brightness variation, native width and speed.

- Simplify rain streaks to one scrolling layer with a sparse native-size tile
  mixing shorter, fainter strands and longer, brighter strands. Remove the extra
  far-layer overlay, preserving one-pixel strand width and the main fall speed.

- Redraw the rain streak tile with two longer, one-pixel-wide strands (14–16
  pixels instead of three 10-pixel strands), reducing streak count without
  enlarging their width or changing the existing scrolling animation.

- Extend leaf rain response strength to a 0–5 multiplier, retaining existing motion
  at values up to 1. Clarify the material's baseline rain dip and reserve foliage
  bounds for the stronger movement across color, lighting and depth passes.

- Expose rain streak speed, travel direction and texture scale in Rain Settings,
  preserving the original two-layer look at the default values.

- Add GPU rain reactions to upward-facing leaf clusters: randomized downward
  impacts, small rebounds and quiet gaps alongside existing wind. Add scene rain
  controls and a per-material Maximum Rain Dip, share motion across color/depth/
  light receiver passes and reflections, and reserve displacement in foliage bounds.

- Fix dense rain grain over empty sky in Scene view at long viewing distances.
  Recognize cleared scene/opaque depth before world reconstruction and preserve
  an unambiguous no-hit distance when merging foliage depth.

- Compensate rain streak textures for camera translation. Add GPU surface impact
  crowns, directional upper-silhouette spatter and water-coverage-masked expanding
  ripples to the existing rain composite. Expose independent strengths, impact
  density, world radii, slope limits and spatter height in Rain Settings. Retain
  the older CPU splash mesh as an explicit opt-in compatibility option.

- Restore the original splash animation texture and material. Configure ground
  splashes in the editable upstream terrain scene to follow the player and use
  the scene's Rain toggle and intensity during Play Mode.

- Restore the original pixel rain streak texture in the runtime package and
  assign it to the upstream sample's Rain Settings so enabling Rain shows streaks.

- Remove demo-only tree visibility, grass accent and unused control-overlay
  settings from Pixel Atmosphere, together with the obsolete General Settings
  asset. Configure trees and grass directly on their scene objects.

- Remove legacy baked shoreline/bed-depth mesh data support. Polygon authoring,
  the editable pond sample and static prefab exports share scene-depth shading.
  Require observed above-water land for shoreline foam, avoiding underwater
  facet lines and limiting shallow-bank contact spread.

- Add optional Bézier corner smoothing for polygon water, with adjustable
  smoothness and curve segments, live mesh counts, curved Scene View previews,
  Undo/Redo and validation that preserves the previous shape on unsafe edits.

- Replace basin authoring with flat polygon water. Draw an outline, drag points,
  insert edge midpoints and delete selected points with Undo. Water no longer
  searches terrain, excavates, rejects overlaps or requires source merging.
  Preserve water rendering, profiles, reflections and Burst grass attribute reuse.
  The pond demonstration uses editable polygon water.

- Excavate channels into an explicitly selected pond at its fixed waterline, with
  optional compatible donors. Preserve original water and dry intent, require
  positive-area physical connections for every submerged painted region and donor
  pool, bound discovery/final build work, and roll back terrain and sources together.
  Reuse the pond Scene tool, retained-region builder and merge source transaction.

- Merge compatible existing ponds from a multi-object Inspector into a chosen
  survivor while retaining dry intent, identities, references and one-step Undo.
  Disable donor water components without deleting their objects, preserve prefab
  instance overrides, and refuse incompatible, clipped or unsafe source unions.
  Add a separate undoable action to clear explicit overlap restrictions.

- Create ponds in disconnected painted areas with independent waterlines and one
  Undo action. Retain every contained wet region within each area, bound total
  support work, exclude unrelated puddles and restore the entire gesture on
  failure. Recheck existing retained water after excavation, including dry sources.

- Generate basin terrain/support geometry in a bounded local frame before matrix
  rounding, preserving distant rotated/scaled banks and permitted small terrain
  tilt without changing topology tolerance or accepting genuine openings.

- Reuse prepared grass attributes across water-only visibility changes. Accelerate
  normal preparation and water filtering with bounded Burst jobs, preserving
  original root positions, source order, accents and shoreline tolerances.

- Collect eligible water bodies once per grass chunk rebuild, avoiding global
  water-object scans for every blade while preserving grass visibility and order.

- Recreate planar water captures when their private camera or render textures are
  lost, including after closing the camera's scene. Reject stale bindings and
  release surviving capture resources without throwing MissingReferenceException.

- Avoid redundant pond fills after terrain edits using exact bounded input
  snapshots. Reuse physical geometry for scoped overlap updates and invalidate
  submerged-grass visibility per affected chunk. Preserve unchanged occupancy
  across profile/section changes and proven underwater bed edits.

- Keep contained pond regions visible after asymmetric terrain raising. Retained
  patches anchor finite terrain-cell supports rather than freezing old bank
  triangulation. Calculate shared fill geometry near its source to avoid false
  open edges after world translation; preserve real gaps, hard bounds and source.

- Fix duplicate water fragments caused by repeated clipping vertices and
  zero-length subtraction edges. Preserve short nonzero edges and existing
  containment tolerances; cover repeated domains and cutter degeneracy.

- Preserve basin intent through terrain edits: islands, split pools and fully dry
  ponds retain one authored source and restore water when lowered again. Add
  edit-time legacy migration, per-region acceptance, Undo/Redo, dry-source export
  handling and lifecycle validation. Subsequent disconnected painting, merging and
  channel tools build on this source model.

- Add per-highlight length variation, independent length animation, and a
  permanent fraction on Water Profiles under Pixel highlights. Keep size changes
  in whole pixels; allow permanent marks to animate without blinking out.

- Make water highlights solid pixel rectangles by snapping their world anchors
  and dimensions to each camera's final pixel grid. Remove partial edge coverage
  and color blending; retain stable one-pixel bands during camera movement.

- Stabilize water highlights during camera movement with coverage filtering at
  each camera's final pixel resolution, a one-pixel minimum band height, filtered
  ends, and a distance fade when individual pattern cells become too small.

- Remove stray water highlight marks at procedural cell seams by measuring
  smoothing from continuous world coordinates.

- Restore object outlines over grassy terrain when water enables the early
  outline stage. Grass still occludes water and atmosphere; only visible leaf
  cards suppress outlines from hidden geometry.

- Add experimental Water V0: bounded levels and connected basin authoring,
  horizontal transform ownership, reusable profiles, original toon surface,
  geometric foam, glints, refraction and camera-scoped planar reflections.
  Include a dedicated URP water stage and optional early pixel-outline integration,
  reversible submerged-grass visibility, Unity prefab export and an original pond
  sample. Water Renderer Feature is required; see `Documentation~/Water.md` for
  setup and current Metal validation limits.

- Exclude walls from terrain color variation by default. Add an Affect Walls
  toggle that uses the terrain's floor/wall classification consistently in
  editable rendering, runtime atlases and exported albedo.

- Add decorative accents to editable/baked terrain grass: a reorderable list of
  up to 32 sprite types, original leaf/flower presets, deterministic frequency,
  tint, scale, height and optional sprite color/brightness variation. Types share
  grass instancing, eligibility, wind, root lighting and cloud shadows.

- Align outlined scene color with point-sampled depth/normals to remove background
  color leaking between objects and their outlines. The downsample uses the
  existing pass and targets; final sharp upscaling and the no-outline filtered
  path are retained. Thin details can alias more without the initial color filter.

- Include a seamless linear grayscale texture for terrain/grass color variation.
  Color variation layer headers show whether the source is a texture or procedural
  noise; empty texture slots continue to use procedural noise automatically.

- Add Crisp Patches terrain blending: sharp curved paint borders with optional
  irregularity, seamless chunk edges, matching grass placement/tints, and runtime
  atlas/export support. Existing blend modes retain their serialized values.

- Remove the legacy volumetric light-ray technique, its shader pass, settings and
  previews. Projected slices are the only light-ray technique.
- Consolidate projected light-ray controls into one Ray Settings asset, including
  slices, pattern, coverage and the ray enable toggle. Previous ray section assets
  are not migrated.

- Remove the PixelDemo sample and its packaged template; retain terrain and upstream samples with their own controls.

- Set the display name to **3D Pixel Art Studio - Terrain & Rendering**.
- Resolve imported samples by GUID so display-name changes preserve existing sample workflows.

- Set the UPM identifier to `individual.robin-boutros.pixel-art-studio-terrain-and-rendering` and update package paths.

## 0.1.0 - 2026-10-24

- Package terrain authoring, pixel rendering, atmosphere, weather and foliage as a UPM package.
- Separate reusable Runtime and Editor code from optional showcase samples.
- Preserve existing asset GUIDs and serialized names during the migration.
- Declare Unity/URP, Input System, Burst, Collections and Mathematics dependencies.
