using System.Numerics;
using HKCLTool;
using System.Xml.Linq;

namespace PhysicsTool.Core;

// Section/source precedence ported from Ice Spear (Max Bebok, GPL-3.0),
// including the user's layered field sources and empty-pack override behavior.
internal sealed record BotwMapSource(string Relative, string Path, string? Entry, byte[] Bytes);
internal sealed class BotwMapSources
{
    internal IReadOnlyList<string> Roots { get; }
    private readonly Dictionary<string, BotwSarcArchive?> _archives = new(StringComparer.OrdinalIgnoreCase);
    private BotwTerrainSurface? _terrainSurface;
    private string? _shrine;
    private BotwMapSources? _overlay, _retail;
    internal static bool IsShrine(string name) => name.Length == 10 && name.StartsWith("Dungeon", StringComparison.Ordinal) && name.AsSpan(7).IndexOfAnyExceptInRange('0', '9') < 0;
    internal const string FinalTrial = "FinalTrial";
    internal const string Ruta = "RemainsWater";
    internal const string Medoh = "RemainsWind";
    internal const string Rudania = "RemainsFire";
    internal const string Naboris = "RemainsElectric";
    internal static bool IsBeast(string? scene) => scene is Ruta or Medoh or Rudania or Naboris;
    internal static bool IsIndoor(string scene) => scene == FinalTrial || IsBeast(scene) || IsShrine(scene);
    internal static string MapType(string scene) => scene == FinalTrial || IsBeast(scene) ? "MainFieldDungeon" : IsShrine(scene) ? "CDungeon" : "MainField";
    internal static string PlacementPath(string scene,string layer) => $"Map/{MapType(scene)}/{scene}/{scene}_{layer}.smubin";
    internal BotwMapSources ForScene(string scene)
    {
        _ = Center(scene);
        return _shrine == scene || !IsIndoor(scene) && _shrine == null ? this : new(Roots) { _shrine = IsIndoor(scene) ? scene : null, _overlay = _overlay, _retail = _retail };
    }
    internal string[] Shrines()
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string root in Roots)
        {
            string packs = Path.Combine(root, "Pack"), maps = Path.Combine(root, "Map", "CDungeon");
            if (Directory.Exists(packs))
                foreach (string file in Directory.EnumerateFiles(packs, "Dungeon*.pack"))
                    if (IsShrine(Path.GetFileNameWithoutExtension(file))) names.Add(Path.GetFileNameWithoutExtension(file));
            if (Directory.Exists(maps))
                foreach (string directory in Directory.EnumerateDirectories(maps))
                    if (IsShrine(Path.GetFileName(directory))) names.Add(Path.GetFileName(directory));
        }
        foreach (string scene in new[] { FinalTrial, Ruta, Medoh, Rudania, Naboris })
        {
            if (!Roots.Any(r => File.Exists(Path.Combine(r,"Pack",scene+".pack")) ||
                Directory.Exists(Path.Combine(r,"Map",MapType(scene),scene)))) continue;
            var dungeon=ForScene(scene);
            if (dungeon.Locate(PlacementPath(scene,"Static"),false)!=null ||
                dungeon.Locate(PlacementPath(scene,"Dynamic"),false)!=null) names.Add(scene);
        }
        return names.ToArray();
    }
    internal IEnumerable<string> ModelFiles()
    {
        foreach (string root in Roots)
            if (Directory.Exists(Path.Combine(root, "Model")))
                foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "Model"), "*.sbfres")) yield return Path.GetFileName(file);
        if (_shrine == null) yield break;
        foreach (string root in Roots)
        {
            string pack = Path.Combine(root, "Pack", _shrine + ".pack");
            if (!File.Exists(pack)) continue;
            if (Archive(pack) is {} archive)
                foreach (var entry in archive.Entries)
                    if (entry.Name.StartsWith("Model/", StringComparison.Ordinal) && entry.Name.EndsWith(".sbfres", StringComparison.Ordinal)) yield return entry.Name[6..];
            yield break;
        }
    }
    internal BotwTerrainSurface TerrainSurface(byte[] tscb, CancellationToken cancellation) => _terrainSurface ??= BotwTerrainTextures.Load(this, tscb, cancellation);
    internal BotwMapSources(IEnumerable<string> roots) => Roots = roots.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    internal BotwMapSources(BotwMapSources overlay, BotwMapSources retail) : this(overlay.Roots.Concat(retail.Roots))
        => (_overlay, _retail) = (overlay, retail);
    internal static BotwMapSources WithOverlay(IEnumerable<string> overlay, IEnumerable<string> retail)
        => new(new BotwMapSources(overlay), new BotwMapSources(retail));
    internal static IReadOnlyList<string> FindRoots(string folder)
    {
        folder = Path.GetFullPath(folder);
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException(folder);
        bool Resource(string path) => Directory.Exists(Path.Combine(path,"Map","MainField")) || File.Exists(Path.Combine(path,"Pack","TitleBG.pack")) || File.Exists(Path.Combine(path,"Pack","AocMainField.pack")) || Directory.Exists(Path.Combine(path,"Terrain"));
        foreach (string direct in new[] { folder, Path.Combine(folder, "content"), Path.Combine(folder, "romfs") })
            if (Resource(direct))
            {
                var addons = new[] { Path.Combine(folder, "aoc", "0010"), Path.Combine(direct, "0010") };
                return addons.Where(Resource).Append(direct).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            }
        var titles = new List<(string Root, string Id, int Kind, int Version)>();
        foreach (string title in Directory.EnumerateDirectories(folder).Prepend(folder))
        {
            string app = Path.Combine(title,"code","app.xml");
            string content = Path.Combine(title,"content");
            if (!Directory.Exists(content)) continue;
            string id = ""; int version = 0;
            if (File.Exists(app))
            {
                var xml = XDocument.Load(app);
                id = xml.Root?.Element("title_id")?.Value.Trim().ToUpperInvariant() ?? "";
                _ = int.TryParse(xml.Root?.Element("title_version")?.Value.Trim(), System.Globalization.NumberStyles.HexNumber, null, out version);
            }
            int kind = id.StartsWith("0005000E") ? 1 : id.StartsWith("0005000C") ? 2 : 0;
            if (id.Length != 16)
            {
                string label = Path.GetFileName(title);
                kind = Directory.Exists(Path.Combine(content,"0010")) || label.Contains("DLC",StringComparison.OrdinalIgnoreCase) ? 2 : label.Contains("UPDATE",StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            }
            string root = kind == 2 && Directory.Exists(Path.Combine(content,"0010")) ? Path.Combine(content,"0010") : content;
            if (Resource(root)) titles.Add((root,id.Length == 16 ? id[8..] : "",kind,version));
        }
        if (titles.Count > 0)
        {
            if (titles.Select(t=>t.Id).Where(id=>id.Length>0).Distinct().Count()>1 || titles.Count(t=>t.Kind==0)>1)
                throw new InvalidOperationException("Several Wii U games or regions were found. Choose the parent of one BotW base/update/DLC set.");
            return titles.GroupBy(t=>t.Kind).OrderByDescending(g=>g.Key).Select(g=>g.OrderByDescending(t=>t.Version).First().Root).ToArray();
        }
        var romfs = Directory.EnumerateDirectories(folder).SelectMany(p=>new[]{p,Path.Combine(p,"romfs")}).Where(Resource).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (romfs.Length == 1) return romfs;
        throw new DirectoryNotFoundException(romfs.Length > 1 ? "Several resource folders were found. Choose one merged Switch romfs or a Wii U base/update/DLC parent folder." : "No BotW resources found. Choose a merged Switch romfs or the parent folder containing the Wii U base game, update and DLC.");
    }
    internal static IReadOnlyList<string> ModRoots(string folder)
    {
        string root = Path.GetFullPath(folder);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException(root);
        var candidates = new[]{Path.Combine(root,"aoc","0010"),Path.Combine(root,"content","0010"),Path.Combine(root,"0010"),Path.Combine(root,"content"),Path.Combine(root,"romfs")}.Where(Directory.Exists).ToArray();
        return candidates.Length == 0 ? [root] : candidates;
    }
    internal sealed record RemovalFile(string Path, string Digest);
    internal static RemovalFile[] InspectSectionRemoval(string dump, string mod, string section)
    {
        _ = Center(section);
        if (string.IsNullOrWhiteSpace(mod) || string.IsNullOrWhiteSpace(dump))
            throw new InvalidOperationException("Choose a game dump and a mod overlay.");
        var retail = FindRoots(dump).Append(dump).Select(BotwMapDocument.ResolveExportPath).ToArray();
        var overlay = Path.GetFullPath(mod);
        var files = new List<RemovalFile>();
        foreach (string root in ModRoots(overlay))
        foreach (string layer in new[] { "Static", "Dynamic" })
        {
            string path = Path.GetFullPath(Path.Combine(root, PlacementPath(section,layer)));
            if (!File.Exists(path)) continue;
            if (!string.Equals(path, BotwMapDocument.ResolveExportPath(path), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) ||
                retail.Any(r => !Outside(r,path)))
                throw new InvalidOperationException("Cannot delete game dump files or linked placement files.");
            files.Add(new(path, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)))));
        }
        return files.ToArray();
        static bool Outside(string root, string path)
        {
            var rel = Path.GetRelativePath(root,path);
            return Path.IsPathRooted(rel) || rel == ".." || rel.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal);
        }
    }
    internal static string RemoveSection(string dump, string mod, string section, RemovalFile[] approved, string backupRoot)
    {
        var files = InspectSectionRemoval(dump, mod, section);
        if (files.Length == 0 || !files.SequenceEqual(approved)) throw new IOException("Section files changed. Reload and try again.");
        var backup = Path.Combine(backupRoot, section+"-"+Guid.NewGuid().ToString("N"));
        foreach (var file in files)
        {
            var dest = Path.Combine(backup,Path.GetRelativePath(Path.GetFullPath(mod),file.Path));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file.Path,dest);
        }
        if (!InspectSectionRemoval(dump,mod,section).SequenceEqual(files)) throw new IOException("Files changed during backup. Nothing was deleted.");
        foreach (var file in files) File.Delete(file.Path);
        return backup;
    }
    internal sealed record LoosePackPlan(string Target, string? Digest, string Message, bool Unreadable = false)
    {
        internal bool Ready => Digest == string.Empty;
    }

    internal static LoosePackPlan InspectLoosePack(string dump, string overlay)
    {
        if (string.IsNullOrWhiteSpace(dump) || string.IsNullOrWhiteSpace(overlay))
            throw new InvalidOperationException("Choose the game dump and a Cemu mod overlay first.");
        string mod = BotwMapDocument.ResolveExportPath(overlay);
        var roots = FindRoots(dump);
        string? retail = roots.Select(r => Path.Combine(r, "Pack", "AocMainField.pack")).FirstOrDefault(File.Exists);
        if (retail == null) throw new InvalidOperationException("Select a game dump containing the DLC MainField pack.");
        string dlc = Path.Combine(mod, "aoc", "0010");
        if (!File.Exists(Path.Combine(mod, "rules.txt")))
            throw new InvalidOperationException("Select the Cemu graphic pack containing rules.txt.");
        string target = Path.Combine(dlc, "Pack", "AocMainField.pack");
        foreach (string path in new[] { dlc, Path.GetDirectoryName(target)!, target, Path.GetDirectoryName(dlc)! })
            if (new FileInfo(path).LinkTarget != null)
                throw new InvalidOperationException("Cannot prepare a pack through a linked mod path.");
        foreach (string root in roots.Append(dump))
        {
            string relative = Path.GetRelativePath(BotwMapDocument.ResolveExportPath(root), target);
            if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar))
                throw new InvalidOperationException("The pack must be outside the vanilla game dump.");
        }
        if (!File.Exists(target)) return new(target, null, "Create a zero-byte pack in this mod so the game uses loose MainField files?");
        byte[] bytes = File.ReadAllBytes(target);
        if (bytes.Length == 0) return new(target, "", "This mod already has a zero-byte MainField pack.");
        string digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        BotwSarcArchive archive;
        try { archive = BotwSarcArchive.Parse(bytes); }
        catch (Exception ex) when (ex is InvalidDataException or OverflowException or ArgumentOutOfRangeException or EndOfStreamException)
        {
            return new(target, digest, "The mod pack is unreadable. Back it up and replace it with a zero-byte pack? Its contents cannot be verified.", true);
        }
        var stock = BotwSarcArchive.OpenIndexed(retail);
        foreach (var entry in archive.Entries)
        {
            if (stock.Entries.FirstOrDefault(e => e.Name == entry.Name) is {} original &&
                archive.Read(entry).Span.SequenceEqual(stock.Read(original).Span)) continue;
            if (entry.Name.StartsWith("Map/MainField/", StringComparison.Ordinal) &&
                !entry.Name.Contains('\\') && !entry.Name.Contains(':') &&
                !entry.Name.Split('/').Any(s => s is "" or "." or ".."))
            {
                string loose = Path.Combine(dlc, entry.Name);
                if (File.Exists(loose) && archive.Read(entry).Span.SequenceEqual(File.ReadAllBytes(loose))) continue;
            }
            throw new InvalidOperationException($"Pack left unchanged: {entry.Name} has a packed edit without an identical loose copy. Resolve it before switching to loose files.");
        }
        return new(target, digest, "Back up the mod pack and replace it with a zero-byte pack so the game uses loose MainField files?");
    }

    internal static string PrepareLoosePack(string dump, string overlay, LoosePackPlan approved)
    {
        var plan = InspectLoosePack(dump, overlay);
        if (plan != approved) throw new IOException("The mod pack changed. Inspect it again.");
        if (plan.Ready) return plan.Message;
        string directory = Path.GetDirectoryName(plan.Target)!;
        Directory.CreateDirectory(directory);
        if (plan.Digest == null)
        {
            using var empty = new FileStream(plan.Target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            return "Created the mod's zero-byte MainField pack.";
        }
        string temporary = Path.Combine(directory, Guid.NewGuid() + ".tmp");
        string backup = plan.Target + "." + Guid.NewGuid().ToString("N") + ".bak";
        using (new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        try { File.Replace(temporary, plan.Target, backup); }
        finally { File.Delete(temporary); }
        return "Loose MainField enabled. Original mod pack backed up to " + backup;
    }

    internal static string? SectionAt(float x, float z)
    {
        int col = (int)MathF.Floor((x+5000)/1000), row = (int)MathF.Floor((z+4000)/1000);
        return col is >=0 and <10 && row is >=0 and <8 ? $"{(char)('A'+col)}-{row+1}" : null;
    }
    internal static IEnumerable<string> Sections => Enumerable.Range(1, 8).SelectMany(row => Enumerable.Range(0, 10).Select(col => $"{(char)('A' + col)}-{row}"));
    internal static Vector3 Center(string section)
    {
        if (IsIndoor(section)) return Vector3.Zero;
        if (!Sections.Contains(section)) throw new ArgumentException("Invalid MainField section.");
        return new((section[0] - 'A' - 4.5f) * 1000, 300, (section[2] - '1' - 3.5f) * 1000);
    }
    internal BotwSarcArchive? Archive(string path)
    {
        if (!_archives.TryGetValue(path, out var archive))
            _archives[path] = archive = new FileInfo(path).Length == 0 ? null : BotwSarcArchive.OpenIndexed(path);
        return archive;
    }
    internal BotwMapSource? Read(string relative, bool field = false)
    {
        var found = Locate(relative, field);
        return found is {} f ? new(relative, f.Path, f.Entry?.Name, ReadLocated(f)) : null;
    }
    private byte[] ReadLocated((string Path, BotwSarcEntry? Entry) f) =>
        f.Entry == null ? File.ReadAllBytes(f.Path) : Archive(f.Path)!.Read(f.Entry).ToArray();

    internal bool PlacementsDiffer(string section, BotwMapSources vanilla)
    {
        bool shrine=IsIndoor(section);
        var overlayScene=ForScene(section);
        var retailScene=vanilla.ForScene(section);
        foreach (string layer in new[] { "Static", "Dynamic" })
        {
            string relative = PlacementPath(section,layer);
            var candidate = shrine ? overlayScene.Locate(relative, true) : LocateFieldPlacement(relative, vanilla);
            if (candidate is not {} supplied) continue;
            var original = retailScene.Locate(relative, true);
            if (original == null) return true;
            var a = overlayScene.ReadLocated(supplied);
            var b = retailScene.ReadLocated(original.Value);
            if (a.AsSpan().SequenceEqual(b)) continue;
            if (!BotwMapDocument.Decode(a).AsSpan().SequenceEqual(BotwMapDocument.Decode(b))) return true;
        }
        return false;
    }
    private (string Path, BotwSarcEntry? Entry)? PackEntry(string root, string name, string relative)
    {
        string path = Path.Combine(root, "Pack", name);
        return File.Exists(path) && Archive(path)?.Entries.FirstOrDefault(e => e.Name == relative) is {} entry
            ? (path, entry) : null;
    }

    private (string Path, BotwSarcEntry? Entry)? LocateFieldPlacement(string relative, BotwMapSources? stock)
    {
        foreach (string root in Roots)
        {
            string loose = Path.Combine(root, relative);
            if (stock != null && File.Exists(loose)) return (loose, null);
            foreach (string name in new[] { "AocMainField.pack", "TitleBG.pack" })
            {
                // A merged dump may have base loose maps alongside the DLC archive.
                if (stock == null && name == "TitleBG.pack" && File.Exists(loose)) return (loose, null);
                if (PackEntry(root, name, relative) is not {} packed) continue;
                // Repacking another resource is not a placement override. Compare
                // against the matching stock archive, not the effective DLC map.
                if (stock != null && stock.Roots.Select(r => stock.PackEntry(r, name, relative))
                        .FirstOrDefault(p => p.HasValue) is {} original)
                {
                    var a = ReadLocated(packed);
                    var b = stock.ReadLocated(original);
                    if (a.AsSpan().SequenceEqual(b) || BotwMapDocument.Decode(a).AsSpan().SequenceEqual(BotwMapDocument.Decode(b))) continue;
                }
                return packed;
            }
        }
        return null;
    }

    internal bool HasFieldSection(string section) => Locate($"Map/MainField/{section}/{section}_Dynamic.smubin", true) != null ||
        Locate($"Map/MainField/{section}/{section}_Static.smubin", true) != null;
    private (string Path, BotwSarcEntry? Entry)? Locate(string relative, bool field)
    {
        relative = relative.Replace('\\', '/');
        if (Path.IsPathRooted(relative) || relative.Split('/').Any(s => s is ".." or ".")) throw new InvalidDataException("Unsafe map resource path.");
        if (_shrine == null && field && relative.StartsWith("Map/MainField/", StringComparison.Ordinal) &&
            (relative.EndsWith("_Static.smubin", StringComparison.Ordinal) || relative.EndsWith("_Dynamic.smubin", StringComparison.Ordinal)))
            return _overlay?.LocateFieldPlacement(relative, _retail) ?? (_retail ?? this).LocateFieldPlacement(relative, null);
        var blocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string root in Roots)
        {
            string loose = Path.Combine(root, relative);
            if (File.Exists(loose)) return (loose, null);
            foreach (string name in _shrine != null ? new[] { _shrine + ".pack", "TitleBG.pack" } : field ? new[] { "AocMainField.pack", "TitleBG.pack" } : new[] { "TitleBG.pack" })
            {
                string path = Path.Combine(root, "Pack", name);
                if (blocked.Contains(name) || !File.Exists(path)) continue;
                blocked.Add(name);
                var archive = Archive(path);
                if (archive?.Entries.FirstOrDefault(e => e.Name == relative) is { } entry)
                    return (path, entry);
            }
        }
        return null;
    }
    internal BotwMapSource? Section(string section, string layer)
    {
        _ = Center(section);
        if (layer is not ("Static" or "Dynamic")) throw new ArgumentException("Invalid map layer.");
        return ForScene(section).Read(PlacementPath(section,layer), true);
    }
}
