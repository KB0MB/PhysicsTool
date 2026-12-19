using System.Buffers.Binary;
using System.Runtime.InteropServices;
using BCnEncoder.Decoder;
using BCnEncoder.Shared;
using Ryujinx.Graphics.Gal.Texture;
using ZstdSharp;

namespace HKCLTool;

// TXTG layout and ASTC format overrides follow Switch Toolbox's TXTG reader.
internal static class TexToGoTexture
{
    // tegra_swizzle block_height_mip0: TXTG does not store an explicit GOB height.
    // Unlike BNTX's explicit layout, this inferred base-mip layout caps at 16.
    internal static int BaseBlockHeight(int heightInBlocks)
    {
        int biasedHeight = checked(heightInBlocks + heightInBlocks / 2);
        return biasedHeight >= 128 ? 16 : biasedHeight >= 64 ? 8 : biasedHeight >= 32 ? 4 : biasedHeight >= 16 ? 2 : 1;
    }
    internal static string Key(string name, int surface) => surface == 0 ? name : $"{name}#surface{surface}";

    internal static VisualModelTexture DecodeBntx(byte[] data, string name, int surface = 0)
    {
        using var stream = new MemoryStream(data, false);
        var container = new Syroot.NintenTools.NSW.Bntx.BntxFile(stream);
        var texture = container.Textures.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? (container.Textures.Count == 1 ? container.Textures[0] : null);
        if (texture == null) throw new InvalidDataException("BNTX does not contain the requested texture.");
        return ToolboxActorTexture.Decode(texture, surface);
    }

