using System.Numerics;
using HKX2;

namespace PhysicsTool.Core;

// Wii U MainField: StaticCompoundInfo followed by a separate physics-system packfile.
// Actor ranges, instance user data and shape-info instance IDs are three different indices.
internal static class BotwCompoundTiles
{
    internal sealed record Output(int Tile,byte[] Bytes,int ActorCount,int ShapeCount);
    internal sealed record DeletedOwner(BotwMapActor Actor,int Tile,byte[] OriginalTile);
    internal static int Quadrant(Vector3 center,Vector3 p) => (p.X>center.X?1:0)+(p.Z>center.Z?2:0);
    static void Check(bool ok,string detail)
    {
        if(!ok) throw new InvalidDataException("Cannot export baked collision: "+detail);
    }
    static byte[] Write(IHavokObject obj,bool body=false)
    {
        using var stream=new MemoryStream();
        var header=HKXHeader.BotwWiiu();
        if(body) header.SectionOffset=16;
        new PackFileSerializer().Serialize(obj,new BinaryWriterEx(stream),header);
        return stream.ToArray();
    }
    static T Read<T>(byte[] bytes) where T:class,IHavokObject =>
        new PackFileDeserializer().Deserialize(new BinaryReaderEx(bytes)) as T ??
        throw new InvalidDataException("Unexpected Havok root in Wii U static compound.");
    readonly record struct Bounds(Vector3 Lo,Vector3 Hi)
    {
        public Bounds Union(Bounds b)=>new(Vector3.Min(Lo,b.Lo),Vector3.Max(Hi,b.Hi));
        public Bounds Transform(Matrix4x4 m)
        {
            var lo=new Vector3(float.PositiveInfinity);var hi=-lo;
            for(int i=0;i<8;i++)
            {
                var p=Vector3.Transform(new((i&1)==0?Lo.X:Hi.X,(i&2)==0?Lo.Y:Hi.Y,(i&4)==0?Lo.Z:Hi.Z),m);
                lo=Vector3.Min(lo,p);hi=Vector3.Max(hi,p);
            }
            ShrineTransform.Finite(lo);ShrineTransform.Finite(hi);return new(lo,hi);
        }
    }
    static Vector3 XYZ(Vector4 v)=>new(v.X,v.Y,v.Z);
    static Bounds Decode(Bounds b,hkcdStaticTreeCodec3Axis6 n)
    {
        Vector3 l=new(n.m_xyz_0>>4,n.m_xyz_1>>4,n.m_xyz_2>>4), h=new(n.m_xyz_0&15,n.m_xyz_1&15,n.m_xyz_2&15);
        var step=(b.Hi-b.Lo)/226;return new(b.Lo+l*l*step,b.Hi-h*h*step);
    }
    static Bounds[] ReadBounds(hkpStaticCompoundShape shape)
    {
        int n=shape.m_instances?.Count??0;
        if(n==0){Check((shape.m_tree.m_nodes?.Count??0)==0,"empty compound has tree nodes.");return [];}
        var result=new Bounds[n];var seen=new bool[n];
        var nodes=shape.m_tree.m_nodes;Check(nodes.Count==2L*n-1,"invalid compound tree size.");
        int Walk(int i,Bounds parent,int depth)
        {
            Check((uint)i<nodes.Count && depth<128,"invalid compound tree.");
            var node=nodes[i];var b=Decode(parent,node);
            int value=(node.m_hiData&127)<<16|node.m_loData;
            if((node.m_hiData&128)==0)
            {
                Check(value<n && !seen[value],"invalid compound leaf.");
                seen[value]=true;result[value]=b;return i+1;
            }
            int right=Walk(i+1,b,depth+1);Check(right==i+2*value,"invalid compound branch.");
            return Walk(right,b,depth+1);
        }
        var domain=shape.m_tree.m_domain;
        Check(Walk(0,new(XYZ(domain.m_min),XYZ(domain.m_max)),0)==nodes.Count,"incomplete compound tree.");
        return result;
    }

