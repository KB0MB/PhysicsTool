using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using BymlLibrary;
using Revrs;
using HKCLTool;
using static HKCLTool.BotwAampWriter;

namespace PhysicsTool.Core;

// The editor keeps the original shape templates across saves so a deletion never
// shifts wall/floor codes from one shape to another.
internal sealed class BotwActorCollisionSave
{
    private readonly string _name, _member, _packPath, _tablePath, _dump;
    private readonly string[] _retail;
    private readonly byte[] _physics;
    private byte[] _expected;
    private readonly string _source;
    private const string Table = "System/Resource/ResourceSizeTable.product.srsizetable";
    private const string Info = "Actor/ActorInfo.product.sbyml";
    private readonly string _infoPath, _mod;
    internal string? Profile { get; private set; }
    internal string? RuntimeProfile => Profile switch
    {
        "MapConstActive" => "MapDynamicActive",
        "MapConstPassive" => "MapDynamicPassive",
        _ => null
    };
    internal readonly record struct ShapeSource(int TemplateIndex, bool? NoClimb = null);
    private readonly AampReadObject[] _templates;
    // Generated meshes inherit the first authored shape's surface settings.
    private AampReadObject Template(int index) => _templates[index == -1 ? 0 : index];
    internal bool HasNoClimb(int index) => Template(index).Find("wall_code")?.AsString() == "NoClimb";
    internal string Destination => _packPath;
    internal bool ResourceBody { get; }
    internal bool GeneratedResource { get; }
    private string PrivateHkrb => $"{_name}/{_name}_PhysicsTool.hkrb";

