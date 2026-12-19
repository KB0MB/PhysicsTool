using HKCLTool;
using Silk.NET.OpenGL;
using System.Numerics;
using System.Text.RegularExpressions;

namespace PhysicsTool.Desktop.Rendering;

public sealed unsafe partial class ModelGlRenderer
{
    private struct MapDraw
    {
        internal int Level, FirstIndex, IndexCount, Next, InstanceStart, InstanceCount;
        internal bool Follower;
    }

    private readonly Dictionary<(object Source, int Level), int> _leaders = new();
    private MapDraw[] _draws = [];
    private Matrix4x4[] _instances = [];
    private uint _instanceBuffer;
    private bool _mapDraws;
    internal int LastBatches { get; private set; }
    internal int LastSavedDraws { get; private set; }
    internal int LastLodMeshes { get; private set; }
    // A section can also show read-only scenery from a separate placement file.
    // Inspect only visible actor draws, without adding work to the normal render path.
    internal bool HasReducedSelectedMesh => _mapDraws && SelectedActors is { Count: > 0 } selected &&
        _visibleOrder.Any(i=>_draws[i].Level>0 &&
            PhysicsTool.Core.ShrineSceneAssets.MeshActorIndex(_meshes[i].Source) is {} actor && selected.Contains(actor));
    internal long LastLodSavings { get; private set; }

    // Placed VAOs already contain world coordinates. Instance zero (also every
    // non-instanced draw) uses that data unchanged. Other instances transform
    // from the first placement's frame to their own before material deformation.
    internal static string InstanceVertex(string source)
    {
        source = Regex.Replace(source, @"\ba(Position|Normal|Tangent)\b", "ptPlaced$1");
        source = Regex.Replace(source, @"in (vec[34]) ptPlaced(Position|Normal|Tangent);",
            "in $1 a$2; $1 ptPlaced$2;");
        source = Regex.Replace(source, @"\bvoid\s+main\s*\(", "void ptVertex(");
        return source + "\n" + """
            in mat4 ptInstance;
            void main()
            {
                ptPlacedPosition = aPosition;
                ptPlacedNormal = aNormal;
                ptPlacedTangent = aTangent;
                if (gl_InstanceID != 0) {
                    mat3 basis = mat3(ptInstance);
                    ptPlacedPosition.xyz = (ptInstance * vec4(aPosition.xyz, 1.0)).xyz;
                    ptPlacedNormal.xyz = normalize(transpose(inverse(basis)) * aNormal.xyz);
                    ptPlacedTangent.xyz = normalize(basis * aTangent.xyz);
                }
                ptVertex();
            }
            """;
    }

    // Switch on projected diameter, not a fixed world distance. Keep some
    // hysteresis at each threshold so camera jitter doesn't flip index ranges.
    internal static int DetailLevel(float pixels, int available, int previous)
    {
        int level = 0;
        for (float threshold = 110; level < available; threshold *= .45f)
        {
            if (pixels >= threshold * (previous > level ? 1.1f : .9f)) break;
            level++;
        }
        return level;
    }

