using System.Numerics;
using System.Runtime.InteropServices;
using HKCLTool;
namespace PhysicsTool.Desktop.Rendering;
// Ported from the original viewport, preserving UV-seam tangent grouping.
public static class ModelVertices
{
    internal static bool UpdateOotPose(VisualModelMesh previous, VisualModelMesh source, float[] packed)
    {
        int count = source.Vertices.Length / 8;
        if (source.Material.Totk is not { IsOot: true } || !ReferenceEquals(previous.Material, source.Material) ||
            !ReferenceEquals(previous.UvSets, source.UvSets) || !ReferenceEquals(previous.Indices, source.Indices) ||
            packed.Length != count * 24 || source.Tangents.Length != count || source.TangentUvSet != source.Material.NormalUvSet)
            return false;
        // UVs and vertex colours belong to the unchanged material/topology.
        // Only positions, normals and the already-skinned tangents vary here.
        for (int i = 0; i < count; i++)
        {
            Array.Copy(source.Vertices, i * 8, packed, i * 24, 6);
            var t = source.Tangents[i];
            WriteVisualModelTangent(packed, i, 24, new(t.X, t.Y, t.Z), t.W);
        }
        return true;
    }
    private const int SourceStride = 8;
    private const int StandardStride = 20;
    private const int GameStride = 24;

    public static float[] Build(VisualModelMesh source)
    {
        float[] buffer = [];
        Pack(source, ref buffer);
        return buffer;
    }

    // A renderer can reuse one scratch array after each synchronous GPU upload.
    // Return only the written slice, so a smaller mesh never uploads stale data.
    internal static ReadOnlySpan<float> Pack(VisualModelMesh source, ref float[] buffer)
    {
        var material = source.Material;
        var uvSets = material.Totk?.UvSets ?? material.Botw?.UvSets;
        int stride = uvSets == null ? StandardStride : GameStride;
        int count = source.Vertices.Length / SourceStride;
        int length = checked(count * stride);
        if (buffer.Length < length) buffer = new float[length];

        if (material.Cave is { } cave)
        {
            for (int i = 0; i < count; i++)
            {
                var vertex = buffer.AsSpan(i * stride, stride);
                source.Vertices.AsSpan(i * SourceStride, SourceStride).CopyTo(vertex);
                cave.BlendAttributes.AsSpan(i * 9, 9).CopyTo(vertex[8..]);
                vertex[17..].Clear();
            }
            return buffer.AsSpan(0, length);
        }

        var normalUvs = ResolveUvCoordinates(source, material.NormalUvSet);
        bool authored = source.Tangents.Length == count && source.TangentUvSet == material.NormalUvSet;
        if (material.Totk is { } totk && totk.Integers.GetValueOrDefault("totkNormalSource", -1) is >= 0 and <= 7 and var slot)
        {
            var srt = totk.Vectors[$"totkTextureSrt{slot}"];
            float rotation = totk.Scalars[$"totkTextureRotation{slot}"];
            if (srt != new Vector4(1, 1, 0, 0) || rotation != 0)
            {
                normalUvs = TransformNormalUvs(source, normalUvs, srt, rotation, totk.Native);
                authored = false;
            }
        }

        // Game shaders read the four raw channels. Only the standard shader needs
        // material-specific channels in those slots. Both keep the auxiliary UV.
        var uv0 = ResolveUvCoordinates(source, uvSets?[0] ?? material.AlbedoUvSet);
        var uv1 = ResolveUvCoordinates(source, uvSets?[1] ?? material.SpmUvSet);
        var uv2 = uvSets == null ? normalUvs : ResolveUvCoordinates(source, uvSets[2]);
        var uv3 = ResolveUvCoordinates(source, uvSets?[3] ?? material.AmbientOcclusionUvSet);
        var auxiliary = ResolveUvCoordinates(source, material.AuxiliaryUvSet);
        var colors = material.Totk?.VertexColors ?? material.Botw?.VertexColors;
        var vertices = source.Vertices;
        for (int i = 0; i < count; i++)
        {
            int offset = i * stride;
            vertices.AsSpan(i * SourceStride, 6).CopyTo(buffer.AsSpan(offset));
            CopyUv(uv0, vertices, i, buffer, offset + 6);
            CopyUv(uv1, vertices, i, buffer, offset + 8);
            CopyUv(uv2, vertices, i, buffer, offset + 10);
            CopyUv(uv3, vertices, i, buffer, offset + 12);
            CopyUv(auxiliary, vertices, i, buffer, offset + 14);
            if (colors != null)
            {
                var color = i < colors.Length ? colors[i] : Vector4.One;
                color.CopyTo(buffer.AsSpan(offset + 20));
            }
            if (authored) source.Tangents[i].CopyTo(buffer.AsSpan(offset + 16));
        }

        if (!authored) WriteVisualModelTangents(source, normalUvs, buffer, stride);
        return buffer.AsSpan(0, length);
    }

