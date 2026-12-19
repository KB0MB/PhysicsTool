using HKCLTool;
using HKX2;
using PhysicsTool.Core;

internal static class BotwCollisionGenerationChecks
{
    internal static void Run(string dump, string sourceMod, string section, uint hash)
    {
        string mod = Directory.CreateTempSubdirectory("PhysicsTool-collision-check-").FullName;
        File.WriteAllText(Path.Combine(mod,"rules.txt"),"");
        var roots = BotwMapSources.FindRoots(dump);
        var input = new BotwMapSources(BotwMapSources.ModRoots(sourceMod).Concat(roots));
        var layers = new[] {"Static","Dynamic"}.Select(l => input.Section(section,l)!).ToArray();
        var doc = new BotwMapDocument(section,layers);
        var actor = doc.Actors.Single(a=>a.Hash==hash);
        var live = BotwPlacementCollision.ReadSaved(input,section,hash,CancellationToken.None);
        Console.WriteLine($"Active overlay: {actor.Name} at {actor.Transform.Position}; {live.Count} saved meshes.");
        foreach (var mesh in live) Console.WriteLine($"  {mesh.Name}: {mesh.TriangleCount} triangles, bounds {mesh.Vertices.Aggregate(System.Numerics.Vector3.Min)} .. {mesh.Vertices.Aggregate(System.Numerics.Vector3.Max)}");
        void Seed(string rel,byte[] b)
        {
            var path = Path.Combine(mod,rel); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path,b);
        }
        foreach (var l in layers) Seed("aoc/0010/"+l.Relative,l.Bytes);
        string pack = $"Actor/Pack/{actor.Name}.sbactorpack";
        Seed("content/"+pack,input.Read(pack)!.Bytes);
        int q = BotwCompoundTiles.Quadrant(BotwMapSources.Center(section),actor.Transform.Position);
        string tile = $"Physics/StaticCompound/MainField/{section}-{q}.shksc";
        for (int i=0;i<4;i++)
        {
            string rel = $"Physics/StaticCompound/MainField/{section}-{i}.shksc";
            var baseline = live.Count == 0 ? input : new BotwMapSources(roots);
            Seed("content/"+rel,baseline.Read(rel)!.Bytes);
        }
        string output = Path.Combine(mod,"content",tile);
        StaticCompoundInfo Header() => (StaticCompoundInfo)new PackFileDeserializer().Deserialize(
            new BinaryReaderEx(BotwMapDocument.Decode(File.ReadAllBytes(output))));
        var before = Header();
        List<BotwCollisionMesh> Preview() => BotwPlacementCollision.ReadSaved(new(BotwMapSources.ModRoots(mod).Concat(roots)),section,hash,CancellationToken.None);
        if (Preview().Count != 0) throw new Exception("Preview included another placement.");
        Console.WriteLine(BotwPlacementCollision.Generate(doc,actor,dump,mod));
        var after = Header();
        var owner = after.m_ActorInfo.Single(a=>a.m_HashId==hash);
        int pieces=owner.m_ShapeInfoEnd-owner.m_ShapeInfoStart+1;
        var drawn = Preview();
        if (drawn.Count != pieces || drawn.Any(m=>m.TriangleCount == 0) ||
            actor.Name=="TwnObj_Village_HatenoTailorChest_A_01" && drawn.SelectMany(m=>m.Vertices).Any(v=>System.Numerics.Vector3.Distance(v,actor.Transform.Position)>10))
            throw new Exception("Saved collision preview did not resolve the placed geometry.");
        if (owner.m_ShapeInfoStart<0 || pieces<1 || after.m_ShapeInfo.Count!=before.m_ShapeInfo.Count+pieces ||
            !after.m_ActorInfo.Where(a=>a.m_HashId!=hash).Select(a=>a.m_HashId).Order().SequenceEqual(
                before.m_ActorInfo.Where(a=>a.m_HashId!=hash).Select(a=>a.m_HashId).Order()))
            throw new Exception("Generated shapes or original actor ownership did not round-trip.");
        var first = File.ReadAllBytes(output);
        var root = (hkRootLevelContainer)new PackFileDeserializer().Deserialize(new BinaryReaderEx(
            BotwMapDocument.Decode(first)[(int)after.m_Offset..]));
        var bodies = root.m_namedVariants.Select(v=>v.m_variant).OfType<hkpPhysicsData>().Single().m_systems.SelectMany(s=>s.m_rigidBodies??[]);
        var instances = bodies.SelectMany(b=>((hkpStaticCompoundShape)b.m_collidable.m_shape).m_instances??[])
            .Where(i=>i.m_userData>=(uint)owner.m_ShapeInfoStart && i.m_userData<=(uint)owner.m_ShapeInfoEnd).ToArray();
        if (instances.Length!=pieces || instances.Any(i=>i.m_shape is not hkpBvCompressedMeshShape ||
            System.Numerics.Vector3.Distance(new(i.m_transform.M11,i.m_transform.M12,i.m_transform.M13),actor.Transform.Position)>10))
            throw new Exception("Misplaced or empty generated geometry.");
        try { BotwPlacementCollision.Generate(doc,actor,dump,mod); throw new Exception("Duplicated collision."); }
        catch (InvalidOperationException ex) when (ex.Message.Contains("already has baked collision")) {}
        if (!first.SequenceEqual(File.ReadAllBytes(output))) throw new Exception("Duplicate attempt changed tile.");
        if (actor.Name=="TwnObj_Village_HatenoTailorChest_A_01" && pieces!=7)
            throw new Exception("The tailor chest lost an authored shape.");
        string rstb="System/Resource/ResourceSizeTable.product.srsizetable";
        var table=BotwMapDocument.Decode(File.ReadAllBytes(new[]{Path.Combine(mod,"content")}.Concat(roots)
            .Select(r=>Path.Combine(r,rstb)).First(File.Exists)));
        uint budget=checked((uint)(((BotwMapDocument.Decode(first).LongLength+31)&~31L)+0x8000+32L*(after.m_ActorInfo.Count+after.m_ShapeInfo.Count)));
        if(BotwPlacementFlags.RaiseBudgets(table,new(){[tile.Replace(".shksc",".hksc")]=budget}))
            throw new Exception("Generated tile exceeds its RSTB allocation.");
        var fromScratch=new BotwMapSources(BotwMapSources.ModRoots(mod).Concat(roots));
        doc=new BotwMapDocument(section,new[]{"Static","Dynamic"}.Select(l=>fromScratch.Section(section,l)!).ToArray());
        actor=doc.Actors.Single(a=>a.Hash==hash);
        doc.SetTransform(actor.Index,actor.Transform with {Position=actor.Transform.Position+new System.Numerics.Vector3(0,2,0)});
        doc.ExportCemuMainField(mod,dump);
        var moved=File.ReadAllBytes(output);
        if (!Preview().SelectMany(m=>m.Vertices).SequenceEqual(drawn.SelectMany(m=>m.Vertices).Select(v=>v+new System.Numerics.Vector3(0,2,0))))
            throw new Exception("Overlay did not follow saved movement.");
        var movedRoot=(hkRootLevelContainer)new PackFileDeserializer().Deserialize(new BinaryReaderEx(BotwMapDocument.Decode(moved)[(int)Header().m_Offset..]));
        var ys=movedRoot.m_namedVariants.Select(v=>v.m_variant).OfType<hkpPhysicsData>().Single().m_systems.SelectMany(s=>s.m_rigidBodies??[])
            .SelectMany(b=>((hkpStaticCompoundShape)b.m_collidable.m_shape).m_instances??[])
            .Where(i=>i.m_userData>=(uint)owner.m_ShapeInfoStart && i.m_userData<=(uint)owner.m_ShapeInfoEnd)
            .Select(i=>i.m_transform.M12).ToArray();
        if(!ys.SequenceEqual(instances.Select(i=>i.m_transform.M12+2))) throw new Exception("Generated collision did not move.");
        doc.Delete([actor.Index]);
        doc.ExportCemuMainField(mod,dump);
        if(Header().m_ActorInfo.Any(a=>a.m_HashId==hash) || Header().m_ShapeInfo.Count!=before.m_ShapeInfo.Count)
            throw new Exception("Deleted chest left generated collision.");
        if (Preview().Count != 0) throw new Exception("Deleted collision remained in preview.");
        Console.WriteLine($"PASS: {pieces} baked shapes, ownership, duplicate protection, RSTB, move and deletion.");
    }
}
