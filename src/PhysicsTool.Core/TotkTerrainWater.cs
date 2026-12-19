using System.Buffers.Binary;
using System.Numerics;
using HKCLTool;
using static PhysicsTool.Core.TotkTerrainFormat;

namespace PhysicsTool.Core;

internal static class TotkTerrainWater
{
    internal const int Side = 68, SampleBytes = 8;
    internal readonly record struct Sample(float Height, byte Material, Vector2 Current);
    private readonly record struct Point(Vector3 Position, float Depth, byte Material, Vector2 Current = default, float ShoreDistance = 0);

    internal static Sample ReadSample(ReadOnlySpan<byte> data, int x, int z, float heightScale)
    {
        if (data.Length < Side * Side * SampleBytes) throw new InvalidDataException("Truncated terrain water image.");
        if ((uint)x >= Side || (uint)z >= Side) throw new ArgumentOutOfRangeException(nameof(x));
        int p = (z * Side + x) * SampleBytes;
        ushort xBits = BinaryPrimitives.ReadUInt16LittleEndian(data[(p + 2)..]);
        ushort zBits = BinaryPrimitives.ReadUInt16LittleEndian(data[(p + 4)..]);
        // Empty texels at page margins have no current, not full negative flow.
        Vector2 current = (xBits | zBits) == 0 ? Vector2.Zero :
            new(BotwTerrainWater.Current(xBits), BotwTerrainWater.Current(zBits));
        return new(BinaryPrimitives.ReadUInt16LittleEndian(data[p..]) * heightScale, data[p + 7], current);
    }