    sealed record Piece(ShapeInfo Row,hkpStaticCompoundShapeInstance Instance,Bounds Box);
    sealed class Group(hkpRigidBody body,hkpPhysicsSystem system,string suffix)
    {
        public readonly hkpRigidBody Body=body;
        public readonly hkpPhysicsSystem System=system;
        public readonly string Suffix=suffix;
        public hkpStaticCompoundShape Shape=>(hkpStaticCompoundShape)Body.m_collidable.m_shape;
        public List<Piece> Pieces=[];
        public bool Dirty;
    }
    sealed class Owner(ActorInfo row)
    {
        public readonly ActorInfo Row=row;
        public List<(Group Group,Piece Piece)> Pieces=[];
    }

    sealed class Tile(string name,byte[] bytes)
    {
        public readonly StaticCompoundInfo Info=Read<StaticCompoundInfo>(bytes);
        public readonly string Name=name;
        public hkRootLevelContainer? Root;
        public readonly List<Owner> Owners=[];
        public readonly List<Piece> Unowned=[];
        public readonly Dictionary<string,Group> Groups=[];
        public List<hkpPhysicsSystem> Systems=null!;
        public void Open()
        {
            if(Root!=null) return;
            Root=Read<hkRootLevelContainer>(bytes[checked((int)Info.m_Offset)..]);
            Systems=Root.m_namedVariants.Select(x=>x.m_variant).OfType<hkpPhysicsData>().Single().m_systems;
            var rows=Info.m_ShapeInfo??[];var pieces=new (Group G,Piece P)[rows.Count];
            foreach(var system in Systems)
            foreach(var body in system.m_rigidBodies??[])
            {
                Check(body.m_name.StartsWith(Name+"_",StringComparison.Ordinal) && body.m_collidable.m_shape is hkpStaticCompoundShape,"unknown tile body.");
                var frame=body.m_motion.m_motionState.m_transform;frame.M44=1;
                Check(frame==Matrix4x4.Identity,"non-world-space compound body.");
                var group=new Group(body,system,body.m_name[Name.Length..]);
                Groups.Add(group.Suffix,group);
                var shape=group.Shape;var boxes=ReadBounds(shape);
                for(int i=0;i<boxes.Length;i++)
                {
                    var instance=shape.m_instances[i];int id=checked((int)instance.m_userData);
                    Check((uint)id<rows.Count && pieces[id].P==null && rows[id].m_InstanceId==i,"broken shape-info link.");
                    var piece=new Piece(rows[id],instance,boxes[i]); group.Pieces.Add(piece);pieces[id]=(group,piece);
                }
            }
            var covered=new bool[rows.Count];
            foreach(var row in Info.m_ActorInfo??[])
            {
                var owner=new Owner(row);int index=Owners.Count;Owners.Add(owner);
                if(row.m_ShapeInfoStart==-1 && row.m_ShapeInfoEnd==-1) continue;
                Check(row.m_ShapeInfoStart>=0 && row.m_ShapeInfoEnd<rows.Count,"invalid actor shape range.");
                for(int i=row.m_ShapeInfoStart;i<=row.m_ShapeInfoEnd;i++)
                {
                    Check(!covered[i] && pieces[i].P!=null && (rows[i].m_ActorInfoIndex==index || rows[i].m_ActorInfoIndex==-1),"overlapping actor shape ranges.");
                    covered[i]=true;owner.Pieces.Add(pieces[i]);
                }
            }
            for(int i=0;i<rows.Count;i++) if(!covered[i])
            {
                Check(rows[i].m_ActorInfoIndex==-1 && pieces[i].P!=null,"unmapped shape-info record."); Unowned.Add(pieces[i].P);
            }
        }
        public Group Receive(Group from)
        {
            if(Groups.TryGetValue(from.Suffix,out var existing)) return existing;
            // Clone the body settings, not its instances. A destination may lack this collision layer entirely.
            var body=Read<hkpRigidBody>(Write(from.Body));body.m_name=Name+from.Suffix;
            int group=int.Parse(from.Suffix[(from.Suffix.LastIndexOf('_')+1)..],System.Globalization.CultureInfo.InvariantCulture);
            var system=Systems.Single(s=>s.m_name==$"{Name}_{group}");
            (system.m_rigidBodies??=[]).Add(body);
            var made=new Group(body,system,from.Suffix);Groups.Add(from.Suffix,made);
            return made;
        }
        public byte[] Save()
        {
            Info.m_ActorInfo=[];Info.m_ShapeInfo=[];
            void Add(Piece piece,int owner)
            {
                if(piece.Row.m_ActorInfoIndex!=-1) piece.Row.m_ActorInfoIndex=owner;
                piece.Instance.m_userData=(uint)Info.m_ShapeInfo.Count;
                Info.m_ShapeInfo.Add(piece.Row);
            }
            foreach(var owner in Owners.OrderBy(x=>x.Row.m_HashId))
            {
                int index=Info.m_ActorInfo.Count;Info.m_ActorInfo.Add(owner.Row);
                if(owner.Pieces.Count==0) continue;
                owner.Row.m_ShapeInfoStart=Info.m_ShapeInfo.Count;
                foreach(var pair in owner.Pieces) Add(pair.Piece,index);
                owner.Row.m_ShapeInfoEnd=Info.m_ShapeInfo.Count-1;
            }
            foreach(var piece in Unowned) Add(piece,-1);
            foreach(var g in Groups.Values.Where(g=>g.Dirty))
            {
                if(g.Pieces.Count==0) {g.System.m_rigidBodies.Remove(g.Body);continue;}
                var shape=g.Shape;
                Check((shape.m_instanceExtraInfos?.Count??0)==0 && shape.m_disabledLargeShapeKeyTable.m_occupancyBitField==0,
                    "cannot renumber per-instance overrides.");
                Check(shape.m_numBitsForChildShapeKey is >=0 and <32 && ((ulong)g.Pieces.Count<<shape.m_numBitsForChildShapeKey)<=uint.MaxValue,"compound shape-key capacity exceeded.");
                shape.m_instances=g.Pieces.Select(x=>x.Instance).ToList();
                for(int i=0;i<g.Pieces.Count;i++) g.Pieces[i].Row.m_InstanceId=i;
                BakeTree(g);
            }
            var body=Write(Root!,true);
            var first=Write(Info);Info.m_Offset=(uint)first.Length; first=Write(Info);
            Check(first.Length==Info.m_Offset,"unstable static-compound header.");
            return [.. first,.. body];
        }
    }

