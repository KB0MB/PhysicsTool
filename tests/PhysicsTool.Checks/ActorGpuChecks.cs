using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PhysicsTool.Desktop;
using SkiaSharp;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

internal sealed class ActorGpuChecks : Application
{
    public static string PathToActor = "", Output = "";
    public static string[] ResourceRoots = [];
    public static string PathToModel = "", PathToAnimation = "", PathToPhysics = "";
    public static int Result = 1;
    internal static bool CheckScaffold;
    public override void Initialize() => Styles.Add(new FluentTheme());
    public override void OnFrameworkInitializationCompleted()
    {
        var lifetime = (IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!;
        var window = new MainWindow { ShowInTaskbar = false }; lifetime.MainWindow = window;
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(120) };
        timeout.Tick += (_, _) => Finish("Actor GPU check timed out."); timeout.Start();
        window.ModelSurface!.RenderFailed += Finish;
        window.Opened += async (_, _) =>
        {
            try
            {
                if (PathToModel.Length > 0)
                {
                    if (PathToPhysics.Length > 0) window.LoadPath(PathToPhysics);
                    await window.LoadModelPathAsync(PathToModel);
                    await window.LoadAnimationPathAsync(PathToAnimation);
                    window.SelectEditorAnimation(-1);
                }
                else await window.LoadActorPathAsync(PathToActor, ResourceRoots,
                    System.IO.Path.GetFileName(PathToActor) == "TitleBG.pack" ? "Actor/Pack/GameROMPlayer.sbactorpack" : null);
                window.Viewport.ShowPhysics = false;
                string actorFile=Path.GetFileName(PathToActor);
                bool sludge = actorFile is "FldObj_Tar_S_04.pack.zs" or "FldObj_SludgeFall_A_01.pack.zs" or "FldObj_SludgeFallBottom_A_02.pack.zs";
                if (sludge) window.Viewport.ShowEmission = true;
                var first = await Capture("actor-rest.png");
                if (actorFile is "TwnObj_BaseCampWall_A_05.pack.zs" or "TwnObj_BaseCampWall_A_06.pack.zs" or
                    "TwnObj_BaseCampGate_A_01.pack.zs" or "TwnObj_BaseCampGate_A_02.pack.zs")
                {
                    var meshes = window.Viewport.Model!.Meshes;
                    for (int i = 0; i < meshes.Count; i++) window.Viewport.SetMeshVisible(i, false);
                    var empty = await Capture("actor-hidden.png");
                    for (int i = 0; i < meshes.Count; i++)
                        if (meshes[i].Material.Totk?.Textures[2]?.Name == "CmnTex_Wall_BaseCampLeaking_A_Alb")
                            window.Viewport.SetMeshVisible(i, true);
                    var boards = await Capture("wall-boards.png");
                    int solidWood = 0;
                    for (int i = 0; i < boards.Length; i += 4)
                    {
                        if (boards.AsSpan(i, 4).SequenceEqual(empty.AsSpan(i, 4))) continue;
                        if (boards[i+3] == 255 && boards[i] > 30 && boards[i] > boards[i+2]) solidWood++;
                    }
                    if (solidWood < 1000) throw new Exception($"Missing opaque wall boards: {solidWood} wood pixels.");
                    Console.WriteLine($"PASS: {actorFile} renders {solidWood} solid wood pixels.");
                    Result = 0; Finish(null); return;
                }
                if (sludge || actorFile is "FldObj_ZonauFallingParts_B_L_11.pack.zs" or "DgnObj_ZonauShrineEntrance_A_01.pack.zs"
                    or "FldObj_RockZoraRelief_Unite_A_01.pack.zs" or "FldObj_RockZoraRelief_Base_A_01.pack.zs" or "Npc_Zora003_Venom.pack.zs")
                {
                    var meshList=window.Viewport.Model!.Meshes;
                    if (sludge)
                    {
                        for (int i = 0; i < meshList.Count; i++)
                            window.Viewport.SetMeshVisible(i, meshList[i].Material.Totk?.Integers.GetValueOrDefault("totkSludge") == 1);
                        first = await Capture("sludge-only.png");
                    }
                    int red = 0, visible = 0;
                    for (int i=0;i<meshList.Count;i++) window.Viewport.SetMeshVisible(i,false);
                    var background = await Capture("actor-hidden.png");
                    for (int i=0;i<first.Length;i+=4)
                    {
                        if (first.AsSpan(i,4).SequenceEqual(background.AsSpan(i,4))) continue;
                        visible++;
                        if (sludge ? first[i]>200 && first[i]>2*first[i+1] && first[i]>2*first[i+2] :
                            first[i]>100 && first[i]>1.5f*first[i+1] && first[i]>1.5f*first[i+2]) red++;
                    }
                    int minimum=actorFile.StartsWith("DgnObj_",StringComparison.Ordinal)? first.Length/4/24 : 1000;
                    if (visible<minimum || red>visible*(actorFile=="Npc_Zora003_Venom.pack.zs" ? .06 : .01)) throw new Exception($"Missing geometry or excessive red: {red}/{visible} pixels.");
                    Console.WriteLine($"PASS: {actorFile}: red coverage {red}/{visible}.");
                    if (actorFile=="DgnObj_ZonauShrineEntrance_A_01.pack.zs")
                    {
                        for (int i=0;i<meshList.Count;i++) window.Viewport.SetMeshVisible(i,true);
                        foreach (var side in new[]{CameraView.Front,CameraView.Back})
                        {
                            window.Viewport.SetView(side,false);
                            var pixels=await Capture("shrine-"+side+".png");
                            int yellow=0;
                            for(int p=0;p<pixels.Length;p+=4)
                                if(pixels[p]>235 && pixels[p+1]>235 && pixels[p+2]<195) yellow++;
                            if (yellow>pixels.Length/4/200) throw new Exception($"Flat yellow doorway on {side}: {yellow} pixels.");
                        }
                        // The millimetre gap between the aura and stone is hardest to
                        // preserve at large world coordinates with a perspective camera.
                        window.Viewport.FlyNavigation = true;
                        async Task<byte[]> Doorway(System.Numerics.Vector3 offset, string label)
                        {
                            var placed = new HKCLTool.VisualModelData();
                            const float yaw = 1.28f;
                            var placement = System.Numerics.Matrix4x4.CreateRotationY(yaw) * System.Numerics.Matrix4x4.CreateTranslation(offset);
                            foreach (var mesh in meshList)
                                PhysicsTool.Core.ShrineSceneAssets.AddMesh(placed,mesh,placement,mesh.Name);
                            window.Viewport.SetModel(placed);
                            window.Viewport.StartFlyAt(System.Numerics.Vector3.Transform(new System.Numerics.Vector3(1.1f,3.6f,2.5f),placement));
                            window.Viewport.Orbit(-yaw-.16f,.14f);
                            return await Capture("shrine-doorway-"+label+".png");
                        }
                        var reference = await Doorway(default,"local");
                        var distant = await Doorway(new(3688.856f,293.528f,-635.509f),"world");
                        int changed = Enumerable.Range(0, reference.Length/4).Count(i => Math.Abs(reference[i*4]-distant[i*4]) > 40);
                        Console.WriteLine($"Doorway at world coordinates: {changed} large red-channel differences.");
                        if (changed > reference.Length/4/10000) throw new Exception("Doorway changed at map coordinates.");
                    }
                    Result=0; Finish(null); return;
                }
                if (CheckScaffold)
                {
                    var meshes = window.Viewport.Model!.Meshes;
                    for (int i = 0; i < meshes.Count; i++) window.Viewport.SetMeshVisible(i, false);
                    var empty = await Capture("actor-hidden.png");
                    foreach (var (material, cloth) in new[] { ("Mt_Wood_WoodRuinPiller_A", false), ("Mt_Cloth_BaseCampScaffold_A", true) })
                    {
                        for (int i = 0; i < meshes.Count; i++)
                            window.Viewport.SetMeshVisible(i, meshes[i].Name.Contains(material, StringComparison.Ordinal));
                        var pixels = await Capture(material + ".png");
                        int visible = 0, red = 0;
                        for (int p = 0; p < pixels.Length; p += 4)
                        {
                            if (pixels.AsSpan(p, 4).SequenceEqual(empty.AsSpan(p, 4))) continue;
                            visible++;
                            if (pixels[p] > 55 && pixels[p] > 1.7f * pixels[p + 1] && pixels[p] > 1.7f * pixels[p + 2]) red++;
                        }
                        if (visible < 100 || (cloth ? red < visible * .03 : red > visible * .04))
                            throw new Exception($"{material}: unexpected red coverage ({red}/{visible}).");
                        Console.WriteLine($"PASS: {material}: {red}/{visible} visible pixels are saturated red.");
                    }
                    Result = 0; Finish(null); return;
                }
                var lenses = window.Viewport.Model!.Meshes.Select((m, i) => (Mesh: m, Index: i))
                    .Where(p => p.Mesh.Name.Contains("__Mt_Lens") && p.Mesh.Material.Totk != null).ToArray();
                if (lenses.Length > 0)
                {
                    // Isolate the eyes from the separate, unsupported procedural glass pass.
                    foreach (var lens in lenses) window.Viewport.SetMeshVisible(lens.Index, false);
                    await Capture("actor-eyes-without-lenses.png");
                    foreach (var lens in lenses) window.Viewport.SetMeshVisible(lens.Index, true);
                }
                var emission = window.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "ViewportEmission");
                if (emission.IsChecked == true || window.Viewport.ShowEmission) throw new Exception("Emission must start disabled");
                if (window.Viewport.Model!.Meshes.Any(m => m.Material.Totk?.Integers.GetValueOrDefault("totkEmissionEnabled") == 1))
                {
                    emission.IsChecked = true;
                    var glowing = await Capture("actor-emission-enabled.png");
                    emission.IsChecked = false;
                    var restoredEmission = await Capture("actor-emission-disabled.png");
                    if (SHA256.HashData(glowing).SequenceEqual(SHA256.HashData(first))) throw new Exception("Emission checkbox did not affect the render");
                    if (!SHA256.HashData(restoredEmission).SequenceEqual(SHA256.HashData(first))) throw new Exception("Emission toggle did not restore base shading");
                    Console.WriteLine("PASS: emission starts disabled, toggles live, and restores base shading exactly.");
                }
                var missingMeshes = window.Viewport.Model!.Meshes.Select((m, i) => (Mesh: m, Index: i))
                    .Where(p => p.Mesh.Name.StartsWith("Band_A__Mt_Band_Miasma") || p.Mesh.Name.StartsWith("Botom_Back__Mt_Body_Miasma_Lower")).ToArray();
                if (missingMeshes.Length > 0)
                {
                    for (int i = 0; i < window.Viewport.Model.Meshes.Count; i++) window.Viewport.SetMeshVisible(i, false);
                    var empty = await Capture("actor-hidden.png");
                    foreach (var mesh in missingMeshes)
                    {
                        window.Viewport.SetMeshVisible(mesh.Index, true);
                        var rendered = await Capture("visible-" + mesh.Index + ".png");
                        int changed = Enumerable.Range(0, rendered.Length / 4).Count(i => !rendered.AsSpan(i * 4, 4).SequenceEqual(empty.AsSpan(i * 4, 4)));
                        if (changed < 32) throw new Exception(mesh.Mesh.Name + " still invisible");
                        Console.WriteLine($"PASS: {mesh.Mesh.Name} renders {changed} pixels in isolation.");
                        window.Viewport.SetMeshVisible(mesh.Index, false);
                    }
                    for (int i = 0; i < window.Viewport.Model.Meshes.Count; i++) window.Viewport.SetMeshVisible(i, true);
                }
                var totkMaterials = window.Viewport.Model!.Meshes.Select(m => m.Material).Where(m => m.Totk != null).Distinct().ToArray();
                if (totkMaterials.Length > 0)
                {
                    var enabled = totkMaterials.SelectMany(m => m.Totk!.Integers.Where(p => p.Key.StartsWith("totkTextureEnabled")).Select(p => (Material: m.Totk, p.Key, p.Value))).ToArray();
                    foreach (var item in enabled) item.Material!.Integers[item.Key] = 0;
                    var untextured = await Capture("actor-textures-disabled.png");
                    foreach (var item in enabled) item.Material!.Integers[item.Key] = item.Value;
                    var restored = await Capture("actor-textures-restored.png");
                    if (SHA256.HashData(untextured).SequenceEqual(SHA256.HashData(restored))) throw new Exception("TexToGo bindings did not affect rendered pixels.");
                    if (!SHA256.HashData(first).SequenceEqual(SHA256.HashData(restored))) throw new Exception("TotK sampler restoration changed rendering.");
                    var normalMaterials = totkMaterials.Where(m => m.UseNormal).ToArray();
                    foreach (var m in normalMaterials) m.UseNormal = false;
                    var flat = await Capture("actor-normals-disabled.png");
                    foreach (var m in normalMaterials) m.UseNormal = true;
                    if (normalMaterials.Length > 0 && SHA256.HashData(flat).SequenceEqual(SHA256.HashData(restored))) throw new Exception("TotK normal maps did not affect rendered pixels.");
                    Console.WriteLine("PASS: TexToGo sampling, exact restoration, and normal-map GPU pixel differences.");
                }
                var previewMaterials = window.Viewport.Model!.Meshes.Select(m => m.Material).Distinct()
                    .Where(m => m.Botw == null && m.UseBotwPreviewShader && (int)m.ShaderModel < 2).ToArray();
                if (previewMaterials.Length > 0)
                {
                    foreach (var material in previewMaterials) material.UseBotwPreviewShader = false;
                    var fallback = await Capture("actor-standard-comparison.png");
                    foreach (var material in previewMaterials) material.UseBotwPreviewShader = true;
                    var restored = await Capture("actor-botw-restored.png");
                    if (SHA256.HashData(fallback).SequenceEqual(SHA256.HashData(restored))) throw new Exception("BotW material program did not change rendered pixels.");
                    if (!SHA256.HashData(first).SequenceEqual(SHA256.HashData(restored))) throw new Exception("BotW material program switching did not restore rendering.");
                }
                var animations = window.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "ActorAnimation");
                var armorButton = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PlayerArmor");
                if (System.IO.Path.GetFileName(PathToActor) == "TitleBG.pack")
                {
                    if (!armorButton.IsVisible) throw new Exception("BotW equipment controls are hidden");
                    var head = window.Viewport.Model!.Meshes.First(m => m.Name.EndsWith("__Mt_Head"));
                    if (head.Material.ShaderModel != HKCLTool.VisualModelShaderModel.Skin)
                        throw new Exception("Link's head must use skin shading.");
                    var headPoints = Enumerable.Range(0, head.Vertices.Length / 8)
                        .Select(i => new System.Numerics.Vector3(head.Vertices[i * 8], head.Vertices[i * 8 + 1], head.Vertices[i * 8 + 2])).ToArray();
                    window.Viewport.ModelSelectionBounds = (headPoints.Aggregate(System.Numerics.Vector3.Min), headPoints.Aggregate(System.Numerics.Vector3.Max));
                    window.Viewport.SetView(CameraView.Front, false);
                    window.Viewport.Orbit(-.65f, .05f);
                    window.Viewport.FrameSelected();
                    await Task.Delay(400);
                    var skinHead = await Capture("botw-head-skin.png");
                    int nativeBehavior = head.Material.Botw?.Options.GetValueOrDefault("uking_material_behave") ?? 0;
                    if (head.Material.Botw is {} nativeHead) nativeHead.Options["uking_material_behave"] = 0;
                    head.Material.ShaderModel = HKCLTool.VisualModelShaderModel.Cloth;
                    var clothHead = await Capture("botw-head-previous-cloth.png");
                    head.Material.ShaderModel = HKCLTool.VisualModelShaderModel.Skin;
                    if (head.Material.Botw is {} restoredNativeHead) restoredNativeHead.Options["uking_material_behave"] = nativeBehavior;
                    var restoredHead = await Capture("botw-head-restored.png");
                    if (SHA256.HashData(skinHead).SequenceEqual(SHA256.HashData(clothHead)))
                        throw new Exception("Head skin routing did not change GPU shading.");
                    if (!SHA256.HashData(skinHead).SequenceEqual(SHA256.HashData(restoredHead)))
                        throw new Exception("Head skin shading did not restore exactly.");
                    window.Viewport.ModelSelectionBounds = null;
                    window.Viewport.ResetView();
                    var camera = window.Viewport.CameraState;
                    await window.SwapPlayerArmorAsync(Enum.GetValues<HKCLTool.PlayerArmorSlot>().ToDictionary(s => s, s => "Armor_009_" + s), default);
                    await Capture("botw-009-current.png");
                    await window.SwapPlayerArmorAsync(Enum.GetValues<HKCLTool.PlayerArmorSlot>().ToDictionary(s => s, s => "Armor_001_" + s), default);
                    if (window.Viewport.CameraState != camera) throw new Exception("BotW armor swap reset the camera");
                    await Capture("botw-player-001-armor.png");
                    await window.SwapPlayerEquipmentAsync(Enum.GetValues<HKCLTool.PlayerArmorSlot>().ToDictionary(s => s, s => "Armor_001_" + s),
                        new Dictionary<HKCLTool.PlayerWeaponKind, HKCLTool.PlayerWeaponSelection> {
                            [HKCLTool.PlayerWeaponKind.Sword] = new("Weapon_Sword_001", true),
                            [HKCLTool.PlayerWeaponKind.Shield] = new("Weapon_Shield_001", true),
                            [HKCLTool.PlayerWeaponKind.Bow] = new("Weapon_Bow_001") }, default);
                    await Capture("botw-player-weapons.png");
                    Console.WriteLine("PASS: BotW equipment button, armor swap, camera preservation and weapon rendering.");
                }
                if (System.IO.Path.GetFileName(PathToActor) == "Player.pack.zs")
                {
                    if (!armorButton.IsVisible) throw new Exception("Player armor controls are hidden");
                    animations.SelectedIndex = 1;
                    var armorTimeline = window.GetVisualDescendants().OfType<Slider>().Single(s => s.Name == "ActorTimeline");
                    armorTimeline.Value = Math.Min(8, armorTimeline.Maximum);
                    var frame = armorTimeline.Value; var clip = animations.SelectedItem;
                    window.Viewport.Orbit(.15f, .05f); var camera = window.Viewport.CameraState;
                    await window.SwapPlayerArmorAsync(Enum.GetValues<HKCLTool.PlayerArmorSlot>().ToDictionary(s => s, s => "Armor_001_" + s), default);
                    if (window.Viewport.CameraState != camera || armorTimeline.Value != frame || !Equals(animations.SelectedItem, clip))
                        throw new Exception($"Armor swap reset camera={window.Viewport.CameraState != camera}, frame={frame}->{armorTimeline.Value}, clip={clip}->{animations.SelectedItem}");
                    if (window.Viewport.Model!.Meshes.Any(m => m.Name.Contains("Hair_999")) || !window.Viewport.Model.Meshes.Any(m => m.Name.Contains("Hood_A_001")))
                        throw new Exception("Head armor was not replaced");
                    await Capture("player-hylian-armor.png");
                    var defaults = Enum.GetValues<HKCLTool.PlayerArmorSlot>().ToDictionary(s => s, HKCLTool.PlayerArmorCatalog.DefaultName);
                    var tiedHair = new Dictionary<HKCLTool.PlayerArmorSlot, string>(defaults) { [HKCLTool.PlayerArmorSlot.Head] = "Armor_1151_Head" };
                    await window.SwapPlayerArmorAsync(tiedHair, default);
                    await Capture("player-1151-head.png");
                    tiedHair[HKCLTool.PlayerArmorSlot.Upper] = "Armor_116_Upper";
                    tiedHair[HKCLTool.PlayerArmorSlot.Lower] = "Armor_001_Lower";
                    await window.SwapPlayerArmorAsync(tiedHair, default);
                    var scene = (HKCLTool.BotwActorScene)typeof(MainWindow).GetField("_actorScene", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
                    var reportedClip = scene.Animations.First(a => a.Name == "Assassin_DotonCharge");
                    window.Viewport.SetModelPose(scene.Update(reportedClip, 24, false, 0, true));
                    await Capture("player-116-1151-animated.png");
                    for (int f = 0; f <= 24; f++) scene.Update(reportedClip, f, true, 1f / 60, f == 0);
                    window.Viewport.SetModelPose(scene.CurrentModel);
                    await Capture("player-116-1151-simulated.png");
                    var beforeFailure = window.Viewport.Model;
                    try { await window.SwapPlayerArmorAsync(new Dictionary<HKCLTool.PlayerArmorSlot, string>(defaults) { [HKCLTool.PlayerArmorSlot.Upper] = "Armor_001_Head" }, default); throw new Exception("Wrong-slot armor accepted"); }
                    catch (System.IO.InvalidDataException) { }
                    if (!ReferenceEquals(window.Viewport.Model, beforeFailure)) throw new Exception("Failed armor load destroyed current outfit");
                    using (var canceled = new CancellationTokenSource())
                    {
                        canceled.Cancel();
                        try { await window.SwapPlayerArmorAsync(defaults, canceled.Token); throw new Exception("Canceled outfit was applied"); }
                        catch (OperationCanceledException) { }
                    }
                    if (!ReferenceEquals(window.Viewport.Model, beforeFailure)) throw new Exception("Canceled armor load changed current outfit");
                    await window.SwapPlayerArmorAsync(defaults, default);
                    animations.SelectedIndex = 0;
                    await Capture("player-default-restored.png");
                    foreach (var (label, equipment) in new[] { ("stowed", PlayerWeaponChecks.Outfit()), ("sword", PlayerWeaponChecks.Outfit(true)), ("bow", PlayerWeaponChecks.Outfit(bow: true)) })
                    {
                        var equipmentCamera = window.Viewport.CameraState;
                        await window.SwapPlayerEquipmentAsync(tiedHair, equipment, default);
                        if (window.Viewport.CameraState != equipmentCamera) throw new Exception("Equipment swap changed camera");
                        var equippedScene = (HKCLTool.BotwActorScene)typeof(MainWindow).GetField("_actorScene", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
                        PlayerWeaponChecks.Verify(equippedScene);
                        await Capture("player-equipment-" + label + ".png");
                        window.Viewport.Orbit(3.14f, 0);
                        await Capture("player-equipment-" + label + "-back.png");
                        window.Viewport.Orbit(-3.14f, 0);
                    }
                    await window.SwapPlayerEquipmentAsync(defaults, new Dictionary<HKCLTool.PlayerWeaponKind, HKCLTool.PlayerWeaponSelection>(), default);
                    await Capture("player-equipment-cleared.png");
                    Console.WriteLine("PASS: Player default/equipped/1151 armor rendering, frame and camera preservation, cancellation and failed-load rollback.");
                }
                else if (armorButton.IsVisible && System.IO.Path.GetFileName(PathToActor) != "TitleBG.pack") throw new Exception("Armor controls visible for a non-Player actor");
                if (animations.ItemCount >= 2)
                {
                var playbackScene = (HKCLTool.BotwActorScene)typeof(MainWindow).GetField("_actorScene", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
                var playbackClip = playbackScene.Animations.FirstOrDefault(a => a.Name == "Wait" && a.FrameCount > 30)
                    ?? playbackScene.Animations.First(a => a.FrameCount > 30);
                animations.SelectedIndex = playbackScene.Animations.ToList().IndexOf(playbackClip) + 1;
                var timeline = window.GetVisualDescendants().OfType<Slider>().Single(s => s.Name == "ActorTimeline");
                timeline.Value = timeline.Maximum / 2;
                var posed = await Capture("actor-posed.png");
                if (SHA256.HashData(first).SequenceEqual(SHA256.HashData(posed))) throw new Exception("Actor pose did not update GPU geometry.");
                var play = window.GetVisualDescendants().OfType<Button>().Single(b => Equals(ToolTip.GetTip(b), "Play / pause animation"));
                var before = timeline.Value; play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for (int attempt = 0; attempt < 30 && timeline.Value == before; attempt++) await Task.Delay(100);
                play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (timeline.Value == before) throw new Exception("Actor playback clock did not advance.");
                window.ToggleSimulation(); play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(250);
                play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); window.StopSimulation();
                await Capture("actor-simulated.png");
                }
                else
                {
                    window.ToggleSimulation(); await Task.Delay(250); window.StopSimulation();
                    await Capture("actor-simulated.png");
                    Console.WriteLine("PASS: static actor fixture renders with simulation; no animation clips supplied.");
                }
                window.Width = 980; window.Height = 640; await Task.Delay(50); await Capture("actor-compact.png");
                window.ShowOverview();
                if (window.IsActorMode) throw new Exception("Actor was not released on Back.");
                if (armorButton.IsVisible) throw new Exception("Armor controls remained visible after leaving Player");
                Result = 0; Console.WriteLine("PASS: actor GPU rendering, simulation, compact viewport and Back cleanup."); Finish(null);
            }
            catch (Exception ex) { Finish(ex.ToString()); }
        };
        async Task<byte[]> Capture(string name)
        {
            var source = new TaskCompletionSource<byte[]>();
            void Receive(byte[] pixels, int width, int height)
            {
                window.ModelSurface.FrameCaptured -= Receive;
                try
                {
                    var colors = Enumerable.Range(0, pixels.Length / 4).Select(i => BitConverter.ToUInt32(pixels, i * 4)).Distinct().Take(32).Count();
                    if (colors < 8 && name != "actor-hidden.png") throw new Exception("Actor model is blank.");
                    using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
                    for (int y = 0; y < height; y++) Marshal.Copy(pixels, y * width * 4, bitmap.GetPixels() + (height - 1 - y) * bitmap.RowBytes, width * 4);
                    using var image = SKImage.FromBitmap(bitmap); using var png = image.Encode(SKEncodedImageFormat.Png, 100);
                    File.WriteAllBytes(System.IO.Path.Combine(Output, name), png.ToArray()); source.SetResult(pixels);
                }
                catch (Exception ex) { source.SetException(ex); }
            }
            window.ModelSurface.FrameCaptured += Receive; window.ModelSurface.CaptureNextFrame = true; window.ModelSurface.RequestNextFrameRendering();
            return await source.Task;
        }
        void Finish(string? error) { timeout.Stop(); if (error != null) Console.Error.WriteLine(error); lifetime.Shutdown(Result); }
        base.OnFrameworkInitializationCompleted();
    }
}
