# Changelog

## 2.3.6 (Unreleased)

### TotK Map Editor

- Browse Sky, Ground, Depths, and Shrines from the section map. Highlight sections changed by a mod and jump to locations such as the Spirit Temple and Construct Factory.
- Edit Static and Dynamic placement files in YAML and save them to a mod folder. Chest contents and mimic textures can also be changed directly in the actor panel.
- Use **Restored region** to compare supported areas before and after story events, including Rito Village, Zora's Domain, Korok Forest, the Lightning Temple, and the Thunderhead Isles. Hyrule Castle's Sanctum has separate encounter previews.
- Fixed missing Hebra cave geometry and gaps in water surfaces. **Back** now cancels an in-progress section load.

### BotW Map Editor

- Open all four Divine Beasts and preview their water, wind, volcanic, and electrical effects.
- Added puzzle-specific Korok animations, including ground and flying poses. Fixed overlapping ancient pillars at Hyrule Castle.
- Preview saved collision and generate missing baked collision for supported Wii U overworld actors. Export placements to a Cemu mod folder first.

### Rendering and Performance

- Added particle previews for both games. Normal mode shows effects such as waterfall spray, shrine energy, Malice, Gloom, and Lightroots. Performance Mode skips particles and uses simpler materials.
- Added distinct TotK surface and sky lighting, Depths terrain and lighting, and regional effects such as the Thunderhead Isles storm. Improved water, lava, sand, and lighting across the five temples.
- Reduced draw calls with GPU instancing and batching in both map editors. Distant BotW terrain now uses fewer triangles while preserving tile borders. Picking, collision, and exports still use the original geometry.
- Reduced memory allocations during cloth simulation and texture decoding. Loading multiple layers of the same TotK texture now reads the source file once per model document.

### Cloth and Support Bones

- Improved skeleton matching when converting TotK armor to BotW.
- Added **Review BotW compatibility** to the converter. Check for neck and hair deformation risks, compare support-bone rest poses against a matching model, and review response curves. Only fixes you select are applied.

## 2.3.0

### BotW Map Editor

- Added an interactive overworld map for Wii U and Switch dumps.
- Added named shrine icons to the map and Shrines tab, including the Final Trial. Mod highlighting shows changed shrines in glowing blue and untouched shrines in orange.
- Add, rename, duplicate, delete, and transform actors with undo and redo. `Shift+D` duplicates the selection; pressing an axis twice after `G` or `R` uses the actor’s local axis.
- Added a full-document YAML editor for Static and Dynamic placements.

### Collision and Export

- Supported baked collision follows actors when moved, rotated, scaled, duplicated, or deleted, including moves across section boundaries.
- Wii U exports automatically prepare loose MainField files in the mod’s AoC folder.
- Fixed chest contents in-game and added save flags for new chests and enemies.

### Rendering

- Improved terrain blending, snow, lava, and directional water flow. Wii U actor textures now use their original mipmaps.
- Improved shrine lighting and added dungeon-specific monk poses. Corrected corrupted Naydra’s materials and pose.

### Icon and Actor Tools

- Added side-by-side icon comparison with vanilla or custom references.
- Improved TotK armor dyes, NPC equipment previews, and compressed OoT model and animation loading.

## 2.2.2

### Icon Tool

- Added an Icon Tool for BotW and TotK actors, including actors without physics.
- Export icons as PNG, BotW `.sbitemico`, or TotK `.bntx` / `.bntx.zs`, directly to a mod or folder.
- Includes item capture presets, armor poses, mannequin props and mesh visibility controls.
- Supports armor dyes, with batch export for all colors.
- Supports custom presets, character mannequins and BFSKA pose imports.
- Includes gravity simulation for cloth and hair.

### Actor Preview

- Equipment dropdowns now use item names, alphabetical sorting and keyboard jumping.
- Removed duplicate armor upgrades that use the same model.
- Added BotW arrow-type selection.
- Added closed states for stowed weapons and synchronized bow/Ancient Arrow animations.
- Added the Ancient Arrow's blue blade effect using native effect data.
- Added automatic playback of `_auto` material animations.
- Switching animations during playback now continues playing.
- Equipped/stowed switching no longer requires rebuilding the entire actor preview.
- Improved timeline scrubbing responsiveness.
- Added hover highlighting to the viewport axis controls.
- Emission is enabled by default; particles and colliders are hidden by default.

### Rendering

- Integrated Killz's reverse-engineered TotK material shaders, with compatibility rendering for unsupported materials.
- Improved animated texture transforms, material bindings and icon shadow rendering.
- Improved TotK icon lighting without changing BotW's palette.

### Credits

Special thanks to **Killz** for reverse-engineering and sharing the BotW and TotK shaders.


## 2.2.1