    internal static VisualModelTexture Decode(byte[] file, string name, int surface = 0)
    {
        if (file.Length < 80 || !file.AsSpan(4, 4).SequenceEqual("6PK0"u8))
            throw new InvalidDataException("Invalid TexToGo header.");
        int U16(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(offset, 2));
        uint U32(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(offset, 4));
        int header = U16(0), width = U16(8), height = U16(10), layers = U16(12), mips = file[14];
        if (U16(2) != 0x11 || header < 80 || width < 1 || height < 1 ||
            layers is < 1 or > 2048 || mips is < 1 or > 16)
            throw new InvalidDataException("Unsupported TexToGo dimensions or version.");
        // Keep the preview allocation bounded without dropping large native textures.
        int previewMip = 0;
        while ((long)width * height > 16 * 1024 * 1024)
        {
            if (++previewMip >= mips) throw new InvalidDataException("No TexToGo mip fits the preview size limit.");
            width = Math.Max(1, width / 2);
            height = Math.Max(1, height / 2);
        }
        int count = checked(layers * mips), payload = checked(header + count * 12);
        if (payload > file.Length) throw new InvalidDataException("Truncated TexToGo surface table.");
        surface = Math.Clamp(surface, 0, layers - 1);
        int format = U16(60), bx = 4, by = 4, bytes = 16;
        int channels=format switch { 0xA0A=>4, 0xB0B=>2, 0xC0C=>1, _=>0 };
        bool srgb = format is 0x105 or 0x109 or 0x203 or 0x305 or 0x505;
        CompressionFormat? bc = format switch {
            0x202 or 0x203 or 0x302 or 0x305 => CompressionFormat.Bc1WithAlpha,
            0x505 => CompressionFormat.Bc3,
            0x602 or 0x605 or 0x606 or 0x607 or 0x609 => CompressionFormat.Bc4,
            0x702 or 0x703 or 0x705 or 0x707 or 0x709 => CompressionFormat.Bc5,
            0x901 => CompressionFormat.Bc7,
            0x101 or 0x102 or 0x105 or 0x106 or 0x107 or 0x109 or 0x10A or 0x10C or 0xA0A or 0xB0B or 0xC0C => null,
            _ => throw new NotSupportedException($"TexToGo format 0x{format:X} is not supported.") };
        if (bc is CompressionFormat.Bc1WithAlpha or CompressionFormat.Bc4) bytes = 8;
        if (channels!=0) { bx=by=1; bytes=channels; }
        else if (bc == null)
        {
            uint layout = U32(68);
            // The low nibbles encode the ASTC block width and height minus one.
            // The TXTG format tag alone does not distinguish these footprints.
            if (layout is 0x7f33 or 0x7f43 or 0x7f44 or 0x7f54 or 0x7f55 or 0x7f74 or 0x7f75 or 0x7f77
                or 0x7f94 or 0x7f95 or 0x7f97 or 0x7f99 or 0x7fb9 or 0x7fbb)
            {
                bx = (int)(layout >> 4 & 15) + 1;
                by = (int)(layout & 15) + 1;
                if (layout is 0x7f74 or 0x7f77 or 0x7f95 or 0x7f97 or 0x7f99 or 0x7fb9 or 0x7fbb) srgb = false;
            }
            else if (format is 0x102 or 0x105) bx = by = 8;
        }
        for (int i = 0; i < count; i++)
        {
            int array = U16(header + i * 4), mip = file[header + i * 4 + 2];
            uint length = U32(header + count * 4 + i * 8);
            if (array >= layers || mip >= mips || length > file.Length - payload)
                throw new InvalidDataException("Invalid TexToGo surface range.");
            if (array == surface && mip == previewMip)
            {
                int w = (width + bx - 1) / bx, h = (height + by - 1) / by;
                int blockHeight = BaseBlockHeight(h);
                int expected = checked(((w * bytes + 63) / 64) * 512 * blockHeight * ((h + blockHeight * 8 - 1) / (blockHeight * 8)));
                using var decoder = new Decompressor();
                // Some base surfaces include extra array/alignment padding. Bound the
                // allocation without treating the minimum tiled footprint as an exact size.
                int limit = Math.Max(expected, checked(width * height * 16 + 65536));
                var tiled = decoder.Unwrap(file.AsSpan(payload, (int)length), limit).ToArray();
                var raw = ToolboxActorTexture.Deswizzle(tiled, w, h, bytes, 0, System.Numerics.BitOperations.Log2((uint)blockHeight));
                var pixels = channels!=0 ? ExpandUnorm(raw,channels) : bc is { } compression
                    ? MemoryMarshal.AsBytes(new BcDecoder().DecodeRaw(raw, width, height, compression).AsSpan()).ToArray()
                    : ASTCDecoder.DecodeToRGBA8888(raw, bx, by, 1, width, height, 1);
                bool alpha = ApplyChannels(pixels, file.AsSpan(24, 4));
                return new() { Name = name, SourcePath = $"TexToGo/{name}.txtg", Width = width, Height = height,
                    Pixels = pixels, IsSrgb = srgb, IsSingleChannel = channels==1 || bc == CompressionFormat.Bc4,
                    UseRedAsLuminance = bc == CompressionFormat.Bc4 && file[24] == 0 && file[25] == 1 && file[26] == 2,
                    AlphaMode = alpha ? VisualModelAlphaMode.Cutout : VisualModelAlphaMode.Opaque };
            }
            payload = checked(payload + (int)length);
        }
        throw new InvalidDataException("TexToGo is missing the selected preview surface.");
    }

