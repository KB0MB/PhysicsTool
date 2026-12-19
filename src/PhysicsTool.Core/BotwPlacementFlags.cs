using System.Buffers.Binary;
using System.Text;
using BymlLibrary;
using HKCLTool;
using Revrs;

namespace PhysicsTool.Core;

// Wii U Bootup.pack holds the flag definitions and a separate index of flags written to the save.
internal static class BotwPlacementFlags
{
    internal sealed record Output(string Path, byte[] Bytes);
    internal readonly record struct Flag(int Reset, bool ShopStock = false);
    private const string Game = "GameData/gamedata.ssarc", Save = "GameData/savedataformat.ssarc";
    private static int Hash(string name) => unchecked((int)BotwAampWriter.Crc32(name));
    private static int Id(Byml row) => row.GetMap()["HashValue"].GetInt();
    private static Byml Row(string name, Flag flag, bool definition)
    {
        var map = new Dictionary<string, Byml> { ["DataName"] = new(name), ["HashValue"] = new(Hash(name)) };
        if (definition)
        {
            map["DeleteRev"] = new(-1); map["InitValue"] = new(0); map["ResetType"] = new(flag.Reset);
            map["MinValue"] = flag.ShopStock ? new Byml(0) : new Byml(false);
            map["MaxValue"] = flag.ShopStock ? new Byml(65535) : new Byml(true);
            foreach (string k in new[] { "IsSave", "IsProgramReadable", "IsProgramWritable" }) map[k] = new(true);
            foreach (string k in new[] { "IsEventAssociated", "IsOneTrigger" }) map[k] = new(false);
        }
        return new(map);
    }

    internal static List<Output> Prepare(string content, string[] roots, Dictionary<string, Flag> flags)
    {
        const string pack = "Pack/Bootup.pack", table = "System/Resource/ResourceSizeTable.product.srsizetable";
        byte[] Effective(string file)
        {
            var path = roots.Prepend(content).Select(r => Path.Combine(r, file)).FirstOrDefault(File.Exists);
            return path == null ? throw new FileNotFoundException("Cannot generate save flags without " + file) : File.ReadAllBytes(path);
        }
        byte[] boot = Effective(pack);
        var archive = BotwSarcArchive.Parse(boot);
        var changes = new Dictionary<string, byte[]>();
        var budgets = new Dictionary<string, uint>();
        foreach (string name in new[] { Game, Save })
        {
            var entry = archive.Entries.Single(e => e.Name == name);
            var data = BotwMapDocument.Decode(archive.Read(entry).ToArray());
            byte[]? edited = null;
            if (name == Game)
            {
                foreach (var group in flags.GroupBy(p => p.Value.ShopStock))
                    edited = UpdateTable(edited ?? data, group.ToDictionary(), true, group.Key) ?? edited;
            }
            else edited = UpdateTable(data, flags, false);
            if (edited == null) continue;
            changes[name] = BotwYaz0.Encode(edited);
            budgets[name.Replace(".ssarc", ".sarc")] = checked((uint)((edited.Length + 31L & ~31L) + 0x400 + 16L * BotwSarcArchive.Parse(edited).Entries.Count));
        }
        if (changes.Count == 0) return [];
        var result = new List<Output>();
        var rstb = BotwMapDocument.Decode(Effective(table));
        if (RaiseBudgets(rstb, budgets)) result.Add(new(Path.Combine(content, table), BotwYaz0.Encode(rstb)));
        result.Add(new(Path.Combine(content, pack), Repack(boot, changes)));
        return result;
    }