    private static float[] TransformNormalUvs(VisualModelMesh source, float[]? normal, Vector4 srt,
        float rotation, bool native)
    {
        // Native materials rotate before scaling; preview materials scale first.
        int vertexCount = source.Vertices.Length / SourceStride;
        var transformed = new float[vertexCount * 2];
        float c = MathF.Cos(rotation), s = MathF.Sin(rotation);
        for (int v = 0; v < vertexCount; v++)
        {
            var raw = ReadVisualModelUv(normal, source.Vertices, v);
            if (native)
            {
                transformed[v * 2] = srt.X*(c*raw.X+s*raw.Y)+srt.Z;
                transformed[v * 2+1] = srt.Y*(-s*raw.X+c*raw.Y)+srt.W;
                continue;
            }
            var uv = raw * new Vector2(srt.X, srt.Y);
            transformed[v * 2] = c * uv.X + s * uv.Y + srt.Z;
            transformed[v * 2 + 1] = -s * uv.X + c * uv.Y + srt.W;
        }
        return transformed;
    }

    private static void WriteVisualModelTangents(
        VisualModelMesh source,
        float[]? normalUvs,
        float[] target,
        int targetStride)
    {
        const int sourceStride = 8;
        var vertexCount = source.Vertices.Length / sourceStride;
        var tangentGroups = new Dictionary<
            (Vector3 Position, Vector3 Normal, Vector2 Uv, int Orientation),
            (Vector3 Tangent, Vector3 Bitangent)>(vertexCount);
        var vertexOrientations = new int[vertexCount];
        for (var vertex = 0; vertex < vertexCount; vertex++)
        {
            var normal = ReadVisualModelVector(source.Vertices, vertex, 3);
            var reference = Math.Abs(normal.Y) < 0.999f ? Vector3.UnitY : Vector3.UnitX;
            var tangent = NormalizeOrFallback(Vector3.Cross(reference, normal), Vector3.UnitX);
            WriteVisualModelTangent(target, vertex, targetStride, tangent, 1.0f);
        }

        Span<int> triangleVertices = stackalloc int[3];
        for (var triangle = 0; triangle + 2 < source.Indices.Length; triangle += 3)
        {
            var first = checked((int)source.Indices[triangle]);
            var second = checked((int)source.Indices[triangle + 1]);
            var third = checked((int)source.Indices[triangle + 2]);
            if ((uint)first >= vertexCount || (uint)second >= vertexCount || (uint)third >= vertexCount)
                continue;

            var edge1 = ReadVisualModelVector(source.Vertices, second, 0)
                - ReadVisualModelVector(source.Vertices, first, 0);
            var edge2 = ReadVisualModelVector(source.Vertices, third, 0)
                - ReadVisualModelVector(source.Vertices, first, 0);
            var uv0 = ReadVisualModelUv(normalUvs, source.Vertices, first);
            var uv1 = ReadVisualModelUv(normalUvs, source.Vertices, second) - uv0;
            var uv2 = ReadVisualModelUv(normalUvs, source.Vertices, third) - uv0;
            var determinant = uv1.X * uv2.Y - uv1.Y * uv2.X;
            if (Math.Abs(determinant) < 0.00000001f)
                continue;

            var inverseDeterminant = 1.0f / determinant;
            var triangleTangent = (edge1 * uv2.Y - edge2 * uv1.Y) * inverseDeterminant;
            var triangleBitangent = (edge2 * uv1.X - edge1 * uv2.X) * inverseDeterminant;
            if (triangleTangent.LengthSquared() < 0.00000001f ||
                triangleBitangent.LengthSquared() < 0.00000001f)
                continue;

            triangleTangent = Vector3.Normalize(triangleTangent);
            triangleBitangent = Vector3.Normalize(triangleBitangent);
            var orientation = determinant < 0.0f ? -1 : 1;
            triangleVertices[0] = first;
            triangleVertices[1] = second;
            triangleVertices[2] = third;
            for (var corner = 0; corner < triangleVertices.Length; corner++)
            {
                var vertex = triangleVertices[corner];
                var normal = NormalizeOrFallback(
                    ReadVisualModelVector(source.Vertices, vertex, 3),
                    Vector3.UnitY);
                var position = ReadVisualModelVector(source.Vertices, vertex, 0);
                var uv = ReadVisualModelUv(normalUvs, source.Vertices, vertex);
                var previous = triangleVertices[(corner + 2) % 3];
                var next = triangleVertices[(corner + 1) % 3];
                var previousEdge = ReadVisualModelVector(source.Vertices, previous, 0) - position;
                var nextEdge = ReadVisualModelVector(source.Vertices, next, 0) - position;
                var cornerWeight = VisualModelCornerAngle(previousEdge, nextEdge);
                var key = (position, normal, uv, orientation);
                ref var accumulated = ref CollectionsMarshal.GetValueRefOrAddDefault(tangentGroups, key, out _);
                accumulated.Tangent += triangleTangent * cornerWeight;
                accumulated.Bitangent += triangleBitangent * cornerWeight;
                vertexOrientations[vertex] = orientation;
            }
        }

        for (var vertex = 0; vertex < vertexCount; vertex++)
        {
            var orientation = vertexOrientations[vertex];
            if (orientation == 0)
                continue;

            var normal = NormalizeOrFallback(
                ReadVisualModelVector(source.Vertices, vertex, 3),
                Vector3.UnitY);
            var key = (
                ReadVisualModelVector(source.Vertices, vertex, 0),
                normal,
                ReadVisualModelUv(normalUvs, source.Vertices, vertex),
                orientation);
            if (!tangentGroups.TryGetValue(key, out var accumulated))
                continue;

            // The FBX bridge expands every polygon corner. Recombine corners
            // that MikkTSpace considers one smooth tangent vertex, while the
            // UV and orientation keys keep seams and mirrored islands split.
            var tangent = accumulated.Tangent - normal * Vector3.Dot(normal, accumulated.Tangent);
            var tangentReference = Math.Abs(normal.Y) < 0.999f ? Vector3.UnitY : Vector3.UnitX;
            tangent = NormalizeOrFallback(
                tangent,
                Vector3.Cross(tangentReference, normal));
            var handedness = Vector3.Dot(
                Vector3.Cross(normal, tangent),
                accumulated.Bitangent) < 0.0f
                ? -1.0f
                : 1.0f;
            WriteVisualModelTangent(target, vertex, targetStride, tangent, handedness);
        }
    }

