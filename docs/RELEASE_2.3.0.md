# PhysicsTool 2.3.0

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
