using System.Buffers.Binary;
using System.Numerics;
using HKCLTool;
using ZstdSharp;

namespace PhysicsTool.Core;

// MinusField/Full uses the second (quad) directory in cave017. Unlike the
// ordinary cave triangle streams, its pages span the entire underground map.
internal static class TotkDepthsShell
{
    internal const string Prefix = "cave:MinusField/";
    private const int PageBytes = 0xec000, Patches = 4096;
    private readonly record struct Run(int Page, int First, int Count, Vector3 Origin);

    internal static void Add(string root, float left, float top, VisualModelData model,
        Dictionary<int, VisualModelTexture?> textures, CancellationToken cancellation)
    {
        string file = Path.Combine(root, "Cave/cave017/MinusField/Full/C.crbin");
        byte[] data = TotkTerrain.ReadBounded(file, 16 << 20);
        int Int(int p) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p));
        int Short(int p) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(p));
        float Float(int p)
        {
            float f = BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(p));
            return float.IsFinite(f) && Math.Abs(f) < 100000 ? f : throw new InvalidDataException("Invalid quad bounds.");
        }
        int Table(int p, int stride, out int count)
        {
            int start = Int(p);
            count = Int(p + 4);
            if (start < 0 || count < 0 || start + (long)stride * count > data.Length)
                throw new InvalidDataException("Invalid quad directory.");
            return start;
        }
        if (data.Length < 0x1dc || !data.AsSpan(0,8).SequenceEqual("cave017\0"u8) ||
            Int(0x1b8) != 0x64000 || Int(0x1bc) != 0x6c000)
            throw new InvalidDataException("Unsupported Depths quad layout.");
        uint id = (uint)Int(0x10);
        int nodes = Table(0xf4,8,out int count), ranges = Table(0x104,8,out int rangeCount);
        int bounds = Table(0x124,24,out int boundCount), streams = Table(0x12c,6,out int streamCount);
        int pages = Table(0x134,8,out int pageCount);
        if (count != rangeCount || count != boundCount)
            throw new InvalidDataException("Mismatched quad node tables.");

        var runs = new List<Run>();
        int total = 0;
        for (int i = 0; i < count; i++)
        {
            int node = nodes + i * 8, box = bounds + i * 24;
            if (Short(node + 6) != 5 || Float(box) > left + 1000 || Float(box + 12) < left ||
                Float(box + 8) > top + 1000 || Float(box + 20) < top) continue;
            // Four 32 m leaf nodes share a quantization origin. The quad
            // coordinates are relative to the roof, 200 m below world zero.
            float Origin(int axis) => Float(0x13c + axis * 4) + 128 * (Short(node + axis * 2) / 4) - 64;
            var origin = new Vector3(Origin(0), Origin(1) - 200, Origin(2));
            int begin = Int(ranges + i * 8), end = Int(ranges + i * 8 + 4);
            if (begin < 0 || end < begin || end > streamCount) throw new InvalidDataException("Invalid quad stream range.");
            for (int j = begin; j < end; j++)
            {
                int p = streams + j * 6;
                int page = Short(p) & 0x1fff, first = Short(p + 2), length = Short(p + 4);
                if (page >= pageCount || Int(pages + page * 8) != PageBytes ||
                    Int(pages + page * 8 + 4) != page || first + length > Patches)
                    throw new InvalidDataException("Invalid Depths quad page.");
                if (length == 0) continue;
                total += length;
                if (total > 600000) throw new InvalidDataException("Depths quad budget exceeded.");
                runs.Add(new(page, first, length, origin));
            }
        }
        if (runs.Count == 0) return;
        // Project ridged stone vertically, with rough rock on ledges.
        byte[]? palette = null;
        VisualModelTexture? Rock(int layer)
        {
            if (textures.TryGetValue(layer, out var cached)) return cached;
            palette ??= TotkTerrain.ReadBounded(Path.Combine(root,"TexToGo/MaterialAlb.txtg"),128 << 20);
            return textures[layer] = TexToGoTexture.Decode(palette, $"Cave material {layer}", layer);
        }
        VisualModelTexture?[] layers = [Rock(98), Rock(115)];
        var normals = new Dictionary<Vector3, Vector3>();
        var batches = new Dictionary<(int, int, int), Batch>();
        using var decoder = new Decompressor();
        foreach (var group in runs.GroupBy(r => r.Page))
        {
            cancellation.ThrowIfCancellationRequested();
            var compressed = TotkTerrain.ReadBounded(Path.Combine($"{file}.{id:x8}", $"{group.Key:D6}.quad"), 2 << 20);
            if (compressed.Length < 8 || BinaryPrimitives.ReadUInt32LittleEndian(compressed) != id)
                throw new InvalidDataException("Depths page ID mismatch.");
            var bytes = decoder.Unwrap(compressed.AsSpan(4), PageBytes);
            if (bytes.Length != PageBytes) throw new InvalidDataException("Truncated Depths page.");
            foreach (var run in group)
            for (int j = run.First; j < run.First + run.Count; j++)
            {
                int block = BinaryPrimitives.ReadInt32LittleEndian(bytes[(0x64000 + j * 8)..]);
                var centre = run.Origin + 4 * new Vector3(block & 63, block >> 6 & 63, block >> 12 & 63);
                var key = ((int)MathF.Floor(centre.X / 100), (int)MathF.Floor(centre.Y / 100), (int)MathF.Floor(centre.Z / 100));
                if (!batches.TryGetValue(key, out var batch)) batches[key] = batch = new();
                batch.Add(centre, (block >> 18) & 7, bytes.Slice(0x6c000 + j * 100, 100), normals);
            }
        }
        foreach (var (key, batch) in batches)
        {
            cancellation.ThrowIfCancellationRequested();
            batch.Smooth(normals);
            model.Meshes.Add(new() { Name = Prefix + key, Texture = layers[0], Vertices = batch.Vertices.ToArray(),
                Indices = batch.Indices.ToArray(), CullingMode = VisualModelCullingMode.Off,
                Material = new() { Cave = new(layers, batch.Blend.ToArray()) } });
            model.TriangleCount += batch.Indices.Count / 3;
            model.BoundsMinimum = Vector3.Min(model.BoundsMinimum, batch.Min);
            model.BoundsMaximum = Vector3.Max(model.BoundsMaximum, batch.Max);
        }
    }

    // Signed 11:10:11 offsets share a per-patch power-of-two extent.
    internal static Vector3 Offset(int bits, int exponent) =>
        new Vector3(bits << 21 >> 21, 2 * (bits << 11 >> 22), bits >> 21) * ((1 << exponent) / 2048f);

    private sealed class Batch
    {
        internal readonly List<float> Vertices = [], Blend = [];
        internal readonly List<uint> Indices = [];
        internal Vector3 Min = new(float.MaxValue), Max = new(float.MinValue);

        internal void Add(Vector3 centre, int exponent, ReadOnlySpan<byte> patch, Dictionary<Vector3, Vector3> normals)
        {
            // The 5x5 grid interpolates two triangles along the anti-diagonal.
            Vector3 a = centre + Offset(BinaryPrimitives.ReadInt32LittleEndian(patch), exponent);
            Vector3 b = centre + Offset(BinaryPrimitives.ReadInt32LittleEndian(patch[16..]), exponent);
            Vector3 c = centre + Offset(BinaryPrimitives.ReadInt32LittleEndian(patch[80..]), exponent);
            Vector3 d = centre + Offset(BinaryPrimitives.ReadInt32LittleEndian(patch[96..]), exponent);
            var n = Vector3.Cross(b - a, c - a) + Vector3.Cross(d - b, c - b);
            if (n.LengthSquared() < 1e-12f) return;
            n = Vector3.Normalize(n);
            uint first = (uint)(Vertices.Count / 8);
            void Vertex(Vector3 p)
            {
                Min = Vector3.Min(Min,p); Max = Vector3.Max(Max,p);
                Vertices.AddRange([p.X,p.Y,p.Z,n.X,n.Y,n.Z,p.X*.1f,p.Z*.1f]);
                normals[p] = normals.GetValueOrDefault(p) + n;
                Blend.AddRange([p.Z*.079f,p.Y*.053f,p.X*.079f,p.Y*.053f,0,0,0,1,1]);
            }
            Vertex(a); Vertex(b); Vertex(c); Vertex(d);
            Indices.AddRange([first,first+1,first+2,first+1,first+3,first+2]);
        }

        // Average across page and draw boundaries, but keep sharp folds separate.
        internal void Smooth(Dictionary<Vector3, Vector3> normals)
        {
            for (int i = 0, j = 0; i < Vertices.Count; i += 8, j += 9)
            {
                var sum = normals[new(Vertices[i], Vertices[i+1], Vertices[i+2])];
                var n = new Vector3(Vertices[i+3], Vertices[i+4], Vertices[i+5]);
                if (Vector3.Dot(n, sum) > .45f * sum.Length()) n = Vector3.Normalize(sum);
                Vertices[i+3] = n.X; Vertices[i+4] = n.Y; Vertices[i+5] = n.Z;
                var weights = n * n;
                weights *= weights;
                weights /= weights.X + weights.Y + weights.Z;
                Blend[j+4] = weights.X;
                Blend[j+5] = weights.Z;
            }
        }
    }
}