    private static float VisualModelCornerAngle(Vector3 first, Vector3 second)
    {
        if (first.LengthSquared() < 0.00000001f || second.LengthSquared() < 0.00000001f)
            return 1.0f;

        first = Vector3.Normalize(first);
        second = Vector3.Normalize(second);
        return MathF.Acos(Math.Clamp(Vector3.Dot(first, second), -1.0f, 1.0f));
    }

    private static Vector3 ReadVisualModelVector(
        float[] vertices,
        int vertex,
        int componentOffset)
    {
        var offset = vertex * 8 + componentOffset;
        return new Vector3(vertices[offset], vertices[offset + 1], vertices[offset + 2]);
    }

    private static Vector2 ReadVisualModelUv(
        float[]? coordinates,
        float[] fallbackVertices,
        int vertex)
    {
        return coordinates != null && vertex * 2 + 1 < coordinates.Length
            ? new Vector2(coordinates[vertex * 2], coordinates[vertex * 2 + 1])
            : new Vector2(fallbackVertices[vertex * 8 + 6], fallbackVertices[vertex * 8 + 7]);
    }

    private static void WriteVisualModelTangent(
        float[] target,
        int vertex,
        int targetStride,
        Vector3 tangent,
        float handedness)
    {
        var offset = vertex * targetStride + 16;
        target[offset] = tangent.X;
        target[offset + 1] = tangent.Y;
        target[offset + 2] = tangent.Z;
        target[offset + 3] = handedness;
    }

    private static float[]? ResolveUvCoordinates(VisualModelMesh source, string name)
    {
        foreach (var uv in source.UvSets)
            if (uv.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return uv.Coordinates;
        return null;
    }

    private static void CopyUv(
        float[]? coordinates,
        float[] fallbackVertices,
        int vertex,
        float[] target,
        int targetOffset)
    {
        if (coordinates != null && vertex * 2 + 1 < coordinates.Length)
        {
            target[targetOffset] = coordinates[vertex * 2];
            target[targetOffset + 1] = coordinates[vertex * 2 + 1];
            return;
        }

        target[targetOffset] = fallbackVertices[vertex * 8 + 6];
        target[targetOffset + 1] = fallbackVertices[vertex * 8 + 7];
    }

    private static Vector3 NormalizeOrFallback(Vector3 v, Vector3 fallback) => v.LengthSquared() > 1e-12f ? Vector3.Normalize(v) : fallback;
}
