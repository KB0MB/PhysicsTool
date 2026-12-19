using System.Numerics;
using HKCLTool;

namespace PhysicsTool.Core;

internal enum TotkSkyLayer { Surface, Islands, Depths, Interior }
internal sealed record TotkSkyAssets(TotkSkyLayer Layer, VisualModelTexture? Sun = null, VisualModelTexture? Clouds = null,
    VisualModelTexture? Gloom = null, VisualModelTexture? Veins = null, bool WindStorm = false, bool LightningTemple = false,
    IReadOnlyList<TempleBeam>? Beams = null, ThunderheadWeather? Thunderhead = null, IslandEffects? Effects = null,
    TotkPtcl? Particles = null);

internal sealed record IslandEffects(IslandEffects.Cloud[] Clouds, IslandEffects.ClearZone[] Zones, IslandEffects.Ring[] Rings)
{
    internal readonly record struct Cloud(Matrix4x4 Transform, bool Single);
    internal readonly record struct ClearZone(Matrix4x4 Local, float Strength);
    internal readonly record struct Ring(Matrix4x4 Transform, float Speed, bool Finish);

    internal static IslandEffects? From(IReadOnlyList<ShrineActor> actors, IReadOnlySet<int>? hidden = null)
    {
        List<Cloud> clouds = [];
        List<ClearZone> zones = [];
        List<Ring> rings = [];
        foreach (var a in actors)
        {
            if (hidden?.Contains(a.Index) == true) continue;
            var world = a.WorldTransform;
            switch (a.Name)
            {
                case "ChallengeChainRing" or "ChallengeChainRing_Last":
                    rings.Add(new(world,a.OrbitSpeed,a.Name == "ChallengeChainRing_Last"));
                    break;
                case "Ef_CloudRestrictedArea_01" or "Ef_CloudRestrictedArea_02" or "Ef_CloudRestrictedArea_03" or "Ef_CloudRestrictedArea_04":
                    if (Matrix4x4.Invert(world,out var local)) zones.Add(new(local,a.CloudDisappearRatio));
                    break;
                case "Ef_CloudPlacementArea_01" or "Ef_CloudPlacementArea_02":
                case "Ef_Cloud_Single_01" or "Ef_Cloud_Single_02":
                    // Placement areas specify their full dimensions in metres.
                    // Singles instead scale a small cloud or a broad wisp.
                    var radii = a.Name switch
                    {
                        "Ef_Cloud_Single_01" => new Vector3(42,19,34),
                        "Ef_Cloud_Single_02" => new Vector3(58,12,32),
                        _ => new Vector3(.5f)
                    };
                    if (MathF.Abs(world.GetDeterminant()) > 1e-8f)
                        clouds.Add(new(Matrix4x4.CreateScale(radii)*world,a.Name.StartsWith("Ef_Cloud_Single_",StringComparison.Ordinal)));
                    break;
            }
        }
        return clouds.Count + rings.Count == 0 ? null : new([..clouds],[..zones],[..rings]);
    }
}

internal sealed record ThunderheadWeather(VisualModelTexture? Water, bool Restored, Matrix4x4[] CloudVolumes,
    Vector3[] Conductors, Matrix4x4[] Outlets, Matrix4x4[] Splashes, Vector3 CloudOrigin)
{
    internal Vector3? StrikeAt(float seconds) => Restored || Conductors.Length==0 ? null :
        Conductors[(int)(seconds/8)%Conductors.Length];

    internal float RainAt(Vector3 eye)
    {
        if (Restored) return 0;
        float rain=0;
        foreach (var local in CloudVolumes)
        {
            float r=(Vector3.Transform(eye,local)*new Vector3(1.35f,.77f,1.04f)).Length();
            float f=Math.Clamp((1.18f-r)/.49f,0,1);
            rain=Math.Max(rain,f*f*(3-2*f));
        }
        return rain;
    }

    // These are preview effects, not pickable geometry. Keep actor transforms
    // (including merged parents) so edits and undo also move the weather.
    internal static ThunderheadWeather From(IReadOnlyList<ShrineActor> actors, VisualModelTexture? water, bool restored)
    {
        var volumes = new List<Matrix4x4>();
        Vector3? origin=null;
        Vector3 center=default;
        var rods = new List<Vector3>();
        var falls = new List<Matrix4x4>();
        var splashes = new List<Matrix4x4>();
        foreach (var actor in actors)
        {
            switch (actor.Name)
            {
                case "Ef_CloudPlacementArea_03" when actor.ThunderheadCondition:
                    center=actor.WorldTransform.Translation;
                    if (Matrix4x4.Invert(actor.WorldTransform, out var inverse)) volumes.Add(inverse);
                    break;
                case TotkPtcl.StormCloud: origin=actor.WorldTransform.Translation; break;
                case "LightningControlActor": rods.Add(actor.WorldTransform.Translation); break;
                case "SkyObj_WaterFall_Raimei_A_01": falls.Add(actor.WorldTransform); break;
                case "EftLoc_Raimei_WaterFall_Splash" when !actor.HiddenInRegion(restored):
                    splashes.Add(actor.WorldTransform); break;
            }
        }
        return new(water,restored,volumes.ToArray(),rods.ToArray(),falls.ToArray(),splashes.ToArray(),origin ?? center);
    }
}

