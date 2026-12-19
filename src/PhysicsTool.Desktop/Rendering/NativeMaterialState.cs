using System.Runtime.CompilerServices;
using Silk.NET.OpenGL;

namespace PhysicsTool.Desktop.Rendering;

// Uniforms belong to a linked program, not the last mesh or texture binding.
// Cache copies: animation can mutate authored arrays without replacing them.
internal sealed unsafe class NativeMaterialState(uint id, Dictionary<string, int> locations,
    List<(string Name, int Unit, TextureTarget Target, uint Texture)> globals)
{
    internal readonly uint Id = id;
    internal readonly Dictionary<string, int> Locations = locations;
    internal readonly List<(string Name, int Unit, TextureTarget Target, uint Texture)> Globals = globals;
    internal long ScenePass, LastUsed;
    internal bool Deleted;
    private sealed class Slot(int location, string key, string type, float[] defaults, BotwShaderSource.Field? botw)
    {
        internal readonly int Location = location;
        internal readonly string Key = key, Type = type;
        internal readonly float[] Defaults = defaults;
        internal readonly BotwShaderSource.Field? Botw = botw;
        internal float[] Last = [];
    }

    private readonly List<Slot> _material = [];
    private readonly List<Slot> _scene = [];
    private bool _initialized;
    internal readonly List<int> TextureUnits = [];

    // Declarations are common to every variant of a template. The linker
    // still decides which samplers are live for each material's defines.
    internal static (string Name, string Type)[] GlobalSamplers(string vertex, string fragment, int textureCount)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < textureCount; i++) names.Add($"cTexture{i}");
        var result = new List<(string, string)>();
        foreach (var source in new[] { vertex, fragment })
        foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(
            source, @"uniform\s+(sampler\w+)\s+(\w+)\s*;"))
            if (names.Add(match.Groups[2].Value)) result.Add((match.Groups[2].Value, match.Groups[1].Value));
        return result.ToArray();
    }

    internal void Add(int location, string name, string type, float[] defaults, BotwShaderSource.Field? botw = null)
    {
        if (location < 0) return;
        if (name.StartsWith(botw == null ? "Mat." : "mat.", StringComparison.Ordinal))
            _material.Add(new(location, name[4..], type, defaults, botw));
        else
            _scene.Add(new(location, name, type, defaults, null));
    }

    internal void Bind(GL gl, int textureCount, Dictionary<string, float[]> parameters)
    {
        if (!_initialized)
        {
            // Scene-dependent overrides are applied by BindView after these defaults.
            foreach (var slot in _scene) Set(gl, slot, slot.Defaults);
            for (int i = 0; i < textureCount; i++)
            {
                int location = gl.GetUniformLocation(Id, $"cTexture{i}");
                if (location < 0) continue;
                gl.Uniform1(location, i);
                TextureUnits.Add(i);
            }
            foreach (var binding in Globals)
                gl.Uniform1(gl.GetUniformLocation(Id, binding.Name), binding.Unit);
            _initialized = true;
        }
        foreach (var slot in _material)
        {
            var values = slot.Defaults;
            if (parameters.TryGetValue(slot.Key, out var authored))
                values = slot.Botw == null ? authored : BotwShaderSource.ParameterValues(slot.Botw, authored);
            if (values.AsSpan().SequenceEqual(slot.Last)) continue;
            Set(gl, slot, values);
            if (slot.Last.Length != values.Length) slot.Last = new float[values.Length];
            values.CopyTo(slot.Last.AsSpan());
        }
    }

    private static void Set(GL gl, Slot slot, float[] v)
    {
        if (v.Length == 0) return;
        int location = slot.Location;
        fixed (float* p = v)
        {
            switch (slot.Type)
            {
                case "float": gl.Uniform1(location, v[0]); break;
                case "int": gl.Uniform1(location, (int)v[0]); break;
                case "ivec4" when v.Length >= 4: gl.Uniform4(location, (int)v[0], (int)v[1], (int)v[2], (int)v[3]); break;
                case "vec2" when v.Length >= 2: gl.Uniform2(location, 1, p); break;
                case "vec3" when v.Length >= 3: gl.Uniform3(location, 1, p); break;
                case "vec4" when v.Length >= 4: gl.Uniform4(location, 1, p); break;
                case "mat2x4" when v.Length >= 8: gl.UniformMatrix2x4(location, 1, false, p); break;
                case "mat3x4" when v.Length >= 12: gl.UniformMatrix3x4(location, 1, false, p); break;
            }
        }
    }
}

internal sealed class NativePrograms<T>(GL gl, Func<T, bool, bool, string> defines,
    Func<string, NativeMaterialState> create) : IDisposable where T : class
{
    private sealed class Variants
    {
        internal int Hash;
        internal bool Map;
        internal NativeMaterialState? Lit, Emissive;
    }
    private readonly ConditionalWeakTable<T, Variants> _variants = new();
    private readonly Dictionary<string, NativeMaterialState> _linked = new(StringComparer.Ordinal);
    private long _use;
    internal int Count => _linked.Count;

    internal NativeMaterialState Resolve<TValue>(T material, Dictionary<string, TValue> options, bool emission, bool map)
    {
        var variants = _variants.GetOrCreateValue(material);
        // Uploaded sections animate parameters, not compile-time defines. Actor
        // previews can edit shader options without replacing their material.
        if (!map || !variants.Map)
        {
            var hash = new HashCode();
            if (!map)
                foreach (var option in options) { hash.Add(option.Key, StringComparer.Ordinal); hash.Add(option.Value); }
            int current = hash.ToHashCode();
            if (variants.Map != map || variants.Hash != current)
            {
                variants.Map = map;
                variants.Hash = current;
                variants.Lit = variants.Emissive = null;
            }
        }
        ref var program = ref (emission ? ref variants.Emissive : ref variants.Lit);
        if (program == null || program.Deleted)
        {
            string key = defines(material, emission, map);
            if (!_linked.TryGetValue(key, out program))
            {
                if (!map && Count >= 256) Delete(_linked.MinBy(p => p.Value.LastUsed));
                _linked.Add(key, program = create(key));
            }
        }
        program.LastUsed = ++_use;
        return program;
    }

    private void Delete(KeyValuePair<string, NativeMaterialState> entry)
    {
        entry.Value.Deleted = true;
        gl.DeleteProgram(entry.Value.Id);
        _linked.Remove(entry.Key);
    }

    internal void ReleaseMaterials()
    {
        _variants.Clear();
        // Never evict a warmed section's programs just because the camera moved.
        if (Count > 256)
            foreach (var entry in _linked.OrderByDescending(p => p.Value.LastUsed).Skip(256).ToArray()) Delete(entry);
    }

    public void Dispose()
    {
        foreach (var program in _linked.Values) gl.DeleteProgram(program.Id);
        _linked.Clear();
        _variants.Clear();
    }
}