    static void BakeTree(Group g)
    {
        int n=g.Pieces.Count;var bounds=new Bounds[2*n-1];var nodes=new hkcdStaticTreeCodec3Axis6[bounds.Length];
        var order=Enumerable.Range(0,n).ToArray();
        void Split(int node,int start,int length)
        {
            var b=g.Pieces[order[start]].Box;
            for(int j=1;j<length;j++) b=b.Union(g.Pieces[order[start+j]].Box);
            bounds[node]=b;int value;
            if(length==1) value=order[start];
            else
            {
                var span=b.Hi-b.Lo;int axis=span.X>span.Y?0:1;if(span.Z>span[axis])axis=2;
                Array.Sort(order,start,length,Comparer<int>.Create((i,j)=>{
                    var a=g.Pieces[i].Box;var b=g.Pieces[j].Box;
                    int c=(a.Lo[axis]+a.Hi[axis]).CompareTo(b.Lo[axis]+b.Hi[axis]);return c!=0?c:i.CompareTo(j);
                }));
                int left=length/2;value=0x800000|left;Split(node+1,start,left);Split(node+2*left,start+left,length-left);
            }
            nodes[node]=new(){m_hiData=(byte)(value>>16),m_loData=(ushort)value};
        }
        Split(0,0,n);var margin=new Vector3(.01f);var domain=new Bounds(bounds[0].Lo-margin,bounds[0].Hi+margin);
        void Encode(int i,Bounds parent)
        {
            var node=nodes[i];var target=bounds[i];
            byte Axis(int a)
            {
                float step=(parent.Hi[a]-parent.Lo[a])/226;int l=0,h=0;
                while(l<15 && parent.Lo[a]+(l+1)*(l+1)*step<target.Lo[a]-.001f) l++;
                while(h<15 && parent.Hi[a]-(h+1)*(h+1)*step>target.Hi[a]+.001f) h++;
                return (byte)(l<<4|h);
            }
            node.m_xyz_0=Axis(0);node.m_xyz_1=Axis(1);node.m_xyz_2=Axis(2);
            if((node.m_hiData&128)==0)return;
            var child=Decode(parent,node);Encode(i+1,child);Encode(i+2*((node.m_hiData&127)<<16|node.m_loData),child);
        }
        Encode(0,domain);g.Shape.m_tree.m_nodes=[..nodes];
        g.Shape.m_tree.m_domain.m_min=new(domain.Lo,0);g.Shape.m_tree.m_domain.m_max=new(domain.Hi,0);
        var state=g.Body.m_motion.m_motionState;
        state.m_objectRadius=Math.Max(state.m_objectRadius,Vector3.Max(Vector3.Abs(domain.Lo),Vector3.Abs(domain.Hi)).Length());
    }

