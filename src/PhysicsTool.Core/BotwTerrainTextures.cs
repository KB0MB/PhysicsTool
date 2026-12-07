using System.Numerics;
using System.Buffers.Binary;
using HKCLTool;
using Wii = Syroot.NintenTools.Bfres;
using Nx = Syroot.NintenTools.NSW.Bfres;
using Syroot.NintenTools.NSW.Bntx;

namespace PhysicsTool.Core;

internal sealed class BotwTerrainTextures
{
    // Logical materials that share a physical MaterialAlb/MaterialCmb slice.
    private static readonly int[] Layers = [0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,21,22,23,24,25,26,27,28,17,18,0,29,30,31,32,33,34,35,36,37,38,39,40,41,42,43,44,45,46,47,48,49,50,51,52,53,54,55,56,57,58,59,7,60,61,62,63,64,65,66,67,68,69,70,71,0,72,73,74,75,76,77,78,79,80,81,82];
    internal static Vector3[] ReadMaterialConfig(byte[] bytes)
    {
        int U(int p) => checked((int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(p,4)));
        if (bytes.Length < 52 || !bytes.AsSpan().StartsWith("TSCB"u8)) throw new InvalidDataException("Invalid terrain descriptor.");
        int count=U(24), table=checked(44+U(44));
        if (count != Layers.Length || table > bytes.Length-count*4) throw new InvalidDataException("Unsupported terrain material table.");
        var result=new Vector3[count]; var seen=new bool[count];
        for (int i=0;i<count;i++)
        {
            int ptr=table+i*4, entry=checked(ptr+U(ptr));
            if (entry>bytes.Length-20) throw new InvalidDataException("Truncated terrain material entry.");
            int id=U(entry);
            float x=BinaryPrimitives.ReadSingleBigEndian(bytes.AsSpan(entry+4)), y=BinaryPrimitives.ReadSingleBigEndian(bytes.AsSpan(entry+8));
            if ((uint)id>=count || seen[id] || !float.IsFinite(x) || !float.IsFinite(y)) throw new InvalidDataException("Invalid terrain material entry.");
            seen[id]=true; result[id]=new(Layers[id],x,y);
        }
        return result;
    }
    internal static BotwTerrainSurface Load(BotwMapSources sources, byte[] tscb, CancellationToken cancellation)
    {
        var file = sources.Read("Model/Terrain.Tex.sbfres") ?? sources.Read("Model/Terrain.Tex1.sbfres") ?? throw new FileNotFoundException("Terrain texture array not found.");
        var document = new ToolboxBfresDocument(file.Bytes);
        Func<string, int, VisualModelTexture?> decode;
        Func<string, int> layerCount;
        if (document.Resource is Wii.ResFile wii)
        {
            Wii.ResFile? mips = null;
            if (sources.Read("Model/Terrain.Tex2.sbfres") is {} mipFile)
            {
                string? Root(string path) => sources.Roots.FirstOrDefault(r => path.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
                var a = Root(file.Path); var b = Root(mipFile.Path);
                // Retail Wii U puts Tex1 in the base title and Tex2 in the update.
                // A Tex2-only overlay can replace retail mips (including copies in
                // repacked TitleBG). Never pair a custom Tex1 with unrelated stock mips.
                bool Retail(string? r) => r != null && File.Exists(Path.Combine(r, "..", "code", "app.xml"));
                if (a == b || Retail(a))
                    mips = new ToolboxBfresDocument(mipFile.Bytes).Resource as Wii.ResFile;
            }
            layerCount = name => wii.Textures.TryGetValue(name, out var t) ? checked((int)t.ArrayLength) : 0;
            decode = (name, layer) => wii.Textures.TryGetValue(name, out var t)
                ? ToolboxActorTexture.Decode(t, layer, mips != null && mips.Textures.TryGetValue(name, out var m)
                    && m.ArrayLength == t.ArrayLength && m.Format == t.Format && m.Width == t.Width && m.Height == t.Height && m.MipCount == t.MipCount ? m : null, arrayLevels:true) : null;
        }
        else
        {
            var nx = (Nx.ResFile)document.Resource;
            var data = nx.ExternalFiles.First(f => f.Data.AsSpan().StartsWith("BNTX"u8)).Data;
            using var stream = new MemoryStream(data, false); var bntx = new BntxFile(stream);
            layerCount = name => checked((int)(bntx.Textures.FirstOrDefault(t => t.Name == name)?.ArrayLength ?? 0));
            decode = (name, layer) => bntx.Textures.FirstOrDefault(t => t.Name == name) is { } t ? ToolboxActorTexture.Decode(t, layer, arrayMips:true) : null;
        }
        BotwTerrainArray? Read(string name, int channels)
        {
            cancellation.ThrowIfCancellationRequested();
            var first = decode(name, 0); if (first == null) return null;
            int count = layerCount(name);
            if (count <= Layers.Max()) throw new InvalidDataException("Terrain array does not contain all configured layers: " + name);
            int pixels = checked(first.Width * first.Height);
            var bytes = new byte[checked(pixels * channels * count)];
            var mips = first.MipPixels.Select(level => new byte[checked(level.Length / 4 * channels * count)]).ToArray();
            void Pack(byte[] source, byte[] target, int layer)
            {
                int length = source.Length / 4 * channels, start = checked(length * layer);
                if (channels == 4) { source.CopyTo(target, start); return; }
                for (int p = 0, d = start; p < source.Length; p += 4)
                    for (int c = 0; c < channels; c++) target[d++] = source[p+c];
            }
            for (int layer = 0; layer < count; layer++)
            {
                cancellation.ThrowIfCancellationRequested();
                var texture = layer == 0 ? first : decode(name, layer) ?? throw new InvalidDataException("Missing terrain layer.");
                if (texture.Width != first.Width || texture.Height != first.Height) throw new InvalidDataException("Terrain texture layer size mismatch.");
                Pack(texture.Pixels, bytes, layer);
                for (int level = 0; level < mips.Length; level++) Pack(texture.MipPixels[level], mips[level], layer);
            }
            return new(first.Width, first.Height, count, channels, bytes) { Mips = mips };
        }
        var albedo = Read("MaterialAlb", 3) ?? throw new InvalidDataException("Missing MaterialAlb terrain array.");
        // The terrain archive labels water.extm index 3 "Lava" in both arrays.
        return new(albedo, Read("MaterialCmb", 4), ReadMaterialConfig(tscb))
        {
            LavaEmission = layerCount("WaterEmm") > 3 ? decode("WaterEmm", 3) : null,
            LavaNormal = layerCount("WaterNrm") > 3 ? decode("WaterNrm", 3) : null
        };
    }
}
