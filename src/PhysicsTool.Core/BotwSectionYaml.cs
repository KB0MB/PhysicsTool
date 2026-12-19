using System.Buffers.Binary;
using BymlLibrary;
using HKCLTool;
using Revrs;

namespace PhysicsTool.Core;

internal static class BotwSectionYaml
{
    internal static BotwMapSource Save(string dump, string mod, string section, string layer,
        BotwMapSource original, string yaml, BotwMapSources.LoosePackPlan? confirmed = null)
    {
        if (string.IsNullOrWhiteSpace(mod)) throw new InvalidOperationException("Choose a mod overlay before saving YAML.");
        var vanilla = BotwMapSources.FindRoots(dump);
        var roots = BotwMapSources.ModRoots(mod);
        var sources = BotwMapSources.WithOverlay(roots, vanilla);
        var active = sources.Section(section,layer);
        if (active == null || active.Relative != original.Relative || !active.Bytes.AsSpan().SequenceEqual(original.Bytes))
            throw new IOException("The source layer has changed on disk. Copy your edits and reopen the viewer before saving.");
        var bytes = BotwMapDocument.Decode(original.Bytes);
        bool little = bytes.AsSpan().StartsWith("YB"u8);
        var version = little ? BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(2)) : BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(2));
        var root = Byml.FromText(yaml);
        if (root.Type != BymlNodeType.Map || !root.GetMap().TryGetValue("Objs",out var objs) || objs.Type != BymlNodeType.Array ||
            root.GetMap().TryGetValue("Rails",out var rails) && rails.Type != BymlNodeType.Array)
            throw new InvalidDataException("Expected a placement map with an Objs array and, if present, a Rails array.");
        var binary = root.ToBinary(little ? Endianness.Little : Endianness.Big, version);
        var edited = original with { Bytes = original.Bytes.AsSpan().StartsWith("Yaz0"u8) ? BotwYaz0.Encode(binary) : binary };
        var doc = new BotwMapDocument(section,[edited]);
        if (doc.Actors.Select(a=>a.Hash).Distinct().Count()!=doc.Actors.Count)
            throw new InvalidDataException("Duplicate actor HashId in the edited layer.");
        var previous = new BotwMapDocument(section,[original]).Actors;
        var old = previous.Select(a=>a.Hash).ToHashSet();
        var added = doc.Actors.Where(a=>!old.Contains(a.Hash)).ToArray();
        if (added.Length>0 && sources.Section(section,layer=="Static"?"Dynamic":"Static") is {} other &&
            new BotwMapDocument(section,[other]).Actors.Select(a=>a.Hash).Intersect(added.Select(a=>a.Hash)).Any())
            throw new InvalidDataException("A new actor HashId already exists in the other layer.");
        bool field = !BotwMapSources.IsIndoor(section);
        string? cemu = field ? BotwMapDocument.CemuMainFieldRoot(mod) : null;
        var shrine = !little ? BotwMapDocument.CemuShrineTarget(mod, section) : null;
        string folder = cemu ?? roots.FirstOrDefault(r=>active.Entry==null && Path.GetFullPath(Path.Combine(r,active.Relative))==Path.GetFullPath(active.Path)) ?? roots[0];
        string target = shrine?.PathFor(active) ?? Path.GetFullPath(Path.Combine(folder,active.Relative));
        var comparison = OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;
        bool Under(string r) => target.StartsWith(BotwMapDocument.ResolveExportPath(r).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,comparison);
        if (vanilla.Append(dump).Any(Under) || !string.Equals(target,BotwMapDocument.ResolveExportPath(target),comparison))
            throw new IOException("Cannot save into a game dump or through a linked path.");
        if (File.Exists(target) && !File.ReadAllBytes(target).AsSpan().SequenceEqual(original.Bytes))
            throw new IOException("The destination contains a different placement file. Nothing was overwritten.");
        if (cemu != null)
        {
            if (added.Length>0) new BotwMapAssets(doc).LoadModels(sources,added.Select(a=>a.Name));
            doc.ExportCemuMainField(mod,dump,confirmed,old,previous);
            if(doc.LastTransferCount!=0) edited=edited with {Bytes=File.ReadAllBytes(target)};
        }
        else if (shrine != null) doc.ExportCemuShrine(mod, dump);
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            AtomicFile.WriteAllBytes(target,edited.Bytes);
        }
        return edited with { Path=target, Entry=null };
    }
}
