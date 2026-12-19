# PhysicsTool 2.3.6 (Unreleased)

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