- Added pose-based editing for BotW support bones and TotK helper bones, with live previews, captured poses, response testing and undo/redo. Detailed connections and curves remain available under Advanced.
- Added experimental OoT support: actor browsing, textured models, animation playback, read-only all-cloth previews and cloth/helper-bone simulation.
- Added OoT cloth and helper editing, including particles, triangles, bone positions, constraints, colliders, helper connections and response-curve keys.
- Added experimental cloth conversion between OoT, BotW and TotK, with warnings for settings that cannot be carried across.
- Expanded Map Editing with TotK MainField terrain, textured ground, water, caves and wells, plus linked-actor lines when Actor origins is enabled.
- Added placement-only map editing and a searchable Add Actor menu with Static/Dynamic destinations, model previews and undo/redo. Baked collision remains unchanged.
- Separated Map Editing from Collision, filtered map files without actor placements, protected oversized MergeParts geometry and changed shrine scaling to Shift+S.
- Added BotW GameROMPlayer equipment viewing with armor, weapons, sheaths and quivers, using BFRES material-hiding rules.
- Added a BotW/TotK actor physics selection and export menu.
- Integrated Killz's reverse-engineered BotW shaders. Thank you to Killz for sharing the shaders and approving redistribution.
- Corrected BotW material UV selection, skin shading, texture color space and shared armor textures; fixed support-bone deformation on armor such as Snowquill (009).
- Changed the 30/60 FPS setting to control viewport updates while animations retain their game-specific playback rates.

## 2.2.0

- Added an experimental TotK shrine editor with a searchable scene browser, textured models, WASD camera controls, adjustable camera speed and automatic loading of matching scene and collision files.
- Added shrine actor movement, rotation, scaling, duplication and deletion, including multi-selection, undo/redo and matching updates to supported collision. Edited shrines save to a separate mod folder.
- Added editing for existing GroundControl groups and movement settings, with checks for mismatched actor and collision links.
- Added BPHSC editing for existing collision bodies, group bindings, actor links and water. Creating new BPHSC collision geometry is not supported yet.
- Moved collision tools into the main window with Back navigation, and kept the empty viewport hidden until a file is loaded.
- Added a BPHYSICS editor with searchable cloth slots, wind and attachment settings, duplication, reordering and undo/redo.
- Improved BotW wind previews using BPHYSICS settings. Made exported wind settings account for cloth mass to reduce excessive wind on lightweight converted cloths.
- Added BPHCL cloth fitting, matching bones to a loaded model and bone-branch resizing. Particles and constraints update together without changing bone scale values or particle masses.
- Added All at the top of the editor's cloth dropdown for resizing an entire file, with adjustable XYZ factors and undo/redo.
- Made individual cloth resizing create separate copies of shared colliders when needed.
- Fixed BPHCL colliders changing position when simulation starts.
- Fixed simulation and collider deletion for BPHCL cloths with more than 31 colliders.
- Added actor exports for BFRES models, cloth, helper/support bones and BotW BPHYSICS, including loaded equipment.
- Added animation BFRES/SBFRES loading in the actor viewer, with imported animations kept when swapping Link's equipment.
- Fixed support/helper bones with a Link: prefix not binding to the model.
- Fixed repeated Delete/Enter after removing cloths.
- Added remembered window position and size, Maximize on startup and safe repositioning when a monitor is disconnected.
- Updated the editing documentation and translations.

## 2.1.0

- Added Textured, Wireframe and Edged Faces display modes for imported models and actor previews.
- Replaced Hide cloth with independent Particles, Bones and Colliders visibility controls.
- Fixed G/R/S shortcuts after selecting particles, bones or colliders from the editor list, without needing another viewport click.
- Added FBX export for individual HKCL cloths, including the skeleton, particle mesh and separate bone-attached colliders.
- Added Match bones to model for HKCL, with selectable bones, particle and constraint fitting, and undo/redo. Cloth bone edits now leave the loaded BFRES unchanged outside simulation.
- Fixed cloth jitter and unstable simulation while dragging the animation timeline. Playback and simulation now resume cleanly when scrubbing ends.
- Added a Weapons tab for Link, with swords, longswords, spears, shields and bows, drawn or stowed placement, matching sheaths, quivers and arrows.
- Simplified armor choices to their numbers, sorted them numerically, and made typing a number jump to that armor.
- Improved TotK helper-bone motion and cloth alignment in bent-leg poses, including Link's equipped tunic. Fixed helper ordering and preserved helper poses when starting cloth simulation.
- Fixed equipped Player hair and tunics failing to follow animation or simulate correctly when cloth bone names include a namespace.
- Added compressible-link simulation support, fixing skipped hair cloth on the default Player head.
- Added default armor when opening TotK's Player actor, with separate head, upper-body and lower-body armor choices. Equipped pieces bring their textures and physics, respect hidden body parts, and keep the current camera and animation frame when swapped.
- Fixed TotK actors loading unrelated cloth and helper-bone variants together, which could pull accessories away from their attachment points and slow down the viewport.
- Improved cloth and collider drawing performance in actor viewing and editing, including smoother camera orbiting with many cloths visible.
- Added bone-branch resizing with a live XYZ scale popup, optional collider resizing, and undo. Bone positions, particles and constraints resize together without changing bone scale values.
- Fixed body meshes crumpling during simulation when a BFRES contains multiple skeletons with different resting poses.
- Fixed switching cloths moving the model when their skeletons have different proportions, and kept the camera in place when using the cloth dropdown.
- Fixed imported models appearing below or offset from their cloth when their skeletons use different origins.
- Added Fit cloth to bones to reshape HKCL particles and rest constraints after editing simulation bones.
- Reduced default BPHYSICS sub-wind speed and balanced general wind settings against vanilla armor profiles.
- Kept the original filename when converting between physics formats.
- Made Wii U the initial HKCL conversion target and remembered the last successfully used platform.
- Added BPHYSICS export with editable wind settings and TotK actor reaction inspection, including matching base bones and selectable reaction frequencies.
- Used the searchable actor browser to choose TotK cloth reactions instead of a file picker.
- Updated the editing documentation and translations, and moved Shortcuts directly after Start here.

