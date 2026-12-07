using System.Buffers.Binary;
using BymlLibrary;
using HKCLTool;
using Revrs;

namespace PhysicsTool.Core;

internal static class BotwSectionTransfer
{
    internal static Dictionary<uint,string> Routes(string owner,IEnumerable<BotwMapActor> before,IReadOnlyList<BotwMapActor> after)
    {
        var old=before.ToDictionary(a=>a.Hash);var routes=new Dictionary<uint,string>();
        foreach(var a in after)
        {
            var p=a.Transform.Position;string? destination=BotwMapSources.SectionAt(p.X,p.Z);
            if(destination==owner) continue;
            if(!old.TryGetValue(a.Hash,out var b))continue;
            var q=b.Transform.Position;
            // Vanilla has many out-of-section origins. File ownership is not derived from position.
            if(p.X==q.X && p.Z==q.Z || BotwMapSources.SectionAt(q.X,q.Z)==destination) continue;
            if(destination==null)
            {
                throw new InvalidOperationException($"{a.Name} was moved outside the MainField grid.");
            }
            routes.Add(a.Hash,destination);
        }
        return routes;
    }

    private static uint Hash(Byml actor)
    {
        var id=actor.GetMap()["HashId"];
        return id.Type==BymlNodeType.UInt32?id.GetUInt32():unchecked((uint)id.GetInt());
    }
    private sealed class Layer(byte[] original)
    {
        readonly byte[] data=BotwMapDocument.Decode(original);
        public readonly Byml Root=Byml.FromBinary(BotwMapDocument.Decode(original));
        public List<Byml> Objects=>Root.GetMap()["Objs"].GetArray();
        public byte[] Encode()
        {
            bool le=data[0]=='Y';
            var bytes=Root.ToBinary(le?Endianness.Little:Endianness.Big,le?BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(2)):BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(2)));
            return original.AsSpan().StartsWith("Yaz0"u8)?BotwYaz0.Encode(bytes):bytes;
        }
    }
    internal static List<(string Path,byte[] Bytes)> Split(Dictionary<uint,string> routes,
        (BotwMapSource Source,string Path,byte[] Bytes)[] outputs,BotwMapSources effective,string folder)
    {
        var destination=new Dictionary<(string,string),(string Path,Layer Data)>();
        var ids=new Dictionary<string,HashSet<uint>>();var written=new HashSet<uint>();var touched=new HashSet<(string,string)>();
        for(int i=0;i<outputs.Length;i++)
        {
            var o=outputs[i];var source=new Layer(o.Bytes);string layer=o.Source.Relative.EndsWith("_Static.smubin")?"Static":"Dynamic";
            var transfer=source.Objects.Where(n=>routes.ContainsKey(Hash(n))).ToArray();
            if(transfer.Length==0)continue;
            foreach(var node in transfer)
            {
                var id=Hash(node);var section=routes[id];
                if(!ids.TryGetValue(section,out var reserved))
                {
                    ids[section]=reserved=[];
                    foreach(string l in new[]{"Static","Dynamic"})
                    {
                        var file=effective.Section(section,l);
                        if(file==null)continue;
                        var data=new Layer(file.Bytes);
                        destination[(section,l)]=(Path.Combine(folder,file.Relative),data);
                        reserved.UnionWith(data.Objects.Select(Hash));
                        if(data.Root.GetMap().TryGetValue("Rails",out var rails))
                            reserved.UnionWith(rails.GetArray().Where(r=>r.GetMap().ContainsKey("HashId")).Select(Hash));
                    }
                }
                if(!reserved.Add(id))throw new InvalidDataException($"{section} already contains HashId {id:x8}. Nothing was exported.");
                if(!destination.TryGetValue((section,layer),out var dest))throw new IOException($"Cannot resolve the {section} {layer} placement layer.");
                dest.Data.Objects.Add(node);written.Add(id);touched.Add((section,layer));
            }
            source.Objects.RemoveAll(n=>routes.ContainsKey(Hash(n)));
            outputs[i]=(o.Source,o.Path,source.Encode());
        }
        if(!written.SetEquals(routes.Keys))throw new InvalidDataException("A transferred actor was missing from its source layer.");
        return touched.Select(k=>destination[k]).Select(d=>(d.Path,d.Data.Encode())).ToList();
    }
}
