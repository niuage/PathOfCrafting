# Pixel rain

Add **Pixel Art > Pixel Atmosphere** to your scene and assign a **Pixel Art >
Settings > Rain Settings** asset. The camera's Pixel Renderer Feature must have
the package Atmosphere material assigned. Enable **Rain**, then adjust
**Rain Intensity**. Intensity zero stops every rain layer.

On **Pixel Atmosphere**, clear **Show Rain in Scene View** to hide streaks,
splashes, airborne spatter and water ripples while editing. This per-component
toggle defaults to enabled and also applies to the Scene view during Play Mode.
It leaves Game view, builds, shared Rain Settings, leaf response and lightning
unchanged.

Streaks use one scrolling, pixel-snapped texture layer. The included 1024-pixel
tile distributes 384 one-pixel-wide strands with lengths of 8–20 pixels and varied
brightness. Seeded random placement with minimum spacing avoids a visible grid
or a small recurring group of drops. Density and the length/brightness mix match
the earlier 128-pixel tile, with an eight-times-longer repeat period. The texture
repeats at native size, preserving strand width and fall speed. Camera translation
compensates its texture coordinates so streaks move with the scene during a pan.
Orthographic cameras use the render resolution and projection scale; perspective
cameras approximate a layer 20 world units away. Rotation and zoom can still
reveal the screen-space construction. There is no particle simulation or camera
history to reset when rain is toggled or a camera teleports.

Under **Streaks**, **Streak Speed** multiplies the pattern's original fall speed
(1 is unchanged; 0 freezes their scrolling). **Streak Direction** rotates their
travel counterclockwise in screen space, in degrees from the original drift;
0 is unchanged. It does not rotate the shapes painted in the texture.
**Streak Scale** changes texture size: 1 is unchanged, larger values produce
larger, fewer streaks, and smaller values produce smaller, more numerous streaks.
Scale preserves the screen-space fall speed. These controls affect only streaks;
surface impacts and leaf response retain their own animation settings.

Rain Settings provides three independent surface layers:

- **Splash Strength** controls small, broken impact crowns on upward-facing
  terrain and prop surfaces. **Maximum Splash Slope** excludes steep faces.
  **Impact Density** sets sites per square world unit; **Splash Radius** sets
  their size in world units.
- **Spatter Strength** controls airborne droplets above upper silhouettes.
  **Spatter Height** is measured in internal render pixels, so increasing display
  resolution does not enlarge the effect. World-anchored impact bands retain
  broad pixel coverage while neighboring columns rise at staggered times and
  reach different heights. A directional depth comparison rejects
  side and bottom silhouettes. Forward-only terrain grass hides rain behind it
  but does not emit airborne spatter from every blade tip.
- **Ripple Strength** controls expanding rings on visible water. **Ripple Radius**
  is their maximum world radius. Ripples require Water Surface geometry rendered
  by the package Water Renderer Feature; arbitrary transparent water materials
  do not provide the required coverage mask.

Surface events use reconstructed world positions and randomized impact lifetimes.
Ground crowns and water rings share a density control, with slower water decay.
They stay attached to their receivers when the camera moves. A streak texture is
optional for surface rain; clear it to inspect impacts by themselves. Each
strength can be set to zero independently.

All three surface layers are evaluated in the existing fullscreen rain composite
at the Pixel Renderer Feature's resolution. They reuse the atmosphere depth and
water coverage resources. They do not add CPU raycasts, particle buffers or an
additional surface draw call. Animation advances at 24 steps per second during
Play Mode and is frozen in Edit Mode.

Depth includes the package's alpha-tested foliage. Only visible surfaces can be
reconstructed: this is not an overhead rain-exposure map, so it cannot determine
whether a surface is sheltered beneath a roof or canopy outside the camera's
view. Very thin or distant features can shimmer as their depth coverage changes.
Upper-edge spatter is intentionally based on visible silhouettes, rather than
physical surface collision.

The former raycast-based **Pixel Rain Splashes** component and its sprite-sheet
assets have been removed. Remove that component from older scenes, along with
its dedicated mesh object if present, and use the surface layers in Rain Settings.

## Leaf response

The package **PixelDemo/Leaf Cards** material responds to rain without rebaking.
Upward-facing clusters use their baked canopy normals to receive occasional
downward impacts, a smaller rebound and a quiet settling interval. Sideways and
downward clusters retain their existing wind animation. Stable seeds from each
cluster's position vary timing, strength and missed impacts across the canopy.

Rain Settings exposes **Leaf Response Strength**, **Leaf Impact Rate** and
**Leaf Recovery Time**. Strength is a multiplier from 0 to 5: 1 uses the leaf
material's **Rain Dip at Strength 1**, 3 allows three times that movement and 5
allows five times. Existing strengths at or below 1 retain their original motion.
Try 2–3 for a more visible response. Strength is multiplied by Rain Intensity;
zero strength, zero intensity or disabling Rain removes the response.

