namespace PhysicsTool.Desktop.Rendering;

// Only for complete, regular BotW height grids. Picking and editing keep the
// original index buffer; the second range is for distant map draws only.
internal sealed class BotwTerrainLod
{
    private readonly List<(int Start, int Size)> _patches = [];
    private readonly List<uint> _indices = [];
    private bool[] _corners = [];
    private int _side;

    internal ReadOnlySpan<uint> Build(float[] vertices, float tolerance)
    {
        _side = (int)Math.Sqrt(vertices.Length / 8);
        if (_side < 2 || _side * _side * 8 != vertices.Length) return [];
        if (_corners.Length < _side * _side) _corners = new bool[_side * _side];
        else Array.Clear(_corners);
        _patches.Clear();
        _indices.Clear();

        // The last row/column can be a partial block (256 samples = 255 cells).
        int last = _side - 1;
        for (int i = 0; i <= last; i++)
        {
            _corners[i] = _corners[last * _side + i] = true;
            _corners[i * _side] = _corners[i * _side + last] = true;
        }
        const int block = 8;
        for (int z = 0; z < last; z += block)
            for (int x = 0; x < last; x += block)
                Subdivide(vertices, x, z, block, tolerance);

        // Both sides of a shared edge now know all of its subdivision points.
        foreach (var (start, size) in _patches) Emit(start, size);
        return System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_indices);
    }

    private void Subdivide(float[] vertices, int x, int z, int size, float tolerance)
    {
        if (x >= _side - 1 || z >= _side - 1) return;
        int start = z * _side + x;
        if (size > 1 && (x + size >= _side || z + size >= _side ||
            !Fits(vertices, start, size, tolerance)))
        {
            int half = size / 2;
            Subdivide(vertices, x, z, half, tolerance);
            Subdivide(vertices, x + half, z, half, tolerance);
            Subdivide(vertices, x, z + half, half, tolerance);
            Subdivide(vertices, x + half, z + half, half, tolerance);
            return;
        }
        _patches.Add((start, size));
        int bottom = start + _side * size;
        _corners[start] = _corners[start + size] = true;
        _corners[bottom] = _corners[bottom + size] = true;
    }

    private bool Fits(float[] vertices, int start, int size, float tolerance)
    {
        // Test both planes of the authored diagonal, not a bilinear patch.
        float Height(int i) => vertices[i * 8 + 1];
        float a = Height(start), b = Height(start + size * _side);
        float c = Height(start + size * (_side + 1)), d = Height(start + size);
        for (int z = 0; z <= size; z++)
            for (int x = 0; x <= size; x++)
            {
                float delta = z >= x ? (b - a) * z + (c - b) * x : (d - a) * x + (c - d) * z;
                if (Math.Abs(a + delta / size - Height(start + z * _side + x)) > tolerance)
                    return false;
            }
        return true;
    }

    private void Emit(int a, int size)
    {
        int b = a + size * _side, c = b + size, d = a + size;
        for (int k = 1; k < size; k++)
        {
            if (!_corners[a + k] && !_corners[b + k] &&
                !_corners[a + k * _side] && !_corners[d + k * _side]) continue;

            // Fan only where a neighbouring patch requires extra boundary vertices.
            int center = a + size / 2 * (_side + 1);
            Edge(center, a, b, _side);
            Edge(center, b, c, 1);
            Edge(center, c, d, -_side);
            Edge(center, d, a, -1);
            return;
        }
        Triangle(a, b, c);
        Triangle(c, d, a);
    }

    private void Edge(int center, int from, int to, int step)
    {
        int previous = from;
        for (int i = from; i != to;)
        {
            i += step;
            if (!_corners[i]) continue;
            Triangle(center, previous, i);
            previous = i;
        }
    }

    private void Triangle(int a, int b, int c)
    {
        _indices.Add((uint)a);
        _indices.Add((uint)b);
        _indices.Add((uint)c);
    }
}
