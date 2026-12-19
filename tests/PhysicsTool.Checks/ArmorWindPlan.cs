using System.Security.Cryptography;
using System.Text.Json;
using HKCLTool;

internal static class ArmorWindPlan
{
    // Read only the actor packs. Stage a reviewable plan against their exact digests.
    internal static void Run(string packs, string romfs, string output)
    {
        Directory.CreateDirectory(output);
        var rows = new List<object>();
        var scratch = Path.Combine(output, "wind-probe.hkcl");
        var cache = new Dictionary<string, TotkClothReactionProfiles?>();
        foreach (var path in Directory.EnumerateFiles(packs, "Armor_*.sbactorpack").Order())
        {
            string actor = Path.GetFileNameWithoutExtension(path);
            byte[] packed = File.ReadAllBytes(path);
            var arc = BotwSarcArchive.Parse(packed);
            foreach (var sidecar in arc.Entries.Where(e => e.Name.EndsWith(".bphysics")))
            {
                var document = BphysicsService.Parse(arc.Read(sidecar).ToArray());
                if (!document.UseCloth || document.Cloths.Count == 0) continue;
                var expected = "Physics/Cloth/" + document.HkclPath;
                var cloth = arc.Entries.FirstOrDefault(e => e.Name == expected);
                if (cloth == null) Console.WriteLine($"{actor}: {expected} not embedded; checking unique embedded HKCL by mesh name.");
                cloth ??= arc.Entries.SingleOrDefault(e => e.Name.EndsWith(".hkcl"));
                if (cloth == null) { Console.WriteLine($"{actor}: no embedded cloth."); continue; }
                File.WriteAllBytes(scratch, arc.Read(cloth).ToArray());
                var hk = new HkclService(); hk.Load(scratch);
                string Norm(string n) => TotkClothReactionProfiles.NormalizeName(n);
                var masses = Enumerable.Range(0, hk.GetClothSummaries().Count)
                    .ToDictionary(i => Norm(hk.GetClothName(i)), i => hk.GetSimulationRuntimeData(i).TotalMass);
                string source = Path.GetFileNameWithoutExtension(sidecar.Name);
                var native = Path.Combine(romfs, "Pack", "Actor", source + ".pack.zs");
                if (!cache.TryGetValue(native, out var reactions))
                {
                    try { if (File.Exists(native)) reactions = TotkClothReactionProfiles.Load(native, [romfs]); }
                    catch (InvalidDataException ex) { Console.WriteLine(source + ": " + ex.Message); }
                    cache[native] = reactions;
                }
                foreach (var p in document.Cloths)
                {
                    string name = Norm(p.Name);
                    var reaction = reactions?.FindForExport(name);
                    bool matched = masses.TryGetValue(name, out var mass);
                    var tuned = matched ? ArmorWindTuning.Gentle(p, mass, document.SubWindSpeed, reaction?.NormalSample) : p;
                    rows.Add(new { actor, entry = sidecar.Name, sha = Convert.ToHexString(SHA256.HashData(packed)), cloth = p.Name,
                        mass = matched ? (float?)mass : null, reaction = reaction?.Resource, speed = reaction?.NormalSample.ReactionSpeed,
                        before = p, after = tuned });
                }
            }
        }
        File.WriteAllText(Path.Combine(output, "plan.json"), JsonSerializer.Serialize(rows));
        Console.WriteLine($"{rows.Count} cloth profiles audited.");
    }
}
