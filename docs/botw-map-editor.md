# BotW Map Editor

Map Editing now asks for BOTW or TOTK. TOTK opens the existing map workspace.
BOTW opens an in-window MainField section browser, followed by an actor list,
viewport, and placement inspector. No separate section windows are created.

## Resources

Choose a merged Switch romfs (base and update already combined), or the parent
folder containing the Wii U base game, update and DLC title folders. Wii U
title IDs and versions are read from code/app.xml; DLC takes priority over
update, then base. An optional mod overlay takes priority over game files.
Direct content/romfs folders are also accepted. A parent with a Wii U title set
and a separate Switch folder uses the Wii U set, not a mixture of platforms.
The source lookup follows the improved Ice Spear fork, including loose maps,
AocMainField.pack, TitleBG.pack, and empty-pack overrides.

## Editing

- The section browser uses the game's MapTex1 map tiles. Click to mark the
  entry position, then open the section (or double-click). Wheel zooms and
  dragging pans the map. The section opens in the same workspace at that X/Z.
- Select actors in the list or viewport; use the search field to narrow the list.
- Edit position, rotation, and scale in the inspector, or use G/R and Shift+S in
  the viewport. After G or R, tap X/Y/Z once for world space, twice for the
  selected actor's local space, and a third time to clear the constraint.
- Right-drag looks around; WASD moves the camera. The speed slider adjusts travel.
- Sky toggles the daylight background without changing material lighting.
- Undo and redo retain the camera. Actor origins can be shown for logic-only actors.
- Export placements writes Static and Dynamic SMUBIN files to a separate folder.
  Unknown BYML fields, links, rails, endian order, and compression are preserved.
  Unedited sources are returned byte-for-byte.

## Current Boundaries

This is a placement-editing first pass, not the complete Ice Spear editor.
Terrain now uses Ice Spear's texture-array/triplanar shaders, native 256x256
height and material grids, detail normals, and stitched tile edges. Water uses
the fork's shoreline clipping, sparse parent-tile fallback, animated ripples,
depth intersection, and screen-space reflection pass. Actor materials use the
existing Killz BotW shader renderer, including native MaterialAlb/MaterialCmb
array bindings and split texture archives. The daylight background and material
reflections use Ice Spear's sky palette, with a fixed world-space sun direction.
This is an outdoor preview, not the native weather/time-of-day simulation.
The field shaders are the improved Ice
Spear preview implementation, not a claim of exact game rendering parity.

Section terrain selects available tiles down to 62.5 metres, with coarser
sparse-tile fallback. Height grids retain all 256x256 authored samples unless a
cheaper triangulated grid stays within 5 cm of the source samples. Grid selection
is independent of the camera, and shared borders use the coarser vertex spacing
even when adjacent tiles have the same world size. This avoids metre-grid
resampling changing the intersection of grass and placed cliff meshes.
Terrain and native actors use the same explicit view/projection matrices;
projection is not recovered from a world-space combined matrix during map draws.
Map color and refraction snapshots now retain linear HDR radiance in RGBA16F.
Native refraction removes only the host exposure when reading scene color; it
no longer tries to invert a clipped display-encoded RGBA8 snapshot. The emission
control does not scale refracted scene color. Sky, terrain, fallback materials,
and lake-water colors are converted to linear space before scene blending.
Tone mapping and display encoding occur once, after the translucent pass.

Wii U actor texture families now pair matching `Tex1` base images with the
authored `Tex2` mip chain. The renderer uploads those levels without regenerating
them, retaining linear emission masks and sRGB albedo encoding. A replacement
base texture does not inherit mip data from another source root. Missing mip
resources use generated mipmaps; invalid resources also report a diagnostic. Switch
BNTX mip-chain decoding is not covered by this change.

The distant-shrine audit found that `DgnObj_DungeonEntrance_A` uses bilinear
within-level filtering, point mip selection, and zero LOD bias. Its native
material graph deliberately increases emission with view depth: color3 computes
`clamp(depth * 0.002 - 0.1, 0, 1)` and color4 multiplies the animated color by
`20 * color3 + 1`. Those values are preserved. Authored and generated emission
mips differ spatially but have similar average mask values; replacing the mip
chain alone does not resolve the distant glowing-blob problem.

