using System.IO.Compression;
using System.Security.Cryptography;
using HKCLTool;

namespace PhysicsTool.Core;

internal static class BotwMapAtlas
{
    internal static BotwMapSources Sources(string dump, IReadOnlyList<string> overlay, IReadOnlyList<string> roots)
    {
        // A combined dump can contain both platforms. Only borrow its UI atlas.
        var switchRoots = new[] { Path.Combine(dump, "Switch", "romfs"), Path.Combine(dump, "Switch") }
            .Where(r => Directory.Exists(Path.Combine(r, "UI", "MapTex", "MainField")));
        return new(overlay.Concat(switchRoots).Concat(roots));
    }

    internal static VisualModelTexture? ReadTile(BotwMapSources sources, string section, int level, string cache)
    {
        string name = (level switch { 3 => "MapTex3_", 2 => "MapTex2_", 1 => "MapTex1_", 0 => "MapTex_", _ => throw new ArgumentOutOfRangeException(nameof(level)) }) + section;
        var source = sources.Read("UI/MapTex/MainField/" + name + ".sbmaptex");
        if (source == null) return null;
        byte[] hash = SHA256.HashData(source.Bytes);
        bool compressed = level == 0;
        string path = Path.Combine(cache, name + (compressed ? ".rgba.gz" : ".rgba"));
        try
        {
            using var file = File.OpenRead(path);
            using var gzip = compressed ? new GZipStream(file,CompressionMode.Decompress) : null;
            using var reader = new BinaryReader((Stream?)gzip ?? file);
            if (reader.ReadBytes(hash.Length).AsSpan().SequenceEqual(hash))
            {
                int w = reader.ReadInt32(), h = reader.ReadInt32();
                if (w is > 0 and <= 4096 && h is > 0 and <= 4096)
                {
                    int length = w*h*4;
                    if (compressed || file.Length-file.Position == length)
                    {
                        byte[] pixels = reader.ReadBytes(length);
                        if (pixels.Length == length && reader.BaseStream.ReadByte() == -1)
                            return new() { Name=name, Width=w, Height=h, Pixels=pixels };
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
        var textures = new Dictionary<string,VisualModelTexture>();
        new ToolboxBfresDocument(source.Bytes).ReadTextures(textures, []);
        if (!textures.TryGetValue(name, out var texture)) return null;
        try
        {
            Directory.CreateDirectory(cache);
            AtomicFile.Write(path, stream =>
            {
                using var gzip = compressed ? new GZipStream(stream,CompressionLevel.Fastest,leaveOpen:true) : null;
                using var writer = new BinaryWriter((Stream?)gzip ?? stream, System.Text.Encoding.UTF8, true);
                writer.Write(hash); writer.Write(texture.Width); writer.Write(texture.Height); writer.Write(texture.Pixels);
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return texture;
    }

    // Older or incomplete overlays may supply only a large tile. Don't retain
    // a whole full-resolution world in memory just to display the overview.
    internal static VisualModelTexture Preview(VisualModelTexture tile)
    {
        const int limit = 160;
        if (Math.Max(tile.Width,tile.Height) <= limit) return tile;
        double scale = limit/(double)Math.Max(tile.Width,tile.Height);
        int w = Math.Max(1,(int)(tile.Width*scale)), h = Math.Max(1,(int)(tile.Height*scale));
        byte[] pixels = new byte[w*h*4];
        for (int y=0;y<h;y++)
        for (int x=0;x<w;x++)
        {
            int sx=(2*x+1)*tile.Width/(2*w), sy=(2*y+1)*tile.Height/(2*h);
            tile.Pixels.AsSpan(4*(sy*tile.Width+sx),4).CopyTo(pixels.AsSpan(4*(y*w+x),4));
        }
        return new() { Name=tile.Name,Width=w,Height=h,Pixels=pixels };
    }
}
