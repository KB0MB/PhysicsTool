using System.Buffers.Binary;
using System.Numerics;
using HKCLTool;
using PhysicsTool.Desktop.Rendering;
using ZstdSharp;
using Res = Syroot.NintenTools.NSW.Bfres;

internal static class TotkMaterialChecks
{
    internal static void InspectMap(string root,IEnumerable<string> actors)
    {
        foreach(var name in actors)
        {
        if (name.EndsWith(".esetb.byml.zs",StringComparison.Ordinal))
        {
            var data=PhysicsTool.Core.BphscDocument.ReadResource(Path.Combine(root,"Effect",name),[root]);
            var effect=BymlLibrary.Byml.FromBinary(data).GetMap();
            var sets = effect["Esets"].GetArray();
            Require(sets.Count > 0 && effect.ContainsKey("PtclBin"), "Missing emitter sets or particle binary");
            Console.WriteLine($"Effect {name}: {sets.Count} emitter sets; {effect["PtclBin"].Type} particle data; {effect["Textures"].GetArray().Count} textures.");
            foreach (var set in sets) Console.WriteLine("Effect name: "+set.GetString());
            continue;
        }
        if (name.EndsWith(".bcett.byml.zs",StringComparison.Ordinal))
        {
            var map=BymlLibrary.Byml.FromBinary(PhysicsTool.Core.BphscDocument.ReadResource(Path.Combine(root,"Banc","MainField",name),[root])).GetMap();
            foreach(var a in map["Actors"].GetArray().Where(a=>a.GetMap()["Gyaml"].GetString().Contains("Water") || a.GetMap()["Gyaml"].GetString().Contains("Whirling") || a.GetMap()["Gyaml"].GetString().Contains("Sludge") || a.GetMap()["Gyaml"].GetString().StartsWith("FldObj_Tar_") || a.GetMap()["Gyaml"].GetString() == "Enemy_LikeLike_Tar"))
                Console.WriteLine(a.ToYaml());
            continue;
        }
        var loops=new List<ToolboxAutoMaterialAnimation>();
        var resources=new BotwActorResources(Path.Combine(root,"Pack/Actor",name+".pack.zs"),[root]);
        resources.PrepareTotkStrings();
        foreach(var library in resources.Models.Select(m=>m.Resource).Concat(resources.AnimationResources).Distinct()) if(resources.ReadModel(library) is {} bytes &&
            new ToolboxBfresDocument(bytes).Resource is Res.ResFile nx)
        {
            Console.WriteLine(library+": "+string.Join(", ",nx.MaterialAnims.Select(a=>a.Name)));
            foreach(var material in nx.Models.SelectMany(m=>m.Materials))
            {
                var shader=material.ShaderAssign;
                Console.WriteLine("Bindings "+material.Name+" "+string.Join(" ",shader.SamplerAssigns.Select((s,i)=>shader.SamplerAssignDict.GetKey(i)+":"+s)));
                Console.WriteLine("Arrays "+string.Join(" ",shader.ShaderOptions.Select((s,i)=>shader.ShaderOptionDict.GetKey(i)+":"+s).Where(s=>s.Contains("array"))));
            }
            if (name=="DgnObj_ZonauShrineEntrance_A_01") {
                Console.WriteLine("Skeletal clips: "+string.Join(", ",nx.SkeletalAnims.Select(a=>a.Name)));
                Console.WriteLine("Visibility clips: "+string.Join(", ",nx.BoneVisibilityAnims.Select(a=>a.Name)));
                Console.WriteLine("Shape clips: "+string.Join(", ",nx.ShapeAnims.Select(a=>a.Name)));
                foreach(var m in nx.Models) foreach(var s in m.Shapes)
                    Console.WriteLine($"Shape {s.Name}: {string.Join(',',m.VertexBuffers[s.VertexBufferIndex].Attributes.Select(a=>a.Name))}");
                foreach(var a in nx.MaterialAnims.Where(a=>a.Name.Contains("OnWait") || a.Name.Contains("OffWait"))) foreach(var t in a.MaterialAnimDataList)
                    Console.WriteLine($"{a.Name}/{t.Name}: {string.Join(',',t.ParamAnimInfos.Select(p=>p.Name))}");
            }
            foreach(var mat in nx.Models.SelectMany(m=>m.Materials).Where(m=>m.Name.Contains("Eyeball")))
            {
                var a=mat.ShaderAssign;
                Console.WriteLine(mat.Name+" bindings: "+string.Join("; ",a.SamplerAssigns.Select((s,i)=>a.SamplerAssignDict.GetKey(i)+"="+s)));
                Console.WriteLine("Textures: "+string.Join("; ",mat.TextureRefs.Select((s,i)=>mat.SamplerDict.GetKey(i)+"="+s)));
            }
            foreach(var a in nx.MaterialAnims.Where(a=>ToolboxAutoMaterialAnimation.IsAutomatic(a.Name) || a.Name==name || a.Name.EndsWith("_Anim")))
            {
                Console.WriteLine($"Clip {a.Name}: {a.FrameCount} frames, flags {a.Flags} ({(uint)a.Flags})");
                foreach(var mt in a.MaterialAnimDataList)
                    foreach(var p in mt.ParamAnimInfos.Where(p=>p.FloatCurveCount>0))
                    {
                        var c=mt.Curves[p.BeginCurve];
                        Console.WriteLine($"  {mt.Name}/{p.Name}: {c.StartFrame}..{c.EndFrame} delta={c.Delta} scale={c.Scale} flags={c.SourceFlags:X}");
                    }
            }
        }
        int retreatFrames = name switch {
            "TwnObj_Village_ZoraWaterFall_A_04" or "TwnObj_Village_ZoraWaterFall_A_05" or "TwnObj_Village_Zora_Retreat_B_01" => 300,
            "TwnObj_Village_ZoraWaterFallBottom_A_04" or "TwnObj_Village_ZoraWaterFallBottom_A_05" => 600,
            "TwnObj_Village_ZoraRoyalRoom_A_01_02" => 3000,
            _ => 0
        };
        var model=PhysicsTool.Core.ShrineSceneAssets.LoadModel(Path.Combine(root,"Pack/Actor",name+".pack.zs"),root,new(),[],default,animations:loops);
        if (name is "TwnObj_HyruleCastle_A_01" or "TwnObj_HyruleCastle_Battle_A_01")
        {
            var pane = model.Meshes.First(m=>m.Name.EndsWith("__Mt_Glass_HyruleCastleInsideRoyalWindow_A")).Material.Totk!;
            bool exterior = name == "TwnObj_HyruleCastle_A_01";
            Require(pane.Integers["totkRoyalGlass"] == (exterior ? 1 : 2) && pane.IsTranslucent == exterior &&
                pane.Textures[pane.Integers["totkAlbedoSource"]]!.Name.EndsWith("Window_A_Alb"), "Wrong castle glass: "+name);
            if (exterior)
                foreach (string surface in new[]{ "Mt_Builparts_BridgeHyruleStone_A", "Mt_Rock_HyruleCastleWall_A" })
                {
                    var mat = model.Meshes.First(m=>m.Name.EndsWith("__"+surface)).Material.Totk!;
                    Require(mat.Integers["totkLayerMode"] == 6 && mat.Integers["totkCliffLayer"] == 2 &&
                        mat.Integers["totkLayerNormal"] == 3 && mat.Options["o_texture2_texcoord"] == 1 &&
                        mat.Options["o_texture3_texcoord"] == 1 && mat.Integers["totkTextureMapping2"] == mat.Integers["totkTextureMapping3"] &&
                        mat.Vectors["totkTextureSrt2"] == mat.Vectors["totkTextureSrt3"] && !mat.IsTranslucent, "Lost weathering: "+surface);
                }
        }
        if (name == "TwnObj_HyruleCastle_A_02")
        {
            var stain = model.Meshes.First(m=>m.Name.EndsWith("__Mt_Wall_HyliaLeaking_A")).Material.Totk!;
            Require(!TotkShaderSource.Supports(stain) && stain.IsTranslucent && stain.Integers["totkForceOpaqueOutput"] == 0 &&
                stain.Integers["totkTransparencySource"] == 0, "Lost wall decal coverage");
        }
        if (name == "Enemy_PhantomGanon")
        {
            var skin = model.Meshes.First(m=>m.Name.EndsWith("__Mt_Skin")).Material.Totk!;
            Require(skin.Integers["totkSoul"] == 1 && skin.Integers["totkAoOutput"] == 6 &&
                skin.Textures[6]!.Name.EndsWith("_AO") && skin.Integers["totkEmissionSource"] < 0, "Skin AO was treated as light");
            var stone = model.Meshes.First(m=>m.Name.EndsWith("__Mt_SecretStone_Darkness_B")).Material.Totk!;
            Require(stone.Integers["totkSoul"] == 2 && stone.Integers["totkNormalSource"] == 5 &&
                stone.Integers["totkEmissionSource"] < 0, "Stone distortion map was treated as light");
        }
        if (resources.KorokPalette.HasValue || name.StartsWith("BackseatKorok_", StringComparison.Ordinal))
        {
            var body = model.Meshes.Single(m => m.Name.EndsWith("__Mt_Korogu_Body")).Material.Totk!;
            var nose = model.Meshes.Single(m => m.Name.EndsWith("__Mt_Korogu_Nose")).Material.Totk!;
            var face = model.Meshes.Single(m => m.Name.EndsWith("__Mt_Korogu_Face"));
            Require(body.Integers["totkKorok"] == 1 && nose.Integers["totkKorok"] == 1 &&
                body.Vectors["p_const_color0"] == nose.Vectors["p_const_color0"] &&
                body.Vectors["p_const_color1"] == nose.Vectors["p_const_color1"] &&
                body.Vectors["p_const_color1"] != body.Vectors["p_const_color0"], "Missing Korok palette: " + name);
            Require(face.Material.Totk!.Integers["totkKorok"] == 2 &&
                face.Material.Totk.Integers["totkAlphaTestEnabled"] == 1, "Incorrect Korok mask: " + name);
            if (resources.KorokPalette.HasValue)
            {
                // The nine masks have very different proportions. Compare the assembled
                // parts with the corresponding one-piece model, allowing for idle pose.
                var mask = int.Parse(resources.Models.Single(p => p.BindBone == "Head").Model[^3..]);
                var baked = PhysicsTool.Core.ShrineSceneAssets.LoadModel(
                    Path.Combine(root, "Pack/Actor", $"BackseatKorok_{mask}.pack.zs"),root,new(),[],default);
                foreach (string suffix in new[] { "__Mt_Korogu_Face", "__Mt_Korogu_Nose" })
                {
                    var placed = model.Meshes.Single(m => m.Name.EndsWith(suffix)).Vertices;
                    var expected = baked.Meshes.Single(m => m.Name.EndsWith(suffix)).Vertices;
                    for (int axis = 0; axis < 3; axis++)
                        Require(Math.Abs(placed.Where((_,i) => i%8 == axis).Average() -
                            expected.Where((_,i) => i%8 == axis).Average()) < .06f, "Incorrect Korok socket: " + name);
                }
            }
            if (name == "Npc_kokiri004")
                Require(face.Name.Contains("Face_M_008") && model.Meshes.Any(m => m.Name.Contains("Plant_L")) &&
                    Math.Abs(body.Vectors["p_const_color0"].X - .15f) < .001f, "Wrong shopkeeper parts or color key");
            if (name == "BackseatKorok_0")
            {
                var fly = PhysicsTool.Core.ShrineSceneAssets.LoadModel(Path.Combine(root,"Pack/Actor",name+".pack.zs"),root,new(),[],default,flyingKorok:true);
                Require(!model.Meshes.Any(m => m.Name.StartsWith("Leaf_L_")) &&
                    fly.Meshes.Single(m => m.Name.StartsWith("Leaf_L_")).Vertices.Where((_,i) => i%8 == 1).Min() > 1.2f,
                    "Parasol should be above flying Koroks only");
            }
        }
        if (name is "Item_Plant_I" or "Item_Plant_J")
            Require(model.Meshes.Any(m => m.Material.Totk is {} t && t.Integers["totkLamp"] == 2 &&
                t.Scalars["totkEmissionStrength"] is > 0 and < 10), "Flower glow must not clip to white");
        if (name == "TwnObj_Village_Korok_DekuTree_A_01")
        {
            var bark = model.Meshes.Where(m => m.Name.Contains("TunkMossBlend")).ToArray();
            Require(bark.Length > 0 && bark.All(m => m.Material.Totk is {} t && t.Integers["totkLayerMode"] == 5 &&
                t.Integers["totkLayerNormal"] == 3 && t.Textures[2]?.Name == "CmnTex_Plant_Moss_A_Alb"), "Missing Deku moss layer");
            Require(model.Meshes.Any(m => m.Material.Totk is {} t && t.Integers["totkLeafTransmission"] == 1 &&
                t.Integers["totkTransparencySource"] == 3), "Leaf transmission must be independent of cutout");
        }
        if (name == "TwnObj_Village_KorokDekuTreeLightBean_A_01")
            Require(model.Meshes.Any(m => m.Material.Totk is {} t && t.Integers["totkLamp"] == 1 &&
                t.Scalars["totkEmissionStrength"] == 3 && t.Integers["totkEmissionIsMask"] == 0), "Incorrect light bean emission");
        if (name is "FldObj_DesertRuin_A_02" or "TwnObj_GerudoWaterwayBlock_A_01")
            Require(model.Meshes.Count > 0 && model.Meshes.All(mesh => mesh.Material.Totk is {} stone &&
                !TotkShaderSource.Supports(stone) && mesh.Texture?.Name.EndsWith("_Alb") == true &&
                mesh.NormalTexture != null && mesh.NormalTexture != mesh.Texture), "Missing field masonry or normal map: " + name);
        if (name is "FldObj_CliffSnowLargeWall_D_03" or "FldObj_DeathMtHardLava_A_01" or "FldObj_DeathMtHardLavaFall_A_03")
        {
            var surface = model.Meshes.Single(mesh => mesh.Name.Contains(name.Contains("Snow") ? "Cliff_A_Bld02" : "Mt_Rock_Hard_A")).Material.Totk!;
            Require(surface.Integers["totkCliffLayer"] == 2 && surface.Integers["totkLayerNormal"] == 3 &&
                surface.Integers["totkCliffHeightLayers"] == (name.Contains("Snow") ? 3 : 1), "Invalid coat textures: " + name);
        }
        if (name is "TwnObj_Gerudo_Light_A_01" or "TwnObj_Village_HatenoLamp_A_01" or
            "TwnObj_Village_FishingLamp_A_01" or "TwnObj_City_GoronLight_B_01")
        {
            var lamp = model.Meshes.Single(mesh => mesh.Material.Totk?.Integers["totkLamp"] == 1).Material.Totk!;
            bool window = name.Contains("Gerudo") || name.Contains("Hateno");
            var pattern = lamp.Textures[lamp.Integers["totkEmissionSource"]]!;
            Require(lamp.Scalars["totkEmissionStrength"] == lamp.Scalars[window ? "p_const_value0" : "p_const_value2"] &&
                (lamp.Integers["totkEmissionIsMask"] == 1) == pattern.Name.EndsWith("_Emm"), "Incorrect light graph: " + name);
        }
        if (name == "FldObj_Coral_A_01")
            Require(model.Meshes.Count > 0 && model.Meshes.All(mesh => mesh.Material.Totk?.Integers["totkPaintedSurface"] == 1),
                "Coral requires vertex pigments");
        if (name is "FldObj_CliffZora_A_01" or "FldObj_CliffZora_A_02")
        {
            var coat = model.Meshes.Single(ModelGlRenderer.GroundCoat);
            var colors = coat.Material.Totk!.VertexColors;
            Require(colors.Any(c => c.W == 0) && colors.Any(c => c.W == 1), "Missing painted cliff boundary");
            Require(!model.Meshes.Where(m => m.Name.Contains("PrecipiceCliff")).Any(ModelGlRenderer.GroundCoat),
                "Rock-only overlay included in terrain border");
            Console.WriteLine($"PASS: {name} uses the painted ground border, independent of the rock decal.");
        }
        if (name == "FldObj_CliffAkkare_A_06")
        {
            var layers = model.Meshes.Select(mesh => mesh.Material.Totk)
                .Where(m => m?.Integers["totkLayerMode"] == 1)
                .Select(m => m!.Integers["totkCliffHeightLayers"]).ToHashSet();
            Require(layers.SetEquals([0, 1]), "Expected terrain height on the grass only, not the rock normals.");
        }
        if (name == "Enemy_LikeLike_Tar")
        {
            Require(model.Meshes.Count == 4 && model.Meshes.All(m => m.Name.EndsWith("__Mt_Sludge") || m.Name.EndsWith("__Mt_Teeth")),
                "Tar armor and bare body should not render together");
            Console.WriteLine("PASS: armored state uses sludge and teeth without the bare body.");
        }
        if (name == "DgnObj_ZonauShrineEntrance_A_01")
        {
            var aura = model.Meshes.Single(m => m.Name.Contains("WarpHole_BackAura")).Material.Totk!;
            Require(aura is { IsSeal: true, DepthWrite: false } && aura.Integers["totkCoplanarSeal"] == 1,
                "Doorway glow must be a depth-biased overlay");
        }
        string Parameters() => string.Join(';',model.Meshes.SelectMany(mesh=>mesh.Material.Totk?.Parameters.Values.AsEnumerable()??[]).SelectMany(v=>v));
        if (retreatFrames > 0)
        {
            string Sample(double t) { foreach (var loop in loops) loop.Sample(t); return Parameters(); }
            string start = Sample(0);
            double duration = retreatFrames / ToolboxActorAnimation.BaseFramesPerSecond;
            Require(start != Sample(1) && start != Sample(duration / 2) && start == Sample(duration),
                $"Unexpected retreat animation period for {name}");
            string? feature = name switch {
                "TwnObj_Village_Zora_Retreat_B_01" => "totkIceSheen",
                "TwnObj_Village_ZoraRoyalRoom_A_01_02" => "totkPoolWaves",
                _ when name.Contains("WaterFall_A_") => "totkCascadeLayers",
                _ => null
            };
            if (feature != null)
            {
                var mat = model.Meshes.Single(m => m.Material.Totk?.Integers.GetValueOrDefault(feature) == 1).Material.Totk!;
                string[] keys = feature == "totkIceSheen" ? ["totkTextureSrt4"] : ["totkTextureSrt1","totkTextureSrt2"];
                var initial = keys.Select(k => mat.Vectors[k]).ToArray();
                var baseSrt = mat.Vectors.GetValueOrDefault("totkTextureSrt3");
                Sample(1);
                Require(keys.Select((k,i) => mat.Vectors[k] != initial[i]).All(v => v), "Stationary layer: " + name);
                if (feature == "totkIceSheen")
                    Require(baseSrt.X != 0 && baseSrt.Y != 0 && mat.Vectors["totkTextureSrt3"] == baseSrt, "Ice base moved");
                Console.WriteLine($"Layer timing: {feature}, {initial[0]} -> {mat.Vectors[keys[0]]}, base={baseSrt}, strength={mat.Scalars.GetValueOrDefault("p_const_value1")}");
                Sample(0);
            }
            Console.WriteLine($"PASS: {name} retreat preview, {duration}s loop.");
        }
        if (name == "SkyObj_WaterFall_A_26")
        {
            var mat = model.Meshes.Single().Material.Totk!;
            Vector4 Flow(double seconds)
            {
                foreach (var controller in loops) controller.Sample(seconds);
                return mat.Vectors["totkTextureSrt0"];
            }
            var start = Flow(0);
            Require(loops.Count == 1 && Flow(.25) != start && Flow(150.0 / ToolboxActorAnimation.BaseFramesPerSecond) == start,
                "Sky waterfall did not bind the ASInfo WaterFall_A_03 loop");
        }
        if (name == "TwnObj_CloverCompany_A_01")
            Require(model.Meshes.Count > 0 && !model.Meshes.Any(m => m.Name.EndsWith("__Mt_Inside")), "Tent interior volume still drawn");
        if (name == "Enemy_Golem_Fort_A")
        {
            PhysicsTool.Core.ShrineSceneAssets.ApplySurfaceState(name, model);
            var boards = model.Meshes.Where(m => m.Name.Contains("Mt_Scaffold_A") || m.Name.Contains("Mt_Bone")).ToArray();
            Require(boards.Length >= 2 && boards.All(m => m.Material.Totk!.Parameters["p_miasma_ratio"] is [0f]),
                "Surface fort still has active Gloom");
        }
        var before=Parameters();
        if(name is "FldObj_WaterFallBottomLanayru_A_08" or "SkyObj_WaterFallBottom_A_01")
        {
            var foam = model.Meshes.Single(m=>m.Material.Totk?.Integers.GetValueOrDefault("totkFoamProxy")==1).Material.Totk!;
            System.Numerics.Vector4 At(double seconds) { foreach(var loop in loops) loop.Sample(seconds); return foam.Vectors["totkTextureSrt0"]; }
            var first=At(0);
            int frames = name.StartsWith("SkyObj_") ? 250 : 200;
            Require(foam.IsTranslucent && !foam.DepthWrite && first!=At(1) && first==At(frames/30.0),
                "Splash skirt should animate and loop with the authored B-albedo track");
            Console.WriteLine("PASS: animated translucent splash skirt, including its loop boundary.");
        }
        if(name=="TwnObj_Village_ZoraWaterFallBottom_A_01")
        {
            var foam=model.Meshes.Single(m=>m.Name.Contains("WaterFallBottom_Middle")).Material.Totk!;
            var initial=foam.Vectors["totkTextureSrt0"];
            foreach(var loop in loops) loop.Sample(1);
            Require(foam.IsTranslucent && !foam.DepthWrite && foam.Vectors["totkTextureSrt0"]!=initial,
                $"Waterfall foam: translucent={foam.IsTranslucent}, depth={foam.DepthWrite}, srt0={initial} -> {foam.Vectors["totkTextureSrt0"]}, options={foam.Options.GetValueOrDefault("o_texcoord0_srt",-1)}, param={foam.Parameters.ContainsKey("p_tex_srt0")}");
            Console.WriteLine("PASS: waterfall base uses moving transparent foam.");
        }
        if(name=="FldObj_SludgeFallBottom_A_02")
        {
            Vector2 Offset(string layer, double frame)
            {
                foreach (var loop in loops) loop.Sample(frame / ToolboxActorAnimation.BaseFramesPerSecond);
                var uv = model.Meshes.First(m => m.Name.EndsWith("__" + layer)).Material.Totk!.Vectors["totkTextureSrt0"];
                return new(uv.Z, uv.W);
            }
            foreach (var layer in new[] { "Mt_Sludge", "Mt_SludgeCover", "Mt_SludgeSeal", "Mt_SludgeEdge" })
            {
                Require(Offset(layer,0) != Offset(layer,30), "Stationary layer: " + layer);
                foreach (int end in new[] { 60, 360, 7200, 14400 })
                {
                    var delta = Offset(layer,end) - Offset(layer,end-.01);
                    delta -= new Vector2(MathF.Round(delta.X), MathF.Round(delta.Y));
                    Require(delta.Length() < .001f, $"UV jump on {layer} at {end}: {delta}");
                }
            }
            Require(Offset("Mt_Sludge",150) == Offset("Mt_SludgeSeal",150), "Sludge seal out of sync");
            Console.WriteLine("PASS: four sludge layers move continuously across subloops and two parent loops.");
        }
        if(name=="FldObj_Tar_S_04")
        {
            float[] Pose(double t) {
                foreach(var loop in loops) loop.Sample(t);
                return model.Meshes.SelectMany(m=>m.Material.Totk!.Parameters["p_tex_srt1"]).ToArray();
            }
            var first=Pose(0);
            Require(!first.SequenceEqual(Pose(240)) && first.SequenceEqual(Pose(480)), "Tar did not retain its 14,400-frame native loop");
        }
        if(name=="FldObj_WaterFallLanayru_A_07")
        {
            var seal=model.Meshes.Single(m=>m.Name.Contains("__Mt_WaterSurfaceSeal_A__"));
            var placed = new VisualModelData();
            PhysicsTool.Core.ShrineSceneAssets.AddMesh(placed,seal,Matrix4x4.Identity,"water");
            var flow=placed.Meshes.Single().Material.Field?.Flow ?? throw new Exception("Inlet animation lost during placement");
            var uv=flow.MeshUv ?? throw new Exception("Inlet has no attached UVs");
            var sorted=Enumerable.Range(0,uv.Length).OrderBy(i=>seal.Vertices[i*8+2]).ToArray();
            int count = Math.Max(1,sorted.Length/10);
            Vector2 Mean(IEnumerable<int> seq)=>seq.Aggregate(Vector2.Zero,(sum,i)=>sum+uv[i])/count;
            Vector2 inletToLip=Mean(sorted.TakeLast(count))-Mean(sorted.Take(count));
            Vector2 Shift(double t) {
                foreach(var loop in loops) loop.Sample(t);
                return new(flow.First[4],flow.Second[5]);
            }
            var start=Shift(0);
            var motion=start-Shift(1);
            Require(Vector2.Dot(motion,inletToLip)>0 && Math.Abs(motion.X+.4)<.002 && Math.Abs(motion.Y+.3)<.002,
                $"Unexpected authored inlet motion {motion}, expected toward {inletToLip}");
            var boundary=Shift(100);
            Require(Vector2.Distance(Shift(99.999),boundary)<.001f && Vector2.Distance(Shift(100.001),boundary)<.001f &&
                Vector2.Distance(Shift(101)-boundary,-motion)<.002f && Shift(200)==start, "Inlet repeat discontinuity");
            Console.WriteLine($"PASS: A_07 surface flows toward lip at {motion} UV/s and retains its 6000-frame loop.");
        }
        if(name=="FldObj_WaterFallLanayru_A_08")
        {
            var m=model.Meshes[0].Material.Totk!;
            foreach (double t in new[]{0, 1, 9.99999, 10, 10.00001})
            {
                foreach(var loop in loops) loop.Sample(t);
                var value=m.Vectors["totkTextureSrt0"]; var native=m.Parameters["p_tex_srt0"];
                Require(Math.Abs(value.Z-native[4])<1e-5 && Math.Abs(value.W-native[5])<1e-5,"Waterfall UV translation differs from native matrix");
                Console.WriteLine($"UV at {t:F5}s: {value}");
            }
        }
        foreach(var loop in loops) loop.Sample(.45);
        Console.WriteLine($"{name}: {loops.Count} auto controllers; animated parameters changed: {before!=Parameters()}");
        foreach(var mesh in model.Meshes)
        {
            var m=mesh.Material.Totk;
            Console.WriteLine(name+"/"+mesh.Name+" base="+mesh.Texture?.Name+" shader="+(m==null?"basic":TotkShaderSource.Supports(m)?"native":"preview"));
            if(m==null)continue;
            if (name == "AsbObj_RockParts_C_S_01")
                Require(!TotkShaderSource.Supports(m) && m.Textures[m.Integers["totkAlbedoSource"]]?.Name == "MaterialAlb",
                    "Terrain rock must use field lighting without the native Gloom overlay.");
            if (name is "Obj_TreePalmBeach_A_01" or "Obj_TreeBroadleaf_A_L" or "Obj_TreeConiferous_A_Snow_01" &&
                m.Integers["totkMaterialBehavior"] == 105)
                Require(m.Integers["totkNormalSource"] == 2 &&
                    m.Integers["totkTransparencySource"] == (name.Contains("Palm") ? 1 : 5),
                    "Lumberjack leaf mask and normal must resolve independently: " + name);
            if (name is "Obj_TreeWhiteBirch_A_02" or "Obj_TreeConiferous_A_Snow_02" && m.Integers["totkMaterialBehavior"] == 105)
            {
                int mask = m.Integers["totkTransparencySource"];
                Require(m.Integers["totkAlphaTestEnabled"] == 1 && mask == 5 && m.Textures[mask] != null,
                    "Foliage must use the branch mask instead of the normal map.");
            }
            if (name is "FldObj_HoleWhirlingWaves_A_03" or "FldObj_HoleWhirlingWaves_A_04")
                Require(m.Integers["totkWhirlpool"] == 1 && m.IsTranslucent && before!=Parameters(), "Whirlpool flow material");
            if (name == "FldObj_WaterFallBottom_A_01")
                Require(m.Integers["totkImpactFoam"] == 1 && m.IsTranslucent && !m.DepthWrite, "Waterfall splash coverage");
            if (name == "TwnObj_Village_ZoraPillar_A_02" && m.Textures.Any(t=>t?.Name.EndsWith("_Emm")==true))
                Require(m.Integers["totkInlayMask"] == 1 && m.Textures[m.Integers["totkEmissionSource"]]?.Name.EndsWith("_Emm")==true,
                    "Pillar must emit through its authored pattern, not its distortion noise.");
            if (name == "TwnObj_Village_ZoraBridge_B_01" && m.Textures.Any(t=>t?.Name.EndsWith("_Mtl")==true))
                Require(m.Integers["totkMetalMap"] == 1 && m.Integers["totkMetalSource"] != m.Integers["totkNormalSource"],
                    "Bridge metal trim must not use normal XY.");
            if (name=="TwnObj_Village_ZoraPillar_B_06")
                Require(m.Textures[m.Integers["totkEmissionSource"]]?.Name.EndsWith("_Emc")==true && m.Integers["totkLayerMode"]==3,"Zora pillar emission or stone layer");
            if (name=="FldObj_RockZoraCliffWall_A_05")
            {
                Require(m.Integers["totkLayerMode"]==1 && m.Integers["totkLayerNormal"]>=0 && m.Textures[1]!=m.Textures[3],"Cliff array slices were collapsed");
                Require(m.Integers["totkCliffHeightLayers"]==3, "Both terrain layers should supply height.");
            }
            if (name=="FldObj_RockZoraCliff_A_16" && m.Options.GetValueOrDefault("o_expression_pre_normal")==2198177499)
                Require(m.Integers["totkCliffLayer"]==2 && m.Integers["totkNormalSource"]==1 && m.Integers["totkLayerNormal"]==3,"Reordered cliff samplers");
            if (name=="Npc_Zora003_Venom" && mesh.Name.Contains("BodySkin")) {
                Require(m.Integers["totkEmissionEnabled"]==0 && m.Textures[m.Integers["totkAlbedoSource"]]?.Name.EndsWith("_Alb")==true,
                    "Poisoned skin must not emit the packed tar mask.");
            }
            if(name.Contains("RockZoraRelief")) {
                var depths=mesh.Vertices.Where((_,i)=>i%8==2).ToArray();
                Console.WriteLine($"Relief Z: {depths.Min()}..{depths.Max()}, planes {string.Join(',',depths.GroupBy(x=>MathF.Round(x,4)).OrderByDescending(g=>g.Count()).Take(4).Select(g=>g.Key))}; alphaTest={m.Integers["totkAlphaTestEnabled"]}, face={m.DisplayFace}, write={m.DepthWrite}");
            }
            Console.WriteLine($"Pass: seal={m.IsSeal}, translucent={m.IsTranslucent}, alpha={m.Integers.GetValueOrDefault("totkTransparencyOutput")}");
            Console.WriteLine("Coords: "+string.Join("; ",m.Options.Where(p=>p.Key.Contains("texcoord")||p.Key.Contains("transparency"))));
            if (m.Textures[0]?.Name is {} surface && surface.StartsWith("Sludge") && surface.EndsWith("_Alb"))
            {
                Require(m.Integers["totkSludge"] == 1 && m.Integers["totkEmissionEnabled"] == 0 &&
                    m.Integers["totkEmissionSource"] == -1 && m.Integers["totkAlbedoSource"] == 0,
                    "Sludge control texture used as RGB emission: "+mesh.Name);
                int slot = Array.FindIndex(m.Textures,t=>t?.Name.EndsWith("_Gn4")==true);
                Require(m.Integers["totkSludgeMask"] == slot,"Wrong sludge mask on "+mesh.Name);
                int normalSlot = m.Integers["totkNormalSource"];
                Require(normalSlot < 0 || m.Textures[normalSlot]?.Name.EndsWith("_Nrm") == true,
                    "Non-normal texture used for sludge lighting: " + mesh.Name);
                if (mesh.Name.Contains("SludgeTower"))
                    Require(m.Integers["totkSludgeFlowNormal"] >= 0,"Missing animated fall normal");
            }
            if (name=="FldObj_ZonauFallingParts_Auto_A_L_01" && mesh.Name.Contains("Mt_Rock_SkyBase"))
                Require(m.Integers["totkLayerMode"]==4 && m.Integers["totkAlbedoSource"]==0 &&
                    m.Integers["totkCliffLayer"]==2 && m.Integers["totkNormalSource"]==1 &&
                    m.Integers["totkLayerNormal"]==3, "Sky masonry lost its base stone or painted coat");
            if (name=="FldObj_ZonauFallingParts_B_L_11" && m.Textures[2]?.Name == "CmnTex_Plant_DarkMoss_A_Alb")
                Require(m.Integers["totkLayerMode"]==2 && m.Integers["totkLayerNormal"]==3,
                    "Dark moss must blend its normal with the stone");
            if(name.Contains("Water") || mesh.Name.Contains("Eyeball"))
                Console.WriteLine(string.Join("; ",m.Parameters.Where(p=>p.Key.StartsWith("p_const") && p.Value.Any(x=>x!=0)).Select(p=>p.Key+"="+string.Join(",",p.Value))));
            Console.WriteLine(string.Join("; ",m.Textures.Select((t,i)=>i+":"+t?.Name)));
            Console.WriteLine(string.Join("; ",m.Options.Where(k=>k.Key is "o_albedo_color" or "o_expression_pre_normal" or "o_expression_post_normal" or "o_material_behave" or "o_enable_emission" or "o_emission_color" or "o_static_shape")));
            if(m.VertexColors.Length>0)
                Console.WriteLine("Vertex colors: "+m.VertexColors.Aggregate(System.Numerics.Vector4.Min)+" to "+m.VertexColors.Aggregate(System.Numerics.Vector4.Max));
        }
        }
    }
    internal static VisualModelMesh SealFixture(VisualModelMesh mesh, byte alpha)
    {
        var material = new Res.Material { ShaderAssign = new(), TextureRefs = ["seal"], SamplerDict = new(), RenderInfos = [], ShaderParams = [], ShaderParamData = [] };
        material.SamplerDict.Add("_a0");
        material.ShaderAssign.ShaderOptionDict = new(); material.ShaderAssign.ShaderOptions = [];
        material.ShaderAssign.ShaderOptionDict.Add("o_albedo_color"); material.ShaderAssign.ShaderOptions.Add("0");
        void Info(string name, string value)
        {
            var info = new Res.RenderInfo { Name = name }; info.SetValue([value]); material.RenderInfos.Add(info);
        }
        Info("gsys_pass", "seal"); Info("gsys_render_state_mode", "translucent");
        Info("gsys_depth_test_write", "false"); Info("gsys_render_state_display_face", "front");
        var threshold = new Res.RenderInfo { Name = "gsys_alpha_test_value" }; threshold.SetValue(new[] { .5f }); material.RenderInfos.Add(threshold);
        ToolboxTotkMaterial.Apply(material, mesh, new() { [TexToGoTexture.Key("seal", 0)] = new() { Width = 1, Height = 1, Pixels = [255, 0, 0, alpha] } });
        Require(mesh.Material.Totk is { IsSeal: true, IsTranslucent: true, DepthWrite: false, DisplayFace: "front" }, "Seal render metadata lost");
        Require(mesh.Material.Totk!.Scalars["gsys_alpha_test_ref_value"] == .5f, "Render-info alpha threshold ignored");
        return mesh;
    }
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
    private static void CheckPartialAstcBlocks()
    {
        // Four constant-color 4x4 blocks, cropped to a 5x6 texture.
        var data = new byte[64];
        for (int block = 0; block < 4; block++)
        {
            var bytes = data.AsSpan(block * 16, 16);
            bytes[..8].Fill(255);
            bytes[0] = 0xfc;
            bytes[1] = 0xfd;
            bytes[(8 + block * 2)..(10 + block * 2)].Fill(255);
        }
        var pixels = Ryujinx.Graphics.Gal.Texture.ASTCDecoder.DecodeToRGBA8888(data, 4, 4, 1, 5, 6, 1);
        Require(pixels.Length == 5 * 6 * 4, "Unexpected size for cropped ASTC texture");
        for (int y = 0; y < 6; y++)
        for (int x = 0; x < 5; x++)
        for (int channel = 0; channel < 4; channel++)
        {
            int block = y / 4 * 2 + x / 4;
            Require(pixels[(y * 5 + x) * 4 + channel] == (block == channel ? 255 : 0),
                "ASTC edge block overwrote the adjacent row");
        }
    }

