using System.Numerics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using BymlLibrary;
using HKCLTool;
using Syroot.NintenTools.NSW.Bntx;

namespace PhysicsTool.Core;

internal sealed class TotkSectionAtlas
{
    internal sealed record Island(ShrineSceneEntry Scene, Vector2 Center);
    internal Dictionary<string, List<Island>> Islands { get; } = [];
    private readonly Dictionary<(char Layer,string Section,int Level),string> _tiles = [];
    private readonly string _root;
    internal List<(BotwShrinePin Pin,bool Sky)> Pins { get; } = [];
    internal BotwShrineMap.Artwork? Icon { get; private set; }
    private readonly TotkMapOverlay? _overlay;
    private readonly string _cache;
    internal TotkSectionAtlas(string root, TotkMapOverlay? overlay,string cache, CancellationToken token)
    {
        _root = root; _overlay=overlay; _cache=cache;
        var folder = Path.Combine(root, "UI", "Map", "MainField");
        var ranks = new Dictionary<(char,string,int), (int States, int After)>();
        foreach(var dir in new[]{overlay==null?null:Path.Combine(overlay.Root,"UI","Map","MainField"),folder}.OfType<string>().Where(Directory.Exists))
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.bntx.zs").Order(StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                var parts = Path.GetFileName(file).Split('.')[0].Split('_');
                if (parts.Length < 3 || parts[0].Length != 1 || !"GSU".Contains(parts[0][0]) ||
                    !int.TryParse(parts[2], out int level) || level > 3 || parts.Skip(3).Any(p => p.Contains('F'))) continue;
                var coord = parts[1].Split('-');
                if (coord.Length != 2 || !int.TryParse(coord[0], out int x) || !int.TryParse(coord[1], out int z) ||
                    x is < 1 or > 10 || z is < 1 or > 8) continue;
                // The UI atlas has a one-tile border outside the editable A-1 to J-8 grid.
                // A short suffix can be a partial overlay, not the completed map tile.
                // Only compare fully revealed tiles; prefer complete restored variants.
                var states = parts.Skip(3).ToArray();
                if (states.Any(s => s.Length == 0 || !(s.All(c => c == 'T') || s is "A" or "B"))) continue;
                var rank = (states.Length, states.Count(s=>s=="A"));
                var key = (parts[0][0], $"{(char)('A' + x - 1)}-{z}", level);
                if (!ranks.TryGetValue(key,out var previous) || rank.CompareTo(previous)>0)
                {
                    ranks[key]=rank; _tiles[key]=file;
                }
            }
        }
    }
    internal void IndexScenes(IEnumerable<ShrineSceneEntry> entries,CancellationToken token)
    {
        var root=_root;
        var compression = new TotkResourceCompression();
        var skyHashes=new HashSet<ulong>();
        // The editable dungeon uses local coordinates. Only its AllinArea
        // counterpart has world coordinates; anchor the picker at its terminal.
        if (entries.FirstOrDefault(e => e.IsWaterTemple) is {} temple)
        {
            Vector2 terminal = new(3355.08f,-778.11f);
            if (BotwMapSources.SectionAt(terminal.X, terminal.Y) is {} cell)
                Islands[cell] = [new(temple, terminal)];
        }
        // The ship straddles two cells. Use the world-space load point
        // and terminal to reach the same detailed, local-coordinate scene.
        if (entries.FirstOrDefault(e => e.IsWindTemple) is {} wind)
        {
            foreach (var point in new Vector2[] { new(-2859.5f,-3005.5f), new(-2859.5f,-2971.5f) })
                if (BotwMapSources.SectionAt(point.X,point.Y) is {} cell)
                    Islands[cell] = [new(wind,point)];
        }
        foreach (var entry in entries.Where(e => e.IsSky))
        {
            var points = new List<Vector2>();
            foreach (var file in new[] { entry.Path, ShrineSceneCatalog.Companion(entry.Path,_overlay) }.OfType<string>())
            {
                token.ThrowIfCancellationRequested();
                var doc = ShrineSceneDocument.Parse(BphscDocument.ReadResource(_overlay?.Resolve(file) ?? file, [root], compression), allowMissingActors:true);
                foreach(var actor in doc.Actors) skyHashes.Add(actor.Hash);
                points.AddRange(doc.Actors.Select(a => new Vector2(a.Position.X, a.Position.Z)));
            }
            foreach (var group in points.GroupBy(p => BotwMapSources.SectionAt(p.X,p.Y)))
            {
                if (group.Key is not {} section) continue;
                if (!Islands.TryGetValue(section, out var list)) Islands[section] = list = [];
                list.Add(new(entry, group.Aggregate(Vector2.Zero,(a,b)=>a+b)/group.Count()));
            }
        }
        string? Find(string dir,string pattern)
        {
            foreach(var basePath in new[]{_overlay?.Root,_root}.OfType<string>())
            {
                var path=Path.Combine(basePath,dir);
                if(Directory.Exists(path) && Directory.EnumerateFiles(path,pattern).OrderDescending().FirstOrDefault() is {} match) return match;
            }
            return null;
        }
        var names=new Dictionary<string,string>();
        if(Find("Mals","USen.*.sarc.zs") is {} lang)
        {
            var messages=BotwSarcArchive.Parse(BphscDocument.ReadResource(lang,[root],compression));
            if(messages.Entries.FirstOrDefault(e=>e.Name=="LocationMsg/Location.msbt") is {} msg)
                names=BotwShrineMap.ShrineNames(messages.Read(msg).ToArray());
        }
        var location=Path.Combine(root,"Banc","MainField","LocationArea","MainField.locationarea.byml.zs");
        location=_overlay?.Resolve(location) ?? location;
        if(File.Exists(location) && Byml.FromBinary(BphscDocument.ReadResource(location,[root],compression)).GetMap().TryGetValue("Shrine",out var markers))
        foreach(var node in markers.GetArray())
        {
            var m=node.GetMap();
            var id=Path.GetFileName(m["LocationName"].GetString()).Split('.')[0];
            if(!BotwMapSources.IsShrine(id))continue;
            var pos=m["Trans"].GetArray()[0].GetArray();
            var sky=m["InstanceID"].GetArray().Any(n=>ulong.TryParse(n.GetString(),out var hash) && skyHashes.Contains(hash));
            Pins.Add((new(id,new(pos[0].GetFloat(),pos[2].GetFloat()),names.GetValueOrDefault(id,id)),sky));
        }
        if(Find("UI/LayoutArchive","Common.*.blarc.zs") is {} layout)
        {
            var sarc=BotwSarcArchive.Parse(BphscDocument.ReadResource(layout,[root],compression));
            if(sarc.Entries.FirstOrDefault(e=>e.Name=="timg/__Combined.bntx") is {} combined)
            {
                using var stream=new MemoryStream(sarc.Read(combined).ToArray(),false);
                var texture=new BntxFile(stream).Textures.FirstOrDefault(t=>t.Name=="MapIconDungeon_L_FrameIcon^s");
                if(texture!=null)
                {
                    var mask=ToolboxActorTexture.Decode(texture);
                    Icon=new(mask,mask);
                }
            }
        }
    }
    internal VisualModelTexture? Read(char layer, string section, int level)
    {
        if (!_tiles.TryGetValue((layer, section, level), out var file)) return null;
        var info=new FileInfo(file);
        var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("v1:"+info.FullName)));
        string cacheFile=Path.Combine(_cache,key+".tile");
        long stamp=info.LastWriteTimeUtc.Ticks, length=info.Length;
        try
        {
            using var cache=File.OpenRead(cacheFile);
            using var reader=new BinaryReader(cache);
            if(reader.ReadInt64()==stamp && reader.ReadInt64()==length)
            {
                int w=reader.ReadInt32(),h=reader.ReadInt32();
                if(w is >0 and <=4096 && h is >0 and <=4096)
                {
                    var pixels=new byte[checked(w*h*4)];
                    using var packed=level<2 ? new DeflateStream(cache,CompressionMode.Decompress,true) : null;
                    ((Stream?)packed ?? cache).ReadExactly(pixels);
                    return new(){Name=section,Width=w,Height=h,Pixels=pixels};
                }
            }
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException){}
        using var stream = new MemoryStream(BphscDocument.ReadResource(file, [_root]), false);
        var texture = new BntxFile(stream).Textures.First();
        var image=ToolboxActorTexture.Decode(texture);
        try
        {
            Directory.CreateDirectory(_cache);
            AtomicFile.Write(cacheFile, destination=>
            {
                using var writer=new BinaryWriter(destination,Encoding.UTF8,true);
                writer.Write(stamp);writer.Write(length);writer.Write(image.Width);writer.Write(image.Height);
                using var packed=level<2 ? new DeflateStream(destination,CompressionLevel.Fastest,true) : null;
                ((Stream?)packed ?? destination).Write(image.Pixels);
            });
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
        return image;
    }
}