## 2.0

### Interface

- Updated the UI to Avalonia while keeping the familiar editor layout.
- Improved the light and dark themes, window sizing and readability.
- Grouped Save, Export and Convert under File, and simplified the donor controls.
- Added drag-and-drop support for physics files.
- Expanded French, Spanish and Japanese translations, including all in-app documentation and constraint descriptions.
- Added searchable documentation covering cloth editing, constraints, colliders, helper bones and shortcuts.

### Cloth and Bone Editing

- Added blank cloth creation for BotW and TotK, with tools to place particles and add constraints and triangles.
- Expanded BPHCL particle editing, including adding, deleting, copying and pasting particles in supported cloths.
- Added editing for supported constraint lengths, stiffness and movement limits, with descriptions of each constraint type.
- Improved multi-selection, copy/paste, mirrored paste and undo/redo for particles, bones and colliders.
- Added whole-cloth mirroring for supported cloths and corrected several left/right alignment issues.
- Added Attach to Bone and a Particles follow bones toggle. Colliders also follow edits to their bones and parent bones.
- Added bone rotation editing in radians.
- Fixed moved particles returning to their old positions when simulation started.
- Fixed the Fixed checkbox needing two clicks and constraint buttons staying disabled after simulation stopped.

### Helper Bones and Ragdolls

- Expanded support/helper-bone editing with group creation, duplication, mirroring, reordering and deletion.
- Added individual helper deletion, connection editing and new response curves for supported helper types.
- Added a live curve graph, named driver bones and response presets to make helper behavior easier to adjust.
- Added helper previews alongside model animations.
- Expanded ragdoll editing with bone pose changes, multi-selection transforms and skeleton alignment.
- Added ragdoll motion previews with wind controls.

### Simulation and Conversion

- Fixed actor animations changing when simulation was enabled, including Kass's body and foot movement.
- Fixed BotW cloth particles and colliders drifting out of alignment with animated models when simulation was off.
- Greatly improved cloth and helper-bone simulation, bringing their behavior closer to the games.
- Added TotK cloth simulation previews for supported BPHCL files.
- Improved capsule collisions and fixed gaps between the displayed collider shape and its simulated surface.
- Improved wind controls and animation-loop handling, and reduced actor-preview lag.
- Improved cloth conversion between HKCL and BPHCL, including particle mass, cloth softness, bending and collision behavior.
- Improved conversion of long cloth pieces such as scarves, ribbons and parasail trails.
- Improved conversion between BotW support bones and TotK helper bones.
- Added mixed-format donor merging between HKCL and BPHCL.

### Models and Actors

- Added BotW and TotK actor browsing with separate game folders, search and cloth/helper-bone filtering.
- Opened actors in the main viewport, with mesh visibility controls and animation playback.
- Added BFRES/SBFRES model and animation loading, including companion textures and TotK TexToGo textures.
- Improved BotW and TotK material previews, texture placement and actor-specific appearances.
- Fixed missing clothing on some TotK actors and red grayscale textures, including Purah's hair.
- Added an Emission toggle, disabled by default.
- Fixed TotK particles staying behind during model animations.

### Viewport and Collision Tools

- Added a timeline with scrubbing, play/pause, looping and 30/60 FPS playback settings.
- Improved camera navigation, smooth axis-view transitions and Frame Selected zooming.
- Fixed the grid moving or changing spacing with the camera.
- Added translucent collider surfaces and clearer bone rendering.
- Improved move, rotate and scale controls, with colored axis guides and Shift+axis plane constraints.
- Fixed undo/redo moving the camera or losing multi-selection.
- Added a collision workspace for importing meshes, generating collision, previewing it in 3D and exporting geometry.
- Added TotK polytope collision generation with material choices, separate shapes and scale/offset controls.
