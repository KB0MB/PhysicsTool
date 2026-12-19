using System.Numerics;
using HKCLTool;
using ZstdSharp;
using static PhysicsTool.Core.TotkTerrainFormat;

namespace PhysicsTool.Core;

internal sealed record TotkTerrainResult(VisualModelData Model, IReadOnlyList<string> Warnings, Vector3 StartPosition);

internal static class TotkTerrain
{
    internal const int GridSize = 500, ChunkSize = 50;
    internal const int TextureSize = 512;
    internal const float Spacing = 2;
    internal readonly record struct Layer(string Name, float HeightOffset);
    internal static readonly Layer Surface = new("MainField", 0);
    internal static readonly Layer Depths = new("MinusField", -1300);

    internal static TotkTerrainResult? Load(string root, string scenePath, IProgress<string>? progress = null,
        CancellationToken cancellation = default, int bakeSize = TextureSize,
        IReadOnlyDictionary<int, VisualModelTexture?>? caveColors = null)
    {
        if (!TryCell(scenePath, out float left, out float top, out var layer)) return null;
        if (bakeSize is not (512 or 768 or 1024)) throw new ArgumentOutOfRangeException(nameof(bakeSize));
        cancellation.ThrowIfCancellationRequested();
        if (Directory.Exists(Path.Combine(root, "romfs", "TerrainArc"))) root = Path.Combine(root, "romfs");
        string indexPath = Path.Combine(root, "TerrainArc", layer.Name + ".tscb");
        progress?.Report("Loading terrain...");
        var scene = Parse(ReadBounded(indexPath, 32 * 1024 * 1024));
        var warnings = new HashSet<string>(StringComparer.Ordinal);
        var lookup = new Area?[16 * 16];
        var candidates = scene.Areas.Where(a => a.Size >= 62.5f && a.X + a.Size*.5f > left && a.X - a.Size*.5f < left+1000 &&
            a.Z + a.Size*.5f > top && a.Z - a.Size*.5f < top+1000).OrderBy(a => a.Size).ToArray();
        // Select one finest available source per 62.5 m footprint. Parent data is
        // sampled only within that footprint, so sparse LODs never overlap meshes.
        for (int z = 0; z < 16; z++)
            for (int x = 0; x < 16; x++)
            {
                float wx = left + (x + .5f) * 62.5f, wz = top + (z + .5f) * 62.5f;
                foreach (var a in candidates)
                    if (Math.Abs(a.X-wx)<a.Size*.5f && Math.Abs(a.Z-wz)<a.Size*.5f)
                    { lookup[z*16+x]=a; break; }
            }
        var tiles = new Dictionary<string, Tile>();
        foreach (var group in lookup.OfType<Area>().DistinctBy(a => a.Name).GroupBy(a => ArchiveName(a.Name)))
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                var height = OpenArchive(Path.Combine(root, "TerrainArc", layer.Name, group.Key + ".hght.ta.zs"));
                var material = OpenArchive(Path.Combine(root, "TerrainArc", layer.Name, group.Key + ".mate.ta.zs"));
                foreach (var area in group)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var h = height.Entries.SingleOrDefault(e => e.Name == area.Name + ".hght")
                        ?? throw new InvalidDataException("Missing height member " + area.Name);
                    var m = material.Entries.SingleOrDefault(e => e.Name == area.Name + ".mate")
                        ?? throw new InvalidDataException("Missing material member " + area.Name);
                    tiles.Add(area.Name, new(area, DecodeHeight(height.Read(h).Span), DecodeMaterial(material.Read(m).Span)));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            { warnings.Add($"Terrain archive {group.Key}: {ex.Message}"); }
        }
        Tile? At(float x, float z)
        {
            int ix = Math.Clamp((int)MathF.Floor((x - left) / 62.5f), 0, 15);
            int iz = Math.Clamp((int)MathF.Floor((z - top) / 62.5f), 0, 15);
            return lookup[iz * 16 + ix] is { } a ? tiles.GetValueOrDefault(a.Name) : null;
        }
        int side = GridSize + 1;
        var heights = new float[side * side];
        for (int z = 0; z < side; z++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (int x = 0; x < side; x++)
            {
                float wx = left + x * Spacing, wz = top + z * Spacing;
                heights[z * side + x] = At(wx, wz)?.Height(wx, wz, scene.HeightScale) + layer.HeightOffset ?? float.NaN;
            }
        }
        var visible = new bool[GridSize * GridSize];
        for (int z = 0; z < GridSize; z++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (int x = 0; x < GridSize; x++)
            {
                int i = z * side + x;
                if (!float.IsFinite(heights[i]) || !float.IsFinite(heights[i + 1]) ||
                    !float.IsFinite(heights[i + side]) || !float.IsFinite(heights[i + side + 1])) continue;
                float x0 = left + x * Spacing, z0 = top + z * Spacing;
                bool hole = false;
                // Check every native material texel touched by the preview quad,
                // including quads crossing source tile boundaries. Thin holes survive.
                int sx0 = Math.Clamp((int)((x0 - left) / 62.5f), 0, 15);
                int sz0 = Math.Clamp((int)((z0 - top) / 62.5f), 0, 15);
                int sx1 = Math.Clamp((int)((x0 + Spacing - left) / 62.5f), 0, 15);
                int sz1 = Math.Clamp((int)((z0 + Spacing - top) / 62.5f), 0, 15);
                for (int sz = sz0; sz <= sz1; sz++)
                    for (int sx = sx0; sx <= sx1; sx++)
                    {
                        var tile = lookup[sz * 16 + sx] is { } a ? tiles.GetValueOrDefault(a.Name) : null;
                        hole |= tile == null || tile.HasHole(Math.Max(x0, left + sx * 62.5f),
                            Math.Max(z0, top + sz * 62.5f), Math.Min(x0 + Spacing, left + (sx + 1) * 62.5f),
                            Math.Min(z0 + Spacing, top + (sz + 1) * 62.5f));
                    }
                visible[z * GridSize + x] = !hole;
            }
        }
        var normals = new Vector3[heights.Length];
        for (int z = 0; z < side; z++)
            for (int x = 0; x < side; x++)
            {
                float Sample(int xx, int zz) => float.IsFinite(heights[zz * side + xx]) ? heights[zz * side + xx] : heights[z * side + x];
                int xa = Math.Max(x - 1, 0), xb = Math.Min(x + 1, GridSize);
                int za = Math.Max(z - 1, 0), zb = Math.Min(z + 1, GridSize);
                var n = new Vector3((Sample(xa, z) - Sample(xb, z)) / ((xb - xa) * Spacing), 1,
                    (Sample(x, za) - Sample(x, zb)) / ((zb - za) * Spacing));
                normals[z * side + x] = float.IsFinite(n.X) && float.IsFinite(n.Z) ? Vector3.Normalize(n) : Vector3.UnitY;
            }
        var model = new VisualModelData { SourcePath = indexPath, BoundsMinimum = new(float.MaxValue), BoundsMaximum = new(float.MinValue) };
        using var palette = new Palette(root, scene.Materials, warnings, cancellation, caveColors);
        Vector3 start = new(left + 500, 3, top + 500); float closest = float.MaxValue;
        // The nearest vertex to a masked centre can lie inside the wall that
        // joins the floor to the ceiling. Prefer a clear, walkable patch.
        bool OpenFloor(int x, int z)
        {
            const int radius = 12;
            if (x < radius || z < radius || x + radius >= GridSize || z + radius >= GridSize) return false;
            float y = heights[z * side + x];
            for (int row = z - radius; row <= z + radius; row++)
            {
                if (visible.AsSpan(row * GridSize + x - radius, 2 * radius + 1).Contains(false)) return false;
                for (int col = x - radius; col <= x + radius; col += 3)
                    if (Math.Abs(heights[row * side + col] - y) > 8) return false;
            }
            return true;
        }
        for (int cz = 0; cz < GridSize; cz += ChunkSize)
            for (int cx = 0; cx < GridSize; cx += ChunkSize)
            {
                cancellation.ThrowIfCancellationRequested();
                var indices = new List<uint>(ChunkSize * ChunkSize * 6);
                for (int z = 0; z < ChunkSize; z++)
                    for (int x = 0; x < ChunkSize; x++)
                    {
                        if (!visible[(cz + z) * GridSize + cx + x]) continue;
                        uint a = (uint)(z * (ChunkSize + 1) + x), b = a + ChunkSize + 1;
                        indices.Add(a); indices.Add(b); indices.Add(a + 1);
                        indices.Add(a + 1); indices.Add(b); indices.Add(b + 1);
                    }
                if (indices.Count == 0) continue;
                var vertices = new float[(ChunkSize + 1) * (ChunkSize + 1) * 8];
                for (int z = 0; z <= ChunkSize; z++)
                    for (int x = 0; x <= ChunkSize; x++)
                    {
                        int source = (cz + z) * side + cx + x, target = (z * (ChunkSize + 1) + x) * 8;
                        vertices[target] = left + (cx + x) * Spacing;
                        vertices[target + 1] = float.IsFinite(heights[source]) ? heights[source] : 0;
                        vertices[target + 2] = top + (cz + z) * Spacing;
                        vertices[target + 3] = normals[source].X; vertices[target + 4] = normals[source].Y; vertices[target + 5] = normals[source].Z;
                        // Half-texel inset avoids repeat-wrap bleeding at chunk boundaries.
                        vertices[target + 6] = (.5f + x * (bakeSize - 1f) / ChunkSize) / bakeSize;
                        vertices[target + 7] = (.5f + z * (bakeSize - 1f) / ChunkSize) / bakeSize;
                    }
                foreach (uint index in indices.Distinct())
                {
                    int i = (int)index * 8; var p = new Vector3(vertices[i], vertices[i + 1], vertices[i + 2]);
                    model.BoundsMinimum = Vector3.Min(model.BoundsMinimum, p); model.BoundsMaximum = Vector3.Max(model.BoundsMaximum, p);
                    float distance = Vector2.DistanceSquared(new(p.X, p.Z), new(left + 500, top + 500));
                    if (distance >= closest) continue;
                    int local = (int)index;
                    if (layer == Depths && !OpenFloor(cx + local % (ChunkSize + 1), cz + local / (ChunkSize + 1)))
                        distance += 1000000;
                    if (distance < closest) { closest = distance; start = p + Vector3.UnitY * (layer == Depths ? 6 : 3); }
                }
                progress?.Report($"Baking terrain: {(cz / ChunkSize * (GridSize / ChunkSize) + cx / ChunkSize + 1)} / {GridSize / ChunkSize * (GridSize / ChunkSize)}");
                var pixels = new byte[bakeSize * bakeSize * 4];
                for (int z = 0; z < bakeSize; z++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    float wz = top + cz * Spacing + z * (ChunkSize * Spacing) / (bakeSize - 1);
                    for (int x = 0; x < bakeSize; x++)
                    {
                        float wx = left + cx * Spacing + x * (ChunkSize * Spacing) / (bakeSize - 1);
                        var tile = At(wx, wz);
                        float gx=(wx-left)/Spacing,gz=(wz-top)/Spacing;
                        int ix=Math.Clamp((int)gx,0,GridSize-1), iz=Math.Clamp((int)gz,0,GridSize-1), i=iz*side+ix;
                        float fx=gx-ix,fz=gz-iz;
                        var n=Vector3.Lerp(Vector3.Lerp(normals[i],normals[i+1],fx),Vector3.Lerp(normals[i+side],normals[i+side+1],fx),fz);
                        var axes=n*n; axes*=axes;
                        float y=float.Lerp(float.Lerp(heights[i],heights[i+1],fx),float.Lerp(heights[i+side],heights[i+side+1],fx),fz);
                        axes = !float.IsFinite(y) ? Vector3.UnitY : axes/Math.Max(.00001f,axes.X+axes.Y+axes.Z);
                        var color = tile == null ? new Vector4(.5f) : tile.Color(palette, wx, wz, y, axes);
                        int p = (z * bakeSize + x) * 4;
                        pixels[p] = (byte)Math.Clamp(color.X * 255, 0, 255); pixels[p + 1] = (byte)Math.Clamp(color.Y * 255, 0, 255);
                        // Opaque terrain uses the spare alpha channel for linear micro-height.
                        pixels[p + 2] = (byte)Math.Clamp(color.Z * 255, 0, 255);
                        pixels[p + 3] = (byte)Math.Clamp(color.W * 255, 0, 255);
                    }
                }
                string name = $"terrain:{layer.Name}/{Path.GetFileName(scenePath).Split('_')[0]}/{cx / ChunkSize},{cz / ChunkSize}";
                model.Meshes.Add(new() { Name = name, Vertices = vertices, Indices = indices.ToArray(), BaseColor = Vector4.One,
                    CullingMode = VisualModelCullingMode.CounterClockwise,
                    Texture = new() { Name = name, SourcePath = indexPath, Width = bakeSize, Height = bakeSize, Pixels = pixels,
                        IsSrgb = true, AlphaMode = VisualModelAlphaMode.Opaque } });
                model.TriangleCount += indices.Count / 3;
            }
        var surface = palette.Surface(new(left,top), lookup, tiles);
        foreach (var chunk in model.Meshes) chunk.Material.Terrain = surface;
        if (heights.Any(h => !float.IsFinite(h))) warnings.Add("Terrain source coverage is incomplete; unavailable regions were omitted.");
        if (model.Meshes.Count == 0) { model.BoundsMinimum = model.BoundsMaximum = Vector3.Zero; warnings.Add("No terrain geometry was available for this cell."); }
        if (TotkTerrainWater.Add(model, root, scene, layer, left, top, heights, start, warnings, progress, cancellation) is { } waterHeight)
            start.Y = Math.Max(start.Y, waterHeight + 3);
        warnings.Add("Terrain preview uses 2 m geometry, conservative hole edges and approximate surface materials. Water surfaces do not reproduce game waves or refraction.");
        model.ExternalTextureCount = model.Meshes.Count;
        return new(model, warnings.ToArray(), start);
    }

    internal static bool TryCell(string path, out float left, out float top) =>
        TryCell(path, out left, out top, out _);

    internal static bool TryCell(string path, out float left, out float top, out Layer layer)
    {
        left = top = 0;
        layer = Surface;
        var parts = path.Replace('\\', '/').Split('/');
        if (parts.Length < 2) return false;
        if (parts[^2].Equals(Depths.Name, StringComparison.OrdinalIgnoreCase)) layer = Depths;
        else if (!parts[^2].Equals(Surface.Name, StringComparison.OrdinalIgnoreCase)) return false;
        string name = parts[^1].Split('_', '.')[0];
        if (name.Length != 3 || name[0] is < 'A' or > 'J' || name[1] != '-' || name[2] is < '1' or > '8') return false;
        left = (name[0] - 'A' - 5) * 1000; top = (name[2] - '1' - 4) * 1000;
        return true;
    }

    internal static byte[] ReadBounded(string path, int limit)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > limit) throw new InvalidDataException("Terrain resource exceeds the preview size limit.");
        var bytes = new byte[(int)stream.Length]; stream.ReadExactly(bytes); return bytes;
    }
    internal static BotwSarcArchive OpenArchive(string path)
    {
        var compressed = ReadBounded(path, 8 * 1024 * 1024);
        using var decoder = new Decompressor();
        // Terrain archives are dictionary-free Zstd/SARC; cap decompression explicitly.
        var bytes = decoder.Unwrap(compressed, 8 * 1024 * 1024).ToArray();
        return BotwSarcArchive.Parse(bytes);
    }

    internal static float SampleHeight(Area area, ushort[] heights, float x, float z, float scale)
    {
        float u = Math.Clamp(Margin + (x - area.X + area.Size * .5f) * Interior / area.Size, 0, Width - 1);
        float v = Math.Clamp(Margin + (z - area.Z + area.Size * .5f) * Interior / area.Size, 0, Width - 1);
        int ix = Math.Min((int)u, Width - 2), iz = Math.Min((int)v, Width - 2);
        float a = float.Lerp(heights[iz * Width + ix], heights[iz * Width + ix + 1], u - ix);
        float b = float.Lerp(heights[(iz + 1) * Width + ix], heights[(iz + 1) * Width + ix + 1], u - ix);
        return float.Lerp(a, b, v - iz) * scale;
    }

    private sealed class Tile
    {
        private readonly Area area;
        private readonly ushort[] heights;
        private readonly byte[] material;
        internal byte[] MaterialPage => material;
        private readonly int[] holes = new int[(Width + 1) * (Width + 1)];
        internal Tile(Area area, ushort[] heights, byte[] material)
        {
            this.area = area; this.heights = heights; this.material = material;
            for (int z = 0; z < Width; z++)
                for (int x = 0; x < Width; x++)
                {
                    int i = (z * Width + x) * 4, p = (z + 1) * (Width + 1) + x + 1;
                    holes[p] = (Hole(material[i], material[i + 1]) ? 1 : 0) + holes[p - 1] + holes[p - Width - 1] - holes[p - Width - 2];
                }
        }
        private float X(float x) => Math.Clamp(Margin + (x - area.X + area.Size * .5f) * Interior / area.Size, 0, Width - 1);
        private float Z(float z) => Math.Clamp(Margin + (z - area.Z + area.Size * .5f) * Interior / area.Size, 0, Width - 1);
        internal float Height(float x, float z, float scale) => SampleHeight(area, heights, x, z, scale);
        internal Vector4 Color(Palette palette, float x, float z,float y,Vector3 axes)
        {
            // The terrain program samples the ID pair with nearest filtering and
            // the blend weight from the same node with a separate linear sampler.
            float u=X(x)-.5f, v=Z(z)-.5f;
            int ix=Math.Clamp((int)MathF.Floor(u),0,Width-2), iz=Math.Clamp((int)MathF.Floor(v),0,Width-2);
            int i=(iz*Width+ix)*4;
            (byte A,byte B,byte Blend) Cell(int p) => ((byte)(material[p]&127),(byte)(material[p+1]&127),material[p+2]);
            var a=Cell(i); var b=Cell(i+4); var c=Cell(i+4*Width); var d=Cell(i+4*Width+4);
            float fx=Math.Clamp(u-ix,0,1), fz=Math.Clamp(v-iz,0,1);
            var ids=fz<.5f ? (fx<.5f ? a : b) : (fx<.5f ? c : d);
            float blend=float.Lerp(float.Lerp(a.Blend,b.Blend,fx),float.Lerp(c.Blend,d.Blend,fx),fz)/255f;
            return Project(ids.A,ids.B,blend);
            Vector4 Project(byte first,byte second,float blend)
            {
                if(axes.Y>.995f) return palette.Color(first,second,blend,x,z);
                var sum=axes.Y*palette.Color(first,second,blend,x,z);
                if(axes.X>0) sum+=axes.X*palette.Color(first,second,blend,z,y);
                if(axes.Z>0) sum+=axes.Z*palette.Color(first,second,blend,x,y);
                return sum;
            }
        }
        internal bool HasHole(float x0, float z0, float x1, float z1)
        {
            int xa = (int)X(x0), za = (int)Z(z0), xb = Math.Min(Width, (int)MathF.Ceiling(X(x1)) + 1), zb = Math.Min(Width, (int)MathF.Ceiling(Z(z1)) + 1);
            int stride = Width + 1;
            return holes[zb * stride + xb] - holes[za * stride + xb] - holes[zb * stride + xa] + holes[za * stride + xa] > 0;
        }
    }

    internal static TotkTerrainSurface? IslandSurface(string root, IReadOnlyDictionary<int, VisualModelTexture?> colors,
        List<string> warnings, CancellationToken cancellation)
    {
        if (colors.Count == 0) return null;
        var issues = new HashSet<string>();
        using var palette = new Palette(root, [], issues, cancellation, colors);
        var surface = palette.Surface(Vector2.Zero, new Area?[16 * 16], new());
        warnings.AddRange(issues);
        return surface;
    }

    private sealed class Palette : IDisposable
    {
        private readonly Material[] materials;
        private readonly HashSet<string> warnings;
        private readonly CancellationToken cancellation;
        private readonly Dictionary<int, (VisualModelTexture? Albedo, VisualModelTexture? Detail)> textures = new();
        private readonly int[] usage = new int[128];
        private byte[]? file, detailFile;
        private readonly IReadOnlyDictionary<int, VisualModelTexture?>? caveColors;
        internal Palette(string root, Material[] materials, HashSet<string> warnings, CancellationToken cancellation,
            IReadOnlyDictionary<int, VisualModelTexture?>? caveColors)
        {
            this.caveColors = caveColors;
            this.materials = materials; this.warnings = warnings; this.cancellation = cancellation;
            try { if (materials.Length > 0) file = ReadBounded(Path.Combine(root, "TexToGo", "MaterialAlb.txtg"), 128 * 1024 * 1024); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { warnings.Add("Terrain MaterialAlb: " + ex.Message); }
            try { detailFile = ReadBounded(Path.Combine(root, "TexToGo", "MaterialCmb.txtg"), 128 * 1024 * 1024); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { warnings.Add("Terrain MaterialCmb: " + ex.Message); }
        }
        internal Vector4 Color(byte a,byte b,float blend,float x,float z)
        {
            if (a == b || blend <= 0) return Sample(a,x,z);
            if (blend >= 1) return Sample(b,x,z);
            var first = Sample(a,x,z);
            var second = Sample(b,x,z);
            // Give raised features more coverage without erasing a painted layer
            // when its height goes to zero. Neutral heights recover linear blending.
            float wa = (1 - blend) * (.125f + first.W);
            float wb = blend * (.125f + second.W);
            return Vector4.Lerp(first, second, wb / (wa + wb));
        }
        private VisualModelTexture? Decode(byte[]? data, string name, int layer)
        {
            if (data == null) return null;
            cancellation.ThrowIfCancellationRequested();
            try { return TexToGoTexture.Decode(data, name, layer); }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                warnings.Add($"Terrain {name} layer {layer}: {ex.Message}");
                return null;
            }
        }
        private Vector4 Sample(int id, float x, float z)
        {
            if (id >= materials.Length) { warnings.Add($"Terrain material ID {id} has no TSCB descriptor."); return new(.5f); }
            var material = materials[id];
            if (file == null || material.Layer == 120) return new(.5f);
            if (!textures.TryGetValue(material.Layer, out var pair))
            {
                pair = (caveColors?.GetValueOrDefault(material.Layer) ?? Decode(file, "MaterialAlb", material.Layer),
                    Decode(detailFile, "MaterialCmb", material.Layer));
                textures[material.Layer] = pair;
            }
            if (pair.Albedo == null) return new(.5f);
            usage[id]++;
            float u = x * material.U, v = z * material.V;
            var rgb = Bilinear(pair.Albedo, u, v);
            return new(rgb, pair.Detail == null ? .5f : Bilinear(pair.Detail, u, v).Z);
        }
        private static Vector3 Bilinear(VisualModelTexture texture, float u, float v)
        {
            float px = (u - MathF.Floor(u)) * texture.Width - .5f, pz = (v - MathF.Floor(v)) * texture.Height - .5f;
            int x0 = (int)MathF.Floor(px), z0 = (int)MathF.Floor(pz);
            Vector3 Pixel(int xx, int zz)
            {
                int p = (((zz + texture.Height) % texture.Height) * texture.Width + (xx + texture.Width) % texture.Width) * 4;
                return new(texture.Pixels[p], texture.Pixels[p + 1], texture.Pixels[p + 2]);
            }
            return Vector3.Lerp(Vector3.Lerp(Pixel(x0, z0), Pixel(x0 + 1, z0), px - x0),
                Vector3.Lerp(Pixel(x0, z0 + 1), Pixel(x0 + 1, z0 + 1), px - x0), pz - z0) / 255;
        }
        internal TotkTerrainSurface? Surface(Vector2 origin, Area?[] lookup, Dictionary<string,Tile> tiles)
        {
            // Logical IDs can share one physical slice with different UV scales.
            // Retain references to the decoded arrays, never another copy per chunk.
            bool island = materials.Length == 0 && tiles.Count == 0;
            if (!island && tiles.Count == 0) return null;
            var active = Enumerable.Range(0, Math.Min(usage.Length, materials.Length))
                .Where(id => usage[id] > 0)
                .GroupBy(id => materials[id].Layer)
                .OrderByDescending(group => group.Sum(id => usage[id]));
            var albedo = new List<VisualModelTexture>();
            var detail = new List<VisualModelTexture>();
            var config = Enumerable.Repeat(new Vector4(0,0,-1,0),128).ToArray();
            long remaining = 128L << 20;
            bool Compatible(VisualModelTexture color, VisualModelTexture packed) =>
                albedo.Count == 0 || (color.Width == albedo[0].Width && color.Height == albedo[0].Height &&
                    packed.Width == detail[0].Width && packed.Height == detail[0].Height);
            foreach (var group in active)
            {
                var (color, packed) = textures[group.Key];
                if (color == null || packed == null || !Compatible(color,packed) ||
                    color.Pixels.Length + packed.Pixels.Length > remaining) continue;
                foreach (int id in group) config[id] = new(materials[id].U, materials[id].V, albedo.Count, 0);
                albedo.Add(color);
                detail.Add(packed);
                remaining -= color.Pixels.Length + packed.Pixels.Length;
            }
            if (!island && albedo.Count == 0) return null;
            // The shared array replaces the cave's standalone color upload. Only detail is extra.
            if (caveColors != null)
            {
                long caveBudget = (island ? 48L : 24L) << 20;
                foreach (var (layer, color) in caveColors)
                {
                    if (detail.Count > 0 && caveBudget < detail[0].Pixels.Length) break;
                    if (color == null || albedo.Contains(color)) continue;
                    var packed = textures.TryGetValue(layer, out var pair) ? pair.Detail : Decode(detailFile, "MaterialCmb", layer);
                    if (packed == null || !Compatible(color,packed)) continue;
                    albedo.Add(color);
                    detail.Add(packed);
                    caveBudget -= packed.Pixels.Length;
                }
            }

            if (albedo.Count == 0) return null;
            var nodes = new List<byte[]>();
            // Island projections use physical slice indices, never the heightfield
            // indirection. Keep a complete GL array bound for the shared shader.
            if (island) nodes.Add(new byte[Width * Width * 4]);
            var indices = new Dictionary<string,int>();
            var pages = Enumerable.Repeat(new Vector4(0,0,0,-1),lookup.Length).ToArray();
            for (int i = 0; i < lookup.Length; ++i)
            {
                if (lookup[i] is not {} area || !tiles.TryGetValue(area.Name, out var tile)) continue;
                if (!indices.TryGetValue(area.Name, out int index))
                {
                    indices[area.Name] = index = nodes.Count;
                    nodes.Add(tile.MaterialPage);
                }
                pages[i] = new(area.X - area.Size * .5f, area.Z - area.Size * .5f, Interior / area.Size, index);
            }
            return new(origin, pages, config, nodes.ToArray(), albedo.ToArray(), detail.ToArray());
        }
        public void Dispose() { file = detailFile = null; textures.Clear(); }
    }
}
