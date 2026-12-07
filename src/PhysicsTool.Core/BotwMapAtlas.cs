using System.Security.Cryptography;
using HKCLTool;

namespace PhysicsTool.Core;

internal static class BotwMapAtlas
{
    // One replaceable cache file per section. Hash the resolved bytes, including mod
    // overrides, rather than relying on a path or the modification time of a pack.
    internal static VisualModelTexture? ReadTile(BotwMapSources sources, string section, string cache)
    {
        string name = "MapTex1_" + section;
        var source = sources.Read("UI/MapTex/MainField/" + name + ".sbmaptex");
        if (source == null) return null;
        byte[] hash = SHA256.HashData(source.Bytes);
        string path = Path.Combine(cache, section + ".rgba");
        try
        {
            using var reader = new BinaryReader(File.OpenRead(path));
            if (reader.ReadBytes(hash.Length).AsSpan().SequenceEqual(hash))
            {
                int w = reader.ReadInt32(), h = reader.ReadInt32();
                if (w is > 0 and <= 4096 && h is > 0 and <= 4096 && reader.BaseStream.Length - reader.BaseStream.Position == (long)w*h*4)
                    return new() { Name=name, Width=w, Height=h, Pixels=reader.ReadBytes(w*h*4) };
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var textures = new Dictionary<string,VisualModelTexture>();
        new ToolboxBfresDocument(source.Bytes).ReadTextures(textures, []);
        if (!textures.TryGetValue(name, out var texture)) return null;
        try
        {
            Directory.CreateDirectory(cache);
            AtomicFile.Write(path, stream =>
            {
                using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
                writer.Write(hash); writer.Write(texture.Width); writer.Write(texture.Height); writer.Write(texture.Pixels);
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return texture;
    }
}
