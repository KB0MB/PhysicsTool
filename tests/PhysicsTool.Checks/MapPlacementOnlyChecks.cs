using System.Numerics;
using System.Security.Cryptography;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BymlLibrary;
using HKCLTool;
using PhysicsTool.Core;
using PhysicsTool.Desktop;
using Revrs;

internal static class MapPlacementOnlyChecks
{
    internal static void Run(string output, string? nativeRoot)
    {
        string root = Path.Combine(output, "fixture-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(root, "Banc/NormalStage/Test_Static.bcett.byml");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Byml.FromText("""
            Actors:
            - {Gyaml: Test, Hash: !ul 1, Translate: [1.0, 2.0, 3.0], Dynamic: {Unknown: KeepMe}}
            - {Gyaml: Linked, Hash: !ul 2, Links: [{Dst: !ul 3, Name: Reference}]}
            - {Gyaml: Target, Hash: !ul 3}
            - {Gyaml: RailActor, Hash: !ul 4, Rails: []}
            - {Gyaml: GroundControlActor_SimpleMoveTo, Hash: !ul 5, Phive: {Placement: {GroupID: 8, GroupGUID: !ul 77}}}
            - {Gyaml: FldObj_Tar_MergeParts_A_01, Hash: !ul 6}
            UnknownRoot: {Keep: 57}
            """).ToBinary(Endianness.Little, 7));
        string companion = path.Replace("_Static", "_Dynamic");
        File.WriteAllBytes(companion, Byml.FromText("Rails: []").ToBinary(Endianness.Little, 7));
        var original = File.ReadAllBytes(path); var paired = File.ReadAllBytes(companion);
        var assets = ShrineSceneAssets.Load(path, root);
        var mesh = new VisualModelMesh { Name = "0:Test/mesh", Vertices = [1,2,3,0,1,0,0,0, 2,2,3,0,1,0,1,0, 1,3,3,0,1,0,0,1], Indices = [0,1,2] };
        assets.Model.Meshes.Add(mesh); assets.Model.TriangleCount++;
        var editor = new ShrinePlacementEditor(assets, root);
        Require(editor.EditRestriction(0) != null, "Unconfirmed missing-collision edit enabled");
        var active = new ShrinePlacementEditor(assets with { ActiveRigidBodies = ["Test","RailActor"] }, root);
        Require(active.EditRestriction(0) == null && active.EditRestriction(3) != null && active.EditRestriction(2) != null,
            "Actor-owned collision must not unlock rails or unknown actors");
        active.Move(0,new(2,3,4));
        Require(active.EditRestriction(2) != null && !active.PlacementOnly, "Moving an active object unlocked the entire scene");
        active.SetPlacementOnly(true);
        active.Undo();
        Require(active.Scene.Actors[0].LocalPosition == new Vector3(1,2,3), "Switching after an actor-only edit lost history");
        editor.SetPlacementOnly(true);
        Require(editor.EditRestriction(0) == null, "Placement-only transform still blocked");
        foreach (int blocked in new[] { 3,4,5 }) Require(editor.EditRestriction(blocked) != null, "Protected placement became editable");
        Require(editor.PopulationRestriction(1, true) != null && editor.PopulationRestriction(2, false) != null, "Linked population edit became enabled");
        Require(editor.GroundControlParameterRestriction(4) != null, "GroundControl ignored edit mode");
        var target = new ShrineTransform(new(8,9,10), new(.1f,.2f,.3f), new(1.2f));
        editor.SetTransform(0, target);
        Require(editor.Scene.Actors[0].LocalPosition == target.Position && !editor.Model.Meshes[0].Vertices.SequenceEqual(mesh.Vertices), "Placement/model did not move");
        try { editor.SetPlacementOnly(false); throw new Exception("Mode changed with editing history"); } catch (InvalidOperationException) { }
        editor.Undo(); Require(editor.Scene.Actors[0].LocalPosition == new Vector3(1,2,3), "Undo changed rest placement");
        editor.Redo(); Require(editor.Scene.Actors[0].LocalPosition == target.Position, "Redo lost transform");
        int copy = editor.Duplicate([0]).Single(); ulong hash = editor.Scene.Actors[copy].Hash;
        Require(hash != 1 && editor.Scene.Actors[copy].LocalPosition == target.Position, "Copy lost transform/identity");
        editor.Delete([copy]); editor.Undo();
        Require(editor.Scene.Actors.Last().Hash == hash, "Undo deletion lost copy");
        editor.Redo(); editor.Delete([0]); editor.Undo();
        string saved = editor.Save(output);
        string savedPath = Path.Combine(saved, "romfs", Path.GetRelativePath(root, path));
        var reopened = ShrineSceneDocument.Load(savedPath);
        Require(ShrineTransform.Local(reopened.Actors[0] with { LocalPosition = reopened.Actors[0].Position }) == target, "Saved transform drifted");
        var changed = Byml.FromBinary(File.ReadAllBytes(savedPath));
        var source = Byml.FromBinary(original);
        var changedActor = changed.GetMap()["Actors"].GetArray()[0].GetMap();
        var sourceActor = source.GetMap()["Actors"].GetArray()[0].GetMap();
        foreach (string field in new[] { "Translate", "Rotate", "Scale" })
            if (sourceActor.TryGetValue(field, out var value)) changedActor[field] = value; else changedActor.Remove(field);
        Require(changed.ToBinary(Endianness.Little, 7).SequenceEqual(source.ToBinary(Endianness.Little, 7)), "Unknown BANC data changed");
        Require(File.ReadAllBytes(Path.Combine(saved, "romfs", Path.GetRelativePath(root, companion))).SequenceEqual(paired), "Empty companion was altered");
        Require(!Directory.Exists(Path.Combine(saved, "romfs/Phive")), "Placement-only save wrote collision");
        Require(File.ReadAllBytes(path).SequenceEqual(original), "Original BANC changed");
        var adding = new ShrinePlacementEditor(assets, root); adding.SetPlacementOnly(true);
        var actorModel = new VisualModelData(); actorModel.Meshes.Add(mesh);
        int addedStatic = adding.AddActor("NewActor", path, new(20,30,40), actorModel);
        int addedDynamic = adding.AddActor("OtherActor", companion, new(50,60,70), new());
        ulong staticHash = adding.Scene.Actors[addedStatic].Hash, dynamicHash = adding.Scene.Actors[addedDynamic].Hash;
        Require(adding.EditRestriction(addedStatic) == null && adding.PopulationRestriction(addedStatic, true) == null, "New actor editing blocked");
        adding.Move(addedStatic, new(25,35,45));
        int newCopy = adding.Duplicate([addedStatic]).Single();
        Require(adding.Scene.Actors[newCopy].LocalPosition == new Vector3(25,35,45), "New actor duplicate lost its position");
        adding.Delete([newCopy]); adding.Undo(); adding.Redo();
        adding.Delete([addedDynamic]); adding.Undo();
        Require(adding.Scene.Actors.Any(a => a.Hash == dynamicHash), "Undo lost added dynamic actor");
        string addedOutput = adding.Save(output);
        var staticResult = ShrineSceneDocument.Load(Path.Combine(addedOutput, "romfs", Path.GetRelativePath(root,path)));
        var dynamicResult = ShrineSceneDocument.Load(Path.Combine(addedOutput, "romfs", Path.GetRelativePath(root,companion)));
        Require(staticResult.Actors.Single(a=>a.Hash==staticHash).Position == new Vector3(25,35,45), "Added Static actor did not roundtrip");
        Require(dynamicResult.Actors.Single().Hash == dynamicHash && dynamicResult.Actors.Single().Name == "OtherActor", "Added Dynamic actor did not roundtrip");
        Require(!Directory.Exists(Path.Combine(addedOutput,"romfs/Phive")), "Adding actors wrote collision");
        Require(File.ReadAllBytes(path).SequenceEqual(original) && File.ReadAllBytes(companion).SequenceEqual(paired), "Add changed source files");
        Console.WriteLine("PASS new Static/Dynamic actors, unique IDs, transforms, duplicate/delete, undo/redo and save/reopen without collision output.");
        Ui(path, output);
        if (nativeRoot != null)
        {
            Field(nativeRoot,output);
            string retreat = Path.Combine(nativeRoot,"Banc/MainField/Cave/Map_Fld_Zora_RetreatSet_B_01_Static.bcett.byml.zs");
            if (File.Exists(retreat))
            {
                var cave = Task.Run(() => ShrineSceneAssets.Load(retreat, nativeRoot)).GetAwaiter().GetResult();
                var chest = cave.Scene.Actors.Single(a => a.Hash == 0xe73c54e56200079bUL);
                var chestEdit = new ShrinePlacementEditor(cave, nativeRoot);
                var originalCollision = cave.Compound?.Snapshot();
                if (cave.Compound != null)
                {
                    Require(chestEdit.PopulationRestriction(chest.Index,true) != null, "Deleting a linked chest would leave a stale collision entry");
                    Require(!chestEdit.HasFieldChanges,"Opening cave modified collision");
                }
                Require(chest.Name == "TBox_Field_Wood" && !chestEdit.PlacementOnly && chestEdit.EditRestriction(chest.Index) == null,
                    "Retreat chest was blocked: " + chestEdit.EditRestriction(chest.Index));
                var destination = chest.LocalPosition + Vector3.UnitY;
                chestEdit.Move(chest.Index, destination);
                chestEdit.Undo();
                Require(chestEdit.Scene.Actors[chest.Index].LocalPosition == chest.LocalPosition, "Chest undo lost placement");
                chestEdit.Redo();
                Require(originalCollision == null || originalCollision.SequenceEqual(chestEdit.Compound!.Snapshot()), "Chest move changed cave collision");
                Require(!chestEdit.PlacementOnly && chestEdit.CanChangeEditMode, "Chest move changed edit mode or locked other edits");
                var folder = chestEdit.Save(output);
                var reopenedChest = ShrineSceneDocument.Load(Path.Combine(folder,"romfs",Path.GetRelativePath(nativeRoot,retreat)),[nativeRoot]);
                Require(reopenedChest.Actors.Single(a => a.Hash == chest.Hash).Position == destination &&
                    !Directory.Exists(Path.Combine(folder,"romfs/Phive")), "Chest save changed collision or lost placement");
                Console.WriteLine("PASS: Zora retreat chest with actor-owned collision, move/undo/redo/save/reopen.");
            }
            string nativePath = Path.Combine(nativeRoot, "Banc/MainField/F-4_Static.bcett.byml.zs");
            byte[] fingerprint = SHA256.HashData(File.ReadAllBytes(nativePath));
            var scene = ShrineSceneDocument.Load(nativePath, [nativeRoot]);
            var actors = scene.Actors.Select(a => a with { SourceScene = nativePath, SourceIndex = a.Index, LocalPosition = a.Position, WorldTransform = ShrineSceneAssets.Placement(a) }).ToList();
            var native = new ShrineSceneAssets(new(actors), new VisualModelData { SourcePath = nativePath }, null, null, [], 0);
            var edit = new ShrinePlacementEditor(native, nativeRoot); edit.SetPlacementOnly(true);
            var actor = edit.Scene.Actors.First(a => a.MergedPath.Length == 0 && edit.EditRestriction(a.Index) == null);
            edit.Move(actor.Index, actor.LocalPosition + Vector3.UnitY);
            string result = edit.Save(output);
            var check = ShrineSceneDocument.Load(Path.Combine(result, "romfs", Path.GetRelativePath(nativeRoot, nativePath)), [nativeRoot]);
            Require(check.Actors.Single(a => a.Hash == actor.Hash).Position == actor.LocalPosition + Vector3.UnitY, "Native compressed save lost position");
            Require(SHA256.HashData(File.ReadAllBytes(nativePath)).SequenceEqual(fingerprint), "Native source changed");
            string actorName = "Obj_TreeApple_A_M_01";
            var nativeModel = Task.Run(()=>ShrineSceneAssets.LoadModel(Path.Combine(nativeRoot,"Pack/Actor",actorName+".pack.zs"),nativeRoot,new(),[],default)).GetAwaiter().GetResult();
            Require(nativeModel.Meshes.Count > 0, "New actor model did not load");
            int placed = edit.AddActor(actorName, edit.AdditionSources.Single(p=>p.Contains("_Dynamic.")), actor.Position + Vector3.UnitX * 2, nativeModel);
            ulong placedHash = edit.Scene.Actors[placed].Hash;
            Require(edit.Model.Meshes.Any(m=>ShrineSceneAssets.MeshActorIndex(m)==placed), "Added native model was not assigned to its placement");
            result = edit.Save(output);
            string placedSource = edit.Scene.Actors[placed].SourceScene;
            var placedCheck = ShrineSceneDocument.Load(Path.Combine(result,"romfs",Path.GetRelativePath(nativeRoot,placedSource)),[nativeRoot]);
            Require(placedCheck.Actors.Single(a=>a.Hash==placedHash).Name==actorName, "Native Dynamic actor addition did not reopen");
            var compoundPath = Path.Combine(nativeRoot, "Phive/StaticCompoundBody/SmallDungeon/Dungeon004.Nin_NX_NVN.bphsc.zs");
            var compound = BphscDocument.Load(compoundPath); var bytes = compound.Snapshot();
            var collisionEditor = new ShrinePlacementEditor(assets with { Compound = compound, CompoundPath = compoundPath }, root);
            collisionEditor.SetPlacementOnly(true); collisionEditor.Move(0, new(4,5,6));
            Require(collisionEditor.Compound!.Snapshot().SequenceEqual(bytes), "Placement-only mode mutated collision");
            result = collisionEditor.Save(output);
            Require(!Directory.Exists(Path.Combine(result, "romfs/Phive")), "Unchanged BPHSC was exported in placement-only mode");
            string shrinePath = Path.Combine(nativeRoot, "Banc/SmallDungeon/Dungeon004_Static.bcett.byml.zs");
            var shrine = ShrineSceneDocument.Load(shrinePath, [nativeRoot]);
            var shrineActors = shrine.Actors.Select(a => a with { SourceScene = shrinePath, SourceIndex = a.Index, LocalPosition = a.Position, WorldTransform = ShrineSceneAssets.Placement(a) }).ToList();
            var coordinated = new ShrinePlacementEditor(new(new(shrineActors), new VisualModelData { SourcePath = shrinePath }, compoundPath, compound, [], 0), nativeRoot);
            var baked = coordinated.Scene.Actors.First(a => a.MergedPath.Length == 0 && coordinated.EditRestriction(a.Index) == null &&
                compound.ActorLinks.Any(l => l.Hash == (a.PlacementId != 0 ? a.PlacementId : a.Hash) && l.FirstInstance != uint.MaxValue));
            coordinated.Move(baked.Index, baked.LocalPosition + Vector3.UnitY);
            Require(!coordinated.Compound!.Snapshot().SequenceEqual(bytes), "Coordinated mode stopped updating collision");
            result = coordinated.Save(output);
            Require(File.Exists(Path.Combine(result, "romfs", Path.GetRelativePath(nativeRoot, compoundPath))), "Coordinated save omitted BPHSC");
            coordinated.Undo(); Require(coordinated.Compound!.Snapshot().SequenceEqual(bytes), "Coordinated undo did not restore collision");
            Console.WriteLine($"PASS native F-4 placement edit/save: {actor.Name}; loaded BPHSC remained byte-exact and unexported.");
            Console.WriteLine($"PASS coordinated Dungeon004 editing/export/undo: {baked.Name}.");
        }
        Console.WriteLine("PASS placement-only transforms, models, copy/delete, undo/redo, BANC preservation, mode guard, UI confirmation and protected actors.");
    }

    private static void Field(string root, string output)
    {
        string scene = Path.Combine(root,"Banc/MainField/I-4_Static.bcett.byml.zs");
        if (!File.Exists(scene)) return;
        var actors = ShrineSceneDocument.Load(scene,[root]).Actors.Select(a => a with
            { SourceScene=scene, SourceIndex=a.Index, LocalPosition=a.Position, WorldTransform=ShrineSceneAssets.Placement(a) }).ToList();
        var assets = new ShrineSceneAssets(new(actors), new VisualModelData { SourcePath = scene }, null,null,[],0);
        var editor = new ShrinePlacementEditor(assets,root);
        var tiles = ShrineFieldCollision.Load(assets,root,[scene],default).Sources;
        Require(tiles.Count == 16,"Missing field tiles");
        foreach (string kind in new[]{"Waterfall","Cylinder"})
        {
            var (file,source,volume) = tiles.SelectMany(t=>t.Value.Water.Where(w=>w.Kind==kind && t.Value.WaterOwner(w)!=0)
                .Select(w=>(t.Key,t.Value,w))).First(x=>actors.Any(a=>a.PlacementId==x.Value.WaterOwner(x.w)));
            ulong id = source.WaterOwner(volume);
            var actor = actors.Single(a=>a.PlacementId==id);
            var waterEdit = new ShrinePlacementEditor(assets,root);
            var step = Vector3.UnitY * 2;
            waterEdit.Move(actor.Index,actor.LocalPosition + step);
            waterEdit.Undo();
            Require(!waterEdit.HasFieldChanges,"Water undo retained collision changes");
            waterEdit.Redo();
            string saved = waterEdit.Save(Path.Combine(output,kind));
            var reopened = BphscDocument.ParseField(BphscDocument.ReadResource(Path.Combine(saved,"romfs",Path.GetRelativePath(root,file)),[root]));
            Require(reopened.Water[volume.Index].Position == volume.Position + step,"Water volume lost local offset");
            var bytes = reopened.Snapshot();
            var original = source.Snapshot();
            foreach (var w in source.Water.Where(w=>source.WaterOwner(w)==id))
                original.AsSpan(w.Offset+36,12).CopyTo(bytes.AsSpan(w.Offset+36));
            ShrinePlacementChecks.CheckCollisionTransforms(source,BphscDocument.ParseField(bytes),
                new Dictionary<ulong,Matrix4x4>{{id,Matrix4x4.CreateTranslation(step)}});
            var rotated = source.TransformFieldActors(new Dictionary<ulong,Matrix4x4>{{id,Matrix4x4.CreateRotationY(.25f)}});
            Require(Vector3.Distance(rotated.Water[volume.Index].Position,Vector3.Transform(volume.Position,Matrix4x4.CreateRotationY(.25f))) < .001f &&
                Math.Abs(rotated.Water[volume.Index].Rotation.Y - volume.Rotation.Y - .25f)<.001f,"Water volume rotation lost offset");
            bool refused = false;
            try { waterEdit.SetTransform(actor.Index,ShrineTransform.Local(actor) with {Scale=new Vector3(2)}); }
            catch (NotSupportedException) { refused = true; }
            Require(refused && waterEdit.Scene.Actors[actor.Index].LocalPosition == actor.LocalPosition + step,"Unsupported water resize was not atomic");
            Console.WriteLine($"PASS: {kind} {actor.Name} with actor offset, undo/redo, export and reopen.");
        }
        var baked = tiles.SelectMany(t => t.Value.ActorLinks.Where(l => l.FirstInstance!=uint.MaxValue)
            .Select(l => (l.Hash,File:t.Key))).ToDictionary(l=>l.Hash,l=>l.File);
        var targets = actors.Where(a => a.Name.Contains("CliffZora") && baked.ContainsKey(a.PlacementId) && editor.EditRestriction(a.Index)==null)
            .DistinctBy(a => baked[a.PlacementId]).Take(2).ToArray();
        Require(targets.Length == 2,"Missing editable field cliffs");
        var pairs = ShrineSceneAssets.FarModelOwners(assets.Scene);
        Require(targets.Any(t=>pairs.ContainsValue(t.Index)),"Missing linked far model");
        var delta = Vector3.UnitY * 1.25f;
        editor.MoveTogether(targets.Select(a=>a.Index),delta);
        Require(editor.HasFieldChanges && !editor.CanChangeEditMode,"Collision edit could be lost by changing mode");
        editor.Undo(); Require(!editor.HasFieldChanges,"Field undo left modified tiles");
        editor.Redo();
        string folder = Path.Combine(editor.Save(output),"romfs");
        var result = ShrineSceneDocument.Load(Path.Combine(folder,Path.GetRelativePath(root,scene)),[root]);
        Require(Directory.GetFiles(Path.Combine(folder,"Phive"),"*",SearchOption.AllDirectories).Length==2,"Unexpected collision exports");
        foreach (var a in targets)
        {
            var file = baked[a.PlacementId];
            var tile = BphscDocument.ParseField(BphscDocument.ReadResource(Path.Combine(folder,Path.GetRelativePath(root,file)),[root]));
            ShrinePlacementChecks.CheckCollisionTransforms(tiles[file],tile,new Dictionary<ulong,Matrix4x4>{{a.PlacementId, Matrix4x4.CreateTranslation(delta)}});
            Require(result.Actors.Single(actor=>actor.Hash==a.Hash).Position == a.Position + delta,"Field placement did not follow collision");
            foreach (var far in pairs.Where(p=>p.Value==a.Index))
                Require(result.Actors[far.Key].Position == a.Position+delta, "Linked far model stayed behind");
        }
        Console.WriteLine("PASS: I-4 two-tile actor and collision edit, exact unrelated bytes, undo/redo/export/reopen.");
        CheckWaterBox(root, Path.Combine(output,"box"));
        CheckFieldGroup(root, Path.Combine(output,"group"));
    }

    private static void CheckFieldGroup(string root, string output)
    {
        string scene = Path.Combine(root,"Banc/MainField/H-5_Static.bcett.byml.zs");
        if (!File.Exists(scene)) return;
        var actors = new List<ShrineActor>();
        foreach (var path in new[]{scene,ShrineSceneCatalog.Companion(scene)}.OfType<string>())
        foreach (var a in ShrineSceneDocument.Load(path,[root]).Actors)
            actors.Add(a with { Index=actors.Count, SourceScene=path, SourceIndex=a.Index, LocalPosition=a.Position,
                WorldTransform=ShrineSceneAssets.Placement(a) });
        var assets = new ShrineSceneAssets(new(actors),new VisualModelData { SourcePath=scene },null,null,[],0);
        var editor = new ShrinePlacementEditor(assets,root);
        var controller = actors.First(a=>a.Name=="GroundControlActor_Rotate");
        var group = editor.GroundControl(controller.Index)!;
        Require(group.Members.Count>=2 && group.MoveRestriction==null,"H-5 platform: "+group.MoveRestriction);
        var delta = Vector3.UnitY * 2;
        var pivot = ShrineTransform.Local(controller) with { Position=controller.Position+delta };
        void Move(bool together) => editor.SetGroundControl(controller.Index,pivot,together,(ushort)controller.GroupId,
            controller.GroupGuid,new Dictionary<string,float[]>());
        Move(false);
        var platform = actors.Single(a=>a.GroupGuid==controller.GroupGuid && a.Index!=controller.Index);
        Require(editor.Scene.Actors[platform.Index].Position==platform.Position,"Pivot-only edit moved the platform");
        var originalTiles = ShrineFieldCollision.Load(assets,root,[scene],default).Sources;
        var linked = originalTiles.Single(t=>t.Value.ActorLinks.Any(l=>l.Hash==platform.PlacementId && l.FirstInstance!=uint.MaxValue));
        void CheckOffset(string folder,Vector3 frameDelta,Vector3 relativeDelta)
        {
            string path = Path.Combine(editor.Save(Path.Combine(output,folder)),"romfs",Path.GetRelativePath(root,linked.Key));
            var tile = BphscDocument.ParseField(BphscDocument.ReadResource(path,[root]));
            var before = linked.Value.Bodies.Single(b=>b.PlacementGroupId==controller.GroupGuid);
            var after = tile.Bodies.Single(b=>b.PlacementGroupId==controller.GroupGuid);
            Require(after.Position == before.Position+frameDelta,"Incorrect field body pivot");
            tile.SetBody(after.Index,before.Position,before.Rotation);
            ShrinePlacementChecks.CheckCollisionTransforms(linked.Value,tile,
                new Dictionary<ulong,Matrix4x4>{{platform.PlacementId,Matrix4x4.CreateTranslation(relativeDelta)}});
        }
        CheckOffset("pivot",delta,-delta);
        editor.SetGroundControl(controller.Index,ShrineTransform.Local(controller),true,(ushort)controller.GroupId,
            controller.GroupGuid,new Dictionary<string,float[]>());
        Require(editor.Scene.Actors[platform.Index].Position==platform.Position-delta,"Second edit lost the member offset");
        CheckOffset("return",Vector3.Zero,-delta);
        editor.Undo();
        editor.Undo();
        Require(!editor.HasFieldChanges,"Undo kept pivot-only edits");
        Console.WriteLine("PASS: H-5 pivot-only move and subsequent assembly move preserve world-space collision.");
        Move(true);
        editor.Undo();
        Require(!editor.HasFieldChanges,"Undo kept group changes");
        editor.Redo();
        string saved = editor.Save(output);
        foreach (int index in group.Members)
        {
            var original = actors[index];
            var path = Path.Combine(saved,"romfs",Path.GetRelativePath(root,original.SourceScene));
            Require(ShrineSceneDocument.Load(path,[root]).Actors[original.SourceIndex].Position==original.Position+delta,"Group member left behind");
        }
        var tiles = ShrineFieldCollision.Load(assets,root,[scene],default).Sources;
        Require(tiles.Count==16,"H-5 tiles missing");
        foreach (var (file,source) in tiles)
        {
            var body = source.Bodies.Single(b=>b.PlacementGroupId==controller.GroupGuid);
            var path = Path.Combine(saved,"romfs",Path.GetRelativePath(root,file));
            var result = BphscDocument.ParseField(BphscDocument.ReadResource(path,[root]));
            source.SetBody(body.Index,body.Position+delta,body.Rotation);
            Require(source.Snapshot().SequenceEqual(result.Snapshot()),"Group collision changed outside the pivot");
        }
        Console.WriteLine("PASS: H-5 platform members, undo/redo and byte-exact body frames in all 16 tiles.");
    }

    private static void CheckWaterBox(string root, string output)
    {
        string scene = Path.Combine(root,"Banc/MainField/I-5_Static.bcett.byml.zs");
        if (!File.Exists(scene)) return;
        var actors = ShrineSceneDocument.Load(scene,[root]).Actors.Select(a => a with
            { SourceScene=scene, SourceIndex=a.Index, LocalPosition=a.Position, WorldTransform=ShrineSceneAssets.Placement(a) }).ToList();
        var assets = new ShrineSceneAssets(new(actors), new VisualModelData { SourcePath = scene }, null,null,[],0);
        var editor = new ShrinePlacementEditor(assets,root);
        foreach (var (file,source) in ShrineFieldCollision.Load(assets,root,[scene],default).Sources)
        foreach (var box in source.Water.Where(w=>w.Kind=="Box"))
        {
            ulong id = source.WaterOwner(box);
            if (id==0 || actors.FirstOrDefault(a=>a.Name=="FldObj_WaterPlane_A_01" && a.PlacementId==id) is not {} plane) continue;
            editor.SetTransform(plane.Index,ShrineTransform.Local(plane) with { Scale=plane.Scale * 1.25f });
            string saved = editor.Save(output);
            var reopened = BphscDocument.ParseField(BphscDocument.ReadResource(Path.Combine(saved,"romfs",Path.GetRelativePath(root,file)),[root]));
            var scaled = reopened.Water[box.Index];
            Require(Vector3.Distance(scaled.Size,box.Size*1.25f)<.001f && Vector3.Distance(scaled.Position,
                plane.Position + (box.Position-plane.Position)*1.25f)<.002f && reopened.WaterOwner(scaled)==id,"Box resize lost ownership or pivot");
            Console.WriteLine("PASS: I-5 water plane box resize/export/reopen.");
            return;
        }
        throw new Exception("No I-5 water plane fixture.");
    }

    private static void Ui(string path, string output)
    {
        var owner = new Window { Width = 1440, Height = 900 };
        var view = new ShrineSceneView(owner, graphics: false, initialRoot: ""); owner.Content = view; owner.Show(); Dispatcher.UIThread.RunJobs();
        while (view.Busy) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
        var load = view.LoadPathAsync(path);
        while (!load.IsCompleted) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
        load.GetAwaiter().GetResult(); Dispatcher.UIThread.RunJobs();
        Require(!view.GetVisualDescendants().OfType<CheckBox>().Any(c => c.Name == "PlacementOnly") && !view.Editing!.PlacementOnly,
            "Map toolbar exposed placement-only mode or silently enabled it");
        var settings = view.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content,"Render settings"));
        var panel = (StackPanel)((Flyout)settings.Flyout!).Content!;
        var animations = panel.Children.OfType<CheckBox>().Single(c => Equals(c.Content,"Material Animations"));
        Require(animations.IsChecked == true && !panel.Children.OfType<ComboBox>().Any(c => c.Items.Contains("1x (30 fps)")),
            "Expected a single enabled material animation toggle instead of speed choices");
        animations.IsChecked = false;
        animations.IsChecked = true;
        using (var frame = Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(owner)!) frame.Save(Path.Combine(output, "placement-only.png"));
        owner.Close();
    }
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
}
