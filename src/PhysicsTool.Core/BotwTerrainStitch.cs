using System.Numerics;
using HKCLTool;

namespace PhysicsTool.Core;

// Ice Spear stitch_edges.js: coarse edges own T-junctions; corners settle first.
internal static class BotwTerrainStitch
{
    private sealed record Edge(int Tile,bool AlongX,double Fixed,double Low,double High,int[] Indices) { internal Vector3[] Values=[]; }
    internal static void Join(IReadOnlyList<(BotwMapTerrain.Tile Tile,VisualModelMesh Mesh)> tiles)
    {
        var edges=new List<Edge>();var alongX=new Dictionary<double,List<Edge>>();var alongZ=new Dictionary<double,List<Edge>>();
        for(int t=0;t<tiles.Count;t++)
        {
            var tile=tiles[t].Tile;int n=(int)Math.Sqrt(tiles[t].Mesh.Vertices.Length/8);
            if(n<2 || n*n*8!=tiles[t].Mesh.Vertices.Length)throw new InvalidDataException("Invalid terrain grid for stitching.");
            double x=tile.X-tile.Size/2,z=tile.Z-tile.Size/2;
            void Add(bool axis,double fixedAt,double low,int[] indices)
            {
                var edge=new Edge(t,axis,fixedAt,low,low+tile.Size,indices);edges.Add(edge);
                var dict=axis?alongX:alongZ;if(!dict.TryGetValue(fixedAt,out var list))dict[fixedAt]=list=[];list.Add(edge);
            }
            Add(true,z,x,Enumerable.Range(0,n).ToArray());Add(true,z+tile.Size,x,Enumerable.Range(0,n).Select(i=>(n-1)*n+i).ToArray());
            Add(false,x,z,Enumerable.Range(0,n).Select(i=>i*n).ToArray());Add(false,x+tile.Size,z,Enumerable.Range(0,n).Select(i=>i*n+n-1).ToArray());
        }
        void Snapshot(bool normal)
        {
            foreach(var edge in edges){var v=tiles[edge.Tile].Mesh.Vertices;edge.Values=edge.Indices.Select(i=>normal?new Vector3(v[i*8+3],v[i*8+4],v[i*8+5]):new Vector3(v[i*8+1],0,0)).ToArray();}
        }
        Vector3? At(double x,double z)
        {
            var candidates=new Dictionary<int,Edge>();double largest=0;
            foreach(var edge in (alongX.GetValueOrDefault(z)??[]).Concat(alongZ.GetValueOrDefault(x)??[]))
            {
                double c=edge.AlongX?x:z;if(c<edge.Low-1e-8 || c>edge.High+1e-8)continue;
                double spacing=(edge.High-edge.Low)/(edge.Indices.Length-1);
                if(spacing>largest){largest=spacing;candidates.Clear();}if(spacing==largest)candidates[edge.Tile]=edge;
            }
            if(candidates.Count==0)return null;var sum=Vector3.Zero;
            foreach(var edge in candidates.Values){double t=Math.Clamp(((edge.AlongX?x:z)-edge.Low)/(edge.High-edge.Low)*(edge.Values.Length-1),0,edge.Values.Length-1);int a=(int)Math.Floor(t),b=Math.Min(a+1,edge.Values.Length-1);sum+=Vector3.Lerp(edge.Values[a],edge.Values[b],(float)(t-a));}
            return sum/candidates.Count;
        }
        void Write(int tile,int vertex,Vector3? value,bool normal)
        {
            if(value is not {} n)return;var v=tiles[tile].Mesh.Vertices;int p=vertex*8;
            if(normal){n=n.LengthSquared()>0?Vector3.Normalize(n):Vector3.UnitY;v[p+3]=n.X;v[p+4]=n.Y;v[p+5]=n.Z;}else v[p+1]=n.X;
        }
        foreach(bool normal in new[]{false,true})
        {
            if(normal)foreach(var pair in tiles)BotwMapTerrain.Normals(pair.Mesh);
            double Spacing(int i)=>tiles[i].Tile.Size/(Math.Sqrt(tiles[i].Mesh.Vertices.Length/8)-1);
            foreach(var group in Enumerable.Range(0,tiles.Count).GroupBy(Spacing).OrderByDescending(g=>g.Key))
            {
                Snapshot(normal);
                foreach(int t in group)
                {
                    var tile=tiles[t].Tile;int n=(int)Math.Sqrt(tiles[t].Mesh.Vertices.Length/8);
                    foreach(int x in new[]{0,1})foreach(int z in new[]{0,1})Write(t,z*(n-1)*n+x*(n-1),At(tile.X+(x-.5)*tile.Size,tile.Z+(z-.5)*tile.Size),normal);
                }
                Snapshot(normal);
                foreach(var edge in edges.Where(e=>Spacing(e.Tile)==group.Key))for(int i=0;i<edge.Indices.Length;i++)
                {double t=edge.Low+(edge.High-edge.Low)*i/(edge.Indices.Length-1);Write(edge.Tile,edge.Indices[i],At(edge.AlongX?t:edge.Fixed,edge.AlongX?edge.Fixed:t),normal);}
            }
        }
    }
}
