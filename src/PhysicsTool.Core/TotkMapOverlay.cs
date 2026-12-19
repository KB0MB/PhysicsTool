namespace PhysicsTool.Core;

// Scene identities stay relative to the dump even when one half of a pair comes from a mod.
internal sealed class TotkMapOverlay
{
    internal string Root { get; }
    internal string Dump { get; }
    internal TotkMapOverlay(string dump,string path)
    {
        Dump = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dump));
        path = Path.GetFullPath(path);
        if (!Directory.Exists(path)) throw new DirectoryNotFoundException("Select an existing mod folder.");
        Root = Path.TrimEndingDirectorySeparator(Path.GetFileName(path).Equals("romfs",StringComparison.OrdinalIgnoreCase) ||
            Directory.Exists(Path.Combine(path,"Banc")) ? path : Path.Combine(path,"romfs"));
        if (Within(Dump,Root) || Within(Root,Dump)) throw new IOException("The mod overlay and game dump must be separate folders.");
        CheckLinks(Dump); CheckLinks(Root);
    }
    private static bool Within(string root,string path)
    {
        var rel=Path.GetRelativePath(root,path);
        return rel!=".." && !rel.StartsWith(".."+Path.DirectorySeparatorChar) && !Path.IsPathRooted(rel);
    }
    private static void CheckLinks(string path)
    {
        for(string? p=path;p!=null;p=Path.GetDirectoryName(p))
            if(new FileInfo(p).LinkTarget!=null) throw new IOException("Map overlays cannot use linked paths: "+p);
    }
    private string OverlayPath(string logical)
    {
        if(!Within(Dump,logical)) throw new IOException("Resource is outside the game dump.");
        return Path.GetFullPath(Path.Combine(Root,Path.GetRelativePath(Dump,logical)));
    }
    internal string Target(string logical)
    {
        var path=OverlayPath(logical);
        CheckLinks(path);
        return path;
    }
    internal string Resolve(string logical)
    {
        var path=OverlayPath(logical);
        if(File.Exists(path)) { CheckLinks(path); return path; }
        if(path.EndsWith(".zs") && File.Exists(path[..^3])) { CheckLinks(path[..^3]); return path[..^3]; }
        if(!path.EndsWith(".zs") && File.Exists(path+".zs")) { CheckLinks(path+".zs"); return path+".zs"; }
        return logical;
    }
    internal IEnumerable<string> Overrides(ShrineSceneEntry entry)
    {
        var folder=Path.Combine(Root,"Banc",Path.GetDirectoryName(entry.RelativePath)??"");
        string name=Path.GetFileName(entry.RelativePath);
        foreach(var part in new[]{"_Static","_Dynamic",""})
        foreach(var ext in new[]{".bcett.byml.zs",".bcett.byml"})
        {
            var p=Path.Combine(folder,name+part+ext); if(File.Exists(p)){CheckLinks(p); yield return p;}
        }
        foreach(var tile in ShrineFieldCollision.Tiles(entry.RelativePath))
        foreach(var ext in new[]{".zs",""})
        {
            var p=Path.Combine(Root,tile+ext);
            if(File.Exists(p)){CheckLinks(p);yield return p;}
        }
        foreach(var ext in new[]{".Nin_NX_NVN.bphsc.zs",".Nin_NX_NVN.bphsc"})
        {
            var p=Path.Combine(Root,"Phive","StaticCompoundBody",entry.RelativePath+ext);
            if(File.Exists(p)){CheckLinks(p);yield return p;}
        }
    }
}