    internal static float? Add(VisualModelData model, string root, Scene scene, TotkTerrain.Layer layer, float left, float top,
        float[] groundHeights, Vector3 start, HashSet<string> warnings, IProgress<string>? progress, CancellationToken cancellation)
    {
        const int cell = TotkTerrain.GridSize, chunk = TotkTerrain.ChunkSize;
        const int margin = 4 * chunk, grid = cell + 2 * margin, stride = grid + 1;
        const float step = TotkTerrain.Spacing;
        // Keep a single row of shared vertices at the boundary. Farther out, use
        // 2, 4, 6 and 8 m steps so the preview reaches one adjacent section.
        var offsets = new float[stride];
        for (int i = 0; i <= cell; i++) offsets[margin + i] = i * step;
        for (int i = 1; i <= margin; i++)
        {
            float spacing = step * (1 + (i - 1) / chunk);
            offsets[margin - i] = offsets[margin - i + 1] - spacing;
            offsets[margin + cell + i] = offsets[margin + cell + i - 1] + spacing;
        }
        const int pages = 48;
        const float size = 62.5f;
        var beds = new Area?[pages * pages];
        var water = new Area?[pages * pages];
        // Water and terrain can have different finest available pages.
        foreach (var area in scene.Areas.Where(a => a.Size >= size && Math.Abs(a.X-left-500) < 1500+a.Size/2 &&
            Math.Abs(a.Z-top-500) < 1500+a.Size/2).OrderBy(a => a.Size))
        {
            int Page(float p) => Math.Clamp((int)MathF.Ceiling(p / size - .5f) + 16, 0, pages);
            int x0 = Page(area.X - left - area.Size/2), x1 = Page(area.X - left + area.Size/2);
            int z0 = Page(area.Z - top - area.Size/2), z1 = Page(area.Z - top + area.Size/2);
            for (int z = z0; z < z1; z++)
            for (int x = x0; x < x1; x++)
            {
                beds[z * pages + x] ??= area;
                if (area.HasWater) water[z * pages + x] ??= area;
            }
        }

        // Read only archives reached by the water, never neighboring actors or material bakes.
        var tiles = new Dictionary<string, byte[]>();
        var heights = new Dictionary<string, ushort[]>();
        var loaded = new HashSet<string>();
        void LoadPage(Area area, bool height)
        {
            string suffix = height ? ".hght" : ".water.extm";
            string file = ArchiveName(area.Name) + suffix;
            if (!loaded.Add(file)) return;
            cancellation.ThrowIfCancellationRequested();
            try
            {
                var archive = TotkTerrain.OpenArchive(Path.Combine(root, "TerrainArc", layer.Name, file + ".ta.zs"));
                foreach (var entry in archive.Entries.Where(e => e.Name.EndsWith(suffix, StringComparison.Ordinal)))
                {
                    var key = entry.Name[..^suffix.Length];
                    if (key.Length != 10 || !key.All(char.IsAsciiHexDigit) || ArchiveName(key) + suffix != file) continue;
                    var data = archive.Read(entry);
                    if (height) heights[key] = DecodeHeight(data.Span);
                    else
                    {
                        _ = ReadSample(data.Span, 0, 0, scene.HeightScale);
                        tiles[key] = data.ToArray();
                    }
                }
                if (height ? !heights.ContainsKey(area.Name) : !tiles.ContainsKey(area.Name))
                    warnings.Add("Terrain water: missing " + area.Name + suffix);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException)
            { warnings.Add("Terrain water " + file + ": " + ex.Message); }
        }

        var points = new Point[stride * stride];
        var visited = new bool[points.Length];
        var frontier = new Queue<int>();
        void Visit(int x, int z, bool inside)
        {
            if ((uint)x > grid || (uint)z > grid) return;
            int index = z * stride + x;
            if (visited[index]) return;
            visited[index] = true;
            float wx = left + offsets[x], wz = top + offsets[z];
            points[index] = new(new(wx, float.NaN, wz), -1, 0);
            int Page(int i) => Math.Clamp((int)MathF.Floor(offsets[i]/size) + 16, inside ? 16 : 0, inside ? 31 : pages-1);
            int slot = Page(z) * pages + Page(x);
            if (water[slot] is not {} area) return;
            if (!tiles.TryGetValue(area.Name, out var bytes))
            {
                LoadPage(area, false);
                if (!tiles.TryGetValue(area.Name, out bytes)) return;
            }
            float ground;
            if (inside) ground = groundHeights[(z-margin)*(cell+1) + x-margin];
            else
            {
                if (beds[slot] is not {} bed) return;
                if (!heights.TryGetValue(bed.Name, out var samples))
                {
                    LoadPage(bed, true);
                    if (!heights.TryGetValue(bed.Name, out samples)) return;
                }
                ground = TotkTerrain.SampleHeight(bed, samples, wx, wz, scene.HeightScale) + layer.HeightOffset;
            }
            if (!float.IsFinite(ground)) return;
            float u = Math.Clamp(2 + (wx - area.X + area.Size * .5f) * 64 / area.Size, 0, Side - 1);
            float v = Math.Clamp(2 + (wz - area.Z + area.Size * .5f) * 64 / area.Size, 0, Side - 1);
            int ix = Math.Min((int)u, Side - 2), iz = Math.Min((int)v, Side - 2);
            Sample At(int xx, int zz) => ReadSample(bytes, xx, zz, scene.HeightScale);
            var a = At(ix, iz); var b = At(ix + 1, iz);
            var c = At(ix, iz + 1); var d = At(ix + 1, iz + 1);
            float fx = u - ix, fz = v - iz;
            float height = float.Lerp(float.Lerp(a.Height, b.Height, fx), float.Lerp(c.Height, d.Height, fx), fz) + layer.HeightOffset;
            var current = Vector2.Lerp(Vector2.Lerp(a.Current, b.Current, fx), Vector2.Lerp(c.Current, d.Current, fx), fz);
            bool right = MathF.Round(u) > ix;
            byte material = (MathF.Round(v) > iz ? (right ? d : c) : (right ? b : a)).Material;
            points[index] = new(new(wx, height, wz), height - ground, material, current);
            if (height > ground && (!inside || x == margin || x == margin + cell || z == margin || z == margin + cell))
                frontier.Enqueue(index);
        }

        progress?.Report("Loading water...");
        for (int z = margin; z <= margin + cell; z++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (int x = margin; x <= margin + cell; x++) Visit(x, z, true);
        }
        // Follow exactly the six edges of the triangulation. Dry neighbors
        // participate in clipping but cannot propagate to disconnected lakes.
        while (frontier.TryDequeue(out int index))
        {
            cancellation.ThrowIfCancellationRequested();
            int x = index % stride, z = index / stride;
            Visit(x-1,z,false); Visit(x+1,z,false);
            Visit(x,z-1,false); Visit(x,z+1,false);
            Visit(x-1,z+1,false); Visit(x+1,z-1,false);
        }
        // Depth against the visible floor can be nonzero at a clipped terrain
        // edge. Carry the distance to that edge separately, in grid cells.
        // Compute it before batching so adjacent chunks get identical weights.
        for (int z = 0; z <= grid; z++)
        for (int x = 0; x <= grid; x++)
        {
            int i = z * stride + x;
            var p = points[i];
            if (p.Depth <= 0) continue;
            // Fade only at the outer preview limit for rivers and open sea.
            float distance = Math.Min(1f, Math.Min(Math.Min(x, grid-x), Math.Min(z, grid-z)) / 16f);
            void Edge(int j, float length = 1)
            {
                var next = points[j];
                if (next.Depth <= 0 && float.IsFinite(next.Position.Y))
                    distance = Math.Min(distance, length * p.Depth / (p.Depth - next.Depth));
            }
            if (x > 0) Edge(i - 1);
            if (x < grid) Edge(i + 1);
            if (z > 0) Edge(i - stride);
            if (z < grid) Edge(i + stride);
            if (x > 0 && z < grid) Edge(i + stride - 1, 1.414214f);
            if (x < grid && z > 0) Edge(i - stride + 1, 1.414214f);
            points[i] = p with { ShoreDistance = distance };
        }
        var textures = new Dictionary<byte, VisualModelTexture>();
        for (int cz = 0; cz < grid; cz += chunk)
        for (int cx = 0; cx < grid; cx += chunk)
        {
            cancellation.ThrowIfCancellationRequested();
            var batches = new Dictionary<byte, Batch>();
            for (int z = cz; z < cz + chunk; z++)
            for (int x = cx; x < cx + chunk; x++)
            {
                int a = z * stride + x, b = a + stride;
                Triangle(points[a], points[b], points[a + 1]);
                Triangle(points[a + 1], points[b], points[b + 1]);
            }
            void Triangle(Point a, Point b, Point c)
            {
                if (!float.IsFinite(a.Position.Y) || !float.IsFinite(b.Position.Y) || !float.IsFinite(c.Position.Y)) return;
                var wettest = a.Depth > b.Depth ? a : b; if (c.Depth > wettest.Depth) wettest = c;
                if (wettest.Depth <= 0) return;
                if (!batches.TryGetValue(wettest.Material, out var batch)) batches[wettest.Material] = batch = new();
                Span<Point> input = [a, b, c]; Span<Point> clipped = stackalloc Point[6]; int count = 0;
                // Intersect shoreline triangles with the ground surface; do not
                // join lakes across dry samples or draw a rectangular water sheet.
                for (int i = 0; i < 3; i++)
                {
                    var current = input[i]; var next = input[(i + 1) % 3];
                    if (current.Depth > 0) clipped[count++] = current;
                    if ((current.Depth > 0) != (next.Depth > 0))
                    {
                        // Always interpolate from wet to dry so both triangles
                        // compute identical intersections and preserve constant axes.
                        var wet = current.Depth > 0 ? current : next;
                        var dry = current.Depth > 0 ? next : current;
                        float t = wet.Depth / (wet.Depth - dry.Depth);
                        clipped[count++] = new(wet.Position + (dry.Position - wet.Position) * t, 0, wettest.Material,
                            Vector2.Lerp(wet.Current, dry.Current, t));
                    }
                }
                for (int i = 1; i + 1 < count; i++) batch.Add(clipped[0], clipped[i], clipped[i + 1]);
            }
            foreach (var (material, batch) in batches)
            {
                if (batch.Indices.Count == 0) continue;
                if (!textures.TryGetValue(material, out var texture)) textures[material] = texture = Surface(material);
                string name = $"water:{layer.Name}/{left},{top}/{cx-margin},{cz-margin}/{material}";
                var mesh = new VisualModelMesh { Name = name, Vertices = batch.Vertices.ToArray(), Indices = batch.Indices.ToArray(), Texture = texture };
                // Type 8 includes the pools around the Lanayru ruins.
                if (material is 0 or 1 or 4 or 6 or 7 or 8)
                    mesh.Material.Field = new(true) { DisplaySrgb = true, ColdWater = material == 4, Currents = batch.Currents.ToArray() };
                model.Meshes.Add(mesh); model.TriangleCount += mesh.Indices.Length / 3;
                model.BoundsMinimum = Vector3.Min(model.BoundsMinimum, batch.Minimum);
                model.BoundsMaximum = Vector3.Max(model.BoundsMaximum, batch.Maximum);
            }
        }
        int startX = margin + Math.Clamp((int)MathF.Round((start.X - left) / step), 0, cell);
        int startZ = margin + Math.Clamp((int)MathF.Round((start.Z - top) / step), 0, cell);
        var startPoint = points[startZ * stride + startX];
        return startPoint.Depth > 0 ? startPoint.Position.Y : null;
    }

