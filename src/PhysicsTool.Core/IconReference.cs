using HKCLTool;

namespace PhysicsTool.Core;

internal static class IconReference
{
    private static readonly string[] DyeNames = ["", "Blue", "Red", "Yellow", "White", "Black", "Purple", "Green", "LightBlue", "Navy", "Orange", "Pink", "Crimson", "LightYellow", "Brown", "Gray"];
    internal static bool Supports(string path) => new[] { ".bntx", ".bntx.zs", ".sbitemico", ".sbitmeco" }
        .Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

    internal static VisualModelTexture Read(string path, IEnumerable<string> roots)
    {
        if (!Supports(path)) throw new InvalidDataException("Choose a BNTX, BNTX.ZS or SBITEMICO icon.");
        byte[] bytes = File.ReadAllBytes(path);
        if (path.EndsWith(".zs", StringComparison.OrdinalIgnoreCase)) bytes = new TotkResourceCompression().Decode(bytes, roots);
        if (bytes.AsSpan().StartsWith("BNTX"u8)) return TexToGoTexture.DecodeBntx(bytes, Path.GetFileNameWithoutExtension(path));
        var textures = new Dictionary<string, VisualModelTexture>();
        var warnings = new List<string>();
        new ToolboxBfresDocument(bytes).ReadTextures(textures, warnings);
        if (textures.Count != 1) throw new InvalidDataException("The icon must contain exactly one texture." + (warnings.Count > 0 ? " " + string.Join("; ",warnings) : ""));
        return textures.Values.Single();
    }

    internal static VisualModelTexture? ForDye(IconCaptureAsset asset, IconDye dye)
    {
        if (dye.Frame == 0) return asset.Reference;
        if (dye.Frame < 0 || dye.Frame >= DyeNames.Length) return null;
        bool totk = asset.CaptureGame == "TotK";
        string name = totk ? asset.Name + "_" + DyeNames[dye.Frame] : asset.Name + $".{dye.Frame:00}";
        foreach (string root in asset.ResourceRoots)
        {
            string path = Path.Combine(root, totk ? "UI/Tex/Icon" : "UI/StockItem", name + (totk ? ".bntx.zs" : ".sbitemico"));
            if (File.Exists(path)) return Read(path, asset.ResourceRoots);
            if (totk && File.Exists(path[..^3])) return Read(path[..^3], asset.ResourceRoots);
        }
        return null;
    }
}
