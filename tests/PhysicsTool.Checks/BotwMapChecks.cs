using System.Diagnostics;
using System.Buffers.Binary;
using System.Numerics;
using BymlLibrary;
using HKCLTool;
using PhysicsTool.Core;
using Revrs;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PhysicsTool.Desktop;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;

internal static class BotwMapChecks
{
    private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static Byml Map(params (string Key, Byml Value)[] items) => new(items.ToDictionary(p => p.Key, p => p.Value));
    private static Byml Array(params Byml[] items) => new(items.ToList());
    private const string Rstb = "System/Resource/ResourceSizeTable.product.srsizetable";
    private static void SeedMapBudget(string root, string layer, string? prefix = null)
    {
        var rel = Path.ChangeExtension(layer, ".mubin").Replace('\\','/');
        var keys = (prefix == null ? new[] { rel, "Aoc/0010/" + rel } : [prefix + rel]).Select(BotwAampWriter.Crc32).Order().ToArray();
        var data = new byte[12 + 8 * keys.Length];
        "RSTB"u8.CopyTo(data);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(4), (uint)keys.Length);
        for (int i = 0; i < keys.Length; i++) BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(12 + i * 8), keys[i]);
        var path = Path.Combine(root, Rstb);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, BotwYaz0.Encode(data));
    }
    private static void CheckShrineBudgets(string output)
    {
        foreach (var (section, layer, dlc) in new[] { ("Dungeon000","Static",false), ("Dungeon120","Dynamic",true), ("FinalTrial","Static",true), (BotwMapSources.Ruta,"Static",false), (BotwMapSources.Medoh,"Dynamic",false), (BotwMapSources.Rudania,"Static",false), (BotwMapSources.Naboris,"Dynamic",false) })
        {
            string dir = Path.Combine(output, "shrine-rstb-" + Guid.NewGuid()), dump = Path.Combine(dir,"dump"), mod = Path.Combine(dir,"mod");
            Directory.CreateDirectory(Path.Combine(dump,"Map/MainField"));
            Directory.CreateDirectory(mod);
            File.WriteAllText(Path.Combine(mod,"rules.txt"), "");
            string rel = BotwMapSources.PlacementPath(section,layer), vanillaPath = Path.Combine(dump,rel);
            Directory.CreateDirectory(Path.GetDirectoryName(vanillaPath)!);
            var initial = BotwYaz0.Encode(Map(("Objs",Array())).ToBinary(Endianness.Big,2));
            File.WriteAllBytes(vanillaPath, initial);
            SeedMapBudget(dump, rel, dlc ? "Aoc/0010/" : "");
            var retailTable = File.ReadAllBytes(Path.Combine(dump,Rstb));
            string target = Path.Combine(mod,dlc ? "aoc/0010" : "content",rel), table = Path.Combine(mod,"content",Rstb);
            uint Budget() => BinaryPrimitives.ReadUInt32BigEndian(BotwMapDocument.Decode(File.ReadAllBytes(table)).AsSpan(16));
            uint Required() => (uint)((BotwMapDocument.Decode(File.ReadAllBytes(target)).Length + 31 & ~31) + 0x104);
            var sources = new BotwMapSources([dump]);
            var doc = new BotwMapDocument(section, [sources.Section(section,layer)!]);
            doc.Add("LinkTagAnd",layer,Vector3.Zero);
            doc.ExportCemuShrine(mod,dump);
            uint first = Budget();
            Require(first == Required(), section + " 3D budget mismatch");
            var active = new BotwMapSources(BotwMapSources.ModRoots(mod).Append(dump)).Section(section,layer)!;
            var yaml = "Objs: []\nRails: []\nTestString: " + new string('z',1024);
            var larger = BotwSectionYaml.Save(dump,mod,section,layer,active,yaml);
            Require(Path.GetFullPath(target) == larger.Path && Budget() == Required() && Budget() > first, section + " YAML budget mismatch");
            var before = File.ReadAllBytes(table);
            BotwSectionYaml.Save(dump,mod,section,layer,larger,"Objs: []");
            Require(before.SequenceEqual(File.ReadAllBytes(table)), section + " lowered an existing allocation");
            Require(initial.SequenceEqual(File.ReadAllBytes(vanillaPath)) && retailTable.SequenceEqual(File.ReadAllBytes(Path.Combine(dump,Rstb))), "Wrote into shrine dump");
        }
        Console.WriteLine("PASS: base shrine, DLC shrine, Vah Ruta, Vah Medoh, Vah Rudania, Vah Naboris and Final Trial RSTB for 3D and YAML saves.");
    }
    private static void CheckLoosePack(string output)
    {
        string test = Path.Combine(output, "loose-pack-" + Guid.NewGuid());
        string dump = Path.Combine(test, "retail"), mod = Path.Combine(test, "mod");
        string dlc = Path.Combine(mod, "aoc", "0010");
        const string name = "Map/MainField/B-2/B-2_Static.smubin";
        string target = Path.Combine(dlc, "Pack/AocMainField.pack");
        string retail = Path.Combine(dump, "Pack/AocMainField.pack");
        Directory.CreateDirectory(Path.Combine(dump, "Map/MainField"));
        Directory.CreateDirectory(Path.GetDirectoryName(retail)!);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(dlc, name))!);
        File.WriteAllText(Path.Combine(mod, "rules.txt"), "");
        byte[] original = Convert.FromHexString("534152430014FEFF0000005d0000005c0100000053464154000C0001000000650000000001000000000000000000000153464E54000800004d61702f4d61696e4669656c642f422d322f422d325f5374617469632e736d7562696e0051");
        File.WriteAllBytes(retail, original);
        var missing = BotwMapSources.InspectLoosePack(dump, mod);
        Require(!File.Exists(target), "Inspection wrote a pack");
        var placement = new BotwMapSource(name, "fixture", null, Map(("Objs",Array())).ToBinary(Endianness.Big,2));
        SeedMapBudget(dump, name);
        new BotwMapDocument("B-2",[placement]).ExportCemuMainField(mod,dump);
        var empty = BotwMapSources.InspectLoosePack(dump, mod);
        Require(empty.Ready && new FileInfo(target).Length == 0, "Missing pack was not prepared");
        BotwMapSources.PrepareLoosePack(dump, mod, empty);
        File.WriteAllBytes(target, original);
        var stock = BotwMapSources.InspectLoosePack(dump, mod);
        byte[] custom = (byte[])original.Clone(); custom[^1]++;
        File.WriteAllBytes(target, custom);
        bool refused = false;
        try { BotwMapSources.PrepareLoosePack(dump, mod, stock); } catch (InvalidOperationException) { refused = true; }
        Require(refused && File.ReadAllBytes(target).SequenceEqual(custom), "Packed-only edit lost");
        File.WriteAllBytes(Path.Combine(dlc, name), [custom[^1]]);
        BotwMapSources.PrepareLoosePack(dump, mod, BotwMapSources.InspectLoosePack(dump, mod));
        Require(new FileInfo(target).Length == 0 && File.ReadAllBytes(Directory.GetFiles(Path.GetDirectoryName(target)!, "*.bak").Single()).SequenceEqual(custom), "Original mod pack not backed up");
        File.WriteAllBytes(target, [1, 2]);
        var invalid = BotwMapSources.InspectLoosePack(dump, mod);
        Require(invalid.Message.Contains("unreadable"), "Invalid pack was not flagged");
        BotwMapSources.PrepareLoosePack(dump, mod, invalid);
        Require(new FileInfo(target).Length == 0 && File.ReadAllBytes(retail).SequenceEqual(original), "Repair altered retail or did not empty mod pack");
        Directory.CreateDirectory(Path.Combine(dump, "aoc/0010/Map/MainField"));
        File.WriteAllText(Path.Combine(dump, "rules.txt"), "");
        refused = false;
        try { BotwMapSources.InspectLoosePack(dump, dump); } catch (InvalidOperationException) { refused = true; }
        Require(refused, "Vanilla target accepted");
        var loose = Path.Combine(dlc,name);
        var second = Path.Combine(Path.GetDirectoryName(loose)!,"B-2_Dynamic.smubin");
        var keep = Path.Combine(Path.GetDirectoryName(loose)!,"other.bin");
        File.WriteAllBytes(second,[4]); File.WriteAllBytes(keep,[5]);
        var planned = BotwMapSources.InspectSectionRemoval(dump,mod,"B-2");
        Require(planned.Length==2,"Deletion did not select exactly both loose placements");
        File.WriteAllBytes(second,[6]);
        try { BotwMapSources.RemoveSection(dump,mod,"B-2",planned,test); throw new Exception("A stale delete was accepted"); } catch(IOException) {}
        var backup = BotwMapSources.RemoveSection(dump,mod,"B-2",BotwMapSources.InspectSectionRemoval(dump,mod,"B-2"),Path.Combine(test,"backups"));
        Require(!File.Exists(loose) && !File.Exists(second) && File.Exists(keep) && File.Exists(target) &&
            File.Exists(Path.Combine(backup,Path.GetRelativePath(mod,loose))) && File.ReadAllBytes(retail).SequenceEqual(original),"Deletion scope or backup failed");
        string retailOverlay = Path.Combine(dump,"aoc","0010");
        string retailPlacement = Path.Combine(retailOverlay,name);
        Directory.CreateDirectory(Path.GetDirectoryName(retailPlacement)!); File.WriteAllBytes(retailPlacement,[7]);
        try {
            BotwMapSources.InspectSectionRemoval(dump,retailOverlay,"B-2");
            throw new Exception("Retail placements accepted for deletion");
        } catch(InvalidOperationException) {}
    }

    internal static void ReportPlacementSources(string dump, string section, string? mod)
    {
        var retail = new BotwMapSources(BotwMapSources.FindRoots(dump));
        var sources = mod == null ? retail : new BotwMapSources(new BotwMapSources(BotwMapSources.ModRoots(mod)), retail);
        foreach (string layer in new[] { "Static", "Dynamic" })
        {
            var src = sources.Section(section, layer);
            if (src == null) { Console.WriteLine($"{section} {layer}: absent"); continue; }
            var doc = new BotwMapDocument(section, [src]);
            Console.WriteLine($"{section} {layer}: {doc.Actors.Count} actors from {src.Path}{(src.Entry == null ? "" : ":" + src.Entry)}");
        }
    }

    private static void CheckFieldPlacementSources(string output)
    {
        string test = Path.Combine(output, "placement-sources-" + Guid.NewGuid());
        string dump = Path.Combine(test, "dump"), mod = Path.Combine(test, "mod");
        string s = BotwMapSources.PlacementPath("B-6", "Static"), d = BotwMapSources.PlacementPath("B-6", "Dynamic");
        byte[] seed = Convert.FromHexString("534152430014FEFF0000005d0000005c0100000053464154000C0001000000650000000001000000000000000000000153464E54000800004d61702f4d61696e4669656c642f422d322f422d325f5374617469632e736d7562696e0051");
        byte[] Layer(string label) => Map(("Objs", Array()), ("Label", new Byml(label))).ToBinary(Endianness.Big, 2);
        void Put(string root, string path, byte[] data)
        {
            string file = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, data);
        }
        var baseMap = Layer("base"); var dlcMap = Layer("DLC"); var changed = Layer("mod");
        const string title = "Pack/TitleBG.pack", aoc = "Pack/AocMainField.pack";
        Put(dump, title, BotwPlacementFlags.Repack(seed, new() { [s] = baseMap, [d] = baseMap }));
        Put(dump, aoc, BotwPlacementFlags.Repack(seed, new() { [s] = dlcMap }));
        Put(dump, s, baseMap);
        Put(mod, aoc, []);
        Put(mod, title, BotwPlacementFlags.Repack(seed, new() { [s] = BotwYaz0.Encode(baseMap), [d] = baseMap }));
        BotwMapSources Effective() => BotwMapSources.WithOverlay([mod], [dump]);
        bool Highlighted() => new BotwMapSources([mod]).PlacementsDiffer("B-6", new BotwMapSources([dump]));
        var src = Effective().Section("B-6", "Static")!;
        Require(src.Bytes.SequenceEqual(dlcMap) && !Highlighted(), "Unedited packed base map displaced DLC or marked B-6 as modified");
        Require(Effective().Section("B-6", "Dynamic")!.Bytes.SequenceEqual(baseMap), "Missing DLC layer did not fall back to retail TitleBG");
        Put(mod, d, changed);
        Require(Effective().Section("B-6", "Dynamic")!.Bytes.SequenceEqual(changed) &&
            Effective().Section("B-6", "Static")!.Bytes.SequenceEqual(dlcMap) && Highlighted(), "One overridden layer masked its DLC sibling");
        var saved = BotwSectionYaml.Save(dump, mod, "B-6", "Static", src, "Objs: []\nLabel: edited");
        Require(Effective().Section("B-6", "Static")!.Bytes.SequenceEqual(saved.Bytes), "YAML save did not create an effective override");
        File.Delete(saved.Path);
        Put(mod, title, BotwPlacementFlags.Repack(seed, new() { [s] = changed }));
        Require(Effective().Section("B-6", "Static")!.Bytes.SequenceEqual(changed), "Genuine packed mod placement was ignored");
        Put(mod, s, baseMap);
        Require(Effective().Section("B-6", "Static")!.Bytes.SequenceEqual(baseMap), "Explicit loose override did not win");
        string merged = Path.Combine(test, "combined");
        Put(Path.Combine(merged, "content"), s, baseMap);
        Put(Path.Combine(merged, "aoc", "0010"), aoc, BotwPlacementFlags.Repack(seed, new() { [s] = dlcMap }));
        Require(new BotwMapSources(BotwMapSources.FindRoots(merged)).Section("B-6", "Static")!.Bytes.SequenceEqual(dlcMap),
            "Combined Wii U dump skipped its sibling DLC folder");
        Console.WriteLine("PASS: DLC, base fallback, empty/repacked mod archives, genuine packed and per-layer loose overrides, YAML save.");
    }

    internal static void Run(string output)
    {
        byte[] west=[32,24,120,0], east=[32,24,179,0];
        var left=BotwMapTerrain.PadMaterialGrid((x,z)=>z==0 && x==1?east:x==0 && z==0?west:null);
        var right=BotwMapTerrain.PadMaterialGrid((x,z)=>z==0 && x==-1?west:x==0 && z==0?east:null);
        Require(left.AsSpan((128*258+256)*4,8).SequenceEqual(right.AsSpan(128*258*4,8)) &&
            BotwMapTerrain.MaterialUv(0)*257==.5f && BotwMapTerrain.MaterialUv(1)*257==256.5f,"Neighboring MATE edges do not filter the same pair");
        CheckLoosePack(output);
        CheckFieldPlacementSources(output);
        CheckShrineBudgets(output);
        BotwPickingChecks.Run();
        BotwMapNativeEditChecks.Run(output);
        Require(BotwMapAssets.TextureFiles("Zora", ["Zora.Tex.sbfres", "Zora.Tex1.sbfres", "Zora.Tex1.1.sbfres", "Zora.Tex1.2.sbfres", "Zora.Tex1.0.sbfres", "Zora.Tex1.bad.sbfres", "Other.Tex1.1.sbfres", "Zora.Tex1..sbfres"])
            .SequenceEqual(new[] { "Zora.Tex.sbfres", "Zora.Tex1.1.sbfres", "Zora.Tex1.2.sbfres", "Zora.Tex1.sbfres" }), "Split texture archive discovery failed");
        Directory.CreateDirectory(output);
        Require(BotwMapSources.Sections.Count() == 80 && BotwMapSources.Center("A-1") == new Vector3(-4500,300,-3500) && BotwMapSources.Center("J-8") == new Vector3(4500,300,3500), "Section grid differs from Ice Spear");
        foreach (var endian in new[] { Endianness.Big, Endianness.Little })
        foreach (bool compressed in new[] { false, true })
        {
            var root = Map(("Objs", Array(Map(("HashId", new Byml(123u)), ("UnitConfigName", new Byml("TestActor")),
                ("Translate", Array(new(1f),new(2f),new(3f))), ("Rotate", new(.3f)), ("Scale", new(2f)),
                ("LinksToObj", Array(Map(("DestUnitHashId",new(456u)),("DefinitionName",new("BasicSig"))))),
                ("!Parameters", Map(("Test",new("unchanged"))))))), ("Rails", Array(Map(("HashId",new(88u))))), ("Unknown",new(9)));
            var binary = root.ToBinary(endian, 2);
            var original = compressed ? BotwYaz0.Encode(binary) : binary;
            var pristine = original.ToArray();
            var source = new BotwMapSource("Map/MainField/D-5/D-5_Dynamic.smubin", Path.Combine(output,"source-"+endian+".smubin"),null,original);
            var doc = new BotwMapDocument("D-5", [source]);
            Require(original.SequenceEqual(pristine), "Parsing mutated original map bytes");
            Require(doc.Serialize(source).SequenceEqual(original), "Unedited source not preserved byte-for-byte");
            var actor = doc.Actors.Single();
            Require(actor.Properties.Any(p=>p.Path=="!Parameters/Test" && p.Editable),"Actor parameters not exposed");
            doc.SetProperties(0,new Dictionary<string,string>{{"!Parameters/Test","Weapon_Sword_070"}}, "Replacement");
            var changed=new BotwMapDocument("D-5",[source with {Bytes=doc.Serialize(source)}]);
            Require(changed.Actors[0].Name == "Replacement" && changed.Actors[0].Hash == actor.Hash && changed.Links.SequenceEqual(doc.Links), "Rename lost name, hash or links");
            Require(changed.Actors[0].Properties.Single(p=>p.Path=="!Parameters/Test").Value=="Weapon_Sword_070","Chest-style actor reference did not round trip");
            bool rejected=false;try{doc.SetProperties(0,new Dictionary<string,string>{{"LinksToObj/0/DestUnitHashId","999"}});}catch(ArgumentException){rejected=true;}
            Require(rejected,"Read-only link identifier was editable");
            doc.Undo();Require(!doc.Dirty,"Property undo did not restore original state");doc.Redo();Require(doc.Dirty,"Property redo missing");doc.Undo();
            Require(doc.Links.SequenceEqual(new[]{(123u,456u)}), "Actor links were not loaded");
            var visibility = new BotwMapVisibility();
            Require(visibility.Actors && visibility.Terrain && !visibility.Far && !visibility.Invisible && !visibility.Links && !visibility.MapModel, "Ice Spear visibility defaults changed");
            Require(visibility.ActorVisible(actor,true) && !visibility.ActorVisible(actor,false), "Actor visibility classification failed");
            Require(!visibility.ActorVisible(actor with { Name = "TestActor_Far" },true), "Far actors visible by default");
            var pole = actor with { Name = "TwnObj_HyruleCastleAncientPole_A_01" };
            var past = actor with { Name = BotwMapVisibility.PastPole, Index = 1,
                Transform = actor.Transform with { Position = actor.Transform.Position + new Vector3(.0003f,0,0), Rotation = Vector3.UnitY } };
            visibility.ResolveCastlePoles([pole,past], _ => true, null);
            Require(visibility.ActorVisible(pole,true) && !visibility.ActorVisible(past,true), "Castle pillar variants overlap");
            visibility.ResolveCastlePoles([pole,past], _ => true, past.Index);
            Require(!visibility.ActorVisible(pole,true) && visibility.ActorVisible(past,true), "Cannot inspect the past pillar");
            visibility.ResolveCastlePoles([pole,past], a => a != pole, null);
            Require(visibility.ActorVisible(past,true), "Missing present model hid the only available pillar");
            var movedPast = past with { Transform = past.Transform with { Position = past.Transform.Position + Vector3.UnitX } };
            visibility.ResolveCastlePoles([pole,movedPast], _ => true, null);
            Require(visibility.ActorVisible(pole,true) && visibility.ActorVisible(movedPast,true), "Moved pillar remained hidden");
            var markers = new VisualModelData { BoundsMinimum = new(float.MaxValue), BoundsMaximum = new(float.MinValue) };
            BotwMapMarker.Add(markers, actor);
            var marker = markers.Meshes.Single();
            Require(marker.Vertices.Length == 24 * 8 && marker.Indices.Length == 36, "Marker is not a six-face cube");
            Require(!visibility.MeshVisible(marker, doc.Actors), "Invisible marker shown by default");
            visibility.Invisible = true; visibility.Actors = false;
            Require(visibility.MeshVisible(marker, doc.Actors), "Marker incorrectly depends on visible actors toggle");
            var picker = new ShrineModelPicking(markers);
            Require(picker.Pick(actor.Transform.Position + new Vector3(0,0,10), -Vector3.UnitZ, new HashSet<int>()) == actor.Index, "Box surface picking failed");
            Require(picker.Pick(actor.Transform.Position + new Vector3(0,0,10), -Vector3.UnitZ, new HashSet<int>{0}) == null, "Hidden marker still pickable");
            var moved = BotwMapAssets.Preview(markers, [actor.Index], Matrix4x4.CreateTranslation(3,4,5));
            Require(Math.Abs(moved.Meshes[0].Vertices[0] - marker.Vertices[0] - 3) < .0001f && BotwMapMarker.IsMarker(moved.Meshes[0]), "Marker transform preview failed");
            var areas = new VisualModelData(); BotwMapMarker.Add(areas, actor with { Name = "Area" });
            Require(Math.Abs((areas.Meshes[0].Vertices[0] - actor.Transform.Position.X) / (marker.Vertices[0] - actor.Transform.Position.X) - 2) < .001f, "Area marker size differs from Ice Spear");
            Require(actor.Transform.Rotation == new Vector3(0,.3f,0) && actor.Transform.Scale == new Vector3(2), "Scalar rotation/scale lost");
            doc.SetTransform(0,actor.Transform with { Position = new(4,5,6) });
            var saved = doc.Serialize(source); var decoded = BotwMapDocument.Decode(saved);
            Require(original.SequenceEqual(pristine), "Serialization mutated original map bytes");
            Require(saved.AsSpan().StartsWith("Yaz0"u8) == compressed, "Compression changed");
            Require(decoded.AsSpan(0,4).SequenceEqual(BotwMapDocument.Decode(original).AsSpan(0,4)), $"Export header changed: {endian}, {Convert.ToHexString(BotwMapDocument.Decode(original).AsSpan(0,4))} -> {Convert.ToHexString(decoded.AsSpan(0,4))}");
            var after = Byml.FromBinary(decoded).GetMap();
            var map = after["Objs"].GetArray()[0].GetMap();
            Require(map["Rotate"].Type == BymlNodeType.Float && map["Scale"].Type == BymlNodeType.Float, "Unedited scalar fields rewritten");
            map["Translate"] = root.GetMap()["Objs"].GetArray()[0].GetMap()["Translate"];
            Require(Byml.FromBinary(decoded).GetMap()["Rails"].ToYaml() == root.GetMap()["Rails"].ToYaml(), "Rails changed");
            Require(new Byml(after).ToYaml() == root.ToYaml(), "Unknown properties/links changed");
            doc.Undo(); Require(!doc.Dirty && doc.Actors[0] == actor, "Undo failed"); doc.Redo(); Require(doc.Dirty, "Redo failed");
            foreach (string layer in new[] { "base", "update", "dlc" })
            {
                string dump = Path.Combine(output, "protected-" + layer);
                string target = Path.Combine(dump, source.Relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.WriteAllBytes(target, pristine);
                bool refused = false;
                try { doc.Export(dump, [dump]); } catch (InvalidOperationException) { refused = true; }
                Require(refused && File.ReadAllBytes(target).SequenceEqual(pristine), "Export overwrote vanilla " + layer);
                refused = false;
                try { doc.Export(Path.Combine(dump, "nested-export"), [dump]); } catch (InvalidOperationException) { refused = true; }
                Require(refused && !Directory.Exists(Path.Combine(dump, "nested-export")), "Export wrote inside vanilla " + layer);
            }
            doc.Export(Path.Combine(output, endian.ToString())); Require(!doc.Dirty, "Export did not mark saved");
            var mod = Path.GetFullPath(Path.Combine(output, "graphicPack"));
            Directory.CreateDirectory(mod);
            File.WriteAllText(Path.Combine(mod, "rules.txt"), "[Definition]");
            var dlc = Path.Combine(mod, "aoc", "0010");
            var modPath = Path.Combine(dlc, source.Relative);
            Directory.CreateDirectory(Path.GetDirectoryName(modPath)!);
            File.WriteAllBytes(modPath, original);
            var inPlace = new BotwMapDocument("D-5", [source with { Path = modPath }]);
            inPlace.SetTransform(0, actor.Transform with { Position = new(4,5,6) });
            var protectedDump = Path.Combine(output, "protected-base");
            SeedMapBudget(protectedDump, source.Relative);
            inPlace.ExportCemuMainField(mod, protectedDump);
            var actualTable = BotwMapDocument.Decode(File.ReadAllBytes(Path.Combine(mod,"content",Rstb)));
            uint allocation = (uint)((decoded.Length + 31 & ~31) + 0x104);
            Require(new[]{16,24}.All(p => BinaryPrimitives.ReadUInt32BigEndian(actualTable.AsSpan(p)) >= allocation),
                "Ordinary export failed to budget both base and DLC placement paths");
            Require(File.ReadAllBytes(modPath).SequenceEqual(saved) && !Directory.Exists(Path.Combine(mod, "Map")) &&
                !inPlace.Dirty && BotwMapDocument.CemuMainFieldRoot(dlc) == dlc, "DLC placements not saved in place");
            bool protectedMod = false;
            try { inPlace.ExportCemuMainField(mod, dlc); } catch (InvalidOperationException) { protectedMod = true; }
            Require(protectedMod, "DLC export accepted a vanilla dump as its output");
            var staticRoot = Map(("Objs", Array(Map(("HashId",new(456u)),("UnitConfigName",new("LinkTagAnd")),("Translate",Array(new(0f),new(0f),new(0f)))))));
            var staticBytes = staticRoot.ToBinary(endian,2);
            var staticSource = source with { Relative="Map/MainField/D-5/D-5_Static.smubin", Path=Path.Combine(output,"static-source.smubin"), Bytes=compressed?BotwYaz0.Encode(staticBytes):staticBytes };
            var edit = new BotwMapDocument("D-5",[source,staticSource]);
            var added = edit.Add("Item_Plant_B","Dynamic",new(7,8,9));
            Require(added.Hash != 123 && added.Hash != 456 && added.Hash != 0,"New actor reused a hash");
            edit.Delete([1]);
            Require(edit.Actors.Select(a=>a.Index).SequenceEqual(new[]{0,1}) && edit.Links.Count==0,"Delete left stale indices/links");
            var reloaded = new BotwMapDocument("D-5",[source with {Bytes=edit.Serialize(source)},staticSource with {Bytes=edit.Serialize(staticSource)}]);
            Require(reloaded.Actors.Count==2 && reloaded.Actors.Any(a=>a.Hash==added.Hash && a.Transform.Position==new Vector3(7,8,9)) && reloaded.Links.Count==0,"Add/delete export failed");
            edit.Undo();Require(edit.Actors.Count==3 && edit.Links.Count==1,"Delete undo lost links");
            edit.Undo();Require(!edit.Dirty && edit.Serialize(source).SequenceEqual(source.Bytes),"Add undo did not restore exact source");
            edit.Redo();edit.Redo();Require(edit.Actors.Count==2 && edit.Links.Count==0,"Structural redo failed");
        }
        var resources = Path.Combine(output,"overlay-test"); var baseRoot = Path.Combine(resources,"base"); var modRoot = Path.Combine(resources,"mod");
        Directory.CreateDirectory(Path.Combine(baseRoot,"Map","MainField","D-5")); Directory.CreateDirectory(Path.Combine(modRoot,"Map","MainField","D-5"));
        File.WriteAllBytes(Path.Combine(baseRoot,"Map","MainField","D-5","D-5_Dynamic.smubin"),[1]);
        File.WriteAllBytes(Path.Combine(modRoot,"Map","MainField","D-5","D-5_Dynamic.smubin"),[2]);
        Require(new BotwMapSources([modRoot,baseRoot]).Section("D-5","Dynamic")!.Bytes.SequenceEqual(new byte[]{2}), "Mod overlay priority failed");
        var combined = new BotwMapSources([modRoot]);
        var vanilla = new BotwMapSources([baseRoot]);
        Require(combined.PlacementsDiffer("D-5", vanilla), "Changed dynamic layer was not highlighted");
        string dynamicPath = Path.Combine(modRoot,"Map","MainField","D-5","D-5_Dynamic.smubin");
        File.WriteAllBytes(dynamicPath, BotwYaz0.Encode([1]));
        Require(!combined.PlacementsDiffer("D-5", vanilla), "Compression-only override was highlighted");
        string staticPath = Path.Combine(modRoot,"Map","MainField","D-5","D-5_Static.smubin");
        File.WriteAllBytes(staticPath,[3]);
        Require(combined.PlacementsDiffer("D-5", vanilla), "Mod-only static layer was not highlighted");
        File.Delete(staticPath);
        File.WriteAllBytes(dynamicPath,[2]);
        string shrineRelative = "Map/CDungeon/Dungeon000/Dungeon000_Static.smubin";
        byte[] shrineBytes = BotwYaz0.Encode(Map(("Objs", Array())).ToBinary(Endianness.Big, 2));
        foreach (string root in new[] { baseRoot, modRoot })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, shrineRelative))!);
            File.WriteAllBytes(Path.Combine(root, shrineRelative), shrineBytes);
        }
        string shrineOverride=Path.Combine(modRoot,shrineRelative);
        File.WriteAllBytes(shrineOverride,BotwMapDocument.Decode(shrineBytes));
        Require(!combined.PlacementsDiffer("Dungeon000", vanilla),"Recompressed stock shrine should be orange");
        File.WriteAllBytes(shrineOverride,Map(("Objs",Array()),("Rails",Array())).ToBinary(Endianness.Big,2));
        Require(combined.PlacementsDiffer("Dungeon000", vanilla),"Changed shrine interior should be blue");
        File.WriteAllBytes(shrineOverride,shrineBytes);
        var shrineSources = new BotwMapSources([modRoot, baseRoot]);
        Require(shrineSources.Shrines().SequenceEqual(new[] { "Dungeon000" }), "Shrine catalog failed to deduplicate overlays");
        Require(!BotwMapSources.IsShrine("Dungeon../") && !BotwMapSources.IsShrine("DungeonABC") && BotwMapSources.IsShrine("Dungeon136"), "Unsafe shrine identifier accepted");
        var shrineSource = shrineSources.Section("Dungeon000", "Static")!;
        Require(shrineSource.Path.StartsWith(modRoot), "Shrine overlay precedence failed");
        var shrine = BotwMapAssets.Load(shrineSources, "Dungeon000");
        Require(shrine.SunTexture == null && !shrine.BuildModel().Meshes.Any(m => m.Name.StartsWith("Terrain/")), "Shrine loaded outdoor environment");
        string shrineExport = Path.Combine(output, "shrine-export");
        shrine.Document.Export(shrineExport, shrineSources.Roots);
        Require(File.ReadAllBytes(Path.Combine(shrineExport, shrineRelative)).SequenceEqual(shrineBytes), "Shrine export changed source or used MainField path");
        Require(File.ReadAllBytes(shrineSource.Path).SequenceEqual(shrineBytes), "Shrine export overwrote source");
        Console.WriteLine("PASS: shrine catalog, identifiers, overlays, indoor environment and lossless CDungeon export.");
        Console.WriteLine("PASS: BotW section coordinates, overlay precedence, both byte orders, lossless fields/links/rails, scalar transforms, undo/redo and export.");
    }
    private static void CheckPuzzleKoroks(BotwMapAssets assets, VisualModelData model)
    {
        var puzzles = assets.Document.Actors.Where(a => a.Name is "Npc_HiddenKorokFly" or "Npc_HiddenKorokGround").ToArray();
        Require(puzzles.Any(a => a.Name == "Npc_HiddenKorokFly") && puzzles.Any(a => a.Name == "Npc_HiddenKorokGround"),
            "G-8 is missing a puzzle Korok variant");
        var loops = model.MapSkins.ToLookup(l => model.Meshes[l.First].Name.Split(':')[0]);
        foreach (var actor in puzzles)
        {
            int Param(string key) => int.TryParse(actor.Properties.FirstOrDefault(p => p.Path == "!Parameters/HiddenKorok" + key)?.Value, out var value) ? value : 0;
            bool flying = actor.Name == "Npc_HiddenKorokFly";
            var parts = loops[actor.Index.ToString()].ToArray();
            var names = parts.SelectMany(loop => model.Meshes.Skip(loop.First).Take(loop.Parts.Length)).Select(m => m.Name).ToArray();
            Require(names.Any(n => n.Contains("__Mt_Korogu_Body__")) && names.Any(n => n.Contains($"Face_M_{Param("MaskType"):D3}__Mt_Korogu_Face__")),
                $"Missing animated body or wrong mask on {actor.Hash:x8}");
            bool HasProp(string suffix) => names.Any(n => n.Contains($"__Mt_Korogu_Plant{suffix}__"));
            Require(HasProp("") == flying && HasProp("_L") == (!flying && Param("LeftPlantType") > 0)
                && HasProp("_R") == (Param("RightPlantType") > 0), $"Wrong hand props on {actor.Hash:x8}");
            foreach (var loop in parts)
                Require(!loop.Palette(0).SequenceEqual(loop.Palette(loop.FrameAt(.4))), $"Frozen Korok part: {model.Meshes[loop.First].Name}");
        }
        Console.WriteLine($"PASS: {puzzles.Length} puzzle Koroks with animated masks and hand props.");
    }
    internal static BotwMapAssets Native(string root, string section, string output, string? update = null)
    {
        Directory.CreateDirectory(output); var timer = Stopwatch.StartNew();
        var sources = new BotwMapSources((update == null ? [] : BotwMapSources.FindRoots(update)).Concat(BotwMapSources.FindRoots(root)));
        var assets = BotwMapAssets.Load(sources, section, new Progress<string>(Console.WriteLine));
        var model = assets.BuildModel();
        File.WriteAllLines(Path.Combine(output,"map-warnings.txt"),assets.Warnings);
        Require(assets.Document.Sources.Count == 2, "Missing paired static/dynamic placements");
        if (section == "G-8") CheckPuzzleKoroks(assets, model);
        if (section == "D-6" && assets.Document.Actors.FirstOrDefault(a=>a.Hash==0x815b6497 && a.Name=="DgnObj_DLC_Weapon_Sword_502") is {} obliterator)
        {
            var blade = model.Meshes.First(m=>m.Name.StartsWith(obliterator.Index+":",StringComparison.Ordinal) && m.Name.Contains("Mt_Sword_502_Blade")).Material.Botw!;
            assets.SampleMaterials(0);
            var initial = blade.Parameters["tex_srt0"].ToArray();
            assets.SampleMaterials(.37);
            Require(!initial.SequenceEqual(blade.Parameters["tex_srt0"]), "Charged blade UVs did not animate");
        }
        Require(assets.RenderedActors > 0 && (BotwMapSources.IsShrine(section) || model.Meshes.Any(m=>m.Name.StartsWith("Terrain/"))), "Missing actors or terrain");
        if (BotwMapSources.IsShrine(section))
        {
            Require(assets.Document.Sources.All(s => s.Relative.StartsWith("Map/CDungeon/")), "Wrong shrine placement paths");
            Require(model.Meshes.Any(m => m.Name.Contains("DgnMrgPrt") && !BotwMapMarker.IsMarker(m)), "Missing merged shrine room model");
            Require(assets.SunTexture == null, "Shrine loaded outdoor sun");
            if (section == "Dungeon000")
            {
                Require(assets.ShrineLightLongitude == 300, "Dungeon000 light longitude was ignored");
                assets.SampleMaterials(0);
                var ceiling = model.Meshes.First(m => m.Name.Contains("DgnMrgPrt") && m.Name.Contains("Mt_CeilingTile"));
                var tint = ceiling.Material.Botw!.Parameters["const_color0"];
                Require(tint[2] > tint[1] && tint[2] > tint[0], "Ceiling did not receive its native blue material state");
                foreach (var name in new[]{"Mt_LineLight_DUP4", "Mt_LineLight_DUP5"})
                {
                    var mark = model.Meshes.First(m => m.Name.Contains("DgnMrgPrt") && m.Name.Contains(name)).Material.Botw!;
                    var color = mark.Parameters["const_color0"];
                    Require(color[2] > color[0] && color[2] > color[1], name + " did not receive the blue LineLight track");
                }
                Require(assets.ShrineBounce.LengthSquared() > 0 && float.IsFinite(assets.ShrineBounce.Length()), "Missing baked room bounce");
            }
        }
        foreach (var source in assets.Document.Sources) Require(assets.Document.Serialize(source).SequenceEqual(source.Bytes),"Native unedited map changed");
        File.WriteAllLines(Path.Combine(output,"map-warnings.txt"),assets.Warnings);
        Console.WriteLine($"PASS: {section}: {assets.Document.Actors.Count} placements, {assets.RenderedActors} modeled, {model.Meshes.Count} meshes, {model.TriangleCount} triangles, {assets.Warnings.Count} warnings; {timer.Elapsed.TotalSeconds:0.00}s load.");
        return assets;
    }
    internal static void Ui()
    {
        Selector();
        var window = new MainWindow(graphics: false); window.Show();
        void Wait(Func<bool> done)
        {
            var timer = Stopwatch.StartNew();
            while (!done()) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); if (timer.Elapsed.TotalSeconds > 45) throw new Exception("Map workspace UI timed out"); }
            Dispatcher.UIThread.RunJobs();
        }
        void Click(Control control, string label) => control.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content,label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        try
        {
            object? home = window.Content;
            var cancelled = window.ShowMapEditor(); Dispatcher.UIThread.RunJobs(); window.OwnedWindows.Single().Close(); Wait(() => cancelled.IsCompleted); cancelled.GetAwaiter().GetResult();
            Require(ReferenceEquals(home,window.Content), "Closing the game picker changed workspace");
            foreach (string game in new[] { "BOTW", "TOTK" })
            {
                var opening = window.ShowMapEditor(); Dispatcher.UIThread.RunJobs();
                Click(window.OwnedWindows.Single(), game); Wait(() => opening.IsCompleted); opening.GetAwaiter().GetResult();
                Require(window.OwnedWindows.Count() == 0, "Map editor opened a separate window");
                if (game == "BOTW")
                {
                    var view = window.GetVisualDescendants().OfType<BotwMapView>().Single(); Wait(() => !view.Busy);
                    Wait(() => view.AtlasReady.IsCompleted);
                    view.AtlasReady.GetAwaiter().GetResult();
                    var selector = view.GetVisualDescendants().OfType<BotwMapSelector>().Single();
                    var open = view.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Open section"));
                    Require(selector.Section == null && !open.IsEnabled, "Section opened without a selection");
                    var tabs = view.GetVisualDescendants().OfType<TabControl>().Single();
                    Require(tabs.Items.OfType<TabItem>().Select(t => t.Header?.ToString()).SequenceEqual(new[] { "Overworld", "Shrines and dungeons" }), "Missing shrine browser tab");
                    tabs.SelectedIndex = 1; Dispatcher.UIThread.RunJobs();
                    Require(view.GetVisualDescendants().OfType<Button>().Any(b => Equals(b.Content, "Open shrine")), "Shrine tab did not switch open action");
                    tabs.SelectedIndex = 0; Dispatcher.UIThread.RunJobs();
                }
                else { var view = window.GetVisualDescendants().OfType<ShrineSceneView>().Single(); Wait(() => !view.Busy); }
                Click(window,"Back"); Dispatcher.UIThread.RunJobs();
                Require(ReferenceEquals(home,window.Content), "Map workspace Back failed");
            }
            Console.WriteLine("PASS: BotW/TotK chooser, cancellation, in-window workspaces, all sections and Back.");
        }
        finally { window.Close(); Dispatcher.UIThread.RunJobs(); }
    }
    // macOS can expose the temporary directory through /var -> /private/var.
    // Use the physical path so these save tests never export through a symlink.
    private static string TestFolder(string prefix) =>
        Path.Combine(BotwMapDocument.ResolveExportPath(Path.GetTempPath()), prefix + "-" + Guid.NewGuid());

    private static void CheckYamlKeys()
    {
        var temp = TestFolder("map-yaml-keys");
        var dump=Path.Combine(temp,"dump"); var mod=Path.Combine(temp,"mod");
        var relative=Path.Combine("Map","MainField","E-7","E-7_Dynamic.smubin");
        var path=Path.Combine(dump,relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!); Directory.CreateDirectory(mod);
        var rows=Enumerable.Range(0,320).Select(i=>Map(("HashId",new((uint)i+1)),("UnitConfigName",new(i is 0 or 319?"TestChest":"Rock")),("Translate",Array(new(0),new(0),new(0))))).ToArray();
        var bytes=Map(("Objs",Array(rows))).ToBinary(Endianness.Big,2);
        File.WriteAllBytes(path,bytes); File.WriteAllBytes(path.Replace("_Dynamic","_Static"),Map(("Objs",Array())).ToBinary(Endianness.Big,2));
        var window=new BotwSectionYamlWindow(new([mod,dump]),"E-7",dump,mod); window.Show();
        var find=window.GetVisualDescendants().OfType<TextBox>().Single(b=>b.Watermark=="Find in YAML");
        var body=window.GetVisualDescendants().OfType<TextBox>().Single(b=>b.AcceptsReturn);
        var layer=window.GetVisualDescendants().OfType<ComboBox>().Single();
        void Wait(Func<bool> condition) { var sw=Stopwatch.StartNew(); while(!condition() && sw.ElapsedMilliseconds<5000){ Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); } Require(condition(),"Timed out waiting for YAML editor"); }
        void Press(Key key,RawInputModifiers mods){ window.KeyPress(key,mods,PhysicalKey.None,null); Dispatcher.UIThread.RunJobs(); }
        Wait(()=>body.Text?.Contains("TestChest")==true);
        string complete=BotwSectionYamlWindow.FormatYaml(bytes);
        Require(body.Text==complete,"The editor must show the entire layer in one document");
        string edited=complete.Insert(complete.LastIndexOf("TestChest",StringComparison.Ordinal)+9,"Edited");
        body.Text=edited;
        layer.SelectedItem="Static"; Wait(()=>body.Text?.Contains("Objs:")==true && !body.Text.Contains("TestChest"));
        layer.SelectedItem="Dynamic"; Wait(()=>body.Text?.Contains("TestChestEdited")==true);
        find.Focus(); find.Text="TestChest"; Dispatcher.UIThread.RunJobs();
        int first=edited.IndexOf("TestChest",StringComparison.Ordinal), last=edited.LastIndexOf("TestChest",StringComparison.Ordinal);
        void Match(RawInputModifiers modifiers,int at)
        {
            Press(Key.Enter,modifiers);
            Require(find.IsFocused && body.SelectedText=="TestChest" && body.SelectionStart==at && body.Text==edited,"Full-document search lost focus, text or match position");
        }
        Match(RawInputModifiers.None,first); Match(RawInputModifiers.None,last); Match(RawInputModifiers.None,first);
        Match(RawInputModifiers.Shift,last); Match(RawInputModifiers.Shift,first);
        Press(Key.S, RawInputModifiers.Control);
        Wait(() => window.WroteFiles || window.OwnedWindows.Any());
        if (window.OwnedWindows.FirstOrDefault() is { } dialog)
            throw new Exception(dialog.Title + ": " + string.Join(" ", dialog.GetVisualDescendants().OfType<TextBlock>().Select(b => b.Text)));
        Require(BotwSectionYamlWindow.FormatYaml(File.ReadAllBytes(Path.Combine(mod,relative))).Contains("TestChestEdited"),"Ctrl+S lost edit");
        window.Close(); Dispatcher.UIThread.RunJobs();
    }
    internal static void Selector()
    {
        CheckAtlasFirstFrame();
        CheckCameraMap();
        CheckYamlKeys();
        CheckEditFocus();
        var chooser = new Window { Width = 960, Height = 680 };
        var mapView = new BotwMapView(chooser,graphics:true,initialRoot:"");
        chooser.Content = mapView;
        chooser.Show(); Dispatcher.UIThread.RunJobs();
        try
        {
            var controls = chooser.GetVisualDescendants().ToArray();
            var reload = controls.OfType<Button>().Single(b => Equals(b.Content,"Reload"));
            var remove = controls.OfType<Button>().Single(b => Equals(b.Content,"Delete mod section"));
            var highlight = controls.OfType<CheckBox>().Single(b => Equals(b.Content,"Highlight Mod Sections"));
            var mode = controls.OfType<CheckBox>().Single(b => Equals(b.Content,"Performance Mode"));
            Require(mode.IsEnabled && ToolTip.GetTip(mode) is string,"Performance Mode should be available without a mod and explain its effect");
            foreach (bool enabled in new[] { true, false })
            {
                mode.IsChecked = enabled;
                Require(mapView.ModelSurface!.PerformanceMode == enabled,"Map renderer did not follow Performance Mode");
            }
            foreach (int width in new[]{960,1280})
            {
                chooser.Width = width; Dispatcher.UIThread.RunJobs(); chooser.UpdateLayout();
                double right = highlight.TranslatePoint(new Point(highlight.Bounds.Width,0),chooser)!.Value.X;
                double gap = highlight.TranslatePoint(default,chooser)!.Value.X - mode.TranslatePoint(new Point(mode.Bounds.Width,0),chooser)!.Value.X;
                Require(gap >= 0 && gap <= 20,"Performance Mode must be beside the right-anchored highlight checkbox");
                Require(Math.Abs(right-chooser.ClientSize.Width)<30 && reload.Bounds.Right<=remove.Bounds.Left &&
                    !remove.IsEnabled,"Section toolbar alignment or empty selection state");
            }
        }
        finally { chooser.Close(); Dispatcher.UIThread.RunJobs(); }
        var viewport = new PhysicsViewport { ShowPhysics = false, CanSelect = true, ModelItemPicker = (_, _) => 42 };
        var pickingWindow = new Window { Width = 400, Height = 400, Content = viewport };
        int? picked = null;
        viewport.SelectionRequested += (ids, _) => picked = ids.Count > 0 ? ids[0] : null;
        pickingWindow.Show(); Dispatcher.UIThread.RunJobs();
        try
        {
            var click = viewport.TranslatePoint(new Point(200, 200), pickingWindow)!.Value;
            pickingWindow.MouseDown(click, MouseButton.Left); pickingWindow.MouseUp(click, MouseButton.Left); Dispatcher.UIThread.RunJobs();
            Require(picked == 42, "Map viewport picking depends on the physics overlay");
        }
        finally { pickingWindow.Close(); Dispatcher.UIThread.RunJobs(); }
        var map=new BotwMapSelector();
        map.SetSections(["D-5","E-5"], modSections: ["E-5","Dungeon001"]);
        Require(!map.IsDimmed("D-5"), "Highlighting should default off");
        map.HighlightMods(true);
        Require(map.IsDimmed("D-5") && !map.IsDimmed("E-5"), "Wrong section dimmed");
        Require(map.IsDimmed("Dungeon000") && !map.IsDimmed("Dungeon001"),"Shrine highlight ignored dungeon ID");
        map.HighlightMods(false);
        Require(!map.IsDimmed("Dungeon000"),"Disabling highlights should restore blue shrines");
        map.HighlightMods(true);
        var center = BotwMapSources.Center("D-5");
        Require(map.Select(new(center.X,center.Z)), "Dimmed sections must remain selectable");
        var window=new Window{Width=1000,Height=800,Content=map};window.Show();Dispatcher.UIThread.RunJobs();
        try
        {
            var target=new Vector2(-1425,650);var point=map.TranslatePoint(map.ScreenAt(target),window)!.Value;
            window.MouseDown(point,MouseButton.Left);window.MouseUp(point,MouseButton.Left);Dispatcher.UIThread.RunJobs();
            Require(map.Section=="D-5" && Vector2.Distance(map.Spawn!.Value,target)<.01f,"Map click selected wrong spawn");
            var original=map.Spawn;var local=map.ScreenAt(target)+new Point(50,0);point=map.TranslatePoint(local,window)!.Value;
            var before=map.WorldAt(local);
            window.MouseDown(point,MouseButton.Left);window.MouseMove(point+new Point(60,30),RawInputModifiers.LeftMouseButton);window.MouseUp(point+new Point(60,30),MouseButton.Left);Dispatcher.UIThread.RunJobs();
            Require(map.Spawn==original,"Dragging the map changed spawn");
            Require(Vector2.Distance(map.WorldAt(local),before)>1,"Map drag did not pan");
            Require(!map.Select(new Vector2(4000,3000)) && map.Spawn==original,"Unavailable section replaced spawn");
            var overview = new VisualModelTexture { Name="overview",Width=135,Height=135,Pixels=new byte[135*135*4] };
            foreach (string s in new[]{"D-5","J-8"}) map.SetTile(s,3,BotwMapSelector.CreateTile(overview),true);
            Require(map.NextDetail([])==null,"Overview requested larger tiles at fit zoom");
            point=map.TranslatePoint(map.ScreenAt(target),window)!.Value;
            Require(new[]{1d,2.22,.10/.045,6.22,.28/.045,22.22,1/.045}.Select(BotwMapSelector.DetailLevel)
                .SequenceEqual(new[]{3,3,2,2,1,1,0}),"Unexpected pause-map zoom thresholds");
            window.MouseWheel(point,new Avalonia.Vector(0,20)); Dispatcher.UIThread.RunJobs();
            Require(map.NextDetail([])==("D-5",2),"Zoom did not prioritize the visible intermediate tile");
            Require(map.NextDetail([("D-5",2)])==("D-5",1),"Missing intermediate tile blocked refinement");
            Require(map.NextWarm([])==("D-5",2),"Missing background warm request");
            var full = new VisualModelTexture { Name="detail",Width=1024,Height=1024,Pixels=new byte[1024*1024*4] };
            map.SetTile("D-5",0,BotwMapSelector.CreateTile(full),false);
            window.MouseWheel(point,new Avalonia.Vector(0,-20)); Dispatcher.UIThread.RunJobs();
            Require(map.NextDetail([])==null && map.Spawn==original,"Zoom changed the drop point or kept requesting detail");
            Require(map.TilePixels("D-5")==135,"Fit zoom kept drawing the full detail layer");
            var middle = new VisualModelTexture {Name="middle",Width=300,Height=300,Pixels=new byte[300*300*4]};
            map.CacheDetail("D-5",2,BotwMapSelector.CreateTile(middle));
            Require(map.NextWarm([])==("J-8",2),"Repeated a completed warm request");
            window.MouseWheel(point,new Avalonia.Vector(0,5)); Dispatcher.UIThread.RunJobs();
            Require(map.NextDetail([])==null && map.TilePixels("D-5")==300,"Cached full detail appeared at intermediate zoom");
            window.MouseWheel(point,new Avalonia.Vector(0,20)); Dispatcher.UIThread.RunJobs();
            Require(map.NextDetail([])==null && map.TilePixels("D-5")==1024,"Repeat zoom requested a decode instead of reusing detail");
            map.ClearTiles(keepOverview:true);
            Require(map.TileCount==2 && map.TilePixels("D-5")==135,"Same-source refresh blanked the overview");
            map.ClearTiles();
            Require(map.TilePixels("D-5")==0 && map.NextWarm([])==null,"Atlas reset retained old tiles");
            Console.WriteLine("PASS: map pointer selection, drag/pan and unavailable section guard.");
        }
        finally{window.Close();Dispatcher.UIThread.RunJobs();}
    }
    private static void CheckCameraMap()
    {
        var map=new BotwMapSelector();
        var view=new PhysicsViewport { FlyNavigation=true };
        var mini=new BotwMapSelector.CameraMap(view,()=>map) { Margin=new Thickness(0) };
        mini.Measure(new Size(156,156)); mini.Arrange(new Rect(0,0,156,156));
        SkiaSharp.SKBitmap Frame()
        {
            using var frame=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(156,156),new Avalonia.Vector(96,96));
            frame.Render(mini); using var data=new MemoryStream(); frame.Save(data); data.Position=0;
            return SkiaSharp.SKBitmap.Decode(data);
        }
        try
        {
            map.SetTile("E-5",3,BotwMapSelector.CreateTile(new(){Name="west",Width=1,Height=1,Pixels=[255,0,0,255]}),true);
            map.SetTile("F-5",3,BotwMapSelector.CreateTile(new(){Name="east",Width=1,Height=1,Pixels=[0,0,255,255]}),true);
            view.StartFlyAt(new(0,40,500));
            using var border=Frame();
            Require(border.GetPixel(45,78).Red>220 && border.GetPixel(110,78).Blue>220,"Minimap fails at E/F boundary");
            view.StartFlyAt(new(500,900,500)); using var north=Frame();
            Require(north.GetPixel(45,78).Blue>220 && north.GetPixel(78,73).Green>140,"Camera position or north arrow incorrect");
            view.SetView(CameraView.Back,false); using var south=Frame();
            Require(south.GetPixel(78,73).Green<100 && south.GetPixel(78,83).Green>140,"Minimap arrow did not turn with camera");
            Require(!mini.IsHitTestVisible && !mini.Focusable,"Minimap intercepts viewport input");
            Console.WriteLine("PASS: camera minimap crosses atlas boundaries and turns with heading.");
        }
        finally {map.ClearTiles();}
    }
    private static void CheckAtlasFirstFrame()
    {
        var map=new BotwMapSelector();
        map.Measure(new Size(1000,800)); map.Arrange(new Rect(0,0,1000,800));
        byte Sample()
        {
            using var frame=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(1000,800),new Avalonia.Vector(96,96));
            frame.Render(map);
            using var bytes=new MemoryStream();
            frame.Save(bytes); bytes.Position=0;
            using var image=SkiaSharp.SKBitmap.Decode(bytes);
            return image.GetPixel(50,50).Red;
        }
        Require(Sample()>=50,"Pending section was painted black before its texture arrived");
        var tile = new VisualModelTexture { Name="test", Width=1, Height=1, Pixels=[255,255,255,255] };
        map.SetTile("A-1", 3, BotwMapSelector.CreateTile(tile), true);
        Require(Sample()>240,"Early overview tile received the unavailable-section wash");
        // The chooser can open without a game dump. Exercise a complete atlas here with synthetic tiles.
        foreach (string section in BotwMapSources.Sections.Where(s => s != "A-1"))
            map.SetTile(section, 3, BotwMapSelector.CreateTile(tile), true);
        Require(map.TileCount == 80, "World map tiles incomplete");
        map.SetSections([],clearMap:false);
        Require(Sample()<110,"Known unavailable section lost its wash");
        map.ClearTiles();
        Console.WriteLine("PASS: pending map, first texture, and confirmed unavailable shading.");
    }
    internal static void Atlas(string dump, string cache)
    {
        CheckAtlasFirstFrame();
        var sources = BotwMapAtlas.Sources(dump,[],BotwMapSources.FindRoots(dump));
        foreach (string section in BotwMapSources.Sections)
            Require(BotwMapAtlas.ReadTile(sources,section,3,cache) != null, "Missing overview: "+section);
        int previous = 0;
        for (int level=3;level>=0;level--)
        {
            var tile=BotwMapAtlas.ReadTile(sources,"E-7",level,cache);
            Require(tile != null && tile.Width>previous && tile.Width==tile.Height &&
                tile.Pixels.Length==tile.Width*tile.Height*4,"Invalid E-7 detail level "+level);
            previous=tile!.Width;
            Console.WriteLine($"E-7 level {level}: {previous} x {previous}");
            if (level==0) CheckFullTileCache(sources,cache,tile);
        }
        var window = new Window { Width=1600, Height=1100 };
        var view = new BotwMapView(window,graphics:false,initialRoot:dump);
        window.Content=view; window.Show();
        void Wait(Func<bool> done)
        {
            var timer=Stopwatch.StartNew();
            while (!done() && timer.Elapsed.TotalSeconds<60) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(4); }
            Require(done(),"Timed out waiting for streamed atlas");
        }
        try
        {
            var ready=view.PrepareAsync(); Wait(()=>ready.IsCompleted && view.AtlasReady.IsCompleted);
            var map=view.GetVisualDescendants().OfType<BotwMapSelector>().Single();
            int overview=map.TilePixels("E-7");
            Require(map.TileCount==80 && overview>0,"Incomplete streamed overview");
            var preload=view.GetVisualDescendants().OfType<CheckBox>().Single(c=>Equals(c.Content,"Preload full map"));
            preload.IsChecked=true;
            Wait(()=>map.FullTileCount==80);
            Require(map.TilePixels("E-7")==overview,"Preload changed the displayed detail too early");
            Console.WriteLine("PASS: all 80 highest-detail tiles resident at overview zoom.");
            var center=BotwMapSources.Center("E-7");
            var point=map.TranslatePoint(map.ScreenAt(new(center.X,center.Z)),window)!.Value;
            window.MouseWheel(point,new Avalonia.Vector(0,20));
            Wait(()=>map.TilePixels("E-7")==previous);
            Require(map.TilePixels("A-1")==overview,"Offscreen tile was refined");
            window.MouseWheel(point,new Avalonia.Vector(0,-20));
            Wait(()=>map.TilePixels("E-7")==overview);
            window.MouseWheel(point,new Avalonia.Vector(0,20));
            Wait(()=>map.TilePixels("E-7")==previous);
            preload.IsChecked=false;
            Require(map.FullTileCount<80,"Disabling preload did not release pinned tiles");
            Console.WriteLine("PASS: overview, visible full-resolution zoom, offscreen guard, and repeat zoom.");
        }
        finally { view.Unload(); window.Close(); Dispatcher.UIThread.RunJobs(); }
    }
    private static void CheckFullTileCache(BotwMapSources sources,string cache,VisualModelTexture expected)
    {
        var temp=Directory.CreateTempSubdirectory("botw-tile-check-");
        try
        {
            const string name="MapTex_E-7.rgba.gz", relative="UI/MapTex/MainField/MapTex_E-7.sbmaptex";
            string entry=Path.Combine(temp.FullName,name), overridePath=Path.Combine(temp.FullName,relative);
            File.Copy(Path.Combine(cache,name),entry);
            var stamp=new DateTime(2001,1,1,0,0,0,DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(entry,stamp);
            void Check(BotwMapSources current)
            {
                var tile=BotwMapAtlas.ReadTile(current,"E-7",0,temp.FullName);
                Require(tile!=null && tile.Pixels.AsSpan().SequenceEqual(expected.Pixels),"Full tile cache returned wrong pixels");
            }
            Check(new(sources.Roots));
            Require(File.GetLastWriteTimeUtc(entry)==stamp,"Cache hit rewrote the tile");
            Directory.CreateDirectory(Path.GetDirectoryName(overridePath)!);
            // Trailing Yaz0 padding changes the resolved source hash, not the artwork.
            File.WriteAllBytes(overridePath,[..sources.Read(relative)!.Bytes,0]);
            var overlay=new BotwMapSources([temp.FullName,..sources.Roots]);
            Check(overlay);
            Require(File.GetLastWriteTimeUtc(entry)!=stamp,"Changed overlay did not invalidate the cached tile");
            using(var file=File.OpenWrite(entry)) file.SetLength(file.Length/2);
            Check(overlay);
            Console.WriteLine("PASS: persisted full-resolution tile, changed source, and truncated cache recovery.");
        }
        finally { temp.Delete(recursive:true); }
    }
    private static void CheckEditFocus()
    {
        string dump = TestFolder("map-focus");
        string path=Path.Combine(dump,"Map","MainField","E-7","E-7_Dynamic.smubin");
        SeedMapBudget(dump,"Map/MainField/E-7/E-7_Dynamic.smubin");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var area=Map(("HashId",new(5u)),("UnitConfigName",new("Area")),("Translate",Array(new(-700f),new(100f),new(2200f))),
            ("Rotate",Array(new(.45f),new(.71f),new(.3f))));
        File.WriteAllBytes(path,Map(("Objs",Array(area))).ToBinary(Endianness.Big,2));
        var entrance=Map(("Icon",new("Dungeon")),("MessageID",new("Dungeon000")),("Translate",Map(("X",new(-700f)),("Z",new(2200f)))));
        File.WriteAllBytes(Path.Combine(dump,"Map","MainField","Static.smubin"),Map(("LocationMarker",Array(entrance))).ToBinary(Endianness.Big,2));
        var interior=Path.Combine(dump,"Map","CDungeon","Dungeon000","Dungeon000_Static.smubin");
        Directory.CreateDirectory(Path.GetDirectoryName(interior)!);File.WriteAllBytes(interior,Map(("Objs",Array(area))).ToBinary(Endianness.Big,2));
        string unpinned=interior.Replace("Dungeon000","Dungeon001");
        Directory.CreateDirectory(Path.GetDirectoryName(unpinned)!);File.Copy(interior,unpinned);
        string trial=Path.Combine(dump,"Map","MainFieldDungeon","FinalTrial","FinalTrial_Static.smubin");
        Directory.CreateDirectory(Path.GetDirectoryName(trial)!);File.Copy(interior,trial);
        string mod = TestFolder("map-save");
        Directory.CreateDirectory(mod); File.WriteAllText(Path.Combine(mod,"rules.txt"),"");
        var window=new Window{Width=960,Height=680};var view=new BotwMapView(window,false,dump,mod);
        window.Content=view;window.Show();
        void Wait(Func<bool> done)
        {
            var sw=Stopwatch.StartNew();while(!done() && sw.ElapsedMilliseconds<15000){Dispatcher.UIThread.RunJobs();Thread.Sleep(5);}
            Require(done(),"Timed out waiting for map edit");
        }
        try
        {
            var prepare=view.PrepareAsync();Wait(()=>prepare.IsCompleted);prepare.GetAwaiter().GetResult();
            var selector=view.GetVisualDescendants().OfType<BotwMapSelector>().Single();
            selector.HighlightMods(true);
            Require(selector.IsDimmed("E-7"),"Unmodified section should be dim before export");
            var load=view.LoadSectionAsync("E-7");Wait(()=>load.IsCompleted);load.GetAwaiter().GetResult();
            var list=view.GetVisualDescendants().OfType<ListBox>().Single(l=>l.ItemsSource is IEnumerable<BotwMapActor>);
            list.SelectedIndex=0;var v=view.Viewport;v.Focus();window.UpdateLayout();
            var size=v.Bounds.Size;var client=window.ClientSize;
            void Down(Key key)=>window.KeyPress(key,RawInputModifiers.None,PhysicalKey.None,null);
            void Up(Key key)=>window.KeyRelease(key,RawInputModifiers.None,PhysicalKey.None,null);
            void Press(Key key){ Down(key); Up(key); }
            var basis=view.Assets!.Document.Actors[0].RotationMatrix;
            Matrix4x4 preview=Matrix4x4.Identity;
            v.TransformPreview += delta=>preview=delta;
            foreach(var (key,axis) in new[]{(Key.X,Vector3.UnitX),(Key.Y,Vector3.UnitY),(Key.Z,Vector3.UnitZ)})
            {
                var local=Vector3.TransformNormal(axis,basis);
                foreach(var mode in new[]{Key.G,Key.R})
                {
                    v.TrackTransformPointer(new Point(0,0)); Press(mode); Down(key); v.TrackTransformPointer(new Point(83,19));
                    bool Along(Vector3 a)=>mode==Key.G
                        ? preview.Translation.LengthSquared()>0 && Vector3.Cross(Vector3.Normalize(preview.Translation),a).Length()<.001f
                        : Vector3.Distance(Vector3.TransformNormal(a,preview),a)<.001f && preview.M11+preview.M22+preview.M33<2.99f;
                    Require(Along(axis),"First axis press did not constrain to world "+key);
                    Down(key);Require(Along(axis),"Holding the axis switched coordinate spaces");Up(key);
                    Press(key); Require(Along(local) && !Along(axis),"Second press did not constrain to local "+key+" for "+mode);
                    Press(key);Require(!v.TransformGuideAxes.Any(),"Third press did not clear constraint");Press(Key.Escape);
                    foreach (bool useLocal in new[]{false,true})
                    {
                        v.Focus();
                        var before=view.Assets.Document.Actors[0];
                        v.TrackTransformPointer(new Point(0,0)); Press(mode); Press(key); if(useLocal) Press(key);
                        v.TrackTransformPointer(new Point(83,19)); Press(Key.Enter); Wait(()=>!view.Busy);
                        var after=view.Assets.Document.Actors[0]; var direction=useLocal?local:axis;
                        if(mode==Key.G)
                        {
                            var travel=after.Transform.Position-before.Transform.Position;
                            Require(travel.Length()>0 && Vector3.Cross(Vector3.Normalize(travel),direction).Length()<.001f,$"Committed translation on {key} (local={useLocal}): got {travel}, expected along {direction}, preview {preview.Translation}");
                        }
                        else
                        {
                            var expected=before.RotationMatrix*Matrix4x4.CreateFromAxisAngle(direction,.64f);
                            foreach(var unit in new[]{Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ})
                                Require(Vector3.Distance(Vector3.TransformNormal(unit,after.RotationMatrix),Vector3.TransformNormal(unit,expected))<.001f,"Committed rotation used wrong axis");
                        }
                        window.KeyPress(Key.Z,RawInputModifiers.Control,PhysicalKey.None,null); Wait(()=>!view.Busy);
                        v.Focus();
                    }
                }
            }
            Console.WriteLine("PASS: world vs local X/Y/Z, held-key repeat, and committed actor moves and rotations.");
            window.KeyPress(Key.D,RawInputModifiers.Shift,PhysicalKey.None,null);
            Wait(()=>!view.Busy && view.Assets.Document.Actors.Count==2);
            Require(list.SelectedItem is BotwMapActor {Index:1} && view.Assets.Document.Actors[1].Hash!=5u,"Shift+D did not select a new copy");
            window.KeyPress(Key.Z,RawInputModifiers.Control,PhysicalKey.None,null);Wait(()=>!view.Busy && view.Assets.Document.Actors.Count==1);
            list.SelectedIndex=0;v.Focus();
            Press(Key.G);Require(v.TransformActive,"G failed to start");
            Press(Key.R);window.UpdateLayout();
            Require(v.IsFocused && v.Bounds.Size==size && window.ClientSize==client,"Transform commit lost keyboard focus or resized viewport");
            Wait(()=>!view.Busy && v.TransformActive);Press(Key.S);Wait(()=>!view.Busy && v.IsScaleTransform);
            Press(Key.Enter);Wait(()=>!view.Busy);window.UpdateLayout();
            Require(v.IsFocused && v.Bounds.Size==size && window.ClientSize==client,"Chained transforms changed viewport bounds or focus");
            Press(Key.Delete);Wait(()=>!view.Busy);window.UpdateLayout();
            Require(v.Bounds.Size==size && window.ClientSize==client,"Delete resized viewport");
            view.GetVisualDescendants().OfType<Button>().Single(b=>Equals(ToolTip.GetTip(b),"Add actor")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(()=>window.OwnedWindows.Any());var dialog=window.OwnedWindows.Single();
            dialog.GetVisualDescendants().OfType<ListBox>().Single().SelectedIndex=0;
            dialog.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"Add actor")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(()=>!window.OwnedWindows.Any() && !view.Busy && view.Assets?.Document.Actors.Count==1);
            window.UpdateLayout();Require(v.Bounds.Size==size && window.ClientSize==client,"Add resized viewport");
            Require(Vector3.Distance(view.Assets!.Document.Actors.Single().Transform.Position, v.FlyPosition-10*v.ViewDirection)<.001f,"Unselected add did not spawn in front of camera");
            var live=view.Assets;var atlas=view.AtlasReady;
            view.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"Export placements")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(()=>!view.Busy);
            Require(!selector.IsDimmed("E-7") && ReferenceEquals(atlas,view.AtlasReady),"Save did not update highlight or reloaded the atlas");
            var reopen=view.LoadSectionAsync("E-7");Wait(()=>reopen.IsCompleted);reopen.GetAwaiter().GetResult();
            Require(ReferenceEquals(live,view.Assets) && live.Document.CanUndo,"Saving lost the open scene or undo history");
            Button ButtonNamed(string name)=>view.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,name));
            ButtonNamed("Sections").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();window.UpdateLayout();
            void ClickMap(Vector2 world)
            {
                var point=selector.TranslatePoint(selector.ScreenAt(world),window)!.Value;
                window.MouseDown(point,MouseButton.Left);window.MouseUp(point,MouseButton.Left);Dispatcher.UIThread.RunJobs();
            }
            var hide=view.GetVisualDescendants().OfType<CheckBox>().Single(c=>Equals(c.Content,"Hide Shrines"));
            hide.IsChecked=false;
            ClickMap(new(-700,2200));
            Require(selector.Shrine?.Dungeon=="Dungeon000" && ButtonNamed("Open shrine").IsEnabled,"Shrine pin did not select the interior");
            ButtonNamed("View YAML").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(()=>window.OwnedWindows.Any());var yaml=window.OwnedWindows.Single();
            Require(yaml.Title=="Dungeon000 placement YAML","Pin opened overworld YAML");yaml.Close();Dispatcher.UIThread.RunJobs();
            hide.IsChecked=true;
            Require(selector.Shrine==null && ButtonNamed("Open section").IsEnabled,"Hidden pin remained selected");
            var tabs=view.GetVisualDescendants().OfType<TabControl>().Single();
            tabs.SelectedIndex=1;Dispatcher.UIThread.RunJobs();
            var search=view.GetVisualDescendants().OfType<TextBox>().Single(b=>b.Watermark=="Search shrines and dungeons");
            var shrineList=view.GetVisualDescendants().OfType<ListBox>().Single(l=>l.ItemsSource is BotwShrineMap.Entry[]);
            var named=new BotwShrineMap.Entry("Dungeon118","To Quomo Shrine");
            Require(named.Matches("quomo") && named.Matches("118") && named.ToString()=="To Quomo Shrine (Dungeon118)","Named shrine lookup failed");
            search.Text="001";Dispatcher.UIThread.RunJobs();window.UpdateLayout();
            Require(shrineList.SelectedItem is BotwShrineMap.Entry{Dungeon:"Dungeon001"} &&
                shrineList.GetVisualDescendants().OfType<BotwMapSelector.ShrineBadge>().Any(),"Unpinned shrine missing its list row or icon");
            Require(view.GetVisualDescendants().OfType<CheckBox>().Single(c=>Equals(c.Content,"Highlight Mod Sections")).IsEnabled,"Shrine tab cannot toggle highlights");
            ButtonNamed("View YAML").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(()=>window.OwnedWindows.Any());yaml=window.OwnedWindows.Single();
            Require(yaml.Title=="Dungeon001 placement YAML","List opened YAML for the map pin instead of the search result");yaml.Close();
            search.Text="Final Trial";Dispatcher.UIThread.RunJobs();
            Require(shrineList.SelectedItem is BotwShrineMap.Entry { Dungeon:"FinalTrial",Name:"Final Trial" },"Trial search resolved the wrong dungeon");
            ButtonNamed("View YAML").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(()=>window.OwnedWindows.Any());yaml=window.OwnedWindows.Single();
            Require(yaml.Title=="FinalTrial placement YAML","Final Trial did not open its own YAML");yaml.Close();
            search.Text="no matching shrine";Dispatcher.UIThread.RunJobs();
            Require(!ButtonNamed("Open shrine").IsEnabled,"Empty shrine search left a stale action");
            tabs.SelectedIndex=0;Dispatcher.UIThread.RunJobs();window.UpdateLayout();
            ClickMap(new(-200,2600));
            Require(selector.Shrine==null && selector.Section=="E-7" && ButtonNamed("Open section").IsEnabled,"Map click did not return to section selection");
            ClickMap(new(-700,2200));
            Require(selector.Shrine==null && selector.Section=="E-7","Hidden shrine intercepted the section click");
            ClickMap(new(-200,2600));
            hide.IsChecked=false;
            ClickMap(new(-700,2200));ButtonNamed("Open shrine").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(()=>!view.Busy && view.Assets?.Document.Section=="Dungeon000");
            ButtonNamed("Sections").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));tabs.SelectedIndex=1;
            search.Text="Final Trial";Dispatcher.UIThread.RunJobs();
            ButtonNamed("Open shrine").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(()=>!view.Busy && view.Assets?.Document.Section=="FinalTrial");
            Console.WriteLine("PASS: chained G/R/S transforms retain focus and editor bounds.");
        }
        finally{window.Close();Dispatcher.UIThread.RunJobs();}
    }
}
