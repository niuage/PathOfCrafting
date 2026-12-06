# Persistent terrain scattering

Use **Terrain Authoring > Scatter** to place ordinary prefab instances on this package's MeshTerrain. Paint a persistent brush region, draw a full-width spline corridor, or scatter inside a closed loop. Curves use the same Unity Splines dependency as terrain paths and water.

## Author a population

1. Open **Tools > Terrain Authoring > Open Authoring**, choose your scene terrain and select **Scatter**.
2. Choose **Create Profile**, then **Edit Profile**. Add prefab assets to **Prefab entries**. Set **Candidate density** and each entry's relative frequency, clearance, scale and placement filters. Profiles are shared assets; **Duplicate Profile** makes independent settings.
3. Choose **Paint**, **Draw Corridor** or **Draw Loop**. Painting previews a density mask and applies it on release. Curves need at least two points for corridors or three for loops; **Enter** finishes and **Backspace** removes the last draft point. **Esc** cancels the current gesture or returns to object selection. **Alt** retains normal Scene View navigation.
4. Select a region in the region list to change its profile, layout seed, density multiplier, corridor width and edge falloff. **Edit Points** supports dragging, insertion with **+**, and deletion of a selected point. With **Auto** enabled, profile, region and owner settings edits update placements after a 0.5-second pause; finish typing with Enter or leave the field, and release any drag first. **Regenerate**, pinned above **Activate in Scene**, applies changes immediately. Turn Auto off for manual updates. The adjacent indicator reads **Up to date**, **Pending…**, **Needs update** or **Fix settings**; hover it for details. Population status, counts and Detach remain at the bottom of the scrolling content. Completed paint, curve-edit and terrain-authoring gestures regenerate immediately.
5. Review the status and achieved population. Errors and safety-budget failures retain the previous complete props. Correct the indicated settings and regenerate.

**Paint** adds influence to the selected brush region, creating one when needed. **Erase** removes influence from that region. **Exclude** paints a persistent owner-wide exclusion affecting every region; hold **Shift** to restore excluded ground. Bracket keys resize the brush. A click makes one dab; strokes are sampled by distance rather than pointer event frequency.

Use the profile Inspector's **+** button to add a fresh prefab entry. New entries start enabled, with relative frequency 1, clearance radius 1, uniform scale 1–1, yaw 0–360°, slope 0–45° and all ground slots allowed. Scale 1–1 retains the prefab's authored size; 0.8–1.2 varies it from 80% to 120%. Profiles created with the initial Inspector may contain zeroed entry settings: check Uniform scale and Ground slots in those existing entries before regenerating.

Corridor width is the full width across the strip, with round end caps and no center gap. Edge falloff fades inward from the corridor or loop boundary. Filled loops must be closed and cannot cross or touch themselves. Use one spline with at most 256 knots per curve region. Curves are adaptively sampled to 0.05 terrain-local-unit accuracy, with a 4,096-segment safety limit. Standard Unity spline tools can also edit the underlying knots and tangents; those edits require Regenerate.

## Density, filters and spacing

Candidate density is attempted placement per projected square terrain-local unit, rather than an exact target count. Prefab relative frequency controls candidate choice. Surface, slope, height, material, obstacle and spacing rules can change final proportions; rejected candidates are not retried with another prefab. Disabled and zero-frequency entries intentionally produce no candidates.

Clearance radius is multiplied by the sampled uniform scale multiplier. All regions on one terrain share spacing checks. The solver uses stable tiled candidates and priority thinning, so unchanged sources regenerate identically and changing density preserves the shared candidate prefix. Priority thinning can leave empty space; this keeps the placement rule bounded and deterministic.

Distances, density, heights and slopes use the terrain's local frame. Translated, rotated and positively uniformly scaled terrain is supported; nonuniform scale and shear are rejected. Grounding uses the actual generated terrain floor triangles, including terraces and rounded geometry, and works with terrain collision disabled. Walls, missing chunks and Void never support props. Material filters follow authored terrain classification, including Crisp Patches, rather than final pixel colors or decorative grass rules. Projected path appearance does not change the underlying authored material classification.