    private static VisualModelTexture Surface(byte material)
    {
        byte[] color = material switch
        {
            1 => [85, 146, 149, 190], 2 => [86, 69, 106, 215], 3 => [220, 69, 14, 255],
            4 => [182, 220, 232, 214], 5 => [89, 75, 50, 240], 6 => [71, 140, 151, 145],
            7 => [41, 107, 133, 205], _ => [53, 122, 140, 185]
        };
        return new() { Name = "Terrain water " + material, Width = 1, Height = 1, Pixels = color,
            IsSrgb = true, AlphaMode = VisualModelAlphaMode.Blend };
    }

    private sealed class Batch
    {
        internal List<float> Vertices { get; } = [];
        internal List<uint> Indices { get; } = [];
        internal List<Vector2> Currents { get; } = [];
        internal Vector3 Minimum = new(float.MaxValue), Maximum = new(float.MinValue);
        private readonly Dictionary<Vector3, uint> _vertices = [];
        internal void Add(Point a, Point b, Point c)
        {
            if (Vector3.Cross(b.Position-a.Position, c.Position-a.Position).LengthSquared() < 1e-10f) return;
            foreach (var point in (ReadOnlySpan<Point>)[a,b,c])
            {
                var p=point.Position;
                if (!_vertices.TryGetValue(p, out uint index))
                {
                    index = (uint)_vertices.Count; _vertices.Add(p, index);
                    Vertices.AddRange([p.X, p.Y, p.Z, 0, 1, 0, point.Depth, point.ShoreDistance - 1]);
                    Currents.Add(point.Current);
                    Minimum = Vector3.Min(Minimum, p); Maximum = Vector3.Max(Maximum, p);
                }
                Indices.Add(index);
            }
        }
    }
}
