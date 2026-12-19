using HKCLTool;

namespace PhysicsTool.Core;

internal sealed record ShrineSceneEntry(string Path, string RelativePath, string? CompoundPath)
{
    internal bool IsCastle => RelativePath.Replace('\\','/').StartsWith("MainField/Castle/", StringComparison.OrdinalIgnoreCase);
    internal bool IsSky => IsCastle || RelativePath.Replace('\\','/').StartsWith("MainField/Sky/", StringComparison.OrdinalIgnoreCase);
    internal bool IsFireTemple => RelativePath.Replace('\\','/') == "LargeDungeon/LargeDungeonFire";
    internal bool IsWaterTemple => RelativePath.Replace('\\','/') == "LargeDungeon/LargeDungeonWater";
    internal bool IsWindTemple => RelativePath.Replace('\\','/') == "LargeDungeon/LargeDungeonWind";
    internal bool IsLightningTemple => RelativePath.Replace('\\','/') == "LargeDungeon/LargeDungeonThunder";
    internal bool IsTemple => IsFireTemple || IsWaterTemple || IsWindTemple || IsLightningTemple;
    public override string ToString() => RelativePath.Replace('\\','/') == "MainField/Sky/StartIslandMerge2" ? "Great Sky Island" :
        RelativePath.Replace('\\','/') == "MainField/Sky/" + ShrineSceneCatalog.Thunderhead ? "Thunderhead Isles / Dragonhead Island" :
        RelativePath.Replace('\\','/') == "MainField/Sky/" + ShrineSceneCatalog.Dragonhead ? "Dragonhead Island / Door" :
        IsFireTemple ? "Fire Temple" : IsWaterTemple ? "Water Temple" :
        IsWindTemple ? "Wind Temple" : IsLightningTemple ? "Lightning Temple" :
        IsCastle ? "Hyrule Castle / " + System.IO.Path.GetFileName(RelativePath) : ShrineSceneCatalog.SceneName(RelativePath);
}

internal static class ShrineSceneCatalog
{
    internal const string Thunderhead = "Map_SKy_Firone_SmallZonauRuins_Island_B_00";
    internal const string Dragonhead = "Map_SKy_Firone_SmallZonauRuins_Island_D_00";
    internal static string SceneName(string path)
    {
        var name = path.EndsWith(".zs", StringComparison.OrdinalIgnoreCase) ? path[..^3] : path;
        if (name.EndsWith(".bcett.byml", StringComparison.OrdinalIgnoreCase)) name = name[..^11];
        foreach (var suffix in new[] { "_Static", "_Dynamic" })
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return name[..^suffix.Length];
        return name;
    }
    internal static string Root(string path)
    {
        if (Directory.Exists(System.IO.Path.Combine(path, "romfs", "Banc"))) return System.IO.Path.Combine(path, "romfs");
        if (Directory.Exists(System.IO.Path.Combine(path, "Banc"))) return path;
        return TotkResourceCompression.Roots(path).FirstOrDefault(r => Directory.Exists(System.IO.Path.Combine(r, "Banc")))
            ?? throw new DirectoryNotFoundException("Select the TotK romfs folder containing Banc, Model and Pack.");
    }

    internal static string? Companion(string path, TotkMapOverlay? overlay = null)
    {
        string plain = path.EndsWith(".zs", StringComparison.OrdinalIgnoreCase) ? path[..^3] : path;
        string other = plain.Contains("_Static.bcett.") ? plain.Replace("_Static.bcett.", "_Dynamic.bcett.")
            : plain.Replace("_Dynamic.bcett.", "_Static.bcett.");
        if (other == plain) return null;
        foreach(var p in new[]{other+".zs",other})
            if(File.Exists(overlay?.Resolve(p) ?? p)) return p;
        return null;
    }

