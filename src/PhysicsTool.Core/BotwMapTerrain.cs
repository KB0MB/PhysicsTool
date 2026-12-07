using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using HKCLTool;

namespace PhysicsTool.Core;

// Ice Spear TSCB selection, sparse water fallback and native height grids.
// Copyright 2018 Max Bebok and contributors; GPL-3.0, see Ice-Spear-LICENSE.txt.
internal static class BotwMapTerrain
{
    internal const float HeightScale = .0122075f;
    internal sealed record Tile(string Name, float X, float Z, float Size, Tile? Source = null);
    internal static List<Tile> Tiles(byte[] bytes)
    {
        if (bytes.Length < 52 || !bytes.AsSpan().StartsWith("TSCB"u8)) throw new InvalidDataException("Invalid TSCB header.");
        int U(int offset) => checked((int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(offset,4)));
        float F(int offset) => BinaryPrimitives.ReadSingleBigEndian(bytes.AsSpan(offset,4));
        int count=U(28), table=checked(48+U(48));
        if (count is <1 or >100000 || table+(long)count*4>bytes.Length) throw new InvalidDataException("Invalid TSCB table.");
        var tiles=new List<Tile>();
        for(int i=0;i<count;i++)
        {
            int pointer=table+i*4,p=checked(pointer+U(pointer)),name=checked(p+32+U(p+32));
            int end=Array.IndexOf(bytes,(byte)0,name);
            if(end<0 || end-name>32) throw new InvalidDataException("Invalid terrain tile name.");
            tiles.Add(new(Encoding.ASCII.GetString(bytes,name,end-name),F(p)*500,F(p+4)*500,F(p+8)*500));
        }
        return tiles;
    }
    internal static IReadOnlyList<Tile> Select(IReadOnlyList<Tile> tiles,string section,float minimumSize=62.5f)
    {
        var center=BotwMapSources.Center(section);
        var index=tiles.ToDictionary(t=>(t.Size,t.X,t.Z)); var result=new List<Tile>();
        void Visit(Tile t)
        {
            float half=t.Size/2;
            if(Math.Abs(t.X-center.X)>500+half || Math.Abs(t.Z-center.Z)>500+half)return;
            if(t.Source == null && t.Size>minimumSize)
            {
                var children = new List<Tile>(4);
                bool subdivide = false;
                foreach(int x in new[]{-1,1})foreach(int z in new[]{-1,1})
                {
                    float cx=t.X+x*half/2, cz=t.Z+z*half/2;
                    if(index.TryGetValue((half,cx,cz),out var child)) { children.Add(child); subdivide=true; }
                    else children.Add(new Tile(t.Name+"/q"+children.Count,cx,cz,half,t));
                }
                if(subdivide){foreach(var child in children)Visit(child);return;}
            }
            result.Add(t);
        }
        float largest=tiles.Max(t=>t.Size);
        foreach(var t in tiles.Where(t=>t.Size==largest))Visit(t);
        return result;
    }
    internal static VisualModelData? Load(BotwMapSources sources,string section,CancellationToken cancellation)
    {
        if(sources.Read("Terrain/A/MainField.tscb") is not {} source)return null;
        var tiles=Tiles(source.Bytes); var selected=Select(tiles,section);
        var surface=sources.TerrainSurface(source.Bytes, cancellation);
        var model=new VisualModelData { BoundsMinimum=new(float.MaxValue),BoundsMaximum=new(float.MinValue) };
        var archives=new Dictionary<string,BotwSarcArchive?>(); var waters=new Dictionary<string,byte[]?>();
        byte[]? Data(Tile tile,string kind,bool optional=false)
        {
            string file=(Convert.ToUInt64(tile.Name,16)/4*4).ToString("X")+"."+kind+".sstera";
            if(!archives.TryGetValue(file,out var archive))
            {
                var resource=sources.Read("Terrain/A/MainField/"+file);
                archives[file]=archive=resource==null?null:BotwSarcArchive.Parse(resource.Bytes);
            }
            var entry=archive?.Entries.FirstOrDefault(e=>e.Name==tile.Name+"."+kind);
            if(entry!=null)return archive!.Read(entry).ToArray();
            if(optional)return null;
            throw new FileNotFoundException("Missing terrain resource: "+tile.Name+"."+kind);
        }
        byte[]? Water(Tile t)
        {
            if(!waters.TryGetValue(t.Name,out var water))waters[t.Name]=water=Data(t,"water.extm",true);
            return water;
        }
        var sourceTiles=selected.Select(t=>t.Source??t).Distinct().ToArray();
        var grids=new Dictionary<(float,float,float),byte[]>();
        foreach(var t in sourceTiles)
        {
            cancellation.ThrowIfCancellationRequested();
            var raw=Data(t,"mate")!;
            if(raw.Length is not (4 or 262144)) throw new InvalidDataException("Unexpected terrain material grid size.");
            grids.Add((t.Size,t.X,t.Z),raw);
        }
        var padded=new Dictionary<Tile,byte[]>();
        var grounds=new List<(Tile Tile,VisualModelMesh Mesh)>();
        var indicesBySide=new Dictionary<int,uint[]>();
        foreach(var tile in selected)
        {
            cancellation.ThrowIfCancellationRequested();
            var sourceTile=tile.Source ?? tile;
            byte[] heights=Data(sourceTile,"hght")!;
            if(!padded.TryGetValue(sourceTile,out var grid))
                padded[sourceTile]=grid=PadMaterialGrid((dx,dz)=>grids.GetValueOrDefault((sourceTile.Size,sourceTile.X+dx*sourceTile.Size,sourceTile.Z+dz*sourceTile.Size)));
            if(heights.Length!=256*256*2)throw new InvalidDataException("Unexpected terrain grid size.");
            float fraction=tile.Size/sourceTile.Size;
            float ox=(tile.X-sourceTile.X)/sourceTile.Size+(1-fraction)/2;
            float oz=(tile.Z-sourceTile.Z)/sourceTile.Size+(1-fraction)/2;
            if(tile.Source!=null) heights=CropHeights(heights,ox,oz,fraction);
            int n=GridSide(heights,tile.Size); var vertices=new float[n*n*8];
            float Height(float x,float z)
            {
                int x0=(int)x,z0=(int)z,x1=Math.Min(x0+1,255),z1=Math.Min(z0+1,255);
                float H(int a,int b)=>BinaryPrimitives.ReadUInt16LittleEndian(heights.AsSpan((b*256+a)*2))*HeightScale;
                float a=H(x0,z0)*(1-(x-x0))+H(x1,z0)*(x-x0),b=H(x0,z1)*(1-(x-x0))+H(x1,z1)*(x-x0);
                return a*(1-(z-z0))+b*(z-z0);
            }
            for(int z=0;z<n;z++)for(int x=0;x<n;x++)
            {
                int i=(z*n+x)*8;
                float u=x/(float)(n-1),v=z/(float)(n-1);
                vertices[i]=tile.X+(u-.5f)*tile.Size; vertices[i+1]=Height(u*255,v*255);
                vertices[i+2]=tile.Z+(v-.5f)*tile.Size; vertices[i+6]=MaterialUv(ox+fraction*u);vertices[i+7]=MaterialUv(oz+fraction*v);
            }
            if(!indicesBySide.TryGetValue(n,out var indices))indicesBySide[n]=indices=GridIndices(n);
            var mesh=new VisualModelMesh {Name="Terrain/"+tile.Name,Vertices=vertices,Indices=indices,Material=new(){Field=new(false,surface,grid)}};
            grounds.Add((tile,mesh)); model.Meshes.Add(mesh);
            var water=tile.Source == null ? Water(tile) : null;
            if(water==null)
                foreach(var parent in tiles.Where(t=>t.Size>tile.Size && Math.Abs(t.X-tile.X)+tile.Size/2<=t.Size/2+.00001f && Math.Abs(t.Z-tile.Z)+tile.Size/2<=t.Size/2+.00001f).OrderBy(t=>t.Size))
                    if(Water(parent) is {} coarse){water=BotwTerrainWater.Resample(coarse,parent,tile);break;}
            if(water!=null && BotwTerrainWater.Create(water,heights,tile,surface:surface) is {} waterMesh)model.Meshes.Add(waterMesh);
        }
        BotwTerrainStitch.Join(grounds);
        foreach(var mesh in model.Meshes)
        {
            model.TriangleCount+=mesh.Indices.Length/3;
            for(int i=0;i<mesh.Vertices.Length;i+=8){var p=new Vector3(mesh.Vertices[i],mesh.Vertices[i+1],mesh.Vertices[i+2]);model.BoundsMinimum=Vector3.Min(model.BoundsMinimum,p);model.BoundsMaximum=Vector3.Max(model.BoundsMaximum,p);}
        }
        return model;
    }
    // MATE texels are cell centers, not shared vertices. At a tile boundary the
    // shader must mix the two adjacent cells, including all four at a corner.
    internal static float MaterialUv(float u) => (u*256f+.5f)/257f;
    internal static byte[] PadMaterialGrid(Func<int,int,byte[]?> lookup)
    {
        var neighbors=new byte[3,3][];
        var center=lookup(0,0)!;
        bool uniform=center.Length==4;
        for(int z=-1;z<=1;z++)for(int x=-1;x<=1;x++)
        {
            var tile=lookup(x,z);neighbors[x+1,z+1]=tile!;
            if(tile!=null && (tile.Length!=4 || !tile.AsSpan().SequenceEqual(center)))uniform=false;
        }
        if(uniform)return center;
        var result=new byte[258*258*4];
        void Copy(int x,int z)
        {
            int dx=x<0?-1:x>=256?1:0,dz=z<0?-1:z>=256?1:0;
            var src=neighbors[dx+1,dz+1];
            int u=(x+256)%256,v=(z+256)%256;
            if(src==null){src=center;u=Math.Clamp(x,0,255);v=Math.Clamp(z,0,255);}
            src.AsSpan(src.Length==4?0:4*(v*256+u),4).CopyTo(result.AsSpan(4*((z+1)*258+x+1)));
        }
        for(int z=0;z<256;z++)
        {
            var row=result.AsSpan(4*((z+1)*258+1),256*4);
            if(center.Length==4)System.Runtime.InteropServices.MemoryMarshal.Cast<byte,int>(row).Fill(BitConverter.ToInt32(center));
            else center.AsSpan(z*256*4,256*4).CopyTo(row);
            Copy(-1,z);Copy(256,z);
        }
        for(int x=-1;x<=256;x++){Copy(x,-1);Copy(x,256);}
        return result;
    }
    internal static byte[] CropHeights(byte[] source,float ox,float oz,float fraction)
    {
        var result=new byte[256*256*2];
        double Read(int x,int z)=>BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan((z*256+x)*2));
        Func<int,int,double> sample=Read;
        for(int z=0;z<256;z++)for(int x=0;x<256;x++)
        {
            double h=BotwTerrainWater.TriangleHeight(sample,ox*255+x*fraction,oz*255+z*fraction,256);
            BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan((z*256+x)*2),(ushort)Math.Round(h));
        }
        return result;
    }
    internal static int GridSide(byte[] heights,float size)
    {
        if(heights.Length!=256*256*2)throw new InvalidDataException("Unexpected terrain height grid size.");
        float H(int x,int z)=>BinaryPrimitives.ReadUInt16LittleEndian(heights.AsSpan((z*256+x)*2))*HeightScale;
        float Sample(float x,float z)
        {
            int a=(int)x,b=(int)z;float u=x-a,v=z-b;
            return (H(a,b)*(1-u)+H(Math.Min(a+1,255),b)*u)*(1-v)
                +(H(a,Math.Min(b+1,255))*(1-u)+H(Math.Min(a+1,255),Math.Min(b+1,255))*u)*v;
        }
        // Test the triangulated surface, not bilinear height interpolation.
        // Flat tiles remain cheap; cliff intersections retain authored samples.
        foreach(int side in new[]{65,129})
        {
            if(size/(side-1)>1)continue;
            var coarse=new float[side*side];
            for(int z=0;z<side;z++)for(int x=0;x<side;x++)coarse[z*side+x]=Sample(x*255f/(side-1),z*255f/(side-1));
            bool accurate=true;
            for(int z=0;z<256 && accurate;z++)for(int x=0;x<256;x++)
            {
                float gx=x*(side-1)/255f,gz=z*(side-1)/255f;
                int ix=Math.Min((int)gx,side-2),iz=Math.Min((int)gz,side-2);
                float u=gx-ix,v=gz-iz,a=coarse[iz*side+ix],b=coarse[(iz+1)*side+ix];
                float c=coarse[(iz+1)*side+ix+1],d=coarse[iz*side+ix+1];
                float y=v>=u ? a+(b-a)*v+(c-b)*u : a+(d-a)*u+(c-d)*v;
                if(Math.Abs(y-H(x,z))>.05f){accurate=false;break;}
            }
            if(accurate)return side;
        }
        return 256;
    }
    internal static uint[] GridIndices(int side)
    {
        var indices=new uint[(side-1)*(side-1)*6];int j=0;
        for(uint z=0;z<side-1;z++)for(uint x=0;x<side-1;x++)
        {uint a=z*(uint)side+x,b=a+(uint)side;indices[j++]=a;indices[j++]=b;indices[j++]=b+1;indices[j++]=b+1;indices[j++]=a+1;indices[j++]=a;}
        return indices;
    }
    internal static void Normals(VisualModelMesh mesh)
    {
        var v=mesh.Vertices;
        for(int i=0;i<v.Length;i+=8)v[i+3]=v[i+4]=v[i+5]=0;
        Vector3 P(int i)=>new(v[i],v[i+1],v[i+2]);
        void Add(int p,Vector3 normal){v[p+3]+=normal.X;v[p+4]+=normal.Y;v[p+5]+=normal.Z;}
        for(int i=0;i<mesh.Indices.Length;i+=3)
        {
            int a=(int)mesh.Indices[i]*8,b=(int)mesh.Indices[i+1]*8,c=(int)mesh.Indices[i+2]*8;
            var normal=Vector3.Cross(P(b)-P(a),P(c)-P(a));
            Add(a,normal);Add(b,normal);Add(c,normal);
        }
        for(int i=0;i<v.Length;i+=8){var n=new Vector3(v[i+3],v[i+4],v[i+5]);n=n.LengthSquared()>0?Vector3.Normalize(n):Vector3.UnitY;v[i+3]=n.X;v[i+4]=n.Y;v[i+5]=n.Z;}
    }
}
