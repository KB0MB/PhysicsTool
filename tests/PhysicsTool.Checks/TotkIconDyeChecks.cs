using HKCLTool;
using PhysicsTool.Core;

internal static class TotkIconDyeChecks
{
    internal static void Run(string root)
    {
        foreach (string actor in new[] { "Armor_009_Head", "Armor_009_Upper", "Armor_009_Lower" })
        {
            var resources = new BotwActorResources(Path.Combine(root, "Pack/Actor", actor + ".pack.zs"), [root]);
            var asset = IconCaptureAsset.Load(resources.SourcePath, root);
            if (asset.Dyes is not { Choices.Count: 16 } || asset.WithDye == null) throw new Exception(actor + ": missing shared dye animation");
            if (!asset.Dyes.Choices.Select(d=>d.Frame).SequenceEqual(Enumerable.Range(0,16))) throw new Exception(actor + ": wrong dye order");
            var fingerprints = new HashSet<string>();
            foreach(var dye in asset.Dyes.Choices)
            {
                var selected=asset.WithDye(dye);
                var mesh=selected.ArmorPose!.Apply(new Dictionary<string,System.Numerics.Vector3>());
                fingerprints.Add(string.Join('|',mesh.Meshes.Where(m=>!m.Name.StartsWith("Icon_")).Select(m=>m.Texture?.Name ?? m.Material.Totk?.Textures.FirstOrDefault()?.Name)));
            }
            if(fingerprints.Count!=16)throw new Exception(actor+": dye frames did not bind distinct textures");
            Console.WriteLine("PASS "+actor+": shared animation, 16 ordered dyes and distinct texture bindings");
        }
    }
}
