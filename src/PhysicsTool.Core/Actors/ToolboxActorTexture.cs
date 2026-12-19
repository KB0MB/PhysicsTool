using System.Runtime.InteropServices;
using BCnEncoder.Decoder;
using BCnEncoder.Shared;
using Toolbox.Library;
using WiiTexture = Syroot.NintenTools.Bfres.Texture;
using NxTexture = Syroot.NintenTools.NSW.Bntx.Texture;

namespace HKCLTool;

internal static class ToolboxActorTexture
{
    private static readonly object Gx2Gate = new();
    internal static VisualModelTexture DecodeEffectSurface(string name, int width, int height, uint format, uint tileMode, byte[] data, uint swizzle = 0)
    {
        Validate(width, height);
        var surface = new GX2.GX2Surface { width = (uint)width, height = (uint)height, depth = 1, dim = 1,
            format = format, tileMode = tileMode, swizzle = swizzle, data = data, numMips = 1, numArray = 1 };
        byte[] raw;
        lock (Gx2Gate) raw = GX2.Decode(surface, 0, 0);
        if (format == 0x01)
        {
            // R8 effect masks use the same luminance/alpha mapping as BC4.
            var mask = DecodeSurface(raw, width, height, new(null, 1, 1));
            for (int i = 0; i < mask.Length; i += 4)
                mask[i + 1] = mask[i + 2] = mask[i + 3] = mask[i];
            return Texture(name, width, height, mask, "UNORM");
        }
        if (format == 0x235) return EffectNormal(name,width,height,raw);
        if (format == 0x31) return Texture(name,width,height,
            DecodeSurface(raw,width,height,new(CompressionFormat.Bc1WithAlpha,8,4)),"UNORM");
        if (format == 0x1A) return Texture(name,width,height,
            DecodeSurface(raw,width,height,new(null,4,1)),"UNORM");
        if (format is 0x33 or 0x433)
            return Texture(name, width, height, DecodeSurface(raw, width, height, new(CompressionFormat.Bc3, 16, 4)),
                format == 0x433 ? "SRGB" : "UNORM");
        var compression = format switch { 0x34 => CompressionFormat.Bc4, 0x35 => CompressionFormat.Bc5,
            _ => throw new NotSupportedException($"Unsupported GX2 effect texture format 0x{format:X}.") };
        var pixels = DecodeSurface(raw, width, height, new(compression, format == 0x34 ? 8 : 16, 4));
        // Native effect channel selectors: BC5 is luminance/alpha, BC4 is alpha.
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i + 3] = pixels[i + (format == 0x35 ? 1 : 0)];
            pixels[i + 1] = pixels[i + 2] = pixels[i];
        }
        return Texture(name, width, height, pixels, "UNORM");
    }
    internal static VisualModelTexture DecodeEffectSurface(NxTexture tex)
    {
        if (tex.Format.ToString() != "BC5_SNORM") return Decode(tex);
        int w=checked((int)tex.Width), h=checked((int)tex.Height);
        Validate(w,h);
        var raw=Deswizzle(tex.TextureData[0][0],(w+3)/4,(h+3)/4,16,(int)tex.TileMode,(int)tex.BlockHeightLog2);
        return EffectNormal(tex.Name,w,h,raw);
    }

    private static VisualModelTexture EffectNormal(string name,int w,int h,byte[] raw)
    {
        // Each BC5 channel is a BC4 block. Bias only the two signed endpoints;
        // the selector bits and interpolation order are the same for UNORM.
        int length=checked(((w+3)/4)*((h+3)/4)*16);
        if (raw.Length<length) throw new InvalidDataException("Truncated effect normal map.");
        for (int i=0;i<length;i+=8)
        {
            raw[i]^=128;
            raw[i+1]^=128;
        }
        return Texture(name,w,h,DecodeSurface(raw,w,h,new(CompressionFormat.Bc5,16,4)),"UNORM");
    }

    internal static GX2.GX2Surface EncodeIconSurface(byte[] rgba, WiiTexture template, int width, int height)
    {
        lock (Gx2Gate)
            return GX2.CreateGx2Texture(rgba, template.Name, (uint)template.TileMode, 0,
                (uint)width, (uint)height, 1, (uint)template.Format, template.Swizzle, (uint)template.Dim, 1, true);
    }
    private sealed record SurfaceFormat(CompressionFormat? Compression, int Bytes, int Block);
    private static SurfaceFormat Format(string name)
    {
        var n = name.Replace("_", "").ToUpperInvariant();
        if (n.Contains("SNORM")) throw new NotSupportedException("Signed texture format " + name);
        if (n.Contains("BC1")) return new(CompressionFormat.Bc1WithAlpha, 8, 4);
        if (n.Contains("BC2")) return new(CompressionFormat.Bc2, 16, 4);
        if (n.Contains("BC3")) return new(CompressionFormat.Bc3, 16, 4);
        if (n.Contains("BC4")) return new(CompressionFormat.Bc4, 8, 4);
        if (n.Contains("BC5")) return new(CompressionFormat.Bc5, 16, 4);
        if (n.Contains("BC7")) return new(CompressionFormat.Bc7, 16, 4);
        if (n.Contains("R8G8B8A8")) return new(null, 4, 1);
        if (n.Contains("R8G8")) return new(null, 2, 1);
        if (n.Contains("R8")) return new(null, 1, 1);
        throw new NotSupportedException("Texture format " + name);
    }
    private static void Validate(int width, int height)
    {
        if (width is < 1 or > 16384 || height is < 1 or > 16384 || (long)width * height > 64 * 1024 * 1024)
            throw new InvalidDataException("The texture dimensions exceed the viewer limit.");
    }
    public static VisualModelTexture Decode(WiiTexture tex, int layer = 0, WiiTexture? mipSource = null, bool arrayLevels = false)
    {
        int width = checked((int)tex.Width), height = checked((int)tex.Height); Validate(width, height);
        var format = Format(tex.Format.ToString());
        var surface = new GX2.GX2Surface { width = tex.Width, height = tex.Height, depth = tex.Depth, dim = (uint)tex.Dim,
            format = (uint)tex.Format, aa = (uint)tex.AAMode, use = (uint)tex.Use, pitch = tex.Pitch, data = tex.Data, mipData = tex.MipData,
            numMips = 1, mipOffset = tex.MipOffsets, tileMode = (uint)tex.TileMode, swizzle = tex.Swizzle, numArray = tex.ArrayLength };
        byte[] raw;
        // Toolbox's GX2 address library has static scratch state.
        int slice = Math.Clamp(layer, 0, Math.Max(1, (int)tex.ArrayLength) - 1);
        lock (Gx2Gate) raw = arrayLevels ? GX2.DecodeArrayLevel(surface, slice, 0) : GX2.Decode(surface, slice, 0);
        var pixels = DecodeSurface(raw, width, height, format);
        SwizzleChannels(pixels, [(int)tex.CompSelR, (int)tex.CompSelG, (int)tex.CompSelB, (int)tex.CompSelA], false);
        var mips = new List<byte[]>();
        if (mipSource != null && mipSource.MipData.Length > 0)
        {
            if (mipSource.Name != tex.Name || mipSource.Width != tex.Width || mipSource.Height != tex.Height ||
                mipSource.Format != tex.Format || mipSource.MipCount != tex.MipCount ||
                tex.MipCount > 1 + (int)Math.Log2(Math.Max(width, height)))
                throw new InvalidDataException("Mismatched native texture mip chain: " + tex.Name);
            surface.numMips = tex.MipCount; surface.mipData = mipSource.MipData;
            surface.mipOffset = mipSource.MipOffsets; surface.mip_swizzle = mipSource.Swizzle;
            for (int level = 1; level < tex.MipCount; level++)
            {
                lock (Gx2Gate) raw = arrayLevels ? GX2.DecodeArrayLevel(surface, slice, level) : GX2.Decode(surface, slice, level);
                var decoded = DecodeSurface(raw, Math.Max(1, width >> level), Math.Max(1, height >> level), format);
                SwizzleChannels(decoded, [(int)tex.CompSelR, (int)tex.CompSelG, (int)tex.CompSelB, (int)tex.CompSelA], false);
                mips.Add(decoded);
            }
        }
        return Texture(tex.Name, width, height, pixels, tex.Format.ToString(), mips);
    }
    public static VisualModelTexture Decode(NxTexture tex, int surface = 0, bool orin = false, bool arrayMips = false)
    {
        int width = checked((int)tex.Width), height = checked((int)tex.Height); Validate(width, height);
        if (tex.Format.ToString().StartsWith("ASTC_", StringComparison.Ordinal))
        {
            var footprint = tex.Format.ToString().Split('_')[1].Split('x');
            if (footprint.Length != 2 || !int.TryParse(footprint[0], out int bx) || !int.TryParse(footprint[1], out int by) || bx is < 4 or > 12 || by is < 4 or > 12)
                throw new NotSupportedException("ASTC footprint " + tex.Format);
            surface = Math.Clamp(surface, 0, tex.TextureData.Count - 1);
            var rawAstc = Deswizzle(tex.TextureData[surface][0], (width + bx - 1) / bx, (height + by - 1) / by, 16, (int)tex.TileMode, (int)tex.BlockHeightLog2, orin);
            byte[] rgba;
            try { rgba = Ryujinx.Graphics.Gal.Texture.ASTCDecoder.DecodeToRGBA8888(rawAstc, bx, by, 1, width, height, 1); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { throw new InvalidDataException("Invalid ASTC texture data: " + tex.Name, ex); }
            SwizzleChannels(rgba, [(int)tex.ChannelRed, (int)tex.ChannelGreen, (int)tex.ChannelBlue, (int)tex.ChannelAlpha], true);
            return Texture(tex.Name, width, height, rgba, tex.Format.ToString());
        }
        var format = Format(tex.Format.ToString());
        int w = (width + format.Block - 1) / format.Block, h = (height + format.Block - 1) / format.Block;
        surface = Math.Clamp(surface, 0, tex.TextureData.Count - 1);
        var raw = Deswizzle(tex.TextureData[surface][0], w, h, format.Bytes, (int)tex.TileMode, (int)tex.BlockHeightLog2, orin);
        var pixels = DecodeSurface(raw, width, height, format);
        SwizzleChannels(pixels, [(int)tex.ChannelRed, (int)tex.ChannelGreen, (int)tex.ChannelBlue, (int)tex.ChannelAlpha], true);
        var levels = new List<byte[]>();
        if (arrayMips)
        {
            // BNTX offsets are relative to each slice. The library's individual
            // mip buffers for array textures divide those offsets by the layer count.
            var slice = tex.TextureData[surface][0];
            for (int level = 1; level < tex.MipCount; level++)
            {
                int mw = Math.Max(1, width >> level), mh = Math.Max(1, height >> level);
                int start = checked((int)tex.MipOffsets[level]);
                int end = level + 1 < tex.MipCount ? checked((int)tex.MipOffsets[level+1]) : slice.Length;
                var linear = Deswizzle(slice.AsSpan(start, end-start).ToArray(), (mw+format.Block-1)/format.Block,
                    (mh+format.Block-1)/format.Block, format.Bytes, (int)tex.TileMode, (int)tex.BlockHeightLog2, orin);
                var mip = DecodeSurface(linear, mw, mh, format);
                SwizzleChannels(mip, [(int)tex.ChannelRed, (int)tex.ChannelGreen, (int)tex.ChannelBlue, (int)tex.ChannelAlpha], true);
                levels.Add(mip);
            }
        }
        return Texture(tex.Name, width, height, pixels, tex.Format.ToString(), levels);
    }
    internal static byte[] Deswizzle(byte[] source, int width, int height, int bytes, int tileMode, int log2, bool orin = false)
    {
        if (width <= 0 || height <= 0 || bytes <= 0 || log2 is < 0 or > 5 || tileMode is < 0 or > 1)
            throw new InvalidDataException("Invalid Tegra surface layout.");
        var result = new byte[checked(width * height * bytes)];
        var blockHeight = 1 << log2;
        while (blockHeight > 1 && height <= blockHeight * 4) blockHeight >>= 1;
        var gobs = (width * bytes + 63) / 64;
        // Tegra X1 TRM block-linear GOB addressing, also used by tegra_swizzle.
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                var xb = x * bytes;
                var offset = tileMode == 1 ? y * ((width * bytes + 31) / 32 * 32) + xb
                    : y / (8 * blockHeight) * 512 * blockHeight * gobs + xb / 64 * 512 * blockHeight +
                      y % (8 * blockHeight) / 8 * 512 + xb % 64 / 32 * 256 +
                      (orin ? y % 8 / 4 * 128 + xb % 32 / 16 * 64 + y % 4 * 16 : y % 8 / 2 * 64 + xb % 32 / 16 * 32 + y % 2 * 16) + xb % 16;
                if (offset < 0 || offset > source.Length - bytes) throw new InvalidDataException("The tiled texture surface is truncated.");
                source.AsSpan(offset, bytes).CopyTo(result.AsSpan((y * width + x) * bytes, bytes));
            }
        return result;
    }
    private static byte[] DecodeSurface(byte[] raw, int width, int height, SurfaceFormat format)
    {
        var required = checked(((width + format.Block - 1) / format.Block) * ((height + format.Block - 1) / format.Block) * format.Bytes);
        if (raw.Length < required) throw new InvalidDataException("The texture surface is truncated.");
        if (format.Compression is { } compression)
        {
            var colors = new BcDecoder().DecodeRaw(raw.AsSpan(0, required).ToArray(), width, height, compression);
            return MemoryMarshal.AsBytes(colors.AsSpan()).ToArray();
        }
        var pixels = new byte[checked(width * height * 4)];
        for (var i = 0; i < width * height; i++)
        {
            raw.AsSpan(i * format.Bytes, format.Bytes).CopyTo(pixels.AsSpan(i * 4, format.Bytes));
            if (format.Bytes < 4) pixels[i * 4 + 3] = 255;
        }
        return pixels;
    }
    private static void SwizzleChannels(byte[] pixels, int[] channels, bool nx)
    {
        Span<byte> rgba = stackalloc byte[4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels.AsSpan(i, 4).CopyTo(rgba);
            for (int j = 0; j < 4; j++)
            {
                var c = channels[j];
                pixels[i + j] = (byte)(nx ? c switch { 0 => 0, 1 => 255, >= 2 and <= 5 => rgba[c - 2], _ => rgba[j] }
                    : c switch { >= 0 and <= 3 => rgba[c], 4 => 0, 5 => 255, _ => rgba[j] });
            }
        }
    }
    private static VisualModelTexture Texture(string name, int width, int height, byte[] pixels, string format, IReadOnlyList<byte[]>? mips = null) => new()
    {
        Name = name, SourcePath = name, Width = width, Height = height, Pixels = pixels,
        MipPixels = mips ?? Array.Empty<byte[]>(),
        // Decompression preserves encoded sRGB bytes; decode them only when sampling color textures.
        IsSrgb = format.Contains("SRGB", StringComparison.OrdinalIgnoreCase),
        AlphaMode = pixels.Where((_, index) => index % 4 == 3).Any(a => a < 250) ? VisualModelAlphaMode.Cutout : VisualModelAlphaMode.Opaque
    };
}
