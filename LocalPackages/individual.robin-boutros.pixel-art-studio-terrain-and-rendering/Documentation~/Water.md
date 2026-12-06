# Polygon water

Water is an editable flat surface backed by a closed Unity spline, with a Water Profile. Drawing water never changes terrain. Raise or lower terrain independently; ordinary depth testing hides water behind land. Surfaces may overlap without merging or connection checks.

## Draw water

1. Open **Terrain Authoring > Water** and click **Draw Water Polygon**. You can also use **GameObject > Terrain Authoring > Polygon Water** or **Tools > Terrain Authoring > Water > Draw Polygon** without a terrain.
2. Click outline points in Scene View. The first point sets the horizontal drawing plane; when drawing from a terrain, the first terrain hit supplies its starting height.
3. Click the first point again, or press **Enter**, to close the polygon. **Backspace** removes the last draft point. **Esc** cancels without creating an object.
4. Use the ordinary **Move** tool or **Transform > Position Y** to adjust the water height. There is no separate water-level setting.

Use 3–256 points. Concave outlines are supported. Edges cannot cross, touch another edge, or double back. Invalid outlines show an explanation and keep the previous valid shape. The tool does not check basin containment, terrain availability, Void, or whether the water connects to another surface.

When drawing from a terrain, new ponds are grouped under **Terrain > Water**. The first pond creates the Water parent; later ponds reuse it. Creation preserves the drawn world position and height, and Undo/Redo includes the new parent when needed. Moving the terrain moves its ponds. Water drawn without a terrain stays at the scene root. Existing ponds keep their current hierarchy.

## Identify and rename ponds

New polygons receive the first available scene object name **Pond 01**, **Pond 02**, and so on, including names used by inactive objects. Existing names are preserved.

In **Terrain Authoring > Water > Water in this terrain**, edit a pond's name and press **Enter** or click away to apply it. Each entry shows its world X/Z position and height; **Frame** selects and centers the pond in Scene View, and **Select** opens its Inspector. The list sorts naturally by name.

You can also edit **Pond Name** at the top of the Polygon Water Inspector, or rename the GameObject in the Hierarchy. These all change the same scene object name and support Undo/Redo. Choose descriptive names such as **Village Pond**, **North Marsh**, or **Waterfall Pool**. Renaming a pond does not rename its shared Water Profile. Save the scene or prefab to keep the change.

## Edit the outline

Select the water object and click **Edit Points** in its Polygon Water Inspector.

- Drag a point in the horizontal plane to move it.
- Click **+** at an edge midpoint to insert a point, then drag it into place.
- Select a point and press **Delete** or **Backspace** to remove it. At least three points remain.
- **Esc** cancels the current point move, or exits point editing when no move is active.
- **Finish Editing Points** returns to ordinary object selection. The Move tool changes the object's position and height.

The optional **Point coordinates** foldout offers numeric X/Z coordinates and insert/delete buttons. Creation and point edits support Undo/Redo. Save the scene or authoring prefab normally; mesh geometry regenerates from the saved spline.

### Smooth polygon edges

Enable **Smooth Edges** under **Outline** in the Polygon Water Inspector to use Unity's **Auto Smooth** tangent mode. With smoothing off, the same closed spline uses **Linear** knots for straight edges. Point dragging, insertion and deletion remain the only shape-editing controls; there is no tangent-editing UI.

- **Smooth Edges** switches between Unity Auto Smooth and straight Linear knots. Unity calculates the tangents automatically; there is no separate smoothness or tangent control.
- **Curve Segments** controls mesh detail per spline span, from **2** to **16** (default **6**). Higher values reduce visible faceting and add vertices and triangles; straight spans need no subdivision.

The bright Scene View outline follows the evaluated spline. The dotted outline and its points remain the editable control shape; **+** inserts along that control shape. Smoothing settings and point edits support Undo/Redo, scene/prefab persistence and mesh export. Grass visibility follows the same generated mesh. Edits that would make the sampled spline cross itself are refused with feedback and preserve the previous valid source.

### Existing ponds

Older point-list ponds convert once when loaded. Their point positions become spline knots, and the pond's name, transform, profile, ownership and curve-detail setting remain intact. The former Smoothness value is retired; smoothed ponds use Unity’s standard automatic tangents. Straight ponds keep their exact outline. Smoothed ponds use Unity Auto Smooth, so their shoreline can change from the former corner-rounding shape. If Auto Smooth would cross an old outline, migration retains that pond using Linear knots and shows an explanation; adjust the points before enabling smoothing again.

Save the scene or authoring prefab to persist the migration. The old point list is cleared after conversion and is used only to read older assets. All further edits and mesh generation use the one serialized spline. The water mesh rebuilds when its source changes and reuses its owned mesh; unchanged updates do not resample or triangulate the shoreline.

Water uses world rotation `(0, 0, 0)` and world scale `(1, 1, 1)`, including its parent hierarchy. Change its outline with points rather than Transform rotation or scale. Translation is supported. Overlapping polygons remain independent: there is no automatic polygon union or appearance arbitration. Different profiles at the same height can show a visible transition; use one outline when you want one controlled surface.

## Appearance

Assign a **Water Profile** in the Polygon Water Inspector, or use **Create Water Profile…**. Profiles control shallow/deep colors, opacity, lighting, foam/contact effects, pixel highlights, distortion and reflections. Profiles are shared; duplicate the asset for independent appearances. A missing profile uses the water shader defaults.

