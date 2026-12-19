using System.Buffers.Binary;
using System.Numerics;
using HKCLTool;

namespace PhysicsTool.Core;

internal static class TotkCaveScene
{
    internal static VisualModelData Load(string root, string scenePath, List<string> warnings, IProgress<string>? progress,
        CancellationToken cancellation, Dictionary<int, VisualModelTexture?>? textures = null,
        IReadOnlyList<ShrineActor>? skyActors = null)
    {
        var result = new VisualModelData { BoundsMinimum = new(float.MaxValue), BoundsMaximum = new(float.MinValue) };
        var scene = "/" + ShrineSceneCatalog.SceneName(scenePath.Replace('\\','/'));
        bool depths = scene.EndsWith("/MinusField/E-4", StringComparison.OrdinalIgnoreCase);
        bool castle = scene.EndsWith("/MainField/Castle/Set_HyruleCastle_IslandGround_A", StringComparison.OrdinalIgnoreCase);
        bool surface = TotkTerrain.TryCell(scenePath, out float x, out float z, out var layer) && layer == TotkTerrain.Surface;
        // Sky scenes overlap in XZ and span multiple cells. The placement names
        // identify the rock shells, including their interior caves.
        var skyNames = skyActors?.Where(a => a.Name.StartsWith("SkyIsland_", StringComparison.Ordinal) ||
            a.Name.StartsWith("Cave_", StringComparison.Ordinal)).Select(a => a.Name).ToHashSet(StringComparer.Ordinal);
        if (!surface && !depths && !castle && skyNames is not { Count: > 0 }) return result;
        string folder = Path.Combine(root, "Cave/cave017");
        if (!Directory.Exists(folder)) { warnings.Add("Cave geometry: Cave/cave017 is missing from this dump."); return result; }
        textures ??= new();
        byte[]? palette = null;
        bool Intersects(Vector3 min, Vector3 max) => skyNames != null || depths || castle ||
            (max.X >= x && min.X <= x + 1000 && max.Z >= z && min.Z <= z + 1000);
        string[] files;
        try { files = Directory.GetDirectories(folder).Select(dir => Path.Combine(dir, "C.crbin")).Where(File.Exists).ToArray(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { warnings.Add("Cave geometry: " + ex.Message); return result; }
        foreach (string file in files.Order(StringComparer.Ordinal))
        {
            cancellation.ThrowIfCancellationRequested();
            string name = Path.GetFileName(Path.GetDirectoryName(file))!;
            // The descent crosses several XZ cells, but its placements belong to
            // MinusField E-4. Keep the CentralHyrule shaft on the surface.
            // OpeningSealedShrine_0006 is in local coordinates, not under the castle.
            bool descent = name.StartsWith("Cave_GanonBattel_", StringComparison.Ordinal) ||
                name is "Cave_OpeningSealedShrine_0000" or "Cave_OpeningSealedShrine_0001" or
                    "Cave_OpeningSealedShrine_0004" or "Cave_OpeningSealedShrine_0005";
            if (skyNames != null)
            {
                if (!skyNames.Contains(name)) continue;
            }
            else if (castle)
            {
                if (name != "SkyIsland_CentralHyrule_0004") continue;
            }
            else if (depths != descent || !(name.StartsWith("Cave_", StringComparison.Ordinal) ||
                name.StartsWith("Well_", StringComparison.Ordinal))) continue;
            try
            {
                // Most caves are in other cells. Read their bounds, not every node and page table.
                using var input = File.OpenRead(file);
                var header = new byte[0xe4];
                input.ReadExactly(header);
                Vector3 BoundsAt(int i) => new(BinaryPrimitives.ReadSingleLittleEndian(header.AsSpan(i)),
                    BinaryPrimitives.ReadSingleLittleEndian(header.AsSpan(i+4)), BinaryPrimitives.ReadSingleLittleEndian(header.AsSpan(i+8)));
                if (!Intersects(BoundsAt(0xcc), BoundsAt(0xd8))) continue;
                if (input.Length > 16 * 1024 * 1024) throw new InvalidDataException("Cave index exceeds its size limit.");
                var data = new byte[(int)input.Length]; header.CopyTo(data,0); input.ReadExactly(data.AsSpan(header.Length));
                var cave = new TotkCaveDocument(data);
                if (!Intersects(cave.Minimum, cave.Maximum)) continue;
                progress?.Report((skyNames != null ? "Loading island terrain " : "Loading cave ") + name + "...");
                var pages = new Dictionary<int, byte[]>();
                var caveModel = new VisualModelData();
                // Select whole cave resources by map cell, not individual chunks:
                // entrances and tunnels commonly cross cell boundaries.
                int lod = cave.Subdivisions;
                // Use a complete coarser level for large shells in dense archipelagos
                // instead of dropping the last islands at the shared vertex limit.
                if (skyNames is { Count: > 16 } && lod > 0 && cave.Nodes.Any(n => n.Lod == lod - 1))
                {
                    long triangles = 0;
                    foreach (var n in cave.Nodes.Where(n => n.Lod == lod))
                        for (int s = n.Stream; s < n.Stream + n.Streams; s++) triangles += cave.Streams[s].Triangles;
                    if (triangles > 160000) lod--;
                }
                var buckets = new Dictionary<(int X, int Y, int Z), List<Batch>>();
                try { DecodeLevel(lod); }
                catch (InvalidDataException ex) when (skyNames != null && lod > 0 && cave.Nodes.Any(n => n.Lod == lod - 1))
                {
                    // Some high-resolution streams reference invalid material IDs.
                    // Rebuild the entire shell at one consistent level to avoid cracks.
                    buckets.Clear();
                    pages.Clear();
                    warnings.Add($"{name}: using level {lod - 1}. {ex.Message}");
                    DecodeLevel(lod - 1);
                }
                void DecodeLevel(int level)
                {
                    long triangleCount = 0;
                    foreach (var node in cave.Nodes.Where(n => n.Lod == level))
                    {
                        cancellation.ThrowIfCancellationRequested();
                        float side = cave.SideLength * MathF.Pow(2, cave.Subdivisions - node.Lod);
                        var origin = cave.Origin - new Vector3(side * .49993896f) + new Vector3(node.X, node.Y, node.Z) * side;
                        float scale = side / 4096;
                        var center = (node.Min + node.Max) * .5f;
                        int bucketX = (int)MathF.Floor(center.X / 100), bucketY = (int)MathF.Floor(center.Y / 100), bucketZ = (int)MathF.Floor(center.Z / 100);
                        for (int s = node.Stream; s < node.Stream + node.Streams; s++)
                        {
                            var stream = cave.Streams[s];
                            triangleCount += stream.Triangles;
                            if (triangleCount > 2000000) throw new InvalidDataException("Cave exceeds the two-million-triangle preview limit.");
                            if (!pages.TryGetValue(stream.Page, out var page))
                            {
                                string pagePath = Path.Combine(Path.GetDirectoryName(file)!, $"C.crbin.{cave.Id:x8}", $"{stream.Page:D6}.chunk");
                                pages[stream.Page] = page = TotkMeshCodec.DecodeChunk(ReadBounded(pagePath, 64 * 1024 * 1024), cave.Id, cave.PageSizes[stream.Page]);
                                if (pages.Values.Sum(p => (long)p.Length) > 256 * 1024 * 1024) throw new InvalidDataException("Cave page cache exceeds the preview limit.");
                            }
                            for (int t = 0; t < stream.Triangles; t++)
                            {
                                if ((t & 4095) == 0) cancellation.ThrowIfCancellationRequested();
                                int p = checked(stream.FirstIndex * 2 + t * 6);
                                var a = Vertex(page, BinaryPrimitives.ReadUInt16LittleEndian(page.AsSpan(p)), origin, scale, node.Material);
                                var b = Vertex(page, BinaryPrimitives.ReadUInt16LittleEndian(page.AsSpan(p + 2)), origin, scale, node.Material);
                                var c = Vertex(page, BinaryPrimitives.ReadUInt16LittleEndian(page.AsSpan(p + 4)), origin, scale, node.Material);
                                var slots = Projections(a,b,c,cave.Materials.Length);
                                var key = (bucketX, bucketY, bucketZ);
                                if (!buckets.TryGetValue(key, out var group)) buckets[key] = group = [];
                                var layers = new Slots(cave.Materials[slots.A].Layer,cave.Materials[slots.B].Layer,cave.Materials[slots.C].Layer);
                                Batch? batch = null;
                                foreach (var candidate in group) if (candidate.Fits(layers)) { batch=candidate; break; }
                                if (batch==null) group.Add(batch=new());
                                var units = new Slots(batch.Unit(layers.A),batch.Unit(layers.B),batch.Unit(layers.C));
                                batch.Add(a, slots, cave.Materials, units); batch.Add(b, slots, cave.Materials, units); batch.Add(c, slots, cave.Materials, units);
                            }
                        }
                    }
                }
                VisualModelTexture? Texture(int layer)
                {
                    if (!textures.TryGetValue(layer, out var texture))
                    {
                        try
                        {
                            palette ??= ReadBounded(Path.Combine(root, "TexToGo/MaterialAlb.txtg"), 128 * 1024 * 1024);
                            texture = TexToGoTexture.Decode(palette, $"Cave material {layer}", layer);
                        }
                        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException)
                        { warnings.Add($"Cave texture layer {layer}: {ex.Message}"); }
                        textures[layer] = texture;
                    }
                    return texture;
                }
                foreach (var (key, group) in buckets)
                for (int i=0;i<group.Count;i++)
                {
                    var batch = group[i];
                    var maps = batch.Layers.Select(Texture).ToArray();
                    caveModel.Meshes.Add(new() { Name = $"cave:{name}/{key.X},{key.Y},{key.Z}/{i}", Vertices = batch.Vertices.ToArray(),
                        Indices = batch.Indices.ToArray(), Texture = maps[0], Material = new() { Cave = new(maps,batch.Blends.ToArray()) },
                        CullingMode = VisualModelCullingMode.Off });
                }
                // Publish only a complete cave, never a partial shell after a bad page.
                // Reusable Cannon shells straddle Y=0 in model space. Project
                // textures there first, then place the mesh just like its BFRES rim.
                bool local = skyActors != null && name.StartsWith("SkyIsland_Cannon_", StringComparison.Ordinal) &&
                    cave.Minimum.Y <= 0 && cave.Maximum.Y >= 0;
                var copies = local ? skyActors!.Where(a => a.Name == name).ToArray() : null;
                long vertices = caveModel.Meshes.Sum(m => (long)m.Vertices.Length / 8);
                if (result.Meshes.Sum(m => (long)m.Vertices.Length / 8) + vertices * (copies?.Length ?? 1) > 4000000)
                    throw new InvalidDataException("Cave geometry exceeds the four-million-vertex scene limit.");
                foreach (var mesh in caveModel.Meshes)
                {
                    if (copies != null)
                    {
                        foreach (var actor in copies)
                            ShrineSceneAssets.AddMesh(result, mesh, actor.WorldTransform, mesh.Name + "/" + actor.Index);
                        continue;
                    }
                    result.Meshes.Add(mesh); result.TriangleCount += mesh.Indices.Length / 3;
                    for (int i = 0; i < mesh.Vertices.Length; i += 8)
                    {
                        var p = new Vector3(mesh.Vertices[i], mesh.Vertices[i + 1], mesh.Vertices[i + 2]);
                        result.BoundsMinimum = Vector3.Min(result.BoundsMinimum, p); result.BoundsMaximum = Vector3.Max(result.BoundsMaximum, p);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or OverflowException or UnauthorizedAccessException)
            { warnings.Add($"Cave {name}: {ex.Message}"); }
        }
        if (result.Meshes.Count > 0) warnings.Add("Cave surfaces are read-only previews with approximate material blending.");
        return result;
    }

    internal readonly record struct CaveVertex(Vector3 Position, Vector3 Normal, int A, int B, int C, int Wa, int Wb, int Wc)
    {
        internal int Material => Wa >= Wb && Wa >= Wc ? A : Wb >= Wc ? B : C;
        internal int Weight(int id) => (A==id?Wa:0)+(B==id?Wb:0)+(C==id?Wc:0);
    }
    private readonly record struct Slots(int A,int B,int C);

    // Keep distinct projections even when two lanes address the same texture layer.
    private static Slots Projections(CaveVertex a,CaveVertex b,CaveVertex c,int count)
    {
        Span<int> ids = stackalloc int[] {a.A,a.B,a.C,b.A,b.B,b.C,c.A,c.B,c.C};
        Span<int> best = stackalloc int[] {-1,-1,-1};
        Span<int> scores = stackalloc int[3];
        scores.Clear();
        foreach (int id in ids)
        {
            int score = a.Weight(id)+b.Weight(id)+c.Weight(id);
            if (score==0 || best.Contains(id)) continue;
            if ((uint)id >= count) throw new InvalidDataException("Cave vertex material is outside the palette.");
            for (int i=0;i<3;i++) if (score>scores[i] || score==scores[i] && id<best[i])
            {
                for(int j=2;j>i;j--){best[j]=best[j-1];scores[j]=scores[j-1];}
                best[i]=id;scores[i]=score;break;
            }
        }
        int first=best[0];
        for (int i=1;i<3;i++) if (best[i]<0) best[i]=first;
        best.Sort();
        return new(best[0],best[1],best[2]);
    }
    internal static CaveVertex Vertex(byte[] page, int index, Vector3 origin, float scale, int baseMaterial)
    {
        int offset = checked(index * 28);
        if (offset < 0 || offset > page.Length - 28) throw new InvalidDataException("Cave vertex is outside its page.");
        var data = page.AsSpan(offset, 28);
        uint materials = BinaryPrimitives.ReadUInt32LittleEndian(data);
        ulong packed = BinaryPrimitives.ReadUInt64LittleEndian(data[16..]);
        uint high = BinaryPrimitives.ReadUInt32LittleEndian(data[24..]);
        var position = origin + new Vector3((packed >> 6) & 8191, (packed >> 19) & 8191, (packed >> 32) & 8191) * scale;
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y) || !float.IsFinite(position.Z))
            throw new InvalidDataException("Nonfinite cave vertex.");
        int w0 = (int)(packed >> 45 & 31), w1 = (int)(packed >> 50 & 31), w2 = Math.Max(0, 31 - w0 - w1);
        float nx = (high & 127) / 127f * 2 - 1, ny = (high >> 7 & 127) / 127f * 2 - 1;
        float nz = 1 - Math.Abs(nx) - Math.Abs(ny);
        if (nz < 0) (nx, ny) = ((1 - Math.Abs(ny)) * (nx >= 0 ? 1 : -1), (1 - Math.Abs(nx)) * (ny >= 0 ? 1 : -1));
        var normal = Vector3.Normalize(new(nx, ny, nz));
        return new(position, normal, baseMaterial+(int)(materials>>5&511), baseMaterial+(int)(materials>>14&511),
            baseMaterial+(int)(materials>>23&511), w0,w1,w2);
    }

    private static byte[] ReadBounded(string path, int limit)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > limit) throw new InvalidDataException("Cave resource exceeds its size limit.");
        var bytes = new byte[(int)stream.Length]; stream.ReadExactly(bytes); return bytes;
    }
    private sealed class Batch
    {
        internal readonly List<float> Vertices = [];
        internal readonly List<uint> Indices = [];
        internal readonly List<float> Blends = [];
        internal readonly List<int> Layers = [];
        internal bool Fits(Slots s)
        {
            if (Layers.Count <= 5) return true;
            int needed = Layers.Contains(s.A) ? 0 : 1;
            if (s.B!=s.A && !Layers.Contains(s.B)) needed++;
            if (s.C!=s.A && s.C!=s.B && !Layers.Contains(s.C)) needed++;
            return Layers.Count+needed<=8;
        }
        internal int Unit(int layer)
        {
            int i=Layers.IndexOf(layer);
            if(i>=0) return i;
            Layers.Add(layer); return Layers.Count-1;
        }
        private readonly Dictionary<(CaveVertex, Slots), uint> _indices = [];
        internal void Add(CaveVertex vertex, Slots slots, TotkCaveDocument.Material[] materials, Slots units)
        {
            var p = vertex.Position; var n = vertex.Normal;
            if (!_indices.TryGetValue((vertex, slots), out uint index))
            {
                Vector2 Project(int id)
                {
                    var m=materials[id]; var uv=new Vector2(Vector3.Dot(p,m.U),Vector3.Dot(p,m.V))*m.Scale;
                    if (!float.IsFinite(uv.X) || !float.IsFinite(uv.Y)) throw new InvalidDataException("Nonfinite cave texture coordinate.");
                    return uv;
                }
                var uv=Project(slots.A); var uv1=Project(slots.B); var uv2=Project(slots.C);
                int a=vertex.Weight(slots.A), b=slots.B==slots.A?0:vertex.Weight(slots.B),
                    c=slots.C==slots.A || slots.C==slots.B?0:vertex.Weight(slots.C);
                float sum=Math.Max(1,a+b+c);
                Blends.AddRange([uv1.X,uv1.Y,uv2.X,uv2.Y,b/sum,c/sum,units.A,units.B,units.C]);
                index = (uint)_indices.Count; _indices.Add((vertex, slots), index);
                Vertices.AddRange([p.X, p.Y, p.Z, n.X, n.Y, n.Z, uv.X, uv.Y]);
            }
            Indices.Add(index);
        }
    }
}
