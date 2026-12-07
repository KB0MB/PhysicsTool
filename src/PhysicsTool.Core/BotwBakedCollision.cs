using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace PhysicsTool.Core;

// Patch the two concatenated Wii U Havok packfiles in place. Shared child meshes,
// instance IDs, tree topology, fixups and the uncompressed resource size stay intact.
internal sealed class BotwBakedCollision(byte[] bytes)
{
    internal sealed record Move(BotwMapActor Before, BotwMapActor After);
    int I(int p) => BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(p));
    ushort U16(int p) => BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(p));
    void Put(int p, int i) => BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(p), i);
    float F(int p) => BitConverter.Int32BitsToSingle(I(p));
    Vector3 V(int p) => new(F(p), F(p+4), F(p+8));
    void Put(int p, Vector3 v)
    {
        ShrineTransform.Finite(v);
        for (int j=0;j<3;j++) Put(p+4*j,BitConverter.SingleToInt32Bits(v[j]));
    }
    static void Require(bool ok)
    {
        if (!ok) throw new InvalidDataException("Unsupported or inconsistent Wii U static collision. Placement export stopped.");
    }
    sealed record Section(int Data, int End, Dictionary<int,int> Links, Dictionary<int,string> Objects);
    Section Read(int start)
    {
        Require(I(start)==0x57e0e057 && unchecked((uint)I(start+4))==0x10c0c010 && I(start+12)==11 &&
            bytes[start+16]==4 && bytes[start+17]==0 && I(start+20)==3);
        int header=checked(start+64+U16(start+62));
        int names=checked(start+I(header+20)), h=header+128;
        Require(bytes.AsSpan(h,8).SequenceEqual("__data__"u8));
        int d=checked(start+I(h+20)), end=checked(d+I(h+24)), global=checked(d+I(h+28)),
            virt=checked(d+I(h+32)), finish=checked(d+I(h+36));
        Require(start<names && names<=d && d<=end && end<=global && global<=virt && virt<=finish && finish<=bytes.Length);
        var links=new Dictionary<int,int>();
        for(int p=end;p+8<=global;p+=8)
        {
            int x=I(p); if(x==-1) break;
            int y=I(p+4); Require(x>=0 && x<end-d && y>=0 && y<end-d);
            links.Add(d+x,d+y);
        }
        var objects=new Dictionary<int,string>();
        for(int p=virt;p+12<=finish;p+=12)
        {
            int x=I(p); if(x==-1) break;
            Require(x>=0 && x<end-d && I(p+4)==0);
            int n=checked(names+I(p+8)); Require(n>=names && n<d);
            int z=Array.IndexOf(bytes,(byte)0,n,Math.Min(128,d-n)); Require(z>=n);
            objects.Add(d+x,Encoding.ASCII.GetString(bytes,n,z-n));
        }
        return new(d,end,links,objects);
    }
    public bool Apply(IReadOnlyDictionary<(uint,int),Move> moves)
    {
        var info=Read(0); int d=info.Data;
        Require(info.Objects.GetValueOrDefault(d)=="StaticCompoundInfo");
        int count=I(d+8), shapes=I(d+20);
        if(count==0) return false;
        int actors=info.Links[d+4];
        Require(count>0 && count<=(info.End-actors)/16);
        var wanted=new Dictionary<int,(int Instance,Vector3 Delta)>();
        for(int i=0;i<count;i++)
        {
            int p=actors+16*i;
            if(!moves.TryGetValue((unchecked((uint)I(p)),I(p+4)),out var move)) continue;
            int first=I(p+8),last=I(p+12);
            if(first<0 && last<0) continue;
            var a=move.Before.Transform; var b=move.After.Transform;
            static float Tile(float f)=>MathF.Floor(f/500);
            if(Tile(a.Position.X)!=Tile(b.Position.X) || Tile(a.Position.Z)!=Tile(b.Position.Z) ||
                a.Rotation!=b.Rotation || a.Scale!=b.Scale ||
                move.Before.Properties.FirstOrDefault(x=>x.Path=="SRTHash")!=move.After.Properties.FirstOrDefault(x=>x.Path=="SRTHash"))
                throw new InvalidOperationException($"{move.Before.Name} ({move.Before.Hash:x8}) has baked collision. Only position moves within the same 500-unit tile are supported; keep its rotation, scale and SRTHash unchanged.");
            int table=info.Links[d+16];
            Require(first>=0 && last>=first && last<shapes && shapes<=(info.End-table)/12);
            for(int n=first;n<=last;n++)
            {
                int row=table+n*12; Require(I(row)==i);
                wanted.Add(n,(I(row+4),b.Position-a.Position));
            }
        }
        if(wanted.Count==0) return false;
        var body=Read(I(d));
        foreach(var (p,type) in body.Objects)
        {
            if(type!="hkpStaticCompoundShape") continue;
            int n=I(p+36); if(n==0) continue;
            int entries=body.Links[p+32]; Require(n>0 && n<=(body.End-entries)/64);
            var changes=new Dictionary<int,Vector3>();
            for(int j=0;j<n;j++)
            {
                int e=entries+64*j;
                if(!wanted.Remove(I(e+60),out var m)) continue;
                Require(m.Instance==j);
                Put(e,V(e)+m.Delta);
                Put(e+12,I(e+12)|2); // Havok's instance has-transform flag in translation.w
                changes.Add(j,m.Delta);
            }
            if(changes.Count!=0) Refit(body,p,n,changes);
        }
        Require(wanted.Count==0);
        return true;
    }

    readonly record struct Box(Vector3 Min, Vector3 Max)
    {
        public Box Union(Box b)=>new(Vector3.Min(Min,b.Min),Vector3.Max(Max,b.Max));
    }
    static Box Decode(Box p,Vector3 lo,Vector3 hi)
    {
        var step=(p.Max-p.Min)/226f;
        return new(p.Min+lo*lo*step,p.Max-hi*hi*step);
    }
    void Refit(Section body,int p,int n,Dictionary<int,Vector3> changes)
    {
        int t=body.Links[p+64], count=I(p+68);
        Require(count==2L*n-1 && count<=(body.End-t)/6);
        var boxes=new Box[count]; var originalParents=new Box[count]; var touched=new bool[count]; var seen=new bool[n];
        int Right(int i)=>2*((bytes[t+6*i+3]&127)<<16|U16(t+6*i+4));
        bool Branch(int i)=>(bytes[t+6*i+3]&128)!=0;
        Box root=new(V(p+80),V(p+96));
        int Scan(int i,Box parent,int depth)
        {
            Require((uint)i<count && depth<128);
            originalParents[i]=parent;
            int e=t+6*i;
            Box old=Decode(parent,new(bytes[e]>>4,bytes[e+1]>>4,bytes[e+2]>>4),
                new(bytes[e]&15,bytes[e+1]&15,bytes[e+2]&15));
            if(Branch(i))
            {
                int right=Scan(i+1,old,depth+1); Require(right==i+Right(i));
                int end=Scan(right,old,depth+1);
                touched[i]=touched[i+1] || touched[right];
                boxes[i]=touched[i]?boxes[i+1].Union(boxes[right]):old; return end;
            }
            int instance=(bytes[e+3]<<16)|U16(e+4);
            Require(instance<n && !seen[instance]); seen[instance]=true;
            var delta=changes.GetValueOrDefault(instance);
            touched[i]=changes.ContainsKey(instance);
            boxes[i]=new(old.Min+delta,old.Max+delta); return i+1;
        }
        Require(Scan(0,root,0)==count);
        // Keep bounds conservative after quantization. The narrow phase still uses the exact translated shape.
        void Encode(int i,Box parent)
        {
            if(!touched[i] && parent==originalParents[i]) return;
            var b=boxes[i]; Vector3 lo=new(),hi=new(); int e=t+6*i;
            for(int a=0;a<3;a++)
            {
                float step=(parent.Max[a]-parent.Min[a])/226f;
                int l=bytes[e+a]>>4,h=bytes[e+a]&15;
                if(parent!=originalParents[i] || parent.Min[a]+l*l*step>b.Min[a] || parent.Max[a]-h*h*step<b.Max[a])
                {
                    l=h=0;
                    while(l<15 && parent.Min[a]+(l+1)*(l+1)*step < b.Min[a]-0.001f) l++;
                    while(h<15 && parent.Max[a]-(h+1)*(h+1)*step > b.Max[a]+0.001f) h++;
                }
                bytes[e+a]=(byte)(l<<4|h); lo[a]=l; hi[a]=h;
            }
            if(Branch(i))
            {
                var child=Decode(parent,lo,hi); Encode(i+1,child); Encode(i+Right(i),child);
            }
        }
        var margin=new Vector3(0.005f);
        var domain=root.Union(new(boxes[0].Min-margin,boxes[0].Max+margin));
        Put(p+80,domain.Min); Put(p+96,domain.Max); Encode(0,domain);
    }
}