New polygon surfaces use scene depth for depth color and foam. **Foam Width** sets the horizontal shoreline band in world units on both authoring polygons and prefab exports. Polygons search eight directions within the configured horizontal width for visible land above the water level. Underwater depth changes cannot seed foam. This uses up to eight additional point depth samples per water fragment, with no shoreline bake or per-frame CPU geometry queries. It is a screen-space approximation: small objects can fall between probes, and hidden or off-screen shores cannot contribute. A flat submerged shelf has no nearby shoreline and does not receive shoreline foam across its entire surface. The outer edge of an arbitrary polygon remains an authored cut. **Intersection Width** independently controls scene-depth contact thickness around intersecting terrain and objects. **Maximum Contact Distance** caps that contact foam's horizontal spread in world units (default **0.5**), preventing wide white patches on shallow banks. It shares the same bounded search as the shoreline band. Flat submerged shelves receive no contact foam away from a visible intersection. Set Maximum Contact Distance or Intersection Width to **0** to disable contact foam; Foam Width independently controls the shoreline band. Set both widths to **0** to disable all foam.

Foam uses separate front-surface and back-face depth captures so grass blades and leaf cards do not create foam outlines or interrupt the bank behind them. The back-face capture rejects suspended solids whose underside is still in front of the water plane, preventing elevated props and fountain bowls from creating false shoreline bands. This adds two depth-only draw stages per water camera when foam is enabled, and at most one extra back-face depth sample for each above-water probe hit. Solid terrain and props contribute through their shader's `DepthOnly` pass; the package's grass and leaf shaders omit that pass. Custom solid shaders need a `DepthOnly` pass to generate foam. Suspended props need a closed mesh with correctly wound faces for underside rejection; open terrain continues to use the visible shoreline. The captures retain only the nearest surfaces, so overlapping or hidden geometry can omit a contact. Grass still occludes water normally, and refraction continues to use the actual visible scene depth.

Highlights support density, maximum length, length variation/animation, permanent fraction and independent speeds. **Cycle Speed** controls how often non-permanent highlights appear and disappear. **Length Animation Speed** controls how quickly individual highlights grow and shrink when **Length Animation** is above zero, including permanent highlights. Setting either speed to **0** freezes only that effect. The pixel renderer snaps highlights to its final pixel grid. Distortion affects refraction and optional planar reflections. Planar reflections render another camera and should be budgeted accordingly; reflection quality can be reduced or disabled per profile.

**Foam Motion** gently retracts and returns the edge within **Foam Width** (shoreline) or **Intersection Width** (scene-depth contacts), retaining crisp edges. **Foam Scale** sets patch frequency; **Foam Speed** sets pattern drift in world units per second. Set Motion to **0** for the original static edge, or Speed to **0** to freeze the varied pattern. A zero foam/contact width still disables that foam.

**Gentle Waves** adds two broad crossing wave patterns to the surface normals. **Wave Strength** controls their effect on lighting, reflection and refraction; **Wave Length** is the main crest spacing in world units; **Wave Speed** is travel in world units per second; **Wave Direction** sets world-space travel (0° = +X, 90° = +Z). Set Strength to **0** to disable waves, or Speed to **0** to freeze their shape. These are visual surface waves: the mesh stays flat, preserving shoreline contact, overlap and grass cutoff behavior. Reflection Distortion and Refraction Strength still control how strongly the waves bend each image.

**Animation Rate** applies to highlights, foam, waves and distortion together: the default **8** gives stepped motion suitable for pixel art; **0** uses continuous motion. All patterns use world coordinates so adjacent sections with the same profile remain seamless.

Planar reflections capture terrain and objects over the viewing camera's Background color. They omit the skybox so its horizon does not produce a stripe across the water. The profile's Reflection Tint also colors this capture.

## Set up rendering

Water needs the existing **Water Renderer Feature** on the renderer used by the camera. The material uses its dedicated water pass.

1. Expand **Rendering** on the Water page, or use the Polygon Water Inspector's setup feedback.
2. Click **Enable Water Rendering** when available. This adds or enables water on every unique supported renderer in the current Quality/Graphics pipeline, preserving other settings and features. Renderer assets must be editable under `Assets`.
3. Use Unity 6000.4 / URP 17.4, a Forward Universal Renderer, RenderGraph enabled, MSAA disabled and a base Game camera. Ensure its culling mask includes the water object's layer.

The pixel-renderer integration retains outlines, atmosphere, foreground foliage, animated distortion and camera-specific planar reflections. Windows/D3D11, other graphics APIs, standalone player release coverage, camera stacking, XR, deferred rendering and Forward+ require separate validation; the current development checks run on Metal.

## Grass and export

**Water Profile > Shoreline Grass > Grass Submergence Depth** controls how far below the water surface grass roots can remain visible, measured vertically in world units. The default **0.5** keeps grass in the first half-unit of shallow water; deeper roots inside the mesh footprint are hidden. **0** restores the immediate submerged-root cutoff. A 0.001-unit tolerance prevents flicker at the cutoff. Missing profiles also use 0.5.

Authored grass rules and placements remain intact. Changing this depth, or moving, disabling or removing water, updates visibility without rebaking terrain or grass. Overlapping surfaces apply their own profiles; any surface deep enough to hide a root wins. Terrain edits do not rewrite polygon points or rebuild the water mesh. Existing Burst grass preparation/filtering and cached attributes remain in use.

Terrain-created polygons remember their terrain for Unity prefab export. Export bakes persistent mesh/material assets and standalone water registration; it does not retain the point authoring component or add water colliders. GLB remains terrain-only. Polygon water created independently can be saved in its own authoring prefab normally.

Only the polygon workflow and its static prefab exports are supported. Both use scene depth for foam and depth color; water meshes do not carry precomputed shoreline distances or bed depths. The bundled pond sample contains an editable polygon. The removed basin implementation remains recoverable on the `codex/water-v0` branch.
