using System.Numerics;
using System.Buffers.Binary;
using System.Security.Cryptography;
using BymlLibrary;
using HKCLTool;
using PhysicsTool.Core;

internal static class BotwPlacementFlagChecks
{
    internal static void Run(string dump, string seed)
    {
        string mod = Directory.CreateTempSubdirectory("PhysicsTool-placement-flags-").FullName;
        void Check(bool ok, string msg) { if (!ok) throw new Exception(msg); }
        File.WriteAllText(Path.Combine(mod,"rules.txt"), "[Definition]");
        const string pack = "content/Pack/Bootup.pack", size = "content/System/Resource/ResourceSizeTable.product.srsizetable";
        foreach (string path in new[] { pack, size })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(mod,path))!);
            File.Copy(Path.Combine(seed,path),Path.Combine(mod,path));
        }
        byte[] Digest() => SHA256.HashData(File.ReadAllBytes(Path.Combine(mod,pack)));
        var original = Digest();
        var sources = new BotwMapSources(BotwMapSources.FindRoots(dump));
        var doc = new BotwMapDocument("G-2",[sources.Section("G-2","Dynamic")!]);
        doc.Add("Obj_TreeBroadleaf_A_L","Dynamic",Vector3.Zero);
        doc.Add("TBox_Field_Iron","Dynamic",Vector3.Zero);
        doc.Undo();
        doc.ExportCemuMainField(mod,dump);
        Check(original.SequenceEqual(Digest()),"Scenery or undone chest wrote flags");
        doc.Redo();
        var chest = doc.Actors.Last();
        var enemy = doc.Add("Enemy_Bokoblin_Junior","Dynamic",Vector3.Zero);
        doc.SetEnemyRevival(enemy.Name,1);
        doc.ExportCemuMainField(mod,dump);
        var first = Digest();
        Check(!original.SequenceEqual(first),"Missing flags");
        doc.ExportCemuMainField(mod,dump);
        Check(first.SequenceEqual(Digest()),"Second export changed identical flags");
        byte[] Read(BotwSarcArchive sarc,string name) => sarc.Read(sarc.Entries.Single(e=>e.Name==name)).ToArray();
        var boot = BotwSarcArchive.Open(Path.Combine(mod,pack));
        foreach (var (name,game) in new[]{("GameData/gamedata.ssarc",true),("GameData/savedataformat.ssarc",false)})
        {
            var inner = BotwSarcArchive.Parse(Read(boot,name));
            var found = new List<(string Name,int Reset)>();
            foreach (var e in inner.Entries)
            {
                if (game && !e.Name.StartsWith("/revival_bool_data_")) continue;
                var root = Byml.FromBinary(inner.Read(e).ToArray()).GetMap();
                var rows = game ? root["bool_data"].GetArray() : root["file_list"].GetArray()[1].GetArray();
                foreach(var row in rows.Select(v=>v.GetMap()))
                    if (row["DataName"].GetString() is {} n && (n == $"MainField_{chest.Name}_{chest.Hash}" || n == $"MainField_{enemy.Name}_{enemy.Hash}"))
                    {
                        Check(row["HashValue"].GetInt()==unchecked((int)BotwAampWriter.Crc32(n)), "Wrong flag CRC");
                        found.Add((n,game ? row["ResetType"].GetInt() : -1));
                    }
            }
            Check(found.Count==2 && found.Select(v=>v.Name).Distinct().Count()==2 &&
                (!game || found.Single(v=>v.Name.Contains("TBox_")).Reset==0 && found.Single(v=>v.Name.Contains("Enemy_")).Reset==1),"Incorrect flags or reset policy");
        }
        var staticI7 = sources.Section("I-7", "Static")!;
        var shop = new BotwMapDocument("I-7", [staticI7]);
        shop.ExportCemuMainField(mod, dump);
        Check(first.SequenceEqual(Digest()), "Unedited vanilla shop generated flags");
        var mannequin = shop.Actors.First(a => a.Name == "Mannequin_001_Upper");
        int copy = shop.Duplicate([mannequin.Index]).Single();
        const string armor = "Armor_PhysicsToolCheck_Upper";
        shop.SetProperties(copy, new Dictionary<string,string> { ["!Parameters/EquipArmorName1"] = armor });
        var display = shop.Actors[copy];
        // Simulate reopening a mod that already saved its placement but not its flags.
        var reopened = new BotwMapDocument("I-7", [staticI7 with { Bytes = shop.Serialize(staticI7) }]);
        var sizePath = Path.Combine(mod, size);
        byte[] table = BotwMapDocument.Decode(File.ReadAllBytes(sizePath));
        int BudgetOffset(string name)
        {
            uint hash = BotwAampWriter.Crc32(name);
            int count = BinaryPrimitives.ReadInt32BigEndian(table.AsSpan(4));
            for (int i = 0; i < count; i++)
                if (BinaryPrimitives.ReadUInt32BigEndian(table.AsSpan(12 + 8 * i)) == hash) return 16 + 8 * i;
            throw new Exception("Missing test budget " + name);
        }
        const string mapKey = "Map/MainField/I-7/I-7_Static.mubin";
        int dlcBudget = BudgetOffset("Aoc/0010/" + mapKey), baseBudget = BudgetOffset(mapKey);
        BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(dlcBudget), 1);
        BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(baseBudget), 1000000);
        File.WriteAllBytes(sizePath, BotwYaz0.Encode(table));
        reopened.ExportCemuMainField(mod, dump);
        var savedTable = File.ReadAllBytes(sizePath);
        table = BotwMapDocument.Decode(savedTable);
        var savedLayer = File.ReadAllBytes(Path.Combine(mod, "aoc/0010", staticI7.Relative));
        uint expectedSize = (uint)((BotwMapDocument.Decode(savedLayer).Length + 31 & ~31) + 0x104);
        Check(BinaryPrimitives.ReadUInt32BigEndian(table.AsSpan(dlcBudget)) == expectedSize &&
            BinaryPrimitives.ReadUInt32BigEndian(table.AsSpan(baseBudget)) == 1000000, "Wrong I-7 budget or lowered existing mod allocation");
        var repaired = Digest();
        var placement = $"MainField_{display.Name}_{display.Hash}";
        var stock = $"Npc_HatenoVillage019_{armor}";
        boot = BotwSarcArchive.Open(Path.Combine(mod,pack));
        foreach (var (name,game) in new[]{("GameData/gamedata.ssarc",true),("GameData/savedataformat.ssarc",false)})
        {
            var inner = BotwSarcArchive.Parse(Read(boot,name));
            var seen = new List<string>();
            foreach (var e in inner.Entries)
            {
                var root = Byml.FromBinary(inner.Read(e).ToArray()).GetMap();
                var rows = game ? root.Values.Single().GetArray() : root["file_list"].GetArray()[1].GetArray();
                foreach (var row in rows.Select(r => r.GetMap()))
                {
                    string n = row["DataName"].GetString();
                    if (n != placement && n != stock) continue;
                    seen.Add(n);
                    if (!game) continue;
                    Check(row["ResetType"].GetInt() == 3 && row["IsSave"].GetBool(), "Wrong shop reset/save policy");
                    Check(n == stock ? e.Name.StartsWith("/s32_data_") && row["MinValue"].GetInt() == 0 && row["MaxValue"].GetInt() == 65535
                        : e.Name.StartsWith("/revival_bool_data_") && row["MaxValue"].GetBool(), "Wrong shop flag type or range");
                }
            }
            Check(seen.Count == 2 && seen.Contains(stock) && seen.Contains(placement), "Missing or duplicate shop flag");
        }
        reopened.ExportCemuMainField(mod,dump);
        Check(repaired.SequenceEqual(Digest()), "Repeated mannequin export changed Bootup.pack");
        Check(savedTable.SequenceEqual(File.ReadAllBytes(sizePath)), "Repeated export changed the RSTB");
        Console.WriteLine("PASS: chest, enemy, reopened I-7 mannequin and shop stock, vanilla no-op and repeat saves. Test overlay: "+mod);
    }
}
