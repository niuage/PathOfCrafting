# Volume lights and fireflies

![Volume lights demo](VolumeLightsPreview.png)

`Pixel Art/Volume Light` reconstructs visible opaque surfaces from the camera depth texture, reads their world normals, and shades them inside a spherical radius. A second pass draws a depth-clipped halo. This is a stylized screen-space approximation of deferred light volumes, compatible with the package's forward URP renderer. It does not create Unity Lights or allocate per-light shadow maps.

## Setup

1. Use a camera renderer with an active **Pixel Renderer Feature**, with **Volume Lights** enabled.
2. Choose **GameObject > Pixel Rendering > Volume Light** or **Firefly Lights**.
3. Position the volume. A unit cube's world scale is its light diameter. Keep scale uniform, positive, and avoid static batching. The cube is only a bounding volume; its faces are never visible.
4. Duplicate the assigned material into your Assets folder to customize it. The package materials are shared defaults.

Lighting and halos render before water, regular transparency, pixel outlines and the final upscale. They work in Scene View and Game View. They require opaque depth and normals, even when outlines are disabled. Water/reflection service cameras are excluded by the pixel renderer. Other transparent surfaces do not receive this light. Grass and generated leaf cards receive volume lighting at their visible animated surfaces through a dedicated receiver-normal pass. They also occlude hidden surface lighting and halos using visible opaque depth. Their exclusion from outline depth/normals is preserved; no foliage rebake is required.

## Material controls

- **Light Color / Intensity:** HDR color and local surface contribution. Particle color and alpha multiply both the light and halo.
- **Light Blending:** Additive adds colored illumination even to dark surfaces; ModulateScene multiplies the existing scene color before adding it back, preserving more of its surface color. It cannot brighten a perfectly black surface. Neither mode reconstructs physical albedo or a full deferred BRDF.
- **Light Bands / Halo Bands:** independent quantization; zero gives a smooth gradient. Fractional slider values round to whole bands. More bands retain more subtle light, while very few bands can remove dim outer regions.
- **Falloff / Normal Wrap:** radial falloff and softened surface facing. Normal Wrap zero prevents light from wrapping onto surfaces facing away.
- **Edge Highlight:** boosts illumination where neighboring depth normals differ, before the existing adaptive outline compositor. This is an edge accent, not a change to the outline renderer's own detection settings.
- **Halo Blending:** Additive stacks glow energy; Screen softens it over already bright pixels.
- **Halo Radius:** fraction of the light radius. Halo falloff, bands and intensity are independent of surface light. Opaque foreground depth clips the view ray's chord through the halo sphere.
- **Enable Depth Ray March:** optional screen-space shadowing, disabled by default. Samples, bias and thickness trade speed against leakage and false self-shadowing. Shadows only use visible camera depth: offscreen, hidden, transparent and very thin blockers can be missed. This does not replace shadow maps.

## Particles

The creation menu makes a normal Unity Particle System using a cube mesh. Particle size is the light diameter. The preset uses CPU mesh batching, so lights move with individual particles without creating a GameObject or Light per particle.

The preset enables **Particle Center + Size Streams** on its material. Renderer streams must be exactly **Position, Color, Center, Size.X**, with no UV stream. The material inspector has a **Configure Selected Particle Streams** button. It configures this CPU-batched path and disables mesh GPU instancing. Keep emitter scale at one and use uniform particle size.

The shader also contains a procedural mesh-instancing variant using URP's standard particle instance layout. Custom instanced data layouts are not supported by the preset; keep the supplied stream configuration for the validated path.

## Cost and limitations

Volumes restrict fragment work to their projected bounds. Overlapping large volumes still cause overdraw, and the light and halo each draw a pass. The depth/normal prepass has a camera-level cost. A separate full-resolution receiver-normal target and foliage draw pass supply lighting normals without introducing foliage outlines. Non-MSAA cameras sample their existing visible depth attachment directly; MSAA cameras additionally resolve visible opaque depth for foliage occlusion without replacing the outline depth texture. Shadows add up to 32 depth reads per lit fragment and should generally stay off for dense fireflies. There is no fixed millisecond or light-count performance claim: profile the target hardware and actual camera resolution.

Opaque surfaces need matching URP depth and normal passes to receive accurate volume surface lighting. The package's grass and leaf shaders provide a dedicated PixelLightReceiver pass with the same geometry, wind and alpha clipping as their forward pass. Other forward-only shaders without this pass retain native shading and supply occlusion through visible opaque depth. Additive lighting can wash out texture detail; lower intensity or use ModulateScene when appropriate. This implementation does not support XR-specific particle validation, negative/nonuniform volume scaling, or deferred renderer GBuffer material reconstruction.

## Validation

`PixelLightRenderTests` renders through a temporary forward URP pipeline and the real Pixel Renderer Feature. It checks the spherical boundary, stepped falloff, color, opaque halo occlusion, visible depth shadows, distinct particle centers and alpha, and a perspective camera inside the volume. It restores pipeline settings and closes its preview scene and removes its temporary particle object afterward.

Verified in Unity 6000.4.0f1 on 2026-10-29: the volume integration test, foliage occlusion regression, three existing outline tests, and the water pixel-grid integration test passed (six targeted tests). The original demo was also checked live in Play Mode for frame progression and changing particle positions, then stopped. Player-build performance has not been benchmarked.

`PixelLightFoliageTests` checks nearby foliage lighting reception and foreground alpha-cutout occlusion with the generated leaf shader and both real grass shaders, including GPU instancing, orthographic/perspective cameras, and MSAA.
