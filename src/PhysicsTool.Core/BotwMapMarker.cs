using System.Numerics;
using HKCLTool;

namespace PhysicsTool.Core;

internal static class BotwMapMarker
{
    private static readonly VisualModelMesh Cube = CreateCube();
    internal static bool IsMarker(VisualModelMesh mesh) => mesh.Material.ShaderModel == VisualModelShaderModel.EditorMarker;

    internal static void Add(VisualModelData model, BotwMapActor actor) => Add(model, actor.Index, actor.Name, actor.Matrix);

    internal static void Add(VisualModelData model, int index, string name, Matrix4x4 matrix)
    {
        // Ice Spear uses a two-unit Area box and one-unit boxes for other model-less actors.
        float size = name == "Area" ? 2.00002f : 1.00001f;
        ShrineSceneAssets.AddMesh(model, Cube, Matrix4x4.CreateScale(size) * matrix,
            index + ":" + name + "/EditorMarker");
    }

    private static VisualModelMesh CreateCube()
    {
        var vertices = new List<float>();
        var indices = new List<uint>();
        foreach (var (normal, right, up) in new (Vector3, Vector3, Vector3)[] {
            (Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY),
            (-Vector3.UnitZ, -Vector3.UnitX, Vector3.UnitY),
            (Vector3.UnitX, -Vector3.UnitZ, Vector3.UnitY),
            (-Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY),
            (Vector3.UnitY, Vector3.UnitX, -Vector3.UnitZ),
            (-Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ) })
        {
            uint start = (uint)vertices.Count / 8;
            foreach (var uv in new Vector2[] { new(0,0), new(1,0), new(1,1), new(0,1) })
            {
                var p = normal * .5f + right * (uv.X - .5f) + up * (uv.Y - .5f);
                vertices.AddRange([p.X,p.Y,p.Z,normal.X,normal.Y,normal.Z,uv.X,uv.Y]);
            }
            indices.AddRange([start,start+1,start+2,start,start+2,start+3]);
        }
        return new() { Vertices = vertices.ToArray(), Indices = indices.ToArray(),
            CullingMode = VisualModelCullingMode.CounterClockwise,
            Material = new() { ShaderModel = VisualModelShaderModel.EditorMarker } };
    }
}
