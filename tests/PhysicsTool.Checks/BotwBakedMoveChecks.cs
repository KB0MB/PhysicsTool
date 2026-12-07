using System.Buffers.Binary;
using System.Numerics;
using PhysicsTool.Core;
using HKX2;

internal static class BotwBakedMoveChecks
{
    internal static void Run(string dump,string scratch)
    {
        var roots=BotwMapSources.FindRoots(dump);
        var sources=new BotwMapSources(roots);
        var doc=new BotwMapDocument("E-7",[sources.Section("E-7","Dynamic")!,sources.Section("E-7","Static")!]);
        var tree=doc.Actors.Single(a=>a.Hash==64475819);
        var delta=new Vector3(9,7,2);
        string mod=Path.Combine(scratch,"test-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(mod); File.WriteAllText(Path.Combine(mod,"rules.txt"),"");
        void Save()=>doc.ExportCemuMainField(mod,dump);
        doc.SetTransform(tree.Index,tree.Transform with { Position=tree.Transform.Position+delta });
        Save();
        string rel=Path.Combine("Physics","StaticCompound","MainField","E-7-0.shksc");
        string dest=Path.Combine(mod,"content",rel);
        var src=BotwMapDocument.Decode(File.ReadAllBytes(roots.Select(r=>Path.Combine(r,rel)).First(File.Exists)));
        var first=File.ReadAllBytes(dest); var changed=BotwMapDocument.Decode(first);
        static void Check(bool ok) { if(!ok) throw new Exception("E-7 collision regression"); }
        Check(src.Length==changed.Length && Directory.GetFiles(Path.GetDirectoryName(dest)!,"*.shksc").Length==1);
        // Wii U v208 E-7-0: EntityTree compound, 646 instances, shape-info IDs 1..8 belong to this birch.
        int moved=0;
        for(int j=0;j<646;j++)
        {
            int e=0x1c8e40+j*64;
            bool ours=BinaryPrimitives.ReadInt32BigEndian(src.AsSpan(e+60)) is >=1 and <=8;
            for(int a=0;a<3;a++)
                Check(BinaryPrimitives.ReadSingleBigEndian(changed.AsSpan(e+4*a))==
                      BinaryPrimitives.ReadSingleBigEndian(src.AsSpan(e+4*a))+(ours?delta[a]:0));
            Check(changed.AsSpan(e+16,48).SequenceEqual(src.AsSpan(e+16,48)));
            if(ours)moved++;
        }
        Check(moved==8); Save(); Check(File.ReadAllBytes(dest).AsSpan().SequenceEqual(first));
        static Dictionary<uint,Matrix4x4[]> Instances(byte[] data,Dictionary<uint,(Vector3 Lo,Vector3 Hi)[]>? actorBoxes=null)
        {
            var info=(StaticCompoundInfo)new PackFileDeserializer().Deserialize(new BinaryReaderEx(data));
            var body=(hkRootLevelContainer)new PackFileDeserializer().Deserialize(new BinaryReaderEx(data[(int)info.m_Offset..]));
            var physics=(hkpPhysicsData)body.m_namedVariants[0].m_variant;
            var instances=physics.m_systems.SelectMany(s=>s.m_rigidBodies??[])
                .SelectMany(b=>((hkpStaticCompoundShape)b.m_collidable.m_shape).m_instances.Select((p,i)=>(p,i))).ToDictionary(x=>(int)x.p.m_userData);
            Check(instances.Count==info.m_ShapeInfo.Count);
            for(int i=0;i<instances.Count;i++) Check(instances[i].i==info.m_ShapeInfo[i].m_InstanceId);
            var boxes=new Dictionary<int,(Vector3 Lo,Vector3 Hi)>();
            foreach(var b in physics.m_systems.SelectMany(s=>s.m_rigidBodies??[]))
            {
                var shape=(hkpStaticCompoundShape)b.m_collidable.m_shape;
                static Vector3 Vec(Vector4 v)=>new(v.X,v.Y,v.Z);
                int Visit(int i,Vector3 min,Vector3 max)
                {
                    var n=shape.m_tree.m_nodes[i];var step=(max-min)/226f;
                    byte[] packed=[n.m_xyz_0,n.m_xyz_1,n.m_xyz_2];
                    for(int k=0;k<3;k++){min[k]+=MathF.Pow(packed[k]>>4,2)*step[k];max[k]-=MathF.Pow(packed[k]&15,2)*step[k];Check(max[k]>=min[k]);}
                    int value=n.m_loData|((n.m_hiData&127)<<16);
                    if(n.m_hiData>=128)
                    {
                        int next=Visit(i+1,min,max);Check(next==i+2*value);return Visit(next,min,max);
                    }
                    boxes.Add((int)shape.m_instances[value].m_userData,(min,max));return i+1;
                }
                if(shape.m_instances.Count!=0)Check(Visit(0,Vec(shape.m_tree.m_domain.m_min),Vec(shape.m_tree.m_domain.m_max))==shape.m_tree.m_nodes.Count);
            }
            Check(boxes.Count==instances.Count);
            if(actorBoxes!=null)foreach(var a in info.m_ActorInfo)
                actorBoxes[a.m_HashId]=Enumerable.Range(a.m_ShapeInfoStart,Math.Max(0,a.m_ShapeInfoEnd-a.m_ShapeInfoStart+1)).Where(i=>i>=0).Select(i=>boxes[i]).ToArray();
            return info.m_ActorInfo.ToDictionary(a=>a.m_HashId,a=>Enumerable.Range(a.m_ShapeInfoStart,Math.Max(0,a.m_ShapeInfoEnd-a.m_ShapeInfoStart+1))
                .Where(i=>i>=0).Select(i=>instances[i].p.m_transform).ToArray());
        }
        static Matrix4x4 Affine(Matrix4x4 q)=>Matrix4x4.CreateScale(q.M31,q.M32,q.M33)*
            Matrix4x4.CreateFromQuaternion(new(q.M21,q.M22,q.M23,q.M24))*Matrix4x4.CreateTranslation(q.M11,q.M12,q.M13);
        static void Near(Matrix4x4 a,Matrix4x4 b)
        {
            for(int r=0;r<4;r++)for(int c=0;c<4;c++)Check(MathF.Abs(a[r,c]-b[r,c])<.004f);
        }
        string next=dest.Replace("E-7-0","E-7-1");
        var oldLeft=Instances(src);
        var firstBoxes=new Dictionary<uint,(Vector3 Lo,Vector3 Hi)[]>();Instances(changed,firstBoxes);
        var oldRight=Instances(BotwMapDocument.Decode(File.ReadAllBytes(roots.Select(r=>Path.Combine(r,rel.Replace("E-7-0","E-7-1"))).First(File.Exists))));
        var pose=tree.Transform with {Position=new(-490,tree.Transform.Position.Y+5,tree.Transform.Position.Z),Rotation=tree.Transform.Rotation+new Vector3(.16f,.7f,.03f),Scale=tree.Transform.Scale*1.5f};
        doc.SetTransform(tree.Index,pose);Save();
        var nextBoxes=new Dictionary<uint,(Vector3 Lo,Vector3 Hi)[]>();
        var second=File.ReadAllBytes(next);var left=Instances(BotwMapDocument.Decode(File.ReadAllBytes(dest)));var right=Instances(BotwMapDocument.Decode(second),nextBoxes);
        Check(!left.ContainsKey(tree.Hash) && right[tree.Hash].Length==8);
        foreach(var (id,poses) in oldLeft.Where(x=>x.Key!=tree.Hash)) Check(left[id].SequenceEqual(poses));
        foreach(var (id,poses) in oldRight) Check(right[id].SequenceEqual(poses));
        Check(Matrix4x4.Invert(tree.Matrix,out var inverse));
        for(int i=0;i<8;i++)Near(Affine(oldLeft[tree.Hash][i])*inverse*doc.Actors[tree.Index].Matrix,Affine(right[tree.Hash][i]));
        Check(Matrix4x4.Invert((tree with {Transform=tree.Transform with {Position=tree.Transform.Position+delta}}).Matrix,out var movedInverse));
        for(int i=0;i<8;i++)
        {
            var (lo,hi)=firstBoxes[tree.Hash][i];var box=nextBoxes[tree.Hash][i];
            for(int corner=0;corner<8;corner++)
            {
                var p=Vector3.Transform(new Vector3((corner&1)==0?lo.X:hi.X,(corner&2)==0?lo.Y:hi.Y,(corner&4)==0?lo.Z:hi.Z),movedInverse*doc.Actors[tree.Index].Matrix);
                for(int k=0;k<3;k++) Check(box.Lo[k]<=p[k]+.002f && box.Hi[k]>=p[k]-.002f);
            }
        }
        Save();Check(File.ReadAllBytes(next).AsSpan().SequenceEqual(second));
        doc.SetTransform(tree.Index,tree.Transform);Save();
        left=Instances(BotwMapDocument.Decode(File.ReadAllBytes(dest)));right=Instances(BotwMapDocument.Decode(File.ReadAllBytes(next)));
        Check(!right.ContainsKey(tree.Hash) && left[tree.Hash].Length==8);
        for(int i=0;i<8;i++)Near(Affine(oldLeft[tree.Hash][i]),Affine(left[tree.Hash][i]));
        var lamp=doc.Actors.Single(a=>a.Hash==75301556);
        doc.SetTransform(lamp.Index,lamp.Transform with {Scale=lamp.Transform.Scale*new Vector3(1.25f,.75f,1.5f)});
        Save();var scaled=Instances(BotwMapDocument.Decode(File.ReadAllBytes(dest)));
        Check(Matrix4x4.Invert(lamp.Matrix,out var lampInverse));
        Near(Affine(oldLeft[lamp.Hash][0])*lampInverse*doc.Actors[lamp.Index].Matrix,Affine(scaled[lamp.Hash][0]));
        var originIds=doc.Actors.Select(a=>a.Hash).ToHashSet();
        var fm=sources.Section("F-7","Dynamic")!;
        var originalF=new BotwMapDocument("F-7",[fm]);
        var outliers=doc.Actors.Where(a=>BotwMapSources.SectionAt(a.Transform.Position.X,a.Transform.Position.Z)!="E-7").ToList();
        Check(outliers.Count>0);
        var arrival=tree.Transform with {Position=new(12,220,2200)};
        doc.SetTransform(tree.Index,arrival);Save();
        Check(doc.LastTransferCount==1 && !doc.Dirty && !doc.Actors.Any(a=>a.Hash==tree.Hash));
        Check(originIds.Where(id=>id!=tree.Hash).ToHashSet().SetEquals(doc.Actors.Select(a=>a.Hash)));
        var overlay=new BotwMapSources(BotwMapSources.ModRoots(mod).Concat(roots));
        var afterF=new BotwMapDocument("F-7",[overlay.Section("F-7","Dynamic")!]);
        Check(afterF.Actors.Count==originalF.Actors.Count+1 && afterF.Actors.Single(a=>a.Hash==tree.Hash).Transform==arrival);
        var afterE=new BotwMapDocument("E-7",[overlay.Section("E-7","Static")!,overlay.Section("E-7","Dynamic")!]);
        foreach(var b in outliers)Check(afterE.Actors.Single(a=>a.Hash==b.Hash).Transform==b.Transform);
        var fCollision=dest.Replace("E-7-0","F-7-0");
        var fBytes=File.ReadAllBytes(fCollision);var fInstances=Instances(BotwMapDocument.Decode(fBytes));
        Check(!Instances(BotwMapDocument.Decode(File.ReadAllBytes(dest))).ContainsKey(tree.Hash) && fInstances[tree.Hash].Length==8);
        for(int i=0;i<8;i++)Near(Affine(oldLeft[tree.Hash][i])*inverse*(tree with {Transform=arrival}).Matrix,Affine(fInstances[tree.Hash][i]));
        var layer=overlay.Section("F-7","Dynamic")!;
        Save(); Check(doc.LastTransferCount==0 && File.ReadAllBytes(fCollision).AsSpan().SequenceEqual(fBytes) &&
            File.ReadAllBytes(layer.Path).AsSpan().SequenceEqual(layer.Bytes));
        Console.WriteLine($"Verified E-7 -> F-7, eight collision shapes, {outliers.Count} vanilla outliers, existing destination records and repeat export.");
        doc=new BotwMapDocument("E-7",[sources.Section("E-7","Dynamic")!,sources.Section("E-7","Static")!]);
        mod=Path.Combine(scratch,"copy-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(mod); File.WriteAllText(Path.Combine(mod,"rules.txt"),"");
        dest=Path.Combine(mod,"content",rel); next=dest.Replace("E-7-0","E-7-1");
        var copyIndex=doc.Duplicate([tree.Index]).Single(); var copy=doc.Actors[copyIndex];
        Save();
        var together=Instances(BotwMapDocument.Decode(File.ReadAllBytes(dest)));
        Check(together[copy.Hash].SequenceEqual(oldLeft[tree.Hash]) && together[tree.Hash].SequenceEqual(oldLeft[tree.Hash]));
        doc.Undo(); Save();
        Check(!Instances(BotwMapDocument.Decode(File.ReadAllBytes(dest))).ContainsKey(copy.Hash));
        doc.Redo();doc.SetTransform(copy.Index,pose);Save();
        var movedCopy=Instances(BotwMapDocument.Decode(File.ReadAllBytes(next)))[copy.Hash];
        Check(movedCopy.Length==8 && Instances(BotwMapDocument.Decode(File.ReadAllBytes(dest)))[tree.Hash].SequenceEqual(oldLeft[tree.Hash]));
        for(int i=0;i<8;i++) Near(Affine(oldLeft[tree.Hash][i])*inverse*doc.Actors[copy.Index].Matrix,Affine(movedCopy[i]));
        var copy2index=doc.Duplicate([copy.Index]).Single(); var copy2=doc.Actors[copy2index];
        doc.SetTransform(copy2index,arrival);Save();
        var fcopy=File.ReadAllBytes(dest.Replace("E-7-0","F-7-0"));
        var across=Instances(BotwMapDocument.Decode(fcopy))[copy2.Hash];Check(across.Length==8);
        for(int i=0;i<8;i++) Near(Affine(oldLeft[tree.Hash][i])*inverse*(tree with {Transform=arrival}).Matrix,Affine(across[i]));
        Save();Check(File.ReadAllBytes(dest.Replace("E-7-0","F-7-0")).SequenceEqual(fcopy));
        Check(Instances(BotwMapDocument.Decode(File.ReadAllBytes(next)))[copy.Hash].SequenceEqual(movedCopy));
        overlay=new BotwMapSources(BotwMapSources.ModRoots(mod).Concat(roots));
        doc=new BotwMapDocument("E-7",[overlay.Section("E-7","Dynamic")!,overlay.Section("E-7","Static")!]);
        var reopened=doc.Actors.Single(a=>a.Hash==copy.Hash);
        doc.SetTransform(reopened.Index,reopened.Transform with {Position=reopened.Transform.Position+delta});Save();
        var translated=Instances(BotwMapDocument.Decode(File.ReadAllBytes(next)))[copy.Hash];
        for(int i=0;i<8;i++) Near(Affine(movedCopy[i])*Matrix4x4.CreateTranslation(delta),Affine(translated[i]));
        Check(Instances(BotwMapDocument.Decode(File.ReadAllBytes(dest)))[tree.Hash].SequenceEqual(oldLeft[tree.Hash]));
        Console.WriteLine("Verified independent baked copies, undo/redo across saves, rotation/scale, quadrant and section transfers, and repeat export.");
        var beforeDelete=Instances(BotwMapDocument.Decode(File.ReadAllBytes(dest)));
        var beforeCopyDelete=Instances(BotwMapDocument.Decode(File.ReadAllBytes(next)));
        var neighbor=File.ReadAllBytes(next);
        var originalTree=doc.Actors.Single(a=>a.Hash==tree.Hash);
        doc.Delete([originalTree.Index]);Save();
        var deletedBytes=File.ReadAllBytes(dest);
        var afterDelete=Instances(BotwMapDocument.Decode(deletedBytes));
        Check(!afterDelete.ContainsKey(tree.Hash) && afterDelete.Count==beforeDelete.Count-1);
        foreach(var (id,matrices) in afterDelete) Check(matrices.SequenceEqual(beforeDelete[id]));
        Check(File.ReadAllBytes(next).SequenceEqual(neighbor));
        Save();Check(File.ReadAllBytes(dest).SequenceEqual(deletedBytes));
        doc.Undo();Save();
        Check(Instances(BotwMapDocument.Decode(File.ReadAllBytes(dest)))[tree.Hash].SequenceEqual(beforeDelete[tree.Hash]));
        doc.Redo();Save();Check(!Instances(BotwMapDocument.Decode(File.ReadAllBytes(dest))).ContainsKey(tree.Hash));
        var remainingCopy=doc.Actors.Single(a=>a.Hash==copy.Hash);
        doc.Delete([remainingCopy.Index]);Save();
        var afterCopyDelete=Instances(BotwMapDocument.Decode(File.ReadAllBytes(next)));
        Check(!afterCopyDelete.ContainsKey(copy.Hash) && afterCopyDelete.Count==beforeCopyDelete.Count-1);
        foreach(var (id,matrices) in afterCopyDelete) Check(matrices.SequenceEqual(beforeCopyDelete[id]));
        var fromDisk=new BotwMapDocument("E-7",[overlay.Section("E-7","Dynamic")!,overlay.Section("E-7","Static")!]);
        Check(!fromDisk.Actors.Any(a=>a.Hash==copy.Hash || a.Hash==tree.Hash));
        Console.WriteLine("Verified original and reopened copy deletion, other owners unchanged, save/undo/redo and placement reload.");
    }
}
