using HKCLTool;

namespace PhysicsTool.Core;

internal static class BotwPlacementCollision
{
    internal static List<BotwCollisionMesh> ReadSaved(BotwMapSources sources, string section, uint hash, CancellationToken token)
    {
        var meshes = new List<BotwCollisionMesh>();
        for (int i = 0; i < 4; i++)
        {
            token.ThrowIfCancellationRequested();
            string name = $"{section}-{i}";
            var file = sources.Read($"Physics/StaticCompound/MainField/{name}.shksc")
                ?? throw new FileNotFoundException($"Missing collision tile: {name}.");
            byte[] bytes = BotwMapDocument.Decode(file.Bytes);
            if (bytes.Length < 20 || bytes[16] != 4 || bytes[17] != 0)
                throw new NotSupportedException("Saved collision preview requires Wii U MainField tiles.");
            BotwCompoundTiles.ReadOwnerMeshes(name, bytes, hash, meshes);
        }
        return meshes;
    }

    internal static string Generate(BotwMapDocument doc, BotwMapActor actor, string dump, string mod)
    {
        if (doc.Dirty || !BotwMapSources.Sections.Contains(doc.Section))
            throw new InvalidOperationException("Export your Wii U overworld placements before generating baked collision.");
        string dlc = BotwMapDocument.CemuMainFieldRoot(mod) ?? throw new InvalidOperationException("Choose a Wii U Cemu mod overlay first.");
        string pack = Directory.GetParent(dlc)!.Parent!.FullName, content = Path.Combine(pack,"content");
        var retail = BotwMapSources.FindRoots(dump);
        var sources = BotwMapSources.WithOverlay(BotwMapSources.ModRoots(pack), retail);
        var layer = sources.Section(doc.Section,actor.Layer) ?? throw new IOException("The saved placement layer is missing.");
        var saved = new BotwMapDocument(doc.Section,[layer]).Actors.SingleOrDefault(a => a.Hash == actor.Hash);
        if (saved == null || saved.Name != actor.Name || saved.Transform != actor.Transform ||
            !BotwMapDocument.Decode(layer.Bytes).AsSpan().StartsWith("BY"u8))
            throw new IOException("The selected placement does not match the saved Wii U layer. Reload the section first.");
        string Target(string rel)
        {
            var path = Path.GetFullPath(Path.Combine(content,rel));
            if (!path.Equals(BotwMapDocument.ResolveExportPath(path),StringComparison.OrdinalIgnoreCase) ||
                retail.Append(dump).Any(r => path.StartsWith(Path.TrimEndingDirectorySeparator(BotwMapDocument.ResolveExportPath(r)) +
                    Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)))
                throw new IOException("Cannot write collision into the game dump or through a linked path.");
            return path;
        }
        int quadrant = BotwCompoundTiles.Quadrant(BotwMapSources.Center(doc.Section), actor.Transform.Position);
        string Tile(int i) => $"Physics/StaticCompound/MainField/{doc.Section}-{i}.shksc";
        string tilePath = Target(Tile(quadrant));
        bool hadTile = File.Exists(tilePath);
        byte[]? original = null;
        for (int i=0;i<4;i++)
        {
            var file = sources.Read(Tile(i)) ?? throw new IOException("Missing collision tile: " + Tile(i));
            if (BotwCompoundTiles.ContainsOwner(BotwMapDocument.Decode(file.Bytes),actor.Hash,i!=quadrant))
                throw new InvalidOperationException("This placement already has baked collision. Nothing was changed.");
            if (i != quadrant) continue;
            if (file.Path.StartsWith(pack + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase) &&
                !Path.GetFullPath(file.Path).Equals(Target(Tile(i)),StringComparison.OrdinalIgnoreCase))
                throw new IOException("The active collision tile is outside this mod's content folder.");
            original = file.Bytes;
        }
        var meshes = Shapes(sources,actor.Name);
        var output = BotwCompoundTiles.Insert(doc.Section,quadrant,BotwMapDocument.Decode(original!),saved,BotwCollisionBuilder.CookPlacement(meshes));
        var bytes = original!.AsSpan().StartsWith("Yaz0"u8) ? BotwYaz0.Encode(output.Bytes) : output.Bytes;
        const string rstb = "System/Resource/ResourceSizeTable.product.srsizetable";
        string tablePath = Target(rstb);
        byte[]? previousTable = File.Exists(tablePath) ? File.ReadAllBytes(tablePath) : null;
        var table = BotwMapDocument.Decode(previousTable ?? File.ReadAllBytes(retail.Select(r=>Path.Combine(r,rstb)).FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("Missing Wii U resource size table.")));
        uint budget = checked((uint)(((output.Bytes.LongLength+31)&~31L)+0x8000+32L*(output.ActorCount+output.ShapeCount)));
        bool raise = BotwPlacementFlags.RaiseBudgets(table,new(){[Tile(quadrant).Replace(".shksc",".hksc")]=budget});
        if (hadTile != File.Exists(tilePath) || hadTile && !File.ReadAllBytes(tilePath).AsSpan().SequenceEqual(original) ||
            File.Exists(tablePath) != (previousTable != null) || previousTable != null && !File.ReadAllBytes(tablePath).AsSpan().SequenceEqual(previousTable))
            throw new IOException("The mod changed while cooking collision. Reload before retrying.");
        Directory.CreateDirectory(Path.GetDirectoryName(tilePath)!);
        if (raise)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(tablePath)!);
            AtomicFile.WriteAllBytes(tablePath,BotwYaz0.Encode(table));
        }
        try { AtomicFile.WriteAllBytes(tilePath,bytes); }
        catch
        {
            if (raise && previousTable != null) AtomicFile.WriteAllBytes(tablePath,previousTable);
            else if (raise) File.Delete(tablePath);
            throw;
        }
        return $"{doc.Section}-{quadrant}: saved collision for {actor.Name} ({meshes.Count} shapes).";
    }

    internal sealed record ActorGeometry(List<BotwCollisionMesh> Meshes, float Scale, bool Partial, bool Switch=false);

    internal static ActorGeometry ReadActor(BotwMapSources sources,string name,CancellationToken token)
    {
        var file = sources.Read($"Actor/Pack/{name}.sbactorpack");
        if (file == null) return new([],1,false);
        return ReadActorPack(BotwSarcArchive.Parse(file.Bytes),name,token,sources);
    }

    internal static ActorGeometry ReadActorPack(BotwSarcArchive archive,string name,CancellationToken token,BotwMapSources? sources=null)
    {
        var result = new List<BotwCollisionMesh>();
        byte[]? Resource(string path) => archive.Entries.FirstOrDefault(e=>e.Name==path) is {} entry
            ? archive.Read(entry).ToArray() : sources?.Read(path)?.Bytes;
        var link = BotwAampReader.Read(Resource($"Actor/ActorLink/{name}.bxml") ?? throw new InvalidDataException("Missing actor link."))
            .Root.Objects.First(o=>o.Find("PhysicsUser")!=null);
        string? physics = link.Find("PhysicsUser")?.AsString();
        float scale = link.Find("ActorScale")?.AsSingle() ?? 1;
        if (string.IsNullOrEmpty(physics) || physics=="Dummy") return new(result,scale,false);
        var sets = BotwAampReader.Read(Resource($"Actor/Physics/{physics}.bphysics") ?? throw new InvalidDataException("Missing linked actor physics."))
            .Root.FindChild("ParamSet")?.FindChild("RigidBodySet");
        bool partial=false;
        foreach (var set in sets?.Children ?? [])
        {
            token.ThrowIfCancellationRequested();
            var settings=set.Objects.FirstOrDefault(o=>o.Find("type")!=null);
            var names = new HashSet<string>();
            foreach (var body in set.Children)
            {
                var p=body.Objects.FirstOrDefault(o=>o.Find("rigid_body_name")!=null);
                if (p==null || !string.IsNullOrEmpty(p.Find("bone")?.AsString()) || !string.IsNullOrEmpty(p.Find("link_matrix")?.AsString()))
                { partial=true; continue; }
                names.Add(p.Find("rigid_body_name")!.AsString());
                if (settings?.Find("type")?.AsString()!="from_shape_type") continue;
                foreach (var shape in body.Objects.Where(o=>o.Find("shape_type")!=null))
                {
                    token.ThrowIfCancellationRequested();
                    string id=$"{p.Find("rigid_body_name")!.AsString()} / {result.Count+1}", material="Material_"+shape.Find("material")?.AsString();
                    if (shape.Find("shape_type")!.AsString()=="polytope") result.Add(Polytope(shape,id,material));
                    else if (!BotwCollisionFileImporter.AddInlinePrimitive(shape,id,material,result)) partial=true;
                }
            }
            if (settings?.Find("type")?.AsString()=="from_resource" && names.Count>0)
            {
                var path=settings.Find("setup_file_path")?.AsString();
                if (path!=null && Resource("Physics/RigidBody/"+path) is {} bytes)
                    partial |= !BotwCollisionFileImporter.ReadActorBodies(bytes,names,result);
                else partial=true;
            }
            else if (settings?.Find("type")?.AsString()!="from_shape_type") partial=true;
        }
        return new(result,scale,partial,archive.LittleEndian);
    }

    private static BotwCollisionMesh Polytope(AampReadObject shape,string id,string material)
    {
        int n = shape.Find("vertex_num")?.AsInt32() ?? 0;
        if (n is <4 or >1024) throw new InvalidDataException("Invalid polytope vertex count.");
        return TotkPolytopeBuilder.Hull(id,Enumerable.Range(0,n).Select(i=>shape.Find($"vertex_{i}")?.AsVector3() ??
            throw new InvalidDataException("Missing polytope vertex.")),material);
    }

    internal static bool UsesPlacementBake(BotwMapSources sources,string name)
    {
        var file=sources.Read($"Actor/Pack/{name}.sbactorpack") ?? throw new IOException("The selected actor has no actor pack.");
        var archive=BotwSarcArchive.Parse(file.Bytes);
        var entry=archive.Entries.FirstOrDefault(e=>e.Name==$"Actor/ActorLink/{name}.bxml") ?? throw new InvalidDataException("Missing actor link.");
        var link=BotwAampReader.Read(archive.Read(entry).ToArray()).Root.Objects.Single(o=>o.Find("ProfileUser")!=null);
        return link.Find("ProfileUser")!.AsString()=="MapConstPassive";
    }
    private static List<BotwCollisionMesh> Shapes(BotwMapSources sources,string name)
    {
        var file = sources.Read($"Actor/Pack/{name}.sbactorpack") ?? throw new IOException("The selected actor has no actor pack.");
        var archive = BotwSarcArchive.Parse(file.Bytes);
        AampReadList Read(string path)
        {
            var entry = archive.Entries.FirstOrDefault(e=>e.Name==path) ?? throw new InvalidDataException("Missing actor resource: "+path);
            return BotwAampReader.Read(archive.Read(entry).ToArray()).Root;
        }
        var link = Read($"Actor/ActorLink/{name}.bxml").Objects.Single(o=>o.Find("ProfileUser")!=null);
        if (link.Find("ProfileUser")!.AsString() != "MapConstPassive")
            throw new NotSupportedException("This actor uses actor-owned collision. Use Collision Options instead of baking a second collider.");
        float actorScale=link.Find("ActorScale")?.AsSingle() ?? 1;
        if(!float.IsFinite(actorScale) || actorScale<=0)
            throw new NotSupportedException($"Cannot bake invalid ActorScale {actorScale}.");
        string physics = link.Find("PhysicsUser")?.AsString() ?? "Dummy";
        var sets = Read($"Actor/Physics/{physics}.bphysics").FindChild("ParamSet")?.FindChild("RigidBodySet")
            ?? throw new NotSupportedException("No authored rigid bodies were found.");
        var meshes = new List<BotwCollisionMesh>();
        foreach (var set in sets.Children)
        {
            if (!set.Objects.Any(o=>o.Find("type")?.AsString()=="from_shape_type"))
                throw new NotSupportedException("Only inline shape definitions are supported.");
            foreach (var body in set.Children)
            {
                var p = body.Objects.Single(o=>o.Find("rigid_body_name")!=null);
                if (p.Find("layer")?.AsString()!="EntityGround" || p.Find("motion_type")?.AsString()!="Fixed" ||
                    !string.IsNullOrEmpty(p.Find("bone")?.AsString()) || !string.IsNullOrEmpty(p.Find("link_matrix")?.AsString()))
                    throw new NotSupportedException("Only fixed, unbound EntityGround collision is supported.");
                var shapes = body.Objects.Where(o=>o.Find("shape_type")!=null).ToArray();
                if (shapes.Length != p.Find("shape_num")?.AsInt32()) throw new InvalidDataException("Incomplete rigid body.");
                foreach (var shape in shapes)
                {
                    int n = shape.Find("vertex_num")?.AsInt32() ?? 0;
                    if (shape.Find("shape_type")?.AsString()!="polytope" || n is <4 or >1024)
                        throw new NotSupportedException("Only authored convex polytopes can be generated.");
                    string material = "Material_" + shape.Find("material")?.AsString();
                    if (!BotwCollisionMaterials.Names.Contains(material)) throw new NotSupportedException("Unknown collision material: "+material);
                    var mesh=Polytope(shape,"Shape"+meshes.Count,material);
                    meshes.Add(actorScale==1 ? mesh : new BotwCollisionMesh { Name=mesh.Name, Material=mesh.Material,
                        Vertices=mesh.Vertices.Select(v=>v*actorScale).ToArray(),Indices=mesh.Indices });
                }
            }
        }
        return meshes;
    }
}