The leaf material's **Rain Dip at Strength 1** (previously **Maximum Rain Dip**)
sets the baseline dip limit in canopy-local units; set it to zero to exclude a
material. Its default remains 0.08 units. At strength 3 and intensity 1, the dip
limit is 0.24 units before surface exposure, cluster variation and the impulse
curve reduce it. Object scale is respected. Higher strengths retain missed
impacts, small rebounds and quiet settling intervals.

The existing vertex shader moves the whole card and shares the result across
color, light receiver and foliage depth passes. Bounds reserve displacement at
the maximum supported strength of 5, and nested water reflections use the same
scene's rain settings.
There are no per-leaf CPU updates, particles or additional draw calls. Response
time is frozen in Edit Mode and advances continuously in Play Mode.

This is an artistic response to exposure, not collision with individual drops.
The upward-normal mask cannot detect leaves sheltered under a roof or canopy.
Mist and rain-specific color grading remain separate features.

## Lightning

Enable **Rain** and **Lightning** in Rain Settings. During Play Mode, strikes
start after a random **Lightning Interval**. The interval is the quiet time after
the previous strike has completely finished, including its second flash if any.
Rain Intensity or Lightning Intensity zero stops lightning. Disabling Rain,
Lightning or the Pixel Atmosphere component restores ordinary lighting.

Use **Preview Lightning** on the Rain Settings asset or Pixel Atmosphere
Inspector to trigger a strike immediately in Edit Mode or Play Mode. Preview
uses the same direction, duration, double-flash probability and shading as a
normal strike. Automatic strikes run only in Play Mode; a preview repaints the
Scene view only while its burst is active.

- **Lightning Duration** sets each flash's duration, including its short peak and
  decay. **Lightning Intensity** and **Lightning Color** control the scene light.
- **Double Flash Chance** is a percentage. **Double Flash Gap** is the random
  dark gap between the end of the first flash and the second. **Second Flash
  Strength** scales the second flash; it uses the same duration as the first.
- **Lightning Elevation** controls the random angle above the horizon. Every
  strike selects a new compass direction; both flashes of a double strike share
  it. **Lightning Seed** makes this sequence reproducible without consuming
  Unity's shared random generator. Changing the seed restarts the schedule.
- **Lightning Leaf Strength** controls how far selected clusters approach a
  three-color palette: **Lightning Leaf Shade Color** (blue), **Lightning Leaf
  Mid Color** (pale blue), and **Lightning Leaf Bright Color** (near white).
  The bright color retains any previously saved **Lightning Leaf Color** value.
  **Lightning Leaf Tone Variation** distributes these colors with a stable
  per-cluster seed, independent of coverage. Zero follows light facing; one
  distributes tones independently, including inside directly lit canopy areas.
  Palette colors replace the previous fixed brightness multipliers and are not
  clamped against the underlying green. Unselected and shadowed clusters retain
  their ordinary shading. **Lightning Leaf Wrap** broadens the
  highlight around the canopy by including more side-facing clusters. Zero
  restores the original facing response; the default is 0.35, and 1 gives the
  widest wrap. Coverage gaps and cast shadows remain dark. This affects leaf
  highlights only, without changing the scene light or adding a render pass.
  Raise **Lightning Leaf Threshold** to keep
  more of the canopy dark. **Lightning Leaf Variation** varies the threshold per
  cluster with a stable seed. **Lightning Leaf Coverage** limits the fraction of
  eligible clusters that highlight, preserving green pockets even directly
  inside the lit cap. Leaf Variation changes facing thresholds; Tone Variation
  changes palette choices. Neither variation reshuffles with time or the camera.

Lightning uses a temporary directional main light with **Hard** shadows. It
requires URP main-light shadow support, a sufficient shadow distance, and
shadow-casting scene materials. It works with ordinary URP materials as well as
the package shaders; the pixel renderer is optional for the flash itself.
The sun and moon's transforms, colors, intensities and shadow settings are not
edited. Main-light selection and leaf uniforms are scoped to each camera and
restored after nested water reflection renders. The temporary light is not saved
in scenes or prefabs and is destroyed when its provider is disabled.

Leaf cards retain their ordinary green lighting underneath a directional,
banded blue-white highlight. Back-facing and shadowed clusters preserve their
dark shading. The leaf material's **Directional Highlight Response** can reduce
or disable the effect. Highlights do not depend on the camera viewing angle;
this effect does not add wet specular shading. Existing foliage needs no rebake.
Duration, second-flash timing and direction are sampled when a strike starts;
changes to those settings apply to the next strike.