    internal BotwActorCollisionSave(string name, string dump, string mod, BotwMapSource source)
    {
        if (name.Length == 0 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
            throw new InvalidDataException("Invalid actor name.");
        _name = name; _dump = dump; _retail = BotwMapSources.FindRoots(dump).ToArray();
        string dlc = BotwMapDocument.CemuMainFieldRoot(mod) ?? throw new NotSupportedException("Direct actor saves require a Wii U Cemu overlay.");
        string content = Path.Combine(Directory.GetParent(dlc)!.Parent!.FullName,"content");
        string relative = $"Actor/Pack/{name}.sbactorpack";
        _infoPath=Path.Combine(content,Info); _mod=mod;
        _packPath = Path.GetFullPath(Path.Combine(content,relative)); _tablePath = Path.Combine(content,Table);
        Guard(_packPath); Guard(_tablePath);
        if (source.Entry != null || !(_retail.Any(r => Same(Path.Combine(r,relative),source.Path)) || Same(_packPath,source.Path)))
            throw new NotSupportedException("The effective actor pack is not a loose content actor pack.");
        _source = source.Path; _expected = source.Bytes;
        var arc = BotwSarcArchive.Parse(_expected);
        if (arc.LittleEndian) throw new NotSupportedException("Direct actor saves require a Wii U actor pack.");
        byte[] Entry(string path) => arc.Read(arc.Entries.SingleOrDefault(e=>e.Name==path) ??
            throw new NotSupportedException("The actor pack does not own "+path)).ToArray();
        var link = BotwAampReader.Read(Entry($"Actor/ActorLink/{name}.bxml")).Root;
        Profile=link.Objects.SingleOrDefault(o=>o.Find("ProfileUser")!=null)?.Find("ProfileUser")?.AsString();
        if (link.Objects.Select(o=>o.Find("PhysicsUser")?.AsString()).SingleOrDefault(p=>p!=null) != name)
            throw new NotSupportedException("The actor uses shared or external physics.");
        _member = $"Actor/Physics/{name}.bphysics"; _physics = Entry(_member);
        var root=BotwAampReader.Read(_physics).Root;
        if (root.FindChild("ParamSet")?.FindChild("RigidBodySet")?.Children is [var set] &&
            set.Objects.Any(o=>o.Find("type")?.AsString()=="from_resource"))
        {
            if(set.Children is not [var body] || body.Objects is not [var p] ||
                p.Find("motion_type")?.AsString()!="Fixed" || string.IsNullOrWhiteSpace(p.Find("rigid_body_name")?.AsString()) ||
                !string.IsNullOrEmpty(p.Find("bone")?.AsString()) || !string.IsNullOrEmpty(p.Find("link_matrix")?.AsString()))
                throw new NotSupportedException("Resource collision replacement requires one fixed, unbound body.");
            ResourceBody=true;
            GeneratedResource=set.Objects.Any(o=>o.Find("setup_file_path")?.AsString()==PrivateHkrb)
                && arc.Entries.Any(e=>e.Name=="Physics/RigidBody/"+PrivateHkrb);
            _templates=[];
        }
        else _templates = Body(root).Objects.Where(o=>o.Find("shape_type")!=null).ToArray();
    }
    private static bool Same(string a,string b) => Path.GetFullPath(a).Equals(Path.GetFullPath(b),StringComparison.OrdinalIgnoreCase);
    private void Guard(string path)
    {
        if (!Same(path,BotwMapDocument.ResolveExportPath(path)) || _retail.Append(_dump).Any(r =>
            Path.GetFullPath(path).StartsWith(Path.TrimEndingDirectorySeparator(BotwMapDocument.ResolveExportPath(r))+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Refusing to write to the dump or through a linked overlay path.");
    }
    private static AampReadList Body(AampReadList root)
    {
        var sets = root.FindChild("ParamSet")?.FindChild("RigidBodySet");
        if (sets?.Children is not [var set] || set.Children is not [var body] ||
            !set.Objects.Any(o=>o.Find("type")?.AsString()=="from_shape_type"))
            throw new NotSupportedException("Direct save supports a single inline rigid body.");
        var p = body.Objects.SingleOrDefault(o=>o.Find("rigid_body_name")!=null);
        var shapes = body.Objects.Where(o=>o.Find("shape_type")!=null).ToArray();
        if (p?.Find("motion_type")?.AsString()!="Fixed" || !string.IsNullOrEmpty(p.Find("bone")?.AsString()) ||
            !string.IsNullOrEmpty(p.Find("link_matrix")?.AsString()) || shapes.Length==0 ||
            p.Find("shape_num")?.AsInt32()!=shapes.Length || shapes.Where((s,i)=>s.Hash!=Crc32($"ShapeParam_{i}") ||
                s.Find("shape_type")?.AsString()!="polytope").Any())
            throw new NotSupportedException("Direct save supports fixed, unbound polytope shapes.");
        return body;
    }
    private byte[] Edit(IReadOnlyList<BotwCollisionMesh> meshes,IReadOnlyList<ShapeSource> sources)
    {
        if (meshes.Count==0 || meshes.Count!=sources.Count) throw new InvalidOperationException("No collision shapes to save.");
        var data = BotwAampReader.Read(_physics);
        var root = SidecarConnectionEditing.Clone(data.Root);
        var set = root.Children.Single(c=>c.NameHash==Crc32("ParamSet")).Children.Single(c=>c.NameHash==Crc32("RigidBodySet")).Children.Single();
        var body=set.Children.Single();
        static AampParameterNode String32(string key,string value) =>
            AampParameterNode.Raw(Crc32(key),7,Encoding.UTF8.GetBytes(value+"\0"));
        if(ResourceBody)
        {
            var settings=set.Objects.Single(o=>o.Parameters.Any(p=>p.NameHash==Crc32("type")));
            settings.Parameters.RemoveAll(p=>p.NameHash==Crc32("setup_file_path"));
            Set(settings,String32("type","from_shape_type"));
        }
        var header = body.Objects.Single(o=>o.Parameters.Any(p=>p.NameHash==Crc32("rigid_body_name")));
        body.Objects.RemoveAll(o=>_templates.Any(s=>s.Hash==o.NameHash));
        static void Set(AampObjectNode obj,AampParameterNode value)
        {
            uint hash = value.NameHash ?? Crc32(value.Name);
            obj.Parameters.RemoveAll(p=>(p.NameHash ?? Crc32(p.Name))==hash);
            obj.Parameters.Add(value);
        }
        var lo = new Vector3(float.MaxValue); var hi = new Vector3(float.MinValue);
        for (int i=0;i<meshes.Count;i++)
        {
            var mesh=meshes[i]; var source=sources[i]; var template=ResourceBody ? null : Template(source.TemplateIndex);
            var vertices=mesh.Vertices.Distinct().ToArray();
            if (vertices.Length is <4 or >1024 || vertices.Any(v=>!TotkPolytopeBuilder.Finite(v)))
                throw new InvalidDataException("Each actor polytope needs 4 to 1024 finite hull vertices.");
            if (!BotwCollisionMaterials.Names.Contains(mesh.Material)) throw new InvalidDataException("Unknown actor collision material: "+mesh.Material);
            var shape = new AampObjectNode($"ShapeParam_{i}");
            if(template==null)
            {
                shape.Parameters.Add(String32("shape_type","polytope"));
                shape.Parameters.Add(String32("sub_material",""));
                shape.Parameters.Add(String32("floor_code","None"));
                shape.Parameters.Add(String32("wall_code","None"));
            }
            else
            {
                var oldVertices=Enumerable.Range(0,template.Find("vertex_num")!.AsInt32()).Select(j=>Crc32($"vertex_{j}")).ToHashSet();
                foreach (var p in template.Parameters.Where(p=>!oldVertices.Contains(p.Hash)))
                    shape.Parameters.Add(AampParameterNode.Raw(p.Hash,p.Type,p.Bytes));
            }
            if (source.NoClimb is bool enabled && enabled != (template?.Find("wall_code")?.AsString()=="NoClimb"))
            {
                // BotW wall_code is a String32 (AAMP type 7) when authored.
                Set(shape,AampParameterNode.Raw(Crc32("wall_code"),template?.Find("wall_code")?.Type ?? 7,
                    Encoding.UTF8.GetBytes(enabled ? "NoClimb\0" : "None\0")));
            }
            var mat=mesh.Material["Material_".Length..];
            if (template?.Find("material")?.AsString()!=mat)
            {
                Set(shape,AampParameterNode.Raw(Crc32("material"),template?.Find("material")?.Type ?? 7,Encoding.UTF8.GetBytes(mat+"\0")));
                if (template?.Find("sub_material") is {} sub) Set(shape,AampParameterNode.Raw(sub.Hash,sub.Type,[0]));
            }
            Set(shape,AampParameterNode.Integer("vertex_num",vertices.Length));
            for (int j=0;j<vertices.Length;j++)
            {
                shape.Parameters.Add(AampParameterNode.Vector3($"vertex_{j}",vertices[j]));
                lo=Vector3.Min(lo,vertices[j]); hi=Vector3.Max(hi,vertices[j]);
            }
            body.Objects.Add(shape);
        }
        Set(header,AampParameterNode.Integer("shape_num",meshes.Count));
        Set(header,AampParameterNode.Vector3("bounding_center",(lo+hi)/2));
        Set(header,AampParameterNode.Vector3("bounding_extents",hi-lo));
        uint U(int i)=>BinaryPrimitives.ReadUInt32LittleEndian(_physics.AsSpan(i));
        return WriteArchive(data.Type,root,U(4),U(8),U(16));
    }
    private byte[] LinkMesh(IReadOnlyList<BotwCollisionMesh> meshes,out byte[] hkrb)
    {
        var data=BotwAampReader.Read(_physics);
        var set=data.Root.FindChild("ParamSet")!.FindChild("RigidBodySet")!.Children.Single();
        var settings=set.Objects.Single(o=>o.Find("type")!=null);
        var body=set.Children.Single();
        var param=body.Objects.Single(o=>o.Find("rigid_body_name")!=null);
        hkrb=BotwCollisionBuilder.CookActor(meshes,param.Find("rigid_body_name")!.AsString());
        var root=SidecarConnectionEditing.Clone(data.Root);
        var cloned=root.Children.Single(c=>c.NameHash==Crc32("ParamSet")).Children.Single(c=>c.NameHash==Crc32("RigidBodySet")).Children.Single();
        var header=cloned.Objects.Single(o=>o.NameHash==settings.Hash);
        header.Parameters.RemoveAll(p=>p.NameHash==Crc32("type") || p.NameHash==Crc32("setup_file_path"));
        header.Parameters.Add(AampParameterNode.Raw(Crc32("type"),7,Encoding.UTF8.GetBytes("from_resource\0")));
        header.Parameters.Add(AampParameterNode.String256Value("setup_file_path",PrivateHkrb));
        var rigid=cloned.Children.Single();
        rigid.Objects.RemoveAll(o=>_templates.Any(s=>s.Hash==o.NameHash));
        var pbody=rigid.Objects.Single(o=>o.NameHash==param.Hash);
        pbody.Parameters.RemoveAll(p=>p.NameHash==Crc32("shape_num") || p.NameHash==Crc32("bounding_center") || p.NameHash==Crc32("bounding_extents"));
        var lo=meshes.SelectMany(m=>m.Vertices).Aggregate(Vector3.Min);
        var hi=meshes.SelectMany(m=>m.Vertices).Aggregate(Vector3.Max);
        pbody.Parameters.Add(AampParameterNode.Vector3("bounding_center",(lo+hi)/2));
        pbody.Parameters.Add(AampParameterNode.Vector3("bounding_extents",hi-lo));
        uint U(int i)=>BinaryPrimitives.ReadUInt32LittleEndian(_physics.AsSpan(i));
        return WriteArchive(data.Type,root,U(4),U(8),U(16));
    }
    private byte[] ChangeLinkProfile(byte[] bytes,string profile)
    {
        var data=BotwAampReader.Read(bytes);
        var root=SidecarConnectionEditing.Clone(data.Root);
        var obj=root.Objects.Single(o=>o.Parameters.Any(p=>p.NameHash==Crc32("ProfileUser")));
        int at=obj.Parameters.FindIndex(p=>p.NameHash==Crc32("ProfileUser"));
        obj.Parameters[at]=AampParameterNode.Raw(Crc32("ProfileUser"),obj.Parameters[at].Type,Encoding.UTF8.GetBytes(profile+"\0"));
        uint U(int i)=>BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i));
        return WriteArchive(data.Type,root,U(4),U(8),U(16));
    }
    private byte[] ChangeInfoProfile(byte[] bytes,string profile)
    {
        var raw=BotwMapDocument.Decode(bytes);
        if(!raw.AsSpan().StartsWith("BY"u8)) throw new InvalidDataException("Expected Wii U ActorInfo.");
        ushort version=BinaryPrimitives.ReadUInt16BigEndian(raw.AsSpan(2));
        var data=Byml.FromBinary(raw);
        var rows=data.GetMap()["Actors"].GetArray().Select(a=>a.GetMap()).Where(a=>a["name"].GetString()==_name).ToArray();
        if(rows.Length!=1 || !rows[0].TryGetValue("profile",out var p) || p.GetString()!=Profile)
            throw new IOException("ActorInfo and the actor pack do not agree on the current profile. No files were saved.");
        rows[0]["profile"]=new Byml(profile);
        return BotwYaz0.Encode(data.ToBinary(Endianness.Big,version));
    }
    internal void Save(IReadOnlyList<BotwCollisionMesh> meshes,IReadOnlyList<ShapeSource> sources,bool triangleMesh=false,bool simpleBox=false,bool enableRuntime=false)
    {
        Guard(_packPath); Guard(_tablePath);
        bool existed=File.Exists(_packPath);
        bool Current() => File.Exists(_packPath)==existed && File.ReadAllBytes(existed?_packPath:_source).AsSpan().SequenceEqual(_expected);
        if (!Current()) throw new IOException("The actor pack changed. Reopen collision tools before saving.");
        byte[] hkrb=[];
        bool resource=(ResourceBody && !simpleBox) || triangleMesh;
        var physics=resource ? LinkMesh(meshes,out hkrb) : Edit(meshes,sources);
        var changes=new Dictionary<string,byte[]>{[_member]=physics};
        byte[]? infoBefore=null, infoAfter=null;
        string? nextProfile=null;
        if(enableRuntime)
        {
            nextProfile=RuntimeProfile ?? throw new InvalidOperationException("This actor has no supported runtime profile conversion.");
            Guard(_infoPath);
            string active=BotwMapSources.ModRoots(_mod).Concat(_retail).Select(r=>Path.Combine(r,Info)).FirstOrDefault(File.Exists)
                ?? throw new FileNotFoundException("ActorInfo was not found.");
            bool own=Same(active,_infoPath);
            if(!own && !_retail.Any(r=>Same(Path.Combine(r,Info),active)))
                throw new IOException("A different overlay ActorInfo takes precedence. No files were saved.");
            var bytes=File.ReadAllBytes(active);
            if(own) infoBefore=bytes;
            infoAfter=ChangeInfoProfile(bytes,nextProfile);
            var archive=BotwSarcArchive.Parse(_expected);
            string member=$"Actor/ActorLink/{_name}.bxml";
            changes[member]=ChangeLinkProfile(archive.Read(archive.Entries.Single(e=>e.Name==member)).ToArray(),nextProfile);
        }
        var hkPath="Physics/RigidBody/"+PrivateHkrb;
        if(resource) changes[hkPath]=hkrb;
        var packed=BotwPlacementFlags.Repack(BotwMapDocument.Decode(_expected),changes);
        var encoded=BotwYaz0.Encode(packed);
        if (_expected.AsSpan().StartsWith("Yaz0"u8)) _expected.AsSpan(8,8).CopyTo(encoded.AsSpan(8));
        var check=BotwPlacementCollision.ReadActorPack(BotwSarcArchive.Parse(encoded),_name,default);
        if (check.Partial || check.Meshes.Count==0 || (resource
            ? check.Meshes.Sum(m=>m.TriangleCount)!=meshes.Sum(m=>m.TriangleCount)
            : check.Meshes.Count!=meshes.Count || check.Meshes.Where((m,i)=>
            m.Material!=meshes[i].Material || !m.Vertices.ToHashSet().SetEquals(meshes[i].Vertices)).Any()))
            throw new InvalidDataException("Reopened actor collision did not match the preview.");
        byte[]? previous=File.Exists(_tablePath)?File.ReadAllBytes(_tablePath):null;
        var table=BotwMapDocument.Decode(previous ?? File.ReadAllBytes(_retail.Select(r=>Path.Combine(r,Table)).First(File.Exists)));
        var budgets=new Dictionary<string,uint>{
            [$"Actor/Pack/{_name}.bactorpack"]=checked((uint)((packed.LongLength+31 & ~31L)+0x400)),
            [_member]=checked((uint)((physics.LongLength+31 & ~31L)+0x1000+meshes.Sum(m=>32L*m.Vertices.Count+256))) };
        if(resource) budgets[hkPath]=checked((uint)((hkrb.LongLength+31 & ~31L)+0x1000));
        if(infoAfter!=null) budgets["Actor/ActorInfo.product.byml"]=checked((uint)((BotwMapDocument.Decode(infoAfter).LongLength+31 & ~31L)+0x1000));
        bool raised=BotwPlacementFlags.RaiseBudgets(ref table,budgets,allowNew:true);
        if (!Current() || File.Exists(_tablePath)!=(previous!=null) || previous!=null && !File.ReadAllBytes(_tablePath).AsSpan().SequenceEqual(previous))
            throw new IOException("The mod changed during the save. Reopen collision tools.");
        Directory.CreateDirectory(Path.GetDirectoryName(_packPath)!);
        if(infoAfter!=null && (File.Exists(_infoPath)!=(infoBefore!=null) || infoBefore!=null && !File.ReadAllBytes(_infoPath).AsSpan().SequenceEqual(infoBefore)))
            throw new IOException("ActorInfo changed during the save. Reopen collision tools.");
        if (raised) { Directory.CreateDirectory(Path.GetDirectoryName(_tablePath)!); AtomicFile.WriteAllBytes(_tablePath,BotwYaz0.Encode(table)); }
        bool wroteInfo=false;
        try
        {
            if(infoAfter!=null){ AtomicFile.WriteAllBytes(_infoPath,infoAfter); wroteInfo=true; }
            AtomicFile.WriteAllBytes(_packPath,encoded);
        }
        catch
        {
            if(wroteInfo){ if(infoBefore==null) File.Delete(_infoPath); else AtomicFile.WriteAllBytes(_infoPath,infoBefore); }
            if(raised){ if(previous==null) File.Delete(_tablePath); else AtomicFile.WriteAllBytes(_tablePath,previous); }
            throw;
        }
        if(nextProfile!=null) Profile=nextProfile;
        _expected=encoded;
    }
}
