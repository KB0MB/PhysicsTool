using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Interactivity;
using PhysicsTool.Desktop;
using PhysicsTool.Desktop.Rendering;
using SkiaSharp;
using Vector3 = System.Numerics.Vector3;
using Ptcl = PhysicsTool.Core.TotkPtcl;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

internal sealed class ShrineGpuChecks : Application
{
    internal static string Source = "", Output = "";
    internal static System.Numerics.Vector3? Focus;
    internal static int Result = 1;
    public override void Initialize() { Styles.Add(new FluentTheme()); RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark; }
    public override void OnFrameworkInitializationCompleted()
    {
        var lifetime = (IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!;
        var window = new Window { Width = 1440, Height = 900, Title = "Shrine rendering check", ShowInTaskbar = false };
        var view = new ShrineSceneView(window); window.Content = view; lifetime.MainWindow = window;
        int stage = -1; byte[]? first = null; byte[]? untinted = null; bool finished = false;
        bool greatSky = Focus == null && Path.GetFileName(Source).StartsWith("StartIslandMerge2_");
        bool thunderhead = Focus == null && Path.GetFileName(Source).StartsWith(PhysicsTool.Core.ShrineSceneCatalog.Thunderhead+"_");
        bool diving = Focus == null && Path.GetFileName(Source).StartsWith("Set_SkyIsland_Lanayru_J-5_Sky_");
        bool dragonhead = Focus == null && Path.GetFileName(Source).StartsWith(PhysicsTool.Core.ShrineSceneCatalog.Dragonhead+"_");
        bool zoraSky = Focus == null && Path.GetFileName(Source).StartsWith("Pln_Fld_Zora_SkyField_Before_DungeonWay_");
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(greatSky ? 8 : Source.Contains("F-7_") || Source.Contains("E-4_") ? 6 : 3) }; timer.Tick += (_, _) => Finish("Shrine rendering timed out"); timer.Start();
        long? uploadsBeforeMove = null;
        int shadowPasses = 0;
        bool compareShadows = false;
        string? directory = Path.GetFileName(Path.GetDirectoryName(Source));
        bool surface = directory == "MainField";
        bool interior = directory == "SmallDungeon" && Focus == null &&
            Path.GetFileName(Source).Split('_')[0] is "Dungeon000" or "Dungeon055";
        bool zora = surface && Path.GetFileName(Source).StartsWith("I-4_");
        // Fixed view of the type 8 lake. Its lower-right quadrant is open water.
        bool poolView = zora && Focus is { X:3690, Y:324, Z:-232 };
        bool sprayView = zora && Focus is { X:3658, Y:325, Z:-214 };
        byte[]? stillPool = null;
        int poolStep = 0;
        bool lakeView = zora && Focus is { X:3608, Y:356, Z:-65 };
        int lakeStep = 0;
        bool retreatView = zora && Focus is { X:3610, Y:280, Z:-539 };
        int retreatStep = 0;
        bool lowLake = zora && Focus is { X:3608, Y:328, Z:-65 };
        bool rito = surface && Path.GetFileName(Source).StartsWith("B-3_");
        bool forest = surface && Path.GetFileName(Source).StartsWith("F-2_");
        bool town = surface && Focus is { X:-250, Y:190, Z:-25 } && Path.GetFileName(Source).StartsWith("E-4_");
        bool castle = Path.GetFileName(Source).StartsWith("Set_HyruleCastle_IslandGround_A_") ||
            Path.GetFileName(Source).StartsWith("LargeDungeonHyruleCastle_");
        bool tentView = rito && Focus is { X:-3250, Y:227, Z:-1762 };
        int regionStep = 0;
        int ptclStep = 0;
        byte[]? particleStill = null;
        bool particleDirty = false;
        bool islands = directory is "Sky" or "Castle";
        int skyStep = town || islands ? 0 : 3;
        bool depthsTour = directory == "MinusField" && Path.GetFileName(Source).StartsWith("F-4_") && Focus == null;
        string? depthsCell = directory == "MinusField" ? Path.GetFileName(Source).Split('_')[0] : null;
        bool waterTemple = directory == "LargeDungeon" && Path.GetFileName(Source).StartsWith("LargeDungeonWater_");
        bool waterTour = waterTemple && Focus == null;
        bool windTemple = directory == "LargeDungeon" && Path.GetFileName(Source).StartsWith("LargeDungeonWind_");
        bool windTour = windTemple && Focus == null;
        bool lightning = directory == "LargeDungeon" && Path.GetFileName(Source).StartsWith("LargeDungeonThunder_");
        bool boltTour = lightning && Focus == null;
        bool soulTour = Focus == null && depthsCell is "G-8" or "F-7";
        byte[]? soulLit = null;
        (System.Numerics.Vector3 Eye,float Yaw,float Pitch)[] soulViews = depthsCell == "G-8" ?
            [(new(1450,-410,3080),-2.79f,.38f),(new(1403,-486,3214),-2.79f,.16f),
             (new(1381,-626,3275),-2.79f,.24f),(new(1378,-628,3285),-2.79f,.12f),
             (new(1350,-626,3359),-2.79f,.17f),(new(1345.96f,-622.95f,3370.1f),-2.79f,.06f),
             (new(1397,-632,3228),-2.79f,.04f)] :
            [(new(868,-407,2240),0,.35f),(new(868,-448,2159),0,.17f),
             (new(868,-443,2236),0,.24f),(new(724,-420,2422),-2.9f,.28f),
             (new(725,-447,2287),0,.1f),(new(1016,-456,2354),0,.23f),
             (new(603.6f,-396.1f,2108.26f),-1.57f,.09f)];
        void SoulCamera(int i)
        {
            var point = soulViews[i];
            view.Viewport.StartFlyAt(point.Eye);
            view.Viewport.Orbit(point.Yaw,point.Pitch);
        }
        byte[]? beamStill = null;
        bool desert = surface && Path.GetFileName(Source).StartsWith("A-8_") && Focus == null;
        bool hebra = rito && Focus == null;
        bool chasm = surface && Path.GetFileName(Source).StartsWith("J-8_") && Focus == null;
        (Vector3 Eye,float Pitch)[] hearthTour = surface && Focus==null ? Path.GetFileName(Source).Split('_')[0] switch
        {
            "G-2"=>[(new(1807.9f,506.3f,-2816.4f),.26f),(new(1652.27f,491.14f,-2458.15f),.31f),
                (new(1779,591,-2191),.23f),(new(1446,401,-2085),.28f)],
            "E-4"=>[(new(-261.52f,127.15f,-36.75f),.03f),(new(-246.5f,140.7f,-33.3f),.16f)],
            "B-1"=>[(new(-3976,242,-3212),.22f),(new(-3944,243,-3206),.32f),(new(-3979,242,-3206),.17f)],
            _=>[]
        } : [];
        (Vector3 Eye,float Pitch)[] puzzleTour = surface && Focus==null ? Path.GetFileName(Source).Split('_')[0] switch
        {
            "B-6"=>[(new(-3178.36f,528.82f,1704.69f),.65f),(new(-3806.28f,422,1481),.13f),
                (new(-3589.85f,447,1390),.31f),(new(-3567.32f,444,1378),.37f),
                (new(-3247.06f,678.32f,1033.22f),.24f),(new(-3446.57f,629,1155),.28f)],
            "F-1"=>[(new(54,282,-3139),.29f),(new(369.75f,343.2f,-3115.2f),.82f),
                (new(531.65f,300,-3234),.24f),(new(892,472,-2947),.65f)],
            _=>[]
        } : [];
        var samples=puzzleTour.Length!=0 ? puzzleTour : hearthTour;
        string series=puzzleTour.Length!=0 ? "quest" : "thermal";
        int sampleStep=0;
        int doorStep=0;
        byte[]? sailStill = null;
        byte[]? waterStill = null;
        bool temple = directory == "LargeDungeon" && Path.GetFileName(Source).StartsWith("LargeDungeonFire_");
        bool fireTour = (temple || depthsCell == "G-2") && Focus == null;
        byte[]? lavaStill = null;
        byte[]? gloomStill = null;
        view.ModelSurface!.RenderFailed += Finish;
        window.Opened += async (_, _) =>
        {
            try
            {
                while (view.Busy) await Task.Delay(20);
                if (ModelGlRenderer.DetailLevel(20, 0, 0) != 0 ||
                    ModelGlRenderer.DetailLevel(110, 2, 0) != 0 ||
                    ModelGlRenderer.DetailLevel(110, 2, 1) != 1 ||
                    ModelGlRenderer.DetailLevel(20, 2, 0) != 2 ||
                    ModelGlRenderer.DetailLevel(150, 2, 2) != 0)
                    throw new Exception("Projected LOD selection or hysteresis failed");
                if (town)
                {
                    var loading = view.LoadPathAsync(Source);
                    var cancel = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "CancelMapLoad");
                    if (!view.Busy || !cancel.IsEffectivelyVisible) throw new Exception("Editor Cancel is hidden");
                    cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await loading;
                    if (view.Busy || view.Assets != null || cancel.IsVisible) throw new Exception("Cancelled load published a scene");
                    Console.WriteLine("PASS: editor Cancel visible and cancelled before publication.");
                }
                bool testDeferred=depthsCell=="H-2" && Focus==null || windTour || boltTour || soulTour && depthsCell=="G-8" || thunderhead || diving ||
                    interior && Path.GetFileName(Source).StartsWith("Dungeon000_") || hebra;
                testDeferred |= hearthTour.Length>0 && Path.GetFileName(Source).StartsWith("G-2_");
                testDeferred |= puzzleTour.Length>0;
                if (testDeferred || fireTour || waterTour || zoraSky || soulTour || dragonhead || interior || forest || desert || chasm || hearthTour.Length>0)
                    view.ModelSurface!.PerformanceMode=testDeferred;
                await view.LoadPathAsync(Source);
                if (testDeferred)
                {
                    if (view.Assets?.DeferredParticles==null || view.ModelSurface!.TotkSky?.Particles!=null || view.ParticleEffects.IsVisible)
                        throw new Exception("Performance mode prepared PTCL.");
                    view.ModelSurface.PerformanceMode=false;
                    view.UpdateParticleMode();
                    await view.ModelSurface.WaitForMapUpdateAsync(default);
                    for (int j=0;j<500 && view.ModelSurface.TotkSky?.Particles==null;j++) await Task.Delay(20);
                    if (view.ModelSurface.TotkSky?.Particles==null || !view.ParticleEffects.IsVisible || view.Assets.DeferredParticles!=null)
                        throw new Exception("Switching to Normal mode did not restore PTCL.");
                    Console.WriteLine("PASS: Performance mode skipped PTCL, live switch to Normal decoded the banks.");
                }
                if (puzzleTour.Length>0)
                {
                    var fx=view.ModelSurface!.TotkSky!.Particles!;
                    if (!view.ActiveDevices.IsVisible || fx.Instances.Any(i=>i.Layers[0].Mode>=Ptcl.Kind.LampLens))
                        throw new Exception("Devices started powered");
                    view.ActiveDevices.IsChecked=true;
                    var modes=view.ModelSurface.TotkSky.Particles!.Instances.SelectMany(i=>i.Layers)
                        .Select(l=>l.Mode).Where(m=>m>=Ptcl.Kind.TearPool).Distinct().ToArray();
                    Console.WriteLine("Puzzle modes: "+string.Join(", ",modes));
                    Ptcl.Kind[] required=puzzleTour.Length==6 ?
                        [Ptcl.Kind.GoalLights,Ptcl.Kind.Leaves,Ptcl.Kind.LampBeam,Ptcl.Kind.FanWind,Ptcl.Kind.StartTrail] :
                        [Ptcl.Kind.BlockRing,Ptcl.Kind.BlockRay,Ptcl.Kind.RocketFlame];
                    if (!modes.Contains(Ptcl.Kind.TearPool) || !modes.Contains(Ptcl.Kind.TearMotes) ||
                        !modes.Contains(Ptcl.Kind.ShockArc) || required.Except(modes).Any())
                        throw new Exception("Missing puzzle or device layers");
                }
                if (hearthTour.Length>0)
                {
                    var fx=view.ModelSurface!.TotkSky?.Particles ?? throw new Exception("Missing fire and steam banks");
                    var modes=fx.Instances.SelectMany(i=>i.Layers).Select(l=>l.Mode).ToHashSet();
                    Ptcl.Kind[] required=hearthTour.Length switch
                    {
                        4=>[Ptcl.Kind.HearthFlame,Ptcl.Kind.HearthEmber,Ptcl.Kind.HearthSmoke,Ptcl.Kind.SpringMist,Ptcl.Kind.SpringPlume,Ptcl.Kind.TableSteam],
                        2=>[Ptcl.Kind.HearthFlame,Ptcl.Kind.HearthGlow,Ptcl.Kind.HearthEmber],
                        _=>[Ptcl.Kind.CaveSteam,Ptcl.Kind.SpringBubble]
                    };
                    Console.WriteLine("Fire and steam: "+string.Join(", ",modes));
                    if (!modes.IsSupersetOf(required) || fx.Libraries.ContainsKey("FireWoodDie") || fx.Libraries.ContainsKey("Item_CookSet"))
                        throw new Exception("Missing standing effects or burning an unlit fixture");
                    if (fx.Libraries.TryGetValue("Item_CookSetOnFire",out var pot) && pot.Any(l=>l.Mode==Ptcl.Kind.HearthSmoke))
                        throw new Exception("Idle pot is playing a cooking result");
                    if (modes.Contains(Ptcl.Kind.CaveSteam))
                    {
                        var cave=Path.Combine(Path.GetDirectoryName(Source)!,"Cave","Cave_Hebra_0040_Static.bcett.byml.zs");
                        var planes=PhysicsTool.Core.ShrineSceneDocument.Load(cave,[view.Editing!.ResourceRoot],true)
                            .Actors.Where(a=>a.Name=="FldObj_HotWaterPlane_A_01").ToArray();
                        var vents=fx.Instances.Where(i=>i.Layers.Any(l=>l.Mode==Ptcl.Kind.SpringBubble)).ToArray();
                        var basins=view.Assets!.Model.Meshes.Where(m=>m.Name.StartsWith("spring:FldObj_HotWaterPlane_A_01/") &&
                            m.Material.Field is { Water:true }).ToArray();
                        Console.WriteLine($"Hebra: {basins.Length} basins, {vents.Length} vents; "+string.Join(", ",vents.Select(v=>v.World.Translation)));
                        if (basins.Length!=5 || basins.Any(b=>b.Vertices.Chunk(8).Any(p=>p[2]<-3240)) ||
                            !view.Assets.Model.Meshes.Any(m=>m.Name.StartsWith("cave:Cave_Hebra_0040/")) ||
                            view.Assets.Scene.Actors.Any(a=>a.Index<0)) throw new Exception("Missing or editable hot spring scenery");
                        if (vents.Length!=basins.Length || vents.Any(i=>!planes.Any(p=>p.Position.Y==i.World.Translation.Y &&
                            Vector3.Distance(p.Position,i.World.Translation)<25)))
                            throw new Exception("Cave steam is not anchored to the wet part of the Hebra tiles");
                    }
                    if (fx.Libraries.TryGetValue("TwnObj_HyruleCastleObject_WallTorchOn_B_01",out var torch))
                    {
                        var actor=view.Assets!.Scene.Actors.First(a=>a.Name=="TwnObj_HyruleCastleObject_WallTorchOn_B_01");
                        var moved=actor with { WorldTransform=System.Numerics.Matrix4x4.CreateRotationY(1.4f)*
                            System.Numerics.Matrix4x4.CreateTranslation(8,4,12) };
                        var expected=Vector3.Transform(torch[0].Position,moved.WorldTransform);
                        var batch=fx.Place([moved]).Instances.Single(i=>i.Layers==torch);
                        var point=batch.Drifts!.Single();
                        if (Vector3.Distance(new(point.X,point.Y,point.Z),expected)>.001f ||
                            fx.Place([moved],new HashSet<int>{actor.Index}).Instances.Any(i=>i.Layers==torch))
                            throw new Exception("Wall torch lost its placement or visibility");
                    }
                    if (view.RegionalState.IsVisible) view.RegionalState.IsChecked=true;
                }
                if (hebra || desert)
                {
                    view.RegionalState.IsChecked=false;
                    var fx=view.ModelSurface!.TotkSky?.Particles ?? throw new Exception("Missing field particles");
                    var front=fx.Weather ?? throw new Exception("Missing regional weather");
                    var modes=front.Effects.Layers.Concat(fx.Instances.SelectMany(i=>i.Layers)).Select(l=>l.Mode).ToHashSet();
                    Console.WriteLine("Surface PTCL: "+string.Join(", ",modes));
                    Ptcl.Kind[] required=hebra ?
                        [Ptcl.Kind.SnowLocal,Ptcl.Kind.SnowDistant,Ptcl.Kind.SnowSquall,Ptcl.Kind.ChasmSpark,Ptcl.Kind.ChasmRibbon] :
                        [Ptcl.Kind.SandRoof,Ptcl.Kind.SandWall,Ptcl.Kind.SandGust,Ptcl.Kind.SandGrainAir];
                    if (!modes.IsSupersetOf(required)) throw new Exception("Missing weather or chasm layers");
                    view.RegionalState.IsChecked=true;
                    var restoredFx=view.ModelSurface.TotkSky!.Particles!;
                    if (restoredFx.Weather!=null || hebra && !restoredFx.Instances.Any(i=>i.Layers.Any(l=>l.Mode==Ptcl.Kind.ChasmRibbon)))
                        throw new Exception("Restoring the region did not isolate weather from chasm effects");
                    view.RegionalState.IsChecked=false;
                }
                if (boltTour)
                {
                    var beams = view.ModelSurface!.TotkSky?.Beams ?? throw new Exception("No Lightning Temple light paths.");
                    var surfaces = view.Assets!.Model.Meshes.Select(m=>m.Material.Totk)
                        .OfType<HKCLTool.TotkPreviewMaterial>()
                        .Select(m=>m.Integers.GetValueOrDefault("totkDesertSurface")).ToHashSet();
                    if (!surfaces.Contains(1) || !surfaces.Contains(2))
                        throw new Exception("Missing Lightning Temple sand or mirror materials.");
                    if (!beams.Any(b=>!b.Redirected) || !beams.Any(b=>b.Redirected) ||
                        beams.Any(b=>!((b.End-b.Start).LengthSquared() > 0 && b.Radius > 0)))
                        throw new Exception("Invalid Lightning Temple beam paths.");
                    Console.WriteLine($"PASS: {beams.Count(b=>!b.Redirected)} direct and {beams.Count(b=>b.Redirected)} reflected beams.");
                }
                if (desert)
                {
                    var actor = view.Assets!.Scene.Actors.First(a=>a.LightningExterior && !a.Name.EndsWith("_Far"));
                    int index = view.Assets.Model.Meshes.FindIndex(m=>PhysicsTool.Core.ShrineSceneAssets.MeshActorIndex(m)==actor.Index);
                    if (!view.RegionalState.IsVisible || view.RegionalState.IsChecked == true || index < 0 ||
                        !view.Viewport.HiddenMeshes.Contains(index)) throw new Exception("A-8 pyramid visible before puzzle");
                    view.RegionalState.IsChecked = true;
                    if (view.Viewport.HiddenMeshes.Contains(index)) throw new Exception("A-8 pyramid not revealed");
                    view.RegionalState.IsChecked = false;
                    Console.WriteLine("PASS: A-8 exterior follows Restored region.");
                }
                if (windTour)
                {
                    var materials = view.Assets!.Model.Meshes.Select(m=>m.Material.Totk)
                        .OfType<HKCLTool.TotkPreviewMaterial>().Distinct()
                        .GroupBy(m=>m.Integers.GetValueOrDefault("totkWindSurface")).ToDictionary(g=>g.Key);
                    Console.WriteLine("Wind surfaces: " + string.Join(", ", materials.Select(p=>$"{p.Key}:{p.Value.Count()}")));
                    if (view.Assets.Sky?.WindStorm != true || !materials.ContainsKey(4) ||
                        !materials.ContainsKey(8) || !materials.ContainsKey(7) ||
                        !materials[10].Any(m=>m.Textures[1]?.Name == "IceWallHuge_Emm") ||
                        materials[9].Any(m=>m.Textures[4]?.Name != "IceThin_Lv00_Gn3") ||
                        materials[6].Any(m=>m.Integers["totkEmissionSource"] != 4 || m.Integers["totkTransparencySource"] != 3) ||
                        materials.Where(p=>p.Key>=8).SelectMany(p=>p.Value).Any(m=>m.Integers["totkEmissionEnabled"] != 0))
                        throw new Exception("Wind Temple sky, sail, ice or hatch binding missing.");
                }
                if (waterTour)
                {
                    if (view.Assets?.Sky?.Particles?.Libraries.GetValueOrDefault("DgnObj_LargeDungeonWater_WaterFallBottom_A_01")
                        ?.Any(l=>l.Mode==PhysicsTool.Core.TotkPtcl.Kind.Impact && l.Count>1 && l.Mesh!=null)!=true)
                        throw new Exception("Missing Water Temple impact particles.");
                    var meshes = view.Assets!.Model.Meshes;
                    var materials = meshes.Select(m=>m.Material.Totk).OfType<HKCLTool.TotkPreviewMaterial>().Distinct().ToArray();
                    if (!materials.Any(m=>m.Integers.GetValueOrDefault("totkSkyCascade")==1) ||
                        !materials.Any(m=>m.Integers.GetValueOrDefault("totkSkyCascade")==2) ||
                        !materials.Any(m=>m.Integers.GetValueOrDefault("totkSplashCoverage")==1) ||
                        !meshes.Any(m=>m.Material.Field is { Water:true, DisplaySrgb:true, Flow:not null }))
                        throw new Exception("Water Temple cascade, overflow, splash or pool bindings missing.");
                    // EdgeOut's V increases from the lip to the pool. A negative
                    // texture translation therefore moves the pattern downhill.
                    var sheets = materials.Where(m=>m.Integers.GetValueOrDefault("totkSkyCascade")==1).ToArray();
                    foreach (var clip in view.Assets.Animations) clip.Sample(0);
                    var first = sheets.Select(m=>m.Vectors["totkTextureSrt0"].W).ToArray();
                    foreach (var clip in view.Assets.Animations) clip.Sample(1);
                    for (int i=0; i<sheets.Length; i++)
                        if (Math.Abs(sheets[i].Vectors["totkTextureSrt0"].W - first[i] + .30f) > .001f)
                            throw new Exception("Unexpected waterfall direction or playback rate.");
                    foreach (var clip in view.Assets.Animations) clip.Sample(0);
                    var stone = materials.Where(m=>m.Integers.GetValueOrDefault("totkTempleStone")==1 &&
                        m.Integers["totkLayerMode"]==6).ToArray();
                    if (stone.Length==0 || stone.Any(m=>m.Integers["totkVertexCoverage"]!=0 || m.Integers["totkLayerNormal"]!=3))
                        throw new Exception("Moss must blend stone normals without changing coverage.");
                }
                if (fireTour)
                {
                    var lava = view.Assets!.Model.Meshes.Select(m => m.Material.Totk).OfType<HKCLTool.TotkPreviewMaterial>()
                        .Where(m => m.Textures[0]?.Name == "CmnTex_Lava_Alb" && m.Textures[3]?.Name == "CmnTex_Lava_Emm"
                            && m.Integers.GetValueOrDefault("totkLava") != 4).Distinct().ToArray();
                    if (!lava.Any(m => m.Integers["totkLava"] == 1) || !lava.Any(m => m.Integers["totkLava"] == 2) ||
                        lava.Any(m => m.Integers["totkLava"] == 0 || m.Integers["totkNormalSource"] != 1))
                        throw new Exception("Lava pool, fall or normal bindings missing.");
                    if (!temple && !view.Assets.Scene.Actors.Any(a => a.SourceScene.Contains("LargeDungeonFire_")))
                        throw new Exception("Missing world-space Fire Temple placements.");
                    Console.WriteLine($"PASS: {lava.Length} molten materials.");
                    var fireMaterials = view.Assets.Model.Meshes.Select(m=>m.Material.Totk)
                        .OfType<HKCLTool.TotkPreviewMaterial>().Distinct().ToArray();
                    if (!fireMaterials.Any(m=>m.Integers.GetValueOrDefault("totkDepthsStructure")==7 &&
                        m.Textures[0]?.Name=="Etc_FireDgn_TruckRail_A_Alb" && m.Integers["totkMetalSource"]==1 &&
                        m.Integers["totkNormalSource"]==2))
                        throw new Exception("Missing Fire Temple rail metal or normal map.");
                    if (temple && !fireMaterials.Any(m=>m.Textures[0]?.Name=="CmnTex_9a16e9e3cbcb714a3c3232480c5ec9ca" &&
                        m.Integers["totkDepthsBeacon"]==2 && m.Integers["totkEmissionIsMask"]==1))
                        throw new Exception("Missing Fire Temple train light mask.");
                }
                var caveNames = view.Assets!.Model.Meshes.Where(m => m.Material.Cave != null)
                    .Select(m => m.Name.Split('/')[0]).ToHashSet();
                if (directory == "Sky")
                {
                    foreach (var actor in view.Assets.Scene.Actors.Where(a => a.Name.StartsWith("SkyIsland_Cannon_")))
                    {
                        var shell = view.Assets.Model.Meshes.First(m => m.Name.StartsWith("cave:" + actor.Name + "/"));
                        var p = shell.Vertices;
                        if (Vector3.Distance(actor.Position, new Vector3(p[0],p[1],p[2])) > 500)
                            throw new Exception("Unplaced island terrain: " + actor.Name);
                    }
                }
                if (greatSky && (caveNames.Count(n => n.StartsWith("cave:SkyIsland_")) != 33 ||
                    caveNames.Count(n => n.StartsWith("cave:Cave_")) != 5 || caveNames.Contains("cave:SkyIsland_CentralHyrule_0004")))
                    throw new Exception("Great Sky Island terrain mismatch: " + string.Join(", ", caveNames));
                if (greatSky)
                {
                    var modes = view.Assets.Model.Meshes.Select(m=>m.Material.Totk?.Integers.GetValueOrDefault("totkSkyFinish")).ToHashSet();
                    if (!Enumerable.Range(1,6).All(i=>modes.Contains(i)))
                        throw new Exception("Missing sky material graph: " + string.Join(",",modes));
                    var walls = view.Assets.Model.Meshes.Select(m=>m.Material.Totk).OfType<HKCLTool.TotkPreviewMaterial>()
                        .Where(m=>m.Integers.GetValueOrDefault("totkSkyFinish")==6).Distinct().ToArray();
                    if (!walls.Select(m=>m.Integers["totkLayerNormal"]).ToHashSet().SetEquals([3,4]) ||
                        walls.Any(m=>m.Integers["totkVertexCoverage"]!=0 || m.Integers["totkAlbedoSource"]!=0))
                        throw new Exception("Incorrect sky cliff base or coat sampler.");
                    var surface = view.Assets.Model.Meshes.First(m=>m.Material.Cave != null).Material.Terrain;
                    if (surface == null || surface.Detail.Length == 0 || surface.Detail.Length != surface.Albedo.Length)
                        throw new Exception("Sky terrain detail missing");
                    Console.WriteLine($"PASS: {caveNames.Count} island shells and caves, {surface.Detail.Length} packed terrain layers, six sky material modes.");
                    var sheets = view.Assets.Model.Meshes.Select(m=>m.Material.Totk).OfType<HKCLTool.TotkPreviewMaterial>()
                        .Where(m=>m.Integers.GetValueOrDefault("totkSkyCascade") >= 3).Distinct().ToArray();
                    if (!sheets.Select(m=>m.Integers["totkSkyCascade"]).ToHashSet().SetEquals([3,4,5,6]))
                        throw new Exception("Missing island waterfall material layout.");
                    var pools = view.Assets.Model.Meshes.Where(m=>m.Material.Field is { Water:true, DisplaySrgb:true }).ToArray();
                    if (!pools.Any(m=>m.Name.Contains("SkyObj_BaseWater_A_04") && m.Material.Field!.Flow != null) ||
                        !pools.Any(m=>m.NormalTexture?.Name == "CmnTex_IceWater01_Nrm" && m.Material.Field!.Flow != null))
                        throw new Exception("Missing mesh-mapped or cold island basin.");
                    foreach (var clip in view.Assets.Animations) clip.Sample(0);
                    var offset = sheets.Select(m=>m.Vectors["totkTextureSrt0"].W).ToArray();
                    foreach (var clip in view.Assets.Animations) clip.Sample(1);
                    for (int i=0; i<sheets.Length; i++)
                        if (sheets[i].Integers["totkSkyCascade"] == 3 &&
                            Math.Abs(sheets[i].Vectors["totkTextureSrt0"].W - offset[i] + .60f) > .001f)
                            throw new Exception("Connected falls lost their downhill SRT track.");
                    foreach (var clip in view.Assets.Animations) clip.Sample(0);
                    Console.WriteLine($"PASS: {sheets.Length} island cascade materials, {pools.Length} pool meshes.");
                }
                if (town && (!caveNames.Contains("cave:Cave_CentralHyrule_0004") ||
                    caveNames.Any(n => n.Contains("GanonBattel") || n.Contains("OpeningSealedShrine"))))
                    throw new Exception("Surface chasm or descent routed incorrectly");
                if (Path.GetFileName(Source).StartsWith("Set_HyruleCastle_IslandGround_A_") &&
                    !caveNames.Contains("cave:SkyIsland_CentralHyrule_0004"))
                    throw new Exception("Missing castle island base");
                if (directory == "MinusField")
                {
                    var scene = view.Assets;
                    if (soulTour)
                    {
                        var modes = scene.Model.Meshes.Select(m=>m.Material.Totk?.Integers.GetValueOrDefault("totkSpiritSurface")).ToHashSet();
                        int[] required = depthsCell == "G-8" ? [1,4,7,10,12,13,15,16] : [2,5,6];
                        foreach (int mode in required)
                            if (!modes.Contains(mode)) throw new Exception($"Missing Spirit material {mode} in {depthsCell}");
                        if (scene.Model.Meshes.Any(m=>m.Name.Contains("Ceiling2__") &&
                            m.Material.Totk?.Textures[0]?.Name == "Mt_MinusObj_RaumiLabo_J_Alb"))
                            throw new Exception("Occluder over Spirit Temple floor.");
                        Console.WriteLine($"PASS: {depthsCell} Spirit material bindings.");
                    }
                    if (depthsCell is "E-6" or "F-7" or "B-3")
                    {
                        var materials = scene.Model.Meshes.Select(m => m.Material.Totk).OfType<HKCLTool.TotkPreviewMaterial>().Distinct().ToArray();
                        bool Mode(string key,int value) => materials.Any(m => m.Integers.GetValueOrDefault(key) == value);
                        if (depthsCell == "B-3")
                        {
                            if (!Mode("totkYigaMark",1) || !Mode("totkDepthsBeacon",2) || !Mode("totkDepthsStructure",3))
                                throw new Exception("Missing Yiga fabric, lantern or timber bindings.");
                        }
                        else if (!Mode("totkDepthsBeacon",1) || !Mode("totkDepthsStructure",2) ||
                            !materials.Any(m => m.Integers.GetValueOrDefault("totkDepthsStructure") == 1 &&
                                m.Integers.GetValueOrDefault("totkLayerNormal") == 3))
                            throw new Exception("Missing mine lantern, metal or layered masonry bindings.");
                        if (materials.Any(m => m.Integers.GetValueOrDefault("totkDepthsBeacon") != 0 &&
                            m.Integers.GetValueOrDefault("totkEmissionSource") < 0))
                            throw new Exception("Unlit fixture registered as a light.");
                        Console.WriteLine($"PASS: {depthsCell} underground structure materials.");
                        if (scene.Model.Meshes.Any(m => m.Name.EndsWith("__Mt_ShadowModel",StringComparison.Ordinal)
                            && m.Material.Totk is {} proxy && proxy.Textures.All(t => t == null)))
                            throw new Exception("Textureless shadow proxy in visible geometry.");
                    }
                    if (Path.GetFileName(Source).StartsWith("F-4_"))
                    {
                        var materials = scene.Model.Meshes.Select(m => m.Material.Totk).OfType<HKCLTool.TotkPreviewMaterial>().Distinct().ToArray();
                        bool HasMode(string key, int mode) => materials.Any(m => m.Integers.GetValueOrDefault(key) == mode);
                        if (scene.Sky is not { Gloom: { Width: 1000, Height: 800 }, Veins: not null } ||
                            !HasMode("totkGloom",1) || !HasMode("totkZonaite",1) || !HasMode("totkZonaite",2) ||
                            !HasMode("totkLuminous",4) || !HasMode("totkLuminous",5))
                            throw new Exception("Missing Depths Gloom, Zonaite or luminous grass bindings.");
                        Console.WriteLine("PASS: F-4 ground Gloom, root veins, Zonaite and luminous grass.");
                        var fx = scene.Sky.Particles ?? throw new Exception("Missing Depths PTCL");
                        var ground = fx.Instances.Where(i=>i.Gloom != null && i.World.IsIdentity).ToArray();
                        var seeds = ground.SelectMany(i=>i.Gloom!.Points).ToArray();
                        if (!fx.Libraries.TryGetValue(Ptcl.Lightroot,out var layers) || layers.Select(l=>l.Mode).Distinct().Count()!=8 ||
                            !fx.Instances.Any(i=>i.Gloom != null && !i.World.IsIdentity) ||
                            seeds.Length==0 || ground.Any(i=>i.Gloom!.Points.Length>64 || i.Layers.Length!=4) ||
                            seeds.Any(p=>Ptcl.Coverage(scene.Sky.Gloom,new(p.X,p.Y,p.Z))<.54f))
                            throw new Exception("Invalid Depths PTCL: "+string.Join("; ",scene.Warnings.Where(w=>w.Contains("PTCL"))));
                        Console.WriteLine($"PASS: Lightroot and Gloom banks, {seeds.Length} ground sources in {ground.Length} batches.");
                    }
                    if (!scene.Model.Meshes.Any(m => m.Name.StartsWith(PhysicsTool.Core.TotkDepthsShell.Prefix)))
                        throw new Exception("Missing Depths geometry: " + string.Join("; ", scene.Warnings.Where(w => w.StartsWith("Depths shell"))));
                    var walls = scene.Model.Meshes.Where(m => m.Name.StartsWith(PhysicsTool.Core.TotkDepthsShell.Prefix));
                    if (walls.Any(m => m.Material.Cave?.Textures is not [not null, not null]))
                        throw new Exception("Missing wall or ledge texture");
                    var roots = scene.Model.Meshes.Where(m => m.Name.Contains(":FldObj_MinusFieldCheckPoint_A_01/")).ToArray();
                    if (roots.Length > 0)
                    {
                        var modes = roots.Select(m => m.Material.Totk?.Integers.GetValueOrDefault("totkLightroot")).ToHashSet();
                        if (!modes.Contains(1) || !modes.Contains(2) || !modes.Contains(3) ||
                            !roots.Any(m => m.Name.Contains("/CheckPoint_CoreA__")))
                            throw new Exception("Lightroot bark, glow mask, or light source missing");
                        Console.WriteLine("PASS: Lightroot bark, glow mask and core.");
                    }
                    var terrain = scene.Model.Meshes.Where(m => m.Name.StartsWith("terrain:MinusField/")).ToArray();
                    if (terrain.Length == 0 || scene.TerrainStartPosition is not { Y: < 0 } ||
                        scene.Model.Meshes.Any(m => m.Name.StartsWith("terrain:MainField/") || m.Name.StartsWith("water:MainField/")))
                        throw new Exception("Missing Depths floor or mixed surface assets");
                    var water = scene.Model.Meshes.Where(m => m.Name.StartsWith("water:MinusField/")).ToArray();
                    if (terrain.Concat(water).Any(m => m.Indices.Any(i => m.Vertices[i * 8 + 1] >= 0)))
                        throw new Exception("Depths height origin missing");
                    Console.WriteLine($"PASS: {terrain.Length} underground terrain chunks, {water.Length} water meshes at {scene.TerrainStartPosition}.");
                }
                if (rito || zora)
                {
                    int border = rito ? -2000 : 0, center = rito ? -3600 : 3650, direction = rito ? -1 : 1;
                    float level = rito ? 171.7f : 316f;
                    var rows = new HashSet<(float X, float Distance)>();
                    foreach (var mesh in view.Assets!.Model.Meshes.Where(m => m.Name.StartsWith("water:MainField/")))
                    {
                        var v = mesh.Vertices;
                        for (int i = 0; i < v.Length; i += 8)
                            if (Math.Abs(v[i] - center) <= 200 && Math.Abs(v[i+1] - level) < 1 && v[i+7] == 0)
                                rows.Add((v[i], (v[i+2] - border) * direction));
                    }
                    int spans = rows.Where(p => p.Distance == 0).Count(p => Enumerable.Range(-5, 26).All(i => rows.Contains((p.X,i*2))));
                    if (spans < 20) throw new Exception($"Lake cuts off or fades at the section edge: {spans} complete spans");
                    Console.WriteLine($"PASS: {spans} continuous lake spans across Z={border}.");
                }
                view.ModelSurface.CastShadows = true;
                if (castle && view.Editing is { } keep)
                {
                    if (!view.SanctumState.IsVisible || view.ReliefState.IsVisible)
                        throw new Exception("Incorrect castle settings");
                    foreach (var phase in Enum.GetValues<PhysicsTool.Core.SanctumPhase>())
                    {
                        view.SanctumState.SelectedIndex = (int)phase;
                        void Visible(string name, bool expected)
                        {
                            var ids = keep.Model.Meshes.Select((m,i)=>(m,i)).Where(p=>
                                PhysicsTool.Core.ShrineSceneAssets.MeshActorIndex(p.m) is int owner &&
                                keep.Scene.Actors[owner].Name == name).Select(p=>p.i).ToArray();
                            if (ids.Length == 0 || ids.Any(i=>view.Viewport.HiddenMeshes.Contains(i)==expected))
                                throw new Exception($"Incorrect {phase} visibility for {name}");
                        }
                        bool battle = phase == PhysicsTool.Core.SanctumPhase.Battle;
                        bool all = phase == PhysicsTool.Core.SanctumPhase.All;
                        Visible("TwnObj_HyruleCastle_A_01",true);
                        Visible("TwnObj_HyruleCastle_A_02",!battle);
                        Visible("TwnObj_HyruleCastle_Battle_A_01",battle || all);
                        Visible("Enemy_PhantomGanon",battle || all);
                    }
                    if (keep.Dirty) throw new Exception("Sanctum preview modified castle placements");
                    view.SanctumState.SelectedIndex = (int)PhysicsTool.Core.SanctumPhase.Cleared;
                    Console.WriteLine("PASS: castle interior and encounter switch together.");
                }
                if (interior)
                {
                    var fx=view.ModelSurface!.TotkSky?.Particles ?? throw new Exception("No interior particles");
                    foreach (var pair in fx.Libraries)
                        Console.WriteLine(pair.Key+": "+string.Join(", ",pair.Value.Select(l=>$"{l.Mode}:{l.Count}")));
                    foreach (var warning in view.Assets!.Warnings.Where(w=>w.StartsWith("PTCL"))) Console.WriteLine(warning);
                    var goal=view.Assets.Scene.Actors.Single(a=>a.Name==Ptcl.Goal);
                    var mark=fx.Libraries[Ptcl.Goal].Single(l=>l.Mode==Ptcl.Kind.Mark);
                    if (Vector3.Distance(mark.Position,new(0,2.6873f,6.8f))>.001f ||
                        fx.Libraries[Ptcl.Goal].Single(l=>l.Mode==Ptcl.Kind.String).Path==null)
                        throw new Exception("Incorrect terminal socket or missing energy path.");
                    foreach (var k in new[]{Ptcl.Kind.Mark,Ptcl.Kind.Letters,Ptcl.Kind.Screen,Ptcl.Kind.Aura,
                        Ptcl.Kind.String,Ptcl.Kind.Glyphs,Ptcl.Kind.Sparks,Ptcl.Kind.Portal,Ptcl.Kind.PortalMotes})
                        if (!fx.Instances.Any(i=>i.Layers.Any(l=>l.Mode==k))) throw new Exception("Missing shrine layer: "+k);
                    if (fx.Place(view.Assets.Scene.Actors,new HashSet<int>{goal.Index}).Instances.Any(i=>i.Layers==fx.Libraries[Ptcl.Goal]))
                        throw new Exception("Hidden shrine goal still emitted particles.");
                    if (view.Assets.Scene.Actors.Any(a=>a.Name==Ptcl.Band) &&
                        !fx.Instances.Any(i=>i.Layers.Any(l=>l.Mode==Ptcl.Kind.BandLine)))
                        throw new Exception("Missing shrine horizon.");
                }
                if (forest && view.Editing is { } grove)
                {
                    if (!view.RegionalState.IsVisible || view.ReliefState.IsVisible || view.SanctumState.IsVisible)
                        throw new Exception("Incorrect F-2 render settings");
                    var meshes = grove.Model.Meshes.Select((m,i)=>(owner:PhysicsTool.Core.ShrineSceneAssets.MeshActorIndex(m),i))
                        .ToLookup(p => p.owner, p => p.i);
                    foreach (bool restored in new[] { false, true })
                    {
                        view.RegionalState.IsChecked = restored;
                        void Visible(string name, bool expected, string label = "")
                        {
                            var actor = grove.Scene.Actors.First(a=>a.Name==name && a.Label==label);
                            var ids = meshes[actor.Index];
                            if (!ids.Any() || ids.Any(i=>view.Viewport.HiddenMeshes.Contains(i)==expected))
                                throw new Exception($"Wrong F-2 visibility: {actor}, restored={restored}");
                        }
                        Visible("Npc_kokiri004", !restored, "Before_killedEnemy");
                        Visible("Npc_kokiri004", restored);
                        Visible("BackseatKorok_0", restored);
                        Visible("TwnObj_Village_KorokShopLeaf_A_01", restored);
                        Visible("TwnObj_Village_Korok_DekuTree_A_01", true);
                        var active=view.ModelSurface.TotkSky!.Particles!.Instances.SelectMany(i=>i.Layers).ToArray();
                        if (active.Any(l=>l.Mode==Ptcl.Kind.SunShaft)!=restored ||
                            active.Any(l=>l.Mode==Ptcl.Kind.ForestMist)==restored)
                            throw new Exception("Incorrect forest particle state.");
                        if (grove.Dirty || view.ModelSurface.ForestAffected == restored)
                            throw new Exception("Forest toggle dirtied the map or failed to update shading");
                    }
                    Console.WriteLine("PASS: F-2 preview switches residents and shop without editing placements.");
                }
                if (rito && view.Editing is { } ritoEditor)
                {
                    if (!view.RegionalState.IsVisible || view.ReliefState.IsVisible)
                        throw new Exception("Incorrect B-3 render settings");
                    var actors = ritoEditor.Scene.Actors;
                    foreach (bool restored in new[] { false, true })
                    {
                        view.RegionalState.IsChecked = restored;
                        foreach (string flag in new[] { "SageOfWind_IsRitoPlazaSnow", "SageOfWind_AbnormalWeatherDisappearDemo_Played", "TwnObj_CloverCompanySnow_A_01" })
                        {
                            var example = actors.First(a=>(a.PresenceFlag==flag || a.Name==flag) && !a.Name.EndsWith("_Far"));
                            var ids = ritoEditor.Model.Meshes.Select((m,i)=>(m,i)).Where(p=>PhysicsTool.Core.ShrineSceneAssets.MeshActorIndex(p.m)==example.Index).ToArray();
                            bool hidden = flag.Contains("Snow") ? restored : !restored;
                            if (ids.Length==0 || ids.Any(p=>view.Viewport.HiddenMeshes.Contains(p.i)!=hidden)) throw new Exception("Wrong Rito visibility: "+flag);
                        }
                    }
                    if (ritoEditor.Dirty) throw new Exception("Preview modified the scene");
                    var chest = actors.First(a=>a.Name=="TBox_Field_Iron" && a.Chest?.Mimic=="Snow_SnowPowder_A");
                    var changed = new PhysicsTool.Core.ChestSettings("PutRupee_Purple","Sand_HardMad_A");
                    var list = view.GetVisualDescendants().OfType<ListBox>().Single(l=>l.Name=="ShrineActors");
                    if (!list.Items.Cast<PhysicsTool.Core.ShrineActor>().Contains(chest)) view.RegionalState.IsChecked=false;
                    list.SelectedItem = chest;
                    window.UpdateLayout();
                    var field = view.GetVisualDescendants().OfType<AutoCompleteBox>().Single(c=>c.Name=="ChestDrop");
                    var texture = view.GetVisualDescendants().OfType<ComboBox>().Single(c=>c.Name=="ChestMimic");
                    if (field.Text!=chest.Chest!.Drop || !Equals(texture.SelectedItem,chest.Chest.Mimic)) throw new Exception("Chest inspector lost its initial values.");
                    field.Text=changed.Drop;
                    texture.SelectedItem=changed.Mimic;
                    void Click(string label) => view.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Click("Apply chest");
                    if (ritoEditor.Scene.Actors[chest.Index].Chest!=changed) throw new Exception("Chest inspector did not apply");
                    Click("Undo");
                    if (ritoEditor.Scene.Actors[chest.Index].Chest!=chest.Chest) throw new Exception("Chest undo failed");
                    Click("Redo");
                    var folder = ritoEditor.Save(Output);
                    var exported = Path.Combine(folder,"romfs",Path.GetRelativePath(ritoEditor.ResourceRoot,chest.SourceScene));
                    var saved = PhysicsTool.Core.ShrineSceneDocument.Load(exported,[ritoEditor.ResourceRoot]).Actors.Single(a=>a.Hash==chest.Hash);
                    if (saved.Chest!=changed || !saved.Parameters.SequenceEqual(chest.Parameters) || saved.Groups.Count!=chest.Groups.Count ||
                        saved.Position!=chest.LocalPosition || ritoEditor.HasFieldChanges) throw new Exception("Chest round trip failed");
                    Click("Undo");
                    list.SelectedItems?.Clear();
                    view.RegionalState.IsChecked=true;
                    Console.WriteLine($"PASS: B-3 regional preview and chest {chest.Hash:x16} edit, undo, redo and reload.");
                }
                if(zora && view.Assets is {} assets)
                {
                    var editor = view.Editing ?? throw new Exception("No I-4 editor");
                    var caveMeshes = assets.Model.Meshes.Where(m => m.Material.Cave != null).ToArray();
                    var terrain = assets.Model.Meshes.First(m => m.Name.StartsWith("terrain:MainField/")).Material.Terrain;
                    if (terrain == null || caveMeshes.Length == 0 || caveMeshes.Any(m => !ReferenceEquals(m.Material.Terrain,terrain)))
                        throw new Exception("I-4 caves must share the ground surface.");
                    var colors = caveMeshes.SelectMany(m => m.Material.Cave!.Textures).Distinct().ToArray();
                    int mapped = colors.Count(tex => tex != null && Array.IndexOf(terrain.Albedo,tex) >= 0);
                    if (mapped == 0 || mapped != colors.Length || terrain.Albedo.Length != terrain.Detail.Length)
                        throw new Exception($"Missing I-4 cave detail layers: {mapped}/{colors.Length} matched.");
                    Console.WriteLine($"PASS: {mapped}/{colors.Length} I-4 cave textures share ground color and detail arrays.");
                    var chest = assets.Scene.Actors.Single(a=>a.Hash==0xe73c54e56200079bUL);
                    if (editor.PlacementOnly || !editor.HasFieldEntry(chest) || editor.EditRestriction(chest.Index) != null)
                        throw new Exception("I-4 retreat chest locked: "+editor.EditRestriction(chest.Index));
                    if (!assets.Scene.Actors.Any(a=>a.Name=="FldObj_CliffZoraWall_A_01" && editor.EditRestriction(a.Index)==null))
                        throw new Exception("I-4 cliff collision unavailable.");
                    Console.WriteLine("PASS: I-4 cave chest and surface cliff editable in coordinated mode.");
                    var marker = assets.Scene.Actors.First(a => assets.NonPhysicalActors.Contains(a.Name) && !editor.HasFieldEntry(a)
                        && a.ParentIndex<0 && a.MergedPath.Length==0 && editor.EditRestriction(a.Index)==null);
                    Console.WriteLine($"PASS: {marker.Name} without a physics component is editable.");
                    var expected = new Dictionary<string,bool> {
                        ["FldObj_HoleWhirlingWaves_A_03"]=false, ["FldObj_HoleWhirlingWaves_A_04"]=true,
                        ["TwnObj_Village_ZoraWaterFall_A_01"]=true, ["TwnObj_Village_ZoraWaterFallDirty_A_01"]=false,
                        ["SkyObj_WaterFall_LargeDirty_A_01"]=false, ["SkyObj_WaterFall_Large_A_01"]=true,
                        ["FldObj_Tar_S_04"]=false, ["FldObj_Zora_ParkWaterDirty_A_01"]=false, ["FldObj_Zora_ParkWater_A_01"]=true };
                    var pair=assets.Scene.Actors.Where(a=>expected.ContainsKey(a.Name)).ToArray();
                    var placedWater=assets.Model.Meshes.Where(m=>m.Material.Field is { Water:true } && PhysicsTool.Core.ShrineSceneAssets.MeshActorIndex(m)!=null).ToArray();
                    var fieldWater=assets.Model.Meshes.Where(m=>m.Material.Field is { Water:true } && m.Name.StartsWith("water:MainField/")).ToArray();
                    var pools = assets.Model.Meshes.Where(m => m.Name.StartsWith("water:MainField/") && m.Name.EndsWith("/8")).ToArray();
                    if (!pools.Any(m => m.Name == "water:MainField/3000,-1000/300,350/8") ||
                        pools.Any(m => m.Material.Field is not { Water:true, DisplaySrgb:true }))
                        throw new Exception("Lanayru type 8 pools bypassed the field water pass.");
                    Console.WriteLine($"PASS: {pools.Length} Lanayru pool tiles use the animated water pass.");
                    if (fieldWater.Length == 0 || fieldWater.Any(m => m.NormalTexture?.Name != "TerraWater01_Nrm") ||
                        placedWater.Any(m => m.NormalTexture?.Name is not ("TerraWater01_Nrm" or "DungeonWater01_Nrm")))
                        throw new Exception("Missing field or placed water normals in I-4.");
                    Console.WriteLine($"PASS: {fieldWater.Length} field and {placedWater.Length} placed water meshes have wave textures.");
                    if(!placedWater.Any(m=>m.Name.Contains("FldObj_Zora_ParkWater_A_01/")) ||
                        !placedWater.Any(m=>m.Name.Contains("FldObj_Zora_ParkWaterDirty_A_01/")))
                        throw new Exception("Clean and affected placed pools must use the shared field water pass.");
                    if (pair.Select(a=>a.Name).Distinct().Count()!=expected.Count) throw new Exception("I-4 state fixtures missing");
                    if(pair.Select(a=>a.PresenceNegated).Distinct().Count()!=2 || !view.RegionalState.IsVisible) throw new Exception("Zora state pair missing");
                    foreach(bool restored in new[]{true,false,true})
                    {
                        view.RegionalState.IsChecked=restored;
                        var water=assets.Model.Meshes.Select(m=>m.Material.Field).Where(f=>f is { Water:true,DisplaySrgb:true }).ToArray();
                        if(water.Length==0 || water.Any(f=>f!.SludgePreview==restored)) throw new Exception("Incorrect standard water state");
                        foreach(var actor in pair)
                        {
                            var meshes=assets.Model.Meshes.Select((m,i)=>(m,i)).Where(p=>PhysicsTool.Core.ShrineSceneAssets.MeshActorIndex(p.m)==actor.Index).ToArray();
                            if(meshes.Length==0 || meshes.Any(p=>view.Viewport.HiddenMeshes.Contains(p.i)!=(expected[actor.Name]!=restored))) throw new Exception("Incorrect visibility: "+actor.Name);
                        }
                        if(view.Editing?.Dirty==true) throw new Exception("Regional preview changed placements");
                    }
                    Console.WriteLine("PASS: I-4 paired waterfalls, restored/affected/restored, no placement edits.");
                    if (!view.ReliefState.IsVisible) throw new Exception("I-4 relief group missing.");
                    foreach (var name in new[]{"TwnObj_Village_Zora_Retreat_B_01","TwnObj_Village_ZoraRoyalRoom_A_01_02","TwnObj_Village_ZoraPillar_B_06"})
                        if (!assets.Model.Meshes.Any(m=>m.Name.Contains(":"+name+"/") && !PhysicsTool.Core.BotwMapMarker.IsMarker(m)))
                            throw new Exception("Retreat geometry missing: "+name);
                    foreach (int state in new[]{0,1,2,0}) {
                        view.ReliefState.SelectedIndex=state;
                        foreach (var actor in assets.Scene.Actors.Where(a=>a.Name is "FldObj_RockZoraRelief_Unite_A_01" or "FldObj_RockZoraRelief_Base_A_01" or "Obj_RockZoraRelief_Piece_A_01")) {
                            bool hidden=state!=2 && (state==0)==actor.Name.Contains("_Unite_");
                            if (assets.Model.Meshes.Select((m,i)=>(m,i)).Where(p=>PhysicsTool.Core.ShrineSceneAssets.MeshActorIndex(p.m)==actor.Index).Any(p=>view.Viewport.HiddenMeshes.Contains(p.i)!=hidden))
                                throw new Exception("Relief visibility: "+actor.Name);
                        }
                    }
                    if(view.Editing?.Dirty==true) throw new Exception("Relief preview changed placements");
                    Console.WriteLine("PASS: I-4 broken, repaired and all relief placements.");
                    // Keep the affected variant visible for captures focused on the statue sludge.
                    if (Focus is {} camera && pair.Any(a => a.Name == "FldObj_Tar_S_04" &&
                        System.Numerics.Vector3.DistanceSquared(camera, a.Position) < 100))
                        view.RegionalState.IsChecked = false;
                }
                Request();
            }
            catch (Exception ex) { Finish(ex.ToString()); }
        };
        view.ModelSurface.FrameCaptured += (pixels, width, height) =>
        {
            try
            {
                // Let the scene's initial layout/camera placement finish before
                // choosing a close view of the loaded geometry.
                if (stage < 0)
                {
                    PhysicsTool.Core.TotkSkyLayer? expected = directory switch
                    {
                        "MainField" => PhysicsTool.Core.TotkSkyLayer.Surface,
                        "SmallDungeon" => PhysicsTool.Core.TotkSkyLayer.Interior,
                        "Sky" or "Castle" => PhysicsTool.Core.TotkSkyLayer.Islands,
                        "MinusField" => PhysicsTool.Core.TotkSkyLayer.Depths,
                        "LargeDungeon" when waterTemple || windTemple => PhysicsTool.Core.TotkSkyLayer.Islands,
                        "LargeDungeon" when temple => PhysicsTool.Core.TotkSkyLayer.Depths,
                        "LargeDungeon" when lightning => PhysicsTool.Core.TotkSkyLayer.Surface,
                        _ => null
                    };
                    if (view.ModelSurface.TotkSky?.Layer != expected)
                        throw new Exception("Unexpected atmosphere for " + directory);
                    if (interior && view.ModelSurface.TotkSky is not { Sun:null, Clouds:null })
                        throw new Exception("Outdoor sky resources in a shrine.");
                    if (skyStep < 3)
                    {
                        if (skyStep > 0)
                        {
                            using var frame = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
                            for (int y = 0; y < height; y++)
                                Marshal.Copy(pixels, y * width * 4, frame.GetPixels() + (height - 1 - y) * frame.RowBytes, width * 4);
                            using var capture = frame.Encode(SKEncodedImageFormat.Png, 100);
                            File.WriteAllBytes(Path.Combine(Output, skyStep == 1 ? "sun.png" : "horizon.png"), capture.ToArray());
                            var centre = frame.GetPixel(width / 2, height / 2);
                            if (skyStep == 1 && (centre.Red < 245 || centre.Green < 240 || centre.Blue < 215 ||
                                frame.GetPixel(width / 4, height / 2).Red >= centre.Red - 20))
                                throw new Exception("Sun missing or misaligned with the directional light: " + centre);
                        }
                        if (++skyStep < 3)
                        {
                            var sun = BotwMapSky.Sun;
                            view.Viewport.StartFlyAt(new(0,4000,0));
                            if (skyStep == 1) view.Viewport.Orbit(MathF.Atan2(sun.X, -sun.Z), -MathF.Asin(sun.Y));
                            else view.Viewport.Orbit(0, islands ? 0.32f : -0.18f);
                            Dispatcher.UIThread.Post(Request, DispatcherPriority.Background);
                            return;
                        }
                        Console.WriteLine("PASS: " + directory + " atmosphere and aligned sun.");
                    }
                    stage = 0;
                    if (poolView || lakeView) view.ModelSurface.FieldTimeOverride = 0;
                    if (view.Editing is {} edit && edit.Scene.Actors.FirstOrDefault(a=>a.Hash==0xe73c54e56200079bUL) is {} chest)
                    {
                        uploadsBeforeMove = view.ModelSurface.MeshUploadCount;
                        shadowPasses = view.ModelSurface.FieldShadowPasses;
                        edit.Move(chest.Index,chest.LocalPosition + System.Numerics.Vector3.UnitX);
                        view.Viewport.SetModelPose(edit.Model);
                    }
                    view.Viewport.StartFlyAt(Focus ?? view.Assets!.TerrainStartPosition ?? view.Assets!.Scene.Actors[0].Position + new System.Numerics.Vector3(0, 2, 12));
                    if (boltTour || desert)
                    {
                        view.ModelSurface.FieldTimeOverride = 0;
                        if (desert) view.Viewport.StartFlyAt(new(-4519,314,3180));
                        view.Viewport.Orbit(desert ? MathF.PI : 0,.35f);
                    }
                    if (waterTour || windTour)
                    {
                        view.ModelSurface.FieldTimeOverride = 0;
                        view.Viewport.Orbit(MathF.PI,.35f);
                    }
                    if (fireTour)
                    {
                        view.ModelSurface.FieldTimeOverride = 0;
                        view.Viewport.StartFlyAt(temple ? view.Assets!.TerrainStartPosition!.Value : new(1495,-704,-2768));
                        view.Viewport.Orbit(0,.35f);
                    }
                    if (depthsTour)
                    {
                        view.ModelSurface.FieldTimeOverride = 0;
                        view.Viewport.StartFlyAt(new(164,-363,-695));
                        view.Viewport.Orbit(0,.42f);
                    }
                    if (lakeView) view.Viewport.Orbit(0,.65f);
                    if (surface && Focus is { X:-2840, Y:392, Z:-2010 }) view.Viewport.Orbit(0,.68f);
                    if (Focus == null && depthsCell is "E-6" or "B-3")
                    {
                        view.Viewport.StartFlyAt(depthsCell == "B-3" ? new(-3424,-293,-1828) : new(-800,-374,1990));
                        view.Viewport.Orbit(0,.35f);
                    }
                    if (soulTour) { view.ModelSurface.FieldTimeOverride = 0; SoulCamera(0); }
                    if (directory == "Sky" && Focus == null && view.Assets!.TerrainStartPosition != null) view.Viewport.Orbit(0,.32f);
                    if (rito && Focus is { X:-3600, Y:415, Z:-1790 }) view.Viewport.Orbit(0,1.05f);
                    if (!rito && Focus is { X:3650, Y:590, Z:-210 }) view.Viewport.Orbit(MathF.PI,1.05f);
                    if (lowLake) { view.Viewport.Orbit(0,.18f); view.RegionalState.IsChecked = false; }
                    if (retreatView)
                    {
                        view.ModelSurface.FieldTimeOverride = 1;
                        view.Viewport.StartFlyAt(new(3614,282,-552));
                        view.Viewport.Orbit(0,.18f);
                    }
                    Dispatcher.UIThread.Post(Request, DispatcherPriority.Background);
                    return;
                }
                using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
                for (int y = 0; y < height; y++) Marshal.Copy(pixels, y * width * 4, bitmap.GetPixels() + (height - 1 - y) * bitmap.RowBytes, width * 4);
                using var image = SKImage.FromBitmap(bitmap); using var png = image.Encode(SKEncodedImageFormat.Png, 100);
                Console.WriteLine($"Frame {stage}: {view.ModelSurface.LastVisibleMeshes} visible meshes, {view.ModelSurface.LastMaterialUpdates} material uploads, {view.ModelSurface.LastRenderMilliseconds:0.00} ms render submission; depth {view.ModelSurface.DepthBits} bits.");
                if (view.ModelSurface.DepthBits < 24) throw new Exception("Shrine framebuffer has insufficient depth precision");
                Console.WriteLine($"Instanced batches: {view.ModelSurface.LastBatches}, draws saved: {view.ModelSurface.LastSavedDraws}, LOD meshes: {view.ModelSurface.LastLodMeshes}, triangles saved: {view.ModelSurface.LastLodSavings}");
                if (sampleStep<=samples.Length*3 && samples.Length!=0)
                {
                    if (sampleStep!=0)
                    {
                        File.WriteAllBytes(Path.Combine(Output,$"{series}-{sampleStep}.png"),png.ToArray());
                        if (sampleStep%3!=1)
                        {
                            int changed=0;
                            for (int i=0;i<width*height*4;i+=4)
                                if (Math.Abs(pixels[i]-particleStill![i])+Math.Abs(pixels[i+1]-particleStill[i+1])+
                                    Math.Abs(pixels[i+2]-particleStill[i+2])>12) changed++;
                            Console.WriteLine($"{series} PTCL {sampleStep}: {changed} changed pixels");
                            if (changed<100) throw new Exception("Invisible or stationary "+series+" effect at "+sampleStep);
                        }
                        particleStill=pixels.ToArray();
                    }
                    if (sampleStep++<samples.Length*3)
                    {
                        var point=samples[(sampleStep-1)/3];
                        view.ParticleEffects.IsChecked=sampleStep%3!=1;
                        view.ModelSurface.FieldTimeOverride=sampleStep%3==0 ? .87f : 0;
                        view.Viewport.StartFlyAt(point.Eye);
                        view.Viewport.Orbit(0,point.Pitch);
                        Request(); return;
                    }
                }
                if ((hearthTour.Length==3 || puzzleTour.Length==6 && view.OpenShrines.IsVisible) && doorStep<=4)
                {
                    var fx=view.Assets!.Sky!.Particles!;
                    var shrine=view.Assets.Scene.Actors.First(a=>a.Name==Ptcl.Entrance).WorldTransform;
                    if (doorStep>0)
                    {
                        File.WriteAllBytes(Path.Combine(Output,$"entrance-{doorStep}.png"),png.ToArray());
                        if (doorStep==1) particleStill=pixels.ToArray();
                        if (doorStep==2)
                        {
                            var active=view.ModelSurface.TotkSky!.Particles!.Instances;
                            if (!active.Any(i=>i.Layers.Any(l=>l.Mode==Ptcl.Kind.ShrineInterior)) ||
                                !active.Any(i=>i.Layers.Any(l=>l.Mode==Ptcl.Kind.Aura)) ||
                                active.Any(i=>ReferenceEquals(i.Layers,fx.Libraries[Ptcl.Gate])))
                                throw new Exception("Shrine states overlap");
                            int delta=0;
                            for(int p=0;p<pixels.Length;p+=4)
                                if (Math.Abs(pixels[p+1]-particleStill![p+1])>16) delta++;
                            if (delta<width*height/50) throw new Exception("Opening the shrine did not reveal the room");
                        }
                    }
                    if (doorStep==0)
                    {
                        particleDirty=view.Editing!.Dirty;
                        Console.WriteLine("Door: "+string.Join(", ",fx.Libraries[Ptcl.Gate].Select(l=>l.Mode+" "+l.Position))+
                            " room layers "+fx.OpenEntrance.Length+" "+string.Join("; ",view.Assets.Warnings.Where(w=>w.Contains("Shrine interior"))));
                        if (fx.OpenEntrance.Length<3 || !view.OpenShrines.IsVisible ||
                            fx.Libraries[Ptcl.Gate].Count(l=>l.Mode==Ptcl.Kind.Screen)!=2) throw new Exception("Missing portal room or crest beams");
                    }
                    if (view.Editing!.Dirty!=particleDirty) throw new Exception("Entrance preview modified placements");
                    if (++doorStep<=4)
                    {
                        view.OpenShrines.IsChecked=doorStep is 2 or 3 || doorStep==4 && puzzleTour.Length>0;
                        var local=doorStep switch { 3=>new Vector3(1.55f,2.1f,3.1f),4=>new Vector3(0,12,16),_=>new Vector3(0,2.3f,3.1f) };
                        view.Viewport.StartFlyAt(Vector3.Transform(local,shrine));
                        view.Viewport.Orbit(-MathF.Atan2(shrine.M31,shrine.M33),.045f);
                        Request(); return;
                    }
                }
                if (sprayView && ptclStep<8)
                {
                    var effects=view.Assets!.Sky?.Particles ?? throw new Exception("No waterfall banks.");
                    if (ptclStep==0)
                    {
                        particleDirty=view.Editing!.Dirty;
                        var ring=effects.Libraries["SkyObj_WaterFallBottom_A_01"];
                        var line=effects.Libraries["FldObj_WaterFallBottomLanayru_A_02"];
                        if (!ring.Any(l=>l.Mode==PhysicsTool.Core.TotkPtcl.Kind.Impact && l.Mesh!=null && l.Shape==2) ||
                            !ring.Any(l=>l.Mode==PhysicsTool.Core.TotkPtcl.Kind.Mist) ||
                            !line.Any(l=>l.Shape==13 && l.Radius.Z>65 && l.Position.Z>7 && l.Water?.Detail!=null) ||
                            effects.Libraries.Keys.Any(k=>k.EndsWith("_Far")))
                            throw new Exception("Missing line, ring, mist or texture bindings.");
                        Console.WriteLine($"PTCL banks: {effects.Libraries.Count}; "+string.Join("; ",view.Assets.Warnings.Where(w=>w.Contains("PTCL"))));
                    }
                    else File.WriteAllBytes(Path.Combine(Output,$"falls-{ptclStep}.png"),png.ToArray());
                    if (ptclStep is 2 or 3 or 6)
                    {
                        int changed=0;
                        for(int i=0;i<pixels.Length;i+=4)
                            if(Math.Abs(pixels[i+1]-particleStill![i+1])>6) changed++;
                        Console.WriteLine($"Waterfall view {ptclStep}: {changed} changed pixels.");
                        if(changed<width*height/1000) throw new Exception("Waterfall particles missing or static.");
                    }
                    if (view.Editing!.Dirty!=particleDirty) throw new Exception("Particle preview modified placements.");
                    particleStill=pixels.ToArray();
                    ptclStep++;
                    view.RegionalState.IsChecked=ptclStep!=4;
                    view.ParticleEffects.IsChecked=ptclStep is not (1 or 5);
                    view.ModelSurface.FieldTimeOverride=ptclStep==3 ? .64f : 0;
                    if (ptclStep<=4) { view.Viewport.StartFlyAt(Focus!.Value); view.Viewport.Orbit(0,.11f); }
                    else if(ptclStep<=6) { view.Viewport.StartFlyAt(new(3373,290,-740)); view.Viewport.Orbit(.42f,.11f); }
                    else if(ptclStep==7) { view.Viewport.StartFlyAt(new(3658,318,-244)); view.Viewport.Orbit(0,-.02f); }
                    else { view.Viewport.StartFlyAt(new(3608,356,-65)); view.Viewport.Orbit(.24f,.19f); }
                    Dispatcher.UIThread.Post(Request,DispatcherPriority.Background);
                    return;
                }
                if ((diving || rito && Focus is { X:-3658.4f, Y:282, Z:-1785 }) && ptclStep < 7)
                {
                    var library=view.Assets!.Sky?.Particles ?? throw new Exception("Missing shrine PTCL: "+string.Join("; ",view.Assets.Warnings.Where(w=>w.Contains("PTCL"))));
                    // B-3's chest round trip finishes with Undo before the render tour.
                    if (ptclStep==0) particleDirty=view.Editing!.Dirty;
                    if (view.Editing!.Dirty!=particleDirty) throw new Exception("Particle preview changed the edit state.");
                    if (!view.ParticleEffects.IsVisible || !library.Libraries[PhysicsTool.Core.TotkPtcl.Entrance].Any(e=>e.Motion?.Width==500 && e.Path?.Height==24 && e.Count==50)
                        || !library.Libraries[PhysicsTool.Core.TotkPtcl.Gate].Any(e=>e.Mode==PhysicsTool.Core.TotkPtcl.Kind.Mark))
                        throw new Exception("Incomplete shrine particle data.");
                    if (ptclStep>0) File.WriteAllBytes(Path.Combine(Output,$"ptcl-{ptclStep}.png"),png.ToArray());
                    if (ptclStep is 2 or 3 or 5)
                    {
                        int changed=0;
                        for (int i=0;i<pixels.Length;i+=4)
                            if (Math.Abs(pixels[i+1]-particleStill![i+1])>6) changed++;
                        Console.WriteLine($"PTCL view {ptclStep}: {changed} changed pixels.");
                        if (changed<width*height/2000) throw new Exception("Missing shrine particle effect.");
                    }
                    particleStill=pixels.ToArray();
                    ptclStep++;
                    view.ParticleEffects.IsChecked=ptclStep!=1;
                    view.ModelSurface.FieldTimeOverride=ptclStep switch {3=>1.1f,5=>.73f,_=>0f};
                    var targetShrine=diving ? new Vector3(4612.7f,1895,946.3f) : new Vector3(-3652.5f,273.7f,-1806.6f);
                    var anchor=library.Instances.MinBy(i=>Vector3.DistanceSquared(i.World.Translation,targetShrine))!.World;
                    var (local,pitch)=ptclStep switch {
                        4 or 5 => (new Vector3(0,2.5f,3.8f),.03f),
                        6 => (new Vector3(0,123,610),.18f),
                        7 => (new Vector3(0,15,25),.22f),
                        _ => (new Vector3(0,12,24),.045f)
                    };
                    view.Viewport.StartFlyAt(Vector3.Transform(local,anchor));
                    view.Viewport.Orbit(-MathF.Atan2(anchor.M31,anchor.M33),pitch);
                    Request(); return;
                }
                if (diving && ptclStep<16)
                {
                    if (ptclStep==7)
                    {
                        var fx=view.ModelSurface.TotkSky!.Particles!;
                        Console.WriteLine($"Island PTCL: {fx.Puffs.Length} puffs; "+string.Join(", ",fx.IslandLayers.Keys));
                        if (fx.Puffs.Length<=45 || fx.IslandLayers[Ptcl.Kind.HoopDust].Path?.Width!=240 ||
                            fx.IslandLayers[Ptcl.Kind.CloudPuff].Path?.Height!=13 ||
                            !fx.IslandLayers.ContainsKey(Ptcl.Kind.FinishScript))
                            throw new Exception("Incomplete course effects.");
                        var beam=fx.Instances.Single(i=>i.Layers[0].Mode==Ptcl.Kind.GuideBeam);
                        if (Vector3.Distance(beam.Layers[0].Position,new(4612.7f,1895,946.3f))>4 ||
                            Vector3.Distance(beam.World.Translation,new(4828,2003,786))>1)
                            throw new Exception("Wrong shrine matched to the crystal.");
                    }
                    else
                    {
                        File.WriteAllBytes(Path.Combine(Output,$"island-{ptclStep}.png"),png.ToArray());
                        if (ptclStep%2==1)
                        {
                            int changed=0;
                            for (int i=0;i<pixels.Length;i+=4)
                                if (Math.Abs(pixels[i+1]-particleStill![i+1])>5) changed++;
                            Console.WriteLine($"Island PTCL {ptclStep}: {changed} pixels.");
                            if (changed<350) throw new Exception("Missing island effect.");
                        }
                        particleStill=pixels.ToArray();
                    }
                    ptclStep++;
                    view.ParticleEffects.IsChecked=ptclStep%2==1 || ptclStep==16;
                    view.ModelSurface.FieldTimeOverride=0;
                    var (eye,pitch)=ptclStep switch
                    {
                        8 or 9 => (new Vector3(4477.27f,1739,836.75f),1.08f),
                        10 or 11 => (new Vector3(4474,2535,1145),.41f),
                        12 or 13 => (new Vector3(4828.17f,2004,789.83f),.26f),
                        _ => (new Vector3(4475.5f,1252,849),1.05f)
                    };
                    view.Viewport.StartFlyAt(eye);
                    view.Viewport.Orbit(0,pitch);
                    Request(); return;
                }
                if ((desert || hebra || chasm) && ptclStep<7)
                {
                    if (ptclStep>0)
                    {
                        File.WriteAllBytes(Path.Combine(Output,$"storm-{ptclStep}.png"),png.ToArray());
                        if (ptclStep%3!=1)
                        {
                            int changed=0;
                            for (int i=0;i<width*height*4;i+=4)
                                if (Math.Abs(pixels[i]-particleStill![i])+Math.Abs(pixels[i+1]-particleStill[i+1])+
                                    Math.Abs(pixels[i+2]-particleStill[i+2])>12) changed++;
                            Console.WriteLine($"Surface PTCL {ptclStep}: {changed} changed pixels");
                            if (changed<100) throw new Exception("Invisible or stationary field particles");
                        }
                        particleStill=pixels.ToArray();
                    }
                    ++ptclStep;
                    view.ModelSurface.FieldTimeOverride=ptclStep%3==0 ? 1.5f : 0;
                    view.ParticleEffects.IsChecked=ptclStep%3!=1 || ptclStep==7;
                    if (!chasm) view.RegionalState.IsChecked=hebra && ptclStep>3;
                    (Vector3 eye,float pitch) = (desert,ptclStep) switch
                    {
                        (true,7)=>(new Vector3(-4519,314,3180),.35f),
                        (true,<=3)=>(new Vector3(-4485,205,3300),.18f),
                        (true,_)=>(new Vector3(-4519,394,3310),.55f),
                        (false,<=3) when chasm=>(new Vector3(4507,142,3522),.42f),
                        (false,_) when chasm=>(new Vector3(4507,168,3475),1.29f),
                        (false,<=3)=>(new Vector3(-3620,330,-1740),.5f),
                        _=>(new Vector3(-3573,235,-1794),.73f)
                    };
                    view.Viewport.StartFlyAt(eye);
                    view.Viewport.Orbit(desert && ptclStep==7 ? MathF.PI : 0,pitch);
                    Request(); return;
                }
                if (interior && ptclStep < 13)
                {
                    if (ptclStep>0)
                    {
                        File.WriteAllBytes(Path.Combine(Output,$"interior-{ptclStep}.png"),png.ToArray());
                        if (ptclStep%3!=1)
                        {
                            int changed=0;
                            for (int i=0;i<width*height*4;i+=4)
                                if (Math.Abs(pixels[i+1]-particleStill![i+1])>5) changed++;
                            Console.WriteLine($"Interior {ptclStep}: {changed} changed pixels");
                            if (changed<100) throw new Exception("Invisible or stationary shrine particles");
                        }
                        particleStill=pixels.ToArray();
                    }
                    if (++ptclStep<13)
                    {
                        bool angled=ptclStep>9;
                        bool pad=ptclStep<=3 || angled;
                        var pos=view.Assets!.Scene.Actors.Single(a=>a.Name==(pad ? Ptcl.WarpIn : Ptcl.Goal)).Position;
                        view.ModelSurface.FieldTimeOverride=ptclStep%3==0 ? 1.75f : 0;
                        view.ParticleEffects.IsChecked=ptclStep%3!=1;
                        view.Viewport.StartFlyAt(pos+(angled ? new Vector3(5,2,-5) : pad ? new Vector3(0,2,-10) :
                            ptclStep<=6 ? new Vector3(0,3,11) : new Vector3(0,6,24)));
                        view.Viewport.Orbit(angled ? MathF.PI+.56f : pad ? MathF.PI : 0,0);
                        Request(); return;
                    }
                }
                if (diving && regionStep < 10)
                {
                    var effects = view.ModelSurface.TotkSky?.Effects ?? throw new Exception("Missing sky course.");
                    if (effects.Rings.Length != 7 || effects.Rings.Count(r=>r.Finish) != 1 ||
                        effects.Clouds.Count(c=>c.Single) != 45 || effects.Clouds.Length != 46 ||
                        effects.Zones.Length == 0 || view.Editing?.Dirty == true)
                        throw new Exception("Invalid Lanayru course placements.");
                    if (!view.Assets!.Model.Meshes.Any(m=>m.Material.Totk is {} mat &&
                        mat.Integers.GetValueOrDefault("totkKeyCrystal")==1 && mat.Integers["totkEmissionSource"]==5))
                        throw new Exception("Missing KeyStone inscription.");
                    File.WriteAllBytes(Path.Combine(Output,$"dive-{regionStep}.png"),png.ToArray());
                    if (regionStep is 1 or 5 or 7 or 8)
                    {
                        int luminous = 0;
                        for (int i=0;i<width*height*4;i+=4)
                            if (pixels[i+1]>190 && pixels[i+1]>pixels[i]+38 && pixels[i+1]>pixels[i+2]+12)
                                luminous++;
                        if (luminous < width*height/1200)
                            throw new Exception($"Missing luminous ring or crystal at view {regionStep}.");
                    }
                    if (regionStep is 1 or 3 or 5) waterStill = pixels.ToArray();
                    if (regionStep is 2 or 4 or 6)
                    {
                        int changed = 0;
                        for (int i=0;i<width*height*4;i+=4)
                            if (Math.Abs(pixels[i+1]-waterStill![i+1])>4) changed++;
                        Console.WriteLine($"Course {regionStep}: {changed} changed pixels.");
                        if (changed < width*height/3000) throw new Exception("Sky effect not animating.");
                    }
                    regionStep++;
                    view.ModelSurface.FieldTimeOverride = regionStep switch { 2=>.7f, 4=>9f, 6=>1.45f, _=>0f };
                    var (eye,yaw,pitch) = regionStep switch
                    {
                        1 or 2 => (new Vector3(4477.27f,1739,836.75f),0f,1.08f),
                        3 or 4 => (new Vector3(4474,2535,1145),0f,.41f),
                        5 or 6 => (new Vector3(4828.17f,2004,789.83f),0f,.26f),
                        7 => (new Vector3(4475.5f,1252,849),0f,1.05f),
                        8 => (new Vector3(4491,2737,821.5f),-2.3562f,.27f),
                        _ => (new Vector3(4476,2452,952),0f,.39f)
                    };
                    view.Viewport.StartFlyAt(eye);
                    view.Viewport.Orbit(yaw,pitch);
                    Request(); return;
                }
                if ((thunderhead || dragonhead) && ptclStep<6)
                {
                    var storm=view.ModelSurface!.TotkSky?.Thunderhead ?? throw new Exception("Missing island storm.");
                    if (ptclStep==0)
                    {
                        var bank=view.ModelSurface.TotkSky.Particles?.StormBank ?? throw new Exception("Missing storm bank.");
                        Console.WriteLine("Storm PTCL: "+string.Join(", ",bank.Layers.Select(l=>$"{l.Mode}:{l.Count}")));
                        foreach (var mode in Enum.GetValues<Ptcl.Kind>().Where(m=>m is >=Ptcl.Kind.Supercell and <=Ptcl.Kind.RainNear))
                            if (!bank.Layers.Any(l=>l.Mode==mode)) throw new Exception("Missing storm layer: "+mode);
                        if (storm.RainAt(Vector3.Zero)!=0 || storm.RainAt(storm.CloudOrigin)<=0 ||
                            (storm with { Restored=true }).RainAt(storm.CloudOrigin)!=0 ||
                            (storm with { Restored=true }).StrikeAt(1)!=null ||
                            (dragonhead && storm.StrikeAt(1)!=null) ||
                            storm.Conductors.Where((p,i)=>storm.StrikeAt(i*8+1)!=p).Any())
                            throw new Exception("Storm volume or controller mismatch.");
                    }
                    else File.WriteAllBytes(Path.Combine(Output,$"weather-{ptclStep}.png"),png.ToArray());
                    if (ptclStep is 2 or 3)
                    {
                        int changed=0;
                        for (int i=0;i<pixels.Length;i+=4)
                            if (Math.Abs(pixels[i+1]-particleStill![i+1])>5) changed++;
                        Console.WriteLine($"Storm PTCL {ptclStep}: {changed} changed pixels.");
                        if (changed<300) throw new Exception("Missing storm particles or motion.");
                    }
                    particleStill=pixels.ToArray();
                    ptclStep++;
                    view.ParticleEffects.IsChecked=ptclStep!=1;
                    view.ModelSurface.FieldTimeOverride=ptclStep switch { 3=>.17f,4=>2.61f,5=>1.31f,_=>0 };
                    var eye=dragonhead ? new Vector3(1379,593,3431) :
                        ptclStep==4 ? new Vector3(1130,1090,3750) : new Vector3(775,838,2819);
                    view.Viewport.StartFlyAt(eye);
                    view.Viewport.Orbit(0,dragonhead ? .43f : ptclStep==4 ? .18f : .04f);
                    Request(); return;
                }
                if (dragonhead && regionStep < 3)
                {
                    if (!view.RegionalState.IsVisible || view.ModelSurface.TotkSky?.Thunderhead is not
                        { CloudVolumes.Length: 1, Conductors.Length: 0, Outlets.Length: 0 } weather ||
                        weather.Restored != (regionStep == 2) || view.Editing?.Dirty == true)
                        throw new Exception("Incorrect Dragonhead Island weather.");
                    File.WriteAllBytes(Path.Combine(Output,$"door-{regionStep}.png"),png.ToArray());
                    view.RegionalState.IsChecked = ++regionStep == 2;
                    view.Viewport.StartFlyAt(new(1379,593,3431));
                    view.Viewport.Orbit(0,.43f);
                    Request(); return;
                }
                if (thunderhead && regionStep < 11)
                {
                    var weather = view.ModelSurface.TotkSky?.Thunderhead ?? throw new Exception("Missing Thunderhead weather.");
                    if (!view.RegionalState.IsVisible || weather.Restored != (regionStep is 3 or 7 or 8 or 9) ||
                        weather.CloudVolumes.Length != 2 || weather.Conductors.Length != 4 || weather.Water == null ||
                        weather.Outlets.Length != 22 || weather.Splashes.Length != (weather.Restored ? 22 : 0) ||
                        view.Editing?.Dirty == true)
                        throw new Exception($"Incorrect Thunderhead state {regionStep}: {weather.Outlets.Length} falls, {weather.Splashes.Length} splashes, restored={weather.Restored}.");
                    File.WriteAllBytes(Path.Combine(Output,$"thunder-{regionStep}.png"),png.ToArray());
                    if (regionStep is 1 or 4 or 7) waterStill = pixels.ToArray();
                    if (regionStep is 2 or 3 or 5 or 8)
                    {
                        int changed = 0, bright = 0;
                        for (int y=0;y<height;y++)
                        for (int x=0;x<width;x++)
                        {
                            if (regionStep == 8 && Math.Abs(x-width/2)>width/16) continue;
                            int i=4*(y*width+x);
                            if (Math.Abs(pixels[i+1]-waterStill![i+1])>6) changed++;
                            if (pixels[i]>226 && waterStill![i]<160) bright++;
                        }
                        if (regionStep == 5 && bright < width/3) throw new Exception("No visible lightning channel.");
                        Console.WriteLine($"Thunderhead {regionStep}: {changed} changed pixels.");
                        if (changed < width*height/(regionStep == 3 ? 4 : 1000)) throw new Exception("Thunderhead effect missing.");
                    }
                    regionStep++;
                    view.RegionalState.IsChecked = regionStep is 3 or 7 or 8 or 9;
                    view.ModelSurface.FieldTimeOverride = regionStep switch { 2=>4f, 5=>1f, 8=>.65f, _=>0f };
                    var (eye,yaw,pitch) = regionStep switch
                    {
                        1 or 2 or 3 => (new Vector3(1015,1000,3460),-.24f,.36f),
                        4 or 5 => (new Vector3(775,838,2819),0f,.04f),
                        6 or 7 or 8 => (new Vector3(1035,912,3388),.44f,-.12f),
                        9 => (new Vector3(988,934,3321),-1.57f,-.08f),
                        _ => (new Vector3(1130,1270,3900),-.23f,.42f)
                    };
                    view.Viewport.StartFlyAt(eye);
                    view.Viewport.Orbit(yaw,pitch);
                    Request(); return;
                }
                if (zoraSky && regionStep < 6)
                {
                    if (regionStep > 0)
                    {
                        File.WriteAllBytes(Path.Combine(Output,$"approach-{regionStep}.png"),png.ToArray());
                        var scene = view.Assets!;
                        bool restored = view.RegionalState.IsChecked == true;
                        if (regionStep <= 2)
                        {
                            // The large ribbon covers the centre of the approach view.
                            // Check its tint over a strip, not a single moving highlight.
                            int red = 0, green = 0, blue = 0, samples = 0;
                            for (int y=height/4; y<height*3/4; y+=4)
                            for (int x=width*47/100; x<width*53/100; x+=4)
                            {
                                int p = (y*width+x)*4;
                                red += pixels[p]; green += pixels[p+1]; blue += pixels[p+2]; samples++;
                            }
                            Console.WriteLine($"Approach RGB {red/samples}, {green/samples}, {blue/samples}.");
                            if (restored ? blue-red < 18*samples : red-green < 6*samples || green-blue < 12*samples)
                                throw new Exception("Lost clean or sediment color on the approach.");
                            // The hanging sludge on the left is opaque geometry even
                            // where its painted vertex weights approach zero.
                            if (!restored)
                            {
                                int opaque = 0;
                                for (int x=width*28/100; x<width*34/100; x++)
                                {
                                    int p = ((height/5)*width+x)*4;
                                    if (pixels[p+3] >= 250 && pixels[p] > pixels[p+2]+8) opaque++;
                                }
                                if (opaque < width/200) throw new Exception("Lost opaque amber sludge on the approach.");
                            }
                        }
                        int count = 0;
                        foreach (var (mesh, index) in scene.Model.Meshes.Select((m,i)=>(m,i)))
                        {
                            if (mesh.Material.Totk?.Integers.GetValueOrDefault("totkSkyCascade") != 1 ||
                                PhysicsTool.Core.ShrineSceneAssets.MeshActorIndex(mesh) is not int owner) continue;
                            string name = scene.Scene.Actors[owner].Name;
                            if (!name.StartsWith("SkyObj_WaterFall_") && !name.StartsWith("SkyObj_WaterFallDirty")) continue;
                            if (name.EndsWith("_Far")) continue;
                            if (view.Viewport.HiddenMeshes.Contains(index) != (restored == name.Contains("Dirty")))
                                throw new Exception($"Unexpected visibility {name} at {scene.Scene.Actors[owner].Position}, restored={restored}.");
                            count++;
                        }
                        if (count == 0 || view.Editing?.Dirty == true) throw new Exception("Missing Zora sky waterfall preview.");
                        Console.WriteLine($"PASS: {count} waterfall bindings, restored={restored}.");
                    }
                    view.ModelSurface.FieldTimeOverride = 0;
                    view.RegionalState.IsChecked = ++regionStep % 2 == 0;
                    if (regionStep == 1) view.Viewport.StartFlyAt(new(3402,1729,-527));
                    if (regionStep == 3)
                    {
                        view.Viewport.StartFlyAt(new(3331,1542,-583));
                        view.Viewport.Orbit(MathF.PI,.04f);
                    }
                    if (regionStep == 5) view.Viewport.StartFlyAt(new(3360,1675,-638));
                    Request(); return;
                }
                if (greatSky && regionStep < 23)
                {
                    File.WriteAllBytes(Path.Combine(Output,$"sky-{regionStep}.png"),png.ToArray());
                    if (regionStep==17)
                    {
                        var ptcl=view.Assets!.Sky?.Particles ?? throw new Exception("No Great Sky Island PTCL");
                        if (ptcl.Puffs.Length<30 || ptcl.IslandLayers[Ptcl.Kind.CloudPuff].Path?.Width!=256)
                            throw new Exception("Missing Great Sky Island cloud banks.");
                        Console.WriteLine($"Great Sky Island: {ptcl.Puffs.Length} cloud particles.");
                        foreach (var bank in new[] { PhysicsTool.Core.TotkPtcl.TimeDoor, PhysicsTool.Core.TotkPtcl.TimeStone })
                            Console.WriteLine(bank+": "+string.Join(",",ptcl.Libraries[bank].Select(l=>l.Mode)));
                        particleStill=pixels.ToArray();
                    }
                    if (regionStep==18)
                    {
                        int lit=0;
                        for(int i=0;i<pixels.Length;i+=4)
                            if(pixels[i+1]>particleStill![i+1]+5) lit++;
                        Console.WriteLine($"Time stone aura: {lit} lit pixels");
                        if(lit<width*height/1000) throw new Exception("Missing stone aura");
                    }
                    if (regionStep == 2)
                    {
                        // The three sheets cross opaque scenery and sky in this view.
                        foreach (int x in new[] { width*445/1000, width*540/1000, width*658/1000 })
                            if (pixels[4*((height-1-height/3)*width+x)+3] < 253)
                                throw new Exception("Sky waterfall reduced the opacity of its background.");
                    }
                    if (regionStep is 6 or 8 or 14)
                    {
                        waterStill = pixels.ToArray();
                        view.ModelSurface.FieldTimeOverride = 1.25f;
                        regionStep++;
                        Request(); return;
                    }
                    if (regionStep is 7 or 9 or 15)
                    {
                        int changed = 0;
                        for (int i=0;i<pixels.Length;i+=4)
                            if (Math.Abs(pixels[i+1]-waterStill![i+1])>6) changed++;
                        Console.WriteLine($"Island water view {regionStep}: {changed} moving pixels.");
                        if (changed < width*height/(regionStep == 15 ? 2000 : 200)) throw new Exception("Island water is stationary.");
                    }
                    view.ModelSurface.FieldTimeOverride = 0;
                    var (eye, pitch) = (++regionStep) switch
                    {
                        1 => (new Vector3(443,1568,970), .02f),
                        2 => (new Vector3(520,1548,1272), .14f),
                        3 => (new Vector3(420,1910,2080), .45f),
                        4 => (new Vector3(620,1615,1650), .3f),
                        5 => (new Vector3(310,1670,1480), .4f),
                        6 => (new Vector3(530,1537,1232), -.04f),
                        8 => (new Vector3(522,1540,1236), .68f),
                        10 => (new Vector3(121,1470,1540), .16f),
                        11 => (new Vector3(654,1556,1206), .39f),
                        12 => (new Vector3(441.5f,1563,837), .23f),
                        13 => (new Vector3(47,1512,1308), .11f),
                        14 => (new Vector3(440.5f,1646,785), .13f),
                        16 => (new Vector3(331,1637,1148), .64f),
                        17 or 18 => (new Vector3(453.51f,1564.48f,815.22f),0f),
                        19 => (new Vector3(453.51f,1562,861),0f),
                        20 => (new Vector3(453.51f,1558.67f,853),0f),
                        21 => (new Vector3(456,1562,861),0f),
                        22 => (new Vector3(453.666f,1647.23f,804.95f),0f),
                        _ => (new Vector3(440,1710,1200), .32f),
                    };
                    if (regionStep is 17 or 18) view.ParticleEffects.IsChecked=regionStep==18;
                    view.Viewport.StartFlyAt(eye);
                    view.Viewport.Orbit(0,pitch);
                    Request(); return;
                }
                if (town && regionStep < 4)
                {
                    if (regionStep == 0 && (view.ModelSurface.LastSavedDraws < 1 ||
                        view.ModelSurface.LastLodMeshes < 1 || view.ModelSurface.LastLodSavings <= 0))
                        throw new Exception("No batching or LOD savings in the dense town view");
                    File.WriteAllBytes(Path.Combine(Output, $"town-{regionStep}.png"),png.ToArray());
                    switch (++regionStep)
                    {
                        case 1: view.Viewport.StartFlyAt(new(-250,270,-890)); view.Viewport.Orbit(MathF.PI,.19f); break;
                        case 2: view.Viewport.StartFlyAt(new(-250,190,-315)); break;
                        case 3: view.Viewport.StartFlyAt(new(-250,190,-25)); view.Viewport.Orbit(MathF.PI,0); break;
                        case 4: view.Viewport.StartFlyAt(new(-250,190,-25)); break;
                    }
                    Request();
                    return;
                }
                if (soulTour && ptclStep<7)
                {
                    if (ptclStep==0)
                    {
                        var fx=view.ModelSurface!.TotkSky?.Particles ?? throw new Exception("No Spirit PTCL.");
                        var layers=fx.Instances.SelectMany(i=>i.Layers).Where(l=>l.Mode>=Ptcl.Kind.BarrierScreen).ToArray();
                        Console.WriteLine("Spirit PTCL: "+string.Join(", ",layers.GroupBy(l=>l.Mode).Select(g=>$"{g.Key}:{g.Count()}")));
                        Ptcl.Kind[] required=depthsCell=="G-8" ?
                            [Ptcl.Kind.BarrierScreen,Ptcl.Kind.WireSpark,Ptcl.Kind.SpiritGlow,Ptcl.Kind.SpiritRing,
                             Ptcl.Kind.SpiritWave,Ptcl.Kind.SpiritDust,Ptcl.Kind.ConstructDust,Ptcl.Kind.LampCone,Ptcl.Kind.LampDust] :
                            [Ptcl.Kind.ConstructDust,Ptcl.Kind.SocketTrace,Ptcl.Kind.EyeGlow,Ptcl.Kind.EyeHalo,Ptcl.Kind.LampCone];
                        foreach (var kind in required)
                            if (!layers.Any(l=>l.Mode==kind)) throw new Exception($"Missing {kind} in {depthsCell}.");
                        if (layers.Any(l=>l.Anchors?.Length>64 || l.Mode==Ptcl.Kind.SocketTrace && l.Count!=6) ||
                            fx.Libraries.Keys.Any(n=>n.Contains("RaumiFacility_Lamp") && n.EndsWith("_OFF")))
                            throw new Exception("Invalid Spirit PTCL anchors or lamp state.");
                    }
                    else File.WriteAllBytes(Path.Combine(Output,$"energy-{ptclStep}.png"),png.ToArray());
                    if (ptclStep is 2 or 3 or 5 or 6)
                    {
                        int changed=0;
                        for (int p=0;p<pixels.Length;p+=4)
                            if (Math.Abs(pixels[p+1]-particleStill![p+1])>5 || Math.Abs(pixels[p+2]-particleStill[p+2])>5) changed++;
                        Console.WriteLine($"Spirit PTCL {ptclStep}: {changed} changed pixels.");
                        if (changed<200) throw new Exception("Spirit energy missing or still.");
                    }
                    particleStill=pixels.ToArray();
                    ptclStep++;
                    view.ParticleEffects.IsChecked=ptclStep is not (1 or 4);
                    view.ModelSurface.FieldTimeOverride=ptclStep is 3 or 6 ? 1.07f : 0;
                    SoulCamera(ptclStep==7 ? 0 : depthsCell=="G-8" ? ptclStep<=3 ? 2 : 5 : ptclStep<=3 ? 1 : 2);
                    Request();
                    return;
                }
                if (soulTour && regionStep <= soulViews.Length)
                {
                    File.WriteAllBytes(Path.Combine(Output,$"soul-{regionStep}.png"),png.ToArray());
                    if (regionStep == 0 && depthsCell == "F-7") File.WriteAllBytes(Path.Combine(Output,"structure.png"),png.ToArray());
                    int reference = depthsCell == "F-7" ? 1 : 2;
                    if (regionStep == reference) soulLit = pixels.ToArray();
                    if (regionStep == soulViews.Length)
                    {
                        int changed = 0;
                        for (int i = 0; i < pixels.Length; i += 4)
                            if (soulLit![i]-pixels[i]>10 || soulLit[i+1]-pixels[i+1]>10) changed++;
                        if (changed < 100) throw new Exception($"No visible emission at {depthsCell}.");
                        Console.WriteLine($"PASS: {changed} pixels lit at {depthsCell}.");
                        view.Viewport.ShowEmission = true;
                        SoulCamera(0);
                    }
                    else if (regionStep == soulViews.Length-1)
                    {
                        view.Viewport.ShowEmission = false;
                        SoulCamera(reference);
                    }
                    else SoulCamera(regionStep+1);
                    regionStep++;
                    Request();
                    return;
                }
                if (Focus == null && regionStep == 0 && depthsCell is "E-6" or "B-3")
                {
                    File.WriteAllBytes(Path.Combine(Output,"structure.png"),png.ToArray());
                    if (depthsCell == "E-6")
                    {
                        int dark = 0;
                        for (int i = 0; i < pixels.Length; i += 4)
                            if (pixels[i] < 14 && pixels[i+1] < 16 && pixels[i+2] < 20) dark++;
                        if (dark > width*height/3) throw new Exception("Mine obscured by black geometry.");
                    }
                    regionStep++;
                    view.Viewport.StartFlyAt(depthsCell == "B-3" ? new(-3424,-301,-1851) : new(-800,-409,1943));
                    view.Viewport.Orbit(0,.14f);
                    Request();
                    return;
                }
                if (desert && regionStep < 2)
                {
                    File.WriteAllBytes(Path.Combine(Output,$"bolt-{regionStep}.png"),png.ToArray());
                    if (++regionStep == 1) view.RegionalState.IsChecked = true;
                    Request();
                    return;
                }
                if (boltTour && ptclStep<9)
                {
                    if (ptclStep==0)
                    {
                        var fx=view.ModelSurface.TotkSky!.Particles ?? throw new Exception("No Lightning Temple bank");
                        var sand=fx.Instances.Where(i=>i.Sand!=null).ToArray();
                        var modes=fx.Instances.SelectMany(i=>i.Layers).Concat(fx.LightBank?.Layers ?? [])
                            .Select(l=>l.Mode).ToHashSet();
                        Console.WriteLine($"Pyramid PTCL: {sand.Length} patches, {sand.Sum(i=>i.Sand!.Points.Length)} samples; "+string.Join(", ",modes));
                        var piles=sand.SelectMany(i=>i.Sand!.Points).Where(p=>p.W>=1).ToArray();
                        Console.WriteLine($"Sand pile samples: {piles.Length}");
                        if (piles.Length<22 || sand.Any(i=>i.Sand!.Points.Length>64) ||
                            new[]{Ptcl.Kind.SandGrain,Ptcl.Kind.SandHaze,Ptcl.Kind.SandLift,Ptcl.Kind.AirDust,
                                Ptcl.Kind.VentGrain,Ptcl.Kind.BeamDust,Ptcl.Kind.BeamGlow,Ptcl.Kind.MirrorAura}.Any(m=>!modes.Contains(m)))
                            throw new Exception("Incomplete Lightning banks: "+string.Join("; ",view.Assets!.Warnings.Where(w=>w.Contains("PTCL"))));
                    }
                    else
                    {
                        File.WriteAllBytes(Path.Combine(Output,$"particles-{ptclStep}.png"),png.ToArray());
                        if (ptclStep is 2 or 3 or 5 or 6 or 8)
                        {
                            int changed=0;
                            for (int p=1;p<pixels.Length;p+=4)
                                if (Math.Abs(pixels[p]-particleStill![p])>5) changed++;
                            Console.WriteLine($"Lightning PTCL {ptclStep}: {changed} changed pixels.");
                            if (changed<(ptclStep is 5 or 6 ? 5000 : 100)) throw new Exception("No visible Lightning Temple particles.");
                        }
                        particleStill=pixels.ToArray();
                    }
                    ptclStep++;
                    view.ParticleEffects.IsChecked=ptclStep is not (1 or 4 or 7);
                    view.ModelSurface.FieldTimeOverride=ptclStep is 3 or 6 ? 1.17f : 0;
                    if (ptclStep<4) { view.Viewport.StartFlyAt(new(28,171,19)); view.Viewport.Orbit(1.07f,.12f); }
                    else if (ptclStep<7) { view.Viewport.StartFlyAt(new(-76.4f,126,35)); view.Viewport.Orbit(0,.25f); }
                    else if (ptclStep<9) { view.Viewport.StartFlyAt(new(20.8f,107,-14)); view.Viewport.Orbit(0,.28f); }
                    else { view.Viewport.StartFlyAt(view.Assets!.TerrainStartPosition!.Value); view.Viewport.Orbit(0,.35f); }
                    Request();
                    return;
                }
                if (boltTour && regionStep < 9)
                {
                    File.WriteAllBytes(Path.Combine(Output,$"bolt-{regionStep}.png"),png.ToArray());
                    switch (++regionStep)
                    {
                        case 1: view.Viewport.StartFlyAt(new(9,110,-11)); view.Viewport.Orbit(-.78f,.26f); break;
                        case 2: view.Viewport.StartFlyAt(new(28,171,19)); view.Viewport.Orbit(1.07f,.12f); break;
                        case 3:
                            beamStill = pixels.ToArray();
                            view.Viewport.StartFlyAt(new(33,170,13)); view.Viewport.Orbit(2.38f,.36f);
                            break;
                        case 4: view.Viewport.StartFlyAt(new(0,211,6)); view.Viewport.Orbit(0,-.12f); break;
                        case 5: view.Viewport.StartFlyAt(new(12,108,-11)); view.Viewport.Orbit(2.2f,.21f); break;
                        case 6: view.Viewport.StartFlyAt(new(-80,127,64)); view.Viewport.Orbit(2.4f,.29f); break;
                        case 7: view.Viewport.StartFlyAt(new(-3,170,-32)); view.Viewport.Orbit(-.68f,.22f); break;
                        case 8:
                            view.Viewport.ShowEmission = false;
                            view.Viewport.StartFlyAt(new(28,171,19)); view.Viewport.Orbit(1.07f,.12f);
                            break;
                        case 9:
                            int brightened = 0;
                            for (int y = height/3; y < height*2/3; y++)
                                for (int x = width/3; x < width*2/3; x++)
                                {
                                    int i = (y*width+x)*4+1;
                                    if (beamStill![i]-pixels[i] > 12) brightened++;
                                }
                            view.Viewport.ShowEmission = true;
                            if (brightened < width*height/1000) throw new Exception("Missing light at temple mirror.");
                            Console.WriteLine($"PASS: {brightened} pixels lit near mirror with Emission enabled.");
                            break;
                    }
                    Request();
                    return;
                }
                if (windTour && ptclStep<6)
                {
                    if (ptclStep==0)
                    {
                        var fx=view.Assets!.Sky?.Particles ?? throw new Exception("Missing Wind Temple PTCL.");
                        var layers=fx.Instances.SelectMany(i=>i.Layers).ToArray();
                        Console.WriteLine("Wind layers: "+string.Join(", ",layers.Select(l=>$"{l.Mode}:{l.Count}")));
                        if (layers.Count(l=>l.Mode==Ptcl.Kind.WindColumn)!=1 ||
                            new[]{Ptcl.Kind.LiftSnow,Ptcl.Kind.WindTrail,Ptcl.Kind.WindArc,Ptcl.Kind.Snowfall,Ptcl.Kind.StormWall,
                                Ptcl.Kind.Squall,Ptcl.Kind.Spindrift}.Any(m=>!layers.Any(l=>l.Mode==m)))
                            throw new Exception("Unexpected wind banks: "+string.Join("; ",view.Assets.Warnings.Where(w=>w.Contains("PTCL"))));
                        var actors=view.Assets.Scene.Actors;
                        var weak=fx.Place(actors,actors.Where(a=>a.Name==Ptcl.Updraft).Select(a=>a.Index).ToHashSet());
                        var fallback=weak.Instances.Single(i=>i.Layers.Any(l=>l.Mode==Ptcl.Kind.WindColumn));
                        if (fallback.Layers!=fx.Libraries[Ptcl.WeakUpdraft] || fallback.Layers.Any(l=>l.Mode==Ptcl.Kind.WindArc))
                            throw new Exception("Weak updraft did not replace the hidden strong current.");
                    }
                    else
                    {
                        File.WriteAllBytes(Path.Combine(Output,$"storm-{ptclStep}.png"),png.ToArray());
                        if (ptclStep is 2 or 3 or 5)
                        {
                            int changed=0;
                            for (int p=1;p<pixels.Length;p+=4)
                                if (Math.Abs(pixels[p]-particleStill![p])>7) changed++;
                            Console.WriteLine($"Wind PTCL {ptclStep}: {changed} changed pixels.");
                            if (changed<300) throw new Exception("Missing storm or updraft.");
                        }
                        particleStill=pixels.ToArray();
                    }
                    ptclStep++;
                    view.ParticleEffects.IsChecked=ptclStep is not (1 or 4);
                    view.ModelSurface.FieldTimeOverride=ptclStep==3 ? 1.35f : 0;
                    if (ptclStep<4) { view.Viewport.StartFlyAt(new(10,151,50)); view.Viewport.Orbit(0,.12f); }
                    else if (ptclStep<6) { view.Viewport.StartFlyAt(new(106,152,16)); view.Viewport.Orbit(0,0); }
                    else { view.Viewport.StartFlyAt(view.Assets!.TerrainStartPosition!.Value); view.Viewport.Orbit(MathF.PI,.35f); }
                    Request();
                    return;
                }
                if (windTour && regionStep < 10)
                {
                    File.WriteAllBytes(Path.Combine(Output,$"wind-{regionStep}.png"),png.ToArray());
                    switch (++regionStep)
                    {
                        case 1: view.Viewport.StartFlyAt(new(35,199,35)); view.Viewport.Orbit(-.78f,.79f); break;
                        case 2: view.Viewport.StartFlyAt(new(22,155,28)); view.Viewport.Orbit(-.72f,.45f); break;
                        case 3: view.Viewport.StartFlyAt(new(-58,70,-24)); view.Viewport.Orbit(0,-.55f); break;
                        case 4: view.Viewport.StartFlyAt(new(106,102,6)); view.Viewport.Orbit(0,.55f); break;
                        case 5: view.Viewport.StartFlyAt(new(-67,120,-73)); view.Viewport.Orbit(-1.20f,-.18f); break;
                        case 6: view.Viewport.StartFlyAt(new(-16,164,-17)); view.Viewport.Orbit(0,.38f); break;
                        case 7: view.Viewport.StartFlyAt(new(106,90,0)); view.Viewport.Orbit(0,0); break;
                        case 8: sailStill = pixels.ToArray(); view.ModelSurface.FieldTimeOverride = 1.4f; break;
                        case 9:
                            int moving = 0;
                            // Interior of the patterned sail, excluding the drifting sky.
                            for (int y=height*2/5;y<height*3/5;y++)
                            for (int x=width*3/5;x<width*3/4;x++)
                            {
                                int i = (y*width+x)*4+1;
                                if (Math.Abs(pixels[i]-sailStill![i]) > 6) moving++;
                            }
                            Console.WriteLine($"Wind sail: {moving} moving pixels.");
                            if (moving < width*height/10000) throw new Exception("Wind sail did not animate.");
                            view.Viewport.StartFlyAt(new(-40,172,-67)); view.Viewport.Orbit(0,.78f); break;
                    }
                    Request();
                    return;
                }
                if ((waterTour || zoraSky) && ptclStep<10)
                {
                    var fx=view.Assets!.Sky?.Particles ?? throw new Exception("Missing floating water effects");
                    var taps=fx.Instances.Where(i=>i.Bubble!=null).ToArray();
                    if (ptclStep==0)
                    {
                        if (taps.Length!=(waterTour ? 7 : 11) ||
                            taps.Any(t=>!t.Layers.Any(l=>l.Mode==Ptcl.Kind.Bubble) ||
                                !t.Layers.Any(l=>l.Mode==Ptcl.Kind.BurstRing) || !t.Layers.Any(l=>l.Mode==Ptcl.Kind.BurstSheet)) ||
                            !taps.Any(t=>t.Layers.Any(l=>l.Mode==Ptcl.Kind.BurstDrop)))
                            throw new Exception($"Unexpected water tap banks: {taps.Length}, "+string.Join("; ",view.Assets.Warnings.Where(w=>w.Contains("PTCL"))));
                        if (waterTour && (!fx.Libraries[Ptcl.TempleBottom].Any(l=>l.Mode==Ptcl.Kind.Mist) ||
                            !fx.Libraries[Ptcl.TempleBottom].Any(l=>l.Mode==Ptcl.Kind.Spray)))
                            throw new Exception("Missing temple spray or mist.");
                        Console.WriteLine($"PASS: {taps.Length} tap sources, sizes and bursts.");
                    }
                    else
                    {
                        File.WriteAllBytes(Path.Combine(Output,$"bubble-{ptclStep}.png"),png.ToArray());
                        if (ptclStep is 2 or 3 or 5 or 7 or 9)
                        {
                            int changed=0;
                            for (int p=0;p<pixels.Length;p+=4)
                                if (Math.Abs(pixels[p+1]-particleStill![p+1])>7) changed++;
                            Console.WriteLine($"Water PTCL {ptclStep}: {changed} changed pixels.");
                            if (changed<150) throw new Exception("No visible water effect.");
                        }
                        particleStill=pixels.ToArray();
                    }
                    ptclStep++;
                    view.ParticleEffects.IsChecked=ptclStep is not (1 or 4 or 6 or 8);
                    if (ptclStep==10)
                    {
                        view.ModelSurface.FieldTimeOverride=0;
                        view.Viewport.StartFlyAt(waterTour ? view.Assets.TerrainStartPosition!.Value : new(3402,1729,-527));
                        view.Viewport.Orbit(MathF.PI,.35f);
                    }
                    else if (waterTour && ptclStep>=8)
                    {
                        view.Viewport.StartFlyAt(new(152,60,45));
                        view.Viewport.Orbit(0,.24f);
                        view.ModelSurface.FieldTimeOverride=1;
                    }
                    else
                    {
                        bool large=ptclStep is 4 or 5 or 8 or 9;
                        var tap=taps.Where(t=>t.Bubble!.Large==large).MinBy(t=>Math.Abs(t.Bubble!.Tap.StartSpeed.Y-1))!;
                        var spec=tap.Bubble!;
                        float age=spec.Release+(ptclStep>=6 ? Ptcl.BubbleSource.Flight+.11f : 2.5f);
                        float time=age-spec.Phase+spec.Release+Ptcl.BubbleSource.Flight+Math.Max(spec.Tap.Interval,1.7f);
                        view.ModelSurface.FieldTimeOverride=time+(ptclStep==3 ? .73f : 0);
                        var target=spec.Sample(time,tap.World);
                        view.Viewport.StartFlyAt(target.Center+new Vector3(0,0,target.Radius*3.8f));
                    }
                    Request();
                    return;
                }
                if (waterTour && regionStep < 8)
                {
                    File.WriteAllBytes(Path.Combine(Output,$"water-{regionStep}.png"),png.ToArray());
                    switch (++regionStep)
                    {
                        case 1: view.Viewport.StartFlyAt(new(125,68,30)); view.Viewport.Orbit(1.72f,-.20f); break;
                        case 2:
                        case 7:
                            waterStill = pixels.ToArray();
                            view.ModelSurface.FieldTimeOverride = regionStep == 2 ? 1.25f : 2.5f;
                            break;
                        case 3:
                        case 8:
                            int changed = 0;
                            for (int i = 0; i < pixels.Length; i += 4)
                                if (Math.Abs(pixels[i+1] - waterStill![i+1]) > 8) changed++;
                            string surfaceName = regionStep == 3 ? "cascade" : "pool";
                            if (changed < width*height/100) throw new Exception($"Sky {surfaceName} did not animate.");
                            Console.WriteLine($"PASS: {surfaceName}, {changed} moving pixels.");
                            if (regionStep == 8) break;
                            view.Viewport.StartFlyAt(new(152,60,45)); view.Viewport.Orbit(0,.24f);
                            break;
                        case 4: view.Viewport.StartFlyAt(new(10,62,-72)); view.Viewport.Orbit(MathF.PI,.19f); break;
                        case 5: view.Viewport.StartFlyAt(new(-125,80,61)); view.Viewport.Orbit(-2.2f,.53f); break;
                        case 6: view.Viewport.StartFlyAt(new(135,63,49)); view.Viewport.Orbit(0,.8f); break;
                    }
                    Request();
                    return;
                }
                if ((fireTour || depthsCell=="H-2" && Focus==null) && ptclStep<9)
                {
                    var heat=view.Assets!.Sky?.Particles?.Instances.Where(i=>i.Heat!=null).ToArray()
                        ?? throw new Exception("Missing lava particles");
                    if (ptclStep==0)
                    {
                        var modes=heat.SelectMany(i=>i.Layers).Select(l=>l.Mode).Distinct().ToArray();
                        Console.WriteLine($"Thermal PTCL: {heat.Length} batches; {heat.Sum(i=>i.Heat!.Points.Length)} sources; {string.Join(",",modes)}.");
                        if (!modes.Contains(Ptcl.Kind.LavaHaze) || !modes.Contains(Ptcl.Kind.LavaEmber) ||
                            !modes.Contains(Ptcl.Kind.LavaSmoke) || fireTour && !modes.Contains(Ptcl.Kind.TorchSpark) ||
                            heat.Any(i=>i.Heat!.Points.Length>64))
                            throw new Exception("Missing thermal bank or invalid batch size.");
                        var pool=heat.Where(i=>i.Heat!.Points[0].W<1).MaxBy(i=>i.Heat!.Points.Length)!.Heat!;
                        view.Viewport.StartFlyAt(temple ? view.Assets.TerrainStartPosition!.Value : pool.Center+new Vector3(0,6,17));
                        view.Viewport.Orbit(0,.31f);
                        view.ModelSurface.FieldTimeOverride=2;
                        view.ParticleEffects.IsChecked=false;
                    }
                    if (ptclStep is 4 or 8)
                    {
                        File.WriteAllBytes(Path.Combine(Output,$"heat-{ptclStep}.png"),png.ToArray());
                        if (ptclStep==4)
                        {
                            particleStill=pixels.ToArray();
                            view.ParticleEffects.IsChecked=true;
                        }
                        else
                        {
                            int changed=0;
                            for(int i=0;i<pixels.Length;i+=4)
                                if (Math.Abs(pixels[i]-particleStill![i])>5 || Math.Abs(pixels[i+1]-particleStill![i+1])>5) changed++;
                            Console.WriteLine($"Thermal PTCL: {changed} changed pixels.");
                            if (changed<100) throw new Exception("Invisible lava particles.");
                            view.ModelSurface.FieldTimeOverride=0;
                            if (fireTour)
                            {
                                view.Viewport.StartFlyAt(temple ? view.Assets!.TerrainStartPosition!.Value : new(1495,-704,-2768));
                                view.Viewport.Orbit(0,.35f);
                            }
                        }
                    }
                    ptclStep++;
                    Request();
                    return;
                }
                if (fireTour && regionStep < 8)
                {
                    File.WriteAllBytes(Path.Combine(Output,$"lava-{regionStep}.png"),png.ToArray());
                    switch (++regionStep)
                    {
                        case 1:
                            lavaStill = pixels.ToArray();
                            view.ModelSurface.FieldTimeOverride = 1.5f;
                            break;
                        case 2:
                            int moltenPixels = 0;
                            for (int i = 0; i < pixels.Length; i += 4)
                                if (pixels[i] > 150 && pixels[i+1] < pixels[i]*.82 && pixels[i+2] < 80 &&
                                    Math.Abs(pixels[i+1]-lavaStill![i+1]) > 10) moltenPixels++;
                            if (moltenPixels < 100) throw new Exception($"Only {moltenPixels} moving lava pixels.");
                            Console.WriteLine($"PASS: {moltenPixels} moving lava pixels.");
                            lavaStill = pixels.ToArray();
                            view.Viewport.ShowEmission = false;
                            break;
                        case 3:
                            int warmed = 0;
                            for (int i = 0; i < pixels.Length; i += 4)
                                if (pixels[i+2] > 30 && pixels[i] < pixels[i+2]+60 &&
                                    lavaStill![i]-pixels[i] > 12+lavaStill[i+2]-pixels[i+2]) warmed++;
                            if (warmed < 100) throw new Exception("Missing bounce light near lava.");
                            Console.WriteLine($"PASS: {warmed} pixels warmed by nearby lava.");
                            view.Viewport.ShowEmission = true;
                            view.Viewport.StartFlyAt(temple ? new(164,-74,177) : new(1270,-544,-2550));
                            view.Viewport.Orbit(0,.44f);
                            break;
                        case 4:
                            var torch = view.Assets!.Scene.Actors.First(a=>a.Name==(temple ?
                                "DgnObj_Fire_WallBigTorchOn_A_01" : "DgnObj_Fire_BigTorchOn_A_01"));
                            view.Viewport.StartFlyAt(torch.Position + (temple ? new System.Numerics.Vector3(-5,4,-5) : new System.Numerics.Vector3(0,4,7)));
                            view.Viewport.Orbit(temple ? .75f*MathF.PI : 0,.13f);
                            break;
                        case 5:
                            lavaStill = pixels.ToArray();
                            view.ModelSurface.FieldTimeOverride = 1.86f;
                            break;
                        case 6:
                            int flicker = 0;
                            for (int y=height*3/8;y<height*5/8;y++)
                            for (int x=width*3/8;x<width*5/8;x++)
                            {
                                int p = 4*(y*width+x);
                                if (pixels[p]>210 && pixels[p+1]>85 && pixels[p]-pixels[p+2]>80 &&
                                    Math.Abs(pixels[p+1]-lavaStill![p+1])>24) flicker++;
                            }
                            if (flicker<100) throw new Exception($"Only {flicker} moving flame pixels.");
                            Console.WriteLine($"PASS: {flicker} moving flame pixels.");
                            var bowl = view.Assets!.Scene.Actors.First(a=>a.Name=="DgnObj_Fire_BigTorchOn_A_01");
                            view.Viewport.StartFlyAt(bowl.Position + new System.Numerics.Vector3(7,5,7));
                            view.Viewport.Orbit(-MathF.PI*.25f,.2f);
                            break;
                        case 7:
                            view.Viewport.StartFlyAt(temple ? new(-106,-10,-95) : new(1300,-606,-2620));
                            view.Viewport.Orbit(0,.34f);
                            break;
                        case 8:
                            view.Viewport.StartFlyAt(temple ? new(-148,-57,-118) : new(1206,-615,-2740));
                            view.Viewport.Orbit(0,.16f);
                            break;
                    }
                    Request();
                    return;
                }
                if (Focus==null && depthsCell is "F-2" or "B-3" or "E-4" && ptclStep<3)
                {
                    var env=view.Assets!.Sky!.Particles ?? throw new Exception("Missing environment effects");
                    var mode=depthsCell switch { "F-2"=>Ptcl.Kind.DarkMist, "B-3"=>Ptcl.Kind.Furnace, _=>Ptcl.Kind.CastleHaze };
                    var sourceFx=env.Instances.First(i=>i.Layers.Any(l=>l.Mode==mode));
                    if (ptclStep==0)
                    {
                        view.ModelSurface.FieldTimeOverride=2;
                        if (depthsCell=="F-2") view.RegionalState.IsChecked=false;
                        else view.ParticleEffects.IsChecked=false;
                        var offset=depthsCell switch
                        {
                            "F-2"=>new Vector3(0,-36,42),
                            "B-3"=>new Vector3(0,8,28),
                            _=>new Vector3(0,5,22)
                        };
                        view.Viewport.StartFlyAt(sourceFx.World.Translation+offset);
                        if (depthsCell=="F-2") view.Viewport.Orbit(0,-.73f);
                    }
                    else
                    {
                        File.WriteAllBytes(Path.Combine(Output,$"environment-{ptclStep}.png"),png.ToArray());
                        if (depthsCell=="F-2")
                        {
                            var active=view.ModelSurface.TotkSky!.Particles!.Instances.SelectMany(i=>i.Layers)
                                .Where(l=>l.Mode is Ptcl.Kind.DarkMist or Ptcl.Kind.PaleMist).Single();
                            if (active.Mode!=(ptclStep==1 ? Ptcl.Kind.DarkMist : Ptcl.Kind.PaleMist))
                                throw new Exception("Incorrect underground forest state.");
                        }
                        if (ptclStep==1)
                        {
                            particleStill=pixels.ToArray();
                            if (depthsCell=="F-2") view.RegionalState.IsChecked=true;
                            else view.ParticleEffects.IsChecked=true;
                        }
                        else
                        {
                            int changed=0;
                            for(int i=0;i<pixels.Length;i+=4)
                                if (Math.Abs(pixels[i+1]-particleStill![i+1])>3) changed++;
                            Console.WriteLine($"Depths {mode}: {changed} changed pixels.");
                            if (changed<100) throw new Exception("Missing environment effect: "+mode);
                            if (depthsCell=="B-3") { view.Viewport.StartFlyAt(new(-3424,-293,-1828)); view.Viewport.Orbit(0,.35f); }
                            else view.Viewport.StartFlyAt(view.Assets.TerrainStartPosition!.Value);
                        }
                    }
                    ptclStep++;
                    Request(); return;
                }
                if (depthsTour && regionStep < 15)
                {
                    File.WriteAllBytes(Path.Combine(Output,$"depths-{regionStep}.png"),png.ToArray());
                    if (regionStep is 6 or 7 or 10 or 11)
                    {
                        int changed=0;
                        for (int i=0;i<pixels.Length;i+=4)
                            if (Math.Abs(pixels[i]-particleStill![i])+Math.Abs(pixels[i+1]-particleStill[i+1])+
                                Math.Abs(pixels[i+2]-particleStill[i+2])>12) changed++;
                        Console.WriteLine($"Depths PTCL {regionStep}: {changed} changed pixels.");
                        if (changed<100) throw new Exception("Missing or stationary Depths effect");
                    }
                    if (regionStep is 5 or 6 or 9 or 10) particleStill=pixels.ToArray();
                    switch (++regionStep)
                    {
                        case 1:
                            gloomStill = pixels.ToArray();
                            view.ModelSurface.FieldTimeOverride = 2;
                            break;
                        case 2:
                            if (pixels.SequenceEqual(gloomStill!)) throw new Exception("Frozen Gloom preview");
                            Console.WriteLine("PASS: Depths material clock changes the fixed view.");
                            view.Viewport.StartFlyAt(new(207.82f,-365,-917.2f));
                            break;
                        case 3: view.Viewport.StartFlyAt(new(475.7f,-356.5f,-947)); break;
                        case 4: view.Viewport.StartFlyAt(new(96.64f,-369.8f,-999)); break;
                        case 5:
                            view.ParticleEffects.IsChecked=false;
                            view.Viewport.StartFlyAt(new(333.76f,-371,-459));
                            break;
                        case 6: case 10: view.ParticleEffects.IsChecked=true; break;
                        case 7: case 11: view.ModelSurface.FieldTimeOverride=3.7f; break;
                        case 8:
                            view.Viewport.StartFlyAt(new(333.76f,-365,-427));
                            view.Viewport.Orbit(0,-.18f);
                            break;
                        case 9:
                            view.ParticleEffects.IsChecked=false;
                            view.ModelSurface.FieldTimeOverride=2;
                            view.Viewport.StartFlyAt(new(164,-363,-695));
                            view.Viewport.Orbit(0,.42f);
                            break;
                        case 12:
                            var target=view.Assets!.Sky!.Particles!.Instances.Where(i=>i.Gloom!=null && i.World.IsIdentity)
                                .MaxBy(i=>i.Gloom!.Points.Length)!.Gloom!.Points[0];
                            view.Viewport.StartFlyAt(new(target.X,target.Y+3,target.Z+9));
                            view.Viewport.Orbit(0,.25f);
                            break;
                        case 13: view.Viewport.StartFlyAt(new(333.76f,-372.65f,-465.6f)); break;
                        case 14: view.Viewport.StartFlyAt(new(333.76f,-369,-450)); break;
                        case 15: view.Viewport.StartFlyAt(view.Assets!.TerrainStartPosition!.Value); break;
                    }
                    Request();
                    return;
                }
                if (castle && regionStep < 3)
                {
                    var phase = (PhysicsTool.Core.SanctumPhase)view.SanctumState.SelectedIndex;
                    File.WriteAllBytes(Path.Combine(Output, $"sanctum-{phase}.png"),png.ToArray());
                    view.SanctumState.SelectedIndex = regionStep++;
                    Request();
                    return;
                }
                if (forest && regionStep < 2)
                {
                    bool restored = regionStep == 0;
                    File.WriteAllBytes(Path.Combine(Output, restored ? "forest-restored.png" : "forest-affected.png"),png.ToArray());
                    regionStep++;
                    view.RegionalState.IsChecked = !restored;
                    Request();
                    return;
                }
                if ((rito || lowLake) && regionStep < (tentView ? 5 : 3))
                {
                    File.WriteAllBytes(Path.Combine(Output,$"region-{regionStep}.png"),png.ToArray());
                    regionStep++;
                    if (tentView)
                    {
                        if (regionStep == 1)
                        {
                            view.Viewport.StartFlyAt(new(-3252,227,-1754));
                            view.Viewport.Orbit(MathF.PI,0);
                        }
                        if (regionStep == 2)
                        {
                            var fall = view.Assets!.Model.Meshes.Single(m => m.Name.Contains(":SkyObj_WaterFall_A_26/"));
                            var points = fall.Vertices.Chunk(8).ToArray();
                            float Center(int axis) => (points.Min(p => p[axis]) + points.Max(p => p[axis])) * .5f;
                            float diameter = points.Max(p => p[0]) - points.Min(p => p[0]);
                            view.Viewport.StartFlyAt(new(Center(0),Center(1),points.Max(p => p[2]) + Math.Max(8,diameter)));
                        }
                        if (regionStep == 4) view.Viewport.StartFlyAt(new(-3109,267,-1267));
                    }
                    else if (rito && regionStep == 1) { view.Viewport.StartFlyAt(new(-3620,330,-1740)); view.Viewport.Orbit(0,.5f); }
                    else if (rito && regionStep == 2) view.RegionalState.IsChecked = false;
                    if (lowLake) { view.Viewport.StartFlyAt(new(3608,328+regionStep*7,-65)); view.Viewport.Orbit(0,.18f+regionStep*.09f); }
                    Dispatcher.UIThread.Post(Request, DispatcherPriority.Background);
                    return;
                }
                if (retreatView && retreatStep < 4)
                {
                    // Compare both views of the exposed terrain-water edge with
                    // and without the retreat floor's selection highlight.
                    File.WriteAllBytes(Path.Combine(Output, $"retreat-{retreatStep}.png"),png.ToArray());
                    retreatStep++;
                    if (retreatStep % 2 == 1)
                        view.Viewport.Selected.Add(view.Assets!.Scene.Actors.Single(a=>a.Hash==0x340e615dc51bbc95UL).Index);
                    else
                    {
                        view.Viewport.Selected.Clear();
                        view.Viewport.StartFlyAt(new(3620,290,-547));
                        view.Viewport.Orbit(0,.45f);
                    }
                    Dispatcher.UIThread.Post(Request, DispatcherPriority.Background);
                    return;
                }
                if (lakeView && lakeStep < 6)
                {
                    if (lakeStep == 0) stillPool = (byte[])pixels.Clone();
                    if (lakeStep is 1 or 2 or 3)
                    {
                        int count = 0;
                        for (int y = height/3; y < height/2; y++)
                        for (int x = width/3; x < width*2/3; x++)
                        {
                            int i = (y*width+x)*4;
                            bool match = lakeStep switch
                            {
                                1 => Math.Abs(pixels[i+1]-stillPool![i+1]) > 8,
                                2 => pixels[i] > pixels[i+2]+20 && stillPool![i] < stillPool[i+2],
                                _ => pixels[i] > pixels[i+1]+55 && pixels[i] > pixels[i+2]+55
                            };
                            if (match) count++;
                        }
                        if (lakeStep == 3 ? count > width*height/1000 : count < width*height/400)
                            throw new Exception($"Unexpected lake frame {lakeStep}: {count} pixels");
                        var label = lakeStep switch { 1 => "whirlpool motion", 2 => "affected whirlpool", _ => "rock red glow check" };
                        Console.WriteLine($"PASS: {label} ({count} pixels).");
                    }
                    File.WriteAllBytes(Path.Combine(Output, $"lake-{lakeStep}.png"),png.ToArray());
                    switch (++lakeStep)
                    {
                        case 1:
                            view.ModelSurface.FieldTimeOverride = 1.25f;
                            break;
                        case 2: view.RegionalState.IsChecked = false; break;
                        case 3:
                            view.RegionalState.IsChecked = true;
                            var rock = view.Assets!.Scene.Actors.First(a=>a.Name=="AsbObj_RockParts_C_S_01");
                            view.Viewport.StartFlyAt(rock.Position + new System.Numerics.Vector3(0,1,3));
                            view.Viewport.Orbit(0,.23f);
                            break;
                        case 4:
                            view.Viewport.StartFlyAt(new(3579,286,-582));
                            view.Viewport.Orbit(MathF.PI,.40f);
                            break;
                        case 5:
                            view.Viewport.Selected.Add(view.Assets!.Scene.Actors.Single(a=>a.Hash==0x018fab9e041d9ff5UL).Index);
                            break;
                        case 6:
                            view.Viewport.Selected.Clear();
                            view.Viewport.StartFlyAt(new(3378,263,-472));
                            break;
                    }
                    Dispatcher.UIThread.Post(Request, DispatcherPriority.Background);
                    return;
                }
                if (poolView && poolStep < 3)
                {
                    File.WriteAllBytes(Path.Combine(Output, $"pool-{poolStep}.png"),png.ToArray());
                    if (poolStep == 0) stillPool = (byte[])pixels.Clone();
                    else
                    {
                        int changed = 0;
                        for (int y=0;y<height/4;y++)
                        for (int x=width*3/4;x<width;x++)
                        {
                            int i = (y*width+x)*4;
                            if (poolStep == 1 ? Math.Abs(pixels[i+1]-stillPool![i+1]) > 3 :
                                pixels[i] > pixels[i+2]+20 && stillPool![i] < stillPool[i+2]) changed++;
                        }
                        if (changed < width*height/400) throw new Exception($"Pool frame {poolStep}: only {changed} changed pixels");
                        Console.WriteLine($"PASS: {changed} pool pixels show {(poolStep == 1 ? "wave motion" : "orange regional tint")}.");
                    }
                    poolStep++;
                    view.ModelSurface.FieldTimeOverride = poolStep == 1 ? 1.25f : 0f;
                    view.RegionalState.IsChecked = poolStep != 2;
                    Dispatcher.UIThread.Post(Request, DispatcherPriority.Background);
                    return;
                }
                File.WriteAllBytes(Path.Combine(Output, stage==0 && compareShadows ? "unshadowed.png" : $"shrine-gpu-{stage}.png"), png.ToArray());
                var background = view.Viewport.ViewportBackground;
                if (Enumerable.Range(0, pixels.Length / 4).Count(i => Math.Abs(pixels[i * 4] - background.R) + Math.Abs(pixels[i * 4 + 1] - background.G) + Math.Abs(pixels[i * 4 + 2] - background.B) > 60) < 100)
                    throw new Exception($"Shrine GPU surface appears blank: {width}x{height}, bounds {view.Viewport.Model?.BoundsMinimum} / {view.Viewport.Model?.BoundsMaximum}");
                if (stage == 0)
                {
                    if (compareShadows)
                    {
                        int brighter = 0;
                        for (int i=0; i<pixels.Length; i+=4)
                            if (pixels[i+1] > untinted![i+1]+6) brighter++;
                        if (view.ModelSurface.FieldShadowPasses != shadowPasses) throw new Exception("Disabled sun shadow pass still ran");
                        Console.WriteLine($"PASS: {brighter} pixels brighter with shadows off.");
                        view.ModelSurface.CastShadows = true;
                        foreach (var actor in view.Assets!.Scene.Actors) view.Viewport.Selected.Add(actor.Index);
                        stage++; Dispatcher.UIThread.Post(Request, DispatcherPriority.Background);
                        return;
                    }
                    if (uploadsBeforeMove is long before)
                    {
                        if (view.ModelSurface.MeshUploadCount != before) throw new Exception("Moving the chest reloaded map meshes.");
                        Console.WriteLine($"PASS: moved retreat chest without re-uploading {before} meshes.");
                    }
                    first = SHA256.HashData(pixels); untinted = (byte[])pixels.Clone();
                    if (uploadsBeforeMove != null && !view.ModelSurface.PerformanceMode)
                    {
                        if (view.ModelSurface.FieldShadowPasses <= shadowPasses) throw new Exception("Stale shadow cache after moving a placement.");
                        shadowPasses = view.ModelSurface.FieldShadowPasses;
                        view.ModelSurface.CastShadows = false;
                        compareShadows = true;
                        Dispatcher.UIThread.Post(Request, DispatcherPriority.Background);
                        return;
                    }
                    foreach (var actor in view.Assets!.Scene.Actors) view.Viewport.Selected.Add(actor.Index);
                }
                else if (stage == 1)
                {
                    if (view.ModelSurface.LastSavedDraws != 0 || view.ModelSurface.HasReducedSelectedMesh)
                        throw new Exception("Selected actors should draw individually at full detail");
                    int warmer = 0;
                    for (int p = 0; p < pixels.Length; p += 4)
                        if (pixels[p] - pixels[p+2] > untinted![p] - untinted[p+2] + 8) warmer++;
                    if (warmer < 100) throw new Exception("Selecting actors did not tint the visible geometry.");
                    Console.WriteLine($"PASS: selection tinted {warmer:N0} viewport pixels.");
                    view.Viewport.Selected.Clear(); view.Viewport.Orbit(.5f, .1f);
                }
                else if (stage == 2)
                {
                    if (compareShadows && view.ModelSurface.FieldShadowPasses != shadowPasses)
                        throw new Exception("Camera rotation invalidated the sun shadow map.");
                    if (first!.SequenceEqual(SHA256.HashData(pixels))) throw new Exception("Shrine orbit did not update pixels");
                    window.Width = 1000; window.Height = 700; view.Viewport.DisplayMode = ModelDisplayMode.EdgedFaces;
                }
                else { Result = 0; Console.WriteLine("PASS: shrine models rendered, orbit changes pixels, compact viewport and edged faces render."); Finish(null); return; }
                stage++; Dispatcher.UIThread.Post(Request, DispatcherPriority.Background);
            }
            catch (Exception ex) { Finish(ex.ToString()); }
        };
        void Request() { view.ModelSurface.CaptureNextFrame = true; view.ModelSurface.RequestNextFrameRendering(); }
        void Finish(string? error) { if (finished) return; finished = true; timer.Stop(); if (error != null) Console.Error.WriteLine(error); lifetime.Shutdown(Result); }
        base.OnFrameworkInitializationCompleted();
    }
}
