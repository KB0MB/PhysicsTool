using System.Buffers.Binary;
using System.Numerics;
using HKCLTool;
using PhysicsTool.Core;
using PhysicsTool.Desktop.Rendering;

internal static class BotwTerrainChecks
{
    private static void Require(bool ok,string message){if(!ok)throw new Exception(message);}
    internal static void Run(string output)
    {
        Directory.CreateDirectory(output);
        CheckTerrainLod();
        var coarseTile=new BotwMapTerrain.Tile("parent",-4500,-3500,1000);
        var fineTile=new BotwMapTerrain.Tile("child",-4750,-3750,500);
        var cover=BotwMapTerrain.Select([coarseTile,fineTile],"A-1");
        Require(cover.Count==4 && cover.Contains(fineTile) && cover.Count(t=>t.Source==coarseTile)==3 &&
            cover.Select(t=>(t.X,t.Z)).Distinct().Count()==4,"Sparse terrain lost an authored tile or duplicated a quadrant");
        var heightGrid=new byte[256*256*2];
        for(int z=0;z<256;z++)for(int x=0;x<256;x++)BinaryPrimitives.WriteUInt16LittleEndian(heightGrid.AsSpan((z*256+x)*2),(ushort)(1000+x*3+z*7));
        Require(BotwMapTerrain.GridSide(heightGrid,62.5f)==65 && BotwMapTerrain.GridSide(heightGrid,125)==129,"Planar terrain needlessly retained every source vertex");
        var quadrant=BotwMapTerrain.CropHeights(heightGrid,.5f,0,.5f);
        Require(BinaryPrimitives.ReadUInt16LittleEndian(quadrant)==1382 && BinaryPrimitives.ReadUInt16LittleEndian(quadrant.AsSpan(510))==1765,
            "Fallback tile stretched the parent instead of sampling its quadrant");
        BinaryPrimitives.WriteUInt16LittleEndian(heightGrid.AsSpan((127*256+127)*2),5000);
        Require(BotwMapTerrain.GridSide(heightGrid,62.5f)==256,"Terrain simplification lost an authored height feature");
        var water=new byte[32];var ground=new byte[8];var tile=new BotwMapTerrain.Tile("test",0,0,1);
        for(int i=0;i<4;i++)BinaryPrimitives.WriteUInt16LittleEndian(water.AsSpan(i*8),1000);
        var mesh=BotwTerrainWater.Create(water,ground,tile,2)!;
        Require(mesh.Indices.Length==6 && Math.Abs(mesh.Vertices[1]-12.2075)<.00001,"Zero water metadata discarded a valid river");
        for(int i=0;i<4;i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(water.AsSpan(i*8+2), (ushort)(i==0 ? 32767 : 65535));
            BinaryPrimitives.WriteUInt16LittleEndian(water.AsSpan(i*8+4), (ushort)(i==0 ? 32768 : 0));
        }
        water[7]=3; water[15]=6; water[23]=1;
        mesh=BotwTerrainWater.Create(water,ground,tile,2)!;
        Require(mesh.Vertices[7]==1 && mesh.Vertices[15]==0 && mesh.Vertices[23]==0 && mesh.Vertices[31]==0,"Lava classification changed clear, hot or regular water");
        var flow=mesh.Material.Field!.Currents!;
        Require(flow[0]==Vector2.Zero && flow[1]==new Vector2(1,-1),"Water currents lost their neutral midpoint or direction");
        for(int i=0;i<4;i++){water[i*8+6]=137;water[i*8+7]=6;BinaryPrimitives.WriteUInt16LittleEndian(ground.AsSpan(i*2),2000);}
        Require(BotwTerrainWater.Create(water,ground,tile,2)==null,"Dry water grid emitted faces");
        BinaryPrimitives.WriteUInt16LittleEndian(ground,0);mesh=BotwTerrainWater.Create(water,ground,tile,2)!;
        Require(mesh.Indices.Length==6,"Shore clipping lost the wet corner");
        foreach(uint index in mesh.Indices)Require(mesh.Vertices[index*8]<=.000001 && mesh.Vertices[index*8+2]<=.000001,"Water spilled over dry ground");
        for(int i=4;i<mesh.Vertices.Length/8;i++)Require(mesh.Vertices[i*8+6]==0,"Shore vertices have nonzero depth");
        Require(mesh.Material.Field!.Currents!.Skip(4).All(f=>f==new Vector2(.5f,-.5f)),"Shore intersections lost interpolated current");
        var parent=new BotwMapTerrain.Tile("p",0,0,2);var child=new BotwMapTerrain.Tile("c",-.5f,-.5f,1);var sibling=new BotwMapTerrain.Tile("s",.5f,-.5f,1);
        var coarse=new byte[64*64*8];for(int z=0;z<64;z++)for(int x=0;x<64;x++)BinaryPrimitives.WriteUInt16LittleEndian(coarse.AsSpan((z*64+x)*8),(ushort)(1000+x*20+z*40));
        for(int z=0;z<64;z++)for(int x=0;x<64;x++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(coarse.AsSpan((z*64+x)*8+2),(ushort)(20000+20*x));
            BinaryPrimitives.WriteUInt16LittleEndian(coarse.AsSpan((z*64+x)*8+4),(ushort)(30000+40*z));
        }
        var left=BotwTerrainWater.Resample(coarse,parent,child);var right=BotwTerrainWater.Resample(coarse,parent,sibling);
        Require(BinaryPrimitives.ReadUInt16LittleEndian(left)==1000 && BinaryPrimitives.ReadUInt16LittleEndian(left.AsSpan((63*64+63)*8))==2890,"Parent water sampled the wrong region");
        for(int z=0;z<64;z++)Require(BinaryPrimitives.ReadUInt16LittleEndian(left.AsSpan((z*64+63)*8))==BinaryPrimitives.ReadUInt16LittleEndian(right.AsSpan(z*64*8)),"Fallback water seam");
        for(int z=0;z<64;z++)Require(left.AsSpan((z*64+63)*8+2,4).SequenceEqual(right.AsSpan(z*64*8+2,4)),"Fallback current changed at a shared edge");
        Require(BinaryPrimitives.ReadUInt16LittleEndian(left.AsSpan(10))==20010,"Fallback snapped current to the nearest sample");
        (BotwMapTerrain.Tile Tile,VisualModelMesh Mesh) Make(float x,float z,float size,float bias,int n=6)
        {
            var v=new float[n*n*8];for(int r=0;r<n;r++)for(int c=0;c<n;c++){int i=(r*n+c)*8;v[i]=x+c/(float)(n-1)*size;v[i+1]=bias+r*.4f+c*.7f;v[i+2]=z+r/(float)(n-1)*size;}
            return(new("test",x+size/2,z+size/2,size),new(){Vertices=v,Indices=BotwMapTerrain.GridIndices(n)});
        }
        var a=Make(0,0,2,0);var b=Make(2,0,2,3);var c=Make(0,2,2,6);var d=Make(2,2,2,9);float inside=a.Mesh.Vertices[7*8+1];
        BotwTerrainStitch.Join([a,b,c,d]);
        for(int i=0;i<6;i++)for(int axis=1;axis<=5;axis++)if(axis!=2)
            Require(Math.Abs(a.Mesh.Vertices[(i*6+5)*8+axis]-b.Mesh.Vertices[i*6*8+axis])<1e-5,"Terrain shared height/normal seam");
        Require(a.Mesh.Vertices[7*8+1]==inside,"Stitch changed interior height");
        var big=Make(0,0,2,2);var fineA=Make(2,0,1,12);var fineB=Make(2,1,1,15);BotwTerrainStitch.Join([big,fineA,fineB]);
        foreach(var (fine,offset) in new[]{(fineA,0f),(fineB,.5f)})for(int i=0;i<6;i++)
        {float t=(offset+i/10f)*5;int lo=(int)t,hi=Math.Min(lo+1,5);float y=big.Mesh.Vertices[(lo*6+5)*8+1]*(1-(t-lo))+big.Mesh.Vertices[(hi*6+5)*8+1]*(t-lo);Require(Math.Abs(fine.Mesh.Vertices[i*6*8+1]-y)<1e-5,"Mixed LOD profile seam");}
        var sparse=Make(0,0,2,2);var dense=Make(2,0,2,12,11);BotwTerrainStitch.Join([sparse,dense]);
        for(int i=0;i<11;i++)
        {
            float t=i*.5f;int lo=(int)t,hi=Math.Min(lo+1,5);
            float y=sparse.Mesh.Vertices[(lo*6+5)*8+1]*(1-(t-lo))+sparse.Mesh.Vertices[(hi*6+5)*8+1]*(t-lo);
            Require(Math.Abs(dense.Mesh.Vertices[i*11*8+1]-y)<1e-5,"Equal-size terrain tiles with different grid densities split at their border");
        }
        Require(BotwMapSources.SectionAt(-4500,-3500)=="A-1" && BotwMapSources.SectionAt(4999,3999)=="J-8" && BotwMapSources.SectionAt(5000,0)==null,"Map coordinate conversion");
        string roots=Path.Combine(output,"discovery");
        foreach(var (name,id,version) in new[]{("base","00050000101C9400","0000"),("update","0005000E101C9400","00D0"),("dlc","0005000C101C9400","0050")})
        {
            string path=Path.Combine(roots,name);Directory.CreateDirectory(Path.Combine(path,"code"));File.WriteAllText(Path.Combine(path,"code","app.xml"),$"<app><title_id>{id}</title_id><title_version>{version}</title_version></app>");
            string content=Path.Combine(path,"content",name=="dlc"?"0010":"");Directory.CreateDirectory(Path.Combine(content,"Terrain"));
        }
        Directory.CreateDirectory(Path.Combine(roots,"Switch","romfs","Terrain"));
        var found=BotwMapSources.FindRoots(roots);Require(found.Count==3 && found[0].Contains("dlc") && found[1].Contains("update") && found[2].Contains("base"),"Wii U parent precedence");
        Require(BotwMapSources.FindRoots(Path.Combine(roots,"Switch")).Single().EndsWith("romfs"),"Merged Switch discovery");
        Console.WriteLine("PASS: Ice Spear water coverage, shoreline clipping/depth, parent fallback, terrain edge normals/T-junctions, map coordinates and base/update/DLC discovery.");
    }