## Obstacles and hand editing

Active, enabled, non-trigger 3D colliders in the terrain's own scene block placement when their layer matches **Obstacle Layers**. The terrain's own generated chunk colliders and its own managed props are excluded. Other loaded additive scenes and in-context Prefab Mode surroundings are ignored. A **Scatter Obstacle** supplies a local box for objects without colliders. The outermost active eligible marker replaces collider checks beneath it.

Obstacle tests use conservative boxes in the terrain's local frame, including cached prefab geometry height after the chosen transform. Use **Override height bounds** for unusual shader-driven geometry. These clearance tests can leave extra space near rotated or irregular obstacles; they do not promise exact visible-mesh intersection testing. Other terrain owners' props are obstacles in the captured snapshot, so cross-terrain results can depend on regeneration order.

Generation controls managed prefab choice and root transforms. Select a generated prop and choose **Detach Selected** before hand editing. Detach preserves its prefab connection, world transform and component overrides, moves it under **Props/Detached**, and adds an obstacle so subsequent generation respects it. Detached props are never regenerated or deleted by the solver. Deleting a managed object directly can be refilled; use Exclude for persistent clearings.

## Undo, saving and export

Successful scatter and terrain-authoring gestures record source and generated output together for one-step Undo/Redo. Automatic settings updates also fold into the source edit when no unrelated Undo action intervened. Escape discards a preview. Source validation or budget failure retains authored intent and the previous complete hierarchy with an error; automatic updates wait for another edit before retrying. Undo/Redo, saving, scene closure, Play Mode and reload cancel pending automatic updates. Undo-restored values do not schedule another update. Auto is an Editor preference, enabled by default. Arbitrary external prefab, obstacle and terrain edits still mark dependent output stale; choose Regenerate to refresh them.

Save the scene or authoring prefab to retain both authored intent and ordinary prefab instances. Native save verifies freshness and can save a coherent stale result. Export and player-build validation refuse stale output and identify the terrain to regenerate. This also applies to Regenerate On Load terrain: saved props have no runtime scatter-solver requirement.

Unity prefab export copies the terrain's persistent Props subtree once, retaining nested prefab connections, gameplay components, component overrides and detached props, while removing scatter bookkeeping. Objects moved outside Props are excluded. GLB remains terrain-only and explicitly reports that props are omitted.

## Performance and scope

Unchanged prefab roots skip transform, metadata and Undo writes. Terrain floor indexes are cached per chunk; unchanged region geometry and prefab bounds are reused. Source freshness fingerprints still inspect actual authored data, including direct edits without change notifications. The faster source-signature schema requires one **Regenerate** for populations completed with the initial schema; seeds, candidate IDs and placement rules are unchanged.

Regeneration reuses completed candidate tiles. Local mask, terrain-sample, corridor and obstacle edits recalculate affected tiles and the nearby spacing competitors, including previously rejected candidates. Broad settings changes, filled-loop boundary edits and unknown surface changes use a conservative wider calculation. Undo, scene reload and asset changes clear transient results; the next regeneration rebuilds them. A failed operation never publishes a partially updated cache or population.

Large spacing calculations use Burst when enabled; small calculations use the managed implementation. Both follow the same placement and comparison-budget rules. Terrain inspection and ordinary prefab creation remain on the main thread. Regeneration and prefab application are synchronous. The default limits are 250,000 attempted candidates, 5,000 accepted managed props and 5,000,000 neighbour/obstacle comparisons. These limits protect the last complete result; they are not performance promises. Ordinary prefab scripts, colliders, renderers and LODs retain their usual costs, so measure representative content before increasing budgets.

Use the [Foliage prefab helper](Foliage.md) to prepare bushes, shrubs and trees with baked leaf cards, then add their prefabs to a Scatter profile. This version has no runtime population generation, GPU population renderer or cross-terrain simultaneous solver. Validation targets Unity 6000.4 / URP 17.4 on macOS; other platforms and release-scale content need separate testing.
