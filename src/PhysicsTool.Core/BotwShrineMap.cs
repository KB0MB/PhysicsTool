using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using BymlLibrary;
using HKCLTool;
using Syroot.NintenTools.NSW.Bntx;

namespace PhysicsTool.Core;

internal sealed record BotwShrinePin(string Dungeon, Vector2 Position, string Name)
{
    internal string Label => Name == Dungeon ? Dungeon : $"{Name} ({Dungeon})";
}

internal static class BotwShrineMap
{
    internal sealed record Entry(string Dungeon,string Name)
    {
        public override string ToString() => Name == Dungeon ? Dungeon : $"{Name} ({Dungeon})";
        internal bool Matches(string query) => Name.Contains(query,StringComparison.OrdinalIgnoreCase) || Dungeon.Contains(query,StringComparison.OrdinalIgnoreCase);
    }
    private static byte[]? Resource(BotwMapSources sources,string path,string pack)
    {
        foreach (string root in sources.Roots)
        {
            string loose=Path.Combine(root,path);
            if (File.Exists(loose)) return File.ReadAllBytes(loose);
            string archive=Path.Combine(root,"Pack",pack);
            if (File.Exists(archive) && sources.Archive(archive) is {} sarc &&
                sarc.Entries.FirstOrDefault(e=>e.Name==path) is {} file) return sarc.Read(file).ToArray();
        }
        return null;
    }
    internal static (Entry[] Entries,BotwShrinePin[] Pins) Catalog(BotwMapSources sources,string[] available)
    {
        var names=new Dictionary<string,string>();
        foreach (var language in new[]{"USen","EUen"})
        {
            var msg=Resource(sources,$"Message/Msg_{language}.product.ssarc",$"Bootup_{language}.pack");
            if(msg==null) continue;
            var sarc=BotwSarcArchive.Parse(msg);
            if(sarc.Entries.FirstOrDefault(e=>e.Name=="StaticMsg/Dungeon.msbt") is not {} entry) continue;
            names=ShrineNames(sarc.Read(entry).ToArray()); break;
        }
        var pins=new List<BotwShrinePin>();
        // The unused DLC template has no retail message. The actual Final Trial is a separate MainFieldDungeon.
        var displayNames=available.ToDictionary(id=>id,id=>names.GetValueOrDefault(id,id switch
        {
            "Dungeon136" => "Unused Shrine Template", BotwMapSources.FinalTrial => "Final Trial",
            BotwMapSources.Ruta => "Divine Beast Vah Ruta",
            BotwMapSources.Medoh => "Divine Beast Vah Medoh",
            BotwMapSources.Rudania => "Divine Beast Vah Rudania",
            BotwMapSources.Naboris => "Divine Beast Vah Naboris", _ => id
        }));
        var bytes=Resource(sources,"Map/MainField/Static.smubin","Bootup.pack");
        if(bytes!=null && Byml.FromBinary(BotwMapDocument.Decode(bytes)).GetMap().TryGetValue("LocationMarker",out var markers))
        foreach(var node in markers.GetArray())
        {
            var m=node.GetMap();
            if(!m.TryGetValue("Icon",out var icon) || icon.GetString()!="Dungeon" || !m.TryGetValue("Translate",out var pos)) continue;
            string? message=m.TryGetValue("MessageID",out var label)?label.GetString():null;
            string? id=m.TryGetValue("WarpDestPosName",out var warp) && warp.GetString().StartsWith("StartPos_CDungeon",StringComparison.Ordinal)
                ? warp.GetString()["StartPos_C".Length..] : message;
            if(id==null || !displayNames.TryGetValue(id,out var name)) continue;
            if(message!=null && names.TryGetValue(message,out var alias)) displayNames[id]=name=alias;
            var p=pos.GetMap();
            if(!p.TryGetValue("X",out var x) || !p.TryGetValue("Z",out var z)) continue;
            var world=new Vector2(BotwMapDocument.Number(x),BotwMapDocument.Number(z));
            if(BotwMapSources.SectionAt(world.X,world.Y)!=null) pins.Add(new(id,world,name));
        }
        return (displayNames.Select(pair=>new Entry(pair.Key,pair.Value)).OrderBy(e=>e.Name==e.Dungeon)
            .ThenBy(e=>e.Name,StringComparer.OrdinalIgnoreCase).ThenBy(e=>e.Dungeon,StringComparer.Ordinal).ToArray(),pins.ToArray());
    }
    // MSBT labels index strings in TXT2; offsets in both sections are relative to their payload.
    internal static Dictionary<string,string> ShrineNames(byte[] b)
    {
        var result=new Dictionary<string,string>();
        if(b.Length<32 || !b.AsSpan().StartsWith("MsgStdBn"u8) || b[12]!=1) return result;
        bool le=b[8]==0xff; int U(int i)=>checked((int)(le?BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(i)):BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(i))));
        var encoding=le?Encoding.Unicode:Encoding.BigEndianUnicode;
        int labels=0,labelsEnd=0,text=0,textEnd=0;
        for(int at=32;at<=b.Length-16;)
        {
            int start=at+16,end=checked(start+U(at+4)); if(end>b.Length) return result;
            if(b.AsSpan(at,4).SequenceEqual("LBL1"u8)){ labels=start; labelsEnd=end; }
            if(b.AsSpan(at,4).SequenceEqual("TXT2"u8)){ text=start; textEnd=end; }
            at=checked(end+15)&~15;
        }
        if(labels==0 || text==0 || U(labels)>(labelsEnd-labels-4)/8 || U(text)>(textEnd-text-4)/4) return result;
        for(int i=0;i<U(labels);i++)
        {
            int bucket=labels+4+i*8,count=U(bucket),p=checked(labels+U(bucket+4));
            for(int n=0;n<count && p<labelsEnd;n++)
            {
                int length=b[p++]; if(length+4>labelsEnd-p) break;
                string key=Encoding.ASCII.GetString(b,p,length);p+=length; int index=U(p);p+=4;
                if(!BotwMapSources.IsShrine(key) || index>=U(text)) continue;
                int start=checked(text+U(text+4+index*4)),end=start;
                while(end<textEnd-1 && (b[end]!=0 || b[end+1]!=0)) end+=2;
                if(end>start && end<textEnd) result[key]=encoding.GetString(b,start,end-start);
            }
        }
        return result;
    }
    internal sealed record Artwork(VisualModelTexture Symbol, VisualModelTexture? Glow);
    internal static Artwork? Icon(BotwMapSources sources)
    {
        if(Resource(sources,"Layout/Common.sblarc","Bootup.pack") is not {} bytes) return null;
        var layout=BotwSarcArchive.Parse(bytes);
        BntxFile? bntx=null;
        if(layout.Entries.FirstOrDefault(e=>e.Name=="timg/__Combined.bntx") is {} nx)
        {
            using var stream=new MemoryStream(layout.Read(nx).ToArray(),false);
            bntx=new BntxFile(stream);
        }
        VisualModelTexture? Layer(string name)
        {
        if(layout.Entries.FirstOrDefault(e=>e.Name=="timg/"+name+".bflim") is {} flim)
        {
            var b=layout.Read(flim).Span;
            if(b.Length<40 || !b[^40..].StartsWith("FLIM"u8) || b[^6]!=17) return null;
            int w=BinaryPrimitives.ReadUInt16BigEndian(b[^12..]), h=BinaryPrimitives.ReadUInt16BigEndian(b[^10..]);
            if(w is 0 or >256 || h is 0 or >256) return null;
            return ToolboxActorTexture.DecodeEffectSurface(name,w,h,0x35,(uint)(b[^5]&31),b[..^40].ToArray(),(uint)(b[^5]>>5)<<8);
        }
        return bntx?.Textures.FirstOrDefault(t=>t.Name==name) is {} texture?ToolboxActorTexture.Decode(texture):null;
        }
        return Layer("Nt_MapDungeonNew_03^t") is {} symbol?new(symbol,Layer("Nt_MapDungeonNew_02^t")):null;
    }
}