internal sealed record ShrineSceneAssets(ShrineSceneDocument Scene, VisualModelData Model, string? CompoundPath,
    BphscDocument? Compound, IReadOnlyList<string> Warnings, int RenderedActors)
{
    internal TotkMapOverlay? Overlay { get; init; }
    internal List<ToolboxAutoMaterialAnimation> Animations { get; init; } = [];
    internal HashSet<string> ActiveRigidBodies { get; init; } = new(StringComparer.Ordinal);
    internal HashSet<string> NonPhysicalActors { get; init; } = new(StringComparer.Ordinal);
    internal Vector3? TerrainStartPosition { get; init; }
    internal TotkSkyAssets? Sky { get; init; }
    internal ParticleSource? DeferredParticles { get; set; }

    // Keep just the source meshes needed for a live switch out of Performance
    // mode. Never capture Load's full texture cache or mutable editor geometry.
    internal sealed record ParticleSource(string Root, TotkMapOverlay? Overlay, ShrineActor[] Actors,
        Dictionary<string,VisualModelData?> Local, VisualModelData? Ground, VisualModelTexture? Coverage, bool Islands, string? Surface)
    {
        internal TotkPtcl? Decode(List<string> warnings, CancellationToken token)
        {
            string Read(string path) => Overlay?.Resolve(path) ?? path;
            VisualModelTexture? Texture(string name)
            {
                token.ThrowIfCancellationRequested();
                string file=Read(Path.Combine(Root,"TexToGo",name+".txtg"));
                return File.Exists(file) ? TexToGoTexture.Decode(TotkTerrain.ReadBounded(file,16<<20),name) : null;
            }
            return TotkPtcl.Load(Actors,Root,Read,Texture,warnings,token,n=>Local.GetValueOrDefault(n),Ground,Coverage,Islands,Surface);
        }
    }

    internal static int? MeshActorIndex(VisualModelMesh mesh)
    {
        int separator = mesh.Name.IndexOf(':');
        return separator > 0 && int.TryParse(mesh.Name.AsSpan(0, separator), out int actor) && actor >= 0 ? actor : null;
    }

    internal static Matrix4x4 Placement(ShrineActor actor) => Matrix4x4.CreateScale(actor.Scale)
        * Matrix4x4.CreateRotationX(actor.Rotation.X) * Matrix4x4.CreateRotationY(actor.Rotation.Y)
        * Matrix4x4.CreateRotationZ(actor.Rotation.Z) * Matrix4x4.CreateTranslation(actor.Position);

    internal static ShrineSceneAssets Load(string path, string root, IProgress<string>? progress = null, CancellationToken cancellation = default, TotkMapOverlay? overlay = null, int bakeSize = TotkTerrain.TextureSize,
        IProgress<IReadOnlyList<ShrineActor>>? placements = null, bool deferParticles = false)
    {
        string Read(string logical) => overlay?.Resolve(logical) ?? logical;
        root = ShrineSceneCatalog.Root(root);
        var warnings = new List<string>();
        var actors = new List<ShrineActor>();
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var scenes = new Dictionary<string, ShrineSceneDocument>(StringComparer.OrdinalIgnoreCase);
        void Expand(string file, Matrix4x4 parent, int depth, int parentIndex = -1)
        {
            cancellation.ThrowIfCancellationRequested();
            file = System.IO.Path.GetFullPath(file);
            if (depth > 16 || !active.Add(file)) throw new InvalidDataException("Cyclic or excessively nested merged BANC: " + file);
            if (!scenes.TryGetValue(file, out var scene)) scenes[file] = scene = ShrineSceneDocument.Load(Read(file), [root], allowMissingActors: depth == 0);
            foreach (var actor in scene.Actors)
            {
                if (actors.Count >= 100000) throw new InvalidDataException("Expanded scene exceeds 100,000 actors.");
                var transform = Placement(actor) * parent;
                int index = actors.Count;
                actors.Add(actor with { Index = index, Position = transform.Translation, WorldTransform = transform, SourceScene = file,
                    SourceIndex = actor.Index, ParentIndex = parentIndex, LocalPosition = actor.Position });
                if (actor.MergedPath.Length == 0) continue;
                var relative = actor.MergedPath.Replace('/', System.IO.Path.DirectorySeparatorChar);
                var merged = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, relative));
                if (!merged.StartsWith(System.IO.Path.GetFullPath(root).TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Merged BANC path leaves the resource folder.");
                if (File.Exists(Read(merged + ".zs"))) merged += ".zs";
                if (File.Exists(Read(merged))) Expand(merged, transform, depth + 1, index);
                else warnings.Add("Missing merged scene: " + actor.MergedPath);
            }
            active.Remove(file);
        }
        string section = ShrineSceneCatalog.SceneName(Path.GetFileName(path));
        string? directory = Path.GetFileName(Path.GetDirectoryName(path));
        bool mainField = string.Equals(directory, "MainField", StringComparison.OrdinalIgnoreCase);
        bool waterTemple = directory == "LargeDungeon" && section is "LargeDungeonWater" or "LargeDungeonWater_AllinArea";
        bool windTemple = directory == "LargeDungeon" && section == "LargeDungeonWind";
        bool lightningTemple = directory == "LargeDungeon" && section == "LargeDungeonThunder";
        bool islands = windTemple || waterTemple || string.Equals(directory, "Sky", StringComparison.OrdinalIgnoreCase)
            || string.Equals(directory, "Castle", StringComparison.OrdinalIgnoreCase);
        var companion = ShrineSceneCatalog.Companion(path,overlay);
        progress?.Report(companion == null ? $"Reading {section} placements..." : $"Reading {section} Static and Dynamic placements...");
        Expand(path, Matrix4x4.Identity, 0);
        if (companion is { } sibling) Expand(sibling, Matrix4x4.Identity, 0);
        // MinusField's temple set is already in world coordinates. The separate
        // LargeDungeon version is a complete scene with its own local origin.
        bool fireTemple = directory == "LargeDungeon" && section == "LargeDungeonFire";
        if (directory == "MinusField" && section == "G-2")
        {
            foreach (string kind in new[] { "Static", "Dynamic" })
            {
                string set = Path.Combine(root,"Banc/MinusField/LargeDungeon",$"LargeDungeonFire_{kind}.bcett.byml.zs");
                if (!scenes.ContainsKey(set) && File.Exists(Read(set))) Expand(set, Matrix4x4.Identity, 0);
            }
        }
        // Cave field sets are separate, world-space placement files, not children
        // of the cave shell. Use the game's per-section list, not a guessed offset.
        if (mainField && TotkTerrain.TryCell(path, out _, out _) && File.Exists(Read(Path.Combine(root, "Pack/OutputPlacemarkParamList.pack.zs"))))
        {
            var pack = BotwSarcArchive.Parse(BphscDocument.ReadResource(Read(Path.Combine(root, "Pack/OutputPlacemarkParamList.pack.zs")), [root]));
            var entry = pack.Entries.FirstOrDefault(e => e.Name == $"Banc/OutputPlacemarkParamList/MainField/{section}_Cave.game__banc__OutputPlacemarkParamList.bgyml");
            if (entry != null && BymlLibrary.Byml.FromBinary(pack.Read(entry).ToArray()).GetMap().TryGetValue("List", out var list))
            foreach (var item in list.GetArray())
            {
                var record = item.GetMap();
                if (!record.TryGetValue("BaseName", out var field)) continue;
                var name = field.GetString();
                if (!name.StartsWith("Map_Fld_", StringComparison.Ordinal) || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_')) continue;
                foreach (string kind in new[] { "Static", "Dynamic" })
                {
                    string set = Path.GetFullPath(Path.Combine(root,"Banc/MainField/Cave",$"{name}_{kind}.bcett.byml.zs"));
                    if (!scenes.ContainsKey(set) && File.Exists(Read(set))) Expand(set, Matrix4x4.Identity, 0);
                }
            }
        }

        // B-1 contains the thermal vent, but the pools and their stone surrounds
        // live in a separate cave BANC. Render context only, never editable actors.
        ShrineActor[] bathScenery=[];
        if (mainField && section=="B-1" && actors.Any(a=>a.Name=="EftLoc_HotWater_Steam_CaveHebura"))
        {
            string cave=Read(Path.Combine(root,"Banc","MainField","Cave","Cave_Hebra_0040_Static.bcett.byml.zs"));
            if (File.Exists(cave) && !scenes.ContainsKey(cave))
            try
            {
                cancellation.ThrowIfCancellationRequested();
                bathScenery=[..ShrineSceneDocument.Load(cave,[root],true).Actors
                    .Where(a=>a.Name is "FldObj_HotWaterPlane_A_01" or "FldObj_RuinStoneWall_A_12" or "FldObj_RuinStatueOwl_A_01"
                        or "FldObj_RuinStatueOwl_A_03" or "FldObj_BridgeStoneRuin_A_01" or "FldObj_RuinPyramid_A_01"
                        or "FldObj_SoilRockZoraVent_A_01" or "CaveObj_Rito_WaterFallFlowing_A_01")
                    .Select(a=>a with { Index=-1,WorldTransform=Placement(a) })];
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            { warnings.Add("Hebra hot springs: "+ex.Message); }
        }
        placements?.Report(actors);
        var compoundPath = ShrineSceneCatalog.FindCompound(root, path,overlay);
        BphscDocument? compound = null;
        if (compoundPath != null)
        {
            try { compound = BphscDocument.Load(Read(compoundPath), [root]); }
            catch (Exception ex) when (ex is not OperationCanceledException) { warnings.Add("BPHSC: " + ex.Message); }
        }
        var models = new Dictionary<(string Name, bool Flying), VisualModelData?>();
        var activeBodies = new HashSet<string>(StringComparer.Ordinal);
        var nonPhysical = new HashSet<string>(StringComparer.Ordinal);
        var animations=new List<ToolboxAutoMaterialAnimation>();
        var libraries=new Dictionary<string,ToolboxBfresDocument?>(StringComparer.Ordinal);
        var textures = new Dictionary<string, VisualModelTexture>(StringComparer.OrdinalIgnoreCase);
        var model = new VisualModelData { SourcePath = path, BoundsMinimum = new(float.MaxValue), BoundsMaximum = new(float.MinValue) };
        int rendered = 0; long vertexCount = 0;
        bool skyScene = string.Equals(directory, "Sky", StringComparison.OrdinalIgnoreCase);
        // One Sky BANC can span several cells. Reserve at most another ~730 MiB
        // of placed vertices and tangents on hosts with a large memory budget.
        int vertexLimit = skyScene && GC.GetGCMemoryInfo().TotalAvailableMemoryBytes >= (16L << 30)
            ? 32000000 : 16000000;
        var renderedIndices = new HashSet<int>();
        var farOwners = FarModelOwners(new(actors));
        var progressClock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var actor in actors.OrderBy(a => farOwners.ContainsKey(a.Index)).Concat(bathScenery))
        {
            cancellation.ThrowIfCancellationRequested();
            if (actor.IsMergeParts) continue;
            if (farOwners.TryGetValue(actor.Index, out int near) && renderedIndices.Contains(near)) continue;
            var modelKey = (actor.Name, actor.FlyingKorok);
            if (!models.TryGetValue(modelKey, out var source))
            {
                if (models.Count == 0 || progressClock.ElapsedMilliseconds >= 75)
                {
                    progress?.Report($"Loading {section}: {actor.Name} ({models.Count + 1})");
                    progressClock.Restart();
                }
                source = null;
                var pack = System.IO.Path.Combine(root, "Pack", "Actor", actor.Name + ".pack.zs");
                if (File.Exists(Read(pack)))
                {
                    try
                    {
                        source = LoadModel(Read(pack), root, textures, warnings, cancellation, overlay, animations, libraries, activeBodies, nonPhysical, actor.FlyingKorok);
                        if (mainField) ApplySurfaceState(actor.Name, source);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException) { warnings.Add(actor.Name + ": " + ex.Message); }
                }
                else if (actor.MergedPath.Length == 0) warnings.Add("No actor pack: " + actor.Name);
                models[modelKey] = source;
            }
            if (source == null || source.Meshes.Count == 0)
            {
                if (actor.Index>=0) BotwMapMarker.Add(model, actor.Index, actor.Name, actor.WorldTransform);
                continue;
            }
            foreach (var mesh in source.Meshes)
            {
                vertexCount += mesh.Vertices.Length / 8;
                if (vertexCount > vertexLimit) throw new InvalidDataException($"Scene exceeds the {vertexLimit / 1000000} million preview vertex limit. Open a smaller BANC scene.");
                string owner=actor.Index<0 ? "spring" : actor.Index.ToString();
                AddMesh(model, mesh, actor.WorldTransform, owner + ":" + actor.Name + "/" + mesh.Name);
            }
            if (actor.Index<0) continue;
            rendered++;
            renderedIndices.Add(actor.Index);
        }
        // Caves and ground address the same physical texture layers, but project them differently.
        var caveColors = new Dictionary<int, VisualModelTexture?>();
        var caves = TotkCaveScene.Load(root, path, warnings, progress, cancellation, caveColors, skyScene ? actors : null);
        if (bathScenery.Length!=0)
            bathScenery=FitSpring(model,caves,bathScenery);
        if (skyScene && caves.Meshes.Count > 0)
        {
            var palette = TotkTerrain.IslandSurface(root, caveColors, warnings, cancellation);
            foreach (var mesh in caves.Meshes) mesh.Material.Terrain = palette;
        }
        if (TotkTerrain.TryCell(path, out float left, out float top, out var layer) && layer == TotkTerrain.Depths)
        {
            cancellation.ThrowIfCancellationRequested();
            progress?.Report("Loading Depths walls and ceiling...");
            try { TotkDepthsShell.Add(root, left, top, caves, caveColors, cancellation); }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            { warnings.Add("Depths shell: " + ex.Message); }
        }
        Vector3? terrainStart = skyScene && section == "StartIslandMerge2" ? new Vector3(440,1710,1200) :
            skyScene && actors.Where(a => a.Name.StartsWith("SkyIsland_",StringComparison.Ordinal)).MaxBy(a => a.Position.Y) is {} island
                ? island.Position + new Vector3(0,60,115) :
            lightningTemple ? new Vector3(0,289,436) :
            fireTemple ? new Vector3(-150,-47,-106) :
            windTemple ? new Vector3(0,245,-290) :
            waterTemple && section=="LargeDungeonWater" ? new Vector3(10,168,-306) : null;
        try
        {
            var terrain = TotkTerrain.Load(root, path, progress, cancellation, bakeSize, caveColors);
            if (terrain != null)
            {
                var surface = terrain.Model.Meshes.FirstOrDefault()?.Material.Terrain;
                foreach (var mesh in caves.Meshes) mesh.Material.Terrain = surface;
                warnings.AddRange(terrain.Warnings);
                model.Meshes.AddRange(terrain.Model.Meshes);
                model.TriangleCount += terrain.Model.TriangleCount;
                if (terrain.Model.Meshes.Count > 0)
                {
                    model.BoundsMinimum = Vector3.Min(model.BoundsMinimum, terrain.Model.BoundsMinimum);
                    model.BoundsMaximum = Vector3.Max(model.BoundsMaximum, terrain.Model.BoundsMaximum);
                    terrainStart = terrain.StartPosition;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException)
        {
            warnings.Add("Terrain: " + ex.Message);
        }
        VisualModelTexture? FieldTexture(string name)
        {
            if (textures.TryGetValue(name, out var cached)) return cached;
            string source = Read(Path.Combine(root, "TexToGo", name + ".txtg"));
            if (!File.Exists(source)) return null;
            cancellation.ThrowIfCancellationRequested();
            try { return TexToGoTexture.Decode(TotkTerrain.ReadBounded(source, 16 << 20), name); }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
                warnings.Add(name + ": " + ex.Message);
                return null;
            }
        }
        VisualModelTexture? GloomMap()
        {
            const string name = "miasma_altitude2";
            string file = Read(Path.Combine(root, "TexToGo", name + ".bntx.zs"));
            if (!File.Exists(file)) return null;
            try
            {
                var map = TexToGoTexture.DecodeBntx(BphscDocument.ReadResource(file, [root]), name);
                if (map.Width != 1000 || map.Height != 800) throw new InvalidDataException("Unexpected Gloom map size.");
                // R is world coverage at 10 metres per texel. Clear the authored
                // safe zones in this scene's private preview, never the source.
                foreach (var actor in actors)
                {
                    if (!actor.Name.StartsWith("MiasmaCancel_Sphere_", StringComparison.Ordinal)) continue;
                    float radius = (actor.Name.StartsWith("MiasmaCancel_Sphere_150", StringComparison.Ordinal) ? 150f : 5f)
                        * Vector3.TransformNormal(Vector3.UnitX, actor.WorldTransform).Length() / 10;
                    if (!float.IsFinite(radius) || radius <= 0) continue;
                    var center = new Vector2(500 + actor.Position.X / 10, 400 + actor.Position.Z / 10);
                    for (int z = Math.Max(0,(int)(center.Y-radius-1)); z < Math.Min(800,center.Y+radius+1); z++)
                    for (int x = Math.Max(0,(int)(center.X-radius-1)); x < Math.Min(1000,center.X+radius+1); x++)
                    {
                        float d = Vector2.Distance(center,new(x+.5f,z+.5f));
                        int offset = 4 * (z * map.Width + x);
                        map.Pixels[offset] = (byte)(map.Pixels[offset] * Math.Clamp(d-radius+.5f,0,1));
                    }
                }
                return map;
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            { warnings.Add("Gloom coverage: " + ex.Message); return null; }
        }
        ParticleSource? pending=null;
        TotkPtcl? Particles(VisualModelData? depths=null,VisualModelTexture? coverage=null)
        {
            IReadOnlyList<ShrineActor> sources=bathScenery.Length==0 ? actors :
                [..actors,..bathScenery.Where(a=>a.Name=="FldObj_HotWaterPlane_A_01")];
            if (!deferParticles)
                return TotkPtcl.Load(sources,root,Read,FieldTexture,warnings,cancellation,
                    name=>models.GetValueOrDefault((name,false)),depths,coverage,skyScene,mainField ? section : null);
            var local=models.Where(m=>!m.Key.Flying && m.Value!=null && !m.Key.Name.EndsWith("_Far",StringComparison.Ordinal) &&
                (depths==null ? m.Key.Name.Contains("WaterFallBottom",StringComparison.OrdinalIgnoreCase) ||
                    lightningTemple && TotkPtcl.SandFloor(m.Key.Name) :
                    TotkPtcl.SpiritModel(m.Key.Name) || m.Key.Name.StartsWith("MinusObj_MiasmaRoots_",StringComparison.Ordinal) ||
                    m.Key.Name.Contains("Lava",StringComparison.Ordinal) || m.Key.Name.Contains("TorchOn",StringComparison.Ordinal)))
                .ToDictionary(m=>m.Key.Name,m=>m.Value);
            VisualModelData? ground=null;
            if (depths!=null)
            {
                ground=new();
                ground.Meshes.AddRange(depths.Meshes.Where(m=>m.Name.StartsWith("terrain:MinusField/",StringComparison.Ordinal) ||
                    m.Name.StartsWith("water:",StringComparison.Ordinal) && m.Name.EndsWith("/3",StringComparison.Ordinal)));
            }
            pending=new(root,overlay,[..sources],local,ground,coverage,skyScene,mainField ? section : null);
            return null;
        }
        TotkSkyAssets DepthsSky()
        {
            var coverage = fireTemple ? null : GloomMap();
            var effects = Particles(model,coverage);
            return new(TotkSkyLayer.Depths, Gloom: coverage, Veins: FieldTexture("CmnTex_Rock_MiasmaRockInside_D_Emm"),
                Particles:effects);
        }
        TotkSkyAssets? sky = directory == "SmallDungeon"
            ? new(TotkSkyLayer.Interior, Particles:Particles())
            : mainField || islands || lightningTemple
            ? new(islands ? TotkSkyLayer.Islands : TotkSkyLayer.Surface, FieldTexture("Etc_Sun_A_Alb"), FieldTexture("CloudPtn02Comp"),
                WindStorm:windTemple, LightningTemple:lightningTemple,
                Thunderhead:skyScene && actors.Any(a=>a.ThunderheadCondition)
                    ? ThunderheadWeather.From(actors,FieldTexture("CmnWaterFall_B_Alb"),false) : null,
                Effects:skyScene ? IslandEffects.From(actors) : null,
                Particles:Particles())
            : fireTemple || string.Equals(directory, TotkTerrain.Depths.Name, StringComparison.OrdinalIgnoreCase)
                ? DepthsSky() : null;
        // Type 3 tiles have no BFRES material. Use the same world-mapped lava
        // inputs as the placed lakes; keep the tile fallback on incomplete dumps.
        var molten = model.Meshes.Where(m=>m.Name.StartsWith("water:",StringComparison.Ordinal) &&
            m.Name.EndsWith("/3",StringComparison.Ordinal)).ToArray();
        if (molten.Length != 0 && FieldTexture("CmnTex_Lava_Alb") is {} ramp &&
            FieldTexture("CmnTex_Lava_Nrm") is {} wave && FieldTexture("CmnTex_Lava_Ind") is {} flow &&
            FieldTexture("CmnTex_Lava_Emm") is {} crust)
        {
            var lava = new TotkPreviewMaterial();
            lava.Integers["totkLava"] = 4;
            lava.Integers["totkLavaTracks"] = 0;
            lava.Integers["totkEmissionEnabled"] = 1;
            lava.Textures[0]=ramp; lava.Textures[1]=wave; lava.Textures[2]=flow; lava.Textures[3]=crust;
            foreach (var mesh in molten) mesh.Material.Totk = lava;
        }
        // Field water and placed pools use the same world-space ripples. Prefer
        // the placed material's own normal map when its graph supplies one.
        var pools = model.Meshes.Where(m => m.Material.Field is { Water: true, DisplaySrgb: true }
            && m.NormalTexture == null).ToArray();
        if (pools.Length > 0)
        {
            var normal = FieldTexture("TerraWater01_Nrm");
            foreach (var pool in pools) pool.NormalTexture = normal;
        }
        if (caves.Meshes.Count > 0)
        {
            model.Meshes.AddRange(caves.Meshes); model.TriangleCount += caves.TriangleCount;
            model.BoundsMinimum = Vector3.Min(model.BoundsMinimum, caves.BoundsMinimum);
            model.BoundsMaximum = Vector3.Max(model.BoundsMaximum, caves.BoundsMaximum);
        }
        if (model.Meshes.Count == 0) model.BoundsMinimum = model.BoundsMaximum = Vector3.Zero;
        return new(new(actors), model, compoundPath, compound, warnings.Distinct().ToArray(), rendered)
            { Sky = sky, DeferredParticles = pending, TerrainStartPosition = terrainStart, Overlay = overlay, Animations = animations, ActiveRigidBodies = activeBodies, NonPhysicalActors = nonPhysical };
    }

    internal static Dictionary<int, int> FarModelOwners(ShrineSceneDocument scene)
    {
        var result = new Dictionary<int, int>();
        var connections = new ShrineActorConnections(scene);
        foreach (var actor in scene.Actors)
            foreach (var link in actor.Links)
                if (connections.Resolve(actor, link.Destination) is { } far && far.Name == actor.Name + "_Far" &&
                    far.WorldTransform == actor.WorldTransform)
                    result.TryAdd(far.Index, actor.Index);
        return result;
    }

    internal static void ApplySurfaceState(string name, VisualModelData model)
    {
        // A material can support Gloom at full strength even when the placed actor is clean.
        if (name.Contains("Miasma") || name.Contains("Gloom") || name.Contains("Darkness")) return;
        foreach (var mesh in model.Meshes)
            if (mesh.Material.Totk is { Native: true } mat && mat.Parameters.TryGetValue("p_miasma_ratio", out var ratio)
                && ratio is [1f] && !mesh.Name.Contains("Miasma") && !mesh.Name.Contains("Gloom"))
                mat.Parameters["p_miasma_ratio"] = [0f];
    }

    internal static VisualModelData LoadModel(string pack, string root, Dictionary<string, VisualModelTexture> textures, List<string> warnings, CancellationToken cancellation, TotkMapOverlay? overlay = null,
        List<ToolboxAutoMaterialAnimation>? animations=null, Dictionary<string,ToolboxBfresDocument?>? libraries=null,
        HashSet<string>? activeBodies=null, HashSet<string>? nonPhysical=null, bool flyingKorok=false)
    {
        var resources = new BotwActorResources(pack, overlay == null ? [root] : [overlay.Root,root], allowModelLess: nonPhysical != null);
        if (resources.NoPhysicsReference) nonPhysical?.Add(resources.ActorName);
        if (resources.Models.Count == 0) return new VisualModelData();
        resources.PrepareTotkStrings();
        if (resources.HasActiveRigidBody) activeBodies?.Add(resources.ActorName);
        var result = new VisualModelData();
        // Armor is a visibility state, not an extra skin to depth-sort over the bare body.
        var hiddenMaterials = new HashSet<string>(StringComparer.Ordinal);
        // One intact pane, with front/back faces. The other two pairs
        // are coincident damaged states switched in at runtime.
        if (resources.ActorName == "SkyObj_Rito_ThinFilmBoard_A_02")
            hiddenMaterials.UnionWith(["Mt_Weakpoint_Up_Lv1","Mt_Weakpoint_Up_Lv1_B","Mt_Weakpoint_Up_Lv2","Mt_Weakpoint_Up_Lv2_B"]);
        if (resources.ActorName == "Enemy_LikeLike_Tar")
        {
            foreach (string library in resources.AnimationResources.Where(s => s == resources.ActorName + ".anim"))
            {
                if (resources.ReadModel(library) is not {} data) continue;
                PlayerEquipmentState.ReadVisibility(new ToolboxBfresDocument(data),
                    new(39, resources.ActorName + "_Armor", 0, null), hiddenMaterials);
            }
        }
        ToolboxActorModel? korokBody = null;
        VisualModelData? korokPose = null;
        bool backgroundKorok = resources.ActorName.StartsWith("BackseatKorok_", StringComparison.Ordinal);
        ToolboxBfresDocument? AnimationLibrary(string name)
        {
            libraries ??= new();
            if (!libraries.TryGetValue(name, out var doc))
                libraries[name] = doc = resources.ReadModel(name) is {} raw ? new ToolboxBfresDocument(raw) : null;
            return doc;
        }
        foreach (var group in resources.Models.GroupBy(m => m.Resource))
        {
            cancellation.ThrowIfCancellationRequested();
            var bytes = resources.ReadModel(group.Key) ?? throw new FileNotFoundException("Missing model: " + group.Key);
            var document = new ToolboxBfresDocument(bytes);
            document.ReadTextures(textures, resources.Warnings);
            TexToGoTexture.Load(document, resources, textures, cancellation);
            var appearance = ToolboxActorAppearance.Read(document, resources.VariationMatAnim, resources.VariationMatAnimFrame, resources.Warnings);
            foreach (var reference in group)
            {
                var actorModel=new ToolboxActorModel(document, reference.Model, textures, appearance, resources.Warnings, mapGeometry: true);
                var preview = actorModel.RestPose;
                if (reference.Model is "Enemy_DungeonBoss_Zonau" or "Npc_RaumiGolem_Sage" or "Npc_ZonauGolem_Servant_A" or TotkPtcl.TimeDoor)
                {
                    string library = reference.Model == TotkPtcl.TimeDoor ? "SkyObj_TempleOfTime_A.anim" : reference.Model + "_Animation.anim";
                    string idle = reference.Model switch
                    {
                        "Enemy_DungeonBoss_Zonau" => "Wait",
                        TotkPtcl.TimeDoor => "SkyObj_TempleOfTimeDoor_A_01_Close_HandLamp_Off",
                        _ => "Default_Wait"
                    };
                    if (reference.Model == "Npc_ZonauGolem_Servant_A" && AnimationLibrary(library) is {} lights)
                        actorModel.AutoMaterials.ApplyState(lights, "Light_ON_Loop", 0, warnings);
                    if (AnimationLibrary(library)?.Resource is Syroot.NintenTools.NSW.Bfres.ResFile poses &&
                        poses.SkeletalAnims.FirstOrDefault(a=>a.Name == idle) is {} clip)
                        preview = actorModel.Pose(new ToolboxActorAnimation(clip,library),0);
                }
                if (resources.KorokPalette is int palette)
                {
                    if (reference.BindBone.Length == 0) korokBody = actorModel;
                    if (reference.BindBone is "" or "Head")
                    {
                        string family = reference.BindBone == "" ? "UMii_Korogu_Body" : "UMii_Korogu_Face";
                        if (AnimationLibrary(family + ".anim") is {} colors)
                            actorModel.AutoMaterials.ApplyState(colors, family + "_ColorChange", palette, warnings);
                    }
                    if (reference.BindBone.Length == 0)
                    {
                        const string idleLibrary = "UMii_Korogu_Body_M_Animation.anim";
                        if (AnimationLibrary(idleLibrary)?.Resource is Syroot.NintenTools.NSW.Bfres.ResFile idlePoses &&
                            idlePoses.SkeletalAnims.FirstOrDefault(a => a.Name == "Default_Wait") is {} wait)
                            preview = actorModel.Pose(new ToolboxActorAnimation(wait, idleLibrary), 0);
                        korokPose = preview;
                    }
                    else if (korokBody?.RestPose.Bones.FirstOrDefault(b => b.Name == reference.BindBone) is {} socket &&
                        korokPose != null && Matrix4x4.Invert(socket.WorldMatrix, out var inverse))
                    {
                        // Parts are upright at rest. Only apply the socket's change of basis.
                        var bind = Matrix4x4.CreateTranslation(socket.Position) * inverse * korokPose.Bones[socket.Index].WorldMatrix;
                        preview = actorModel.Pose(null, 0, attachment: bind);
                    }
                }
                if (backgroundKorok)
                {
                    // Both variants use the same pack. Only the flying pose holds the parasol.
                    const string library = "Npc_Korogu_M_000_Animation.anim";
                    string idle = flyingKorok ? "Default_Wait_Fly" : "Default_Wait";
                    if (AnimationLibrary(library)?.Resource is Syroot.NintenTools.NSW.Bfres.ResFile poses &&
                        poses.SkeletalAnims.FirstOrDefault(a => a.Name == idle) is {} clip)
                        preview = actorModel.Pose(new ToolboxActorAnimation(clip, library), 0);
                }
                foreach (var mesh in preview.Meshes)
                {
                    // The arena's black Ceiling2 cap and the enclosing shield
                    // are occluders. The playable floor sits just below the cap.
                    if ((mesh.Name.StartsWith("Ceiling2__",StringComparison.Ordinal) &&
                         mesh.Material.Totk?.Textures[0]?.Name == "Mt_MinusObj_RaumiLabo_J_Alb") ||
                        (mesh.Name.StartsWith("shield__",StringComparison.Ordinal) && resources.ActorName == "DgnObj_RaumiLabo_A_12"))
                        continue;
                    // Merged ruins include a simplified, textureless shadow caster
                    // spanning the whole structure. It is not visible geometry.
                    if (mesh.Name.EndsWith("__Mt_ShadowModel", StringComparison.Ordinal) &&
                        mesh.Material.Totk is {} proxy && proxy.Textures.All(t => t == null))
                        continue;
                    if (backgroundKorok && !flyingKorok && mesh.Name.EndsWith("__Mt_Korogu_PlantL_C_002", StringComparison.Ordinal))
                        continue;
                    // This inward-facing room volume seals the tent's openings. It isn't canvas.
                    if (mesh.Name.StartsWith("InsideMat__", StringComparison.Ordinal) && mesh.Name.EndsWith("__Mt_Inside", StringComparison.Ordinal)
                        && mesh.Material.Totk is {} inside && inside.Textures.All(t => t == null || t.Name == "CmnTex_BakeDefault"))
                        continue;
                    int split = mesh.Name.LastIndexOf("__", StringComparison.Ordinal);
                    if (hiddenMaterials.Count == 0 || split < 0 || !hiddenMaterials.Contains(mesh.Name[(split+2)..]))
                        result.Meshes.Add(mesh);
                }
                if(animations==null) continue;
                if (actorModel.AutoMaterials.HasTracks)
                {
                    animations.Add(actorModel.AutoMaterials);
                    continue;
                }
                libraries ??= new();
                bool hasNamedFlow = false;
                foreach(string library in resources.AnimationResources.Distinct())
                {
                    cancellation.ThrowIfCancellationRequested();
                    bool flowLibrary = library.Equals("WaterFall_Animation.anim", StringComparison.OrdinalIgnoreCase);
                    if(!libraries.TryGetValue(library,out var clips))
                    {
                        try {
                            if(resources.ReadModel(library) is {} raw && raw.AsSpan().IndexOf("FMAA"u8)>=0)
                            {
                                var source=new ToolboxBfresDocument(raw);
                                if(source.Resource is Syroot.NintenTools.NSW.Bfres.ResFile nx && nx.MaterialAnims.Any(a=>flowLibrary || ToolboxAutoMaterialAnimation.IsAutomatic(a.Name) || a.Name.EndsWith("_Anim",StringComparison.Ordinal)))
                                    clips=source;
                            }
                        } catch(Exception ex) when(ex is not OperationCanceledException and not OutOfMemoryException)
                        { warnings.Add("Material animation "+library+": "+ex.Message); }
                        libraries[library]=clips;
                    }
                    if (clips == null) continue;
                    if (clips.Resource is Syroot.NintenTools.NSW.Bfres.ResFile anim && anim.MaterialAnims.FirstOrDefault(a =>
                        a.Name.EndsWith("_Anim",StringComparison.Ordinal) && (reference.Model.StartsWith(a.Name[..^5]+"_",StringComparison.Ordinal)
                            || reference.Model.StartsWith(a.Name[..^5]+"Bottom_",StringComparison.Ordinal)) &&
                        library.StartsWith(a.Name[..^5]+"_",StringComparison.Ordinal) && a.Flags.ToString().Contains("Loop")) is {} named)
                    {
                        actorModel.AutoMaterials.PlayState(clips,named.Name,resources.Warnings,
                            trackAlias: named.Name == "FldObj_SludgeFall_Anim" ? ("Mt_SludgeSeal", "Mt_Sludge") : null);
                        hasNamedFlow = true;
                    }
                    else if (!hasNamedFlow) actorModel.AutoMaterials.AddAutomatic(clips, resources.Warnings);
                    if (flowLibrary && clips.Resource is Syroot.NintenTools.NSW.Bfres.ResFile flow)
                    {
                        // Sky falls reuse a shared flow whose suffix need not match the model number.
                        IReadOnlyList<string> auto = [];
                        try { auto = resources.ReadAutoPlayMaterials(); }
                        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidCastException)
                        { warnings.Add(resources.ActorName + " ASInfo: " + ex.Message); }
                        var assigned = auto.Where(n => flow.MaterialAnims.Any(a => a.Name == n)).Distinct().ToArray();
                        if (assigned.Length > 0)
                        {
                            foreach (var name in assigned) actorModel.AutoMaterials.PlayState(clips, name, resources.Warnings);
                            continue;
                        }
                        var clip = flow.MaterialAnims.Select(a => a.Name)
                            .Where(n => reference.Model == n || reference.Model.EndsWith("_" + n, StringComparison.Ordinal))
                            .OrderByDescending(n => n.Length).FirstOrDefault();
                        if (clip != null) actorModel.AutoMaterials.PlayState(clips, clip, resources.Warnings);
                    }
                }
                if(actorModel.AutoMaterials.HasTracks) animations.Add(actorModel.AutoMaterials);
            }
        }
        warnings.AddRange(resources.Warnings.Where(w => !w.StartsWith("TotK preview")));
        return result;
    }

    // The northern pool tile extends under a dry passage. Intersect the shell
    // at water height so neither water nor its vent is visible outside the cave.
    private static ShrineActor[] FitSpring(VisualModelData model,VisualModelData caves,ShrineActor[] scenery)
    {
        const string plane="FldObj_HotWaterPlane_A_01";
        var pools=scenery.Where(a=>a.Name==plane).ToArray();
        if (pools.Length==0) return scenery;
        float level=pools[0].WorldTransform.Translation.Y;
        List<(Vector2 A,Vector2 B)> edges=[];
        foreach (var mesh in caves.Meshes.Where(m=>m.Name.StartsWith("cave:Cave_Hebra_0040/",StringComparison.Ordinal)))
        {
            Vector3 Point(int j)
            {
                int k=(int)mesh.Indices[j]*8;
                return new(mesh.Vertices[k],mesh.Vertices[k+1],mesh.Vertices[k+2]);
            }
            for(int j=0;j<mesh.Indices.Length;j+=3)
            {
                var a=Point(j); var b=Point(j+1); var c=Point(j+2);
                if ((a.Y<level)==(b.Y<level)) (a,c)=(c,a);
                if ((a.Y<level)==(b.Y<level)) continue;
                if ((c.Y<level)==(a.Y<level)) (a,b)=(b,a);
                Vector2 Cut(Vector3 v)
                {
                    var hit=Vector3.Lerp(a,v,(level-a.Y)/(v.Y-a.Y));
                    return new(hit.X,hit.Z);
                }
                edges.Add((Cut(b),Cut(c)));
            }
        }
        if (edges.Count==0) return scenery;
        List<ShrineActor> fitted=[];
        var tiles=model.Meshes.Where(m=>m.Name.StartsWith("spring:"+plane+"/",StringComparison.Ordinal)).ToArray();
        if (tiles.Length!=pools.Length) return scenery;
        for(int i=0;i<tiles.Length;i++)
        {
            var tile=tiles[i];
            var points=tile.Vertices.Chunk(8).ToArray();
            float left=points.Min(v=>v[0]),right=points.Max(v=>v[0]),top=points.Min(v=>v[2]),bottom=points.Max(v=>v[2]);
            List<float> verts=[]; List<uint> indices=[]; List<float> hits=[];
            var min=new Vector2(float.MaxValue); var max=new Vector2(float.MinValue);
            void Vertex(float x,float z)
            {
                min=Vector2.Min(min,new(x,z)); max=Vector2.Max(max,new(x,z));
                verts.AddRange([x,level,z,0,1,0,2.5f,0]);
            }
            // A small overlap into the rock hides the sampling interval at the shoreline.
            const float step=.125f;
            for(float z=top;z<bottom;z+=step)
            {
                float end=Math.Min(z+step,bottom), mid=(z+end)*.5f;
                hits.Clear();
                foreach(var (a,b) in edges)
                    if ((a.Y>mid)!=(b.Y>mid)) hits.Add(a.X+(b.X-a.X)*(mid-a.Y)/(b.Y-a.Y));
                hits.Sort();
                for(int k=1;k<hits.Count;k+=2)
                {
                    float x0=Math.Max(left,hits[k-1]-step),x1=Math.Min(right,hits[k]+step);
                    if (x0>=x1) continue;
                    uint n=(uint)(verts.Count/8);
                    Vertex(x0,z); Vertex(x0,end); Vertex(x1,z); Vertex(x1,end);
                    indices.AddRange([n,n+1,n+2,n+2,n+1,n+3]);
                }
            }
            model.Meshes.Remove(tile);
            model.TriangleCount-=tile.Indices.Length/3;
            if (indices.Count==0) continue;
            model.Meshes.Add(new(){ Name=tile.Name,Vertices=verts.ToArray(),Indices=indices.ToArray(),
                Material=new(){ Field=new(true){ DisplaySrgb=true } },NormalTexture=tile.NormalTexture,
                CullingMode=VisualModelCullingMode.Off });
            model.TriangleCount+=indices.Count/3;
            var center=(min+max)*.5f;
            fitted.Add(pools[i] with { WorldTransform=Matrix4x4.CreateScale((max.X-min.X)/10,1,(max.Y-min.Y)/10)*
                Matrix4x4.CreateTranslation(center.X,level,center.Y) });
        }
        return fitted.ToArray();
    }

    internal static void AddMesh(VisualModelData model, VisualModelMesh mesh, Matrix4x4 transform, string name)
    {
        if (!Matrix4x4.Invert(transform, out var inverse)) return;
        var normals = Matrix4x4.Transpose(inverse);
        var material = mesh.Material;
        var water = material.Totk;
        // The cold and mesh-mapped sky basins have the same animated pair
        // as regular pools but use different graph IDs and sampler positions.
        bool islandPool = water?.Options.GetValueOrDefault("o_expression_pre_normal") is 2282965560 or 507284872 &&
            water.Integers.GetValueOrDefault("totkMaterialBehavior") == 103 &&
            water.Textures[0]?.Name is "TerraWater01_Nrm" or "CmnTex_IceWater01_Nrm" &&
            (water.Textures[0]?.Name == "CmnTex_IceWater01_Nrm" ||
             string.Equals(Path.GetFileName(Path.GetDirectoryName(model.SourcePath)), "Sky", StringComparison.OrdinalIgnoreCase));
        bool hotSpring = name.Contains(":FldObj_HotWaterPlane_A_01/", StringComparison.Ordinal);
        bool placedWater = hotSpring || islandPool || (water?.Integers.GetValueOrDefault("totkWaterPlanePreview")==1 &&
            water.Options.GetValueOrDefault("o_expression_pre_normal") is 3681590742 or 3626345812 or 3365560085 or 4030931869);
        if (placedWater) material = new() { Field=new(true) { DisplaySrgb=true,
            ColdWater=!hotSpring && water?.Textures.Any(t=>t?.Name=="CmnTex_IceWater01_Nrm")==true,
            Flow=water==null ? null : TotkWaterFlow.Read(mesh, water) } };
        var vertices = (float[])mesh.Vertices.Clone();
        var tangents = new Vector4[mesh.Tangents.Length];
        bool mirrored = transform.GetDeterminant() < 0;
        for (int v = 0; v < vertices.Length; v += 8)
        {
            var p = Vector3.Transform(new(vertices[v], vertices[v + 1], vertices[v + 2]), transform);
            if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z)) throw new InvalidDataException("Nonfinite placed model coordinates: " + name);
            var n = Unit(Vector3.TransformNormal(new(vertices[v + 3], vertices[v + 4], vertices[v + 5]), normals));
            vertices[v] = p.X; vertices[v + 1] = p.Y; vertices[v + 2] = p.Z;
            vertices[v + 3] = n.X; vertices[v + 4] = n.Y; vertices[v + 5] = n.Z;
            if (placedWater)
            {
                // Field UV.x is fallback water depth when the bed is off screen.
                // Negative UV.y carries shoreline coverage; positive values mark lava.
                vertices[v+6]=hotSpring ? 2.5f : Math.Max(1,-water!.Scalars.GetValueOrDefault("p_const_value6"));
                vertices[v+7]=!hotSpring && water!.Integers.GetValueOrDefault("totkVertexCoverage")==1 && v/8<water.VertexColors.Length
                    ? Math.Clamp(water.VertexColors[v/8].W,0,1)-1 : 0;
            }
            model.BoundsMinimum = Vector3.Min(model.BoundsMinimum, p); model.BoundsMaximum = Vector3.Max(model.BoundsMaximum, p);
            if (v / 8 < tangents.Length)
            {
                var t = mesh.Tangents[v / 8]; var direction = Vector3.TransformNormal(new(t.X, t.Y, t.Z), transform);
                tangents[v / 8] = new(Unit(direction - n * Vector3.Dot(n, direction)), t.W * (mirrored ? -1 : 1));
            }
        }
        var indices = mesh.Indices;
        if (mirrored) { indices = (uint[])indices.Clone(); for (int i = 0; i + 2 < indices.Length; i += 3) (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]); }
        model.Meshes.Add(new() { Name = name, Vertices = vertices, Indices = indices, Tangents = tangents,
            PlacementKey = mirrored || placedWater ? null : mesh.PlacementKey,
            PlacementTransform = mesh.PlacementTransform * transform,
            DetailLevels = mirrored ? [] : mesh.DetailLevels,
            ShadowOffsets = mesh.ShadowOffsets.Select(offset => Vector3.TransformNormal(offset, transform)).ToArray(),
            TangentUvSet = mesh.TangentUvSet, UvSets = mesh.UvSets, Material = material, BaseColor = mesh.BaseColor,
            CullingMode = mesh.CullingMode, Texture = mesh.Texture, SpecularTexture = mesh.SpecularTexture,
            NormalTexture = placedWater ? water?.Textures.FirstOrDefault(t => t?.Name is "TerraWater01_Nrm" or "DungeonWater01_Nrm" or "CmnTex_IceWater01_Nrm")
                : mesh.NormalTexture, AmbientOcclusionTexture = mesh.AmbientOcclusionTexture,
            AuxiliaryTexture = mesh.AuxiliaryTexture, EyeGlintTexture = mesh.EyeGlintTexture, UseMissingTextureFallback = mesh.UseMissingTextureFallback });
        model.TriangleCount += indices.Length / 3;
    }
    private static Vector3 Unit(Vector3 value) => value.LengthSquared() > 1e-12f ? Vector3.Normalize(value) : Vector3.UnitY;
}
