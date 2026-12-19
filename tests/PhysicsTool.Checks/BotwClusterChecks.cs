using System.Numerics;
using PhysicsTool.Core;

internal static class BotwClusterChecks
{
    internal static void Run(string dump)
    {
        var sources = new BotwMapSources(BotwMapSources.FindRoots(dump));
        var warnings = new List<string>();
        var scenery = BotwMapSources.Sections.ToDictionary(s => s, s => BotwMapClusters.Load(sources, s, warnings, default));
        if (warnings.Count > 0) throw new InvalidDataException(string.Join(Environment.NewLine, warnings));
        const string bed = "TwnObj_Village_RitoBed_A_01";
        var beds = scenery["B-3"].Where(i => i.Name == bed).ToList();
        if (beds.Count != 3 || !beds.Any(i => Vector3.Distance(i.Position, new(-3607.48f, 289.02f, -1855.39f)) < .1f && i.Degrees.Y == -49))
            throw new Exception("Missing or misplaced Rito inn bed.");
        var doc = new BotwMapDocument("B-3", new[] { "Static", "Dynamic" }.Select(l => sources.Section("B-3", l)!).ToArray());
        var assets = new BotwMapAssets(doc);
        // Exercise the same mesh path as a section load, without decoding the rest of the world.
        assets.LoadModels(sources, scenery["B-3"].Select(i => i.Name));
        assets.BuildClusters(scenery["B-3"], default);
        var meshes = assets.BuildModel().Meshes;
        foreach (var (item, index) in beds.Select((item, i) => (item, i)))
        {
            string prefix = $"Cluster/{bed}/{index}/";
            var mesh = meshes.First(m => m.Name.StartsWith(prefix, StringComparison.Ordinal));
            var local = assets.LocalModel(bed)!.Meshes.First(m => prefix + m.Name == mesh.Name);
            Vector3 First(float[] v) => new(v[0],v[1],v[2]);
            if (Vector3.Distance(First(mesh.Vertices), Vector3.Transform(First(local.Vertices), item.Matrix)) > .001f ||
                ShrineSceneAssets.MeshActorIndex(mesh) != null || doc.Actors.Any(a => a.Name == bed))
                throw new Exception("Cluster mesh has the wrong transform or became an editable placement.");
        }
        Console.WriteLine($"PASS: {scenery.Values.Sum(v => v.Count)} scenery instances across the field; all three Rito inn beds rendered as preview meshes.");
        foreach (var warning in assets.Warnings.Where(w => w.Contains("cluster", StringComparison.OrdinalIgnoreCase))) Console.WriteLine(warning);
    }
}