    private static void CheckTerrainLod()
    {
        var lod = new BotwTerrainLod();
        foreach (int side in new[] { 65, 129, 256, 65 })
        {
            int last = side - 1;
            var vertices = new float[side * side * 8];
            int peak = 11 * side + 13;
            vertices[peak * 8 + 1] = 12;
            var indices = lod.Build(vertices, .08f);
            Require(indices.Length < last * last * 3 && indices.Contains((uint)peak),
                "Terrain LOD lost an isolated peak or failed to reduce flat ground");

            var edges = new Dictionary<(int, int), int>();
            void Count(int a, int b)
            {
                var key = (Math.Min(a, b), Math.Max(a, b));
                edges[key] = edges.GetValueOrDefault(key) + 1;
            }

            int twiceArea = 0;
            for (int i = 0; i < indices.Length; i += 3)
            {
                int a = (int)indices[i], b = (int)indices[i + 1], c = (int)indices[i + 2];
                int area = (b / side - a / side) * (c % side - a % side)
                    - (b % side - a % side) * (c / side - a / side);
                Require(area > 0, "Terrain LOD produced a flipped or degenerate triangle");
                twiceArea += area;
                Count(a, b);
                Count(b, c);
                Count(c, a);
            }
            Require(twiceArea == 2 * last * last, "Terrain LOD does not cover the complete tile");
            for (int i = 0; i < last; i++)
            {
                Count(i, i + 1);
                Count(last * side + i, last * side + i + 1);
                Count(i * side, (i + 1) * side);
                Count(i * side + last, (i + 1) * side + last);
            }
            Require(edges.Values.All(count => count == 2), "Terrain LOD left an unmatched edge");
        }
    }
}