    public static void Run()
    {
        CheckPartialAstcBlocks();
        var clock = new PhysicsTool.Desktop.ShrineSceneView.MaterialClock();
        Require(clock.Advance(1,true)==1 && clock.Advance(2,false)==1 && clock.Advance(4,false)==1 && clock.Advance(4.25,true)==1.25,
            "Material animations should hold their current frame and resume without seeking");
        var cliff = new Res.Material { ShaderAssign = new() };
        var shader = cliff.ShaderAssign;
        shader.SamplerAssignDict = new();
        foreach (string key in new[] { "_a0", "_n0", "_e0", "_s0" }) shader.SamplerAssignDict.Add(key);
        shader.SamplerAssigns = ["_a0", "tma", "tmc", "_n0"];
        shader.ShaderOptionDict = new();
        shader.ShaderOptionDict.Add("o_expression_pre_normal");
        shader.ShaderOptions = ["2198177499"];
        Require(ToolboxTotkMaterial.SamplerSlots(cliff).Assigned.Take(4).SequenceEqual(new[] { "_a0", "_n0", "tma", "tmc" }),
            "Cliff layer assignment must not depend on BFRES dictionary order");
        SealFixture(new VisualModelMesh(), 128);
        foreach (var (height, expected) in new[] { (1, 1), (10, 1), (11, 2), (21, 2), (22, 4), (42, 4), (43, 8), (85, 8), (86, 16), (256, 16), (1024, 16) })
            Require(TexToGoTexture.BaseBlockHeight(height) == expected, $"TXTG inferred block height incorrect for {height}");
        TallTexture();
        var bc = Fixture(0x203, [0, 1, 2, 3]);
        var red = TexToGoTexture.Decode(bc, "fixture", 0);
        var green = TexToGoTexture.Decode(bc, "fixture", 1);
        var grayscale = TexToGoTexture.Decode(Fixture(0x602, [0, 1, 2, 3]), "grayscale");
        Require(grayscale.IsSingleChannel && grayscale.UseRedAsLuminance && grayscale.Pixels[0] == 128 && grayscale.Pixels[1] == 0 && grayscale.Pixels[2] == 0,
            "BC4 luminance metadata or raw mask data incorrect");
        var explicitSwizzle = TexToGoTexture.Decode(Fixture(0x602, [0, 0, 0, 5]), "explicit");
        Require(!explicitSwizzle.UseRedAsLuminance && explicitSwizzle.Pixels[1] == 128, "Explicit BC4 channel selectors were replaced");
        Require(red.IsSrgb && red.Pixels[0] > 240 && red.Pixels[1] < 10, "BC1 base surface or sRGB metadata incorrect");
        Require(green.Pixels[1] > 240 && green.Pixels[0] < 10, "TexToGo array selection incorrect");
        var channels = TexToGoTexture.Decode(Fixture(0x202, [2, 1, 0, 5]), "swizzle");
        Require(channels.Pixels[2] > 240 && channels.Pixels[0] < 10 && channels.Pixels[3] == 255, "TexToGo channel selectors incorrect");
        var astc = TexToGoTexture.Decode(Fixture(0x109, [0, 1, 2, 3]), "astc");
        Require(astc.IsSrgb && astc.Pixels[0] > 240 && astc.Pixels[1] < 10 && astc.Pixels[3] == 255, "Managed ASTC decode incorrect");
        try { TexToGoTexture.Decode(bc[..90], "truncated"); throw new Exception("Truncated TXTG accepted"); } catch (InvalidDataException) { }
        var invalid = (byte[])bc.Clone(); invalid[14] = 255;
        try { TexToGoTexture.Decode(invalid, "invalid"); throw new Exception("Invalid TXTG accepted"); } catch (InvalidDataException) { }

        var m = new Res.Material { ShaderAssign = new(), TextureRefs = ["color", "normal"], SamplerDict = new(), ShaderParams = [], ShaderParamData = new byte[28] };
        m.SamplerDict.Add("_ga"); m.SamplerDict.Add("_gn");
        var s = m.ShaderAssign; s.SamplerAssignDict = new(); s.SamplerAssigns = ["_gn", "_ga"];
        s.SamplerAssignDict.Add("_n0"); s.SamplerAssignDict.Add("_a0");
        s.ShaderOptionDict = new(); s.ShaderOptions = [];
        void Option(string name, string value) { s.ShaderOptionDict.Add(name); s.ShaderOptions.Add(value); }
        Option("o_albedo_color", "(1)"); Option("o_normal_color", "0"); Option("o_enable_normalmap", "true");
        Option("o_texture0_texcoord", "3"); Option("o_texcoord3_mapping", "2"); Option("o_texcoord3_srt", "0");
        Option("o_material_behave", "100"); Option("o_specular_hair", "500");
        s.AttribAssignDict = new(); s.AttribAssignDict.Add("_u2"); s.AttribAssigns = ["_u3"];
        m.ShaderParams.Add(new() { Name = "p_texture_array_index0", Type = Res.ShaderParamType.Float, DataOffset = 0 });
        m.ShaderParams.Add(new() { Name = "p_tex_srt0", Type = Res.ShaderParamType.TexSrt, DataOffset = 4 });
        BinaryPrimitives.WriteSingleLittleEndian(m.ShaderParamData, 1);
        BinaryPrimitives.WriteUInt32LittleEndian(m.ShaderParamData.AsSpan(4), (uint)Res.TexSrtMode.Mode3dsMax);
        float[] values = [2, 3, 0, .25f, .75f];
        for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteSingleLittleEndian(m.ShaderParamData.AsSpan(8 + i * 4), values[i]);
        var textures = new Dictionary<string, VisualModelTexture> { [TexToGoTexture.Key("color", 1)] = red, [TexToGoTexture.Key("normal", 1)] = green };
        var mesh = new VisualModelMesh { Vertices = [0, 0, 0, 0, 0, 1, 0, 0] };
        for (int i = 0; i < 4; i++) mesh.UvSets.Add(new() { Name = $"_u{i}", Coordinates = [(float)i, i + .5f] });
        ToolboxTotkMaterial.Apply(m, mesh, textures);
        var bindings = mesh.Material.Totk!;
        Require(bindings != null && ReferenceEquals(bindings.Textures[1], red) && ReferenceEquals(bindings.Textures[0], green), "Shader sampler order confused with physical sampler order");
        Require(mesh.Material.UseNormal && mesh.Material.NormalUvSet == "_u3", "Normal texture or attribute remapping missing");
        Require(bindings!.Integers["totkTextureMapping0"] == 2 && bindings.Integers["totkTextureMapping1"] == 0, "Generated texcoord routing/default incorrect");
        Require(bindings.Integers["totkTextureSrgb0"] == 1 && bindings.Integers["totkTextureSrgb1"] == 1, "Toolbox RGB preview decode was not preserved");
        Require(Vector4.Distance(bindings.Vectors["totkTextureSrt0"], new(2, 3, -.25f, -.25f)) < 1e-6f, "3dsMax SRT center correction incorrect");
        bindings.VertexColors = [new(.1f, .2f, .3f, .4f)];
        var vertices = ModelVertices.Build(mesh);
        Require(vertices.Length == 24 && vertices[10] == 3 && vertices[20] == .1f && vertices[23] == .4f, "Four-UV/color GPU layout incorrect");
        Require(ReferenceEquals(mesh.Material.Clone().Totk, bindings), "Material cloning lost TotK bindings");
        textures[TexToGoTexture.Key("color", 1)] = channels;
        textures[TexToGoTexture.Key("normal", 1)] = grayscale;
        ToolboxTotkMaterial.Apply(m, mesh, textures);
        Require(!channels.IsSrgb && mesh.Material.Totk!.Integers["totkTextureSrgb1"] == 1 && mesh.Material.Totk.Integers["totkTextureSrgb0"] == 0,
            "RGB UNORM preview decode or linear single-channel masks regressed");
        Require(mesh.Material.Totk!.Integers["totkTextureLuminance0"] == 1 && mesh.Material.Totk.Integers["totkTextureLuminance1"] == 0,
            "Per-slot luminance routing incorrect");
        mesh.Tangents = [new Vector4(0, 1, 0, -1)]; mesh.TangentUvSet = mesh.Material.NormalUvSet;
        mesh.Material.Totk!.Vectors["totkTextureSrt0"] = new Vector4(1, 1, 0, 0);
        mesh.Material.Totk.Scalars["totkTextureRotation0"] = 0;
        var authored = ModelVertices.Build(mesh);
        Require(authored[16] == 0 && authored[17] == 1 && authored[19] == -1, "Authored tangent or handedness lost");
        mesh.TangentUvSet = "changed";
        var regenerated = ModelVertices.Build(mesh);
        Require(regenerated[16] == 1 && regenerated[19] == 1, "Changed UV mapping reused incompatible tangents");
        Console.WriteLine("PASS: TexToGo BC1/ASTC, surface ordering, channel selectors, sRGB, truncation guards; TotK sampler order, UV mapping/SRT, colors and clone preservation.");
    }

