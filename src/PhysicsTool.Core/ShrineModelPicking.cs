using System.Numerics;
using System.Runtime.CompilerServices;
using HKCLTool;

namespace PhysicsTool.Core;

internal readonly record struct TempleBeam(Vector3 Start, Vector3 End, float Radius, bool Redirected);

internal sealed class ShrineModelPicking
{
    private sealed record MeshBounds(Vector3 Minimum, Vector3 Maximum);
    // Placed meshes are replaced on edits; unchanged mesh references retain their bounds.
    private static readonly ConditionalWeakTable<VisualModelMesh, MeshBounds> BoundsCache = new();
    private sealed record Mesh(int Index, int Actor, VisualModelMesh Data, Vector3 Min, Vector3 Max);
    private readonly List<Mesh> _meshes = [], _liquids = [];
    internal ShrineModelPicking(VisualModelData model, IReadOnlyList<int>? meshOwners = null)
    {
        foreach (var (mesh, index) in model.Meshes.Select((m, i) => (m, i)))
        {
            bool liquid = mesh.Material.Field is { Water: true } || mesh.Name.StartsWith("water:", StringComparison.Ordinal);
            int actor = meshOwners?[index] ?? ShrineSceneAssets.MeshActorIndex(mesh) ?? -1;
            var bounds = BoundsCache.GetValue(mesh, static data =>
            {
                var min = new Vector3(float.MaxValue); var max = new Vector3(float.MinValue);
                for (int i = 0; i < data.Vertices.Length; i += 8) { var p = Vertex(data, i / 8); min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
                return new(min, max);
            });
            (liquid ? _liquids : _meshes).Add(new(index, actor, mesh, bounds.Minimum, bounds.Maximum));
        }
    }
    internal IEnumerable<int> Meshes(int actor) => _meshes.Where(m => m.Actor == actor).Select(m => m.Index);
    internal (Vector3 Minimum, Vector3 Maximum)? Bounds(int actor)
    {
        var meshes = _meshes.Where(m => m.Actor == actor).ToArray();
        return meshes.Length == 0 ? null : (meshes.Select(m => m.Min).Aggregate(Vector3.Min), meshes.Select(m => m.Max).Aggregate(Vector3.Max));
    }
    internal int? Pick(Vector3 origin, Vector3 direction, ISet<int> hidden)
        => RayHit(origin, direction, hidden, _meshes).Actor;

    // Reuse the placement index after loading or committing a transform.
    // Never intersect the entire temple on the render thread each frame.
    internal List<TempleBeam> TraceTempleLight(IReadOnlyList<ShrineActor> actors, ISet<int> hidden)
    {
        var beams = new List<TempleBeam>();
        var solids = _meshes.Where(m => !hidden.Contains(m.Index) && !BotwMapMarker.IsMarker(m.Data)
            && m.Data.Material.Totk is not { IsSeal:true } && m.Data.Material.Particle == null).ToArray();
        var mirrors = solids.Where(m => m.Actor >= 0 && m.Data.Name.EndsWith("__Mt_Metal_LightMirror_A",StringComparison.Ordinal))
            .ToLookup(m=>m.Actor);
        foreach (var source in actors)
        {
            if (source.Name is not ("DgnObj_LightSource" or "DgnObj_LightSource_A_02")) continue;
            if (!solids.Any(m=>m.Actor==source.Index)) continue;
            bool large = source.Name.EndsWith("_A_02",StringComparison.Ordinal);
            var direction = Vector3.TransformNormal(Vector3.UnitZ,source.WorldTransform);
            if (direction.LengthSquared() < 1e-6f) continue;
            // Emitter rims lie 3.09 and 6.17 units along local +Z.
            var start = source.Position + direction * (large ? 6.18f : 3.1f);
            direction = Vector3.Normalize(direction);
            float radius = large ? 1.45f : .55f;
            var visited = new HashSet<int> { source.Index };
            int owner = source.Index;
            for (int bounce=0; bounce<5; bounce++)
            {
                var hit = RayHit(start,direction,hidden,solids.Where(m=>m.Actor!=owner),160);
                var end = start + direction * (hit.Distance ?? 160);
                beams.Add(new(start,end,radius,bounce!=0));
                if (hit.Actor is not int id || !visited.Add(id) || mirrors[id].FirstOrDefault() is not {} face) break;
                var center = (face.Min+face.Max)*.5f;
                bool portable = actors[id].Name == "SpObj_LightMirror_A_01";
                // The slider pedestal is not a receiver. Portable devices
                // also accept light on the top of the casing.
                if (Vector3.DistanceSquared(center,end) > (portable ? 1.1f : 1.5f)) break;
                Vector3 axis = Vector3.Zero;
                var v = face.Data.Vertices;
                for (int j=0;j<v.Length;j+=8) axis += new Vector3(v[j+3],v[j+4],v[j+5]);
                if (axis.LengthSquared() < .0001f) break;
                direction = Vector3.Normalize(axis);
                start = center + direction*.05f;
                owner = id;
                radius = portable ? .33f : .58f;
            }
        }
        return beams;
    }

    internal Vector3 PointInFront(Vector3 origin, Vector3 forward, ISet<int> hidden)
    {
        const float reach = 10;
        var surfaces = _meshes.Concat(_liquids).Where(m => !BotwMapMarker.IsMarker(m.Data) &&
            m.Data.Material.Botw is not { MainPass:false } && m.Data.Material.Particle == null);
        var hit = RayHit(origin, forward, hidden, surfaces, reach);
        return origin + forward * (hit.Distance is {} d ? d - Math.Min(.25f, d / 2) : reach);
    }

    internal float? HighestSurface(Vector2 xz, ISet<int> hidden)
    {
        var candidates = _meshes.Concat(_liquids).Where(m =>
            !hidden.Contains(m.Index) && !BotwMapMarker.IsMarker(m.Data) &&
            m.Data.Material.Botw is not { MainPass:false } && m.Data.Material.Particle == null &&
            xz.X >= m.Min.X && xz.X <= m.Max.X && xz.Y >= m.Min.Z && xz.Y <= m.Max.Z).ToArray();
        if (candidates.Length == 0) return null;
        float top = candidates.Max(m => m.Max.Y) + 1f;
        var hit = RayHit(new(xz.X,top,xz.Y), -Vector3.UnitY, hidden, candidates, spawning:true);
        return hit.Distance is {} d ? top - d : null;
    }
    private static (int? Actor, float? Distance) RayHit(Vector3 origin, Vector3 direction, ISet<int> hidden, IEnumerable<Mesh> meshes, float limit = float.MaxValue, bool spawning = false)
    {
        int? actor = null; float closest = limit; int closestIndex = int.MaxValue;
        var candidates = new List<(Mesh Mesh, float Near)>();
        foreach (var mesh in meshes)
        {
            if (!hidden.Contains(mesh.Index) && IntersectsBox(origin, direction, mesh.Min, mesh.Max, closest, out float near))
                candidates.Add((mesh, near));
        }
        candidates.Sort(static (a, b) =>
        {
            int order = a.Near.CompareTo(b.Near);
            return order != 0 ? order : a.Mesh.Index.CompareTo(b.Mesh.Index);
        });
        foreach (var candidate in candidates)
        {
            // A nearer triangle rules out every remaining box beyond its hit distance.
            if (candidate.Near > closest) break;
            var mesh = candidate.Mesh;
            bool skipRoof = spawning && mesh.Data.Name.StartsWith(TotkDepthsShell.Prefix, StringComparison.Ordinal);
            for (int i = 0; i + 2 < mesh.Data.Indices.Length; i += 3)
            {
                var a = Vertex(mesh.Data, (int)mesh.Data.Indices[i]);
                var ab = Vertex(mesh.Data, (int)mesh.Data.Indices[i + 1]) - a; var ac = Vertex(mesh.Data, (int)mesh.Data.Indices[i + 2]) - a;
                var h = Vector3.Cross(direction, ac); float determinant = Vector3.Dot(ab, h);
                if (Math.Abs(determinant) < 1e-8f || (skipRoof && determinant < 0)) continue;
                var s = origin - a; float u = Vector3.Dot(s, h) / determinant; if (u < 0 || u > 1) continue;
                var q = Vector3.Cross(s, ab); float v = Vector3.Dot(direction, q) / determinant; if (v < 0 || u + v > 1) continue;
                float distance = Vector3.Dot(ac, q) / determinant;
                if (distance >= 0 && (distance < closest || distance == closest && mesh.Index < closestIndex))
                { closest = distance; closestIndex = mesh.Index; actor = mesh.Actor >= 0 ? mesh.Actor : null; }
            }
        }
        return (actor, closestIndex == int.MaxValue ? null : closest);
    }
    private static Vector3 Vertex(VisualModelMesh mesh, int i) => new(mesh.Vertices[i * 8], mesh.Vertices[i * 8 + 1], mesh.Vertices[i * 8 + 2]);
    private static bool IntersectsBox(Vector3 origin, Vector3 direction, Vector3 min, Vector3 max, float far, out float near)
    {
        near = 0;
        for (int axis = 0; axis < 3; axis++)
        {
            float o = origin[axis], d = direction[axis];
            if (Math.Abs(d) < 1e-10f) { if (o < min[axis] || o > max[axis]) return false; continue; }
            float a = (min[axis] - o) / d, b = (max[axis] - o) / d;
            near = Math.Max(near, Math.Min(a, b)); far = Math.Min(far, Math.Max(a, b)); if (near > far) return false;
        }
        return true;
    }
}