    internal static IReadOnlyList<ShrineSceneEntry> Scan(string root, CancellationToken cancellation = default, IProgress<string>? progress = null, string? cachePath = null, bool mapLayersOnly = false, TotkMapOverlay? overlay = null)
    {
        cancellation.ThrowIfCancellationRequested();
        root = Root(root);
        var banc = System.IO.Path.Combine(root, "Banc");
        var files = new List<string>();
        string[] layers = ["MainField", Path.Combine("MainField","Sky"), Path.Combine("MainField","Castle"), "MinusField", "SmallDungeon", "LargeDungeon"];
        var candidates = mapLayersOnly
            ? layers
                .Select(folder=>Path.Combine(banc,folder)).Where(Directory.Exists)
                .SelectMany(folder=>Directory.EnumerateFiles(folder, "*.bcett.byml*"))
            : Directory.EnumerateFiles(banc, "*.bcett.byml*", SearchOption.AllDirectories);
        if (overlay != null)
        {
            var modBanc=Path.Combine(overlay.Root,"Banc");
            candidates=candidates.Concat(layers
                .Select(f=>Path.Combine(modBanc,f)).Where(Directory.Exists)
                .SelectMany(f=>Directory.EnumerateFiles(f,"*.bcett.byml*"))
                .Select(p=>Path.Combine(banc,Path.GetRelativePath(modBanc,p)))).Distinct(StringComparer.OrdinalIgnoreCase);
        }
        foreach (string file in candidates)
        {
            cancellation.ThrowIfCancellationRequested();
            if (mapLayersOnly && Path.GetFileName(Path.GetDirectoryName(file)) == "LargeDungeon" &&
                SceneName(Path.GetFileName(file)) is not ("LargeDungeonFire" or "LargeDungeonWater" or "LargeDungeonWind" or "LargeDungeonThunder")) continue;
            if (file.EndsWith(".bcett.byml", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".bcett.byml.zs", StringComparison.OrdinalIgnoreCase)) files.Add(file);
        }
        // Reuse dictionary data while checking contents; do not load models or merged geometry.
        var compression = new TotkResourceCompression();
        var cache = new MapSceneCatalogCache(root, cachePath);
        var entries = new List<ShrineSceneEntry>();
        int checkedFiles = 0;
        foreach (var group in files.GroupBy(p => SceneName(System.IO.Path.GetRelativePath(banc, p)), StringComparer.OrdinalIgnoreCase))
        {
            foreach (string file in group.OrderBy(p => p.Contains("_Static.bcett.", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(p => p.EndsWith(".zs", StringComparison.OrdinalIgnoreCase) ? 0 : 1))
            {
                cancellation.ThrowIfCancellationRequested();
                if (++checkedFiles % 250 == 0) progress?.Report($"Checking map scenes: {checkedFiles:N0} files, {entries.Count:N0} scenes found...");
                bool hasActors;
                var actual = overlay?.Resolve(file) ?? file;
                try { hasActors = cache.Read(actual, () => HasActors(actual, root, compression)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                if (!hasActors) continue;
                entries.Add(new(file, group.Key, FindCompound(root, file, overlay)));
                break;
            }
        }
        cancellation.ThrowIfCancellationRequested();
        cache.Save();
        return entries.OrderBy(e => e.RelativePath, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static bool HasActors(string path, string root, TotkResourceCompression compression)
    {
        try
        {
            var scene = ShrineSceneDocument.Parse(BphscDocument.ReadResource(path, [root], compression), allowMissingActors: true);
            return scene.Actors.Any(a => !string.IsNullOrWhiteSpace(a.Name) && (!a.IsMergeParts || a.MergedPath.Length > 0));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or
            InvalidOperationException or IndexOutOfRangeException or OverflowException or NotSupportedException) { return false; }
    }

    internal static string? FindCompound(string root, string scene, TotkMapOverlay? overlay = null)
    {
        var relative = System.IO.Path.GetRelativePath(System.IO.Path.Combine(root, "Banc"), scene);
        var folder = System.IO.Path.GetDirectoryName(relative) ?? "";
        // A merged scene is reusable; its owning scene determines the compound.
        if (folder.Split(System.IO.Path.DirectorySeparatorChar).Contains("Merged", StringComparer.OrdinalIgnoreCase)) return null;
        var name = System.IO.Path.GetFileName(scene).Split('.')[0];
        foreach (var suffix in new[] { "_Static", "_Dynamic" })
            if (name.EndsWith(suffix, StringComparison.Ordinal)) name = name[..^suffix.Length];
        foreach (string extension in new[] { ".Nin_NX_NVN.bphsc.zs", ".Nin_NX_NVN.bphsc" })
        {
            string path = System.IO.Path.Combine(root, "Phive", "StaticCompoundBody", folder, name + extension);
            if (File.Exists(overlay?.Resolve(path) ?? path)) return path;
        }
        return null;
    }
}
