using HKCLTool;
using PhysicsTool.Core;

internal static class TotkTextureAudit
{
    // Audit resources, not placed mesh copies: a model shared by two sections has
    // the same material references, and an already decoded image needs no pixel cache.
    internal static int Run(string root, string output, string? index)
    {
        Directory.CreateDirectory(output);
        var actors = new Dictionary<string,string>(StringComparer.Ordinal);
        int files = 0;
        if (index != null)
        {
            foreach (var line in File.ReadLines(index))
            {
                var row = line.Split('\t');
                foreach (var actor in row.Skip(1)) actors.TryAdd(actor,row[0]);
                files++;
            }
        }
        else
        {
            var compression = new TotkResourceCompression();
            string banc = Path.Combine(root,"Banc");
            foreach (var path in Directory.EnumerateFiles(banc,"*.bcett.byml*",SearchOption.AllDirectories))
            {
                var map = BymlLibrary.Byml.FromBinary(BphscDocument.ReadResource(path,[root],compression)).GetMap();
                if (map.TryGetValue("Actors",out var array))
                    foreach (var placement in array.GetArray())
                        if (placement.GetMap().TryGetValue("Gyaml",out var actor))
                            actors.TryAdd(actor.GetString(),Path.GetRelativePath(banc,path));
                files++;
            }
        }
        var models = new HashSet<string>(StringComparer.Ordinal);
        var textures = new Dictionary<string,VisualModelTexture>(StringComparer.OrdinalIgnoreCase);
        var sentinel = new VisualModelTexture();
        using var issues = File.CreateText(Path.Combine(output,"texture-issues.tsv"));
        using var notices = File.CreateText(Path.Combine(output,"model-notices.tsv"));
        using var checkedModels = File.CreateText(Path.Combine(output,"models-checked.tsv"));
        issues.AutoFlush = notices.AutoFlush = checkedModels.AutoFlush = true;
        bool stringsReady = false;
        int count = 0, failures = 0, verified = 0, unresolved = 0, modelLess = 0;
        foreach (var (actor, scene) in actors.OrderBy(p=>p.Key,StringComparer.Ordinal))
        {
            if (++count % 500 == 0) Console.WriteLine($"{count}/{actors.Count} actors, {models.Count} models, {textures.Count} texture surfaces, {failures} issues.");
            var pack = Path.Combine(root,"Pack","Actor",actor+".pack.zs");
            if (!File.Exists(pack)) { notices.WriteLine($"{scene}\t{actor}\tNo actor pack"); unresolved++; continue; }
            try
            {
                var resources = new BotwActorResources(pack,[root]);
                if (!stringsReady) { resources.PrepareTotkStrings(); stringsReady = true; }
                foreach (var reference in resources.Models)
                {
                    if (!models.Add(reference.Resource)) continue;
                    var bytes = resources.ReadModel(reference.Resource) ?? throw new FileNotFoundException("Missing model: "+reference.Resource);
                    var document = new ToolboxBfresDocument(bytes);
                    resources.Warnings.Clear();
                    // Embedded textures are local to this model, even when their names
                    // collide with a loose texture checked in another scene.
                    var embedded = new Dictionary<string,VisualModelTexture>(StringComparer.OrdinalIgnoreCase);
                    document.ReadTextures(embedded,resources.Warnings);
                    var shadowed = embedded.Keys.Where(textures.ContainsKey).ToArray();
                    foreach (var entry in embedded) textures[entry.Key] = entry.Value;
                    TexToGoTexture.Load(document,resources,textures,default);
                    foreach (var key in embedded.Keys) textures.Remove(key);
                    foreach (var key in shadowed) textures[key] = sentinel;
                    verified++;
                    foreach (var warning in resources.Warnings)
                    {
                        issues.WriteLine($"{scene}\t{actor}\t{reference.Resource}\t{warning.ReplaceLineEndings(" ")}");
                        failures++;
                    }
                    checkedModels.WriteLine($"{scene}\t{actor}\t{reference.Resource}");
                    foreach (var (key,value) in textures)
                        if (!ReferenceEquals(value,sentinel)) textures[key] = sentinel;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                notices.WriteLine($"{scene}\t{actor}\t{ex.Message.ReplaceLineEndings(" ")}");
                if (ex is InvalidDataException && ex.Message == "This TotK actor has no model reference.") modelLess++;
                else unresolved++;
            }
        }
        string palette = Path.Combine(root,"TexToGo","MaterialAlb.txtg");
        var data = File.ReadAllBytes(palette);
        int layers = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(12));
        for (int i=0;i<layers;i++)
            try { TexToGoTexture.Decode(data,"MaterialAlb",i); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { issues.WriteLine($"Terrain/Caves\tMaterialAlb[{i}]\t{ex.Message}"); failures++; }
        var summary = $"{files:N0} placement records; {actors.Count:N0} unique actors; {verified:N0} checked models; {textures.Count:N0} loose texture surfaces; {layers} terrain/cave layers; {modelLess:N0} actors with no model; {unresolved} unresolved actors; {failures} texture notices.";
        File.WriteAllText(Path.Combine(output,"summary.txt"),summary+Environment.NewLine);
        Console.WriteLine(summary);
        return failures == 0 && unresolved == 0 ? 0 : 1;
    }
}
