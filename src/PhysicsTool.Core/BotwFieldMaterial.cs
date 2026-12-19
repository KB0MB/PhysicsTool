using System.Numerics;

namespace HKCLTool;

internal sealed record BotwTerrainArray(int Width, int Height, int Layers, int Channels, byte[] Pixels)
{
    internal IReadOnlyList<byte[]> Mips { get; init; } = [];
}
internal sealed record BotwTerrainSurface(BotwTerrainArray Albedo, BotwTerrainArray? Detail, Vector3[] Config)
{
    internal VisualModelTexture? LavaEmission { get; init; }
    internal VisualModelTexture? LavaNormal { get; init; }
}
// The animation sampler updates these matrices in place. Preserve the bindings
// when replacing an actor material with the shared water pass.
internal sealed record TotkWaterFlow(float[] First, float[] Second, Vector2[]? MeshUv)
{
    internal static TotkWaterFlow? Read(VisualModelMesh mesh, TotkPreviewMaterial material)
    {
        if (material.Parameters.GetValueOrDefault("p_tex_srt0") is not { Length: >= 6 } first ||
            material.Parameters.GetValueOrDefault("p_tex_srt1") is not { Length: >= 6 } second) return null;
        long mapping = material.Options.GetValueOrDefault("o_texcoord0_mapping");
        if (mapping == 11) return new(first, second, null);
        if (mapping is < 0 or > 3) return null;
        var raw = mesh.UvSets.FirstOrDefault(s => s.Name == material.UvSets[(int)mapping])?.Coordinates;
        int count = mesh.Vertices.Length / 8;
        if (raw == null || raw.Length != 2 * count) return null;
        var uv = new Vector2[count];
        for (int i = 0; i < count; i++) uv[i] = new(raw[2*i], raw[2*i+1]);
        return new(first, second, uv);
    }
}

internal sealed record BotwFieldMaterial(bool Water, BotwTerrainSurface? Surface = null, byte[]? Grid = null)
{
    internal TotkWaterFlow? Flow { get; init; }
    internal Vector2[]? Stream => Flow?.MeshUv ?? Currents;
    internal Vector2[]? Currents { get; init; }
    internal bool DisplaySrgb { get; init; }
    internal bool SludgePreview { get; init; }
    internal bool ColdWater { get; init; }
}
