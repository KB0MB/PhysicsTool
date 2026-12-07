using System.Numerics;
using BymlLibrary;
using HKCLTool;
using PhysicsTool.Core;
using PhysicsTool.Desktop.Rendering;
using Revrs;

internal static class BotwMapNativeEditChecks
{
    private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static Byml Map(params (string Key, Byml Value)[] items) => new(items.ToDictionary(p => p.Key, p => p.Value));
    internal static void Run(string output)
    {
        const string contents = BotwMapDocument.ChestContentsPath;
        foreach (var endian in new[] { Endianness.Big, Endianness.Little })
        foreach (bool compressed in new[] { false, true })
        {
            var root = Map(("Objs", new(new List<Byml> { Map(("HashId", new(1u)), ("UnitConfigName", new("FireSanctuary_TBox_Normal")), ("SRTHash", new(0))) })));
            var binary = root.ToBinary(endian, 2);
            var source = new BotwMapSource("Map/MainField/D-5/D-5_Dynamic.smubin", "native-edit-source.smubin", null, compressed ? BotwYaz0.Encode(binary) : binary);
            var doc = new BotwMapDocument("D-5", [source]);
            Require(doc.Properties(doc.Actors[0]).Single(p => p.Path == contents) is { Editable: true, Type: BymlNodeType.String }, "Missing native chest contents field");
            Require(!doc.Dirty && doc.Serialize(source).SequenceEqual(source.Bytes), "Exposing missing contents changed the source");
            doc.SetProperties(0, new Dictionary<string, string> { [contents] = "" });
            Require(!doc.Dirty && !doc.CanUndo, "Unchanged synthetic contents created an edit");
            var toggles = doc.Properties(doc.Actors[0]).Take(3).ToArray();
            Require(toggles.Select(p=>p.Path).SequenceEqual(new[]{contents,"!Parameters/EnableRevival","!Parameters/IsInGround"}), "Chest checkbox order");
            doc.SetProperties(0, new Dictionary<string,string> { [toggles[2].Path] = "true" });
            var buried = Byml.FromBinary(BotwMapDocument.Decode(doc.Serialize(source))).GetMap()["Objs"].GetArray()[0].GetMap()["!Parameters"].GetMap();
            Require(buried.Count==1 && buried["IsInGround"].GetBool(),"Independent checkbox on parameterless chest");
            doc.Undo();
            doc.SetProperties(0, new Dictionary<string, string> { [contents] = "Weapon_Sword_070" });
            var exported = doc.Serialize(source);
            Require(exported.AsSpan().StartsWith("Yaz0"u8) == compressed, "Chest edit changed compression");
            var record = Byml.FromBinary(BotwMapDocument.Decode(exported)).GetMap()["Objs"].GetArray()[0].GetMap();
            Require(record["!Parameters"].GetMap()["DropActor"].GetString() == "Weapon_Sword_070", "Chest contents were not serialized at the native path");
            Require(!record["!Parameters"].GetMap().ContainsKey("ItemName"), "Invented ItemName was serialized");
            doc.Undo(); Require(!doc.Dirty && doc.Serialize(source).SequenceEqual(source.Bytes), "Contents undo failed lossless restoration");
            doc.Redo(); Require(doc.Properties(doc.Actors[0]).Single(p => p.Path == contents).Value == "Weapon_Sword_070", "Contents redo failed");
            doc.Undo();
            var added = doc.Add("FireSanctuary_TBox_Normal", "Dynamic", Vector3.Zero);
            Require(doc.Properties(added).Any(p => p.Path == contents), "New chest has no editable contents");
            doc.SetProperties(added.Index, new Dictionary<string, string> { [contents] = "Item_Ore_A" });
            var reloaded = new BotwMapDocument("D-5", [source with { Bytes = doc.Serialize(source) }]);
            Require(reloaded.Actors.Last().Properties.Single(p => p.Path == contents).Value == "Item_Ore_A", "New chest contents did not round trip");
            Require(reloaded.Actors.Last().Properties.Count(p => p.Type==BymlNodeType.Bool && p.Value=="false")==2,"New chest should serialize both native boolean defaults");
            string yaml = PhysicsTool.Desktop.BotwSectionYamlWindow.FormatYaml(doc.Serialize(source));
            Require(yaml.Contains("DropActor: Item_Ore_A") && yaml.Contains("IsInGround: false") && yaml.Contains("!u "), "Section YAML missing typed placement fields");
            string dir=Path.Combine(output,"yaml-"+Guid.NewGuid()), dump=Path.Combine(dir,"dump"), overlay=Path.Combine(dir,"overlay");
            var path=Path.Combine(dump,source.Relative); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Directory.CreateDirectory(overlay); File.WriteAllBytes(path,source.Bytes);
            var changed=BotwSectionYaml.Save(dump,overlay,"D-5","Dynamic",source,yaml);
            Require(changed.Bytes.AsSpan().StartsWith("Yaz0"u8)==compressed && BotwMapDocument.Decode(changed.Bytes).Take(4).SequenceEqual(binary.Take(4)) && File.ReadAllBytes(path).SequenceEqual(source.Bytes),"YAML save changed source format or dump");
            Require(new BotwMapDocument("D-5",[changed]).Actors.Count==2,"YAML actor insertion failed");
            try { BotwSectionYaml.Save(dump,overlay,"D-5","Dynamic",changed,"Objs: [not-an-actor]"); throw new ApplicationException("Invalid placements accepted"); } catch(Exception ex) when(ex is not ApplicationException) {}
            Require(File.ReadAllBytes(changed.Path).SequenceEqual(changed.Bytes),"Invalid YAML overwrote layer");
            var cleared=BotwSectionYaml.Save(dump,overlay,"D-5","Dynamic",changed,"{Objs: [], Rails: []}");
            Require(new BotwMapDocument("D-5",[cleared]).Actors.Count==0,"YAML removal failed");
            try { BotwSectionYaml.Save(dump,overlay,"D-5","Dynamic",changed,yaml); throw new ApplicationException("Stale source accepted"); } catch(IOException) {}
            doc.Undo(); doc.Undo(); Require(!doc.Dirty, "Add and contents undo left changes");
            var custom = doc.Add("CustomLootActor", "Dynamic", Vector3.One);
            Require(!doc.Properties(custom).Any(p => p.Path == contents), "Non-chest acquired contents");
            doc.SetActorChest(custom.Name, true);
            Require(doc.Properties(custom).Any(p => p.Path == contents), "Custom chest tag was ignored");
            doc.SetProperties(custom.Index, new Dictionary<string, string> { [contents] = "Item_Fruit_A" });
            Require(new BotwMapDocument("D-5", [source with { Bytes = doc.Serialize(source) }]).Actors.Last().Properties.Any(p => p.Path == contents && p.Value == "Item_Fruit_A"), "Custom chest contents failed serialization");

            var nativeRecord = Map(("HashId", new(0x49c0baa8u)), ("UnitConfigName", new("TBox_Field_Stone")),
                ("SRTHash", new(unchecked((int)381703693u))), ("!Parameters", Map(("DropActor", new("PutRupee_Silver")),
                    ("EnableRevival", new(false)), ("IsInGround", new(false)), ("SharpWeaponJudgeType", new(0)))));
            var nativeSource = source with { Bytes = Map(("Objs", new(new List<Byml> { nativeRecord }))).ToBinary(endian, 2) };
            var native = new BotwMapDocument("I-4", [nativeSource]);
            var fields = native.Properties(native.Actors[0]);
            Require(fields.Single(p => p.Path == contents).Value == "PutRupee_Silver" && !fields.Any(p => p.Path.EndsWith("/ItemName")), "Existing chest loot was duplicated or lost");
            native.SetProperties(0, fields.ToDictionary(p => p.Path, p => p.Value));
            Require(!native.Dirty, "Applying unchanged native chest properties changed the map");
            native.SetProperties(0, new Dictionary<string, string> { [contents] = "Item_Ore_A" });
            var saved = new BotwMapDocument("I-4", [nativeSource with { Bytes = native.Serialize(nativeSource) }]);
            Require(saved.Actors[0].Properties.Single(p => p.Path == contents).Value == "Item_Ore_A", "Existing DropActor edit failed");
            Require(saved.Actors[0].Properties.Where(p => p.Path != contents).SequenceEqual(fields.Where(p => p.Path != contents)), "Editing contents changed other chest parameters");
            var switchActor = doc.Add("LinkTagAnd", "Dynamic", new(2,3,4));
            var pairRoot = Byml.FromBinary(BotwMapDocument.Decode(doc.Serialize(source)));
            pairRoot.GetMap()["Objs"].GetArray()[0].GetMap()["LinksToObj"] = new(new List<Byml> {
                Map(("DefinitionName",new("BasicSig")), ("DestUnitHashId",new(switchActor.Hash))) });
            var pairSource = source with { Bytes = pairRoot.ToBinary(endian,2) };
            var pair = new BotwMapDocument("D-5",[pairSource]);
            pair.SetProperties(0,new Dictionary<string,string> { [contents]="Item_Ore_A" });
            var copies = pair.Duplicate([0,switchActor.Index]);
            var copied = copies.Select(i => pair.Actors[i]).ToArray();
            Require(pair.Actors.Select(a=>a.Hash).Distinct().Count()==pair.Actors.Count &&
                copied[1].Transform==switchActor.Transform && copied.All(a=>a.Layer=="Dynamic"),"Duplicate identity or transform");
            pair.Undo(); Require(pair.Actors.Count==doc.Actors.Count,"Group duplicate was not one undo");
            pair.Redo();
            pair.SetProperties(copies[0],new Dictionary<string,string> { [contents]="Item_Fruit_A" });
            var copyReload = new BotwMapDocument("D-5",[pairSource with {Bytes=pair.Serialize(pairSource)}]);
            Require(copyReload.Links.Contains((copied[0].Hash,copied[1].Hash)) && copyReload.Links.Contains((1u,switchActor.Hash)) &&
                copyReload.Actors[copies[0]].Properties.Single(p=>p.Path==contents).Value=="Item_Fruit_A" &&
                copyReload.Actors[0].Properties.Single(p=>p.Path==contents).Value=="Item_Ore_A","Duplicated group did not round trip independently");
            pair.Delete([copies[1]]);
            Require(!new BotwMapDocument("D-5",[pairSource with {Bytes=pair.Serialize(pairSource)}]).Links.Any(l=>l.Target==copied[1].Hash),"Dangling copy link");
            var tableRecord = Map(("HashId", new(2u)), ("UnitConfigName", new("TBox_Field_Gamble")), ("!Parameters", Map(("DropTable", new("Normal")))));
            var tableSource = source with { Bytes = Map(("Objs", new(new List<Byml> { tableRecord }))).ToBinary(endian, 2) };
            var table = new BotwMapDocument("D-5", [tableSource]);
            Require(!table.Properties(table.Actors[0]).Any(p => p.Path == contents) && table.Serialize(tableSource).SequenceEqual(tableSource.Bytes), "Gambling chest acquired invented fixed loot");
            Require(!doc.Properties(doc.Add("OctObj_Stone_TBox", "Dynamic", Vector3.Zero)).Any(p => p.Path == contents), "Octorok projectile was treated as a chest");
            var scripted = doc.Add("CustomGamblingChest", "Dynamic", Vector3.Zero);
            doc.SetActorChest(scripted.Name, true, true);
            Require(!doc.Properties(scripted).Any(p => p.Path == contents), "Scripted chest acquired fixed loot");
        }
        var actor = new VisualModelMesh(); var terrain = new VisualModelMesh(); var marker = new VisualModelMesh(); var addedMesh = new VisualModelMesh();
        Require(ModelGlRenderer.ReusableMeshIndices([actor, terrain, marker], [actor, addedMesh, terrain, marker]).SequenceEqual(new[] { 0, -1, 1, 2 }), "Actor insertion did not retain terrain/marker resources");
        Require(ModelGlRenderer.ReusableMeshIndices([actor, addedMesh, terrain, marker], [actor, terrain, marker]).SequenceEqual(new[] { 0, 2, 3 }), "Actor removal did not retain remaining resources");
        Require(ModelGlRenderer.ReusableMeshIndices([actor, actor], [actor, actor, actor]).SequenceEqual(new[] { 0, 1, -1 }), "Duplicate mesh references reused a GPU resource twice");
        Require(ModelGlRenderer.ReusableMeshIndices([actor], [new VisualModelMesh()]).Single() == -1, "Different mesh identity reused a GPU resource");

        string folder = Path.Combine(output, "native-edit-fixture");
        Directory.CreateDirectory(Path.Combine(folder, "Map", "MainField", "D-5"));
        Directory.CreateDirectory(Path.Combine(folder, "Actor"));
        File.WriteAllBytes(Path.Combine(folder, "Map", "MainField", "D-5", "D-5_Dynamic.smubin"),
            Map(("Objs", new(new List<Byml> { Map(("HashId", new(1u)), ("UnitConfigName", new("CustomLootActor"))) }))).ToBinary(Endianness.Little, 2));
        File.WriteAllBytes(Path.Combine(folder, "Actor", "ActorInfo.product.sbyml"),
            Map(("Actors", new(new List<Byml> { Map(("name", new("CustomLootActor")), ("profile", new("MapDynamicActive")),
                ("tags", Map(("tag9dc91bb3", new(true))))) }))).ToBinary(Endianness.Little, 2));
        var assets = BotwMapAssets.Load(new BotwMapSources([folder]), "D-5");
        Require(assets.Document.Properties(assets.Document.Actors[0]).Any(p => p.Path == contents), "ActorInfo TreasureBox tag was not loaded");
        var before = assets.BuildModel(); assets.Document.Add("LinkTagAnd", "Dynamic", Vector3.One); var after = assets.BuildModel();
        Require(ReferenceEquals(before.Meshes[0], after.Meshes[0]), "Adding an actor rebuilt an unchanged marker");
        assets.Document.Undo(); Require(ReferenceEquals(before.Meshes[0], assets.BuildModel().Meshes[0]), "Undo rebuilt an unchanged marker");
        Console.WriteLine("PASS: native DropActor contents, TreasureBox tags, gambling chests, false chest exclusion, endian/compression preservation, undo/redo and incremental mesh identity.");
    }
}
