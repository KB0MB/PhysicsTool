using System.Numerics;
using BymlLibrary;
using HKCLTool;

namespace PhysicsTool.Core;

internal sealed class BotwMapAssets
{
    internal BotwMapDocument Document { get; }
    internal List<string> Warnings { get; } = [];
    internal int RenderedActors { get; private set; }
    private readonly Dictionary<string, VisualModelData?> _models = new(StringComparer.Ordinal);
    private readonly Dictionary<int, (uint Hash, string Name, ShrineTransform Transform, VisualModelData Model)> _placed = new();
    private readonly Dictionary<int, (uint Hash, string Name, ShrineTransform Transform, VisualModelData Model)> _markers = new();
    internal string[] ActorNames { get; private set; } = [];
    private VisualModelData? _terrain;
    // The preview terrain is a regular grid per tile. Sample just the enclosing triangle.
    internal float? TerrainHeight(Vector3 p)
    {
        if (_terrain==null) return null;
        foreach (var mesh in _terrain.Meshes)
        {
            if (!mesh.Name.StartsWith("Terrain/",StringComparison.Ordinal)) continue;
            var v=mesh.Vertices;
            int side=(int)Math.Sqrt(v.Length/8);
            if (side<2 || v.Length!=side*side*8 || p.X<v[0] || p.X>v[^8] || p.Z<v[2] || p.Z>v[^6]) continue;
            float x=(p.X-v[0])*(side-1)/(v[^8]-v[0]);
            float z=(p.Z-v[2])*(side-1)/(v[^6]-v[2]);
            return (float)BotwTerrainWater.TriangleHeight((i,j)=>v[(j*side+i)*8+1],x,z,side);
        }
        return null;
    }

    // Sample deep lava only, once per terrain, and keep at most one source per cell.
    // Channel 7 is the lava fraction, not a UV on terrain water.
    private Vector3[]? _lavaPools;
    internal Vector3[] LavaPools()
    {
        if (_terrain==null) return [];
        if (_lavaPools!=null) return _lavaPools;
        Dictionary<(int,int),Vector3> pools=[];
        foreach (var mesh in _terrain.Meshes)
        {
            if (!mesh.Name.StartsWith("water:",StringComparison.Ordinal)) continue;
            var v=mesh.Vertices;
            for (int j=0;j+7<v.Length;j+=8)
            {
                if (v[j+7]<.99f || v[j+6]<2.5f) continue;
                var p=new Vector3(v[j],v[j+1],v[j+2]);
                // Leave a margin for airborne spatter between neighboring cells.
                float x=p.X/48, z=p.Z/48;
                int ix=(int)MathF.Round(x), iz=(int)MathF.Round(z);
                if (MathF.Abs(x-ix)<.29f && MathF.Abs(z-iz)<.29f) pools.TryAdd((ix,iz),p);
            }
        }
        return _lavaPools=[..pools.Values];
    }

    private VisualModelData? _clusters;
    internal VisualModelTexture? SunTexture { get; private set; }
    internal float? ShrineLightLongitude { get; private set; }
    internal Vector3 ShrineLightDirection { get; private set; }
    internal Vector3 ShrineBounce { get; private set; }
    internal VisualModelBone? BeamSocket { get; private set; }
    internal Vector3[] ElectricFeet { get; private set; } = [];
    internal (Vector3 Back, Vector3 Front)? ElectricRods { get; private set; }
    internal Vector3? FireTail { get; private set; }
    internal Vector3 SearchlightSocket { get; private set; }
    internal Dictionary<int,List<int>> CraterSurfaces { get; } = [];
    internal Vector3[] WindRotors { get; private set; } = [];
    internal Dictionary<int,int> WindShells { get; } = [];
    internal Vector3? FountainTip { get; private set; }
    private readonly List<ToolboxAutoMaterialAnimation> _animations = [];
    private sealed record Socket(PlacedLoop Body, int Index, Matrix4x4 Bind, bool Rigid)
    {
        internal Matrix4x4 At(int frame) => Bind * Body.Palette(frame)[Index];
    }

    private sealed record PlacedLoop(ToolboxActorModel Model, ToolboxActorAnimation Clip, Vector3 Scale, int Offset,
        Socket? Attachment = null)
    {
        // A body, its mask and both hand sockets share one pose per frame.
        private int _bodyFrame = -1;
        private Matrix4x4[]? _bodyPose;

        internal Matrix4x4[] Palette(int frame)
        {
            if (Attachment == null)
            {
                if (_bodyPose == null || _bodyFrame != frame)
                {
                    _bodyPose = Model.SkinPalette(Clip, frame);
                    _bodyFrame = frame;
                }
                return _bodyPose;
            }
            var socket=Attachment.At(frame);
            if (Attachment.Rigid) return Enumerable.Repeat(socket,Model.RestPose.Bones.Count).ToArray();
            var matrices=Model.SkinPalette(Clip,frame);
            for (int i=0;i<matrices.Length;i++) matrices[i]*=socket;
            return matrices;
        }
    }

    private readonly record struct KorokLook(bool Flying,int Color,int Mask,int Left,int Right)
    {
        internal static bool Hidden(string name) => name is "Npc_HiddenKorokFly" or "Npc_HiddenKorokGround";
        internal static KorokLook Read(BotwMapActor actor)
        {
            int Value(string key,int max) =>
                int.TryParse(actor.Properties.FirstOrDefault(p=>p.Path==key)?.Value,out int v) && v>=0 && v<=max ? v : 0;
            bool fly=actor.Name=="Npc_HiddenKorokFly";
            return new(fly, Value("!Parameters/HiddenKorokBodyColor",4), Value("!Parameters/HiddenKorokMaskType",8),
                fly ? 3 : Value("!Parameters/HiddenKorokLeftPlantType",2), Value("!Parameters/HiddenKorokRightPlantType",2));
        }
    }