    private static bool ApplyChannels(byte[] pixels, ReadOnlySpan<byte> selectors)
    {
        if (selectors is [0, 1, 2, 3])
        {
            for (int i = 3; i < pixels.Length; i += 4)
                if (pixels[i] < 250) return true;
            return false;
        }

        Span<byte> rgba = stackalloc byte[6];
        rgba[4] = 0;
        rgba[5] = 255;
        foreach (byte channel in selectors)
            if (channel > 5) throw new InvalidDataException("Invalid TexToGo channel selector.");

        bool alpha = false;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels.AsSpan(i, 4).CopyTo(rgba);
            for (int channel = 0; channel < 4; channel++)
                pixels[i + channel] = rgba[selectors[channel]];
            alpha |= pixels[i + 3] < 250;
        }
        return alpha;
    }

    private static byte[] ExpandUnorm(byte[] raw,int channels)
    {
        if(channels==4)return raw;
        var pixels=new byte[checked(raw.Length/channels*4)];
        for(int i=0,p=0;i<raw.Length;i+=channels,p+=4)
        {
            pixels[p]=raw[i]; if(channels==2)pixels[p+1]=raw[i+1]; pixels[p+3]=255;
        }
        return pixels;
    }

    internal static void Load(ToolboxBfresDocument document, BotwActorResources resources,
        Dictionary<string, VisualModelTexture> textures, CancellationToken cancellation)
    {
        var requests = new List<(string Name, int Surface)>();
        var attempted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var materialSurfaces = new Dictionary<string,int>(StringComparer.Ordinal);
        foreach (var model in document.Models)
            foreach (var material in ToolboxBfresDocument.Items((object)model.Materials))
            {
                int surface = ToolboxTotkMaterial.SurfaceIndex((object)material);
                materialSurfaces[(string)material.Name] = surface;
                // Repeated sampler assignments can select different layers of
                // the same physical terrain texture on a single cliff mesh.
                if (material is Syroot.NintenTools.NSW.Bfres.Material m && m.ShaderAssign?.SamplerAssigns != null)
                {
                    var slots = ToolboxTotkMaterial.SamplerSlots(m).Assigned;
                    for (int slot = 1; slot < Math.Min(8,slots.Length); slot++)
                    {
                        if (string.IsNullOrEmpty(slots[slot])) continue;
                        int physical = Enumerable.Range(0,m.SamplerDict.Count).FirstOrDefault(i=>m.SamplerDict.GetKey(i)==slots[slot],-1);
                        if (physical >= 0 && physical < m.TextureRefs.Count && m.TextureRefs[physical] is "MaterialAlb" or "MaterialCmb")
                            RequestTexture(m.TextureRefs[physical], ToolboxTotkMaterial.SurfaceIndex(m,slot));
                    }
                }
                foreach (var reference in ToolboxBfresDocument.Items((object)material.TextureRefs))
                {
                    string name = reference is string text ? text : (string)reference.Name;
                    RequestTexture(name, surface);
                }
            }
        if (document.Resource is Syroot.NintenTools.NSW.Bfres.ResFile nx)
            foreach (var animation in nx.MaterialAnims)
            {
                var surfaces = animation.MaterialAnimDataList.Where(m => materialSurfaces.ContainsKey(m.Name) && m.TexturePatternAnimInfos.Count > 0)
                    .Select(m => materialSurfaces[m.Name]).Distinct().ToArray();
                foreach (int surface in surfaces)
                    foreach (string name in animation.TextureNames) RequestTexture(name, surface);
            }

        // Group only within this document: one source buffer at a time, no
        // retained archive bytes or cross-mod negative cache.
        foreach (var group in requests.GroupBy(r => r.Name, StringComparer.Ordinal))
        {
            cancellation.ThrowIfCancellationRequested();
            string name = group.Key;
            byte[]? data;
            bool isTexToGo;
            try
            {
                data = resources.Read($"TexToGo/{name}.txtg");
                isTexToGo = data != null;
                data ??= resources.Read($"TexToGo/{name}.bntx");
                if (data == null)
                {
                    resources.Warnings.Add($"Missing TexToGo/{name} (.txtg or .bntx/.bntx.zs)");
                    continue;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
                resources.Warnings.Add($"Texture {name}: {UserFacingExceptionFormatter.Format(ex)}");
                continue;
            }

            foreach (var request in group)
            {
                cancellation.ThrowIfCancellationRequested();
                try
                {
                    var surface = request.Surface;
                    textures[Key(name, surface)] = isTexToGo
                        ? Decode(data, name, surface)
                        : DecodeBntx(data, name, surface);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
                {
                    resources.Warnings.Add($"Texture {name}: {UserFacingExceptionFormatter.Format(ex)}");
                }
            }
        }

        void RequestTexture(string name, int surface)
        {
            cancellation.ThrowIfCancellationRequested();
            string key = Key(name, surface);
            if (!textures.ContainsKey(key) && attempted.Add(key))
                requests.Add((name, surface));
        }
    }
}