    // A QsTransform stores translation/flags, quaternion and scale/flags in three rows, not an affine matrix.
    static Piece Transform(Piece p,BotwBakedCollision.Move move,Matrix4x4 delta)
    {
        var t=p.Instance.m_transform;
        var pos=new Vector3(t.M11,t.M12,t.M13);var q=new Quaternion(t.M21,t.M22,t.M23,t.M24);var scale=new Vector3(t.M31,t.M32,t.M33);
        var linear=Matrix4x4.CreateScale(scale)*Matrix4x4.CreateFromQuaternion(q)*delta;linear.Translation=Vector3.Zero;
        bool decomposed=Matrix4x4.Decompose(linear,out var s,out var rot,out _);
        var rebuilt=Matrix4x4.CreateScale(s)*Matrix4x4.CreateFromQuaternion(rot);
        bool close=true;
        for(int r=0;r<3;r++) for(int c=0;c<3;c++) close &= Math.Abs(linear[r,c]-rebuilt[r,c]) <= .00005f*Math.Max(1f,Math.Abs(linear[r,c]));
        Check(decomposed && close && s.X>0 && s.Y>0 && s.Z>0,$"{move.Before.Name} would require a mirrored or sheared Havok instance.");
        pos=Vector3.Transform(pos,delta);ShrineTransform.Finite(pos);
        t.M11=pos.X;t.M12=pos.Y;t.M13=pos.Z;t.M21=rot.X;t.M22=rot.Y;t.M23=rot.Z;t.M24=rot.W;t.M31=s.X;t.M32=s.Y;t.M33=s.Z;
        int flags=BitConverter.SingleToInt32Bits(t.M14)|2;
        t.M14=BitConverter.Int32BitsToSingle(s==Vector3.One?flags&~4:flags|4);p.Instance.m_transform=t;
        return p with {Box=p.Box.Transform(delta)};
    }
    internal static bool ContainsOwner(byte[] tile, uint hash, bool includeEmpty) =>
        Read<StaticCompoundInfo>(tile).m_ActorInfo?.Any(r => r.m_HashId == hash && (includeEmpty || r.m_ShapeInfoStart >= 0)) == true;

    internal static void ReadOwnerMeshes(string tileName, byte[] bytes, uint hash, List<HKCLTool.BotwCollisionMesh> result)
    {
        var tile = new Tile(tileName, bytes);
        if (tile.Info.m_ActorInfo?.Any(r => r.m_HashId == hash && r.m_ShapeInfoStart >= 0) != true) return;
        tile.Open();
        foreach (var (group, piece) in tile.Owners.Single(o => o.Row.m_HashId == hash).Pieces)
            HKCLTool.BotwCollisionFileImporter.ExtractInstance(piece.Instance, group.Body.m_name, result);
    }

    internal static Output Insert(string section, int tile, byte[] bytes, BotwMapActor actor, byte[] cooked)
    {
        var dest = new Tile($"{section}-{tile}", bytes);
        var source = new Tile("Compound", cooked);
        dest.Open(); source.Open();
        var srt = unchecked((int)long.Parse(actor.Properties.FirstOrDefault(x => x.Path == "SRTHash")?.Value ?? "0",
            System.Globalization.CultureInfo.InvariantCulture));
        var owner = dest.Owners.SingleOrDefault(o => o.Row.m_HashId == actor.Hash);
        Check(owner == null || (owner.Pieces.Count == 0 && owner.Row.m_SRTHash == srt), "this placement already has a different collision record.");
        if (owner == null)
        {
            owner = new Owner(new() { m_HashId = actor.Hash, m_SRTHash = srt });
            dest.Owners.Add(owner);
        }
        var move = new BotwBakedCollision.Move(actor with { Transform = new(Vector3.Zero, Vector3.Zero, Vector3.One) }, actor);
        foreach (var (from,piece) in source.Owners.SelectMany(o => o.Pieces))
        {
            var g = dest.Receive(from);
            piece.Row.m_ActorInfoIndex = 0; // Save remaps this to the final owner index.
            var placed = Transform(piece, move, actor.Matrix);
            g.Shape.m_numBitsForChildShapeKey = Math.Max(g.Shape.m_numBitsForChildShapeKey, from.Shape.m_numBitsForChildShapeKey);
            g.Pieces.Add(placed); g.Dirty = true; owner.Pieces.Add((g, placed));
        }
        Check(owner.Pieces.Count > 0, "cooked geometry is empty.");
        var result = dest.Save();
        var verify = new Tile(dest.Name, result);
        verify.Open();
        Check(verify.Owners.Single(o => o.Row.m_HashId == actor.Hash).Pieces.Count == owner.Pieces.Count, "generated shape ownership did not round-trip.");
        return new(tile,result,dest.Info.m_ActorInfo.Count,dest.Info.m_ShapeInfo.Count);
    }