    private readonly Dictionary<KorokLook, VisualModelData> _koroks=[];
    private readonly Dictionary<VisualModelData,List<PlacedLoop>> _korokLoops=[];
    private VisualModelData? ActorModel(BotwMapActor actor) =>
        KorokLook.Hidden(actor.Name) && _koroks.TryGetValue(KorokLook.Read(actor),out var model)
            ? model : LocalModel(actor.Name);
    private readonly Dictionary<string, PlacedLoop> _loops = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Matrix4x4> _summitIdleOffsets = new(StringComparer.Ordinal);
    internal bool HasAnimatedMaterials => _animations.Count != 0;
    internal void SampleMaterials(double seconds)
    {
        foreach (var animation in _animations) animation.Sample(seconds);
    }
    internal VisualModelData? LocalModel(string actor) => _models.GetValueOrDefault(actor);
    internal bool HasModel(BotwMapActor actor) => ActorModel(actor)?.Meshes.Count > 0;
    internal BotwMapAssets(BotwMapDocument document) => Document = document;
    internal static BotwMapAssets Load(BotwMapSources sources, string section, IProgress<string>? progress = null, CancellationToken cancellation = default)
    {
        sources = sources.ForScene(section);
        progress?.Report("Reading " + section + " Static and Dynamic placements...");
        var layers = new[] { sources.Section(section, "Static"), sources.Section(section, "Dynamic") }.OfType<BotwMapSource>().ToArray();
        if (layers.Length == 0) throw new FileNotFoundException("No map placements found for " + section);
        var result = new BotwMapAssets(new(section, layers));
        var clusters = BotwMapClusters.Load(sources, section, result.Warnings, cancellation);
        result.LoadModels(sources, result.Document.Actors.Select(a => a.Name).Concat(clusters.Select(c => c.Name)), progress, cancellation);
        result.BuildClusters(clusters, cancellation);
        result.LoadEnvironment(sources, section, progress, cancellation);
        return result;
    }
    internal void LoadModels(BotwMapSources sources, IEnumerable<string> names, IProgress<string>? progress = null, CancellationToken cancellation = default)
    {
        sources = sources.ForScene(Document.Section);
        var pending = names.Distinct().Where(n=>!_models.ContainsKey(n)).ToArray();
        if(pending.Length==0 && ActorNames.Length>0)return;
        var result = this; string section = Document.Section;
        var info = new Dictionary<string, IDictionary<string, Byml>>(StringComparer.Ordinal);
        foreach (string root in sources.Roots.Reverse())
        {
            cancellation.ThrowIfCancellationRequested();
            var path = Path.Combine(root, "Actor", "ActorInfo.product.sbyml");
            if (!File.Exists(path)) continue;
            var byml = Byml.FromBinary(BotwMapDocument.Decode(File.ReadAllBytes(path))).GetMap();
            foreach (var actor in byml["Actors"].GetArray())
            { var map = actor.GetMap(); info[map["name"].GetString()] = map; }
        }
        foreach (var (name, entry) in info)
            if (entry.TryGetValue("tags", out var tags) && tags.Type == BymlNodeType.Map)
            {
                var actorTags = tags.GetMap();
                Document.SetActorChest(name, actorTags.ContainsKey("tag9dc91bb3")); // CRC32("TreasureBox")
                string profile = entry.TryGetValue("profile", out var p) ? p.GetString() : "";
                if (name.StartsWith("Enemy_", StringComparison.Ordinal) || profile.Contains("Enemy", StringComparison.Ordinal) || profile == "Guardian")
                    Document.SetEnemyRevival(name, actorTags.ContainsKey("tagb0c9e79a") ? 1 :
                        actorTags.ContainsKey("tagdeb2c8bd") || actorTags.ContainsKey("tag21f1c37a") ? 0 : null);
            }
        var familyFiles = sources.ModelFiles().Distinct(StringComparer.Ordinal).ToArray();
        ActorNames = info.Keys.Concat(sources.Roots.SelectMany(r => Directory.Exists(Path.Combine(r, "Actor", "Pack"))
            ? Directory.EnumerateFiles(Path.Combine(r, "Actor", "Pack"), "*.sbactorpack").Select(Path.GetFileNameWithoutExtension).OfType<string>() : []))
            .Concat(Document.Actors.Select(a => a.Name)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var documents = new Dictionary<string, List<ToolboxBfresDocument>>(StringComparer.Ordinal);
        var animationDocuments = new Dictionary<string,ToolboxBfresDocument?>(StringComparer.Ordinal);
        var textures = new Dictionary<string, VisualModelTexture>(StringComparer.Ordinal);
        var loadedTextures = new HashSet<string>(StringComparer.Ordinal);
        int count = 0;
        foreach (string name in pending)
        foreach (KorokLook? look in KorokLook.Hidden(name)
            ? Document.Actors.Where(a=>a.Name==name).Select(a=>(KorokLook?)KorokLook.Read(a)).Distinct().DefaultIfEmpty()
            : new KorokLook?[]{null})
        {
            cancellation.ThrowIfCancellationRequested();
            progress?.Report($"Loading {section}: {name} ({++count})");
            VisualModelData? model = null;
            List<PlacedLoop>? puzzleLoops=look.HasValue ? [] : null;
            try
            {
                var references = new List<BotwActorModelReference>();
                var parts = new Dictionary<string, (string Archive, string Clip, int Frame)>();
                VisualModelData? body = null;
                var actorAnimations=new List<ToolboxBfresDocument>();
                string[] materialStates = [];
                List<PlayerStateTrack> previewTracks = [];
                string variation = ""; int frame = 0; Vector3 baseScale = Vector3.One;
                var pack = sources.Read($"Actor/Pack/{name}.sbactorpack");
                if (pack != null)
                {
                    var sarc = BotwSarcArchive.Parse(pack.Bytes);
                    var link = sarc.Entries.FirstOrDefault(e => e.Name == $"Actor/ActorLink/{name}.bxml");
                    if (link != null)
                    {
                        string? ai = BotwActorResources.Objects(BotwAampReader.Read(sarc.Read(link).ToArray()).Root)
                            .Select(o => o.Find("AIProgramUser")?.AsString()).FirstOrDefault(s => !string.IsNullOrEmpty(s));
                        if (ai is "TreasureBox" or "GambleTreasureBox")
                            Document.SetActorChest(name, true, ai == "GambleTreasureBox");
                        if (section == "I-6" && name is ("Enemy_Dragon_Grudge" or "Enemy_Dragon_Grudge_Far") && ai != null)
                        {
                            string path = $"Actor/AIProgram/{ai}.baiprog";
                            var entryAI = sarc.Entries.FirstOrDefault(e => e.Name == path);
                            var data = entryAI != null ? sarc.Read(entryAI).ToArray() : sources.Read(path)?.Bytes;
                            if (data != null && ReadSummitIdleOffset(data) is {} offset)
                                _summitIdleOffsets[name] = offset;
                        }
                    }
                    string? asUser=link==null?null:BotwActorResources.Objects(BotwAampReader.Read(sarc.Read(link).ToArray()).Root).Select(o=>o.Find("ASUser")?.AsString()).FirstOrDefault(s=>s!=null);
                    string asPath=$"Actor/ASList/{asUser??name}.baslist";
                    var asEntry=sarc.Entries.FirstOrDefault(e=>e.Name==asPath);
                    var asBytes=asEntry!=null?sarc.Read(asEntry).ToArray():sources.Read(asPath)?.Bytes;
                    if (asBytes != null && (IsShrinePriest(name) || name.StartsWith("Enemy_Dragon_", StringComparison.Ordinal) || asUser == "NewMannequin"))
                        previewTracks = PreviewStates(name, section, asUser == "NewMannequin", asBytes, sarc, sources);
                    bool shrineEntrance = name.StartsWith("DgnObj_DungeonEntrance", StringComparison.Ordinal);
                    if (asBytes != null && (shrineEntrance || BotwMapSources.IsShrine(section)))
                    {
                        var definitions = BotwAampReader.Read(asBytes).Root.FindChild("ASDefines");
                        string? stateFile = BotwActorResources.Objects(definitions)
                            .FirstOrDefault(o => o.Find("Name")?.AsString() == (shrineEntrance ? "OffWait" : "Constant"))?.Find("Filename")?.AsString();
                        if (stateFile != null && (shrineEntrance || stateFile == "DungeonPart_Constant"))
                        {
                            string statePath = $"Actor/AS/{stateFile}.bas";
                            var stateEntry = sarc.Entries.FirstOrDefault(e => e.Name == statePath);
                            var stateBytes = stateEntry != null ? sarc.Read(stateEntry).ToArray() : sources.Read(statePath)?.Bytes;
                            if (stateBytes != null)
                                materialStates = BotwActorResources.Objects(BotwAampReader.Read(stateBytes).Root)
                                    .Where(o => o.Find("TypeIndex")?.AsInt32() == 62)
                                    .Select(o => o.Find("FileName")?.AsString()).OfType<string>().Distinct().ToArray();
                        }
                    }
                    if(asBytes!=null)
                        foreach(var obj in BotwActorResources.Objects(BotwAampReader.Read(asBytes).Root.FindChild("AddReses")))
                            if(obj.Find("Anim")?.AsString() is {Length:>0} animName && animName!="Dummy")
                            {
                                if(!animationDocuments.TryGetValue(animName,out var anim))
                                {
                                    var bytes=sources.Read("Model/"+animName+".sbfres");
                                    animationDocuments[animName]=anim=bytes==null?null:new(bytes.Bytes);
                                }
                                if(anim!=null&&!actorAnimations.Contains(anim))actorAnimations.Add(anim);
                            }
                    string? user = link == null ? null : BotwActorResources.Objects(BotwAampReader.Read(sarc.Read(link).ToArray()).Root).Select(o => o.Find("ModelUser")?.AsString()).FirstOrDefault(s => s != null);
                    string modelPath = $"Actor/ModelList/{user ?? name}.bmodellist";
                    var list = sarc.Entries.FirstOrDefault(e => e.Name == modelPath);
                    var modelBytes = list != null ? sarc.Read(list).ToArray() : sources.Read(modelPath)?.Bytes;
                    if (modelBytes != null)
                    {
                        var metadata = BotwAampReader.Read(modelBytes).Root;
                        var controller = metadata.Objects.FirstOrDefault(o => o.Hash == BotwAampWriter.Crc32("ControllerInfo"));
                        variation = controller?.Find("VariationMatAnim")?.AsString() ?? "";
                        frame = controller?.Find("VariationMatAnimFrame")?.AsInt32() ?? 0;
                        foreach (var data in metadata.FindChild("ModelData")?.Children ?? [])
                        {
                            var resource = data.Objects.FirstOrDefault(o => o.Hash == BotwAampWriter.Crc32("Base"))?.Find("Folder")?.AsString();
                            if (string.IsNullOrEmpty(resource)) continue;
                            int unitStart = references.Count;
                            BotwActorResources.AddModelUnits(references,data,name,resource);
                            // Merged shrine rooms omit Unit and store their geometry in the Base model.
                            if (references.Count == unitStart && name.StartsWith("DgnMrgPrt_", StringComparison.Ordinal))
                                references.Add(new(resource, "Base", ""));
                            else if (references.Count == unitStart && IsShrinePriest(name))
                                references.Add(new(resource, resource, ""));
                        }
                        var scale = BotwActorResources.Objects(metadata).Select(o => o.Find("BaseScale")).FirstOrDefault(p => p != null);
                        if (scale is { Type: 4 }) baseScale = scale.AsVector3();
                        if (references.Count == 0 && user?.Split('_') is ["UMii", var race, var kind]
                            && race is "Korogu" or "Goron" or "Gerudo" or "Rito" or "Zora"
                            && sarc.Entries.FirstOrDefault(e => e.Name.EndsWith(".bumii", StringComparison.Ordinal)) is {} umii)
                        {
                            var settings = BotwAampReader.Read(sarc.Read(umii).ToArray()).Root;
                            int Value(string group, string key, int fallback = 0) => settings.Objects.FirstOrDefault(o =>
                                o.Hash == BotwAampWriter.Crc32(group))?.Find(key)?.AsInt32() ?? fallback;
                            string Part(string suffix, string socket = "")
                            {
                                string part = $"UMii_{race}_{suffix}";
                                references.Add(new(part, part, socket));
                                return part;
                            }
                            if (race == "Korogu")
                            {
                                int color = look?.Color ?? Value("korog", "skin_color");
                                parts[Part("BodyC_M_000")] = ("UMii_Korogu_Body", "UMii_Korogu_Body_ColorChange", color);
                                parts[Part($"Face_M_{look?.Mask ?? Value("korog", "mask"):D3}", "Head")] = ("UMii_Korogu_Face", "UMii_Korogu_Face_ColorChange", color);
                                foreach (var (key, side) in new[]{("left_plant","L"),("right_plant","R")})
                                    if (((side=="L" ? look?.Left : look?.Right) ?? Value("korog", key)) is > 0 and var plant)
                                        Part($"Plant{side}_C_{plant - 1:D3}", "Weapon_" + side);
                            }
                            else
                            {
                                int number = Value("body", "number");
                                string style = Value("body", "type") == 3 ? "BodyS" : "BodyC";
                                string suffix = $"{style}_{kind}_{number:D3}";
                                var part = Part(familyFiles.Contains($"UMii_{race}_{suffix}.sbfres") ? suffix : $"BodyC_{kind}_000");
                                parts[part] = (part, part + "_Body_Color", Value(race.ToLowerInvariant(), race is "Zora" or "Rito" ? "body_color" : "skin_color"));
                                if (race == "Goron" && Value("common", "hat", -1) is >= 0 and var hat)
                                {
                                    string specific = $"Hat_{kind}_{hat:D3}";
                                    Part(familyFiles.Contains($"UMii_Goron_{specific}.sbfres") ? specific : $"Hat_C_{hat:D3}", "Head");
                                }
                                if (race == "Gerudo" && kind != "Y") Part($"Hair_{(kind == "G" ? "G" : "C")}_{Value("gerudo", "hair"):D3}", "Head");
                            }
                        }
                    }
                }
                if (references.Count == 0 && info.TryGetValue(name, out var entry) && entry.TryGetValue("bfres", out var familyName))
                    references.Add(new(familyName.GetString(), entry.TryGetValue("mainModel", out var unit) ? unit.GetString() : name, ""));
                foreach (var reference in references)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (!documents.TryGetValue(reference.Resource, out var family))
                    {
                        family = []; documents[reference.Resource] = family;
                        var filenames = new[] { reference.Resource + ".sbfres" }.Concat(familyFiles.Where(f => f.StartsWith(reference.Resource + "-", StringComparison.Ordinal)
                            && int.TryParse(f.AsSpan(reference.Resource.Length + 1, f.Length - reference.Resource.Length - 8), out _)));
                        foreach (string filename in filenames.Distinct())
                            if (sources.Read("Model/" + filename) is { } bytes) family.Add(new(bytes.Bytes));
                    }
                    if (family.Count == 0) { result.Warnings.Add("Missing model family: " + reference.Resource); continue; }
                    if (loadedTextures.Add(reference.Resource))
                    {
                        foreach (var doc in family) doc.ReadTextures(textures, result.Warnings);
                        foreach (string filename in TextureFiles(reference.Resource, familyFiles))
                            if (sources.Read("Model/" + filename) is { } bytes)
                            {
                                var textureDocument = new ToolboxBfresDocument(bytes.Bytes);
                                var mipSource = !textureDocument.IsSwitch && filename.Contains(".Tex1", StringComparison.Ordinal)
                                    ? sources.Read("Model/" + filename.Replace(".Tex1", ".Tex2", StringComparison.Ordinal)) : null;
                                // A mod's replacement base texture must not inherit vanilla mips.
                                bool sameRoot = mipSource != null && sources.Roots.FirstOrDefault(r => bytes.Path.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) ==
                                    sources.Roots.FirstOrDefault(r => mipSource.Path.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
                                ToolboxBfresDocument? mipDocument = null;
                                if (sameRoot)
                                {
                                    try { mipDocument = new ToolboxBfresDocument(mipSource!.Bytes); }
                                    catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
                                    { result.Warnings.Add($"Mip texture {filename}: {ex.Message}; using generated mipmaps."); }
                                }
                                textureDocument.ReadTextures(textures, result.Warnings, mipDocument);
                            }
                    }
                    foreach (var doc in family.Where(d => d.Models.Any(m => (string)m.Name == reference.Model)))
                    {
                        if (name.StartsWith("Mannequin_", StringComparison.Ordinal))
                        {
                            dynamic unit = doc.Models.First(m => (string)m.Name == reference.Model);
                            var missing = ToolboxBfresDocument.Items((object)unit.Materials)
                                .SelectMany(m => ToolboxBfresDocument.Items((object)m.TextureRefs)).Select(t => t is string key ? key : (string)t.Name)
                                .Where(t => t.StartsWith("Link_", StringComparison.Ordinal) && !textures.ContainsKey(t)).ToHashSet(StringComparer.Ordinal);
                            if (missing.Count != 0)
                                foreach (var f in TextureFiles("Link", familyFiles))
                                    if (sources.Read("Model/"+f) is {} shared)
                                        new ToolboxBfresDocument(shared.Bytes).ReadTextures(textures, result.Warnings, only: missing);
                        }
                        var appearance = ToolboxActorAppearance.Read(doc, variation, frame, result.Warnings);
                        ToolboxBfresDocument? palette = null;
                        if (parts.TryGetValue(reference.Model, out var stateColor))
                        {
                            if (stateColor.Archive == reference.Resource) palette = doc;
                            else if (!animationDocuments.TryGetValue(stateColor.Archive, out palette))
                                animationDocuments[stateColor.Archive] = palette = sources.Read("Model/" + stateColor.Archive + ".sbfres") is {} data ? new(data.Bytes) : null;
                            if (palette != null)
                                foreach (var selection in ToolboxActorAppearance.Read(palette, stateColor.Clip, stateColor.Frame, result.Warnings))
                                    appearance[selection.Key] = selection.Value;
                        }
                        var hiddenMaterials = new HashSet<string>(StringComparer.Ordinal);
                        var hiddenBones = new HashSet<string>(StringComparer.Ordinal);
                        foreach (var track in previewTracks)
                        {
                            if (track.Type == 39) PlayerEquipmentState.ReadVisibility(doc, track, hiddenMaterials);
                            if (track.Type != 6) continue;
                            dynamic? vis = ToolboxBfresDocument.Items((object)((dynamic)doc.Resource).BoneVisibilityAnims)
                                .FirstOrDefault(v => (string)v.Name == track.Clip);
                            if (vis == null) continue;
                            var curves = ToolboxBfresDocument.Items((object)vis.Curves);
                            string[] boneNames = ((IEnumerable<string>)vis.Names).ToArray();
                            for (int i=0; i<boneNames.Length; i++)
                            {
                                dynamic? curve = curves.FirstOrDefault(c => (uint)c.AnimDataOffset == i);
                                if (!(curve == null ? (bool)vis.BaseDataList[i] : PlayerEquipmentState.BooleanCurve(curve, track.Frame)))
                                    hiddenBones.Add(boneNames[i]);
                            }
                        }
                        if (BotwMapSources.IsBeast(section) && name is "DgnObj_RemainsTerminalBody_A" or "DgnObj_RemainsClearTerminalBody_A_01")
                        {
                            // These models use opposite visibility keys for the map selection shells.
                            float normal = name == "DgnObj_RemainsTerminalBody_A" ? 1 : 0;
                            PlayerEquipmentState.ReadVisibility(doc, new(39, reference.Model, normal, normal), hiddenMaterials);
                        }
                        var animatedModel = new ToolboxActorModel(doc, reference.Model, textures, appearance, result.Warnings, hiddenMaterials, hiddenBones: hiddenBones, mapGeometry: true);
                        if (palette != null) animatedModel.AutoMaterials.ApplyState(palette, stateColor.Clip, stateColor.Frame, result.Warnings);
                        foreach(var animation in actorAnimations)if(!ReferenceEquals(doc,animation))animatedModel.AutoMaterials.AddAutomatic(animation,result.Warnings);
                        foreach (var clip in previewTracks.Where(t => t.Type is 62 or 63 or 64).Select(t => t.Clip).Distinct())
                            animatedModel.AutoMaterials.PlayState(doc, clip, result.Warnings);
                        foreach (var state in materialStates)
                        foreach (var animation in actorAnimations)
                            animatedModel.AutoMaterials.PlayState(animation, state, result.Warnings,
                                BotwMapSources.IsShrine(section) && name.StartsWith("DgnMrgPrt_", StringComparison.Ordinal));
                        if (name == "DgnObj_DLC_Weapon_Sword_502" && reference.Model == "Weapon_Sword_502")
                        {
                            // Keep the placed 502 geometry; the fully charged preview uses the 503 blade track.
                            if (sources.Read("Model/Weapon_Sword_503.sbfres") is {} charged)
                                animatedModel.AutoMaterials.PlayState(new(charged.Bytes), "Weapon_Sword_503_Max", result.Warnings,
                                    trackAlias: ("Mt_Sword_502_Blade", "Mt_Sword_503_Blade"));
                            else animatedModel.AutoMaterials.PlayState(doc, "Weapon_Sword_502_Max", result.Warnings);
                        }
                        if (name is "FldObj_MapTower_A_01" or "FldObj_MapTower_A_01_First" or "FldObj_MapTowerLong_A_01" &&
                            animationDocuments.TryGetValue("FldObj_MapTower_Animation", out var tower) && tower != null)
                            animatedModel.AutoMaterials.PlayState(tower, "FldObj_MapTower_A_01_OffWait", result.Warnings);
                        if (name is "RemainsWater" or "RemainsWind" or "RemainsFire" or "RemainsElectric" || (BotwMapSources.IsBeast(section) && (name.StartsWith("DgnObj_Ibutsu",StringComparison.Ordinal) || name == "DgnObj_RemainsClearTerminalBody_A_01")))
                            animatedModel.AutoMaterials.PlayState(doc, "DgnObj_Ibutsu_Before", result.Warnings);
                        if (BotwMapSources.IsBeast(section))
                        {
                            string? loop = name switch
                            {
                                "DgnObj_RemainsTerminalBody_A" => "DgnObj_RemainsTerminalBody_A_01_Roop",
                                "DgnObj_WarpPoint_Remains" => "DgnObj_WarpPoint_WarpOnwait",
                                "FldObj_Terminal_A_01" or "FldObj_DownloadTerminal_A_01" => "Obj_TouchTerminal_A_01_ActivateWait",
                                _ => null
                            };
                            if (loop != null) animatedModel.AutoMaterials.PlayState(doc,loop,result.Warnings);
                        }
                        if (animatedModel.AutoMaterials.HasTracks) result._animations.Add(animatedModel.AutoMaterials);
                        var actorModel = animatedModel.RestPose;
                        model ??= Empty();
                        if (previewTracks.FirstOrDefault(t => t.Type == 67) is {} idle &&
                            actorAnimations.SelectMany(a => a.SkeletalAnimations).FirstOrDefault(a => (string)a.Name == idle.Clip) is {} skeletal)
                        {
                            var clip = new ToolboxActorAnimation((object)skeletal, reference.Resource);
                            if (clip.FrameCount > 1 && !IsShrinePriest(name)) _loops[name] = new(animatedModel, clip, baseScale, model.Meshes.Count);
                            actorModel = animatedModel.Pose(clip, IsShrinePriest(name) ? idle.Start ?? 0 : 0);
                        }
                        // Keep the raised trunk and its nozzle in the same field pose.
                        if (name == "RemainsWater" && sources.Read("Model/DgnObj_IbutsuWaterField_A_Animation.sbfres") is {} field &&
                            new ToolboxBfresDocument(field.Bytes).SkeletalAnimations.FirstOrDefault(a => (string)a.Name == "Field_Wait") is {} wait)
                        {
                            actorModel = animatedModel.Pose(new ToolboxActorAnimation((object)wait, reference.Resource),0);
                            if (actorModel.Bones.FirstOrDefault(b=>b.Name=="Nose_12") is {} tip)
                                result.FountainTip = (tip.Position + tip.AxisX * 4) * baseScale;
                        }
                        if (name == "RemainsWind" && sources.Read("Model/DgnObj_IbutsuWindField_A_Animation.sbfres") is {} flight &&
                            new ToolboxBfresDocument(flight.Bytes).SkeletalAnimations.FirstOrDefault(a => (string)a.Name == "Wait") is {} flying)
                        {
                            var clip = new ToolboxActorAnimation((object)flying, reference.Resource);
                            actorModel = animatedModel.Pose(clip,0);
                            _loops[name] = new(animatedModel, clip, baseScale, model.Meshes.Count);
                            WindRotors = actorModel.Bones.Where(b => b.Name.StartsWith("Propeller_", StringComparison.Ordinal))
                                .Select(b => b.Position * baseScale).ToArray();
                        }
                        if (section == BotwMapSources.Medoh && name is ("DgnObj_IbutsuWindPropeller_A_01" or "DgnObj_IbutsuWindPropeller_A_02" or "DgnObj_Fan_A_01") &&
                            doc.SkeletalAnimations.FirstOrDefault(a => string.Equals((string)a.Name, reference.Model + "_Auto", StringComparison.OrdinalIgnoreCase)) is {} rotor)
                        {
                            var clip = new ToolboxActorAnimation((object)rotor, reference.Resource);
                            if (clip.FrameCount > 1) _loops[name] = new(animatedModel, clip, baseScale, model.Meshes.Count);
                        }
                        if (name == "RemainsElectric")
                        {
                            // Only the start of the first stride has no baked travel along the desert route.
                            if (sources.Read("Model/DgnObj_IbutsuElectricField_A_Animation.sbfres") is {} walk &&
                                new ToolboxBfresDocument(walk.Bytes).SkeletalAnimations.FirstOrDefault(a => (string)a.Name == "Move_Walk_Move_A") is {} stride)
                                actorModel = animatedModel.Pose(new ToolboxActorAnimation((object)stride, reference.Resource),0);
                            result.ElectricFeet = actorModel.Bones
                                .Where(b => b.Name is "Arm_10_L" or "Arm_10_R" or "Leg_10_L" or "Leg_10_R")
                                .Select(b => new Vector3(b.Position.X,0,b.Position.Z)*baseScale).ToArray();
                            // Both electrodes are baked into the same rigid mesh without locator bones.
                            if (actorModel.Meshes.FirstOrDefault(m=>m.Name.Contains("__Mt_DgnObj_IbtElectricFld_WallB_27__",StringComparison.Ordinal)) is {} rods)
                            {
                                var vertices=rods.Vertices;
                                Vector3 front=default, back=default;
                                for (int i=0;i+7<vertices.Length;i+=8)
                                {
                                    var v=new Vector3(vertices[i],vertices[i+1],vertices[i+2]);
                                    if (v.Z>0 && v.Y>front.Y) front=v;
                                    if (v.Z<0 && v.Y>back.Y) back=v;
                                }
                                if (front.Y>0 && back.Y>0) result.ElectricRods=(back*baseScale,front*baseScale);
                            }
                        }
                        if (name == "RemainsFire")
                        {
                            // Place*_Wait and Field_Move include the mountain trajectory. Map placements already own that transform.
                            if (sources.Read("Model/DgnObj_IbutsuFireField_A_Animation.sbfres") is {} fire &&
                                new ToolboxBfresDocument(fire.Bytes).SkeletalAnimations.FirstOrDefault(a => (string)a.Name == "Wait_A") is {} rest)
                                actorModel = animatedModel.Pose(new ToolboxActorAnimation((object)rest, reference.Resource),0);
                            if (actorModel.Bones.FirstOrDefault(b=>b.Name=="Tail_8") is {} tail)
                                result.FireTail = tail.Position * baseScale;
                        }
                        if (name == "RemainsFire_Drone_A_01" && actorModel.Bones.FirstOrDefault(b=>b.Name=="Searchlight") is {} lamp)
                            result.SearchlightSocket = lamp.Position * baseScale;
                        if (name is "SitRemainsWater" or "SitRemainsWind" or "SitRemainsFire" or "SitRemainsElec")
                            result.BeamSocket = actorModel.Bones.FirstOrDefault(b=>b.Name=="Loc_Beam");
                        var transform = Matrix4x4.CreateScale(baseScale);
                        if (look is {} puzzle && reference.Model=="UMii_Korogu_BodyC_M_000" &&
                            actorAnimations.SelectMany(a=>a.SkeletalAnimations).FirstOrDefault(a=>
                                (string)a.Name==(puzzle.Flying ? "Default_Wait_Fly" : "Default_Wait")) is {} waitClip)
                        {
                            var idleClip=new ToolboxActorAnimation((object)waitClip,reference.Resource);
                            puzzleLoops!.Add(new(animatedModel,idleClip,baseScale,model.Meshes.Count));
                            actorModel=animatedModel.Pose(idleClip,0);
                            body=animatedModel.RestPose;
                        }
                        if (puzzleLoops is { Count: > 0 } && reference.BindBone.Length!=0 &&
                            body?.Bones.FirstOrDefault(b=>b.Name==reference.BindBone) is {} joint)
                        {
                            // Faces start upright; equipment is authored in the hand's local axes.
                            var bind=joint.Name=="Head" ? Matrix4x4.CreateTranslation(joint.Position) : joint.WorldMatrix;
                            ToolboxActorAnimation? spin=null;
                            if (reference.Resource=="UMii_Korogu_PlantL_C_002")
                            {
                                string library=reference.Resource+"_Animation";
                                if (!animationDocuments.TryGetValue(library,out var rotorDoc))
                                    animationDocuments[library]=rotorDoc=sources.Read("Model/"+library+".sbfres") is {} bytes ? new(bytes.Bytes) : null;
                                if (rotorDoc?.SkeletalAnimations.FirstOrDefault(a=>(string)a.Name==reference.Model+"_Equip") is {} equip)
                                    spin=new ToolboxActorAnimation((object)equip,reference.Resource);
                            }
                            var attachment=new Socket(puzzleLoops[0],joint.Index,bind,spin==null);
                            puzzleLoops.Add(new(animatedModel,spin ?? puzzleLoops[0].Clip,baseScale,model.Meshes.Count,attachment));
                            transform=attachment.At(0)*transform;
                            if (spin!=null) actorModel=animatedModel.Pose(spin,0);
                        }
                        else if (parts.Count != 0)
                        {
                            body ??= actorModel;
                            if (reference.BindBone.Length != 0 && body.Bones.FirstOrDefault(b => b.Name == reference.BindBone) is {} socket)
                            {
                                // UMii parts are separate upright actors in bind pose. The
                                // anatomical joint's local axes are not the part's model axes.
                                transform = Matrix4x4.CreateTranslation(socket.Position) * transform;
                            }
                        }
                        foreach (var mesh in actorModel.Meshes) ShrineSceneAssets.AddMesh(model, mesh, transform, mesh.Name);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            { result.Warnings.Add(name + ": " + ex.Message); }
            if (look is {} appearanceKey && model is { Meshes.Count: > 0 })
            {
                _koroks[appearanceKey]=model;
                if (puzzleLoops is { Count: > 0 }) _korokLoops[model]=puzzleLoops;
            }
            if (!_models.ContainsKey(name) || _models[name]==null) _models[name]=model;
        }
    }
    private static Matrix4x4? ReadSummitIdleOffset(byte[] program)
    {
        foreach (var action in BotwAampReader.Read(program).Root.FindChild("Action")?.Children ?? [])
        {
            var def = action.Objects.FirstOrDefault(o => o.Hash == BotwAampWriter.Crc32("Def"));
            // The cursed and cured waits both use Wait_Runel, but have different anchors.
            if (def?.Find("ClassName")?.AsString() != "DragonFixPlacement" ||
                def.Find("Name")?.AsString() != "\u6028\u5ff5\u5f85\u6a5f") continue;
            var settings = action.Objects.FirstOrDefault(o => o.Hash == BotwAampWriter.Crc32("SInst"));
            if (settings?.Find("Position") is not { Type: 4 } p || settings.Find("Rotate") is not { Type: 4 } r) continue;
            // Relative to the retail map spawn so intentional placement edits still move the preview.
            var delta = p.AsVector3() - new Vector3(3932.046875f, 590f, 1348.1953125f);
            var rot = r.AsVector3();
            return Matrix4x4.CreateRotationX(rot.X) * Matrix4x4.CreateRotationY(rot.Y) *
                Matrix4x4.CreateRotationZ(rot.Z) * Matrix4x4.CreateTranslation(delta);
        }
        return null;
    }

    private float _electricGroundOffset;
    internal Matrix4x4 PreviewMatrix(BotwMapActor actor)
    {
        if ((actor.Name,actor.Hash) is ("RemainsElectric",0x0266ec8d or 0x44c9c167) or
            ("RemainsElectric_Far",0x373c7bfc or 0x209737e2))
            return actor.Matrix * Matrix4x4.CreateTranslation(0,_electricGroundOffset,0);
        return (actor.Name, actor.Hash) is ("Enemy_Dragon_Grudge", 0xf29c34ae) or ("Enemy_Dragon_Grudge_Far", 0x282479a6) &&
            _summitIdleOffsets.TryGetValue(actor.Name, out var offset) ? offset * actor.Matrix : actor.Matrix;
    }

    // The roaming actor's route origin is above the dunes. Resolve the preview pose
    // once on load so subsequent vertical edits still move it by the user's delta.
    private void GroundElectricPose()
    {
        if (ElectricFeet.Length!=4 || Document.Actors.FirstOrDefault(a=>a.Name=="RemainsElectric" &&
            a.Hash is 0x0266ec8d or 0x44c9c167) is not {} actor) return;
        float gap=0;
        foreach (var foot in ElectricFeet)
        {
            var p=Vector3.Transform(foot,actor.Matrix);
            if (TerrainHeight(p) is not {} height || p.Y-height is <0 or >18) return;
            gap=Math.Max(gap,p.Y-height);
        }
        _electricGroundOffset=-gap;
    }

    private static bool IsShrinePriest(string name) => name.StartsWith("Npc_DungeonPriest", StringComparison.Ordinal);

    private static AampReadList? PriestWaitElement(AampReadList elements, string section)
    {
        int number = BotwMapSources.IsShrine(section) && int.TryParse(section.AsSpan(7), out int n) ? n : -1;
        var seen = new HashSet<int>();
        int index = 0;
        while (seen.Add(index) && elements.FindChild($"Element{index}") is {} element)
        {
            var parameters = element.Objects.FirstOrDefault(o => o.Find("TypeIndex") != null);
            if (parameters?.Find("TypeIndex")?.AsInt32() == 67) return element;
            if (parameters?.Find("TypeIndex")?.AsInt32() != 19) return null;
            var cases = element.FindChild("Extend")?.FindChild("IntArray")?.Objects.FirstOrDefault();
            var children = element.Objects.FirstOrDefault(o => o.Find("Child0") != null);
            if (cases == null || children == null) return null;
            int? next = null;
            for (int i = 0; i < cases.Parameters.Count; i++)
            {
                int? value = cases.Find($"Value{i}")?.AsInt32();
                if (value != number && value != int.MinValue) continue;
                if (children.Find($"Child{i}") is not {} child) return null;
                next = child.AsInt32();
                if (value == number) break;
            }
            if (!next.HasValue) return null;
            index = next.Value;
        }
        return null;
    }

    private static List<PlayerStateTrack> PreviewStates(string name, string section, bool mannequin, byte[] asList, BotwSarcArchive archive, BotwMapSources sources)
    {
        List<PlayerStateTrack> tracks = [];
        bool cursed = name is "Enemy_Dragon_Grudge" or "Enemy_Dragon_Grudge_Far";
        foreach (var state in BotwActorResources.Objects(BotwAampReader.Read(asList).Root.FindChild("ASDefines")))
        {
            var key = state.Find("Name")?.AsString();
            if (key == null || !(mannequin ? key == "VisibleOn" : IsShrinePriest(name) ? key == "Wait" : key.StartsWith("Horn_", StringComparison.Ordinal) ||
                (cursed ? key is "Color_Grudge" or "First_Runel_Grudge" || key.EndsWith("_Visible", StringComparison.Ordinal) :
                key.StartsWith("Color_", StringComparison.Ordinal) || key.EndsWith("_Invisible", StringComparison.Ordinal)))) continue;
            var file = $"Actor/AS/{state.Find("Filename")?.AsString()}.bas";
            var entry = archive.Entries.FirstOrDefault(e => e.Name == file);
            var bytes = entry != null ? archive.Read(entry).ToArray() : sources.Read(file)?.Bytes;
            if (bytes == null) continue;
            if (BotwAampReader.Read(bytes).Root.FindChild("Elements") is not {} elements) continue;
            IEnumerable<AampReadList> selected = IsShrinePriest(name)
                ? PriestWaitElement(elements, section) is {} pose ? [pose] : []
                : elements.Children;
            foreach (var element in selected)
            {
                var p = element.Objects.FirstOrDefault(o => o.Find("FileName") != null);
                if (p?.Find("TypeIndex")?.AsInt32() is not {} type || p.Find("FileName")?.AsString() is not {} clip) continue;
                var ctrl = element.FindChild("Extend")?.FindChild("FrameCtrl")?.Objects.FirstOrDefault();
                tracks.Add(new(type, clip, ctrl?.Find("StartFrame")?.AsSingle(), ctrl?.Find("EndFrame")?.AsSingle()));
            }
        }
        return tracks;
    }
    private void LoadEnvironment(BotwMapSources sources, string section, IProgress<string>? progress, CancellationToken cancellation)
    {
        if (BotwMapSources.IsIndoor(section) && !BotwMapSources.IsBeast(section))
        {
            ShrineLightLongitude = 135; // WorldMgr's DungeonEnv default.
            if (sources.Read($"Map/DungeonData/{BotwMapSources.MapType(section)}/{section}.bdgnenv") is {} env)
            {
                var settings = BotwActorResources.Objects(BotwAampReader.Read(env.Bytes).Root)
                    .FirstOrDefault(o => o.Hash == BotwAampWriter.Crc32("DungeonEnv"));
                if (settings?.Find("LightLongitude") is { Type: 1 } p && float.IsFinite(p.AsSingle()))
                    ShrineLightLongitude = p.AsSingle();
            }
            float azimuth = ShrineLightLongitude.Value * MathF.PI / 180;
            const float elevationY = .906308f;
            float horizontal = MathF.Sqrt(1 - elevationY * elevationY);
            ShrineLightDirection = new(horizontal * MathF.Sin(azimuth), elevationY, horizontal * MathF.Cos(azimuth));
            if (_models.GetValueOrDefault("DgnMrgPrt_" + section) is {} room)
                ShrineBounce = EstimateRoomBounce(room, ShrineLightDirection, cancellation);
            return;
        }
        var result = this;
        progress?.Report("Loading terrain...");
        try
        {
            var sunTextures = new Dictionary<string, VisualModelTexture>(StringComparer.Ordinal);
            foreach (string file in new[] { "Obj_Sun_A.sbfres", "Obj_Sun_A.Tex.sbfres", "Obj_Sun_A.Tex1.sbfres" })
                if (sources.Read("Model/" + file) is {} sun)
                    new ToolboxBfresDocument(sun.Bytes).ReadTextures(sunTextures, result.Warnings);
            result.SunTexture = sunTextures.GetValueOrDefault("Etc_Sun_A_Alb");
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException) { result.Warnings.Add("Sun: " + ex.Message); }
        if (BotwMapSources.IsBeast(section)) return;
        try
        {
            result._terrain = BotwMapTerrain.Load(sources, section, cancellation);
            GroundElectricPose();
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException) { result.Warnings.Add("Terrain: " + ex.Message); }
        cancellation.ThrowIfCancellationRequested();
    }
    private static VisualModelData Empty() => new() { BoundsMinimum = new(float.MaxValue), BoundsMaximum = new(float.MinValue) };
    internal static IEnumerable<string> TextureFiles(string resource, IEnumerable<string> files) =>
        new[] { resource + ".Tex.sbfres", resource + ".Tex1.sbfres" }.Concat(files.Where(f =>
            f.Length > resource.Length + 13 && f.StartsWith(resource + ".Tex1.", StringComparison.Ordinal) && f.EndsWith(".sbfres", StringComparison.Ordinal) &&
            int.TryParse(f.AsSpan(resource.Length + 6, f.Length - resource.Length - 13), out int part) && part > 0))
        .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
    // Low-frequency, single-bounce estimate for the runtime environment cube.
    // Only opaque baked room surfaces contribute, not symbols' emitted radiance.
    private static Vector3 EstimateRoomBounce(VisualModelData room, Vector3 light, CancellationToken cancellation)
    {
        Vector3 sum = default; float area = 0;
        static int Pixel(VisualModelTexture t, Vector2 uv)
        {
            int x = Math.Clamp((int)((uv.X - MathF.Floor(uv.X)) * t.Width), 0, t.Width - 1);
            int y = Math.Clamp((int)((uv.Y - MathF.Floor(uv.Y)) * t.Height), 0, t.Height - 1);
            return (y * t.Width + x) * 4;
        }
        static float Channel(byte b, bool srgb)
        {
            float x = b / 255f;
            return !srgb ? x : x <= .04045f ? x / 12.92f : MathF.Pow((x + .055f) / 1.055f, 2.4f);
        }
        foreach (var m in room.Meshes)
        {
            cancellation.ThrowIfCancellationRequested();
            var mat = m.Material.Botw;
            if (mat == null || mat.Options.GetValueOrDefault("enable_bake_texture") != 1 ||
                mat.Textures[0] is not {} alb || mat.Textures[4] is not {} bake ||
                !mat.Parameters.TryGetValue("gsys_bake_st0", out var st) || st.Length < 4) continue;
            var uv = m.UvSets.FirstOrDefault(u => u.Name == mat.UvSets[0])?.Coordinates;
            var uv1 = m.UvSets.FirstOrDefault(u => u.Name == mat.UvSets[1])?.Coordinates;
            if (uv == null || uv1 == null || alb.Width * (long)alb.Height * 4 != alb.Pixels.Length ||
                bake.Width * (long)bake.Height * 4 != bake.Pixels.Length) continue;
            Vector3 Vec(int i, int off) => new(m.Vertices[i*8+off], m.Vertices[i*8+off+1], m.Vertices[i*8+off+2]);
            static Vector2 UV(float[] coords, int i) => new(coords[2*i], coords[2*i+1]);
            for (int f = 0; f + 2 < m.Indices.Length; f += 3)
            {
                int a = (int)m.Indices[f], b = (int)m.Indices[f+1], c = (int)m.Indices[f+2];
                float weight = Vector3.Cross(Vec(b,0)-Vec(a,0), Vec(c,0)-Vec(a,0)).Length();
                var n = Vec(a,3)+Vec(b,3)+Vec(c,3);
                if (!(weight > 0 && n.LengthSquared() > 0)) continue;
                area += weight;
                float cosine = Vector3.Dot(Vector3.Normalize(n), light);
                if (cosine <= 0) continue;
                int p = Pixel(alb, (UV(uv,a)+UV(uv,b)+UV(uv,c))/3);
                var atlas = (UV(uv1,a)+UV(uv1,b)+UV(uv1,c))/3 * new Vector2(st[0],st[1]) + new Vector2(st[2],st[3]);
                float visibility = bake.Pixels[Pixel(bake,atlas)] / 255f;
                sum += new Vector3(Channel(alb.Pixels[p],alb.IsSrgb), Channel(alb.Pixels[p+1],alb.IsSrgb),
                    Channel(alb.Pixels[p+2],alb.IsSrgb)) * (weight * cosine * visibility);
            }
        }
        return area > 0 ? sum / area : Vector3.Zero;
    }

    internal void BuildClusters(List<BotwMapClusters.Instance> instances, CancellationToken cancellation)
    {
        var placed = Empty();
        long vertices = 0;
        int omitted = 0;
        // Place the uncommon props first so dense fields of grass cannot crowd out furniture.
        foreach (var group in instances.GroupBy(i => i.Name).OrderBy(g => g.Count()))
        {
            cancellation.ThrowIfCancellationRequested();
            if (LocalModel(group.Key) is not {} model || model.Meshes.Count == 0)
            {
                Warnings.Add("No cluster model: " + group.Key);
                continue;
            }
            long cost = model.Meshes.Sum(m => (long)m.Vertices.Length / 8);
            int index = 0;
            foreach (var item in group)
            {
                cancellation.ThrowIfCancellationRequested();
                if (vertices + cost > 1500000 || placed.Meshes.Count + model.Meshes.Count > 5000)
                {
                    omitted += group.Count() - index;
                    break;
                }
                vertices += cost;
                var matrix = item.Matrix;
                string prefix = $"{BotwMapClusters.Prefix}{item.Name}/{index++}/";
                foreach (var mesh in model.Meshes)
                    ShrineSceneAssets.AddMesh(placed, mesh, matrix, prefix + mesh.Name);
            }
        }
        if (omitted != 0) Warnings.Add($"{omitted} clustered scenery instances omitted at the preview limit.");
        _clusters = placed.Meshes.Count == 0 ? null : placed;
    }

    internal VisualModelData BuildModel()
    {
        var result = new VisualModelData { SourcePath = Document.Section, BoundsMinimum = new(float.MaxValue), BoundsMaximum = new(float.MinValue) }; RenderedActors = 0; long vertices = 0;
        WindShells.Clear();
        CraterSurfaces.Clear();
        var markers = Empty();
        var loops = new List<(PlacedLoop Loop, BotwMapActor Actor, int First)>();
        foreach (var actor in Document.Actors)
        {
            if (ActorModel(actor) is not { } source || source.Meshes.Count == 0)
            {
                _placed.Remove(actor.Index);
                if (!_markers.TryGetValue(actor.Index, out var marker) || marker.Name != actor.Name || marker.Hash != actor.Hash || marker.Transform != actor.Transform)
                {
                    var placed = Empty(); BotwMapMarker.Add(placed, actor);
                    _markers[actor.Index] = marker = (actor.Hash, actor.Name, actor.Transform, placed);
                }
                markers.Meshes.AddRange(marker.Model.Meshes); markers.TriangleCount += marker.Model.TriangleCount;
                markers.BoundsMinimum = Vector3.Min(markers.BoundsMinimum, marker.Model.BoundsMinimum);
                markers.BoundsMaximum = Vector3.Max(markers.BoundsMaximum, marker.Model.BoundsMaximum);
                continue;
            }
            _markers.Remove(actor.Index);
            if (!_placed.TryGetValue(actor.Index, out var cached) || cached.Name != actor.Name || cached.Hash != actor.Hash || cached.Transform != actor.Transform)
            {
                var placed = Empty();
                var matrix = PreviewMatrix(actor);
                foreach (var mesh in source.Meshes) ShrineSceneAssets.AddMesh(placed, mesh, matrix, actor.Index + ":" + actor.Name + "/" + mesh.Name);
                _placed[actor.Index] = cached = (actor.Hash, actor.Name, actor.Transform, placed);
            }
            vertices += cached.Model.Meshes.Sum(m => (long)m.Vertices.Length / 8);
            if (vertices > 16000000) throw new InvalidDataException("Section exceeds the 16 million preview vertex limit.");
            if (_korokLoops.TryGetValue(source,out var puzzle))
                foreach (var part in puzzle)
                    loops.Add((part,actor,result.Meshes.Count+part.Offset));
            else if (_loops.TryGetValue(actor.Name, out var loop) && cached.Model.Meshes.Count >= loop.Offset + loop.Model.RestPose.Meshes.Count)
                loops.Add((loop, actor, result.Meshes.Count + loop.Offset));
            // The PTCL shield uses the placed barrier mesh, including any editor transform.
            if (actor.Name == "RemainsWind_Barrier_A_01")
                WindShells[actor.Index] = result.Meshes.Count;
            if (BotwPtcl.IsLavaMesh(actor.Name))
            {
                List<int> surfaces=[];
                for (int i=0;i<cached.Model.Meshes.Count;i++)
                    if (cached.Model.Meshes[i].Name.Contains("__Mt_Lava",StringComparison.Ordinal))
                        surfaces.Add(result.Meshes.Count+i);
                CraterSurfaces[actor.Index]=surfaces;
            }
            Append(cached.Model); RenderedActors++;
        }
        if (_terrain != null) Append(_terrain);
        if (_clusters != null) Append(_clusters);
        // Hidden trigger volumes must not enlarge the scene's clipping range or initial framing.
        if (result.Meshes.Count == 0 && markers.Meshes.Count > 0) Append(markers);
        else { result.Meshes.AddRange(markers.Meshes); result.TriangleCount += markers.TriangleCount; }
        if (result.Meshes.Count == 0) result.BoundsMinimum = result.BoundsMaximum = BotwMapSources.Center(Document.Section);
        if (loops.Count > 0)
        {
            foreach (var (loop, actor, first) in loops)
                result.MapSkins.Add(new(first, loop.Model.SkinParts, Matrix4x4.CreateScale(loop.Scale) * PreviewMatrix(actor),
                    seconds => (int)(seconds * loop.Clip.FramesPerSecond % loop.Clip.FrameCount),
                    loop.Palette));
            var frames = new Dictionary<int,int>();
            result.SampleMapPose = Sample;
            IEnumerable<int> Sample(double seconds, ISet<int> hidden)
            {
                foreach (var (loop, actor, first) in loops)
                {
                    if (hidden.Contains(first)) continue;
                    int frame = (int)(seconds * loop.Clip.FramesPerSecond % loop.Clip.FrameCount);
                    if (frames.TryGetValue(first, out int previous) && previous == frame) continue;
                    frames[first] = frame;
                    var pose = loop.Attachment?.Rigid==true ? loop.Model.RestPose : loop.Model.Pose(loop.Clip, frame);
                    var placed = Empty();
                    var matrix = Matrix4x4.CreateScale(loop.Scale) * PreviewMatrix(actor);
                    if (loop.Attachment is {} socket) matrix=socket.At(frame)*matrix;
                    for (int i=0; i<pose.Meshes.Count; i++)
                    {
                        ShrineSceneAssets.AddMesh(placed, pose.Meshes[i], matrix, result.Meshes[first+i].Name);
                        result.Meshes[first+i] = placed.Meshes[i];
                        yield return first+i;
                    }
                }
            }
        }
        return result;
        void Append(VisualModelData model)
        {
            result.Meshes.AddRange(model.Meshes); result.TriangleCount += model.TriangleCount;
            result.BoundsMinimum = Vector3.Min(result.BoundsMinimum, model.BoundsMinimum); result.BoundsMaximum = Vector3.Max(result.BoundsMaximum, model.BoundsMaximum);
        }
    }
    internal static VisualModelData Preview(VisualModelData source, IEnumerable<int> selected, Matrix4x4 delta)
    {
        var result = Empty(); var ids = selected.ToHashSet();
        foreach (var mesh in source.Meshes)
            if (ShrineSceneAssets.MeshActorIndex(mesh) is { } owner && ids.Contains(owner)) ShrineSceneAssets.AddMesh(result, mesh, delta, mesh.Name);
            else { result.Meshes.Add(mesh); result.TriangleCount += mesh.Indices.Length / 3; }
        result.BoundsMinimum = Vector3.Min(result.BoundsMinimum, source.BoundsMinimum); result.BoundsMaximum = Vector3.Max(result.BoundsMaximum, source.BoundsMaximum);
        return result;
    }
}
