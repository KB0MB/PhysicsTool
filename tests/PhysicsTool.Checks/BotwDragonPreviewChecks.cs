using System.Numerics;
using BymlLibrary;
using PhysicsTool.Core;
using Revrs;

internal static class BotwDragonPreviewChecks
{
    internal static void Run(string root)
    {
        var sources = new BotwMapSources(BotwMapSources.FindRoots(root));
        var retail = sources.Section("I-6", "Static") ?? throw new Exception("No I-6 Static map");
        var fixture = Byml.FromText("{Objs: []}");
        foreach (var obj in Byml.FromBinary(BotwMapDocument.Decode(retail.Bytes)).GetMap()["Objs"].GetArray())
            if (obj.GetMap()["UnitConfigName"].GetString() is "Enemy_Dragon_Grudge" or "Enemy_Dragon_Grudge_Far")
                fixture.GetMap()["Objs"].GetArray().Add(obj);
        var bytes = fixture.ToBinary(Endianness.Big,2);
        var doc = new BotwMapDocument("I-6",[new("Map/MainField/I-6/I-6_Static.smubin","fixture",null,bytes)]);
        var summit = doc.Actors.ToArray();
        if (summit.Length != 2) throw new Exception("Expected both summit placements");
        string[] variants = ["Fire","Ice","Electric","Grudge"];
        foreach(var suffix in new[]{"","_Far"})
            foreach(string v in variants) doc.Add("Enemy_Dragon_"+v+suffix,"Static",Vector3.Zero);
        doc.Add("Mannequin_001_Lower","Static",Vector3.Zero);
        var assets = new BotwMapAssets(doc);
        assets.LoadModels(sources,doc.Actors.Select(a=>a.Name));
        var scene = assets.BuildModel();
        void Check(bool ok,string why) { if (!ok) throw new InvalidDataException(why+"; "+string.Join("; ",assets.Warnings.TakeLast(6))); }
        foreach(var a in doc.Actors)
        {
            var meshes=scene.Meshes.Where(m=>m.Name.StartsWith(a.Index+":"+a.Name+"/")).ToArray();
            Check(meshes.Length>1,"No model for "+a.Name);
            if(a.Name.StartsWith("Mannequin"))
            {
                Check(meshes.All(m=>!m.Name.Contains("/Torso__")) && meshes.Any(m=>m.Name.Contains("/TorsoLeg__")),"Cloth form or stand visibility: "+string.Join(", ",meshes.Select(m=>m.Name)));
                Check(meshes.Single(m=>m.Name.Contains("Mt_Belt_A")).Material.Botw?.Textures[0]?.Name=="Link_Belt_A_Alb","Shared belt texture");
                continue;
            }
            string v=a.Name.Split('_')[2], tex=v=="Electric"?"Thunder":v;
            var skin=meshes.Single(m=>m.Name.EndsWith("__Mt_Skin"));
            var prefix = a.Name.EndsWith("_Far") ? "Far_Enemy_Dragon_" : "Enemy_Dragon_";
            Check(skin.Material.Botw?.Textures[0]?.Name==prefix+tex+"_Body_Alb","Body palette: "+a.Name+" got "+skin.Material.Botw?.Textures[0]?.Name);
            Check(meshes.Any(m=>m.Name.Contains("GrudgeEye"))==(v=="Grudge"),"Malice visibility: "+a.Name);
            var horns=meshes.Where(m=>m.Name.Contains("Horn_Model__")).ToArray();
            var horn=v=="Fire"?"Horn_Model":v=="Electric"?"Thunder_Horn_Model":"Ice_Horn_Model";
            Check(horns.Length==1 && horns[0].Name.Contains("/"+horn+"__"),"Horn selection: "+a.Name+" "+string.Join(", ",horns.Select(m=>m.Name)));
        }
        var sample=scene.SampleMapPose ?? throw new Exception("Missing suffering idle");
        var hidden=new HashSet<int>();
        void CheckAnchor()
        {
            foreach (var actor in summit)
            {
                var originCopy = doc.Actors.Single(a => a.Name == actor.Name && a.Hash != actor.Hash);
                float[] Skin(int index) => scene.Meshes.Single(m => m.Name.StartsWith(index+":"+actor.Name+"/") && m.Name.EndsWith("__Mt_Skin")).Vertices;
                var a = Skin(actor.Index); var b = Skin(originCopy.Index);
                var offset = new Vector3(a[0]-b[0], a[1]-b[1], a[2]-b[2]);
                Check(Vector3.Distance(offset, new(3907,597,1322)) < .002f, actor.Name+" summit anchor: "+offset);
                Check(actor.Transform.Position == new Vector3(3932.046875f,590,1348.1953125f), "Map placement changed");
            }
        }
        CheckAnchor();
        var indices=sample(0,hidden).ToArray();
        var first=indices.Select(i=>scene.Meshes[i].Vertices).ToArray();
        Check(indices.Length>0 && indices.All(i=>scene.Meshes[i].Name.Contains("Enemy_Dragon_Grudge")),"Unexpected animated mesh");
        Check(sample(2,hidden).SequenceEqual(indices) && indices.Where((i,j)=>!scene.Meshes[i].Vertices.SequenceEqual(first[j])).Any(),"Naydra is not moving");
        CheckAnchor();
        Check(sample(280.0/30,hidden).SequenceEqual(indices) && indices.Select((i,j)=>scene.Meshes[i].Vertices.SequenceEqual(first[j])).All(x=>x),"Naydra did not loop to her first pose");
        Console.WriteLine("PASS: four dragon palettes, horns and malice layers at both LODs; 280-frame suffering idle; mannequin belt, cloth form and stand.");
    }
}
