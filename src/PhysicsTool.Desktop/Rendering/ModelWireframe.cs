namespace PhysicsTool.Desktop.Rendering;

internal static class ModelWireframe
{
    internal static uint[] Edges(uint[] triangles)
    {
        var edges = new List<uint>();
        // UInt64 hashes its halves with XOR, so consecutive grid edges
        // collide heavily. Tuple hashing mixes both vertex IDs independently.
        var seen = new HashSet<(uint, uint)>();
        for (var index = 0; index + 2 < triangles.Length; index += 3)
        {
            AddEdge(triangles[index], triangles[index + 1]);
            AddEdge(triangles[index + 1], triangles[index + 2]);
            AddEdge(triangles[index + 2], triangles[index]);
        }
        return edges.ToArray();

        void AddEdge(uint a, uint b)
        {
            if (a == b) return;
            var key = a < b ? (a, b) : (b, a);
            if (!seen.Add(key)) return;
            edges.Add(a);
            edges.Add(b);
        }
    }
}
