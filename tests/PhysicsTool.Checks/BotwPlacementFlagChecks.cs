using System.Numerics;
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
        Console.WriteLine("PASS: new chest and enemy, ignored scenery and undo, both flag tables and repeat exports. Test overlay: "+mod);
    }
}
