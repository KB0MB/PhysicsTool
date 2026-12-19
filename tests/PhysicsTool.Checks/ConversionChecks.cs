using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HKCLTool;
using PhysicsTool.Core;
using PhysicsTool.Desktop;
using System.Security.Cryptography;

internal static class ConversionChecks
{
    private static void Require(bool value, string message) { if (!value) throw new Exception(message); }
    internal static void SkeletonNames()
    {
        foreach (string bone in new[] { "Head", "Neck", "Clavicle_L", "Spine_2", "Collidable_Head_5" })
        {
            Require(BotwSkeletonNames.Local("Link_RaulSkin:" + bone) == bone, "TotK player namespace leaked into HKCL");
            Require(BotwSkeletonNames.Support("Link_RaulSkin:" + bone) == "Link:" + bone, "External support bone lost its owner");
            Require(BotwSkeletonNames.Local("Link:" + bone) == bone, "Native player binding changed");
        }
        foreach (string name in new[] { "Hairback_A_1_Armor", "Npc:Head", "Link_RaulSkin_Upper" })
            Require(BotwSkeletonNames.Local(name) == name && BotwSkeletonNames.Support(name) == name, "Unrelated bone renamed");
        BotwSkeletonNames.CheckAliases(["Head", "Link_RaulSkin:Head"], BotwSkeletonNames.Support);
        try
        {
            BotwSkeletonNames.CheckAliases(["Head", "Link_RaulSkin:Head"], BotwSkeletonNames.Local);
            throw new Exception("Ambiguous cloth binding accepted");
        }
        catch (InvalidDataException) { }
    }

    private static void Compatibility()
    {
        var p = new ParticlePreviewData();
        p.Bones.Add(new() { Index = 1, Name = "Link:Neck" });
        p.Bones.Add(new() { Index = 2, Name = "Head", ParentIndex = 1, Position = new(0, .12f, 0) });
        p.Bones.Add(new() { Index = 3, Name = "Hood", ParentIndex = 2 });
        p.BoneBindings.Add(new() { BoneIndex = 3 });
        p.Particles.Add(new() { Radius = .08f, CollisionMask = 4 });
        p.Colliders.Add(new() { BoneIndex = 1, CollisionBit = 2 });
        p.LocalRanges.Add(new() { MaximumDistance = .16f });
        bool Risk() => BotwCompatibility.CollarRisk(p, out _, out _);
        Require(Risk(), "Missed headgear with large collar contact and travel");
        p.LocalRanges[0].MaximumDistance = .05f;
        Require(!Risk(), "Short travel flagged");
        p.LocalRanges[0].MaximumDistance = .16f;
        p.Particles[0].CollisionMask = 2;
        Require(!Risk(), "Inactive collar contact flagged");
        p.Particles[0].CollisionMask = 4;
        p.Bones[2].ParentIndex = 1;
        Require(!Risk(), "Non-head attachment flagged");

        var parent = new VisualModelBone { Index = 2, Position = new(1, 2, 3) };
        var child = new VisualModelBone { Index = 3, ParentIndex = 2, Position = new(1, 2.08f, 3) };
        var pose = new BphyssbPoseBone(3, 2, default, new(0, 0, 0, -1));
        Require(BotwCompatibility.RestDifference(pose, child, parent, out var t, out _, out var d, out var angle)
            && Math.Abs(d - .08f) < 1e-5 && angle == 0, "Rest comparison ignored parent space or quaternion sign");
        Require(!BotwCompatibility.RestDifference(pose with { Translation = t }, child, parent, out _, out _, out _, out _),
            "Equivalent pose flagged");
    }