Read-only inspection of the update's `Bootup_Graphics.pack` located
`Shader/uking_mat.product.sbfsha` and the nested
`System/KSys/U-King.Cafe_Cafe_GX2.release.ssarc`. Its
`uking_pass_shader.sharcb` includes `hdr_compose`, `cExposure`, and `cBloom`;
the material archive exposes `gsys_gbuffer_emission`. These establish a separate
native composition path. The original (Clarity-disabled) Cemu translation of
`37040a485a29d54e_00000000000003c9_ps` supplies the HDR tone curve: blend
luminance-preserving exponential compression with per-channel exponential
compression, weighted by squared compressed luminance. This replaces the
preview's invented 0.75 highlight shoulder. The native saturation/color-grading,
weather attenuation, and bloom stages are not reproduced. The actual
`gsys.bgmsconf` has `create_auto_exposure=0`; automatic exposure must not be
introduced as an alleged native correction. It enables HDR, linear lighting,
color correction, and final antialiasing.
Read-only Wii U executable tracing at `03976c08` found that the emission
attachment aliases the supplied scene-color target; it does not justify
clamping material emission to one. `WorldMgr/normal.bwinfo` contains per-palette
exposure and lighting values, not a universal emission-reduction factor.
No material gain reduction, distance fade, or bloom blur was added.

The matched 200-metre shrine captures still contain strongly saturated emissive
pixels after this composition correction. The remaining distant glow is not
resolved, and the new HDR path must not be reported as full in-game parity.

Additional read-only checks: native target allocation at `03a068f0` takes its
HDR format from manager offset `+0x14`, configured by `039b0848`. Format `0x1a`
maps through `03b485b8` / table `1047ed60` to GX2 `0x816` (packed floating-point
RGB), whereas the non-HDR fallback `0x22` maps to GX2 `0x19`. There is no evidence
for clamping emission to UNORM before composition. The exact shrine G-buffer
shader confirms the authored view-depth emission boost. Its Far textures also
contain nonzero coarse-mip masks, so substituting Far assets is not a supported
bleed fix. The activated `OpenWait` AS contains only its type-62 material track,
not a missing mesh-visibility track. An experimental post-tone-map edge filter
reduced bright-pixel counts but visibly retained the glowing base; it was removed
rather than shipped as a fix. Native atmosphere uniform preparation and runtime
color/exposure composition remain unresolved. Diagnostic captures do not prove
that the native game produces the same distant footprint.

Terrain editing, dynamic LOD streaming, native weather and game
effects are not part of this port yet. Water can reflect only visible scene
geometry, with the fork's sky fallback for off-screen reflections.

Export updates supported baked collision for actor transforms, duplication, and
deletion. Actors moved across section boundaries export to their destination
section. Export does not rebuild the navigation mesh.

## Verification

The checks cover both endian orders, compressed/uncompressed SMUBIN, source
isolation, unknown fields/links/rails, overlay precedence, undo/redo and export.
The --botw-terrain checks cover water masks, shoreline clipping, parent-tile
resampling, terrain seams/T-junctions, map coordinates, and dump discovery.
The real D-5 fixture is also exercised through the Avalonia/OpenGL viewport
for both Switch and layered Wii U sources, including placement controls,
camera retention, animated water, map tiles and compact layout captures.
I-4 additionally covers the Zora landscape array materials, sky toggling and
warm-frame rendering. Picking checks cover hidden meshes, terrain occlusion,
water exclusion, stable nearest hits and cached bounds after placement edits.
With `PHYSICSTOOL_BLEND_CHECK=1`, the I-4 GPU check captures placement `493fdce4`
(`FldObj_RockZoraCliffWall_A_02`) and nearby waterfall foam at three distances and
paired camera angles. It also verifies that emission controls leave isolated
refraction unchanged. `PHYSICSTOOL_NATIVE_TERRAIN_CHECK=1` adds a diagnostic
comparison against unmodified native height grids around that placement.
With `PHYSICSTOOL_EMISSION_CHECK=1`, the D-5 GPU check isolates an activated shrine,
freezes its material animation, and captures emission on/off pairs at 30, 80,
200, and 500 metres without compiling new shaders. This is a diagnostic capture,
not an assertion that distant emission already matches the game. The native
texture audit checks all sixteen shrine textures for unchanged base pixels,
color encoding, mip counts, and level dimensions. The synthetic shader GPU test
uses intentionally different base/mip colors to catch accidental regeneration.
It also verifies that HDR scene snapshots retain radiance above one, the resolve
matches the native tone-curve formula, and a bright texel cannot bleed into its
black neighbour during the final resolve.

Static scenes batch repeated material bindings, cache shader-source preparation,
and update camera/lighting uniforms once per program per pass. Water stops
requesting frames when no water mesh is visible. The bounded shader cache evicts
the least recently used program rather than repeatedly replacing its newest one.
Dense views still submit many
draw calls, and first use of a new shader variant can pause while the GPU driver
compiles it; these are not yet an instanced renderer or an asynchronous compiler.
