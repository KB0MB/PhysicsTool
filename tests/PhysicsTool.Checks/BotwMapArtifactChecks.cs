using System.Buffers.Binary;
using PhysicsTool.Core;
using HKCLTool;

internal static class BotwMapArtifactChecks
{
    internal static void Run(string root)
    {
        var sources=new BotwMapSources(BotwMapSources.FindRoots(root));
        var tiles=BotwMapTerrain.Tiles(sources.Read("Terrain/A/MainField.tscb")!.Bytes);
        var archives=new Dictionary<string,BotwSarcArchive>();
        Console.WriteLine("TILE SIZES " + string.Join(", ",tiles.GroupBy(t=>t.Size).Select(g=>$"{g.Key}:{g.Count()}")));
        foreach(float size in new[]{250f,125f,62.5f})
        {
            var peaks=new List<(float Prominence,float X,float Y,float Z,string Tile)>();
            foreach(var tile in tiles.Where(t=>t.Size==size && t.X>=3000-size && t.X<=3700+size && t.Z>=-1100-size && t.Z<=-400+size))
            {
                string file=(Convert.ToUInt64(tile.Name,16)/4*4).ToString("X")+".hght.sstera";
                if(!archives.TryGetValue(file,out var archive))archives[file]=archive=BotwSarcArchive.Parse(sources.Read("Terrain/A/MainField/"+file)!.Bytes);
                var bytes=archive.Read(archive.Entries.Single(e=>e.Name==tile.Name+".hght")).ToArray();
                float H(int x,int z)=>BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan((z*256+x)*2))*BotwMapTerrain.HeightScale;
                for(int z=1;z<255;z++)for(int x=1;x<255;x++)
                {
                    float h=H(x,z),p=h-Math.Max(Math.Max(H(x-1,z),H(x+1,z)),Math.Max(H(x,z-1),H(x,z+1)));
                    if(p>1)peaks.Add((p,tile.X+(x/255f-.5f)*size,h,tile.Z+(z/255f-.5f)*size,tile.Name));
                }
            }
            Console.WriteLine($"LOD {size}: {peaks.Count} isolated peaks; {tiles.Count(t=>t.Size==size)} tiles");
            foreach(var p in peaks.OrderByDescending(p=>p.Prominence).Take(20))Console.WriteLine(p);
        }
        var doc=new BotwMapDocument("I-4",new[]{sources.Section("I-4","Static"),sources.Section("I-4","Dynamic")}.OfType<BotwMapSource>().ToArray());
        foreach(var actor in doc.Actors.Where(a=>a.Name.Contains("WaterFall") || a.Name.Contains("TreeZoraLow")))
            Console.WriteLine($"ACTOR {actor.Index} {actor.Name} {actor.Transform}");
    }
}