    private static byte[] Fixture(ushort format, byte[] channels)
    {
        // Intentionally shuffled surfaces and mips: the reader must use the table.
        (ushort Array, byte Mip)[] entries = [(1, 0), (0, 1), (0, 0), (1, 1)];
        var payloads = new List<byte[]>(); using var compressor = new Compressor();
        foreach (var e in entries)
        {
            var raw = new byte[512];
            if (format == 0x602)
            {
                raw[0] = 128; raw[1] = 128;
            }
            else if (format == 0x109)
            {
                raw[0] = 0xfc; raw[1] = 0xfd; Array.Fill(raw, (byte)255, 2, 6);
                BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(8), ushort.MaxValue);
                BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(14), ushort.MaxValue);
            }
            else
            {
                ushort rgb565 = e.Array == 0 ? (ushort)0xf800 : (ushort)0x07e0;
                BinaryPrimitives.WriteUInt16LittleEndian(raw, rgb565); BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(2), rgb565);
            }
            payloads.Add(compressor.Wrap(raw).ToArray());
        }
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        writer.Write(new byte[80]); stream.Position = 0; writer.Write((ushort)80); writer.Write((ushort)0x11); writer.Write("6PK0"u8);
        writer.Write((ushort)4); writer.Write((ushort)4); writer.Write((ushort)2); writer.Write((byte)2);
        stream.Position = 24; writer.Write(channels); stream.Position = 60; writer.Write(format); stream.Position = 80;
        foreach (var e in entries) { writer.Write(e.Array); writer.Write(e.Mip); writer.Write((byte)1); }
        foreach (var payload in payloads) { writer.Write(payload.Length); writer.Write(6); }
        foreach (var payload in payloads) writer.Write(payload);
        return stream.ToArray();
    }

    private static void TallTexture()
    {
        // Nonuniform BC1 blocks expose rearranged tiles; 4x4 solid fixtures cannot.
        const int width = 64, height = 1024, blockHeight = 16;
        var linear = new byte[width / 4 * height / 4 * 8];
        var tiled = new byte[linear.Length];
        for (int y = 0; y < height / 4; y++)
        for (int x = 0; x < width / 4; x++)
        {
            ushort color = (ushort)((x << 11) | ((y % 64) << 5) | (y / 64));
            int i = (y * (width / 4) + x) * 8;
            BinaryPrimitives.WriteUInt16LittleEndian(linear.AsSpan(i), color);
            BinaryPrimitives.WriteUInt16LittleEndian(linear.AsSpan(i + 2), color);
            int xb = x * 8;
            int gob = (y / 128 * 2 + xb / 64) * 512 * blockHeight + y % 128 / 8 * 512;
            int within = (xb & 32) * 8 + (y & 6) * 32 + (xb & 16) * 2 + (y & 1) * 16 + (xb & 15);
            linear.AsSpan(i, 8).CopyTo(tiled.AsSpan(gob + within));
        }
        using var compressor = new Compressor();
        var compressed = compressor.Wrap(tiled).ToArray();
        var file = new byte[92 + compressed.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(file, 80); BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(2), 0x11);
        "6PK0"u8.CopyTo(file.AsSpan(4));
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(8), width); BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(10), height);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(12), 1); file[14] = 1;
        new byte[] { 0, 1, 2, 3 }.CopyTo(file, 24); BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(60), 0x302);
        file[83] = 1; BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(84), compressed.Length); file[88] = 6;
        compressed.CopyTo(file, 92);
        var expected = new BCnEncoder.Decoder.BcDecoder().DecodeRaw(linear, width, height, BCnEncoder.Shared.CompressionFormat.Bc1WithAlpha);
        var actual = TexToGoTexture.Decode(file, "tall-pattern");
        Require(actual.Pixels.AsSpan().SequenceEqual(System.Runtime.InteropServices.MemoryMarshal.AsBytes(expected.AsSpan())), "Tall TXTG texture tiles were rearranged");
    }
}
