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
    internal VisualModelTexture? SunTexture { get; private set; }
    internal float? ShrineLightLongitude { get; private set; }
    internal Vector3 ShrineLightDirection { get; private set; }
    internal Vector3 ShrineBounce { get; private set; }
    private readonly List<ToolboxAutoMaterialAnimation> _animations = [];
    private sealed record PlacedLoop(ToolboxActorModel Model, ToolboxActorAnimation Clip, Vector3 Scale, int Offset);
    private readonly Dictionary<string, PlacedLoop> _loops = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Matrix4x4> _summitIdleOffsets = new(StringComparer.Ordinal);
    internal bool HasAnimatedMaterials => _animations.Count != 0;
    internal void SampleMaterials(double seconds) { foreach (var animation in _animations) animation.Sample(seconds); }
    internal bool HasModel(BotwMapActor actor) => _models.GetValueOrDefault(actor.Name)?.Meshes.Count > 0;
    internal BotwMapAssets(BotwMapDocument document) => Document = document;
    internal static BotwMapAssets Load(BotwMapSources sources, string section, IProgress<string>? progress = null, CancellationToken cancellation = default)
    {
        sources = sources.ForScene(section);
        progress?.Report("Reading " + section + " Static and Dynamic placements...");
        var layers = new[] { sources.Section(section, "Static"), sources.Section(section, "Dynamic") }.OfType<BotwMapSource>().ToArray();
        if (layers.Length == 0) throw new FileNotFoundException("No map placements found for " + section);
        var result = new BotwMapAssets(new(section, layers));
        result.LoadModels(sources, result.Document.Actors.Select(a => a.Name), progress, cancellation);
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
        {
            cancellation.ThrowIfCancellationRequested();
            progress?.Report($"Loading {section}: {name} ({++count})");
            VisualModelData? model = null;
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
                            .FirstOrDefault(o => o.Find("Name")?.AsString() == (shrineEntrance ? "OpenWait" : "Constant"))?.Find("Filename")?.AsString();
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
                            foreach (var unit in data.FindChild("Unit")?.Objects ?? [])
                                if (unit.Find("UnitName")?.AsString() is { Length: > 0 } unitName) references.Add(new(resource, unitName, unit.Find("BindBone")?.AsString() ?? ""));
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
                                int color = Value("korog", "skin_color");
                                parts[Part("BodyC_M_000")] = ("UMii_Korogu_Body", "UMii_Korogu_Body_ColorChange", color);
                                parts[Part($"Face_M_{Value("korog", "mask"):D3}", "Head")] = ("UMii_Korogu_Face", "UMii_Korogu_Face_ColorChange", color);
                                foreach (var (key, side) in new[]{("left_plant","L"),("right_plant","R")})
                                    if (Value("korog", key) is > 0 and var plant)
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
                        var animatedModel = new ToolboxActorModel(doc, reference.Model, textures, appearance, result.Warnings, hiddenMaterials, hiddenBones: hiddenBones);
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
                        var transform = Matrix4x4.CreateScale(baseScale);
                        if (parts.Count != 0)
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
            result._models[name] = model;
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

    private Matrix4x4 PreviewMatrix(BotwMapActor actor) =>
        (actor.Name, actor.Hash) is ("Enemy_Dragon_Grudge", 0xf29c34ae) or ("Enemy_Dragon_Grudge_Far", 0x282479a6) &&
        _summitIdleOffsets.TryGetValue(actor.Name, out var offset) ? offset * actor.Matrix : actor.Matrix;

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
        if (BotwMapSources.IsIndoor(section))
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
        try { result._terrain = BotwMapTerrain.Load(sources, section, cancellation); }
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

    internal VisualModelData BuildModel()
    {
        var result = new VisualModelData { SourcePath = Document.Section, BoundsMinimum = new(float.MaxValue), BoundsMaximum = new(float.MinValue) }; RenderedActors = 0; long vertices = 0;
        var markers = Empty();
        var loops = new List<(PlacedLoop Loop, BotwMapActor Actor, int First)>();
        foreach (var actor in Document.Actors)
        {
            if (_models.GetValueOrDefault(actor.Name) is not { } source || source.Meshes.Count == 0)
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
            if (_loops.TryGetValue(actor.Name, out var loop) && cached.Model.Meshes.Count >= loop.Offset + loop.Model.RestPose.Meshes.Count)
                loops.Add((loop, actor, result.Meshes.Count + loop.Offset));
            Append(cached.Model); RenderedActors++;
        }
        if (_terrain != null) Append(_terrain);
        // Hidden trigger volumes must not enlarge the scene's clipping range or initial framing.
        if (result.Meshes.Count == 0 && markers.Meshes.Count > 0) Append(markers);
        else { result.Meshes.AddRange(markers.Meshes); result.TriangleCount += markers.TriangleCount; }
        if (result.Meshes.Count == 0) result.BoundsMinimum = result.BoundsMaximum = BotwMapSources.Center(Document.Section);
        if (loops.Count > 0)
        {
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
                    var pose = loop.Model.Pose(loop.Clip, frame);
                    var placed = Empty();
                    var matrix = Matrix4x4.CreateScale(loop.Scale) * PreviewMatrix(actor);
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
