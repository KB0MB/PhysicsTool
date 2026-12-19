using System.Security.Cryptography;
using System.Numerics;
using Avalonia;
using HKCLTool;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PhysicsTool.Core;
using PhysicsTool.Desktop;

internal static class ShrineSceneChecks
{
    internal static void Picker(string output, string root)
    {
        Directory.CreateDirectory(output);
        var window = new Window { Width = 1280, Height = 800 };
        var view = new ShrineSceneView(window, graphics:false, initialRoot:root);
        window.Content=view; window.Show();
        void Wait(Func<bool> ready)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            do { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); } while (!ready() && clock.Elapsed.TotalMinutes<3);
            Require(ready(),"Timed out waiting for the map: "+string.Join(" ",view.GetVisualDescendants().OfType<TextBlock>().Select(x=>x.Text).TakeLast(10)));
        }
        Wait(()=>!view.Busy);
        var layers=view.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.TabStrip>().Single();
        Require(layers.SelectedIndex==1,"Ground is not the default map");
        CheckLayerCamera();
        void CheckLayerCamera()
        {
            BotwMapSelector Active() => view.GetVisualDescendants().OfType<BotwMapSelector>().Single(m=>m.IsVisible);
            var ground=Active();
            Wait(()=>ground.TileCount==80);
            var point=ground.TranslatePoint(new Point(245,170),window)!.Value;
            window.MouseWheel(point,new Avalonia.Vector(0,2));
            window.MouseDown(point,MouseButton.Left);
            window.MouseMove(point+new Point(160,45),RawInputModifiers.LeftMouseButton);
            window.MouseUp(point+new Point(160,45),MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Vector2 Center(BotwMapSelector m) => m.WorldAt(new Rect(m.Bounds.Size).Center);
            double Zoom(BotwMapSelector m) => (m.ScreenAt(new Vector2(1000,0)).X-m.ScreenAt(default).X) /
                Math.Min(m.Bounds.Width/10,m.Bounds.Height/8);
            var center=Center(ground); double zoom=Zoom(ground);
            Require(zoom>1.1 && center.Length()>100,"Test camera never moved off the fit view");
            foreach(int i in new[]{0,2,3,1,2,0,1})
            {
                layers.SelectedIndex=i; Dispatcher.UIThread.RunJobs();
                if(i==3)continue;
                var map=Active();
                Wait(()=>map.Bounds.Width>0);
                Require(Vector2.Distance(Center(map),center)<.02 && Math.Abs(Zoom(map)-zoom)<1e-5,
                    "Changing map layers lost world center or zoom");
                if(i==0)
                {
                    window.MouseWheel(point,new Avalonia.Vector(0,-1)); Dispatcher.UIThread.RunJobs();
                    center=Center(map); zoom=Zoom(map);
                }
            }
            Console.WriteLine("PASS: panned and zoomed views stay aligned across Sky, Ground, Depths and the Shrines list.");
        }
        foreach(int i in new[]{1,0,2})
        {
            layers.SelectedIndex=i; Dispatcher.UIThread.RunJobs();
            var map=view.GetVisualDescendants().OfType<BotwMapSelector>().Single(m=>m.IsVisible);
            Wait(()=>map.TileCount==80);
            Require(!view.GetVisualDescendants().OfType<TextBox>().Single(t=>t.Name=="ShrineSceneSearch").IsVisible,"Search field on map layer");
            if(i==1) {
                var point=map.TranslatePoint(map.ScreenAt(new Vector2(343.8588f,1009.026f)),window)!.Value;
                window.MouseDown(point,MouseButton.Left); window.MouseUp(point,MouseButton.Left); Dispatcher.UIThread.RunJobs();
                Require(map.Shrine?.Dungeon=="Dungeon000" && map.Shrine.Name!="Dungeon000" && view.GetVisualDescendants().OfType<Button>().Any(b=>Equals(b.Content,"Open shrine") && b.IsEnabled),"Named Ground pin did not select its shrine");
                var hide=view.GetVisualDescendants().OfType<CheckBox>().Single(b=>Equals(b.Content,"Hide Shrines"));
                hide.IsChecked=true; Require(map.Shrine==null,"Hide did not clear pin selection"); hide.IsChecked=false;
            }
            if (i == 1 && File.Exists(Path.Combine(root,"Banc/LargeDungeon/LargeDungeonThunder_Static.bcett.byml.zs")))
            {
                var picker = view.GetVisualDescendants().OfType<ComboBox>().Single(b=>b.Name=="SkyScenes");
                Require(map.Select(new Vector2(-4519,3612)) && map.Section == "A-8" && picker.IsVisible &&
                    picker.SelectedItem is ShrineSceneEntry { IsLightningTemple:false }, "A-8 must default to Ground");
                picker.SelectedItem = picker.Items.OfType<ShrineSceneEntry>().Single(e=>e.IsLightningTemple);
                Require(view.GetVisualDescendants().OfType<Button>().Any(b=>Equals(b.Content,"Open temple") && b.IsEnabled),
                    "Lightning Temple missing from Ground");
            }
            if (i == 0 && Directory.Exists(Path.Combine(root, "Banc/MainField/Castle")))
            {
                var picker = view.GetVisualDescendants().OfType<ComboBox>().Single(b=>b.Name=="SkyScenes");
                foreach (int z in new[] { -1085, -945 })
                    Require(map.Select(new Vector2(-230, z)) && picker.Items.OfType<ShrineSceneEntry>().Any(e=>e.IsCastle),
                        "Hyrule Castle missing from Sky at Z=" + z);
            }
            if (i == 0 && File.Exists(Path.Combine(root,"Banc/LargeDungeon/LargeDungeonWind_Static.bcett.byml.zs")))
            {
                var picker = view.GetVisualDescendants().OfType<ComboBox>().Single(b=>b.Name=="SkyScenes");
                foreach (int z in new[] { -3006, -2972 })
                    Require(map.Select(new Vector2(-2860,z)) &&
                        picker.SelectedItem is ShrineSceneEntry { IsWindTemple:true } &&
                        view.GetVisualDescendants().OfType<Button>().Any(b=>Equals(b.Content,"Open temple") && b.IsEnabled),
                        "Wind Temple missing from the sky picker at " + z);
            }
            if (i == 0 && File.Exists(Path.Combine(root,"Banc/LargeDungeon/LargeDungeonWater_Static.bcett.byml.zs")))
            {
                var picker = view.GetVisualDescendants().OfType<ComboBox>().Single(b=>b.Name=="SkyScenes");
                Require(map.Select(new Vector2(3355,-778)) && map.Section == "I-4" &&
                    picker.SelectedItem is ShrineSceneEntry { IsWaterTemple:true } &&
                    view.GetVisualDescendants().OfType<Button>().Any(b=>Equals(b.Content,"Open temple") && b.IsEnabled),
                    "Water Temple missing from the I-4 sky picker");
            }
            if (i == 2 && File.Exists(Path.Combine(root,"Banc/LargeDungeon/LargeDungeonFire_Static.bcett.byml.zs")))
            {
                var picker = view.GetVisualDescendants().OfType<ComboBox>().Single(b=>b.Name=="SkyScenes");
                Require(map.Select(new Vector2(1350,-2750)) && picker.IsVisible &&
                    picker.SelectedItem is ShrineSceneEntry { IsFireTemple:false } && map.Section == "G-2",
                    "G-2 must default to the Eldin world scene.");
                picker.SelectedItem = picker.Items.OfType<ShrineSceneEntry>().Single(e=>e.IsFireTemple);
                Require(view.GetVisualDescendants().OfType<Button>().Any(b=>Equals(b.Content,"Open temple") && b.IsEnabled),
                    "Fire Temple cannot be selected separately.");
            }
            if (i == 2)
            {
                var picker = view.GetVisualDescendants().OfType<ComboBox>().Single(b=>b.Name=="SkyScenes");
                foreach (var (p, label, action) in new[] { (new Vector2(1398,3227),"Spirit Temple","Open temple"),
                    (new Vector2(868,2146),"Construct Factory","Open factory") })
                {
                    Require(map.Select(p) && picker.IsVisible && picker.SelectedItem is ShrineSceneEntry, "Missing Depths section");
                    var landmark = picker.Items.OfType<ShrineSceneView.DepthsView>().Single(v=>v.Label==label);
                    Require(landmark.Section == picker.SelectedItem, "Landmark must edit the original Depths section.");
                    picker.SelectedItem = landmark;
                    Require(view.GetVisualDescendants().OfType<Button>().Any(b=>Equals(b.Content,action) && b.IsEnabled), label);
                }
            }
            string section=i==0 ? "F-5" : "I-7";
            Require(map.Select(new Vector2(i==0 ? 400:3450,i==0 ? 900:2250)) && map.Section==section, "Layer did not select "+section);
            if (i==2) Require(!view.GetVisualDescendants().OfType<ComboBox>().Single(b=>b.Name=="SkyScenes").IsVisible,
                "Fire Temple picker stayed visible outside G-2.");
            Require(view.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"Open section")).IsEnabled, "Selected section cannot open");
            var yaml=view.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"View YAML"));
            Require(yaml.IsEnabled,"Map YAML action unavailable");
            if(i==1) {
                yaml.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Wait(()=>window.OwnedWindows.OfType<TotkSectionYamlWindow>().Any());
                var dialog=window.OwnedWindows.OfType<TotkSectionYamlWindow>().Single();
                var body=dialog.GetVisualDescendants().OfType<TextBox>().Single(b=>b.AcceptsReturn);
                Wait(()=>body.Text?.Contains("Actors:")==true);
                Require(view.Assets==null && dialog.Title!.Contains("I-7"),"Overworld YAML opened a 3D scene or the wrong section");
                dialog.Close(); Dispatcher.UIThread.RunJobs();
            }
            using var frame=window.CaptureRenderedFrame()!;
            frame.Save(Path.Combine(output, new[]{"sky","ground","depths"}[i]+".png"));
            if (i == 0)
            {
                var islands = view.GetVisualDescendants().OfType<ComboBox>().Single(b=>b.Name=="SkyScenes");
                Require(islands.Items.OfType<ShrineSceneEntry>().Any(e=>e.ToString()=="Great Sky Island"), "Missing Great Sky Island in F-5");
                islands.SelectedItem = islands.Items.OfType<ShrineSceneEntry>().OrderBy(e=>new FileInfo(e.Path).Length).First();
                var chosen = (ShrineSceneEntry)islands.SelectedItem!;
                view.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"Open section")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Wait(()=>!view.Busy);
                Require(view.Assets?.Model.SourcePath == chosen.Path, "Sky opened a different BANC than the selected island");
                view.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"Sections")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            }
            Console.WriteLine($"PASS layer {i}: {map.TileCount} native tiles, {section} selectable.");
        }
        layers.SelectedIndex=3; Dispatcher.UIThread.RunJobs();
        var scenes=view.GetVisualDescendants().OfType<ListBox>().Single(l=>l.Name=="ShrineScenes");
        Require(scenes.ItemCount>=152 && view.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"Open shrine")).IsEnabled,"Shrine tab not populated");
        Console.WriteLine($"PASS {scenes.ItemCount} shrine scenes.");
        window.Close();

        var folder=Directory.CreateDirectory(Path.Combine(output,"overlay-"+Guid.NewGuid().ToString("N"))).FullName;
        var fixture=Path.Combine(folder,"vanilla","romfs");
        string source=Path.Combine(root,"Banc","SmallDungeon","Dungeon004_Static.bcett.byml.zs");
        string main=Path.Combine(fixture,Path.GetRelativePath(root,source));
        Directory.CreateDirectory(Path.GetDirectoryName(main)!);
        File.Copy(source,main);
        var dynamicSource=ShrineSceneCatalog.Companion(source)!;
        string sibling=Path.Combine(fixture,Path.GetRelativePath(root,dynamicSource));
        File.Copy(dynamicSource,sibling);
        var overlay=new TotkMapOverlay(fixture,Directory.CreateDirectory(Path.Combine(folder,"mod")).FullName);
        string target=overlay.Target(sibling);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(sibling,target);
        var original=SHA256.HashData(File.ReadAllBytes(sibling));
        Require(overlay.Resolve(main)==main && overlay.Resolve(sibling)==target,"Partial overlay did not preserve the base half");
        var assets=ShrineSceneAssets.Load(main,fixture,overlay:overlay);
        var editing=new ShrinePlacementEditor(assets,fixture);
        editing.SetPlacementOnly(true);
        var pos=new Vector3(15,20,25);
        var added=editing.AddActor("Item_Fruit_A",sibling,pos,new());
        var hash=editing.Scene.Actors[added].Hash;
        editing.Save(overlay.Root,toOverlay:true);
        Require(ShrineSceneDocument.Load(target,[root]).Actors.Any(a=>a.Hash==hash && a.Position==pos),"Edited actor not in overlay");
        Require(!File.Exists(overlay.Target(main)) && original.SequenceEqual(SHA256.HashData(File.ReadAllBytes(sibling))),"Export wrote unchanged half or modified the dump");
        Require(overlay.Overrides(new(main,Path.Combine("SmallDungeon","Dungeon004"),null)).Single()==target,"Wrong deletion scope");
        Console.WriteLine("PASS mixed vanilla/overlay shrine export; only modified Dynamic BANC written.");

        var entry=new ShrineSceneEntry(main,Path.Combine("SmallDungeon","Dungeon004"),null);
        var dialog2=new TotkSectionYamlWindow(fixture,overlay,overlay.Root,entry,"Dungeon004");
        dialog2.Show();
        var body2=dialog2.GetVisualDescendants().OfType<TextBox>().Single(b=>b.AcceptsReturn);
        var layer=dialog2.GetVisualDescendants().OfType<ComboBox>().Single();
        var save=dialog2.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"Save"));
        Wait(()=>body2.Text?.Contains("Item_Fruit_A")==true);
        var originalDynamic=File.ReadAllBytes(target);
        var draft=body2.Text!.Replace("Item_Fruit_A","Item_Fruit_B");
        body2.Text=draft;
        layer.SelectedItem="Static"; Wait(()=>!string.IsNullOrWhiteSpace(body2.Text));
        var staticSource=TotkSectionYaml.Read(fixture,overlay,entry,"Static")!;
        Require(body2.Text==TotkSectionYaml.Format(staticSource,fixture),"Static did not load the vanilla fallback");
        layer.SelectedItem="Dynamic"; Wait(()=>body2.Text==draft);
        save.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Wait(()=>dialog2.WroteFiles);
        Require(ShrineSceneDocument.Load(target,[fixture]).Actors.Single(a=>a.Hash==hash).Name=="Item_Fruit_B","YAML edit not saved in the overlay");
        Require(!File.Exists(overlay.Target(main)) && original.SequenceEqual(SHA256.HashData(File.ReadAllBytes(sibling))),"YAML wrote to the untouched layer or dump");
        dialog2.Close(); Dispatcher.UIThread.RunJobs();
        var current=TotkSectionYaml.Read(fixture,overlay,entry,"Dynamic")!;
        try { TotkSectionYaml.Save(fixture,overlay,entry,"Dynamic",current,"Actors: bad"); throw new Exception("Invalid Actors accepted"); }
        catch(InvalidDataException) { }
        Require(File.ReadAllBytes(target).SequenceEqual(current.Bytes),"Invalid YAML altered the output");
        try { TotkSectionYaml.Save(fixture,overlay,entry,"Dynamic",current with { Bytes=originalDynamic },draft); throw new Exception("Stale draft accepted"); }
        catch(IOException) { }
        Console.WriteLine("PASS TotK YAML layer drafts, mod-first save, vanilla fallback, invalid input and external-change protection.");

        var owner=new MainWindow(graphics:false); owner.Show(); owner.ShowShrineScene();
        var workspace=owner.GetVisualDescendants().OfType<ShrineSceneView>().Single();
        Wait(()=>!workspace.Busy);
        Await(workspace.LoadPathAsync(main));
        Require(workspace.Assets!=null && workspace.Viewport.Model!=null,"Back fixture did not load");
        var actorList=workspace.GetVisualDescendants().OfType<ListBox>().Single(l=>l.Name=="ShrineActors");
        workspace.Editing!.SetPlacementOnly(true);
        var movable=workspace.Editing.Scene.Actors.First(a=>a.ParentIndex<0 && workspace.Editing.EditRestriction(a.Index)==null);
        workspace.Editing.SetPlacementOnly(false); actorList.SelectedItem=movable;
        actorList.Focus(); owner.KeyPress(Key.G,RawInputModifiers.None,PhysicalKey.None,null);
        Wait(()=>owner.OwnedWindows.Any(w=>w.Title=="Edit placement only"));
        owner.OwnedWindows.Single(w=>w.Title=="Edit placement only").GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"Confirm")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Wait(()=>workspace.Viewport.TransformActive); owner.KeyPress(Key.Escape,RawInputModifiers.None,PhysicalKey.None,null);
        Require(!workspace.GetVisualDescendants().OfType<Button>().Any(b=>Equals(b.Content,"Return to scene")),"Redundant Return button remains");
        owner.GetVisualDescendants().OfType<Button>().Single(b=>b.Name=="WorkspaceBack")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Wait(()=>!owner.IsToolWorkspaceVisible);
        Require(workspace.Assets==null && workspace.Editing==null && workspace.Viewport.Model==null,"Back retained the scene");
        owner.ShowShrineScene();
        var reopened=owner.GetVisualDescendants().OfType<ShrineSceneView>().Single();
        Require(reopened!=workspace && reopened.Assets==null,"Reopening restored the previous scene");
        Wait(()=>!reopened.Busy);
        var pending = reopened.LoadPathAsync(main);
        var cancel = reopened.GetVisualDescendants().OfType<Button>().Single(b=>b.Name=="CancelMapLoad");
        Require(reopened.Busy && cancel.IsEffectivelyVisible, "Missing Cancel during scene loading");
        owner.GetVisualDescendants().OfType<Button>().Single(b=>b.Name=="WorkspaceBack")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Wait(()=>pending.IsCompleted && !owner.IsToolWorkspaceVisible);
        Await(pending);
        Require(!reopened.Busy && reopened.Assets==null && reopened.Viewport.Model==null &&
            reopened.GetVisualDescendants().OfType<TextBlock>().Any(b=>b.Text=="Map loading cancelled."),
            "Back did not cancel the pending load");
        owner.Close();
        Console.WriteLine("PASS Back cancels loading and returns to the main workspace.");
        Console.WriteLine("PASS Back unloads the TotK scene; reopening starts at the picker.");
    }
    internal static void Shortcuts()
    {
        var view = new PhysicsViewport { FlyNavigation = true };
        view.Data.Particles.Add(new() { Index = 0, Position = Vector3.Zero });
        view.Selected.Add(0);
        var owner = new Window { Content = view, Width = 800, Height = 600 }; owner.Show();
        try
        {
            Dispatcher.UIThread.RunJobs(); view.Focus();
            void Press(Key key, RawInputModifiers modifiers = RawInputModifiers.None) => owner.KeyPress(key, modifiers, PhysicalKey.None, null);
            void Release(Key key) => owner.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
            var position = view.FlyPosition;
            Press(Key.S); view.StepFly(.1f); Release(Key.S);
            Require(!view.TransformActive && view.FlyPosition != position, "Plain S must walk backwards even with an actor selected");
            Press(Key.LeftShift, RawInputModifiers.Shift); Press(Key.S, RawInputModifiers.Shift);
            Require(view.IsScaleTransform, "Shift+S must scale a shrine actor");
            position = view.FlyPosition; view.StepFly(.1f);
            Require(view.FlyPosition == position, "Scale shortcut also moved the camera");
            Release(Key.S); Release(Key.LeftShift); Press(Key.Escape);
            foreach (var key in new[] { Key.G, Key.R })
            {
                Press(key); Require(view.TransformActive, $"Shrine {key} shortcut changed"); Press(Key.Escape);
            }
            Require(view.IsTransformShortcut(new KeyEventArgs { Key = Key.S, KeyModifiers = KeyModifiers.Shift }) &&
                !view.IsTransformShortcut(new KeyEventArgs { Key = Key.S }), "Actor-list shortcut routing disagrees with viewport");
            view.FlyNavigation = false;
            Press(Key.S); Require(view.IsScaleTransform, "Cloth editor S scaling changed"); Press(Key.Escape);
            Press(Key.S, RawInputModifiers.Shift); Require(!view.TransformActive, "Shrine shortcut leaked into cloth editor");
            Console.WriteLine("PASS shrine Shift+S scaling, plain S backwards movement, G/R and unchanged cloth-editor shortcuts");
        }
        finally { view.FinishTransform(false); owner.Close(); }
    }

    internal static void Run(string output, string folder)
    {
        Directory.CreateDirectory(output);
        Geometry();
        var catalog = ShrineSceneCatalog.Scan(ShrineSceneCatalog.Root(folder), mapLayersOnly:true);
        Require(catalog.Count >= 152 && catalog.Any(e => e.RelativePath.Replace('\\','/').StartsWith("MainField/Sky/")), "Catalog omitted BANC scenes");
        Require(catalog.Single(e => Path.GetFileName(e.Path) == "Dungeon004_Static.bcett.byml.zs").CompoundPath != null, "Catalog counterpart missing");
        Require(catalog.Count(e => e.ToString().EndsWith("Dungeon004")) == 1 && catalog.All(e => !e.ToString().EndsWith("_Static") && !e.ToString().EndsWith("_Dynamic")), "Static/dynamic pairs were not grouped");
        using (var cancelled = new CancellationTokenSource())
        {
            cancelled.Cancel();
            try { ShrineSceneCatalog.Scan(ShrineSceneCatalog.Root(folder), cancelled.Token); throw new Exception("Cancelled scan completed"); }
            catch (OperationCanceledException) { }
        }
        int count = 0, actors = 0;
        foreach (string file in Directory.EnumerateFiles(folder, "Dungeon*.bcett.byml.zs"))
        {
            var hash = SHA256.HashData(File.ReadAllBytes(file));
            var scene = ShrineSceneDocument.Load(file); count++; actors += scene.Actors.Count;
            Require(scene.Actors.All(a => a.Index >= 0 && !string.IsNullOrWhiteSpace(a.Name)), "Invalid actor");
            Require(hash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(file))), "BANC was modified");
        }
        Require(count > 0, "No scenes found");
        var main = new MainWindow(graphics: false); main.Show(); main.ShowShrineScene(); Dispatcher.UIThread.RunJobs();
        var view = main.GetVisualDescendants().OfType<ShrineSceneView>().Single();
        Require(!view.Viewport.ShowGrid && view.Viewport.GridLines.Count == 0, "Map editor grid must stay hidden, including the software fallback");
        Require(new PhysicsViewport().GridLines.Count > 0, "Map grid setting leaked into the other editors");
        while (view.Busy) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
        view.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "ShrineRoot").Text = ShrineSceneCatalog.Root(folder);
        Await(view.Scan());
        var search = view.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "ShrineSceneSearch");
        view.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.TabStrip>().Single(t=>t.Name=="TotkLayers").SelectedIndex=3;
        search.Text = "Dungeon004";
        Dispatcher.UIThread.RunJobs();
        var sceneList = view.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "ShrineScenes");
        Require(sceneList.ItemCount == 1, $"BANC search did not filter catalog: {sceneList.ItemCount}");
        Await(view.LoadPathAsync(Path.Combine(folder, "Dungeon004_Static.bcett.byml.zs")));
        Require(view.Assets?.Compound != null, "Matching BPHSC was not loaded");
        Require(view.Viewport.Model?.Meshes.Count > 0, "Scene models missing");
        Require(Vector3.Distance(view.Viewport.FlyPosition, (view.Viewport.Model!.BoundsMinimum + view.Viewport.Model.BoundsMaximum) * .5f + Vector3.UnitY * 1.7f) < .01f, "Camera did not start inside the scene");
        Require(view.Assets!.Scene.Actors.Count > ShrineSceneDocument.Load(Path.Combine(folder, "Dungeon004_Static.bcett.byml.zs")).Actors.Count, "Merged/companion scenes missing");
        File.WriteAllLines(Path.Combine(output, "model-notices.txt"), view.Assets.Warnings);
        File.WriteAllLines(Path.Combine(output, "material-notes.txt"), view.Assets.Model.Meshes.DistinctBy(m => m.Material).Select(m =>
            m.Name + "\n" + (m.Material.Totk is { } material ? string.Join(", ", material.Integers.Where(p => !p.Key.StartsWith("totkTexture"))) + "\n" +
            string.Join(", ", material.Textures.Select((t, i) => $"{i}:{t?.Name}")) + "\n" + string.Join(", ", material.Vectors.Where(p => p.Key.StartsWith("p_const"))) : "No TotK material")));
        Console.WriteLine($"Models: {view.Assets.RenderedActors} actors, {view.Viewport.Model!.Meshes.Count} meshes, {view.Viewport.Model.TriangleCount} triangles; {view.Assets.Warnings.Count} notices.");
        ShrinePlacementChecks.Editing(view.Assets, ShrineSceneCatalog.Root(folder), output);
        ShrinePopulationChecks.Editing(view.Assets, ShrineSceneCatalog.Root(folder), output);
        Require(view.Viewport.Data.Particles.Count > 0 && view.Viewport.FlyNavigation, "Scene origins or fly camera missing");
        Require(!view.Viewport.ShowModelSelectionBounds && !view.Viewport.ShowParticles, "Legacy selection box or actor origins visible");
        Require(view.Assets.Model.Meshes.Any(m => BotwMapMarker.IsMarker(m) && m.Texture != null), "Textured actor markers missing");
        var list = view.GetVisualDescendants().OfType<ListBox>().Single(b => b.Name == "ShrineActors");
        var before = view.Viewport.CameraState; list.SelectedIndex = 3;
        Require(view.Viewport.Selected.Count == 1 && before == view.Viewport.CameraState, "List selection reset camera");
        view.Viewport.Focus();
        var flyBefore = view.Viewport.FlyPosition;
        view.Viewport.RaiseEvent(new KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Key.W });
        view.Viewport.StepFly(.1f);
        view.Viewport.RaiseEvent(new KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyUpEvent, Key = Key.W });
        Require(Vector3.Distance(flyBefore, view.Viewport.FlyPosition) > 1, "WASD camera did not move");
        var flyAfter = view.Viewport.FlyPosition; view.Viewport.StepFly(.1f);
        Require(view.Viewport.FlyPosition == flyAfter, "Camera movement stuck after key release");
        void SetKey(Key key, bool down) => view.Viewport.RaiseEvent(new KeyEventArgs { RoutedEvent = down ? InputElement.KeyDownEvent : InputElement.KeyUpEvent, Key = key });
        SetKey(Key.W, true); SetKey(Key.D, true); SetKey(Key.LeftShift, true);
        view.Viewport.StepFly(.1f);
        SetKey(Key.D, false);
        var heldBefore = view.Viewport.FlyPosition; view.Viewport.StepFly(.1f);
        Require(Math.Abs(Vector3.Distance(heldBefore, view.Viewport.FlyPosition) - 3.6f) < .01f, "Releasing D stopped held W/Shift");
        var lookPoint = view.Viewport.TranslatePoint(new Point(100, 100), main)!.Value;
        main.MouseDown(lookPoint, MouseButton.Right); main.MouseUp(lookPoint, MouseButton.Right);
        heldBefore = view.Viewport.FlyPosition; view.Viewport.StepFly(.1f);
        Require(Vector3.Distance(heldBefore, view.Viewport.FlyPosition) > 3.5f, "Releasing mouse look stopped held movement");
        SetKey(Key.LeftShift, false);
        heldBefore = view.Viewport.FlyPosition; view.Viewport.StepFly(.1f);
        Require(Math.Abs(Vector3.Distance(heldBefore, view.Viewport.FlyPosition) - 1.2f) < .01f, "Releasing Shift stopped W or kept sprinting");
        SetKey(Key.W, false);
        heldBefore = view.Viewport.FlyPosition; view.Viewport.StepFly(.1f);
        Require(heldBefore == view.Viewport.FlyPosition, "Camera drift after all keys released");
        var clip = Vector4.Transform(new Vector4(view.Viewport.FlyPosition - view.Viewport.ViewDirection * 10, 1), view.Viewport.CameraMatrix);
        Require(Math.Abs(clip.X / clip.W) < .001 && Math.Abs(clip.Y / clip.W) < .001, "Fly camera projection is not centered");
        var movable = view.Editing!.Scene.Actors.First(a => view.Editing.EditRestriction(a.Index) == null && a.Name == "SwitchStepOnce" && a.ParentIndex < 0);
        list.SelectedItem = movable; view.Viewport.FrameSelected(); view.Viewport.Focus(); Dispatcher.UIThread.RunJobs();
        var pointer = view.Viewport.TranslatePoint(new Avalonia.Point(view.Viewport.Bounds.Width / 2, view.Viewport.Bounds.Height / 2), main)!.Value;
        var modelBefore = view.Viewport.Model;
        main.MouseMove(pointer); main.KeyPress(Key.G, RawInputModifiers.None, PhysicalKey.None, null);
        Require(view.Viewport.TransformActive, "Scene G move did not start");
        main.KeyPress(Key.X, RawInputModifiers.None, PhysicalKey.None, null);
        main.MouseMove(pointer + new Avalonia.Point(30, 0));
        Require(!ReferenceEquals(view.Viewport.Model, modelBefore), "G move has no model preview");
        main.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
        Require(ReferenceEquals(view.Viewport.Model, modelBefore) && !view.Editing.Dirty, "Cancelled G move changed the scene");
        foreach (var key in new[] { Key.R, Key.S })
        {
            main.MouseMove(pointer); main.KeyPress(key, key == Key.S ? RawInputModifiers.Shift : RawInputModifiers.None, PhysicalKey.None, null);
            Require(view.Viewport.TransformActive, $"Scene {key} transform did not start");
            main.MouseMove(pointer + new Point(30, 10));
            Require(!ReferenceEquals(view.Viewport.Model, modelBefore), $"{key} has no model preview");
            main.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            Require(ReferenceEquals(view.Viewport.Model, modelBefore) && !view.Editing.Dirty, $"Cancelled {key} changed the scene");
        }
        void Apply(string name) => view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name)
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        void Undo() => view.GetVisualDescendants().OfType<Button>().Single(b => b.Content is "Undo")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        view.GetVisualDescendants().OfType<NumericUpDown>().Single(n => n.Name == "ShrineRotationY").Value = 20m;
        Apply("ShrineTransformApply");
        Require(Math.Abs(view.Editing.Scene.Actors[movable.Index].Rotation.Y - MathF.PI/9) < 1e-6f, "Rotation fields failed");
        Undo();
        foreach (string axis in new[] { "X", "Y", "Z" })
            view.GetVisualDescendants().OfType<NumericUpDown>().Single(n => n.Name == "ShrineScale" + axis).Value = 1.5m;
        Apply("ShrineTransformApply");
        Require(view.Editing.Scene.Actors[movable.Index].Scale == new Vector3(1.5f), "Scale fields failed");
        Undo();
        Dispatcher.UIThread.RunJobs();
        using (var frame = main.CaptureRenderedFrame()!) frame.Save(Path.Combine(output, "actor-transform-controls.png"));
        view.Viewport.Focus();
        main.MouseDown(pointer, MouseButton.Right);
        SetKey(Key.S, true);
        var backwards = view.Viewport.FlyPosition; view.Viewport.StepFly(.1f);
        Require(!view.Viewport.TransformActive && Vector3.Distance(backwards, view.Viewport.FlyPosition) > 1,
            "S stopped working as backwards movement during mouse-look");
        SetKey(Key.S, false); main.MouseUp(pointer, MouseButton.Right);
        var fields = view.GetVisualDescendants().OfType<NumericUpDown>().ToArray();
        fields[0].Value += 2;
        Apply("ShrineTransformApply");
        Require(view.Editing.Scene.Actors[movable.Index].LocalPosition.X == movable.LocalPosition.X + 2, "Apply position did not edit the scene");
        view.GetVisualDescendants().OfType<Button>().Single(b => b.Content is "Undo").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Require(view.Editing.Scene.Actors[movable.Index].LocalPosition == movable.LocalPosition, "Scene UI undo failed");
        var second = view.Editing.Scene.Actors.First(a => a.Index != movable.Index && a.MergedPath.Length == 0 && a.ParentIndex < 0 && view.Editing.EditRestriction(a.Index) == null);
        list.SelectedItems!.Add(second);
        Require(view.Viewport.Selected.Count == 2, "Multiple actor selection missing");
        fields = view.GetVisualDescendants().OfType<NumericUpDown>().ToArray(); fields[0].Value = 3;
        Apply("ShrineTransformApply");
        Require(view.Editing.Scene.Actors[movable.Index].Position == movable.Position + Vector3.UnitX * 3 && view.Editing.Scene.Actors[second.Index].Position == second.Position + Vector3.UnitX * 3, "Group movement did not move both actors");
        view.GetVisualDescendants().OfType<Button>().Single(b => b.Content is "Undo").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Require(view.Viewport.Selected.Count == 2 && view.Editing.Scene.Actors[second.Index].Position == second.Position, "Group undo lost selection or failed to restore positions");
        var standalone = view.Editing.Scene.Actors.First(a => a.ParentIndex < 0 && view.Editing.PopulationRestriction(a.Index, false) == null);
        list.SelectedItem = standalone; list.Focus(); Dispatcher.UIThread.RunJobs();
        int population = view.Editing.Scene.Actors.Count;
        byte[] populationCollision = view.Editing.Compound!.Snapshot();
        main.KeyPress(Key.D, RawInputModifiers.Shift, PhysicalKey.None, null); Dispatcher.UIThread.RunJobs();
        Require(view.Editing.Scene.Actors.Count == population + 1 && view.Viewport.Selected.Count == 1 &&
            ((ShrineActor)list.SelectedItem!).Hash != standalone.Hash, "Shift+D did not duplicate and select the copy");
        void Answer(string answer)
        {
            main.OwnedWindows.Single().GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, answer))
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
        }
        main.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.None, null); Dispatcher.UIThread.RunJobs();
        Require(main.OwnedWindows.Count == 1, "Delete did not request confirmation"); Answer("Cancel");
        Require(view.Editing.Scene.Actors.Count == population + 1, "Cancelled deletion changed scene");
        view.Viewport.Focus(); main.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.None, null); Dispatcher.UIThread.RunJobs(); Answer("Confirm");
        Require(view.Editing.Scene.Actors.Count == population, "Confirmed Delete did not remove copy");
        Undo(); Undo();
        Require(view.Editing.Scene.Actors.Count == population && view.Editing.Compound!.Snapshot().SequenceEqual(populationCollision), "Population UI undo did not restore collision");
        list.SelectedItem = view.Editing.Scene.Actors.First(a => a.Name.StartsWith("GroundControlActor")); Dispatcher.UIThread.RunJobs();
        Require(view.GetVisualDescendants().OfType<Button>().Where(b => b.Name is "DuplicateActor" or "DeleteActor").All(b => !b.IsEnabled), "Unsafe group actions enabled");
        var controller = (ShrineActor)list.SelectedItem!;
        var group = view.Editing.GroundControl(controller.Index)!;
        Require(group.Restriction == null && group.MoveRestriction == null, "Dungeon004 group should be editable: " + group.Restriction);
        var previousSpeed = view.Editing.GroundControlValues(controller.Index)["LinearVelX"][0];
        view.GetVisualDescendants().OfType<NumericUpDown>().Single(n => n.Name == "GroundLinearVelX").Value = 7;
        Apply("GroundMovementApply");
        Require(view.Editing.GroundControlValues(controller.Index)["LinearVelX"][0] == 7, "GroundControl movement UI did not apply");
        Undo(); Require(view.Editing.GroundControlValues(controller.Index)["LinearVelX"][0] == previousSpeed, "GroundControl UI undo lost movement setting");
        var groupBefore = view.Editing.Compound!.Snapshot();
        view.GetVisualDescendants().OfType<NumericUpDown>().Single(n => n.Name == "GroundPivotX").Value += 3;
        Apply("GroundPivotApply");
        foreach (int member in group.Members)
            Require(Vector3.Distance(view.Editing.Scene.Actors[member].Position, view.Assets.Scene.Actors[member].Position + new Vector3(3, 0, 0)) < .001f, "GroundControl UI left a member behind");
        Require(!groupBefore.SequenceEqual(view.Editing.Compound!.Snapshot()), "GroundControl UI did not change collision");
        Undo(); Require(groupBefore.SequenceEqual(view.Editing.Compound!.Snapshot()), "GroundControl UI undo lost collision");
        view.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "GroundMoveMembers").IsChecked = false;
        view.GetVisualDescendants().OfType<NumericUpDown>().Single(n => n.Name == "GroundPivotX").Value += 1;
        Apply("GroundPivotApply");
        Require(group.Members.Where(i => i != controller.Index).All(i => view.Editing.Scene.Actors[i].Position == view.Assets.Scene.Actors[i].Position), "Pivot-only UI moved members");
        Undo();
        view.Editing.Save(output);
        view.GetVisualDescendants().OfType<TextBox>().Single(c => c.Name == "ShrineActorSearch").Text = "GroundControlActor_"; Dispatcher.UIThread.RunJobs();
        Require(list.ItemCount == 4 && view.Viewport.Data.Particles.Count == 4, "GroundControl filter mismatch");
        view.Viewport.Fit(); Dispatcher.UIThread.RunJobs();
        using (var frame = main.CaptureRenderedFrame()!) frame.Save(Path.Combine(output, "ground-controls.png"));
        var originalCamera = view.Viewport.CameraState; view.Viewport.Orbit(.3f, .15f); Dispatcher.UIThread.RunJobs();
        Require(view.Viewport.CameraState != originalCamera, "Orbit did not move camera");
        foreach (var size in new[] { (1440, 900), (980, 640) })
        {
            main.Width = size.Item1; main.Height = size.Item2; Dispatcher.UIThread.RunJobs();
            using var frame = main.CaptureRenderedFrame()!; frame.Save(Path.Combine(output, $"scene-{size.Item1}.png"));
        }
        var previous = view.Viewport.Data;
        try { Await(view.LoadPathAsync(Path.Combine(folder, "not-found.bcett.byml"))); throw new Exception("Missing BANC loaded"); }
        catch (FileNotFoundException) { }
        Require(ReferenceEquals(previous, view.Viewport.Data) && !view.Busy, "Failed load lost scene or stayed busy");
        main.Close();
        Console.WriteLine($"PASS: {catalog.Count} catalog entries; {count} shrine BANC scenes / {actors} actors, model transforms and picking, source preservation, embedded scene UI, selection, GroundControl filtering, camera and failure recovery.");
    }
    private static void Geometry()
    {
        var source = new VisualModelMesh { Vertices = [-1,-1,0, 0,0,1, 0,0, 1,-1,0, 0,0,1, 1,0, 0,1,0, 0,0,1, .5f,1], Indices = [0,1,2] };
        var scene = new VisualModelData { BoundsMinimum = new(float.MaxValue), BoundsMaximum = new(float.MinValue) };
        var original = (float[])source.Vertices.Clone();
        ShrineSceneAssets.AddMesh(scene, source, Matrix4x4.CreateScale(2, 3, 1) * Matrix4x4.CreateTranslation(0,0,4), "7:test/mesh");
        ShrineSceneAssets.AddMesh(scene, source, Matrix4x4.CreateTranslation(0,0,2), "8:test/mesh");
        Require(source.Vertices.SequenceEqual(original), "Placement mutated shared geometry");
        Require(scene.BoundsMinimum == new Vector3(-2,-3,2) && scene.BoundsMaximum == new Vector3(2,3,4), "Transformed bounds wrong");
        var picker = new ShrineModelPicking(scene);
        Require(picker.Pick(new(0,0,10), -Vector3.UnitZ, new HashSet<int>()) == 7, "Picking did not find nearest geometry");
        Require(picker.Pick(new(0,0,10), -Vector3.UnitZ, new HashSet<int> { 0 }) == 8, "Hidden geometry remains pickable");
        Require(picker.Pick(new(10,10,10), -Vector3.UnitZ, new HashSet<int>()) == null, "Picking selected empty space");
        ShrineSceneAssets.AddMesh(scene, source, Matrix4x4.CreateScale(-1,1,1), "9:mirrored/mesh");
        Require(scene.Meshes[2].Indices.SequenceEqual(new uint[] { 0,2,1 }), "Mirrored placement did not preserve face orientation");
        ShrineSceneAssets.AddMesh(scene, source, Matrix4x4.CreateTranslation(0, 0, 6), "terrain:test");
        picker = new ShrineModelPicking(scene);
        Require(picker.Pick(new(0, 0, 10), -Vector3.UnitZ, new HashSet<int>()) == null, "Terrain must occlude actors without becoming selectable");
        Require(picker.Pick(new(0, 0, 10), -Vector3.UnitZ, new HashSet<int> { 3 }) == 7, "Hidden terrain must not block actor picking");
        var actor = new ShrineActor(0,"test","",1,new(1,2,3),new(0,0,MathF.PI / 2),new(2,2,2),0,0,0,"",[],[]);
        Require(Vector3.Distance(Vector3.Transform(Vector3.UnitX, ShrineSceneAssets.Placement(actor)),new(1,4,3)) < .0001f, "BANC radians/order incorrect");
    }
    private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static void Await(Task task)
    {
        var end = DateTime.UtcNow.AddMinutes(10);
        while (!task.IsCompleted && DateTime.UtcNow < end) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
        if (!task.IsCompleted) throw new TimeoutException(); task.GetAwaiter().GetResult(); Dispatcher.UIThread.RunJobs();
    }
}
