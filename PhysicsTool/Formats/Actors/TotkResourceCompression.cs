using System.Buffers.Binary;
using ZstdSharp;

namespace HKCLTool;

internal enum ResourceCompressionGame { Totk, Oot }

internal sealed class TotkResourceCompression(ResourceCompressionGame? game = ResourceCompressionGame.Totk)
{
    private sealed record BuiltInDictionary(ResourceCompressionGame Game, byte[] Bytes);
    private static readonly Lazy<IReadOnlyDictionary<uint, BuiltInDictionary[]>> BuiltIns = new(LoadBuiltIns);
    private readonly Dictionary<uint, byte[]> _dictionaries = new();
    private readonly HashSet<string> _loaded = new(StringComparer.OrdinalIgnoreCase);

    public byte[] Decode(byte[] bytes, IEnumerable<string> roots)
    {
        if (bytes.Length < 4 || BinaryPrimitives.ReadUInt32LittleEndian(bytes) != 0xfd2fb528) return bytes;
        if (bytes.Length < 6) throw new InvalidDataException("Truncated Zstandard resource.");
        var offset = (bytes[4] & 0x20) != 0 ? 5 : 6;
        var size = (bytes[4] & 3) switch { 0 => 0, 1 => 1, 2 => 2, _ => 4 };
        if (bytes.Length < offset + size) throw new InvalidDataException("Truncated Zstandard dictionary ID.");
        uint id = size switch { 0 => 0, 1 => bytes[offset], 2 => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset)), _ => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset)) };
        if (id == 0)
        {
            try { using var decoder = new Decompressor(); return decoder.Unwrap(bytes).ToArray(); }
            catch (ZstdException ex) { throw new InvalidDataException("Could not decompress the Zstandard resource.", ex); }
        }

        byte[]? decoded = null;
        bool ambiguous = false;
        ZstdException? failure = null;
        foreach (var dictionary in BuiltIns.Value.GetValueOrDefault(id) ?? [])
        {
            if (game.HasValue && dictionary.Game != game.Value) continue;
            try
            {
                using var decoder = new Decompressor();
                decoder.LoadDictionary(dictionary.Bytes);
                var result = decoder.Unwrap(bytes).ToArray();
                if (decoded != null && !decoded.AsSpan().SequenceEqual(result)) ambiguous = true;
                decoded ??= result;
            }
            catch (ZstdException ex) { failure = ex; }
        }
        if (decoded != null && !ambiguous) return decoded;

        // A supplied dictionary can support another game revision or disambiguate
        // checksum-free frames. Never select differing output merely by shared ID.
        foreach (var root in roots)
        {
            var path = Path.Combine(root, "Pack", "ZsDic.pack.zs");
            if (_dictionaries.ContainsKey(id)) break;
            if (!File.Exists(path) || !_loaded.Add(path)) continue;
            using var dictionaryDecoder = new Decompressor();
            var archive = BotwSarcArchive.Parse(dictionaryDecoder.Unwrap(File.ReadAllBytes(path)).ToArray());
            foreach (var entry in archive.Entries)
            {
                var data = archive.Read(entry).ToArray();
                if (data.Length >= 8 && BinaryPrimitives.ReadUInt32LittleEndian(data) == 0xec30a437)
                    _dictionaries.TryAdd(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4)), data);
            }
        }
        if (_dictionaries.TryGetValue(id, out var external))
        {
            try
            {
                using var decoder = new Decompressor();
                decoder.LoadDictionary(external);
                return decoder.Unwrap(bytes).ToArray();
            }
            catch (ZstdException ex) { failure = ex; }
        }
        if (ambiguous) throw new InvalidDataException("This resource has an ambiguous compression dictionary. Open it through its game's actor browser.");
        if (failure != null) throw new InvalidDataException("Could not decompress the resource with the built-in dictionaries. The file may be damaged or use a different dictionary revision.", failure);
        throw new InvalidDataException($"Unsupported Zstandard compression dictionary {id}. The built-in TotK and OoT dictionaries do not contain this ID.");
    }

    private static IReadOnlyDictionary<uint, BuiltInDictionary[]> LoadBuiltIns()
    {
        const string prefix = "PhysicsTool.CompressionDictionaries.";
        var result = new Dictionary<uint, List<BuiltInDictionary>>();
        var assembly = typeof(TotkResourceCompression).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)))
        {
            var gameName = name[prefix.Length..].Split('.')[0];
            if (!Enum.TryParse<ResourceCompressionGame>(gameName, true, out var resourceGame))
                throw new InvalidDataException("Invalid built-in compression dictionary game: " + gameName);
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var memory = new MemoryStream(); stream.CopyTo(memory);
            var data = memory.ToArray();
            if (data.Length < 8 || BinaryPrimitives.ReadUInt32LittleEndian(data) != 0xec30a437)
                throw new InvalidDataException("Invalid built-in compression dictionary: " + name);
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4));
            if (!result.TryGetValue(id, out var dictionaries)) result[id] = dictionaries = [];
            if (id == 0 || dictionaries.Any(d => d.Game == resourceGame))
                throw new InvalidDataException("Duplicate or invalid built-in dictionary ID: " + name);
            dictionaries.Add(new(resourceGame, data));
        }
        if (result.Values.Sum(d => d.Count) != 7)
            throw new InvalidDataException("The application's built-in compression dictionaries are incomplete. Reinstall PhysicsTool.");
        return result.ToDictionary(p => p.Key, p => p.Value.ToArray());
    }

    public static IEnumerable<string> Roots(string path)
    {
        for (var folder = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(path))!); folder != null; folder = folder.Parent)
        {
            yield return folder.FullName;
            if (Directory.Exists(Path.Combine(folder.FullName, "romfs"))) yield return Path.Combine(folder.FullName, "romfs");
        }
    }
}
