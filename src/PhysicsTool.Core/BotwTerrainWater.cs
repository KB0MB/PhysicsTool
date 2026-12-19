using System.Buffers.Binary;
using System.Numerics;
using HKCLTool;

namespace PhysicsTool.Core;

// Port of Ice Spear water_fallback.js and water_geometry.js (GPL-3.0).
internal static class BotwTerrainWater
{
    // The two 16-bit channels straddle zero at 0x7fff/0x8000.
    internal static float Current(ushort bits) => bits <= 32767 ? (bits-32767)/32767f : (bits-32768)/32767f;

    internal static double TriangleHeight(Func<int,int,double> h,double x,double z,int side)
    {
        x=Math.Clamp(x,0,side-1);z=Math.Clamp(z,0,side-1);
        int x0=(int)Math.Floor(x),z0=(int)Math.Floor(z),x1=Math.Min(x0+1,side-1),z1=Math.Min(z0+1,side-1);
        double fx=x-x0,fz=z-z0;
        return fz>=fx?h(x0,z0)*(1-fz)+h(x0,z1)*(fz-fx)+h(x1,z1)*fx:h(x0,z0)*(1-fx)+h(x1,z0)*(fx-fz)+h(x1,z1)*fz;
    }
    internal static byte[] Resample(byte[] source,BotwMapTerrain.Tile parent,BotwMapTerrain.Tile tile,int side=64)
    {
        if(source.Length!=side*side*8)throw new InvalidDataException("Invalid water grid size.");
        var output=new byte[source.Length];double fraction=tile.Size/parent.Size;
        double ox=(tile.X-parent.X)/parent.Size+.5-fraction/2,oz=(tile.Z-parent.Z)/parent.Size+.5-fraction/2;
        double H(int x,int z)=>BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan((z*side+x)*8));
        double X(int x,int z)=>BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan((z*side+x)*8+2));
        double Z(int x,int z)=>BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan((z*side+x)*8+4));
        for(int z=0;z<side;z++)for(int x=0;x<side;x++)
        {
            double u=Math.Clamp(ox*(side-1)+x*fraction,0,side-1),v=Math.Clamp(oz*(side-1)+z*fraction,0,side-1);
            int from=((int)Math.Floor(v+.5)*side+(int)Math.Floor(u+.5))*8,to=(z*side+x)*8;
            source.AsSpan(from,8).CopyTo(output.AsSpan(to,8));
            BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(to),(ushort)Math.Floor(TriangleHeight(H,u,v,side)+.5));
            BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(to+2),(ushort)Math.Round(TriangleHeight(X,u,v,side)));
            BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(to+4),(ushort)Math.Round(TriangleHeight(Z,u,v,side)));
        }
        return output;
    }
    internal static VisualModelMesh? Create(byte[] water,byte[] ground,BotwMapTerrain.Tile tile,int side=64,BotwTerrainSurface? surface=null)
    {
        if(water.Length!=side*side*8)throw new InvalidDataException("Invalid water grid size.");
        int gn=(int)Math.Sqrt(ground.Length/2);if(gn<2 || gn*gn*2!=ground.Length)throw new InvalidDataException("Invalid height grid.");
        var positions=new List<Vector3>();var depths=new List<double>();var visibleDepth=new List<float>();var indices=new List<uint>();var edges=new Dictionary<(int,int),int>();
        // water.extm stores the liquid material index at +7 (3 = lava).
        var lava=new List<float>(side*side);
        var currents=new List<Vector2>(side*side);
        double H(int x,int z)=>BinaryPrimitives.ReadUInt16LittleEndian(ground.AsSpan((z*gn+x)*2))*(double)BotwMapTerrain.HeightScale;
        for(int z=0;z<side;z++)for(int x=0;x<side;x++)
        {
            double height=BinaryPrimitives.ReadUInt16LittleEndian(water.AsSpan((z*side+x)*8))*(double)BotwMapTerrain.HeightScale;
            double depth=height-TriangleHeight(H,x*(gn-1d)/(side-1),z*(gn-1d)/(side-1),gn);
            positions.Add(new(tile.X+(x/(float)(side-1)-.5f)*tile.Size,(float)height,tile.Z+(z/(float)(side-1)-.5f)*tile.Size));
            var sample=water.AsSpan((z*side+x)*8);
            currents.Add(new(Current(BinaryPrimitives.ReadUInt16LittleEndian(sample[2..])),Current(BinaryPrimitives.ReadUInt16LittleEndian(sample[4..]))));
            depths.Add(depth);visibleDepth.Add((float)Math.Max(0,depth));lava.Add(water[(z*side+x)*8+7]==3 ? 1f : 0f);
        }
        int Boundary(int a,int b)
        {
            if(depths[a]==0)return a;if(depths[b]==0)return b;
            var key=(Math.Min(a,b),Math.Max(a,b));if(edges.TryGetValue(key,out int found))return found;
            float t=(float)(depths[a]/(depths[a]-depths[b]));int i=positions.Count;positions.Add(Vector3.Lerp(positions[a],positions[b],t));visibleDepth.Add(0);
            currents.Add(Vector2.Lerp(currents[a],currents[b],t));
            lava.Add(lava[a]+(lava[b]-lava[a])*t);edges[key]=i;return i;
        }
        void Triangle(int a,int b,int c)
        {
            int[] triangle=[a,b,c];var clipped=new List<int>(4);
            for(int i=0;i<3;i++){int p=triangle[i],q=triangle[(i+1)%3];if(depths[p]>0)clipped.Add(p);if((depths[p]>0)!=(depths[q]>0))clipped.Add(Boundary(p,q));}
            for(int i=1;i+1<clipped.Count;i++)
            {
                var p=positions[clipped[0]];var q=positions[clipped[i]];var r=positions[clipped[i+1]];
                if((q.Z-p.Z)*(r.X-p.X)-(q.X-p.X)*(r.Z-p.Z)>1e-10f){indices.Add((uint)clipped[0]);indices.Add((uint)clipped[i]);indices.Add((uint)clipped[i+1]);}
            }
        }
        for(int z=0;z<side-1;z++)for(int x=0;x<side-1;x++){int a=z*side+x,b=a+side;Triangle(a,b,b+1);Triangle(b+1,a+1,a);}
        if(indices.Count==0)return null;
        var vertices=new float[positions.Count*8];for(int i=0;i<positions.Count;i++){var p=positions[i];vertices[i*8]=p.X;vertices[i*8+1]=p.Y;vertices[i*8+2]=p.Z;vertices[i*8+6]=visibleDepth[i];vertices[i*8+7]=lava[i];}
        var mesh=new VisualModelMesh{Name="water:"+tile.Name,Vertices=vertices,Indices=indices.ToArray(),Material=new(){Field=new(true){Currents=currents.ToArray()}}};
        if (surface != null && indices.Any(i => lava[(int)i] >= .5f))
        {
            mesh.Texture = surface.LavaEmission;
            mesh.NormalTexture = surface.LavaNormal;
        }
        BotwMapTerrain.Normals(mesh);return mesh;
    }
}
