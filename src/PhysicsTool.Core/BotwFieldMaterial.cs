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
internal sealed record BotwFieldMaterial(bool Water, BotwTerrainSurface? Surface = null, byte[]? Grid = null)
{
    internal Vector2[]? Currents { get; init; }
}
