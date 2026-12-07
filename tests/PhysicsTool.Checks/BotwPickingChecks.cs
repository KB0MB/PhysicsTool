using System.Numerics;
using System.Reflection;
using HKCLTool;
using PhysicsTool.Core;

internal static class BotwPickingChecks
{
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    internal static void Run()
    {
        var far = Triangle("2:Far", 8);
        var near = Triangle("1:Near", 2);
        var terrain = Triangle("Terrain/test", 4);
        Require(Pick(far, near) == 1 && Pick(near, far) == 1, "Nearest actor depends on mesh order");
        Require(Pick(far, terrain) == null && Pick(terrain, far) == null, "Terrain does not occlude actors");
        Require(Pick(terrain, near, far) == 1, "Terrain behind an actor occludes it");

        var picker = new ShrineModelPicking(Model(near, terrain, far));
        Require(picker.PointInFront(Vector3.Zero, Vector3.UnitZ, new HashSet<int>()) == new Vector3(0,0,1.75f), "Placement went through nearby geometry");
        Require(picker.PointInFront(Vector3.Zero, Vector3.UnitZ, new HashSet<int>{0}) == new Vector3(0,0,3.75f), "Hidden actor blocked placement");
        var forward = Vector3.Normalize(new Vector3(2,1,-3));
        Require(picker.PointInFront(Vector3.One,forward,new HashSet<int>()) == Vector3.One + 10*forward, "Empty-space placement ignored camera pitch or yaw");
        Require(picker.Pick(Vector3.Zero, Vector3.UnitZ, new HashSet<int> { 0 }) == null, "Hidden foreground actor still wins");
        Require(picker.Pick(Vector3.Zero, Vector3.UnitZ, new HashSet<int> { 0, 1 }) == 2, "Hidden terrain still occludes");
        Require(picker.Pick(Vector3.Zero, Vector3.UnitZ, new HashSet<int> { 0, 1, 2 }) == null, "Hidden meshes remain pickable");
        Require(picker.Pick(new Vector3(3, 0, 0), Vector3.UnitZ, new HashSet<int>()) == null, "Parallel ray outside bounds hits");
        Require(picker.Pick(Vector3.Zero, -Vector3.UnitZ, new HashSet<int>()) == null, "Ray hits geometry behind origin");
        Require(Pick() == null, "Empty scene has a hit");

        var namedWater = Triangle("water:test", 1);
        var fieldWater = Triangle("3:FieldWater", 1, water: true);
        var waterPicker = new ShrineModelPicking(Model(namedWater, fieldWater, near));
        Require(waterPicker.Pick(Vector3.Zero, Vector3.UnitZ, new HashSet<int>()) == 1, "Water blocks actor picking");
        Require(waterPicker.Bounds(3) == null && !waterPicker.Meshes(3).Any(), "Field water included in selection bounds");
        Require(waterPicker.Meshes(1).SequenceEqual(new[] { 2 }), "Skipping water changed original mesh indices");
        Require(waterPicker.Pick(Vector3.Zero, Vector3.UnitZ, new HashSet<int> { 2 }) == null, "Hidden indices changed after skipping water");

        // A loose box may begin before another box without containing the nearest triangle.
        var looseFar = Triangle("4:LooseFar", 8, extraVertex: new Vector3(0, 0, 0));
        Require(Pick(looseFar, near) == 1, "Box order substituted for actual triangle distance");
        var looseTie = Triangle("5:LooseTie", 2, extraVertex: new Vector3(0, 0, 0));
        Require(Pick(near, looseTie) == 1 && Pick(looseTie, near) == 5, "Equal-distance hits lost original mesh-order precedence");

        VisualModelMesh Deck(string name,float height,bool water=false) => new()
        {
            Name=name,Material=new(){Field=water?new(true):null,ShaderModel=name.EndsWith("/EditorMarker")?VisualModelShaderModel.EditorMarker:default},Indices=[0,1,2],
            Vertices=[0,height,0,0,1,0,0,0, 2,height+2,0,0,1,0,0,0, 0,height,2,0,1,0,0,0]
        };
        var drop=new ShrineModelPicking(Model(Deck("Terrain/test",3),Deck("water:test",7,true),Deck("1:Roof",12),Deck("3:Area/EditorMarker",100)));
        Require(drop.HighestSurface(new(.5f,.5f),new HashSet<int>())==12.5f,"Spawn missed roof or counted marker");
        Require(drop.HighestSurface(new(.5f,.5f),new HashSet<int>{2})==7.5f,"Spawn missed visible water below hidden roof");
        Require(drop.HighestSurface(new(1.5f,1.5f),new HashSet<int>())==null,"Spawn landed on empty bounding box");
        var cachedBounds = CachedBounds(near);
        var rebuilt = new ShrineModelPicking(Model(far, near));
        Require(ReferenceEquals(cachedBounds, CachedBounds(near)), "Unchanged mesh bounds were recomputed");
        Require(rebuilt.Meshes(1).SequenceEqual(new[] { 1 }), "Cached bounds retained stale scene indices");
        Require(rebuilt.Bounds(1) == (new Vector3(-1, -1, 2), new Vector3(1, 1, 2)), "Reused bounds changed");
        var replacement = Triangle("1:Near", 6);
        var edited = new ShrineModelPicking(Model(replacement));
        Require(!ReferenceEquals(cachedBounds, CachedBounds(replacement)), "Replacement mesh reused stale bounds");
        Require(edited.Bounds(1) == (new Vector3(-1, -1, 6), new Vector3(1, 1, 6)), "Replacement mesh bounds not refreshed");

        Console.WriteLine("PASS: nearest/occluded/hidden/water picking, ray misses, stable ties and weak bounds reuse.");
    }

    private static int? Pick(params VisualModelMesh[] meshes) =>
        new ShrineModelPicking(Model(meshes)).Pick(Vector3.Zero, Vector3.UnitZ, new HashSet<int>());

    private static VisualModelData Model(params VisualModelMesh[] meshes)
    {
        var model = new VisualModelData(); model.Meshes.AddRange(meshes); return model;
    }

    private static VisualModelMesh Triangle(string name, float z, bool water = false, Vector3? extraVertex = null)
    {
        var vertices = new float[extraVertex.HasValue ? 32 : 24];
        Vector3[] points = [new(-1, -1, z), new(1, -1, z), new(0, 1, z)];
        for (int i = 0; i < points.Length; i++) Write(i, points[i]);
        if (extraVertex is { } extra) Write(3, extra);
        return new() { Name = name, Vertices = vertices, Indices = [0, 1, 2], Material = new() { Field = water ? new(true) : null } };
        void Write(int i, Vector3 p) { vertices[i * 8] = p.X; vertices[i * 8 + 1] = p.Y; vertices[i * 8 + 2] = p.Z; }
    }

    private static object CachedBounds(VisualModelMesh mesh)
    {
        // Inspect identity without adding diagnostic state to the production picker.
        var cache = typeof(ShrineModelPicking).GetField("BoundsCache", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        object?[] args = [mesh, null];
        Require((bool)cache.GetType().GetMethod("TryGetValue")!.Invoke(cache, args)!, "Mesh bounds were not cached");
        return args[1]!;
    }
}