    internal static List<Output> Edit(string[] sections,byte[]?[] files,IReadOnlyDictionary<(uint,int),BotwBakedCollision.Move> moves,
        IReadOnlyDictionary<uint,string> routes,IReadOnlyList<BotwBakedCollision.Move> clones,IReadOnlyDictionary<uint,BotwMapActor> removedActors,
        IReadOnlyDictionary<uint,DeletedOwner> snapshots,Action<uint,int> keepForUndo)
    {
        var tiles=files.Select((b,i)=>b==null?null:new Tile($"{sections[i/4]}-{i%4}",b)).ToArray();
        var changed=new HashSet<int>();
        // Index the original tables once. Transfers must not be processed twice during swaps or group moves.
        var owners=new Dictionary<(uint,int),int>();
        static int Srt(BotwMapActor a)=>unchecked((int)long.Parse(a.Properties.FirstOrDefault(x=>x.Path=="SRTHash")?.Value??"0",System.Globalization.CultureInfo.InvariantCulture));
        var donors=clones.Select(c=>(c.Before.Hash,Srt(c.Before))).ToHashSet();
        var donorHashes=donors.Select(d=>d.Hash).ToHashSet();
        var archivedTiles=new Dictionary<byte[],Tile>();
        for(int i=0;i<4;i++) foreach(var row in tiles[i]?.Info.m_ActorInfo??[])
        {
            var key=(row.m_HashId,row.m_SRTHash);
            if(donorHashes.Contains(row.m_HashId)) Check(donors.Contains(key),"source collision SRTHash differs from the placement.");
            if(removedActors.TryGetValue(row.m_HashId,out var deleted))
                Check(Srt(deleted)==row.m_SRTHash,"cannot delete collision with a different SRTHash than the saved placement.");
            if(moves.ContainsKey(key) || donors.Contains(key) || removedActors.ContainsKey(row.m_HashId))
                Check(owners.TryAdd(key,i),"duplicate actor collision in source tiles.");
        }
        // Capture donor instances before moving or deleting any of them in this transaction.
        foreach(var clone in clones)
        {
            Tile source;
            if(owners.TryGetValue((clone.Before.Hash,Srt(clone.Before)),out int src)) source=tiles[src]!;
            else if(snapshots.TryGetValue(clone.Before.Hash,out var saved))
            {
                src=saved.Tile;
                if(!archivedTiles.TryGetValue(saved.OriginalTile,out var archived))
                    archivedTiles[saved.OriginalTile]=archived=new Tile($"{sections[0]}-{src}",BotwMapDocument.Decode(saved.OriginalTile));
                source=archived;
            }
            else continue;
            source.Open();
            var donor=source.Owners.Single(o=>o.Row.m_HashId==clone.Before.Hash && o.Row.m_SRTHash==Srt(clone.Before));
            string section=routes.GetValueOrDefault(clone.After.Hash,sections[0]);
            var center=BotwMapSources.Center(section);
            int dst=section==sections[0] && Quadrant(center,clone.Before.Transform.Position)==Quadrant(center,clone.After.Transform.Position)
                ? src : 4*Array.IndexOf(sections,section)+Quadrant(center,clone.After.Transform.Position);
            var dest=tiles[dst]??throw new InvalidDataException($"Missing destination collision tile {section}-{dst%4}.");
            dest.Open();
            Check(!tiles.Any(t=>(t?.Info.m_ActorInfo??[]).Any(a=>a.m_HashId==clone.After.Hash)),"copy hash already owns collision.");
            var owner=new Owner(new(){m_HashId=clone.After.Hash,m_SRTHash=Srt(clone.After),m_ShapeInfoStart=-1,m_ShapeInfoEnd=-1});
            Check(Matrix4x4.Invert(clone.Before.Matrix,out var inverse),"singular donor transform.");
            foreach(var (from,p) in donor.Pieces)
            {
                Check((from.Shape.m_instanceExtraInfos?.Count??0)==0 && from.Shape.m_disabledLargeShapeKeyTable.m_occupancyBitField==0,
                    "cannot duplicate per-instance collision overrides.");
                var g=source==dest?from:dest.Receive(from);
                var row=new ShapeInfo {m_ActorInfoIndex=p.Row.m_ActorInfoIndex,m_BodyGroup=p.Row.m_BodyGroup,m_BodyLayerType=p.Row.m_BodyLayerType};
                var instance=new hkpStaticCompoundShapeInstance {m_transform=p.Instance.m_transform,m_shape=p.Instance.m_shape,
                    m_filterInfo=p.Instance.m_filterInfo,m_childFilterInfoMask=p.Instance.m_childFilterInfoMask};
                var piece=new Piece(row,instance,p.Box);
                if(clone.Before.Transform!=clone.After.Transform) piece=Transform(piece,clone,inverse*clone.After.Matrix);
                g.Shape.m_numBitsForChildShapeKey=Math.Max(from.Shape.m_numBitsForChildShapeKey,g.Shape.m_numBitsForChildShapeKey);
                g.Pieces.Add(piece);g.Dirty=true;owner.Pieces.Add((g,piece));
            }
            dest.Owners.Add(owner);changed.Add(dst);
        }
        foreach(var (key,src) in owners)
        {
            if(removedActors.ContainsKey(key.Item1))
            {
                var tile=tiles[src]!;tile.Open();
                var removed=tile.Owners.Single(o=>o.Row.m_HashId==key.Item1 && o.Row.m_SRTHash==key.Item2);
                keepForUndo(key.Item1,src);
                foreach(var (group,piece) in removed.Pieces){group.Pieces.Remove(piece);group.Dirty=true;}
                tile.Owners.Remove(removed);changed.Add(src);continue;
            }
            if(!moves.TryGetValue(key,out var move)) continue;
            var to=move.After.Transform.Position;
            Check(move.Before.Properties.FirstOrDefault(x=>x.Path=="SRTHash")==move.After.Properties.FirstOrDefault(x=>x.Path=="SRTHash"),"keep SRTHash unchanged.");
            string name=routes.GetValueOrDefault(key.Item1,sections[0]);
            int dst=4*Array.IndexOf(sections,name)+Quadrant(BotwMapSources.Center(name),to);
            var source=tiles[src]!;var dest=tiles[dst]??throw new InvalidDataException($"Missing destination collision tile {name}-{dst%4}.");
            if(dst!=src)Check(!(dest.Info.m_ActorInfo??[]).Any(a=>a.m_HashId==key.Item1),"destination already has collision for this HashId.");
            source.Open();dest.Open();
            var owner=source.Owners.Single(x=>x.Row.m_HashId==key.Item1 && x.Row.m_SRTHash==key.Item2);
            Check(Matrix4x4.Invert(move.Before.Matrix,out var inv),"singular original actor transform.");
            var delta=inv*move.After.Matrix;
            for(int j=0;j<owner.Pieces.Count;j++)
            {
                var (from,piece)=owner.Pieces[j];var target=dst==src?from:dest.Receive(from);
                var edited=Transform(piece,move,delta);
                if(target==from) from.Pieces[from.Pieces.IndexOf(piece)]=edited;
                else
                {
                    from.Pieces.Remove(piece);target.Pieces.Add(edited);
                    target.Shape.m_numBitsForChildShapeKey=Math.Max(from.Shape.m_numBitsForChildShapeKey,target.Shape.m_numBitsForChildShapeKey);
                }
                target.Dirty=from.Dirty=true;owner.Pieces[j]=(target,edited);
            }
            if(src!=dst){source.Owners.Remove(owner);dest.Owners.Add(owner);}
            changed.Add(src);changed.Add(dst);
        }
        return changed.Order().Select(i=>new Output(i,tiles[i]!.Save(),tiles[i]!.Info.m_ActorInfo.Count,tiles[i]!.Info.m_ShapeInfo.Count)).ToList();
    }
}
