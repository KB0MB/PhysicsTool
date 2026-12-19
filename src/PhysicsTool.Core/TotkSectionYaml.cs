using System.Buffers.Binary;
using BymlLibrary;
using HKCLTool;
using Revrs;
using ZstdSharp;

namespace PhysicsTool.Core;

internal static class TotkSectionYaml
{
    internal sealed record Source(string Logical,string Path,byte[] Bytes);
    private static string? LogicalPath(string root,TotkMapOverlay? overlay,ShrineSceneEntry entry,string layer)
    {
        if (layer is not ("Static" or "Dynamic")) throw new ArgumentException("Unknown placement layer.");
        string banc=Path.Combine(Path.GetFullPath(root),"Banc");
        var stem=Path.GetFullPath(Path.Combine(banc,entry.RelativePath));
        var relative=Path.GetRelativePath(banc,stem);
        if(relative==".." || relative.StartsWith(".."+Path.DirectorySeparatorChar) || Path.IsPathRooted(relative))
            throw new IOException("Scene is outside Banc.");
        var plain=stem+"_"+layer+".bcett.byml";
        foreach(var path in new[]{plain+".zs",plain})
            if(File.Exists(overlay?.Resolve(path) ?? path))return path;
        return null;
    }

    internal static Source? Read(string root,TotkMapOverlay? overlay,ShrineSceneEntry entry,string layer)
    {
        if(LogicalPath(root,overlay,entry,layer) is not {} logical)return null;
        var path=overlay?.Resolve(logical) ?? logical;
        if(new FileInfo(path).Length>256*1024*1024)throw new InvalidDataException("Placement exceeds 256 MiB.");
        return new(logical,path,File.ReadAllBytes(path));
    }

    private static byte[] Decode(Source source,string root) => new TotkResourceCompression().Decode(source.Bytes,[root]);
    internal static string Format(Source file,string root) => Byml.FromBinary(Decode(file,root)).ToYaml();

    internal static Source Save(string root,TotkMapOverlay overlay,ShrineSceneEntry entry,string layer,Source original,string yaml)
    {
        var active=Read(root,overlay,entry,layer);
        if(active==null || !active.Bytes.AsSpan().SequenceEqual(original.Bytes))
            throw new IOException("This layer changed on disk. Copy your edits and reopen the viewer before saving.");

        var before=Decode(original,root);
        bool little=before.AsSpan().StartsWith("YB"u8);
        ushort version=little ? BinaryPrimitives.ReadUInt16LittleEndian(before.AsSpan(2)) : BinaryPrimitives.ReadUInt16BigEndian(before.AsSpan(2));
        var old=Byml.FromBinary(before).GetMap();
        var document=Byml.FromText(yaml);
        if(document.Type!=BymlNodeType.Map || document.GetMap().Count==0)throw new InvalidDataException("Expected a BANC placement map.");
        var data=document.GetMap();
        if(!data.ContainsKey("Actors") && old.ContainsKey("Actors"))throw new InvalidDataException("Keep the Actors array, even if it is empty.");
        foreach(string key in new[]{"Actors","Rails","AiGroups"})
            if(data.TryGetValue(key,out var value) && value.Type!=BymlNodeType.Array)throw new InvalidDataException(key+" must be an array.");
        if(data.TryGetValue("Actors",out var actors))
            foreach(var actor in actors.GetArray())
                if(actor.Type!=BymlNodeType.Map || !actor.GetMap().ContainsKey("Hash") || !actor.GetMap().TryGetValue("Gyaml",out var name) ||
                    name.Type!=BymlNodeType.String || string.IsNullOrWhiteSpace(name.GetString()))
                    throw new InvalidDataException("Each actor needs a Hash and a Gyaml actor name.");
        var binary=document.ToBinary(little?Endianness.Little:Endianness.Big,version);
        var added=ShrineSceneDocument.Parse(binary,true).Actors.Select(a=>a.Hash)
            .Except(ShrineSceneDocument.Parse(before,true).Actors.Select(a=>a.Hash)).ToHashSet();
        if(added.Count>0 && Read(root,overlay,entry,layer=="Static"?"Dynamic":"Static") is {} other &&
            ShrineSceneDocument.Parse(Decode(other,root),true).Actors.Any(a=>added.Contains(a.Hash)))
            throw new InvalidDataException("A new actor Hash already exists in the other placement layer.");

        var target=active.Path!=active.Logical ? active.Path : overlay.Target(active.Logical);
        byte[] encoded=binary;
        if(target.EndsWith(".zs",StringComparison.OrdinalIgnoreCase)) {
            using var zstd=new Compressor(9);
            encoded=zstd.Wrap(binary).ToArray();
        }
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        AtomicFile.WriteAllBytes(target,encoded);
        return new(active.Logical,target,encoded);
    }
}
