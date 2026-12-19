using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HKCLTool;
using PhysicsTool.Core;
using PhysicsTool.Desktop;
using System.Numerics;

internal static class CollisionChecks
{
    internal static void Native(string output, string[] paths)
    {
        Directory.CreateDirectory(output);
        for (var i = 0; i < paths.Length; i++)
        {
            var path = paths[i]; var original = System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path));
            var meshes = BotwCollisionFileImporter.Import(path); Require(meshes.Count > 0 && meshes.All(m => m.Vertices.All(TotkPolytopeBuilder.Finite)), "Native collision is empty/nonfinite");
            var window = new CollisionWindow(false); window.Show(); Await(window.LoadPathAsync(path, false));
            Require(window.Viewport.Model?.Meshes.Count == meshes.Count, "Native collision preview missing geometry");
            using (var frame = window.CaptureRenderedFrame()!) frame.Save(Path.Combine(output, "native-" + i + ".png"));
            window.Close();
            Require(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)).SequenceEqual(original), "Native source changed");
            Console.WriteLine($"PASS: {Path.GetFileName(path)}: {meshes.Count} meshes, {meshes.Sum(m => m.TriangleCount)} triangles, {BotwCollisionFileImporter.DetectPlatform(path)}.");
        }
    }
    private static void Require(bool value, string message) { if (!value) throw new Exception(message); }
    private static void Await(Task task)
    {
        var started = DateTime.UtcNow;
        while (!task.IsCompleted) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); if ((DateTime.UtcNow - started).TotalSeconds > 120) throw new TimeoutException("Collision test timed out"); }
        task.GetAwaiter().GetResult(); Dispatcher.UIThread.RunJobs();
    }
    private static void ActorPackSave(string dump,string folder)
    {
        const string name="TwnObj_Village_HatenoTailorChest_A_01", table="System/Resource/ResourceSizeTable.product.srsizetable";
        string relative=$"Actor/Pack/{name}.sbactorpack";
        string overlay=Path.Combine(folder,"actor-mod-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(overlay); File.WriteAllText(Path.Combine(overlay,"rules.txt"),"[Definition]");
        var sources=new BotwMapSources(BotwMapSources.FindRoots(dump));
        var source=sources.Read(relative)!;
        var original=BotwPlacementCollision.ReadActor(sources,name,default).Meshes;
        var session=new BotwActorCollisionSave(name,dump,overlay,source);
        var stale=new BotwActorCollisionSave(name,dump,overlay,source);
        var first=original.Where((_,i)=>i!=2).ToArray();
        var window=new CollisionWindow(false); window.Show(); var editor=(CollisionView)window.Content!;
        Await(editor.LoadActorGeometry(name,new(original,1,false),session,null));
        window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        var rows=window.GetVisualDescendants().OfType<ListBox>().Single(r=>r.Name=="CollisionMeshes");
        string member=$"Actor/Physics/{name}.bphysics";
        var authored=BotwSarcArchive.Parse(source.Bytes);
        CheckBox NoClimb() => window.GetVisualDescendants().OfType<CheckBox>().Single(c=>c.Name=="CollisionNoClimb");
        string? Code(BotwSarcArchive arc,int index) => Shape(arc,index).Find("wall_code")?.AsString();
        rows.SelectedIndex=3;
        bool initial=Code(authored,3)=="NoClimb";
        Require(NoClimb().IsChecked==initial,"Checkbox did not read the authored wall code");
        var ready=editor.PreviewReady;
        NoClimb().IsChecked=!initial;
        rows.SelectedIndex=2;
        Require(NoClimb().IsChecked==(Code(authored,2)=="NoClimb") && ReferenceEquals(ready,editor.PreviewReady),"Wall edit affected another row or rebuilt geometry");
        rows.ContainerFromIndex(2)!.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked=false;
        Require(editor.Viewport.HiddenMeshes.SetEquals([2]),"Chest shape not hidden");
        void SaveActor()
        {
            var saving=editor.Save(false); Dispatcher.UIThread.RunJobs();
            var confirm=window.OwnedWindows.Single(w=>w.Title=="Save actor collision");
            confirm.Close(true); Await(saving);
        }
        SaveActor();
        var written=BotwPlacementCollision.ReadActorPack(BotwSarcArchive.Open(session.Destination),name,default);
        Require(written.Meshes.Count==7 && written.Meshes[2].Vertices.ToHashSet().SetEquals(original[2].Vertices),
            "Hiding a chest shape removed it from the saved actor pack");
        var edited=BotwSarcArchive.Open(session.Destination);
        for(int i=0;i<7;i++)
        {
            Require(Code(edited,i)==(i==3 ? initial ? "None" : "NoClimb" : Code(authored,i)), "Incorrect saved wall code for shape "+i);
            foreach(var key in new[]{"material","sub_material","floor_code"})
                Require(Shape(edited,i).Find(key)?.AsString()==Shape(authored,i).Find(key)?.AsString(),"Wall edit changed "+key);
        }
        editor.DeleteSelected(); Await(editor.PreviewReady); SaveActor(); window.Close();
        Require(Code(BotwSarcArchive.Open(session.Destination),2)==Code(edited,3),"Wall edit moved to the wrong shape after deletion");
        var active=new BotwMapSources(BotwMapSources.ModRoots(overlay).Concat(sources.Roots));
        var reread=BotwPlacementCollision.ReadActor(active,name,default);
        Require(reread.Meshes.Count==6 && reread.Meshes[2].Vertices.ToHashSet().SetEquals(original[3].Vertices),"Wrong shape removed from overlay");
        var reopened=new BotwActorCollisionSave(name,dump,overlay,active.Read(relative)!);
        window=new CollisionWindow(false); window.Show(); editor=(CollisionView)window.Content!;
        Await(editor.LoadActorGeometry(name,reread,reopened,null)); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        window.GetVisualDescendants().OfType<ListBox>().Single(r=>r.Name=="CollisionMeshes").SelectedIndex=2;
        Require(NoClimb().IsChecked==!initial,"Reopened editor lost the saved wall code");
        NoClimb().IsChecked=initial; SaveActor(); window.Close();
        Require(Code(BotwSarcArchive.Open(reopened.Destination),2)==(initial ? "NoClimb" : "None"),"Reverse edit not saved");
        reopened.Save([original[6]],[new(5)]);
        var pack=File.ReadAllBytes(session.Destination);
        try { stale.Save(first,[new(0),new(1),new(3),new(4),new(5),new(6)]); throw new Exception("Stale actor write accepted"); } catch(IOException) { }
        Require(pack.SequenceEqual(File.ReadAllBytes(session.Destination)) && source.Bytes.SequenceEqual(File.ReadAllBytes(source.Path)), "Stale write changed mod or dump");
        var before=BotwSarcArchive.Parse(source.Bytes); var after=BotwSarcArchive.Parse(pack);
        Require(before.Entries.Count==after.Entries.Count && before.Entries.Where(e=>e.Name!=member).All(e=>before.Read(e).Span.SequenceEqual(after.Read(after.Entries.Single(a=>a.Name==e.Name)).Span)),"Unrelated pack entries changed");
        AampReadObject Shape(BotwSarcArchive arc,int i)=>BotwAampReader.Read(arc.Read(arc.Entries.Single(e=>e.Name==member)).ToArray()).Root
            .FindChild("ParamSet")!.FindChild("RigidBodySet")!.Children.Single().Children.Single().Objects.Where(o=>o.Find("shape_type")!=null).ElementAt(i);
        foreach(string key in new[]{"wall_code","floor_code","sub_material"})
            Require(Shape(before,6).Find(key)!.AsString()==Shape(after,0).Find(key)!.AsString(),"Lost authored "+key);
        Require(active.Read(table)!=null,"Missing resource size table");
        Console.WriteLine("PASS: per-shape NoClimb toggle, reopen, reverse edit, actor pack override, repeat save, shape metadata, stale-write refusal and dump isolation.");
    }
    private static void PedestalSave(string mod,string dump,string folder)
    {
        const string actor="TwnObj_GoddessSwordBase_A_01";
        var overlay=Path.Combine(folder,"pedestal-"+Guid.NewGuid().ToString("N"));
        var relative=$"Actor/Pack/{actor}.sbactorpack";
        var pack=Path.Combine(overlay,"content",relative);
        const string infoRel="content/Actor/ActorInfo.product.sbyml";
        Directory.CreateDirectory(Path.GetDirectoryName(pack)!);
        File.WriteAllText(Path.Combine(overlay,"rules.txt"),"[Definition]");
        var original=File.ReadAllBytes(Path.Combine(mod,"content",relative));
        File.WriteAllBytes(pack,original);
        string infoPath=Path.Combine(overlay,infoRel);
        if(File.Exists(Path.Combine(mod,infoRel))) File.Copy(Path.Combine(mod,infoRel),infoPath);
        var infoBefore=File.Exists(infoPath)?File.ReadAllBytes(infoPath):null;
        const string table="content/System/Resource/ResourceSizeTable.product.srsizetable";
        if(File.Exists(Path.Combine(mod,table)))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(overlay,table))!);
            File.Copy(Path.Combine(mod,table),Path.Combine(overlay,table));
        }
        var sources=new BotwMapSources([Path.Combine(overlay,"content")]);
        var model=Path.Combine(mod,"content","Model",actor+".sbfres");
        Require(!BotwPlacementCollision.UsesPlacementBake(sources,actor),"Pedestal routed to baked collision");
        foreach (bool precise in new[]{false,true,false})
        {
            var session=new BotwActorCollisionSave(actor,dump,overlay,sources.Read(relative)!);
            var geometry=BotwPlacementCollision.ReadActor(sources,actor,default);
            var window=new CollisionWindow(false); window.Show(); var editor=(CollisionView)window.Content!;
            Await(editor.LoadActorGeometry(actor,geometry,session,null)); window.UpdateLayout();
            ComboBox Combo(string name)=>window.GetVisualDescendants().OfType<ComboBox>().Single(c=>c.Name==name);
            Require(Combo("CollisionTarget").SelectedIndex==4,"Missing actor target for pedestal");
            Combo("CollisionGenerationMode").SelectedIndex=precise?1:0;
            Await(editor.LoadPathAsync(model,true,generate:true));
            var saving=editor.Save(false); Dispatcher.UIThread.RunJobs();
            var confirm=window.OwnedWindows.SingleOrDefault(w=>w.Title=="Save actor collision");
            string Status()=>window.GetVisualDescendants().OfType<TextBlock>().Single(t=>t.Name=="CollisionStatus").Text??"";
            Require(confirm!=null,"No direct save confirmation: "+Status());
            confirm!.Close(true); Await(saving);
            Require(Status().StartsWith("Saved actor collision"),Status());
            window.Close();
            var reopened=BotwPlacementCollision.ReadActor(sources,actor,default);
            var saved=BotwSarcArchive.Open(pack);
            var physics=saved.Read(saved.Entries.Single(e=>e.Name.EndsWith(".bphysics"))).ToArray();
            var set=BotwAampReader.Read(physics).Root.FindChild("ParamSet")!.FindChild("RigidBodySet")!.Children.Single();
            var header=set.Objects.Single(o=>o.Find("type")!=null);
            Require(header.Find("type")!.AsString()==(precise?"from_resource":"from_shape_type"),"Wrong runtime body source");
            if(precise) Require(saved.Entries.Single(e=>e.Name=="Physics/RigidBody/"+header.Find("setup_file_path")!.AsString()).Offset%16==0,"Misaligned HKRB");
            else Require(header.Find("setup_file_path")==null && set.Children.Single().Objects.Any(o=>o.Find("vertex_num")?.AsInt32()==8),"Simple box depends on external geometry");
            int triangles=reopened.Meshes.Sum(m=>m.TriangleCount);
            Require(!reopened.Partial && (precise ? triangles>12 : triangles==12),"Unexpected pedestal geometry");
            Console.WriteLine($"PASS: Skyward Sword pedestal {(precise?"Precise":"Simple")} saved to scratch actor and reopened: {triangles} triangles.");
            if(!precise && !Directory.Exists(Path.Combine(overlay,"simple")))
            {
                var snapshot=Directory.CreateDirectory(Path.Combine(overlay,"simple")).FullName;
                File.Copy(pack,Path.Combine(snapshot,Path.GetFileName(pack)));
                File.Copy(Path.Combine(overlay,table),Path.Combine(snapshot,Path.GetFileName(table)));
            }
        }
        var before=BotwSarcArchive.Parse(original); var after=BotwSarcArchive.Open(pack);
        Require(before.Entries.Where(e=>!e.Name.EndsWith(".bphysics") && e.Name!=$"Physics/RigidBody/{actor}/{actor}_PhysicsTool.hkrb").All(e=>before.Read(e).Span.SequenceEqual(after.Read(after.Entries.Single(a=>a.Name==e.Name)).Span)),"Unrelated actor entries changed");
        Require(infoBefore==null ? !File.Exists(infoPath) : infoBefore.SequenceEqual(File.ReadAllBytes(infoPath)),"Unchecked profile option modified ActorInfo");
        var last=new BotwActorCollisionSave(actor,dump,overlay,sources.Read(relative)!);
        if(last.RuntimeProfile is {} next)
        {
            var window=new CollisionWindow(false); window.Show(); var editor=(CollisionView)window.Content!;
            Await(editor.LoadActorGeometry(actor,BotwPlacementCollision.ReadActor(sources,actor,default),last,null));
            var pending=editor.Save(false); Dispatcher.UIThread.RunJobs();
            var dialog=window.OwnedWindows.Single(w=>w.Title=="Save actor collision");
            var toggle=dialog.GetVisualDescendants().OfType<CheckBox>().Single(c=>c.Name=="EnableRuntimeCollision");
            Require(toggle.IsChecked==false,"Runtime profile must be opt-in"); toggle.IsChecked=true;
            dialog.Close(true); Await(pending); window.Close();
            var reloaded=new BotwActorCollisionSave(actor,dump,overlay,sources.Read(relative)!);
            var ai=BymlLibrary.Byml.FromBinary(BotwMapDocument.Decode(File.ReadAllBytes(infoPath))).GetMap()["Actors"].GetArray();
            Require(ai.Single(a=>a.GetMap()["name"].GetString()==actor).GetMap()["profile"].GetString()==next &&
                reloaded.Profile==next && reloaded.RuntimeProfile==null,"Profile choice did not persist in both resources");
            Console.WriteLine($"PASS: opt-in changed ActorLink and ActorInfo to {next}; unchecked saves preserved ActorInfo.");
        }
    }
    internal static void Run(string output)
    {
        var folder = Path.Combine(output, "collision"); Directory.CreateDirectory(folder);
        if(Environment.GetEnvironmentVariable("PHYSICSTOOL_PEDESTAL_MOD") is {} mod &&
           Environment.GetEnvironmentVariable("PHYSICSTOOL_PEDESTAL_DUMP") is {} game)
            PedestalSave(mod,game,folder);
        if (Environment.GetEnvironmentVariable("PHYSICSTOOL_ACTOR_SAVE_FIXTURE") is {} dump) ActorPackSave(dump,folder);
        var source = new BotwCollisionMesh { Name = "Wood test", Vertices = [Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ], Indices = [0,2,1,0,1,3,0,3,2,1,2,3] };
        var modelPath = Path.Combine(folder, "source.dae"); BotwCollisionExporter.Export([source], modelPath);
        var original = File.ReadAllBytes(modelPath);
        foreach (var target in Enum.GetValues<CollisionOutput>())
        {
            var settings = new CollisionSettings(target, 2, new(3,4,5), true, false, "CollisionBody");
            var preview = CollisionWorkflow.Prepare([source], settings);
            Require(preview.Meshes.SelectMany(m => m.Vertices).ToHashSet().SetEquals(source.Vertices.Select(v => new Vector3(v.X, v.Z, -v.Y) * 2 + settings.Offset)), "Preview transform differs from source settings");
            var path = Path.Combine(folder, target + CollisionWorkflow.Extension(settings));
            CollisionWorkflow.Write(preview, settings, path, modelPath);
            var reloaded = target == CollisionOutput.TotkPolytope ? TotkPolytopeImporter.Import(path) : BotwCollisionFileImporter.Import(path);
            var expected = preview.Meshes.SelectMany(m => m.Vertices).ToArray(); var actual = reloaded.SelectMany(m => m.Vertices).ToArray();
            Require(Vector3.Distance(expected.Aggregate(Vector3.Min), actual.Aggregate(Vector3.Min)) < .01f && Vector3.Distance(expected.Aggregate(Vector3.Max), actual.Aggregate(Vector3.Max)) < .01f, "Generated collision bounds differ from preview: " + target);
            if (target is CollisionOutput.WiiUActor or CollisionOutput.SwitchActor) Require(HkclService.DetectHkclPlatform(path) == (target == CollisionOutput.SwitchActor ? HkclPlatform.Switch : HkclPlatform.WiiU), "HKRB output platform incorrect");
            if (target == CollisionOutput.WiiUStatic)
            {
                var compressed = settings with { Compress = true }; var compressedPath = Path.Combine(folder, "compressed.shksc");
                CollisionWorkflow.Write(preview, compressed, compressedPath, modelPath); Require(BotwCollisionFileImporter.Import(compressedPath).Count > 0, "Compressed HKSC cannot reopen");
            }
        }
        Require(File.ReadAllBytes(modelPath).SequenceEqual(original), "Collision source modified");
        Require(source.Vertices[0] == Vector3.Zero && source.Material == BotwCollisionMaterials.Default, "Preview mutated source mesh");
        var polySettings = new CollisionSettings(CollisionOutput.TotkPolytope, 1, Vector3.Zero, false, false, "");
        var hull = CollisionWorkflow.Prepare([source], polySettings);
        foreach (var extension in new[] { ".dae", ".fbx" })
        {
            var path = Path.Combine(folder, "export" + extension); CollisionWorkflow.Write(hull, polySettings, path, modelPath, true);
            Require(BotwCollisionMeshImporter.Import(path).Count > 0, "Mesh export cannot reopen");
        }
        try { CollisionWorkflow.Write(hull, polySettings, modelPath, modelPath, true); throw new Exception("Source overwrite accepted"); } catch (InvalidOperationException) { }
        try { CollisionWorkflow.Prepare([source], polySettings with { Scale = 0 }); throw new Exception("Zero scale accepted"); } catch (ArgumentException) { }
        Require(File.ReadAllBytes(modelPath).SequenceEqual(original), "Rejected operation changed source");
        var window = new CollisionWindow(false); window.Show(); Dispatcher.UIThread.RunJobs();
        T Find<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
        Require(!Find<Button>("CollisionGenerate").IsEnabled, "Generate enabled before import");
        Await(window.LoadPathAsync(modelPath, true));
        Require(window.Viewport.Model != null && Find<Button>("CollisionGenerate").IsEnabled, "Collision import/preview failed: " + Find<TextBlock>("CollisionStatus").Text);
        Require(window.Viewport.Wireframe && !window.GetVisualDescendants().OfType<Expander>().Any(), "Expected wireframe and inline settings");
        var rows = Find<ListBox>("CollisionMeshes"); rows.SelectedIndex = -1;
        var viewport = window.Viewport;
        var point = viewport.TranslatePoint(viewport.Project(new Vector3(.25f,.25f,.25f)),window)!.Value;
        window.MouseDown(point,MouseButton.Left); window.MouseUp(point,MouseButton.Left); Dispatcher.UIThread.RunJobs();
        Require(rows.SelectedIndex == 0, "Picking the mesh did not select its row");
        int GoldPixels()
        {
            using var image = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)viewport.Bounds.Width,(int)viewport.Bounds.Height));
            var stack = (Grid)viewport.Parent!;
            image.Render(stack);
            using var stream = new MemoryStream(); image.Save(stream); stream.Position = 0;
            using var bitmap = SkiaSharp.SKBitmap.Decode(stream);
            return bitmap.Pixels.Count(c => c.Red > 245 && c.Green is > 200 and < 225 && c.Blue < 10);
        }
        int marked = GoldPixels();
        rows.SelectedIndex = -1;
        Require(marked >= 100 && GoldPixels() == 0, "Selected edges were not colored or remained after deselecting");
        var check = rows.GetVisualDescendants().OfType<CheckBox>().Single();
        var cached = viewport.Model;
        var ready = ((CollisionView)window.Content!).PreviewReady;
        check.IsChecked=false;
        Require(viewport.HiddenMeshes.SetEquals([0]) && Find<Button>("CollisionGenerate").IsEnabled && viewport.ModelItemPicker!(new(.25f,.25f,5),-Vector3.UnitZ)==null, "Hiding the last mesh broke viewport isolation or disabled Save");
        check.IsChecked=true;
        Require(viewport.HiddenMeshes.Count==0 && ReferenceEquals(ready,((CollisionView)window.Content!).PreviewReady) && ReferenceEquals(cached,viewport.Model),"Visibility rebuilt geometry");
        rows.SelectedIndex = 0;
        Find<NumericUpDown>("CollisionScale").Text = "2";
        Require(!Find<Button>("CollisionGenerate").IsEnabled, "Stale collision can be exported");
        Await(((CollisionView)window.Content!).PreviewReady); Require(window.Viewport.Model!.BoundsMaximum.X == 2, "Live scale update failed");
        Find<ComboBox>("CollisionTarget").SelectedIndex = 3; Await(window.PrepareAsync());
        Require(window.Viewport.Model != null && Find<Button>("CollisionGenerate").IsEnabled, "Hull preview failed");
        var file = Path.Combine(folder, "ui.bgyml"); Await(window.WriteAsync(file)); Require(File.Exists(file), "UI export failed");
        var loaded = window.Viewport.Model;
        Await(window.LoadPathAsync(Path.Combine(folder, "missing.hkrb"), false)); Require(ReferenceEquals(loaded, window.Viewport.Model), "Failed import destroyed existing preview");
        
        foreach (var size in new[] { (1180,780), (900,600) })
        {
            window.Width = size.Item1; window.Height = size.Item2; Dispatcher.UIThread.RunJobs();
            using var frame = window.CaptureRenderedFrame()!; frame.Save(Path.Combine(folder, "workspace-" + size.Item1 + ".png"));
        }
        var tools = (CollisionView)window.Content!;
        tools.DeleteSelected(); Await(tools.PreviewReady);
        Require(window.Viewport.Model == null && !Find<Button>("CollisionGenerate").IsEnabled && Find<ListBox>("CollisionMeshes").ItemCount == 0,"Deleted mesh remained visible/exportable");
        var other=new BotwCollisionMesh { Name="Other", Vertices=source.Vertices.Select(v=>v+3*Vector3.UnitX).ToArray(),Indices=source.Indices };
        var two=Path.Combine(folder,"two.bgyml");
        TotkPolytopeBuilder.Write(TotkPolytopeBuilder.Create([source,other],1,Vector3.Zero,false),two);
        Await(window.LoadPathAsync(two,false)); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        var boxes=rows.GetVisualDescendants().OfType<CheckBox>().ToArray();
        Require(boxes.Length==2,"Expected two collision mesh rows");
        boxes[0].IsChecked=false;
        var all=Path.Combine(folder,"with-hidden.bgyml"); Await(window.WriteAsync(all));
        Require(TotkPolytopeImporter.Import(all).Count==2 && viewport.Model!.Meshes.Count==2,"Hidden shape lost during export");
        window.Close();
        var main = new MainWindow(graphics: false); main.Show();
        foreach (var extension in new[] { ".fbx", ".dae", ".obj", ".glb", ".anim" })
        {
            try { Await(main.LoadModelPathAsync("test" + extension)); throw new Exception("Non-BFRES model import accepted"); } catch (NotSupportedException) { }
            try { Await(main.LoadAnimationPathAsync("test" + extension)); throw new Exception("Non-BFRES animation import accepted"); } catch (NotSupportedException) { }
        }
        main.Close();
        Console.WriteLine("PASS: collision targets, transformed preview/output bounds, both HKRB platforms, compressed HKSC, polytope, DAE/FBX export, source isolation, invalidation, failure recovery, compact UI and BFRES-only entry points.");
    }
}