    private sealed record Chunk(string Name, Byml Root, List<Byml> Rows, ushort Version);
    private static byte[]? UpdateTable(byte[] data, Dictionary<string, Flag> flags, bool definition, bool stock = false)
    {
        string prefix = stock ? "/s32_data_" : "/revival_bool_data_";
        var archive = BotwSarcArchive.Parse(data);
        var wanted = flags.Keys.ToDictionary(Hash);
        var missing = new HashSet<string>(flags.Keys, StringComparer.Ordinal);
        var chunks = new List<Chunk>();
        var otherSaves = new List<Chunk>();
        foreach (var e in archive.Entries)
        {
            var bytes = archive.Read(e).ToArray();
            ushort version = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(2));
            var root = Byml.FromBinary(bytes);
            var map = root.GetMap();
            var rows = definition ? map.Values.Single().GetArray() : map["file_list"].GetArray()[1].GetArray();
            bool target = definition ? e.Name.StartsWith(prefix, StringComparison.Ordinal) :
                map["file_list"].GetArray()[0].GetMap()["file_name"].GetString() == "game_data.sav";
            foreach (var row in rows)
            {
                if (!wanted.TryGetValue(Id(row), out var name)) continue;
                if (!target || row.GetMap()["DataName"].GetString() != name)
                    throw new InvalidDataException("Save flag hash is already used by another record: " + name);
                missing.Remove(name);
            }
            var chunk = new Chunk(e.Name, root, rows, version);
            if (target) chunks.Add(chunk);
            else if (!definition) otherSaves.Add(chunk);
        }
        if (missing.Count == 0) return null;
        if (chunks.Count == 0) throw new InvalidDataException("Missing BotW flag table.");
        static int Index(Chunk c) => int.Parse(c.Name.AsSpan(c.Name.LastIndexOf('_') + 1).ToString().Split('.')[0], System.Globalization.CultureInfo.InvariantCulture);
        chunks.Sort((a,b) => Index(a).CompareTo(Index(b)));
        int capacity = definition ? 4096 : 8192;
        var all = chunks.SelectMany(c => c.Rows).Concat(missing.Select(n => Row(n, flags[n], definition))).OrderBy(Id).ToArray();
        int needed = (all.Length + capacity - 1) / capacity;
        var changes = new Dictionary<string, byte[]>();
        int next = definition ? chunks.Max(Index) + 1 : chunks.Concat(otherSaves).Max(Index) + 1;
        int extra = Math.Max(0, needed - chunks.Count);
        void Count(Byml root) => root.GetMap()["save_info"].GetArray()[0].GetMap()["directory_num"] = new(archive.Entries.Count + extra);
        // Keep signed CRC ordering and the game's per-file limits, including when a new shard is needed.
        for (int i = 0; i < Math.Max(needed, chunks.Count); i++)
        {
            bool fresh = i >= chunks.Count;
            var c = chunks[Math.Min(i, chunks.Count - 1)];
            var rows = all.Skip(i * capacity).Take(capacity).ToList();
            if (!fresh && (definition || extra == 0) && rows.Select(Id).SequenceEqual(c.Rows.Select(Id))) continue;
            if (definition) c.Root.GetMap()[stock ? "s32_data" : "bool_data"] = new(rows);
            else { c.Root.GetMap()["file_list"].GetArray()[1] = new(rows); if (extra > 0) Count(c.Root); }
            var name = fresh ? definition ? $"{prefix}{next++}.bgdata" : $"/saveformat_{next++}.bgsvdata" : c.Name;
            changes[name] = c.Root.ToBinary(Endianness.Big, c.Version);
        }
        if (!definition && extra > 0)
            foreach (var c in otherSaves) { Count(c.Root); changes[c.Name] = c.Root.ToBinary(Endianness.Big, c.Version); }
        return Repack(data, changes);
    }

    internal static bool RaiseBudgets(byte[] data, Dictionary<string, uint> budgets)
        => RaiseBudgets(ref data,budgets,false);

    internal static bool RaiseBudgets(ref byte[] data, Dictionary<string, uint> budgets,bool allowNew)
    {
        if (!data.AsSpan().StartsWith("RSTB"u8)) throw new InvalidDataException("Invalid Wii U resource size table.");
        int count = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(4)), names = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(8));
        if (count < 0 || names < 0 || 12L + 8L * count + 132L * names != data.Length)
            throw new InvalidDataException("Invalid Wii U resource size table length.");
        bool changed = false;
        foreach (var (name, size) in budgets)
        {
            int at = -1;
            for (int i = 0; i < names; i++)
            {
                int p = 12 + count * 8 + i * 132;
                if (Encoding.UTF8.GetString(data, p, 128).TrimEnd('\0') == name) { at = p + 128; break; }
            }
            uint key = unchecked((uint)Hash(name));
            for (int i = 0; at < 0 && i < count; i++)
                if (BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(12 + 8 * i)) == key) at = 16 + 8 * i;
            if (at < 0)
            {
                if (!allowNew) throw new InvalidDataException("Missing Wii U resource size entry: " + name);
                int insert=12;
                while(insert<12+8*count && BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(insert))<key) insert+=8;
                var expanded=new byte[checked(data.Length+8)];
                data.AsSpan(0,insert).CopyTo(expanded);
                data.AsSpan(insert).CopyTo(expanded.AsSpan(insert+8));
                BinaryPrimitives.WriteInt32BigEndian(expanded.AsSpan(4),++count);
                BinaryPrimitives.WriteUInt32BigEndian(expanded.AsSpan(insert),key);
                BinaryPrimitives.WriteUInt32BigEndian(expanded.AsSpan(insert+4),size);
                data=expanded; changed=true; continue;
            }
            if (BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(at)) >= size) continue;
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(at), size); changed = true;
        }
        return changed;
    }

    // Keep stock SARC metadata and payload alignment; new named entries are needed only at shard boundaries.
    internal static byte[] Repack(byte[] data, Dictionary<string, byte[]> changes)
    {
        var arc = BotwSarcArchive.Parse(data);
        if (arc.LittleEndian || !data.AsSpan().StartsWith("SARC"u8)) throw new InvalidDataException("Expected a Wii U SARC.");
        int sfat = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(4));
        int table = sfat + BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(sfat + 4));
        int sfnt = table + 16 * arc.Entries.Count;
        int names = sfnt + BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(sfnt + 4));
        int start = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(12));
        uint multiplier = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(sfat + 8));
        var entries = arc.Entries.ToDictionary(e => e.Name);
        var keys = entries.Keys.Concat(changes.Keys).Distinct().ToArray();
        int extra = keys.Length - entries.Count;
        using var strings = new MemoryStream();
        strings.Write(data.AsSpan(names, start - names));
        var nodes = new List<(string Name, uint Hash, uint Attr, int Alignment)>();
        static int MinimumAlignment(string key) => key.EndsWith(".hkrb",StringComparison.OrdinalIgnoreCase) ? 16 : 4;
        foreach (var (e, i) in arc.Entries.Select((e,i) => (e,i)))
        {
            int p = table + i * 16;
            nodes.Add((e.Name, BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(p)), BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(p+4)),
                Math.Clamp(e.Offset & -e.Offset, MinimumAlignment(e.Name), 0x10000)));
        }
        foreach (var key in keys.Where(k => !entries.ContainsKey(k)))
        {
            while (strings.Position % 4 != 0) strings.WriteByte(0);
            uint index = checked((uint)strings.Position / 4);
            var bytes = Encoding.UTF8.GetBytes(key);
            nodes.Add((key, bytes.Aggregate(0u, (h,b) => unchecked(h * multiplier + b)), 0x1000000u | index, MinimumAlignment(key)));
            strings.Write(bytes); strings.WriteByte(0);
        }
        while (strings.Position % 4 != 0) strings.WriteByte(0);
        int payload = checked(names + extra * 16 + (int)strings.Length);
        using var output = new MemoryStream();
        output.Write(data, 0, table);
        output.Position += nodes.Count * 16;
        output.Write(data, sfnt, names - sfnt);
        output.Write(strings.ToArray());
        foreach (var (node,i) in nodes.OrderBy(n => n.Hash).Select((n,i) => (n,i)))
        {
            output.Position = (output.Position + node.Alignment - 1) & -(long)node.Alignment;
            int from = checked((int)output.Position - payload);
            if (changes.TryGetValue(node.Name, out var edit)) output.Write(edit);
            else output.Write(arc.Read(entries[node.Name]).Span);
            int end = checked((int)output.Position - payload);
            var row = output.GetBuffer().AsSpan(table + i * 16, 16);
            BinaryPrimitives.WriteUInt32BigEndian(row, node.Hash); BinaryPrimitives.WriteUInt32BigEndian(row[4..], node.Attr);
            BinaryPrimitives.WriteInt32BigEndian(row[8..], from); BinaryPrimitives.WriteInt32BigEndian(row[12..], end);
        }
        var result = output.ToArray();
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(sfat + 6), checked((ushort)nodes.Count));
        BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(8), result.Length);
        BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(12), payload);
        return result;
    }
}
