using System.Globalization;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using HKCLTool;

namespace PhysicsTool.Desktop.Rendering;

// Keep Killz's source intact. Only adapt the host API and the preview render pass here.
internal static class BotwShaderSource
{
    internal sealed record Field(string Name, string Type, float[] Default);
    internal static readonly IReadOnlyList<Field> Fields = ReadFields();
    internal static float[] ParameterValues(Field field, float[] authored)
    {
        int count = field.Type switch { "vec2" => 2, "vec3" => 3, "vec4" => 4, "mat2x4" => 8, "mat3x4" => 12, _ => 1 };
        if (authored.Length >= count) return authored;
        // Wii U stores scalar array indices where the shared shader declares vec2.
        var values = new float[count];
        field.Default.AsSpan(0, Math.Min(count, field.Default.Length)).CopyTo(values);
        authored.CopyTo(values, 0);
        return values;
    }
    private static readonly ConcurrentDictionary<(string Name, bool Field), string> Sources = new();
    internal static string Read(string name)
    {
        var assembly = typeof(BotwShaderSource).Assembly;
        using var stream = assembly.GetManifestResourceStream(assembly.GetManifestResourceNames()
            .Single(n => n.EndsWith(".BotwNative." + name, StringComparison.Ordinal)))!;
        return new StreamReader(stream).ReadToEnd();
    }
    private static IReadOnlyList<Field> ReadFields()
    {
        var fields = new List<Field>();
        foreach (Match block in Regex.Matches(Read("Uniforms.glsl"), @"uniform\s+\w+[^\{]*\{(?<body>.*?)\}\s*(?<instance>\w+)\s*;", RegexOptions.Singleline))
        foreach (Match field in Regex.Matches(block.Groups["body"].Value,
            @"\b(?<type>float|vec[234]|mat[234](?:x[234])?)\s+(?<name>\w+)\s*;(?<comment>[^\r\n]*)"))
        {
            var defaults = Regex.Match(field.Groups["comment"].Value, "default_value=\"([^\"]+)\"");
            var values = defaults.Success ? defaults.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => float.Parse(s, CultureInfo.InvariantCulture)).ToArray() : [];
            fields.Add(new(block.Groups["instance"].Value + "." + field.Groups["name"].Value, field.Groups["type"].Value, values));
        }
        return fields;
    }
    internal static string Defines(BotwPreviewMaterial material, bool emission, bool field = false)
    {
        var options = new SortedDictionary<string, int>(material.Options, StringComparer.Ordinal)
        {
            ["BLENDER_RENDER"] = 0,
            ["gsys_weight"] = 0, // Vertex positions and normals have already been CPU skinned.
            ["gsys_assign_type"] = 1,
            ["gsys_assign_variation"] = 0,
            ["PT_FIELD_SCENE"] = field ? 1 : 0,
            ["PT_GROUND_MATERIAL"] = field && material.TerrainRock ? 1 : 0
        };
        if (!emission) options["uking_enable_emission"] = 0;
        if (field)
        {
            // Map vertices are already in world space. Ice Spear likewise leaves
            // local-space wind/interaction and tree-cut deformation to the game.
            options["uking_enable_wind_vtx_transform"] = 0;
            options["uking_enable_lumberjack"] = 0;
        }
        return string.Join("\n", options.Where(p => Regex.IsMatch(p.Key, @"^[A-Za-z_]\w*$"))
            .Select(p => $"#define {p.Key} {p.Value.ToString(CultureInfo.InvariantCulture)}")) + "\n";
    }
    private static readonly ConcurrentDictionary<bool, (string Name, string Type)[]> Samplers = new();
    private static bool IsField(string defines) => defines.Contains("#define PT_FIELD_SCENE 1", StringComparison.Ordinal);
    internal static (string Name, string Type)[] GlobalSamplers(string defines) =>
        Samplers.GetOrAdd(IsField(defines), field => NativeMaterialState.GlobalSamplers(
            Template("Material.vert", field), Template("Material.frag", field), 6));
    private static string Template(string name, bool field) =>
        Sources.GetOrAdd((name, field), key => Prepare(key.Name, key.Field));
    internal static string Build(string name, string defines, bool es)
    {
        string source = Template(name, IsField(defines));
        return (es ? "#version 300 es\nprecision highp float;\nprecision highp int;\nprecision highp sampler2D;\nprecision highp sampler2DArray;\nprecision highp sampler2DArrayShadow;\nprecision highp sampler3D;\n" : "#version 150\n#extension GL_ARB_shader_bit_encoding : require\n")
            + "#define fma(a,b,c) ((a)*(b)+(c))\n" + defines + source;
    }
    private static string Prepare(string name, bool field)
    {
        string Expand(string file) => Regex.Replace(Read(file), "#include\\s+\"([^\"]+)\"", m => Expand(m.Groups[1].Value));
        string source = Expand(name);
        // GLSL 150/ES lack C token-pasting. Expand the source's two indexed macros
        // before handing the remaining preprocessing to the driver.
        source = Regex.Replace(source, @"\\\r?\n", " ");
        foreach (string macro in new[] { "FETCH_ONCE", "CALC_COLOR" })
        {
            var definition = Regex.Match(source, @"(?m)^#define " + macro + @"\(n\) (?<body>[^\r\n]*)");
            if (!definition.Success) continue;
            source = source.Remove(definition.Index, definition.Length);
            source = Regex.Replace(source, @"\b" + macro + @"\((\d+)\)", m =>
                Regex.Replace(definition.Groups["body"].Value, @"\bn\b", m.Groups[1].Value).Replace("##", ""));
        }
        source = Regex.Replace(source, @"^\s*#version[^\r\n]*", "", RegexOptions.Multiline);
        source = Regex.Replace(source, @"layout\s*\([^)]*\)\s*", "");
        // Share unavailable scene inputs at compile time as well as binding time;
        // otherwise emissive variants can exceed a 16-sampler fragment limit.
        var fallbacks = new Dictionary<string, (string Type, string Name)>();
        source = Regex.Replace(source, @"uniform\s+(sampler\w+)\s+(\w+)\s*;", match =>
        {
            string type = match.Groups[1].Value, sampler = match.Groups[2].Value;
            if (Regex.IsMatch(sampler, @"^cTexture[0-5]$") || sampler == "cGSys07_DepthShadowCascade" ||
                sampler is "cTerrainAlbedo" or "cTextureArray0" or "cTextureArray1" or "cGSys03_NormalizedLinearDepth" or "cGSysRenderTargetColor" && field) return match.Value;
            string color = sampler.Contains("LightAnalyzed", StringComparison.Ordinal) ? "LightAnalyzed" :
                sampler.Contains("Shadow", StringComparison.Ordinal) || sampler.Contains("Occlusion", StringComparison.Ordinal) ? "Shadow" : "Black";
            fallbacks[sampler] = (type, "ptGlobal" + color + "_" + type);
            return "";
        });
        foreach (var (sampler, fallback) in fallbacks)
            source = Regex.Replace(source, @"\b" + Regex.Escape(sampler) + @"\b", fallback.Name);
        source = string.Join("\n", fallbacks.Values.Distinct().Select(f => $"uniform {f.Type} {f.Name};")) + "\n" + source;
        source = Regex.Replace(source, @"uniform\s+(\w+)([^\{;]*)\{(.*?)\}\s*(\w+)\s*;",
            m => $"struct {m.Groups[1]} {{{m.Groups[3]}}}; uniform {m.Groups[1]} {m.Groups[4]};", RegexOptions.Singleline);
        if(field && name.EndsWith(".vert",StringComparison.Ordinal))
        {
            // Ice Spear's native overlay separation is in view-space metres,
            // not a slope-dependent screen-space polygon offset.
            source="uniform float ptOverlaySeparation;\n"+source.Replace("gl_Position = vec4(viewPos, 1.0) * context.cProj;",
                "gl_Position = vec4(viewPos + normalize(fViewNormal.xyz)*ptOverlaySeparation, 1.0) * context.cProj;");
        }
        if (name.EndsWith(".frag", StringComparison.Ordinal))
        {
            // Preview control scales only the native emissive term, before exposure.
            source = "uniform float ptEmissionIntensity;\n" + source.Replace("color += emissive;", "color += emissive * ptEmissionIntensity;");
            if (field)
            {
                string ground = BotwHdrComposition.LinearColor + "\n" + BotwFieldRenderer.Read("ground_light.glsl")
                    + "\n" + BotwFieldRenderer.Read("ground_material.glsl") + "\n";
                const string pass = "void MaterialPass()";
                const string eval = "SurfaceData sd = EvalSurface();";
                int begin = source.IndexOf(pass,StringComparison.Ordinal);
                int surface = source.IndexOf(eval,begin,StringComparison.Ordinal);
                source = source.Insert(surface+eval.Length,"\n#if PT_GROUND_MATERIAL\nptBlendGround(sd);\n#endif\n")
                    .Insert(begin,ground);
                const string gloss = "s.gloss  = gloss;";
                source = source.Replace(gloss, "#if PT_GROUND_MATERIAL\ns.gloss=mix(gloss,ptTileGloss,ptTileWeight);\n#else\n"+gloss+"\n#endif");
                source = source.Replace("texture(cGSys03_NormalizedLinearDepth,", "ptReadSceneDepth(")
                    .Replace("texture(cGSysRenderTargetColor,", "ptReadSceneColor(");
                source = "uniform vec4 ptSceneNearFar;\nuniform float ptSceneReady;\nuniform float ptSceneExposure;\nvec4 ptReadSceneDepth(vec2 uv);\nvec4 ptReadSceneColor(vec2 uv);\n" + source;
                // Native screen coordinates are top-left; OpenGL scene attachments are bottom-left.
                source += "\nvec4 ptReadSceneDepth(vec2 uv) { if(ptSceneReady<0.5)return vec4(1); uv.y=1.0-uv.y; float n=ptSceneNearFar.x,f=ptSceneNearFar.y,d=texture(cGSys03_NormalizedLinearDepth,uv).r; float z=n*f/(n+(1.0-d)*(f-n)); return vec4((z-n)/(f-n)); }\n" +
                    // Snapshots retain HDR radiance. Remove only the host exposure;
                    // never try to invert an already clipped display transform.
                    "vec4 ptReadSceneColor(vec2 uv) { if(ptSceneReady<0.5)return vec4(0); uv.y=1.0-uv.y; vec4 c=texture(cGSysRenderTargetColor,uv); c.rgb/=max(ptSceneExposure,0.0001); return c; }\n";
            }
            source = Regex.Replace(source, @"\bvoid\s+main\s*\(", "void BotwMain(");
            // The game applies coverage in its z/gbuffer pass. This forward viewport
            // needs that same alpha test in both its depth and color draws.
            source += "\nuniform float ptBrightness;\nuniform float ptSelected;\nvoid main() { BotwMain(); AlphaTest(GetSourceChannel(uking_transparency_color,uking_transparency_channel).w); vec3 c=max(oColor.rgb,vec3(0))*ptBrightness;\n" +
                "#if PT_GROUND_MATERIAL\nif(ptHasContact) oColor.a=-1.0;\n#endif\n#if PT_FIELD_SCENE\noColor.rgb=c;\n#else\n" +
                "oColor.rgb=mix(12.92*c,1.055*pow(c,vec3(1.0/2.4))-0.055,step(vec3(0.0031308),c));\n#endif\n oColor.rgb=mix(oColor.rgb,vec3(1.0,0.65,0.12),ptSelected*0.45\n#if PT_GROUND_MATERIAL\n*(1.0-ptTileWeight)\n#endif\n); }\n";
        }
        // Remove unused skin attributes before adding the placement matrix.
        if (name == "Material.vert")
            source = ModelGlRenderer.InstanceVertex(Regex.Replace(source, @"\bin\s+u?vec4\s+aBlend(?:Weight|Index)[01];", ""));
        return source;
    }
}
