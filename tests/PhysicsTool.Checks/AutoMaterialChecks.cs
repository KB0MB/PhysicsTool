using HKCLTool;

internal static class AutoMaterialChecks
{
    internal static void Run(string root)
    {
        if (!ToolboxAutoMaterialAnimation.IsAutomatic("Weapon_Sword_023_Auto_fts") ||
            !ToolboxAutoMaterialAnimation.IsAutomatic("Weapon_Bow_023_auto") ||
            ToolboxAutoMaterialAnimation.IsAutomatic("Weapon_Bow_023_Automatic")) throw new Exception("Auto track name matching");
        string[] variants = ["Chuchu_Plain_Junior", "Chuchu_Fire_Junior", "Chuchu_Ice_Junior"];
        if (ToolboxAutoMaterialAnimation.MatchesModel("Chuchu_Fire_Junior_Auto", variants[0], variants) ||
            !ToolboxAutoMaterialAnimation.MatchesModel("Chuchu_Plain_Junior_Auto", variants[0], variants) ||
            !ToolboxAutoMaterialAnimation.MatchesModel("Common_Auto", variants[0], variants))
            throw new Exception("Automatic animations crossed model variant boundaries.");
        var royalRoom = Path.Combine(root, "Model", "TwnObj_Village_Zora_A-21.sbfres");
        if (File.Exists(royalRoom))
        {
            var doc = new ToolboxBfresDocument(File.ReadAllBytes(royalRoom));
            var model = new ToolboxActorModel(doc, "TwnObj_Village_ZoraRoyalRoom_A_01", new());
            var mat = model.RestPose.Meshes.First(m => m.Name.EndsWith("__Mt_WaterFall_Middle_A")).Material.Botw!;
            float[] Read(string name, double frame)
            {
                model.AutoMaterials.Sample(frame / ToolboxActorAnimation.BaseFramesPerSecond);
                return mat.Parameters[name].ToArray();
            }
            foreach (string name in new[] { "tex_srt0", "tex_srt1", "tex_srt2" })
            {
                var first = Read(name, 25); var next = Read(name, 50);
                if (!first.Zip(next).Any(x => Math.Abs(x.First-x.Second) > .001f)) throw new Exception("Static first waterfall cycle: "+name);
                foreach (int cycle in new[]{1, 17, 39})
                {
                    var a = Read(name, cycle*125+25); var b = Read(name, cycle*125+50);
                    for (int i=0;i<a.Length;i++)
                        if (Math.Abs((b[i]-a[i])-(next[i]-first[i])) > .0001f ||
                            (name=="tex_srt0" && Math.Abs(a[i]-first[i]) > .0001f))
                            throw new Exception($"Waterfall failed to scroll: {name}, cycle {cycle}.");
                    if(name!="tex_srt0" && !a.Zip(first).Any(x=>Math.Abs(x.First-x.Second)>.001f))
                        throw new Exception("Waterfall lost its relative-repeat offset: "+name);
                }
                if (!Read(name, 5025).SequenceEqual(first)) throw new Exception("Outer waterfall loop did not reset: "+name);
            }
            Console.WriteLine("PASS: Royal Room waterfall scroll at early and late inner cycles and across the 5000-frame clip boundary.");
        }
        var shrineAnimations = Path.Combine(root, "Model", "DgnObj_DungeonEntrance_Animation.sbfres");
        if (File.Exists(shrineAnimations))
        {
            var source = new ToolboxBfresDocument(File.ReadAllBytes(shrineAnimations));
            foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "Model"), "DgnObj_DungeonEntrance_A-*.sbfres"))
            {
                var doc = new ToolboxBfresDocument(File.ReadAllBytes(file));
                if (!doc.Models.Any(m => (string)m.Name == "DgnObj_DungeonEntrance_B_01")) continue;
                var model = new ToolboxActorModel(doc, "DgnObj_DungeonEntrance_B_01", new());
                model.AutoMaterials.PlayState(source, "DgnObj_DungeonEntrance_A_01_OpenWait", []);
                var glow = model.RestPose.Meshes.First(m => m.Name.EndsWith("__Mt_DgnObj_DungeonEntrance_A_02")).Material.Botw!;
                var color = glow.Parameters["const_color0"];
                if (Math.Abs(color[0]-.007f)>.00001f || Math.Abs(color[1]-.2f)>.00001f || color[2]!=1)
                    throw new Exception("Activated shrine lost the native blue material state.");
                float start = glow.Parameters["const_value3"][0];
                model.AutoMaterials.Sample(1);
                if (!model.AutoMaterials.HasTracks || start == glow.Parameters["const_value3"][0])
                    throw new Exception("Native shrine state animation did not advance.");
                Console.WriteLine("PASS: native activated shrine color and animated material state.");
            }
        }
        var chuchuFile = Path.Combine(root, "Model", "Enemy_Chuchu_Junior.sbfres");
        if (File.Exists(chuchuFile))
        {
            var doc = new ToolboxBfresDocument(File.ReadAllBytes(chuchuFile));
            if (doc.Resource is Syroot.NintenTools.Bfres.ResFile wii)
            {
                var native = wii.Models[variants[0]].Materials["Mt_Body"];
                var original = new VisualModelMesh();
                BotwPreviewMaterial.Apply(native, original, new(), null, null);
                var model = new ToolboxActorModel(doc, variants[0], new());
                model.AutoMaterials.Sample(1);
                var body = model.RestPose.Meshes.First(m => m.Name.EndsWith("__Mt_Body")).Material.Botw!;
                foreach (string key in new[] { "const_value0", "const_value4" })
                    if (!original.Material.Botw!.Parameters[key].SequenceEqual(body.Parameters[key]))
                        throw new Exception("Plain Chuchu inherited another variant's " + key);
                Console.WriteLine("PASS: native Plain Chuchu keeps its own material parameters.");
            }
        }
        foreach (var name in new[] { "Weapon_Sword_023", "Weapon_Bow_023" })
        {
            var file = Path.Combine(root, "Model", name + ".sbfres");
            var document = new ToolboxBfresDocument(File.ReadAllBytes(file));
            var warnings = new List<string>();
            var model = new ToolboxActorModel(document, name, new(), warnings: warnings);
            if (!model.AutoMaterials.HasTracks) throw new Exception("Missing auto tracks: " + name);
            if (warnings.Any(w => w.StartsWith("Auto material"))) throw new Exception(string.Join("; ", warnings));
            var materials = model.RestPose.Meshes.Select(m => m.Material.Botw).Where(m => m != null).ToArray();
            float[] Snapshot() => materials.SelectMany(m => m!.Parameters.OrderBy(p => p.Key).SelectMany(p => p.Value)).ToArray();
            model.AutoMaterials.Sample(0); var initial = Snapshot();
            model.AutoMaterials.Sample(1); var next = Snapshot();
            if (initial.SequenceEqual(next)) throw new Exception("Static auto tracks: " + name);
            model.AutoMaterials.Sample(0);
            if (!initial.SequenceEqual(Snapshot())) throw new Exception("Non-deterministic reset");
            if (name == "Weapon_Bow_023")
            {
                var material = model.RestPose.Meshes.First(m => m.Name.EndsWith("__Mt_Weapon_Bow_023")).Material.Botw!;
                if (Math.Abs(material.Parameters["const_value0"][0] - 10) > .001f) throw new Exception("Wrong bow baseline");
                model.AutoMaterials.Sample(52.5 / 30);
                if (Math.Abs(material.Parameters["const_value0"][0] - 20) > .001f) throw new Exception("Wrong bow cubic key");
                model.AutoMaterials.Sample(10);
                if (!initial.SequenceEqual(Snapshot())) throw new Exception("Bow loop boundary");
            }
            Console.WriteLine($"PASS {name}: auto selection, shader parameter and texture SRT evaluation, deterministic sampling ({(document.IsSwitch ? "Switch" : "Wii U")}).");
        }
        var pack = Path.Combine(root, "Actor", "Pack", "Weapon_Bow_023.sbactorpack");
        if (File.Exists(pack))
        {
            using var scene = BotwActorScene.Load(pack, [root]);
            if (!scene.HasAutomaticMaterials) throw new Exception("Actor dropped auto materials");
            var mesh = scene.CurrentModel.Meshes.First(m => m.Name.EndsWith("__Mt_Weapon_Bow_023"));
            var before = mesh.Material.Botw!.Parameters["const_value0"][0];
            var vertices = mesh.Vertices;
            scene.AdvanceAutomaticMaterials(1);
            if (before == mesh.Material.Botw.Parameters["const_value0"][0] || !ReferenceEquals(vertices, mesh.Vertices)) throw new Exception("Material-only update failed");
            Console.WriteLine("PASS standalone actor materials advance without skeletal posing or vertex uploads.");
        }
    }
}