    public static void Run(string output)
    {
        SkeletonNames();
        Compatibility();
        var folder = Path.Combine(output, "conversion"); Directory.CreateDirectory(folder);
        foreach (var format in new[] { 0, 1, 2 })
        {
            var session = new EditorSession(); session.Load(Path.Combine(output, $"manual-{format}." + (format == 2 ? "bphcl" : "hkcl")));
            session.Edit((d, c) => { var p = d.GetParticleRows(c)[1]; p.Radius += .002f; d.UpdateParticleRows(c, [p]); });
            var before = session.Document.CaptureState(); var sourcePath = session.Path; var dirty = session.IsDirty; var undo = session.CanUndo;
            var conversion = new PhysicsConversion(session.Document, session.Path);
            Require(conversion.CanReviewBotw == (format == 2), "Wrong conversion direction for BotW review");
            if (format == 2) Require(conversion.ReviewBotwCompatibility(new()).Fixes.Count == 0, "Unrelated draft flagged");
            Require(conversion.SuggestedFileName == Path.GetFileNameWithoutExtension(session.Path) + conversion.Extension,
                "Conversion renamed the source instead of changing its extension");
            foreach (var platform in new[] { HkclPlatform.WiiU, HkclPlatform.Switch })
            {
                var file = Path.Combine(folder, $"manual-{format}-{platform}" + conversion.Extension);
                var result = conversion.Export(file, new(platform)); var check = new HkclService(); check.Load(file);
                Require(result.Entries == 1 && check.GetParticleRows(0).Count == session.Document.GetParticleRows(0).Count, "Converted draft count mismatch");
                Require(check.IsBphcl == (format != 2), "Converted draft format mismatch");
                if (format == 2) Require(HkclService.DetectHkclPlatform(file) == platform, "Converted HKCL has the wrong platform header");
                Require(Math.Abs(check.GetParticleRows(0)[1].Radius - session.Document.GetParticleRows(0)[1].Radius) < 1e-6, "Conversion ignored unsaved edits");
                var reverse = new PhysicsConversion(check, file); var back = Path.Combine(folder, $"back-{format}-{platform}" + reverse.Extension);
                reverse.Export(back, new(platform)); var restored = new HkclService(); restored.Load(back);
                Require(restored.GetParticleRows(0).Count == session.Document.GetParticleRows(0).Count, "Reverse conversion lost particles");
                var existing = SHA256.HashData(File.ReadAllBytes(file));
                var stale = new BotwCompatibilityFix(BotwFixKind.CollisionRadius, 0, "Unknown", "Old value");
                try { conversion.Export(file, new(platform, BotwFixes: [stale])); throw new Exception("Stale adjustment accepted"); }
                catch (InvalidOperationException) { }
                Require(existing.SequenceEqual(SHA256.HashData(File.ReadAllBytes(file))), "Rejected adjustment replaced output");
                try { conversion.Export(file, new(platform, new Dictionary<int, float> { [0] = float.NaN })); throw new Exception("Invalid scales accepted"); }
                catch (ArgumentException) { }
                Require(existing.SequenceEqual(SHA256.HashData(File.ReadAllBytes(file))), "Failed export replaced existing output");
            }
            Require(session.Document.CaptureState() == before && session.Path == sourcePath && session.IsDirty == dirty && session.CanUndo == undo, "Conversion mutated editor state");
            Require(!Directory.EnumerateFiles(folder, ".conversion-*").Any(), "Conversion left temporary files");
        }
        var profiled = new EditorSession(); profiled.New("Hire_006_Havok", 2);
        var profilePath = Path.Combine(folder, "Armor_006_Head.bphcl"); profiled.Save(profilePath);
        var profileConversion = new PhysicsConversion(profiled.Document, profilePath);
        Require(new PhysicsConversion(profiled.Document).SuggestedFileName == "Physics.hkcl", "Untitled conversion name is invalid");
        Require(new PhysicsConversion(profiled.Document, "name_converted.bphcl").SuggestedFileName == "name_converted.hkcl", "Conversion stripped part of a user filename");
        Require(profileConversion.Scales.Single().DefaultMassScale > 9.9f && profileConversion.Scales.SequenceEqual(profiled.Document.GetBphclConversionScaleSuggestions()), "Measured filename profile was lost in conversion snapshot");
        var native = Path.Combine(output, "fixture-Armor_1106_RaulSkin_Upper.bphcl");
        if (File.Exists(native))
        {
            var d = new HkclService(); d.Load(native); var original = d.CaptureState(); var conversion = new PhysicsConversion(d, native);
            Require(conversion.Scales.SequenceEqual(d.GetBphclConversionScaleSuggestions()), "Snapshot lost conversion profile identity");
            if (conversion.FidelityWarnings.Count > 0)
            {
                var warningDialog = new ConversionWindow(conversion, HkclPlatform.WiiU) { Width = 760, Height = 470 };
                warningDialog.Show(); Dispatcher.UIThread.RunJobs();
                var warning = warningDialog.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "ConversionFidelityWarnings");
                Require(warning.Text == string.Join("\n\n", conversion.FidelityWarnings) && warning.Bounds.Width <= 720 && warning.Bounds.Height > 0,
                    "Conversion fidelity warning missing or clipped horizontally");
                using (var image = warningDialog.CaptureRenderedFrame()!) image.Save(Path.Combine(output, "conversion-fidelity.png"));
                warningDialog.Close();
            }
            foreach (var platform in new[] { HkclPlatform.WiiU, HkclPlatform.Switch })
            {
                var path = Path.Combine(folder, "native-" + platform + ".hkcl"); var result = conversion.Export(path, new(platform));
                Require(result.Entries == d.GetClothSummaries().Count, "Native conversion lost cloths");
            }
            Require(d.CaptureState() == original, "Native conversion changed source");
        }
        else Console.WriteLine("SKIP: optional native BPHCL conversion fixture.");
        var helper = Path.Combine(output, "fixture-Npc_Zelda_AncientHyrule.bphhb");
        if (File.Exists(helper))
        {
            var d = new HkclService(); d.Load(helper); var original = d.CaptureState(); var hash = SHA256.HashData(File.ReadAllBytes(helper));
            var first = Path.Combine(folder, "helper.bphyssb"); var second = Path.Combine(folder, "helper.bphhb");
            new PhysicsConversion(d, helper).Export(first, new()); var converted = new HkclService(); converted.Load(first);
            Require(converted.IsBphyssb && converted.GetSidecarDriverGroups().Count > 0, "Helper-to-support conversion failed");
            new PhysicsConversion(converted, first).Export(second, new()); var restored = new HkclService(); restored.Load(second);
            Require(restored.IsBphhb && restored.GetSidecarDriverGroups().Count == d.GetSidecarDriverGroups().Count, "Support-to-helper conversion failed");
            Require(d.CaptureState() == original && hash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(helper))), "Helper conversion changed source");
        }
        else Console.WriteLine("SKIP: optional helper conversion fixture.");
        RunUi(output);
        Console.WriteLine("PASS: cloth conversion both directions/platforms, helper round-trips, snapshot/undo isolation, failure preservation, scale dialog validation and cancellation.");
    }
    private static void RunUi(string output)
    {
        var window = new MainWindow(graphics: false); window.Show(); Dispatcher.UIThread.RunJobs();
        var fileButton = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "FileMenu");
        var button = fileButton.ContextMenu!.Items.OfType<MenuItem>().Single(b => b.Name == "ConvertPhysics");
        Require(!button.IsEnabled, "Empty document conversion enabled");
        window.LoadPath(Path.Combine(output, "manual-2.bphcl")); Dispatcher.UIThread.RunJobs();
        Require(button.IsEnabled && Equals(button.Header, "Convert to..."), "BPHCL conversion menu missing");
        var before = window.Session.Document.CaptureState();
        button.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "BotW HKCL")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Dispatcher.UIThread.RunJobs();
        var dialog = (ConversionWindow)window.OwnedWindows.Single();
        T Find<T>(string name) where T : Control => dialog.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
        Require(Find<ComboBox>("ConversionPlatform").SelectedIndex == (DesktopPreferences.Load().ConversionPlatform == HkclPlatform.Switch ? 1 : 0),
            "Conversion used the document platform instead of the saved output preference");
        Find<TextBox>("ConversionMass0").Text = "NaN"; Dispatcher.UIThread.RunJobs();
        Require(!Find<Button>("ConfirmConversion").IsEnabled, "Invalid conversion scale enabled");
        Find<Button>("ConversionDefaults").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
        Require(Find<Button>("ConfirmConversion").IsEnabled, "Scale reset failed");
        dialog.Width = 760; dialog.Height = 470; Dispatcher.UIThread.RunJobs(); using (var image = dialog.CaptureRenderedFrame()!) image.Save(Path.Combine(output, "conversion-dialog.png"));
        var diagnostics = Find<TextBlock>("ConversionDiagnostics0");
        var right = diagnostics.TranslatePoint(new Avalonia.Point(diagnostics.Bounds.Width, 0), dialog)!.Value.X;
        Require(right <= dialog.ClientSize.Width - 15, "Conversion diagnostics clipped at compact width");
        dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Cancel")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
        Require(!window.OwnedWindows.Any() && window.Session.Document.CaptureState() == before && !window.Session.IsDirty, "Canceled conversion changed source");
        var job = new PhysicsConversion(window.Session.Document, window.Session.Path); dialog = new ConversionWindow(job, HkclPlatform.WiiU);
        var task = dialog.ShowDialog<PhysicsConversionOptions?>(window); Dispatcher.UIThread.RunJobs();
        Require(Find<Button>("ReviewBotwCompatibility").IsEnabled, "BotW review unavailable");
        Find<ComboBox>("ConversionPlatform").SelectedIndex = 1; Find<TextBox>("ConversionMass0").Text = "2";
        Find<TextBox>("ConversionConstraint0").Text = "0.5"; Find<Button>("ConfirmConversion").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
        Require(task.IsCompletedSuccessfully && task.Result is { Platform: HkclPlatform.Switch } o && o.BotwFixes?.Count == 0 && o.MassScales![0] == 2 && o.ConstraintScales![0] == .5f, "Scale/platform values not returned");
        window.LoadPath(Path.Combine(output, "manual-0.hkcl")); window.ShowEditor(); Dispatcher.UIThread.RunJobs();
        Require(button.IsEnabled && Equals(button.Header, "Convert to...") &&
            button.Items.OfType<MenuItem>().Select(i => i.Header).SequenceEqual(new[] { "TotK BPHCL", "OoT BPHCL (experimental)" }), "HKCL conversion menu wrong");
        window.ToggleSimulation(); Require(!button.IsEnabled, "Simulation allows conversion"); window.StopSimulation(); Require(button.IsEnabled, "Stop failed to restore conversion");
        window.Width = 980; window.Height = 640; Dispatcher.UIThread.RunJobs(); using (var image = window.CaptureRenderedFrame()!) image.Save(Path.Combine(output, "conversion-toolbar-980.png"));
        window.Close();
    }
}
