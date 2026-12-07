using System.Buffers.Binary;
using System.Security.Cryptography;
using HKCLTool;
using ZstdSharp;

internal static class CompressionDictionaryChecks
{
    internal static void Run(string[] roots)
    {
        static IEnumerable<string> NoRoots() => Enumerable.Range(0,1).Select<int,string>(_=>throw new Exception("Built-in decoding unexpectedly requested a dump folder."));
        static void Equal(byte[] expected,byte[] actual,string label)
        {
            if(!expected.AsSpan().SequenceEqual(actual))throw new Exception("Decompressed bytes differ: "+label);
        }
        var assembly=typeof(TotkResourceCompression).Assembly;
        var resources=assembly.GetManifestResourceNames().Where(n=>n.StartsWith("PhysicsTool.CompressionDictionaries.")).ToArray();
        if(resources.Length!=7)throw new Exception("Expected all seven embedded dictionaries.");
        var mixed=new TotkResourceCompression(null);
        foreach(var name in resources)
        {
            using var stream=assembly.GetManifestResourceStream(name)!;
            using var memory=new MemoryStream();stream.CopyTo(memory);var dictionary=memory.ToArray();
            var game=name.Contains(".OoT.")?ResourceCompressionGame.Oot:ResourceCompressionGame.Totk;
            var data=dictionary.AsSpan(8192,32768).ToArray();
            using var compressor=new Compressor();compressor.LoadDictionary(dictionary);
            compressor.SetParameter(ZstdSharp.Unsafe.ZSTD_cParameter.ZSTD_c_checksumFlag,1);
            var compressed=compressor.Wrap(data).ToArray();
            Equal(data,new TotkResourceCompression(game).Decode(compressed,NoRoots()),name);
            Equal(data,mixed.Decode(compressed,NoRoots()),name+" mixed-game");
            Parallel.For(0,8,_=>Equal(data,new TotkResourceCompression(game).Decode(compressed,NoRoots()),name+" concurrent"));
            compressed[^1]^=0x80;
            try { mixed.Decode(compressed,[]);throw new Exception("Corrupt checksum accepted."); }
            catch(InvalidDataException) { }
            compressor.SetParameter(ZstdSharp.Unsafe.ZSTD_cParameter.ZSTD_c_checksumFlag,0);
            Equal(data,new TotkResourceCompression(game).Decode(compressor.Wrap(data).ToArray(),NoRoots()),name+" checksum-free");
            Console.WriteLine("PASS embedded, detached, mixed-game and checksum: "+name);
        }
        byte[] plain=[1,2,3,4,5,6,7,8];
        Equal(plain,mixed.Decode(plain,NoRoots()),"uncompressed");
        using(var compressor=new Compressor())Equal(plain,mixed.Decode(compressor.Wrap(plain).ToArray(),NoRoots()),"dictionary-free");
        try { mixed.Decode([0x28,0xb5,0x2f,0xfd,0x23,0x01],[]);throw new Exception("Truncated dictionary ID accepted."); }
        catch(InvalidDataException) { }
        foreach(var root in roots)
        {
            using var decoder=new Decompressor();
            var pack=BotwSarcArchive.Parse(decoder.Unwrap(File.ReadAllBytes(Path.Combine(root,"Pack","ZsDic.pack.zs"))).ToArray());
            var dictionaries=pack.Entries.Select(e=>pack.Read(e).ToArray()).ToDictionary(d=>BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(4)));
            var nativeCodec=new TotkResourceCompression(dictionaries.ContainsKey(4)?ResourceCompressionGame.Oot:ResourceCompressionGame.Totk);
            int checkedFiles=0;var ids=new HashSet<uint>();
            foreach(var folder in new[]{"Pack/Actor","Model","Banc","Bake"})
            {
                string directory=Path.Combine(root,folder);
                if(!Directory.Exists(directory))continue;
                foreach(var file in Directory.EnumerateFiles(directory,"*.zs",SearchOption.AllDirectories).Take(12))
                {
                    var encoded=File.ReadAllBytes(file);
                    if(encoded.Length<6)continue;
                    int offset=(encoded[4]&0x20)!=0?5:6;
                    uint id=(encoded[4]&3) switch{0=>0,1=>encoded[offset],2=>BinaryPrimitives.ReadUInt16LittleEndian(encoded.AsSpan(offset)),_=>BinaryPrimitives.ReadUInt32LittleEndian(encoded.AsSpan(offset))};
                    if(id==0||!dictionaries.TryGetValue(id,out var dictionary))continue;
                    using var sourceDecoder=new Decompressor();sourceDecoder.LoadDictionary(dictionary);
                    Equal(sourceDecoder.Unwrap(encoded).ToArray(),nativeCodec.Decode(encoded,NoRoots()),file);
                    ids.Add(id);checkedFiles++;
                }
            }
            if(checkedFiles==0)throw new Exception("No native dictionary-compressed fixtures tested: "+root);
            Console.WriteLine($"PASS {checkedFiles} native resources without dump lookup; IDs {string.Join(',',ids.Order())}: {root}");
        }
    }
    internal static void Export(string pack,string output)
    {
        using var decoder=new Decompressor();
        var archive=BotwSarcArchive.Parse(decoder.Unwrap(File.ReadAllBytes(pack)).ToArray());
        Directory.CreateDirectory(output);
        foreach(var entry in archive.Entries)
        {
            var bytes=archive.Read(entry).ToArray();
            if(bytes.Length<8||BinaryPrimitives.ReadUInt32LittleEndian(bytes)!=0xec30a437)
                throw new InvalidDataException("Unexpected dictionary entry: "+entry.Name);
            File.WriteAllBytes(Path.Combine(output,Path.GetFileName(entry.Name)),bytes);
            Console.WriteLine($"{entry.Name}: ID {BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4))}, {bytes.Length} bytes, {Convert.ToHexString(SHA256.HashData(bytes))}");
        }
    }
}
