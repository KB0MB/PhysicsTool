using System.Buffers.Binary;
using System.Numerics;
using BymlLibrary;
using HKCLTool;
using Revrs;

namespace PhysicsTool.Core;

internal sealed record BotwMapActor(int Index, uint Hash, string Name, string Layer, int Record, ShrineTransform Transform)
{
    internal IReadOnlyList<BotwMapProperty> Properties { get; init; } = [];
    public override string ToString() => $"{Name}  [{Layer}]  {Hash:x8}";
    internal Matrix4x4 RotationMatrix => Matrix4x4.CreateRotationX(Transform.Rotation.X)
        * Matrix4x4.CreateRotationY(Transform.Rotation.Y) * Matrix4x4.CreateRotationZ(Transform.Rotation.Z);
    internal Matrix4x4 Matrix => Matrix4x4.CreateScale(Transform.Scale) * RotationMatrix * Matrix4x4.CreateTranslation(Transform.Position);
}

internal sealed class BotwMapDocument
{
    internal string Section { get; }
    internal IReadOnlyList<BotwMapSource> Sources { get; private set; }
    internal int LastTransferCount { get; private set; }
    internal IReadOnlyList<BotwMapActor> Actors { get; private set; }
    private readonly List<(uint Source, uint Target)> _links = [];
    internal IReadOnlyList<(uint Source, uint Target)> Links
    {
        get
        {
            var present = Actors.Select(a => a.Hash).ToHashSet();
            var removed = _original.Select(a => a.Hash).Concat(_addedOrigins.Keys).Where(h => !present.Contains(h)).ToHashSet();
            return _links.Where(l => present.Contains(l.Source) && !removed.Contains(l.Target)).ToArray();
        }
    }
    private readonly HashSet<uint> _reserved = [];
    private readonly Dictionary<uint,BotwMapActor> _addedOrigins=[];
    private readonly Dictionary<uint,byte[]> _copyRecords = [];
    private readonly Dictionary<uint,uint> _copyParents = [];
    private readonly Dictionary<string,Dictionary<uint,BotwCompoundTiles.DeletedOwner>> _collisionUndo = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,byte[]> _exportDigests=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _chests = new(StringComparer.Ordinal);
    private readonly HashSet<string> _scriptedChests = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int?> _enemyRevival = new(StringComparer.Ordinal);
    internal void SetEnemyRevival(string name, int? reset) => _enemyRevival[name] = reset;
    private Dictionary<string, BotwPlacementFlags.Flag> NewMainFieldFlags(string[] roots, string folder, IReadOnlySet<uint>? previousHashes)
    {
        var flags = new Dictionary<string, BotwPlacementFlags.Flag>(StringComparer.Ordinal);
        foreach (var a in Actors.Where(a => previousHashes == null ? a.Record < 0 : !previousHashes.Contains(a.Hash)))
        {
            int? reset = IsChest(a) && !_scriptedChests.Contains(a.Name) && a.Name != "TBox_Field_Gamble" ? 0 :
                _enemyRevival.GetValueOrDefault(a.Name);
            if (reset == null) continue;
            if (a.Properties.Any(p => p.Path == "!Parameters/EnableRevival" && string.Equals(p.Value, "false", StringComparison.OrdinalIgnoreCase))) reset = 0;
            flags.Add(FormattableString.Invariant($"MainField_{a.Name}_{a.Hash}"), new(reset.Value));
        }
        if (!Actors.Any(IsMannequin)) return flags;

        // Compare against the dump, not the last session: previously exported
        // mannequins may still need flags, while untouched vanilla shops do not.
        var vanilla = new BotwMapSources(roots);
        var stockLayers = new[] { "Static", "Dynamic" }.Select(l => vanilla.Section(Section, l)).OfType<BotwMapSource>().ToArray();
        var stockActors = new BotwMapDocument(Section, stockLayers).Actors;
        var stockFlags = MannequinFlags(stockActors, stockActors);
        var owners = Actors.ToList();
        if (Sources.Count == 1)
        {
            // A YAML save contains one layer; its ForSale owner can be in the other.
            var effective = BotwMapSources.WithOverlay(BotwMapSources.ModRoots(Directory.GetParent(folder)!.Parent!.FullName), roots);
            string other = Sources[0].Relative.EndsWith("_Static.smubin", StringComparison.Ordinal) ? "Dynamic" : "Static";
            if (effective.Section(Section, other) is {} source) owners.AddRange(new BotwMapDocument(Section, [source]).Actors);
        }
        foreach (var (name, flag) in MannequinFlags(Actors, owners))
            if (!stockFlags.ContainsKey(name)) flags[name] = flag;
        return flags;
    }
    private static bool IsMannequin(BotwMapActor actor) => actor.Name.StartsWith("Mannequin_", StringComparison.Ordinal);
    private static Dictionary<string, BotwPlacementFlags.Flag> MannequinFlags(IEnumerable<BotwMapActor> placements, IEnumerable<BotwMapActor> owners)
    {
        var result = new Dictionary<string, BotwPlacementFlags.Flag>(StringComparer.Ordinal);
        var npcs = owners.Where(a => a.Name.StartsWith("Npc_", StringComparison.Ordinal)).ToDictionary(a => a.Hash, a => a.Name);
        foreach (var actor in placements.Where(IsMannequin))
        {
            result[FormattableString.Invariant($"MainField_{actor.Name}_{actor.Hash}")] = new(3);
            string? item = actor.Properties.FirstOrDefault(p => p.Path == "!Parameters/EquipArmorName1")?.Value;
            if (string.IsNullOrWhiteSpace(item)) continue;
            foreach (var link in actor.Properties.Where(p => p.Value == "ForSale" && p.Path.StartsWith("LinksToObj/", StringComparison.Ordinal)
                && p.Path.EndsWith("/DefinitionName", StringComparison.Ordinal)))
            {
                var dest = actor.Properties.FirstOrDefault(p => p.Path == link.Path[..^"DefinitionName".Length] + "DestUnitHashId");
                if (dest != null && long.TryParse(dest.Value, System.Globalization.CultureInfo.InvariantCulture, out long id)
                    && npcs.TryGetValue(unchecked((uint)id), out var npc))
                    result[$"{npc}_{item}"] = new(3, ShopStock: true);
            }
        }
        return result;
    }
    internal const string ChestContentsPath = "!Parameters/DropActor";
    private static readonly BotwMapProperty[] ChestSwitches = [
        new("!Parameters/EnableRevival", BymlNodeType.Bool, "false", true),
        new("!Parameters/IsInGround", BymlNodeType.Bool, "false", true)
    ];
    internal void SetActorChest(string name, bool chest, bool scripted = false)
    {
        _chests[name] = chest;
        if (scripted) _scriptedChests.Add(name); else _scriptedChests.Remove(name);
    }
    internal bool IsChest(BotwMapActor actor) => _chests.TryGetValue(actor.Name, out bool chest) ? chest :
        actor.Name.StartsWith("TBox_", StringComparison.Ordinal) || actor.Name.Contains("_TBox_", StringComparison.Ordinal);
    internal IReadOnlyList<BotwMapProperty> Properties(BotwMapActor actor)
    {
        // Do not invent fixed loot for table/event-driven chests.
        bool fixedLoot = IsChest(actor) && !_scriptedChests.Contains(actor.Name) && actor.Name != "TBox_Field_Gamble" &&
            !actor.Properties.Any(p => p.Path == "!Parameters/DropTable");
        if (!IsChest(actor)) return actor.Properties;
        var fields = new List<BotwMapProperty>();
        var contents = actor.Properties.FirstOrDefault(p => p.Path == ChestContentsPath);
        if (contents != null) fields.Add(contents);
        else if (fixedLoot) fields.Add(new(ChestContentsPath, BymlNodeType.String, "", true));
        foreach (var flag in ChestSwitches)
            fields.Add(actor.Properties.FirstOrDefault(p => p.Path == flag.Path) ?? flag);
        fields.AddRange(actor.Properties.Where(p => p.Path != ChestContentsPath && !ChestSwitches.Any(f => f.Path == p.Path)));
        return fields;
    }
    private IReadOnlyList<BotwMapActor> _original;
    private readonly Stack<IReadOnlyList<BotwMapActor>> _undo = new(), _redo = new();
    private IReadOnlyList<BotwMapActor> _saved;
    internal bool Dirty => !Actors.SequenceEqual(_saved);
    internal bool CanUndo => _undo.Count > 0;
    internal bool CanRedo => _redo.Count > 0;
    internal BotwMapDocument(string section, IReadOnlyList<BotwMapSource> sources)
    {
        _ = BotwMapSources.Center(section); Section = section; Sources = sources;
        var actors = new List<BotwMapActor>();
        foreach (var source in sources)
        {
            var root = Byml.FromBinary(Decode(source.Bytes)).GetMap();
            if (!root.TryGetValue("Objs", out var objects)) throw new InvalidDataException("Map has no Objs array: " + source.Relative);
            string layer = source.Relative.EndsWith("_Static.smubin") ? "Static" : "Dynamic";
            int record = 0;
            foreach (var node in objects.GetArray())
            {
                var map = node.GetMap();
                uint hash = map["HashId"].Type == BymlNodeType.UInt32 ? map["HashId"].GetUInt32() : unchecked((uint)map["HashId"].GetInt());
                if (map.TryGetValue("LinksToObj", out var links))
                    foreach (var link in links.GetArray())
                        if (link.GetMap().TryGetValue("DestUnitHashId", out var dest))
                            _links.Add((hash, dest.Type == BymlNodeType.UInt32 ? dest.GetUInt32() : unchecked((uint)dest.GetInt())));
                actors.Add(new(actors.Count, hash, map["UnitConfigName"].GetString(), layer, record++, new(
                    Vector(map, "Translate", Vector3.Zero), Vector(map, "Rotate", Vector3.Zero, rotation: true), Vector(map, "Scale", Vector3.One))) { Properties=BotwMapProperty.Read(map) });
            }
        }
        if (actors.Count > 100000) throw new InvalidDataException("Section exceeds 100,000 placements.");
        Actors = _original = _saved = actors;
        _reserved.UnionWith(actors.Select(a => a.Hash));
        _reserved.UnionWith(_links.Select(l => l.Target));
    }
    internal static byte[] Decode(byte[] bytes) => bytes.AsSpan().StartsWith("Yaz0"u8) ? BotwYaz0.Decode(bytes) : bytes.ToArray();
    internal static float Number(Byml value) => value.Type == BymlNodeType.Int ? value.GetInt() : value.Type == BymlNodeType.UInt32 ? value.GetUInt32() : value.GetFloat();
    internal static Vector3 Vector(IDictionary<string, Byml> map, string name, Vector3 fallback, bool rotation = false)
    {
        if (!map.TryGetValue(name, out var value)) return fallback;
        Vector3 result;
        if (value.Type != BymlNodeType.Array) result = rotation ? new(0, Number(value), 0) : new(Number(value));
        else { var a = value.GetArray(); if (a.Count != 3) throw new InvalidDataException("Invalid " + name); result = new(Number(a[0]), Number(a[1]), Number(a[2])); }
        ShrineTransform.Finite(result); return result;
    }
    internal void SetTransform(int index, ShrineTransform transform)
    {
        transform.Validate();
        if (Actors[index].Transform == transform) return;
        var next = Actors.ToArray(); next[index] = next[index] with { Transform = transform };
        _undo.Push(Actors); _redo.Clear(); Actors = next;
    }
    internal void SetProperties(int index,IReadOnlyDictionary<string,string> edits, string? name = null)
    {
        var actor=Actors[index];var allowed=Properties(actor).ToDictionary(p=>p.Path);
        name ??= actor.Name;
        if (name != actor.Name) ValidateActorName(name);
        foreach(var (path,value) in edits)
        {
            if(!allowed.TryGetValue(path,out var field)||!field.Editable)throw new ArgumentException("Property is not editable: "+path);
            _=field.Parse(value);
        }
        var fields=actor.Properties.Select(p=>edits.TryGetValue(p.Path,out var value)?p with {Value=value}:p).ToList();
        foreach (var (path, value) in edits)
            if (!actor.Properties.Any(p => p.Path == path) && value != allowed[path].Value)
                fields.Add(allowed[path] with { Value = value });
        if(name == actor.Name && fields.SequenceEqual(actor.Properties))return;
        var next=Actors.ToArray();next[index]=actor with {Name=name,Properties=fields.ToArray()};_undo.Push(Actors);_redo.Clear();Actors=next;
    }
    internal void Transform(IEnumerable<int> indices, Matrix4x4 delta)
    {
        var next = Actors.ToArray();
        foreach (int index in indices) next[index] = next[index] with { Transform = ShrineTransform.FromMatrix(next[index].Matrix * delta) };
        if (next.SequenceEqual(Actors)) return;
        _undo.Push(Actors); _redo.Clear(); Actors = next;
    }
    internal void Undo() { if (_undo.TryPop(out var state)) { _redo.Push(Actors); Actors = state; } }
    internal void Redo() { if (_redo.TryPop(out var state)) { _undo.Push(Actors); Actors = state; } }
    private static void ValidateActorName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '_')))
            throw new ArgumentException("Enter an actor name using letters, numbers, and underscores.");
        }
    internal BotwMapActor Add(string name, string layer, Vector3 position)
    {
        ValidateActorName(name);
        if (!Sources.Any(s => s.Relative.EndsWith("_" + layer + ".smubin", StringComparison.Ordinal)))
            throw new ArgumentException("The section does not contain that placement layer.");
        if (Actors.Count >= 100000) throw new InvalidOperationException("Section exceeds 100,000 placements.");
        ShrineTransform.Finite(position);
        uint hash = FreshHash();
        var actor = new BotwMapActor(Actors.Count, hash, name, layer, -1, new(position, Vector3.Zero, Vector3.One))
            { Properties = [new("SRTHash", BymlNodeType.Int, "0", true)] };
        if (IsChest(actor)) actor = actor with { Properties = [..ChestSwitches, ..actor.Properties] };
        _addedOrigins.Add(hash,actor);
        _undo.Push(Actors); _redo.Clear(); Actors = Actors.Append(actor).ToArray();
        return actor;
    }
    private uint FreshHash()
    {
        uint hash;
        do { hash = BinaryPrimitives.ReadUInt32LittleEndian(System.Security.Cryptography.RandomNumberGenerator.GetBytes(4)); }
        while (hash == 0 || !_reserved.Add(hash));
        return hash;
    }
    internal int[] Duplicate(IEnumerable<int> indices)
    {
        var selected = indices.Distinct().Order().Select(i => Actors[i]).ToArray();
        if (selected.Length == 0) return [];
        if (Actors.Count + selected.Length > 100000) throw new InvalidOperationException("Section exceeds 100,000 placements.");
        var ids = selected.ToDictionary(a => a.Hash, _ => FreshHash());
        var copies = new List<(BotwMapActor Actor, byte[] Record)>();
        var links = new List<(uint Source, uint Target)>();
        foreach (var group in selected.GroupBy(a => a.Layer))
        {
            var source = Sources.Single(s => s.Relative.EndsWith("_" + group.Key + ".smubin", StringComparison.Ordinal));
            // Snapshot the edited BYML, including fields not exposed by the property inspector.
            var nodes = Byml.FromBinary(Decode(Serialize(source))).GetMap()["Objs"].GetArray();
            var byHash = nodes.ToDictionary(n => HashValue(n.GetMap()["HashId"]));
            foreach (var actor in group)
            {
                var node = byHash[actor.Hash];
                var map = node.GetMap();
                uint hash = ids[actor.Hash];
                map["HashId"] = new(hash);
                if (map.TryGetValue("LinksToObj", out var targets))
                    foreach (var link in targets.GetArray())
                    {
                        var fields = link.GetMap();
                        if (!fields.TryGetValue("DestUnitHashId", out var value)) continue;
                        uint target = HashValue(value);
                        if (ids.TryGetValue(target, out var rewritten)) fields["DestUnitHashId"] = new(target = rewritten);
                        links.Add((hash,target));
                    }
                var copy = actor with { Index = Actors.Count + copies.Count, Hash = hash, Record = -1, Properties = BotwMapProperty.Read(map) };
                copies.Add((copy, node.ToBinary(Endianness.Little, 2)));
            }
        }
        foreach (var (actor, record) in copies) { _addedOrigins.Add(actor.Hash, actor); _copyRecords.Add(actor.Hash, record); }
        foreach (var (parent, copy) in ids) _copyParents.Add(copy,parent);
        _links.AddRange(links);
        _undo.Push(Actors); _redo.Clear(); Actors = [..Actors, ..copies.Select(c => c.Actor)];
        return copies.Select(c => c.Actor.Index).ToArray();
    }
    private static uint HashValue(Byml value) => value.Type == BymlNodeType.UInt32 ? value.GetUInt32() : unchecked((uint)value.GetInt());
    internal void Delete(IEnumerable<int> indices)
    {
        var ids = indices.ToHashSet();
        if (ids.Any(i => i < 0 || i >= Actors.Count)) throw new ArgumentOutOfRangeException(nameof(indices));
        if (ids.Count == 0) return;
        var next = Actors.Where(a => !ids.Contains(a.Index)).Select((a, i) => a with { Index = i }).ToArray();
        _undo.Push(Actors); _redo.Clear(); Actors = next;
    }
    internal byte[] Serialize(BotwMapSource source)
    {
        byte[] bytes = Decode(source.Bytes);
        bool little = bytes[0] == (byte)'Y';
        ushort version = little ? BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(2)) : BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(2));
        string layer = source.Relative.EndsWith("_Static.smubin") ? "Static" : "Dynamic";
        var original = _original.ToDictionary(a => a.Hash);
        var removed = _original.Select(a => a.Hash).Except(Actors.Select(a => a.Hash)).ToHashSet();
        removed.UnionWith(_addedOrigins.Keys.Except(Actors.Select(a => a.Hash)));
        var current = Actors.Where(a => a.Layer == layer).ToArray();
        if (removed.All(h => !original.ContainsKey(h)) && current.All(a => original.TryGetValue(a.Hash, out var old) && a == old)) return source.Bytes.ToArray();
        var root = Byml.FromBinary(bytes);
        var objects = root.GetMap()["Objs"].GetArray();
        Byml Vec(Vector3 value) => new(new List<Byml> { new(value.X), new(value.Y), new(value.Z) });
        var records = objects.ToArray(); objects.Clear();
        foreach (var actor in current)
        {
            var record = actor.Record >= 0 ? records[actor.Record] : _copyRecords.TryGetValue(actor.Hash, out var template) ? Byml.FromBinary(template.ToArray()) : new Byml(new Dictionary<string, Byml>
                { ["HashId"] = new(actor.Hash), ["UnitConfigName"] = new(actor.Name), ["SRTHash"] = new(0) });
            var map = record.GetMap();
            original.TryGetValue(actor.Hash, out var old);
            if (old == null && _copyRecords.ContainsKey(actor.Hash)) old = _addedOrigins[actor.Hash];
            if (old != null && old.Name != actor.Name) map["UnitConfigName"] = new(actor.Name);
            var before = old?.Transform; var after = actor.Transform;
            if (before?.Position != after.Position) map["Translate"] = Vec(after.Position);
            if (before?.Rotation != after.Rotation) map["Rotate"] = Vec(after.Rotation);
            if (before?.Scale != after.Scale) map["Scale"] = Vec(after.Scale);
            foreach(var property in actor.Properties.Where(p=>p.Editable))
                if(old == null || !old.Properties.Contains(property))
                {
                    if (property.Path.StartsWith("!Parameters/", StringComparison.Ordinal) && !map.ContainsKey("!Parameters"))
                        map["!Parameters"] = new(new Dictionary<string, Byml>());
                    property.Write(map);
                }
            if (map.TryGetValue("LinksToObj", out var links))
            {
                var array = links.GetArray();
                for (int i = array.Count - 1; i >= 0; i--)
                    if (array[i].GetMap().TryGetValue("DestUnitHashId", out var dest) && removed.Contains(dest.Type == BymlNodeType.UInt32 ? dest.GetUInt32() : unchecked((uint)dest.GetInt()))) array.RemoveAt(i);
            }
            objects.Add(record);
        }
        var result = root.ToBinary(little ? Endianness.Little : Endianness.Big, version);
        // BymlLibrary endian-swaps its input buffer while reading big-endian files.
        _ = Byml.FromBinary(result.ToArray());
        return source.Bytes.AsSpan().StartsWith("Yaz0"u8) ? BotwYaz0.Encode(result) : result;
    }
    internal static string ResolveExportPath(string path)
    {
        path = Path.GetFullPath(path);
        string root = Path.GetPathRoot(path)!;
        string current = root;
        foreach (var part in path[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            FileSystemInfo? entry = Directory.Exists(current) ? new DirectoryInfo(current) : File.Exists(current) ? new FileInfo(current) : null;
            if (entry?.LinkTarget != null)
                current = entry.ResolveLinkTarget(true)?.FullName ?? throw new IOException("Cannot resolve export link: " + current);
        }
        return Path.GetFullPath(current);
    }
    internal static string? CemuMainFieldRoot(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        var selected = new DirectoryInfo(ResolveExportPath(folder));
        var mod = selected.Name.Equals("0010", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(selected.Parent?.Name, "aoc", StringComparison.OrdinalIgnoreCase) ? selected.Parent!.Parent : selected;
        return mod != null && File.Exists(Path.Combine(mod.FullName, "rules.txt")) ? Path.Combine(mod.FullName, "aoc", "0010") : null;
    }
    internal static BotwMapSources.LoosePackPlan? ExportPackPlan(string modFolder, string dump)
    {
        var dlc = CemuMainFieldRoot(modFolder) ?? throw new InvalidOperationException("Choose a Cemu graphic pack.");
        if (!File.Exists(Path.Combine(dlc,"Pack","AocMainField.pack")) &&
            !BotwMapSources.FindRoots(dump).Any(r => File.Exists(Path.Combine(r,"Pack","AocMainField.pack")))) return null;
        return BotwMapSources.InspectLoosePack(dump, Directory.GetParent(dlc)!.Parent!.FullName);
    }
    internal sealed record ShrineTarget(string Mod, string Content, string DefaultRoot, string ResourcePrefix, IReadOnlyList<string> OverlayRoots)
    {
        internal string PathFor(BotwMapSource source)
        {
            // Keep existing mod resources in the active overlay layer. Otherwise
            // an older loose override could hide the file the editor just saved.
            string input = Path.GetFullPath(source.Path);
            string root = OverlayRoots.FirstOrDefault(r => input.StartsWith(
                Path.TrimEndingDirectorySeparator(r) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) ?? DefaultRoot;
            return Path.GetFullPath(Path.Combine(root, source.Relative));
        }
    }
    internal static ShrineTarget? CemuShrineTarget(string modFolder, string section)
    {
        if (!BotwMapSources.IsIndoor(section) || CemuMainFieldRoot(modFolder) is not {} dlc) return null;
        string mod = Directory.GetParent(dlc)!.Parent!.FullName, content = Path.Combine(mod, "content");
        // Retail uses one resource key per shrine layer, not the two MainField aliases.
        bool addon = section == BotwMapSources.FinalTrial || (BotwMapSources.IsShrine(section) && string.CompareOrdinal(section, "Dungeon120") >= 0);
        return new(mod, content, addon ? dlc : content, addon ? "Aoc/0010/" : "", BotwMapSources.ModRoots(mod));
    }
    internal void ExportCemuShrine(string modFolder, string dump)
    {
        var target = CemuShrineTarget(modFolder, Section) ?? throw new InvalidOperationException("Choose a Cemu graphic pack for shrine export.");
        if (Sources.Any(s => (s.Relative != BotwMapSources.PlacementPath(Section, "Static") &&
            s.Relative != BotwMapSources.PlacementPath(Section, "Dynamic")) || !Decode(s.Bytes).AsSpan().StartsWith("BY"u8)))
            throw new InvalidOperationException("Expected Wii U shrine placements.");
        WritePlacements(target.Mod, BotwMapSources.FindRoots(dump).Append(dump), true, shrine: target);
    }
    internal void ExportCemuMainField(string modFolder, string dump, BotwMapSources.LoosePackPlan? confirmed = null, IReadOnlySet<uint>? previousHashes = null, IReadOnlyList<BotwMapActor>? previousActors = null)
    {
        var folder = CemuMainFieldRoot(modFolder) ?? throw new InvalidOperationException("Choose a Cemu graphic pack.");
        if (!BotwMapSources.Sections.Contains(Section) || Sources.Any(s =>
            s.Relative != $"Map/MainField/{Section}/{Section}_Static.smubin" && s.Relative != $"Map/MainField/{Section}/{Section}_Dynamic.smubin"))
            throw new InvalidOperationException("Only overworld placements can be written to the DLC MainField.");
        if (!ResolveExportPath(folder).Equals(folder, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Cannot save through a linked DLC folder.");
        var plan = ExportPackPlan(modFolder,dump);
        if (plan?.Unreadable == true && plan != confirmed)
            throw new InvalidOperationException("The unreadable mod pack needs confirmation before export.");
        WritePlacements(folder, BotwMapSources.FindRoots(dump).Append(dump), true, () =>
        {
            if (plan is { Ready: false }) BotwMapSources.PrepareLoosePack(dump, Directory.GetParent(folder)!.Parent!.FullName, plan);
        }, previousHashes, previousActors);
    }
    internal void Export(string folder, IEnumerable<string>? protectedRoots = null) => WritePlacements(folder, protectedRoots, false);
    private void WritePlacements(string folder, IEnumerable<string>? protectedRoots, bool modSave, Action? preparePack = null, IReadOnlySet<uint>? previousHashes = null, IReadOnlyList<BotwMapActor>? previousActors = null, ShrineTarget? shrine = null)
    {
        folder = Path.GetFullPath(folder);
        var roots = (protectedRoots ?? []).Select(ResolveExportPath).ToArray();
        bool Protected(string path)
        {
            path = ResolveExportPath(path);
            return roots.Any(root => path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        }
        if (Protected(folder)) throw new InvalidOperationException("Choose an export folder outside the game dump and source mod folders.");
        var outputs = Sources.Select(s => (Source: s, Path: shrine?.PathFor(s) ?? Path.GetFullPath(Path.Combine(folder, s.Relative)), Bytes: Serialize(s))).ToArray();
        foreach (var output in outputs)
        {
            if (!output.Path.StartsWith(folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                Protected(output.Path) || (modSave ? !ResolveExportPath(output.Path).Equals(output.Path, StringComparison.OrdinalIgnoreCase) :
                    Sources.Any(s => ResolveExportPath(s.Path).Equals(ResolveExportPath(output.Path), StringComparison.OrdinalIgnoreCase))))
                throw new InvalidOperationException("Choose a separate export folder, not the source dump.");
        }
        var collision = new List<(string Path,byte[] Bytes)>();
        var budgets = new Dictionary<string,uint>();
        void BudgetPlacement(string relative, byte[] bytes)
        {
            // Wii U mubin: 32-byte aligned uncompressed length, plus ResourceMgr
            // (0xe4) and the placement resource (0x20). Yaz0 stores that length.
            long length = bytes.AsSpan().StartsWith("Yaz0"u8)
                ? BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(4)) : bytes.LongLength;
            uint size = checked((uint)(((length + 31) & ~31L) + 0x104));
            string rel = Path.ChangeExtension(relative, ".mubin").Replace('\\', '/');
            budgets[(shrine?.ResourcePrefix ?? "") + rel] = size;
            if (modSave && shrine == null) budgets["Aoc/0010/" + rel] = size;
        }
        string content=shrine?.Content ?? (modSave ? Path.Combine(Directory.GetParent(folder)!.Parent!.FullName,"content") : folder);
        BotwMapDocument? rebased=null;
        var snapshots = _collisionUndo.GetValueOrDefault(folder) ?? [];
        var newlyDeleted = new Dictionary<uint,BotwCompoundTiles.DeletedOwner>();
        var routes=new Dictionary<uint,string>();
        if (BotwMapSources.Sections.Contains(Section))
        {
            var baseline = previousActors ?? _original;
            var candidates = Actors.ToDictionary(a=>a.Hash);
            // Only remove actors known to this editing session, never unrelated destination records.
            var deletedIds = baseline.Concat(_saved).Concat(_addedOrigins.Values).Select(a=>a.Hash)
                .Where(id=>!candidates.ContainsKey(id)).ToHashSet();
            routes=BotwSectionTransfer.Routes(Section,(previousActors??_saved).Concat(_addedOrigins.Values).DistinctBy(a=>a.Hash),Actors);
            if(routes.Count!=0 && Sources.Any(s=>Decode(s.Bytes)[0]!='B'))
                throw new InvalidOperationException("Cross-section export currently requires Wii U MainField files.");
            // The YAML editor already verified the disk layer against its pre-edit source.
            if((routes.Count!=0 || deletedIds.Count!=0) && previousActors==null) foreach(var o in outputs.Where(o=>File.Exists(o.Path)))
            {
                var disk=File.ReadAllBytes(o.Path);
                if(!disk.AsSpan().SequenceEqual(o.Source.Bytes) && (!_exportDigests.TryGetValue(o.Path,out var expected) ||
                    !System.Security.Cryptography.SHA256.HashData(disk).AsSpan().SequenceEqual(expected)))
                    throw new IOException($"The source layer on disk differs from the opened map: {o.Path}. Reload before deleting or transferring actors.");
            }
            bool Changed(BotwMapActor a) => candidates.TryGetValue(a.Hash,out var b) && a.Transform!=b.Transform;
            if ((routes.Count!=0 || deletedIds.Count!=0 || snapshots.Count!=0 || baseline.Any(Changed) || _saved.Any(Changed) || _copyParents.Count!=0) && Sources.All(s=>Decode(s.Bytes)[0]=='B'))
            {
                // Compare against the destination layer on repeat saves (including undo), not the first opened pose.
                var moves = new Dictionary<(uint,int),BotwBakedCollision.Move>();
                var diskActors = new Dictionary<uint,BotwMapActor>();
                foreach (var o in outputs)
                {
                    string layer=o.Source.Relative.EndsWith("_Static.smubin")?"Static":"Dynamic";
                    var before=File.Exists(o.Path) ? new BotwMapDocument(Section,[o.Source with { Bytes=File.ReadAllBytes(o.Path) }]).Actors :
                        baseline.Where(a=>a.Layer==layer);
                    foreach(var a in before)
                    {
                        diskActors.Add(a.Hash,a);
                        if(!Changed(a)) continue;
                        string? value=a.Properties.FirstOrDefault(p=>p.Path=="SRTHash")?.Value;
                        long srt=value==null ? 0 : long.Parse(value,System.Globalization.CultureInfo.InvariantCulture);
                        moves.Add((a.Hash,unchecked((int)srt)),new(a,candidates[a.Hash]));
                    }
                }
                // Resolve a copy of a copy to the nearest ancestor already baked on disk.
                var clones = new List<BotwBakedCollision.Move>();
                foreach(var (id,snapshot) in snapshots)
                    if(!diskActors.ContainsKey(id) && candidates.TryGetValue(id,out var restored))
                        clones.Add(new(snapshot.Actor,restored));
                foreach(var (id,parent) in _copyParents)
                {
                    if(diskActors.ContainsKey(id) || snapshots.ContainsKey(id) || !candidates.TryGetValue(id,out var copy)) continue;
                    uint donor=parent;
                    while(!diskActors.ContainsKey(donor) && !snapshots.ContainsKey(donor) && _copyParents.TryGetValue(donor,out var ancestor)) donor=ancestor;
                    if(diskActors.TryGetValue(donor,out var sourceActor)) clones.Add(new(sourceActor,copy));
                    else if(snapshots.TryGetValue(donor,out var savedOwner)) clones.Add(new(savedOwner.Actor,copy));
                }
                var removed = diskActors.Where(p=>deletedIds.Contains(p.Key)).ToDictionary();
                var center=BotwMapSources.Center(Section);
                bool advanced=clones.Count!=0 || removed.Count!=0 || routes.Count!=0 || moves.Values.Any(m=>m.Before.Transform.Rotation!=m.After.Transform.Rotation ||
                    m.Before.Transform.Scale!=m.After.Transform.Scale ||
                    BotwCompoundTiles.Quadrant(center,m.Before.Transform.Position)!=BotwCompoundTiles.Quadrant(center,m.After.Transform.Position) ||
                    MathF.Floor(m.Before.Transform.Position.X/500)!=MathF.Floor(m.After.Transform.Position.X/500) ||
                    MathF.Floor(m.Before.Transform.Position.Z/500)!=MathF.Floor(m.After.Transform.Position.Z/500));
                var sections=routes.Values.Distinct().Prepend(Section).ToArray();
                var files=new byte[]?[4*sections.Length]; var compressed=new bool[files.Length];
                var originals=new byte[]?[files.Length];
                string Relative(int tile)=>$"Physics/StaticCompound/MainField/{sections[tile/4]}-{tile%4}.shksc";
                void Stage(int tile,byte[] data)
                {
                    string target=Path.Combine(content,Relative(tile));
                    collision.Add((target,compressed[tile]?BotwYaz0.Encode(data):data));
                }
                for(int tile=0;(moves.Count>0 || clones.Count>0 || removed.Count>0) && tile<files.Length;tile++)
                {
                    string rel=Relative(tile);
                    string? input=new[]{content}.Concat(roots).Select(r=>Path.Combine(r,rel)).FirstOrDefault(File.Exists);
                    if(input==null) continue;
                    var raw=File.ReadAllBytes(input); var data=Decode(raw);
                    if(removed.Count!=0 && (CanUndo || CanRedo)) originals[tile]=raw;
                    compressed[tile]=raw.AsSpan().StartsWith("Yaz0"u8);
                    if(advanced) files[tile]=data;
                    else if(new BotwBakedCollision(data).Apply(moves)) Stage(tile,data);
                }
                void KeepForUndo(uint id,int tile)
                {
                    if(originals[tile] is {} bytes) newlyDeleted[id]=new(removed[id],tile,bytes);
                }
                if(advanced) foreach(var result in BotwCompoundTiles.Edit(sections,files,moves,routes,clones,removed,snapshots,KeepForUndo))
                {
                    Stage(result.Tile,result.Bytes);
                    if(result.Bytes.Length>files[result.Tile]!.Length)
                        budgets[Relative(result.Tile).Replace(".shksc",".hksc")]=checked((uint)((result.Bytes.LongLength+31 & ~31L)+0x8000+32L*(result.ActorCount+result.ShapeCount)));
                }
            }
            if(routes.Count!=0)
            {
                var effective=BotwMapSources.WithOverlay((modSave?BotwMapSources.ModRoots(Directory.GetParent(folder)!.Parent!.FullName):new[]{folder}).Prepend(folder), roots);
                var layers=BotwSectionTransfer.Split(routes,outputs,effective,folder);
                collision.AddRange(layers);
                foreach (var f in layers) BudgetPlacement(Path.GetRelativePath(folder, f.Path), f.Bytes);
                rebased=new(Section,outputs.Select(o=>o.Source with {Bytes=o.Bytes}).ToArray());
            }
        }
        // Split may have replaced the source bytes. Use exactly what will be
        // written, including a reopened mod whose table was never updated.
        if (modSave || routes.Count != 0)
            foreach (var o in outputs) BudgetPlacement(o.Source.Relative, o.Bytes);
        if (modSave && shrine == null && NewMainFieldFlags(roots, folder, previousHashes) is { Count: > 0 } flags)
        {
            var companions = BotwPlacementFlags.Prepare(content, roots, flags);
            collision.AddRange(companions.Select(f=>(f.Path,f.Bytes)));
        }
        if(budgets.Count!=0)
        {
            const string relative="System/Resource/ResourceSizeTable.product.srsizetable";
            string target=Path.Combine(content,relative);int pending=collision.FindIndex(f=>f.Path==target);
            var table=Decode(pending>=0?collision[pending].Bytes:File.ReadAllBytes(roots.Prepend(content)
                .Select(r=>Path.Combine(r,relative)).FirstOrDefault(File.Exists)??throw new FileNotFoundException("Missing Wii U resource size table.")));
            if(BotwPlacementFlags.RaiseBudgets(table,budgets))
            {
                var entry=(target,BotwYaz0.Encode(table));
                if(pending>=0) collision[pending]=entry; else collision.Add(entry);
            }
        }
        foreach(var file in collision)
            if(Protected(file.Path) || !ResolveExportPath(file.Path).Equals(Path.GetFullPath(file.Path),StringComparison.OrdinalIgnoreCase))
                throw new IOException("Cannot write companion files into the dump or through a linked path.");
        preparePack?.Invoke();
        var written = new Stack<(string Path,byte[]? Before)>();
        try
        {
            foreach(var file in collision.Concat(outputs.Select(o=>(o.Path,o.Bytes))))
            {
                var previous=collision.Count>0 && File.Exists(file.Path)?File.ReadAllBytes(file.Path):null;
                Directory.CreateDirectory(Path.GetDirectoryName(file.Path)!);
                AtomicFile.WriteAllBytes(file.Path,file.Bytes);
                if(collision.Count>0) written.Push((file.Path,previous));
            }
        }
        catch
        {
            foreach(var file in written)
                if(file.Before==null) File.Delete(file.Path); else AtomicFile.WriteAllBytes(file.Path,file.Before);
            throw;
        }
        if(rebased!=null)
        {
            Sources=rebased.Sources;Actors=_original=rebased.Actors;
            _links.Clear();_links.AddRange(rebased._links);
            _addedOrigins.Clear();
            _copyRecords.Clear();
            _copyParents.Clear();
            _collisionUndo.Clear();
            _undo.Clear();_redo.Clear();
        }
        else
        {
            foreach(var actor in Actors) snapshots.Remove(actor.Hash);
            foreach(var (id,snapshot) in newlyDeleted) snapshots[id]=snapshot;
            if(snapshots.Count!=0) _collisionUndo[folder]=snapshots; else _collisionUndo.Remove(folder);
        }
        LastTransferCount=routes.Count;
        foreach(var o in outputs)_exportDigests[o.Path]=System.Security.Cryptography.SHA256.HashData(o.Bytes);
        _saved = Actors;
    }
}