    private void PrepareMapDraws(HashSet<int> excluded, Matrix4x4 camera, float focalPixels)
    {
        _mapDraws = true;
        _leaders.Clear();
        if (_draws.Length != _meshes.Count) _draws = new MapDraw[_meshes.Count];
        var depth = new Vector3(camera.M14, camera.M24, camera.M34);
        var absDepth = Vector3.Abs(depth);
        foreach (int i in _sceneOrder)
        {
            if (excluded.Contains(i)) continue;
            var mesh = _meshes[i];
            var src = mesh.Source;
            ref var draw = ref _draws[i];
            int previous = draw.Level;
            draw = new() { Next = -1, IndexCount = src.Indices.Length };
            if (mesh.TerrainLodCount != 0)
            {
                // Keep close terrain exact. Use the nearest corner, not the centre,
                // so entering a large tile cannot simplify the ground underfoot.
                float near = camera.M44 + .5f * (Vector3.Dot(mesh.Maximum + mesh.Minimum, depth)
                    - Vector3.Dot(mesh.Maximum - mesh.Minimum, absDepth));
                float threshold = focalPixels * (PerformanceMode ? .11f : .18f);
                if (near > threshold * (previous > 0 ? .9f : 1.1f))
                {
                    draw.Level = 1;
                    draw.FirstIndex = src.Indices.Length;
                    draw.IndexCount = mesh.TerrainLodCount;
                    LastLodMeshes++;
                    LastLodSavings += (src.Indices.Length - draw.IndexCount) / 3;
                }
                continue;
            }
            if (src.PlacementKey is not {} prototype || SceneTranslucent(src) || SceneSeal(src) ||
                src.Material.Field != null || src.Material.Cave != null || src.Material.Particle != null ||
                src.Material.Totk is { IsOot:true } or { DepthWrite:false } || src.Material.Botw is { DepthWrite:false } ||
                src.Material.Totk == null && src.Material.Botw == null ||
                src.Material.Totk?.Integers.GetValueOrDefault("totkWhirlpool") == 1 ||
                _skinPass?.Parts.ContainsKey(i) == true || HighlightedEdges?.Contains(i) == true ||
                SelectedActors is { Count: > 0 } selected && PhysicsTool.Core.ShrineSceneAssets.MeshActorIndex(src) is {} actor && selected.Contains(actor))
                continue;
            if (src.DetailLevels.Length != 0 && ReferenceEquals(src.DetailLevels, mesh.UploadedLevels))
            {
                float size = Vector3.Distance(mesh.Minimum, mesh.Maximum);
                float near = camera.M44 + .5f * (Vector3.Dot(mesh.Minimum + mesh.Maximum, depth) - size);
                if (near > 0)
                    draw.Level = DetailLevel(focalPixels * size / near, src.DetailLevels.Length, previous);
                for (int l = 0; l < draw.Level; l++)
                {
                    draw.FirstIndex += draw.IndexCount;
                    draw.IndexCount = src.DetailLevels[l].Length;
                }
                if (draw.Level > 0)
                {
                    LastLodMeshes++;
                    LastLodSavings += (src.Indices.Length - draw.IndexCount) / 3;
                }
            }

            if (!_leaders.TryGetValue((prototype, draw.Level), out int first))
            {
                _leaders.Add((prototype, draw.Level), i);
                continue;
            }
            var leader = _meshes[first];
            if (!ReferenceEquals(leader.Source.Material, src.Material) ||
                !ReferenceEquals(leader.Source.Indices, src.Indices) ||
                !leader.Textures.AsSpan().SequenceEqual(mesh.Textures)) continue;
            draw.Next = _draws[first].Next;
            _draws[first].Next = i;
        }

        // Stream every visible batch at once. Keep the original buffers for
        // shadow, wireframe and incremental edit passes.
        int cursor = 0;
        foreach (int first in _leaders.Values)
        {
            ref var draw = ref _draws[first];
            if (draw.Next < 0 || !Matrix4x4.Invert(_meshes[first].Source.PlacementTransform, out var inverse)) continue;
            if (_instances.Length < _meshes.Count) _instances = new Matrix4x4[_meshes.Count];
            draw.InstanceStart = cursor;
            _instances[cursor++] = Matrix4x4.Identity;
            for (int i = draw.Next; i >= 0; i = _draws[i].Next)
            {
                _draws[i].Follower = true;
                _instances[cursor++] = inverse * _meshes[i].Source.PlacementTransform;
            }
            draw.InstanceCount = cursor - draw.InstanceStart;
        }
        if (cursor == 0) return;
        if (_instanceBuffer == 0) _instanceBuffer = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _instanceBuffer);
        fixed (Matrix4x4* data = _instances)
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(cursor * sizeof(Matrix4x4)), data, BufferUsageARB.StreamDraw);
    }

    private void DrawPlacement(int index)
    {
        var mesh = _meshes[index];
        _gl.BindVertexArray(mesh.Vao);
        var draw = _mapDraws ? _draws[index] : new MapDraw { IndexCount = mesh.Source.Indices.Length };
        void* offset = (void*)(draw.FirstIndex * sizeof(uint));
        if (draw.InstanceCount < 2)
        {
            _gl.DrawElements(PrimitiveType.Triangles, (uint)draw.IndexCount, DrawElementsType.UnsignedInt, offset);
            return;
        }
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _instanceBuffer);
        for (uint j = 0; j < 4; j++)
        {
            _gl.VertexAttribPointer(10 + j, 4, VertexAttribPointerType.Float, false, 64,
                (void*)(draw.InstanceStart * 64 + j * 16));
            _gl.EnableVertexAttribArray(10 + j);
            _gl.VertexAttribDivisor(10 + j, 1);
        }
        _gl.DrawElementsInstanced(PrimitiveType.Triangles, (uint)draw.IndexCount, DrawElementsType.UnsignedInt,
            offset, (uint)draw.InstanceCount);
        for (uint j = 0; j < 4; j++) _gl.DisableVertexAttribArray(10 + j);
        LastBatches++;
        LastSavedDraws += draw.InstanceCount - 1;
    }
}
