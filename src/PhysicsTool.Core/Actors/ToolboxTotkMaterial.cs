using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using Res = Syroot.NintenTools.NSW.Bfres;

namespace HKCLTool;

public sealed class TotkPreviewMaterial
{
    public bool Native { get; init; }
    public Dictionary<string, long> Options { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, float[]> Parameters { get; } = new(StringComparer.Ordinal);
    public BotwPreviewSampler?[] Samplers { get; } = new BotwPreviewSampler?[8];
    public bool[] ColorTextures { get; } = new bool[8];
    public bool IsOot { get; init; }
    public bool Additive { get; init; }
    public bool IsSeal { get; init; }
    public bool IsTranslucent { get; init; }
    public bool DepthWrite { get; init; } = true;
    public string DisplayFace { get; init; } = "both";
    public int Priority { get; init; }
    public VisualModelTexture?[] Textures { get; } = new VisualModelTexture?[8];
    public string[] UvSets { get; } = ["_u0", "_u1", "_u2", "_u3"];
    public Vector4[] VertexColors { get; set; } = [];
    public Dictionary<string, int> Integers { get; } = new();
    public Dictionary<string, float> Scalars { get; } = new();
    public Dictionary<string, Vector4> Vectors { get; } = new();

    internal TotkPreviewMaterial Clone()
    {
        var copy = new TotkPreviewMaterial { Native = Native, IsOot = IsOot, Additive = Additive, IsSeal = IsSeal,
            IsTranslucent = IsTranslucent, DepthWrite = DepthWrite, DisplayFace = DisplayFace, Priority = Priority, VertexColors = VertexColors };
        foreach (var p in Options) copy.Options[p.Key] = p.Value;
        foreach (var p in Parameters) copy.Parameters[p.Key] = (float[])p.Value.Clone();
        foreach (var p in Integers) copy.Integers[p.Key] = p.Value;
        foreach (var p in Scalars) copy.Scalars[p.Key] = p.Value;
        foreach (var p in Vectors) copy.Vectors[p.Key] = p.Value;
        Samplers.CopyTo(copy.Samplers, 0); ColorTextures.CopyTo(copy.ColorTextures, 0);
        Textures.CopyTo(copy.Textures, 0); UvSets.CopyTo(copy.UvSets, 0);
        return copy;
    }
}

internal static class ToolboxTotkMaterial
{
    internal static int Coordinate(long selector) => selector switch { 6 => 3, 7 => 4, 8 => 5, _ => (int)selector };
    private static ReadOnlySpan<byte> Parameter(Res.Material material, string name)
    {
        var p = material.ShaderParams?.FirstOrDefault(p => p.Name == name);
        if (p == null || material.ShaderParamData == null || (long)p.DataOffset + p.DataSize > material.ShaderParamData.Length) return [];
        return material.ShaderParamData.AsSpan(p.DataOffset, (int)p.DataSize);
    }
    private static float Float(Res.Material m, string name, float fallback = 1)
    {
        var bytes = Parameter(m, name);
        if (bytes.Length < 4) return fallback;
        var value = BinaryPrimitives.ReadSingleLittleEndian(bytes);
        return float.IsFinite(value) ? value : fallback;
    }
    internal static (string[] Semantic, string[] Assigned) SamplerSlots(Res.Material m)
    {
        var shader = m.ShaderAssign;
        var names = Enumerable.Range(0, shader.SamplerAssigns?.Count ?? 0).Select(shader.SamplerAssignDict.GetKey).ToArray();
        var assigned = shader.SamplerAssigns?.ToArray() ?? [];
        // These graphs index texture options by shader slot, not BFRES dictionary order.
        // Keep the original layout for graphs whose slot convention isn't known.
        string? Option(string key)
        {
            for (int i = 0; i < (shader.ShaderOptions?.Count ?? 0); i++)
                if (shader.ShaderOptionDict.GetKey(i) == key) return shader.ShaderOptions![i];
            return null;
        }
        var post = Option("o_expression_post_normal");
        bool mapped = Option("o_expression_pre_normal") is "2140560538" or "2198177499" or "979762772" or "4030931869" or "3365560085"
            or "3235105179" or "3737162693" or "1170332424"
            || post is "2317331897" or "2801023353"
            || post == "1195533399" && m.TextureRefs.Any(t => t.StartsWith("Ice_ZoraCliff_", StringComparison.Ordinal));
        if (!mapped) return (names, assigned);
        string[] layout = ["_a0", "_s0", "_n0", "_e0", "_t0", "_a1", "_n1", "bake0"];
        var ordered = new string[layout.Length];
        for (int slot = 0; slot < layout.Length; slot++)
        {
            int index = Array.IndexOf(names, layout[slot]);
            ordered[slot] = index < 0 ? "" : assigned[index];
        }
        return (layout, ordered);
    }

    internal static int SurfaceIndex(object material, int slot = 0)
    {
        if (material is not Res.Material m) return 0;
        string key = $"p_texture_array_index{slot}";
        var p = m.ShaderParams?.FirstOrDefault(p => p.Name == key);
        var bytes = Parameter(m, key);
        if (bytes.Length < 4) return slot == 0 ? 0 : SurfaceIndex(m);
        return p!.Type.ToString().StartsWith("Float", StringComparison.Ordinal)
            ? (int)Math.Clamp(MathF.Round(Float(m, p.Name, 0)), 0, 2047)
            : Math.Clamp(BinaryPrimitives.ReadInt32LittleEndian(bytes), 0, 2047);
    }

    internal static void Apply(object material, VisualModelMesh mesh, Dictionary<string, VisualModelTexture> textures,
        IReadOnlyDictionary<(string Material, string Sampler), string>? overrides = null)
    {
        if (material is not Res.Material m || m.ShaderAssign is not { } shader) return;
        var options = Enumerable.Range(0, shader.ShaderOptions?.Count ?? 0)
            .ToDictionary(i => shader.ShaderOptionDict.GetKey(i), i => shader.ShaderOptions![i]);
        // Static masonry can omit every default option, including albedo slot 0.
        bool bakedStone = shader.ShaderArchiveName == "material" && B("o_enable_bake_texture", false) &&
            O("o_static_shape", 0) != 0 && options.GetValueOrDefault("o_expression_pre_normal") == "2395356617" &&
            O("o_normal_color", -1) == 1 && m.TextureRefs.Any(t => t.EndsWith("_Alb", StringComparison.Ordinal));
        if (!bakedStone && !options.Keys.Any(k => k is "o_albedo_color" or "o_emission_color" or "o_material_behave" || k.StartsWith("o_texcoord") || k.StartsWith("o_texture"))) return;
        int O(string key, int fallback) => options.TryGetValue(key, out var text) && int.TryParse(text.Trim().Trim('(', ')'), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : fallback;
        bool B(string key, bool fallback) => options.TryGetValue(key, out var text) && bool.TryParse(text.Trim().Trim('(', ')'), out bool b) ? b : O(key, fallback ? 1 : 0) != 0;
        string R(string name, string fallback) => m.RenderInfos?.FirstOrDefault(r => r.Name == name) is { } r
            ? r.Type == Res.RenderInfoType.String ? r.GetValueStrings().FirstOrDefault() ?? fallback
            : r.Type == Res.RenderInfoType.Int32 ? r.GetValueInt32s().FirstOrDefault().ToString(CultureInfo.InvariantCulture)
            : r.GetValueSingles().FirstOrDefault().ToString(CultureInfo.InvariantCulture) : fallback;
        bool bottomFoam = m.Name is "Mt_WaterFallBottom_C" or "Mt_WaterFall_M_C" && O("o_texcoord0_srt",-1)<0 &&
            m.TextureRefs.Any(n=>n=="CmnWaterFall_B_Alb");
        bool warpAura = options.GetValueOrDefault("o_expression_pre_normal") == "1414340964" &&
            R("gsys_pass","") == "seal";
        bool foamProxy = bottomFoam || m.Name.StartsWith("Mt_WaterFall_Middle",StringComparison.Ordinal) &&
            O("o_texcoord0_srt",-1)<0 && m.TextureRefs.Any(n=>n.StartsWith("CmnWaterFall_",StringComparison.Ordinal));
        if (foamProxy) options["o_texcoord0_srt"]="0";
        var result = new TotkPreviewMaterial
        {
            Native = shader.ShaderArchiveName?.StartsWith("material", StringComparison.OrdinalIgnoreCase) == true,
            IsSeal = R("gsys_pass", "") == "seal",
            IsTranslucent = foamProxy || warpAura || R("gsys_render_state_mode", "opaque") is "translucent" or "custom",
            DepthWrite = !warpAura && !foamProxy && R("gsys_depth_test_write", "true") is "true" or "1",
            DisplayFace = R("gsys_render_state_display_face", "both"),
            Priority = int.TryParse(R("gsys_priority", "0"), out var priority) ? priority : 0
        };
        mesh.Material.Totk = result;
        // TXTG color assets can carry UNORM storage tags. Preserve the preview's
        // color interpretation while leaving normal maps and scalar masks linear.
        void Color(int slot) { if (slot is >= 0 and < 8) result.ColorTextures[slot] = true; }
        int albedoOutput = O("o_albedo_color", 0);
        Color(albedoOutput);
        if (B("o_enable_emission", false)) Color(O("o_emission_color", 0));
        if (albedoOutput is >= 200 and < 300) Color(0);
        if (options.GetValueOrDefault("o_expression_post_normal") == "3965060848") { Color(0); Color(6); Color(7); }
        foreach (var (key, text) in options)
        {
            string value = text.Trim().Trim('(', ')');
            if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n)) result.Options[key] = n;
            else if (bool.TryParse(value, out bool b)) result.Options[key] = b ? 1 : 0;
        }
        result.Options["gsys_alpha_test_enable"] = R("gsys_alpha_test_enable", "false") is "true" or "1" ? 1 : 0;
        int alphaFunc = Array.IndexOf(new[] { "never", "less", "equal", "lequal", "greater", "notequal", "gequal", "always" }, R("gsys_alpha_test_func", "gequal"));
        result.Options["gsys_alpha_test_func"] = alphaFunc < 0 ? 6 : alphaFunc;
        foreach (var p in m.ShaderParams)
        {
            var bytes = Parameter(m, p.Name);
            string type = p.Type.ToString();
            float[] values;
            if (type.Contains("TexSrt", StringComparison.Ordinal) && bytes.Length >= 24)
                values = BotwPreviewMaterial.TextureMatrix(BinaryPrimitives.ReadUInt32LittleEndian(bytes),
                    BinaryPrimitives.ReadSingleLittleEndian(bytes[4..]), BinaryPrimitives.ReadSingleLittleEndian(bytes[8..]),
                    BinaryPrimitives.ReadSingleLittleEndian(bytes[12..]), BinaryPrimitives.ReadSingleLittleEndian(bytes[16..]), BinaryPrimitives.ReadSingleLittleEndian(bytes[20..]));
            else if (type.StartsWith("Float", StringComparison.Ordinal))
            {
                values = new float[bytes.Length / 4];
                for (int j = 0; j < values.Length; j++) values[j] = BinaryPrimitives.ReadSingleLittleEndian(bytes[(j * 4)..]);
            }
            else continue;
            if (values.All(float.IsFinite)) result.Parameters[p.Name] = values;
        }
        if (!result.Parameters.ContainsKey("gsys_alpha_test_ref_value") && float.TryParse(R("gsys_alpha_test_value", ".5"), NumberStyles.Float, CultureInfo.InvariantCulture, out float nativeAlpha))
            result.Parameters["gsys_alpha_test_ref_value"] = [nativeAlpha];
        void I(string key, int value) => result.Integers["totk" + key] = value;
        var (semantic, assigned) = SamplerSlots(m);
        int slots = Math.Min(8, assigned.Length > 0 ? assigned.Length : m.TextureRefs.Count);
        string Assigned(int slot) => slot >= 0 && slot < assigned.Length ? assigned[slot] : "";
        int Find(params string[] names) => Enumerable.Range(0, slots).FirstOrDefault(i => names.Contains(i < semantic.Length ? semantic[i] : m.SamplerDict.GetKey(i), StringComparer.OrdinalIgnoreCase) && result.Textures[i] != null, -1);
        int Resolve(string key, int fallback) { int n = O(key, fallback); return n is >= 0 and <= 7 ? n : n == 300 ? -1 : fallback; }
        for (int uv = 0; uv < 4; uv++)
        {
            int i = Enumerable.Range(0, shader.AttribAssigns?.Count ?? 0).FirstOrDefault(i => shader.AttribAssignDict.GetKey(i) == $"_u{uv}", -1);
            if (i >= 0) result.UvSets[uv] = shader.AttribAssigns![i];
        }
        for (int slot = 0; slot < 8; slot++)
        {
            int physical = assigned.Length > 0 ? Enumerable.Range(0, m.SamplerDict.Count).FirstOrDefault(i => m.SamplerDict.GetKey(i) == Assigned(slot), -1) : slot;
            if (slot < slots && physical >= 0 && physical < m.TextureRefs.Count)
            {
                var replacement = overrides?.GetValueOrDefault((m.Name, m.SamplerDict.GetKey(physical)));
                string textureName = m.TextureRefs[physical];
                int slice = SurfaceIndex(m, textureName is "MaterialAlb" or "MaterialCmb" ? slot : 0);
                result.Textures[slot] = replacement != null ? textures.GetValueOrDefault(replacement)
                    : textures.GetValueOrDefault(TexToGoTexture.Key(textureName, slice));
                if (physical < m.Samplers.Count)
                {
                    var sampler = m.Samplers[physical];
                    static int Wrap(string value) => value is "Wrap" or "Repeat" ? 0 : value.Contains("Mirror") && !value.Contains("Clamp") ? 1 : 2;
                    result.Samplers[slot] = new(Wrap(sampler.WrapModeU.ToString()), Wrap(sampler.WrapModeV.ToString()),
                        sampler.ShrinkXY == Res.Sampler.ShrinkFilterModes.Linear, sampler.ExpandXY == Res.Sampler.ExpandFilterModes.Linear,
                        (int)sampler.Mipmap, sampler.MinLOD, sampler.MaxLOD);
                }
            }
            I($"TextureEnabled{slot}", result.Textures[slot] == null ? 0 : 1);
            // Match Toolbox's RGB preview decode, including UNORM color assets.
            // Only color-output sampling applies this; normal/scalar inputs stay raw.
            I($"TextureSrgb{slot}", result.Textures[slot] is { IsSingleChannel: false } ? 1 : 0);
            I($"TextureLuminance{slot}", result.Textures[slot]?.UseRedAsLuminance == true ? 1 : 0);
            int texcoord = Coordinate(O($"o_texture{slot}_texcoord", 0));
            I($"TextureMapping{slot}", O($"o_texcoord{texcoord}_mapping", 0));
            var srt = new Vector4(1, 1, 0, 0); float rotation = 0;
            int srtIndex = O($"o_texcoord{texcoord}_srt", -1);
            var data = Parameter(m, $"p_tex_srt{srtIndex}");
            if (data.IsEmpty) data = Parameter(m, $"tex_srt{srtIndex}");
            if (data.IsEmpty) data = Parameter(m, $"texsrt{srtIndex}");
            if (data.IsEmpty && srtIndex == 0) data = Parameter(m, "p_tex_srt");
            if (data.IsEmpty && srtIndex == 0) data = Parameter(m, "tex_srt");
            if (data.IsEmpty && srtIndex == 0) data = Parameter(m, "texsrt");
            if (srtIndex >= 0 && data.Length >= 24)
            {
                srt = new(BinaryPrimitives.ReadSingleLittleEndian(data[4..]), BinaryPrimitives.ReadSingleLittleEndian(data[8..]),
                    BinaryPrimitives.ReadSingleLittleEndian(data[16..]), BinaryPrimitives.ReadSingleLittleEndian(data[20..]));
                rotation = BinaryPrimitives.ReadSingleLittleEndian(data[12..]);
                if (result.Native)
                {
                    uint mode=BinaryPrimitives.ReadUInt32LittleEndian(data);
                    var matrix=BotwPreviewMaterial.TextureMatrix(mode,srt.X,srt.Y,rotation,srt.Z,srt.W);
                    srt.Z=matrix[4]; srt.W=matrix[5]; if(mode==2) rotation=-rotation;
                }
                else if (BinaryPrimitives.ReadUInt32LittleEndian(data) == (uint)Res.TexSrtMode.Mode3dsMax)
                {
                    float c = MathF.Cos(rotation), s = MathF.Sin(rotation);
                    srt.Z += .5f - .5f * (c * srt.X + s * srt.Y);
                    srt.W += .5f - .5f * (-s * srt.X + c * srt.Y);
                }
            }
            result.Vectors[$"totkTextureSrt{slot}"] = srt;
            result.Vectors[$"totkTextureChannels{slot}"] = new(0, 1, 2, 3); // Decoded channels already remapped.
            result.Scalars[$"totkTextureRotation{slot}"] = rotation;
        }
        I("TextureCount", slots);
        var preNormal = options.GetValueOrDefault("o_expression_pre_normal");
        // EdgeOut has two moving ribbon layers and a separate breakup mask.
        // The similarly named Water_Fall is a flat, painted patch of turbulence.
        bool edgeOut = result.Textures[0]?.Name == "CmnWaterFall_B_Alb" &&
            result.Textures[6]?.Name == "CmnWaterFallEdgeOut_A_Gn3";
        I("SkyCascade", preNormal switch
        {
            "1380724649" when edgeOut => 1,
            "2978535108" when result.Textures[0]?.Name == "TerraWater01_Alb" &&
                result.Textures[2]?.Name == "CmnWaterFall_A_Height_Ind" => 2,
            "3112706781" when edgeOut => 3, // connects to a pool
            "2418741310" when edgeOut => 4, // fades out in midair
            "2978535108" when result.Textures[0]?.Name == "CmnWaterFall_A_Height_Ind" &&
                result.Textures[1]?.Name is "CmnWaterFall_A_Alb" or "CmnWaterFall_B_Alb" => 5,
            "1413117384" when result.Textures[0]?.Name == "CmnWaterFall_B_Alb" &&
                result.Textures[1] == result.Textures[0] => 6, // narrow spouts
            _ => 0
        });
        I("Whirlpool", preNormal == "4039409768" && result.Textures[0]?.Name == "CmnTex_IceWater01_Nrm" &&
            result.Textures[2] != null ? 1 : 0);
        I("CascadeLayers", preNormal == "2978535108" && result.Textures[1]?.Name == "CmnWaterFall_B_Alb" &&
            result.Textures[2]?.Name == "CmnWaterFall_B_Alb" ? 1 : 0);
        I("PoolWaves", preNormal == "4030931869" && result.Textures[1]?.Name is "DungeonWater01_Nrm" or "TerraWater01_Nrm"
            && result.Textures[1] == result.Textures[2] ? 1 : 0);
        bool iceSheen = options.GetValueOrDefault("o_expression_post_normal") == "1195533399" &&
            result.Textures[3]?.Name is "Ice_ZoraCliff_A_Alb" or "Ice_ZoraCliff_B_Alb" &&
            result.Textures[4]?.Name is "Ice_ZoraCliff_A_Fx" or "Ice_ZoraCliff_B_Fx";
        I("IceSheen", iceSheen ? 1 : 0);
        I("FoamProxy",foamProxy?1:0);
        I("ImpactFoam", preNormal == "4118382820" && O("o_transparency_color",0) == 300 &&
            result.Textures[0]?.Name == "CmnWaterFall_A_Alb" && result.Textures[1] == result.Textures[0] ? 1 : 0);
        I("SplashCoverage", options.GetValueOrDefault("o_expression_pre_normal") == "1306152247" ? 1 : 0);
        I("CoplanarSeal", result.IsSeal && (warpAura || options.GetValueOrDefault("o_expression_post_normal") == "1195533399") ? 1 : 0);
        I("WarpAura",warpAura?1:0);
        I("BfresSrt", result.Native ? 1 : 0);
        I("VertexCoverage", result.Options.GetValueOrDefault("o_transparency_color")==300 ? 1 : 0);
        I("WaterPreview", result.Native && O("o_material_behave",0)==103 &&
            result.Textures.Any(t=>t?.Name.Contains("Water",StringComparison.OrdinalIgnoreCase)==true) ? 1 : 0);
        int albedo = Find("_a0", "Albedo0", "_albedo0"), normal = Find("_n0", "Normal0", "_normal0"), spec = Find("_s0", "_sp0", "Specular0"), ao = Find("_a1", "_ao0", "_b0", "Bake0");
        // For unevaluated material graphs, a sampler named _a0 is not necessarily
        // a color input: the relief uses it for normals and puts albedo in slot 2.
        bool IsAlbedo(int i) => result.Textures[i]?.Name is {} name &&
            (name.EndsWith("_Alb",StringComparison.OrdinalIgnoreCase) || name.Equals("MaterialAlb",StringComparison.OrdinalIgnoreCase));
        // Sky masonry uses an unnamed stone texture in slot 0. The named
        // wrinkle or sand in slot 2 is painted onto it, not the entire surface.
        // Some island bases insert a bake sampler between coat color and normal.
        int skyCoatNormal = result.Textures[3]?.Name == "CmnTex_BakeDefault" ? 4 : 3;
        bool skyStone = (albedoOutput == 203 && preNormal == "1967916222" ||
            albedoOutput == 204 && preNormal == "3371448914") && slots > skyCoatNormal &&
            result.Textures[0] is { IsSingleChannel:false } && result.Textures[1]?.Name.StartsWith("Rock_SkyBase") == true &&
            IsAlbedo(2) && result.Textures[skyCoatNormal] is { IsSingleChannel:false, Width: > 1 };
        // The second masonry pair is aliased in the normal/emission inputs.
        // On Mineru pillars even the *first* pair has hashed TXTG names.
        bool pairedStone = albedoOutput == 204 && preNormal is "3235105179" or "2140560538" or "2198177499" &&
            result.Textures[0] is { IsSingleChannel:false } && result.Textures[1] is { IsSingleChannel:false } &&
            result.Textures[2] is { IsSingleChannel:false } coatMap && result.Textures[3] is { IsSingleChannel:false } &&
            result.Textures[2] == result.Textures[5] && result.Textures[3] == result.Textures[6] &&
            (coatMap.Name is "CmnTex_Rock_ZonauWallMediumWhite_D_Alb" or "Rock_SkyZonau_DirtyRock_B_Alb" or
                "CmnTex_00abbfbdfa798c4f887039bcfe9b6835" or
                "Rock_ZenGarden_A_02_Alb" || m.Name.Contains("RaumiLabo",StringComparison.Ordinal));
        if (skyStone || pairedStone) albedo = 0;
        else if(albedoOutput is >=200 and <300 && O("o_material_behave",0)!=104 && (albedo<0 || !IsAlbedo(albedo)))
            albedo=Enumerable.Range(0,slots).FirstOrDefault(IsAlbedo,albedo);
        int behavior = O("o_material_behave", 0); I("MaterialBehavior", behavior);
        // The body and nose are palette masks, while the elder and the leaf
        // masks supply painted RGB. The black eye backing is a separate mesh.
        bool korokSkin = preNormal == "130510093" && albedoOutput == 200 &&
            m.Name is "Mt_Korogu_Body" or "Mt_Korogu_Nose";
        string baseName = result.Textures[0]?.Name ?? "";
        bool korokLeaf = baseName.StartsWith("UMii_Korogu_Face_", StringComparison.Ordinal) ||
            baseName is "Npc_Korogu_Elder_Face_Alb" or "Npc_Korogu_Minister_Mask_Alb";
        bool paintedBody = baseName is "Npc_Korogu_Elder_Body_Alb" or "Npc_Korogu_Minister_Body_Alb";
        bool maskBacking = albedoOutput == 104 && (m.Name == "Mt_Korogu_Face_Shadow" ||
            m.Name == "Mt_Face_Shadow" && mesh.Name.StartsWith("Ichou_Shadow", StringComparison.Ordinal));
        I("Korok", korokSkin ? 1 : korokLeaf ? 2 : paintedBody ? 3 : maskBacking ? 4 : 0);
        I("DekuTree", result.Textures.Any(t => t?.Name.StartsWith("Tree_Deku", StringComparison.Ordinal) == true) ? 1 : 0);
        // The spires sample the scene behind glass. The inner keep uses a
        // separate opaque, backlit variant of the same window texture.
        bool royalPane = albedo >= 0 && result.Textures[albedo]?.Name == "CmnTex_Glass_HyruleCastleInsideRoyalWindow_A_Alb";
        int glass = !royalPane ? 0 :
            behavior == 102 && result.IsTranslucent && options.GetValueOrDefault("o_expression_post_normal") == "3823933775" ? 1 :
            preNormal == "3563522389" && albedoOutput == 204 ? 2 : 0;
        I("RoyalGlass", glass);
        var postNormal = options.GetValueOrDefault("o_expression_post_normal");
        bool soul = postNormal == "2216362122" && result.Textures[3]?.Name == "Npc_Ganondorf_Mummy_Battle_Soul_Gn4" &&
            result.Textures[4]?.Name == "CmnTex_Npc_Soul_Lut_Gn3" && result.Textures[5]?.Name == "CmnTex_Npc_Soul_Ganondorf_Fx";
        bool darkStone = postNormal == "877563212" && baseName == "CmnTex_SecretStone_Darkness_Alb" &&
            result.Textures[5]?.Name == "CmnTex_SecretStone_Darkness_Nrm" && result.Textures[7]?.Name == "CmnTex_SecretStone_Darkness_Gn4";
        I("Soul", soul ? 1 : darkStone ? 2 : 0);
        bool lightroot = result.Textures[0]?.Name is "MinusObj_CheckPointBark_B_01_Alb" or "MinusObj_CheckPointRoots_A_02_Alb";
        bool rootGlow = preNormal == "2590774592" && result.Textures[0]?.Name is
            "Etc_CheckPointEmm_A_01_Emm" or "Etc_CheckPointEmm_A_02_Emm" or "FldObj_MinusFieldCheckPointEmissiveDevicePattern_A_01_Emm";
        bool rootCore = result.Textures[4]?.Name == "MinusObj_CheckPointRoots_A_90_Alb" &&
            result.Textures[5]?.Name == "MinusObj_CheckPointRoots_A_90_Emm";
        I("Lightroot", lightroot ? 1 : rootGlow ? 2 : rootCore ? 3 : 0);
        // Only match authored bindings. Ordinary actors may have dormant
        // miasma parameters or the same sampler layout without the effect.
        string? firstMap = result.Textures[0]?.Name;
        // The Zonai light graph combines an emission strip with a separate
        // stencil. Slot 4 is sometimes the stencil, sometimes the strip again.
        int spirit = preNormal == "3832456047" ? result.Textures[2]?.Name switch
        {
            "Etc_Zonau_Mark_B_Emm" => 1,
            "Rock_LightMineruGolemStorage_A_01_Emm" or "Rock_ZonauContainerBox_A_Emm" or
                "DgnObj_Zonau_RuinStatueOwl_A_Emm" or "SkyObj_ZonauRelief_A_01_Emm" => 2,
            _ when result.Textures[3]?.Name == "Rock_Zonau_ChallengeDoor_Bar_B_Msk" => 3,
            _ => 0
        } : firstMap switch
        {
            "Metal_DgnObj_Zonau_Rope_A_Alb" when result.Textures[3]?.Name == "Metal_DgnObj_Zonau_Rope_A_Emm" => 4,
            "Glass_ZonauContainer_A_Alb" when postNormal == "2317331897" => 5,
            "Glass_ZonauContainer_A_Alb" when postNormal == "3823933775" => 6,
            "Npc_RaumiGolem_Sage_Glow_Alb" when preNormal == "3972419673" => 7,
            "Npc_RaumiGolem_Sage_Glow_Alb" => 8,
            "ZonauString_Emm" when postNormal == "728898322" => 9,
            "CmnTex_SecretStone_Spirit_Alb" when postNormal == "1119946930" => 10,
            "CmnTex_SecretStone_Spirit_Alb" when postNormal == "1322712515" &&
                result.Textures[6]?.Name == "CmnTex_SecretStone_Spirit_Gn4" => 16,
            "Npc_RaumiGolem_Sage_GlowB_Alb" when postNormal == "2842044773" => 11,
            "Enemy_DungeonBoss_Zonau_Glow_Alb" => 12,
            _ when result.Textures[2]?.Name == "Enemy_DungeonBoss_Zonau_Miasma_Gn3" => 13,
            _ when result.Textures[3]?.Name == "Npc_ZonauGolem_Servant_A_Switch_A_Emm" => 14,
            "Mt_MinusObj_RaumiLabo_J_Alb" when preNormal == "2509683496" => 15,
            "CmnTex_SecretStone_Time_Alb" when result.Textures[7]?.Name == "CmnTex_SecretStone_Time_Gn4" => 17,
            "Npc_ZonauGolem_Servant_A_Body_Alb" when result.Textures[3]?.Name == "Npc_ZonauGolem_Servant_A_Body_Emc" => 18,
            "Npc_ZonauGolem_Servant_A_Body_Alb" when m.Name == "Mt_ZonauGolem_Sarvant_A_Eye" => 19,
            _ => 0
        };
        I("SpiritSurface",spirit);
        // Lava's albedo is a vertical temperature ramp. Slot 2 is scalar
        // distortion, not a surface normal. Hard lava is a separate rock graph.
        int lava = firstMap == "CmnTex_Lava_Alb" && result.Textures[1]?.Name == "CmnTex_Lava_Nrm" &&
            result.Textures[2]?.Name == "CmnTex_Lava_Ind" && result.Textures[3]?.Name == "CmnTex_Lava_Emm"
            ? preNormal switch { "3188488868" or "1050404512" => 1, "1172619250" => 2, "3431668508" => 3, _ => 0 } : 0;
        I("Lava",lava);
        I("LavaTracks",0);
        int gloom = firstMap switch
        {
            "CmnTex_Tree_Ganon_A_Alb" when result.Textures[5]?.Name == "CmnTex_Tree_Ganon_A_Emm" &&
                result.Textures[6]?.Name == "CmnTex_Tree_Ganon_A_EmmMsk" => 1,
            "CmnTex_Tree_GanonSealShadow_A_Alb" when result.Textures[6]?.Name == "CmnTex_Tree_GanonSealShadow_A_Emm" => 2,
            "CmnTex_Tree_GanonEye_A_Alb" => 3,
            _ => 0
        };
        int zonaite = firstMap == "Rock_MineralGreen_A_Alb" && result.Textures[1]?.Name == "Rock_MineralGreen_A_Mtl" ? 1 :
            result.Textures[5]?.Name is "Rock_MineralGreen_B_Emc" or "CmnTex_Map_CaveBreak_Zonanium_Emc" ? 2 : 0;
        int luminousPlant = result.Textures[3]?.Name switch
        {
            "Plant_ChemicalPlantConfusion_A_Emm" => 1,
            "Plant_ChemicalPlantSmoke_B_Emm" => 2,
            string map when map.StartsWith("Plant_LightBall", StringComparison.Ordinal) && map.EndsWith("_Emc", StringComparison.Ordinal) => 3,
            _ when firstMap is "Plant_LightGrass_A_Alb" or "Plant_LightGrass_B_Alb" or "Plant_LightGrass_C_Alb" => 4,
            _ when firstMap is "Plant_MinusWeed_A_Alb" or "Plant_MinusWeed_G_Alb" or "Plant_MinusWeed_H_Alb" or
                "MinusObj_Plant_Weed_C_Alb" or "Mt_Plant_Underground_A_Alb" or "Mt_Plant_Underground_B_Alb" => 5,
            _ => 0
        };
        I("Gloom",gloom);
        I("Zonaite",zonaite);
        I("Luminous",luminousPlant);
        // Select the underground response by the surface, not by the actor:
        // a single base can contain cloth, timber, hardware and stone.
        int structure = firstMap switch
        {
            _ when result.Textures[2]?.Name is "Npc_RaumiGolem_Sage_Metal_Nrm" or
                "Enemy_DungeonBoss_Zonau_Metal_Nrm" => 11,
            "Npc_RaumiGolem_Sage_Green_Alb" or "Npc_RaumiGolem_Sage_Rock_Alb" or
                "Enemy_DungeonBoss_Zonau_Green_Alb" or "Enemy_DungeonBoss_Zonau_Rock_Alb" => 10,
            _ when spirit == 4 || firstMap is "Metal_TempleOfTime_A_Alb" or "Rock_MineruGolemStorage_A_01_Alb" => 9,
            _ when spirit is 1 or 2 or 3 || baseName.StartsWith("Mt_MinusObj_RaumiLabo_",StringComparison.Ordinal) ||
                baseName.StartsWith("Rock_ZonauPartsGreen",StringComparison.Ordinal) ||
                m.Name.Contains("Firone_DragonHead_Wall",StringComparison.OrdinalIgnoreCase) ||
                m.Name.Contains("MineruGolemStorage",StringComparison.OrdinalIgnoreCase) ||
                m.Name.Contains("Rock_ZenGarden",StringComparison.Ordinal) ||
                m.Name.StartsWith("Mt_Rock_TempleOfTime",StringComparison.Ordinal) => 8,
            _ when result.Textures[1]?.Name == "Excavate_A_Nrm" && O("o_proctexcoord0_mapping",0) == 7 => 5,
            string tex when result.Textures[1]?.Name.EndsWith("_Mtl",StringComparison.Ordinal) == true &&
                (tex.StartsWith("Etc_FireDgn_",StringComparison.Ordinal) ||
                 tex.StartsWith("Metal_DgnFire",StringComparison.Ordinal) ||
                 tex.StartsWith("Builparts_DgnFire",StringComparison.Ordinal) ||
                 tex.StartsWith("Etc_DgnFire",StringComparison.Ordinal)) => 7,
            string tex when tex.StartsWith("Wall_DgnFire",StringComparison.Ordinal) ||
                tex.StartsWith("HardLava_",StringComparison.Ordinal) || tex == "CmnTex_HardLavaDark_A_Alb" ||
                tex.StartsWith("Builparts_DgnFire",StringComparison.Ordinal) => 6,
            "SkyObj_RopewayRail_B_Alb" or "Metal_TempleOfTime_ZonauRelief_A_Alb" or
                "Metal_TempleOfTime_Beam_A_Alb" => 2,
            "MinusObj_AssassinBase_Board_A_Alb" or "MinusObj_AssassinBase_Board_B_Alb" => 3,
            "MinusObj_AssassinBase_Cloth_A_Alb" or "Cloth_SecretBaseCloth_F_Alb" or
                "Cloth_SecretBaseCloth_C_Alb" or "Etc_SecretBaseSail_A_Alb" => 4,
            _ when pairedStone || m.Name.Contains("RaumiLabo",StringComparison.Ordinal) ||
                m.Name.Contains("MineruLabo",StringComparison.Ordinal) ||
                m.Name.StartsWith("Mt_Rock_HugeMaze",StringComparison.Ordinal) ||
                m.Name.StartsWith("Mt_Rock_Zonau",StringComparison.Ordinal) ||
                m.Name.StartsWith("Mt_Rock_SkyZonau",StringComparison.Ordinal) ||
                m.Name.StartsWith("Mt_Wall_Zonau",StringComparison.Ordinal) ||
                firstMap is "CmnTex_Rock_ZonauWallMediumWhite_D_Alb" or "Rock_StoneLantern_B_Alb" => 1,
            _ => 0
        };
        I("DepthsStructure",structure);
        I("AlbedoSource", lightroot ? 0 : Resolve("o_albedo_color", albedo)); I("AlbedoOutput", O("o_albedo_color", albedo));
        int layer = Find("_s1"); I("LayeredAlbedoSource", behavior == 101 && Assigned(layer) == "_gn2" ? layer : -1);
        bool cliff = albedoOutput == 204 && preNormal is "2140560538" or "2198177499" or "3235105179" or "3737162693";
        I("PaintedSurface", preNormal == "1358049992" && albedoOutput == 200 ? 1 :
            preNormal == "3737162693" && cliff ? 2 : 0);
        bool forestMoss = preNormal is "1170332424" or "3235105179" && albedoOutput is 203 or 204 &&
            result.Textures[2]?.Name == "CmnTex_Plant_Moss_A_Alb" && Assigned(3) == "_n1";
        // The secondary normal can have a hashed name. Match the sampler pair
        // and graph instead. Vertex alpha is growth, not surface opacity.
        bool weathered = preNormal == "1170332424" && albedoOutput == 203 && albedo == 0 &&
            Assigned(2) == "_a1" && Assigned(3) == "_n1" && result.Textures[3] != null &&
            result.Textures[2]?.Name is "CmnTex_Plant_MossWithered_A_Alb" or "CmnTex_Plant_HyruleCastleWall_A_Alb";
        bool moss = albedoOutput == 203 && preNormal == "979762772";
        // The baked sky variants put a white lightmap ahead of the actual
        // material. Keep the physical indices, including the shifted leaf maps.
        int skyBase = baseName == "CmnTex_BakeDefault" ? 1 : 0;
        string skyMap = result.Textures[skyBase]?.Name ?? "";
        bool skyCanopy = behavior == 105 && skyMap.StartsWith("Plant_TreeSkyBroadleaf_", StringComparison.Ordinal)
            && result.Textures[skyBase + 3] != null && postNormal == "2492004252";
        bool skyIvy = behavior == 105 && skyMap == "CmnTex_Plant_SkyIvy_A_Alb";
        bool skyMarble = !result.IsTranslucent && (skyMap.StartsWith("Rock_SkyTempleOfTime", StringComparison.Ordinal)
            || skyMap.StartsWith("Rock_TempleOfTime", StringComparison.Ordinal)
            || result.Textures[2]?.Name == "Rock_TempleOfTime_Pattern_A_Nrm");
        bool skyMoss = !result.IsTranslucent && !result.IsSeal && albedo == 0 && albedoOutput is 203 or 204 &&
            result.Textures[2]?.Name is "CmnTex_Plant_SkyMoss_A_Alb" or "CmnTex_Plant_SkyMoss_B_Alb" &&
            result.Textures[3] is { IsSingleChannel: false, Width: > 1 } && result.Textures[3]?.Name != "CmnTex_BakeDefault";
        // 1: carved stone, 2: painted moss, 3: reverse paint on walls,
        // 4: broadleaf, 5: ivy, 6: island walls. Gates retain their metal pass.
        int skyFinish = skyStone ? 6 : skyCanopy ? 4 : skyIvy ? 5 : skyMoss ? (moss || cliff ? 3 : 2) :
            skyMarble && behavior == 0 ? 1 : 0;
        I("SkyFinish",skyFinish);
        if (skyMoss || skyCanopy || skyIvy || skyStone) I("VertexCoverage",0);
        // The palisade uses vertex alpha for weathering on UV1. Its _a1
        // and _n1 inputs are also aliased as AO and glow by the generic layout.
        bool stainedBoards = moss && !result.IsTranslucent && !result.IsSeal && albedo == 0 &&
            Assigned(2) == "_a1" && Assigned(3) == "_n1" && result.Textures[3] != null &&
            result.Textures[2]?.Name == "CmnTex_Wall_BaseCampLeaking_A_Alb";
        bool templeStone = !result.IsTranslucent && result.Textures[0]?.Name.StartsWith("Rock_LargeDungeonWater_",StringComparison.Ordinal) == true;
        // Wind ship: the grate's repeated cutout and its UV1 glyphs are
        // different textures. Ice graphs reuse the emission slot for rock or normals.
        // totkWindSurface: 1 masonry, 2 snow decal, 3 powder, 4 hanging sail,
        // 5 platform cloth, 6 grate, 7 glyph, 8 icicle, 9 thin ice, 10 glacier.
        int windSurface = baseName switch
        {
            "DgnObj_Small_Net_A_Alb" when preNormal == "3280192710" &&
                result.Textures[4]?.Name == "Etc_LargeDungeonWind_A_02_Emm" => 6,
            _ when result.Textures[3]?.Name is "DgnObj_LargeDungeonWind_Relief_A_01_Emm" or
                "Rock_LargeDungeonWind_Fan_A_01_Emm" || preNormal == "383186438" &&
                result.Textures[1]?.Name == "DgnObj_LargeDungeonWind_EmissionsBase_S_02_Nrm" => 7,
            _ when preNormal == "3543711367" && result.Textures[1]?.Name == "IcemakerEffect_Fx" => 8,
            "IceThin_Alb" when postNormal == "1073614048" && result.Textures[4] != null => 9,
            "IceWallHuge_Alb" when postNormal == "4101675799" &&
                result.Textures[1]?.Name is "Ice_RitoCliff_A_Emm" or "IceWallHuge_Emm" => 10,
            "CmnTex_Decal_Snow_B_Alb" when preNormal == "1234446838" && result.IsTranslucent => 2,
            "Cloth_JumpBoard_A_01_Alb" => 4,
            "Cloth_JumpBoard_A_02_Alb" => 5,
            "MaterialAlb" when m.Name == "Mt_Snow_SnowPowder_A" => 3,
            "Wood_Snow_VillageRitoHouse_E_Alb" when preNormal == "2183017036" && result.IsTranslucent => 2,
            _ when baseName.StartsWith("Rock_LargeDungeonWind_",StringComparison.Ordinal) ||
                baseName.StartsWith("Rock_Rito_Hatch_",StringComparison.Ordinal) ||
                baseName.StartsWith("Rock_JumpBoard_",StringComparison.Ordinal) => 1,
            _ => 0
        };
        I("WindSurface", windSurface);
        // Lightning Temple graphs. The red channel of a metal or distortion
        // map is not emitted colour; the mirror's reflecting face is separate
        // from the luminous rim, even on the movable devices.
        int desertSurface = baseName switch
        {
            "MaterialAlb" when m.Name.StartsWith("Mt_Sand_Sand", StringComparison.Ordinal) => 1,
            "Sand_SandPile_A_Alb" => 1,
            "Metal_LightMirror_A_Alb" or "Metal_LightMirror_B_Alb" => 2,
            "Mt_Rock_MirrorEmm_A_Alb" or "Rock_MirrorEmm_B_Alb" => 3,
            "DgnObj_Small_LightSourceEmm_A_Alb" or "DgnObj_Small_LightSourceEmm_B_Alb" => 4,
            "Rock_ZombieNest_A_Alb" or "Sand_ZombieNest_C_Alb" or "Sand_ZombieNest_B_Alb" => 5,
            "Rock_ElectricElevator_A_Alb" => 6,
            _ when m.Name.Contains("GerudoGold",StringComparison.Ordinal) => 7,
            _ when m.Name.Contains("Gerudo",StringComparison.Ordinal) &&
                (m.Name.Contains("Wall",StringComparison.Ordinal) || m.Name.Contains("Relief",StringComparison.Ordinal)) => 8,
            _ => 0
        };
        I("DesertSurface",desertSurface);
        bool brickBlend = desertSurface == 8 && preNormal is "1170332424" or "3235105179" &&
            result.Textures[2] != null && result.Textures[3] != null && Assigned(2) == "_a1";
        if (brickBlend)
        {
            I("AlbedoSource",0);
            I("AlbedoOutput",0);
        }
        if (desertSurface is 7 or 8 && !result.IsTranslucent && !result.IsSeal) I("VertexCoverage",0);
        bool windSnow = windSurface == 1 && moss && result.Textures[2]?.Name == "Wood_Snow_VillageRitoHouse_E_Alb";
        I("TempleStone", templeStone ? 1 : 0);
        if (stainedBoards || templeStone && moss) weathered = true;
        // On opaque stone the paint weight is not framebuffer opacity.
        if (moss && !result.IsTranslucent && !result.IsSeal)
            I("VertexCoverage", 0);
        bool stone = albedoOutput == 202 && options.GetValueOrDefault("o_expression_post_normal") is "2317331897" or "2801023353" or "4119594919";
        int cliffLayer = albedo == 0 && (cliff || moss || stone || skyStone || forestMoss || weathered) && (pairedStone || IsAlbedo(2)) ? 2 : -1;
        if (brickBlend || skyMoss) cliffLayer = 2;
        I("CliffLayer",cliffLayer);
        I("LayerMode", cliffLayer < 0 ? 0 : windSnow ? 7 : weathered ? 6 : forestMoss ? 5 : skyStone ? 4 : stone ? 3 : moss ? 2 : 1);
        int layerNormal = cliffLayer >= 0 && cliff ? Enumerable.Range(3, Math.Max(0,slots-3)).FirstOrDefault(i =>
            result.Textures[i]?.Name is {} tex && (tex.EndsWith("_Nrm") || tex == "MaterialCmb"), -1) : -1;
        if (weathered || forestMoss || (moss && cliffLayer >= 0 && result.Textures[2]?.Name == "CmnTex_Plant_DarkMoss_A_Alb" &&
            result.Textures[3] is { IsSingleChannel:false, Width:>1 })) layerNormal = 3;
        if (pairedStone || structure == 6 && cliffLayer == 2 && result.Textures[3] is { IsSingleChannel:false }
            && result.Textures[6] == result.Textures[3]) layerNormal = 3;
        if (brickBlend) I("LayerMode",8);
        if (skyStone) layerNormal = skyCoatNormal;
        if (skyMoss)
        {
            I("LayerMode",9);
            layerNormal = 3;
        }
        I("LayerNormal",brickBlend || windSnow && cliffLayer == 2 ? 3 : layerNormal);
        int eyeShadow = behavior == 104 ? Find("_e0") : -1;
        I("EyeShadowSource", eyeShadow); I("EyeGlintEnabled", 1);
        bool eyeMask = eyeShadow >= 0 && result.Textures[eyeShadow]?.IsSingleChannel == true;
        I("EyeShadowMono",eyeMask ? 1 : 0);
        if (eyeShadow >= 0 && result.Options.GetValueOrDefault("o_expression_pre_normal")==2207006048)
        {
            result.Options["pt_eye_shadow_slot"] = eyeShadow;
            result.Options["pt_eye_shadow_mono"] = eyeMask ? 1 : 0;
        }
        I("WaterPlanePreview", behavior==103 && result.Textures.Any(t=>t?.Name is "DungeonWater01_Nrm" or "TerraWater01_Nrm") && !result.Textures.Any(t=>t?.Name.EndsWith("_Alb",StringComparison.OrdinalIgnoreCase)==true) ? 1 : 0);
        int nrm = B("o_enable_normalmap", normal >= 0) ? Resolve("o_normal_color", normal) : -1;
        // The extra thickness input is a binding, not a numbered color texture.
        // Resolve bark and leaf normals by physical sampler, including hashed TXTG names.
        bool lumberjack = semantic.Contains("lumberjack_thickness");
        if (lumberjack && nrm >= 0 && Assigned(nrm) != "_n0")
            nrm = Enumerable.Range(0, slots).FirstOrDefault(i => Assigned(i) == "_n0" && result.Textures[i] != null, -1);
        if (cliffLayer >= 0 && result.Textures[1]?.Name is {} baseMap && (baseMap.EndsWith("_Nrm") || baseMap == "MaterialCmb"))
            nrm = 1;
        if (korokSkin && nrm >= 0 && result.Textures[nrm]?.IsSingleChannel == true) nrm = -1;
        if (darkStone) nrm = 5;
        if (pairedStone || lightroot && result.Textures[1] != null) nrm = 1;
        if (structure == 5 && result.Textures[1]?.Width == 1) nrm = -1;
        if (lava != 0 || structure == 6 && result.Textures[1] is { IsSingleChannel:false } rockNormal &&
            !rockNormal.Name.EndsWith("_Mtl",StringComparison.Ordinal)) nrm = 1;
        if (gloom != 0 || zonaite == 2) nrm = 1;
        if (zonaite == 1) nrm = 2;
        if (skyCanopy || skyMarble && nrm == skyBase && result.Textures[skyBase+1]?.Name.EndsWith("_Nrm", StringComparison.Ordinal) == true)
            nrm = skyBase + 1;
        I("NormalSource", nrm);
        I("LeafTransmission", behavior == 105 && Assigned(2) == "_z0" &&
            result.Textures[2]?.Name.EndsWith("_Trs", StringComparison.Ordinal) == true ? 1 : 0);
        // Only the terrain array packs height in blue. Ordinary normal maps do not.
        int heightLayers = 0;
        if (cliff && cliffLayer >= 0)
        {
            if (nrm >= 0 && result.Textures[nrm]?.Name == "MaterialCmb") heightLayers |= 1;
            if (layerNormal >= 0 && result.Textures[layerNormal]?.Name == "MaterialCmb") heightLayers |= 2;
        }
        I("CliffHeightLayers", heightLayers);
        // Sludge graphs bind scalar noise and packed flow maps to the nominal
        // emission sampler. Slot numbers vary between the falls, planes and seals.
        bool sludge = albedo >= 0 && result.Textures[albedo]?.Name is {} surface &&
            surface.StartsWith("Sludge", StringComparison.Ordinal) && surface.EndsWith("_Alb", StringComparison.Ordinal);
        int sludgeMask = sludge ? Enumerable.Range(0,slots).FirstOrDefault(i =>
            result.Textures[i]?.Name is "Sludge_Gn4" or "SludgeCover_Gn4" or "SludgePlane_Gn4", -1) : -1;
        I("Sludge",sludge ? 1 : 0);
        I("SludgeMask",sludgeMask);
        I("SludgeFlowNormal",sludge ? Enumerable.Range(0,slots).FirstOrDefault(i =>
            result.Textures[i]?.Name == "SludgeFall_A_Nrm", -1) : -1);
        I("SpecularSource", Resolve("o_specmask_scaler", spec)); I("SpecularOutput", O("o_specmask_scaler", spec));
        int metal = Resolve("o_metal_color", spec);
        I("MetalSource", metal); I("MetalOutput", O("o_metal_color", spec));
        I("MetalMap", behavior == 2 && metal >= 0 && result.Textures[metal]?.Name.EndsWith("_Mtl",StringComparison.Ordinal) == true ? 1 : 0);
        int aoSource = B("o_enable_ao", ao >= 0) ? Resolve("o_ao_color", ao) : -1;
        if (skyMoss && aoSource == 2) aoSource = -1;
        if ((stainedBoards || windSnow || brickBlend || templeStone && moss) && Assigned(aoSource) == "_a1") aoSource = -1;
        // The soul LUT is not AO. Only skin supplies a separate occlusion map.
        if (soul) aoSource = Array.FindIndex(result.Textures, t => t?.Name.EndsWith("_AO", StringComparison.Ordinal) == true);
        I("AoSource", aoSource); I("AoOutput", aoSource < 0 ? 300 : soul ? aoSource : O("o_ao_color", aoSource));
        // Lumberjack inserts a thickness sampler ahead of the numbered textures.
        // Its cutout output can therefore point at the repeated normal binding.
        int coverage = Resolve("o_transparency_color", albedo);
        if (skyCanopy || skyIvy)
        {
            coverage = skyCanopy ? skyBase + 3 : skyBase;
            I("TransparencyOutput", coverage);
        }
        else if (behavior == 105 && (lumberjack || Assigned(coverage) == "_n0"))
        {
            int foliageMask = Array.FindIndex(assigned, s => s == "_ms0");
            coverage = foliageMask >= 0 && foliageMask < slots && result.Textures[foliageMask] != null ? foliageMask : albedo;
            I("TransparencyOutput", coverage);
        }
        else I("TransparencyOutput", O("o_transparency_color", albedo));
        I("TransparencySource", coverage);
        I("MetalChannel", O("o_metal_channel", 20)); I("SpecularChannel", O("o_specular_channel", 10));
        I("AoChannel", O("o_ao_channel", 10)); I("TransparencyChannel", O("o_transparency_channel", 40));
        int hair = O("o_specular_hair", 300); I("HairSpecularOutput", hair);
        I("HairSpecularEnabled", behavior == 100 && hair != 300 ? 1 : 0); I("HairSpecularChannel", O("o_specular_hair_channel", 10));
        string alphaTest = R("gsys_alpha_test_enable", B("gsys_alpha_test_enable", false) ? "true" : "false");
        I("AlphaTestEnabled", alphaTest is "true" or "1" ? 1 : 0);
        I("AlphaTestFunc", R("gsys_alpha_test_func", "") switch { "gequal" => 0, "greater" => 1, "equal" => 2, "less" => 3, "lequal" => 4, "notequal" => 5, "never" => 6, "always" => 7, _ => O("gsys_alpha_test_func", 0) });
        I("ForceOpaqueOutput", !foamProxy && R("gsys_render_state_mode", "opaque") is "opaque" or "mask" ? 1 : 0);
        result.Scalars["gsys_alpha_test_ref_value"] = Float(m, "gsys_alpha_test_ref_value",
            float.TryParse(R("gsys_alpha_test_value", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var alphaReference) && float.IsFinite(alphaReference) ? alphaReference : .1f);
        int emission = B("o_enable_emission", false) ? Resolve("o_emission_color", Find("_e0", "Emission0", "_em0")) : -1;
        int expression = Find("_n1");
        if (O("o_emission_color", 0) >= 200 && emission >= 0 && expression >= 0 && Assigned(emission) == Assigned(expression) && O($"o_texture{expression}_texcoord", -1) >= 0) emission = expression;
        bool mask = Assigned(emission) == "_e0";
        if (sludge) { emission = -1; mask = false; }
        bool inlay = false;
        if (B("o_enable_emission",false) && (stone || (O("o_static_shape",0) != 0 &&
            albedo >= 0 && result.Textures[albedo]?.Name.Contains("Zora",StringComparison.Ordinal) == true)))
        {
            // _e0 may hold the distortion noise. Prefer the authored pattern
            // on the base UV set when the same mask has multiple bindings.
            int pattern = Enumerable.Range(0, slots).Where(i => result.Textures[i]?.Name is {} tex &&
                (tex.EndsWith("_Emc",StringComparison.Ordinal) || tex.EndsWith("_Emm",StringComparison.Ordinal)))
                .OrderBy(i => result.Integers[$"totkTextureMapping{i}"]).FirstOrDefault(-1);
            if (pattern >= 0 || stone)
            {
                emission = pattern;
                mask = pattern >= 0 && result.Textures[pattern]!.Name.EndsWith("_Emm",StringComparison.Ordinal);
                inlay = mask;
            }
        }
        I("InlayMask", inlay ? 1 : 0);
        // Light stones and luminous seed pods use value2; window glass uses value0.
        bool window = preNormal == "3832456047" && O("o_emission_color", -1) == 202;
        // Train lamps have hashed texture names. Both emission inputs share
        // one monochrome mask; the warm colour is in the material constant.
        bool trainLamp = window && m.Name.StartsWith("Mt_Rock_GoronLightStone",StringComparison.Ordinal) &&
            emission == 3 && result.Textures[3] is { IsSingleChannel:true } && result.Textures[2] == result.Textures[3];
        bool lantern = options.GetValueOrDefault("o_expression_post_normal") == "2360564047" && O("o_emission_color", -1) == 200;
        bool pod = preNormal == "2852348798" && O("o_emission_color", -1) == 204 && baseName == "Plant_LightBean_A_Alb";
        bool lamp = !inlay && (window || lantern || pod) && emission >= 0 && result.Textures[emission]?.Name is {} luminous &&
            (luminous.EndsWith("_Emm", StringComparison.Ordinal) || luminous.EndsWith("_Emc", StringComparison.Ordinal));
        // The flower graph's large value1/value2 thresholds are not emissive power.
        bool flower = behavior == 105 && preNormal == "3780856903" && O("o_emission_color", -1) == 205 && emission >= 0;
        lamp |= trainLamp;
        I("Lamp", flower ? 2 : lamp ? 1 : 0);
        if (lamp) mask = trainLamp || result.Textures[emission]!.Name.EndsWith("_Emm", StringComparison.Ordinal);
        // The poisoned skin graph computes output 211. Its red-only Gn4 tar
        // mask is an input to that graph, not a light emitted by the skin.
        if (result.Options.GetValueOrDefault("o_expression_pre_normal")==2764144838 && O("o_emission_color",-1)==211)
            emission=-1;
        // Warp-hole graph outputs combine packed control maps; none is an RGB emission texture.
        if (result.Options.GetValueOrDefault("o_expression_pre_normal") is 1844582410 or 1414340964 &&
            O("o_emission_color",-1) is >=200 and <300 && !mask) emission=-1;
        if (soul || darkStone || lightroot) { emission = -1; mask = false; }
        if (stainedBoards && Assigned(emission) == "_n1") emission = -1;
        // A switched-off stone lantern binds a normal in place of its light mask.
        int beacon = emission < 0 ? 0 : result.Textures[emission]?.Name switch
        {
            "Rock_Ornament_B_Emm" when postNormal == "3979020993" => 1,
            "Etc_SecretBaseLamp_A_Emm" when window => 2,
            "Etc_SheikerOutLighting_A_02_Emm" when window => 3,
            _ => 0
        };
        I("DepthsBeacon",trainLamp ? 2 : emission < 0 ? 0 :
            spirit == 2 && result.Textures[2]?.Name == "Rock_LightMineruGolemStorage_A_01_Emm" ? 5 :
            spirit == 5 ? 6 : spirit == 16 ? 7 : beacon);
        // Yiga banner markings sample the secondary UVs (texture 2), not
        // the repeated mask on the fabric's base UVs (texture 4).
        bool banner = structure == 4 && preNormal == "1565907555" && emission >= 0 &&
            result.Textures[2] != null && result.Textures[2] == result.Textures[emission];
        I("YigaMark",banner ? 1 : emission >= 0 && result.Textures[emission]?.Name == "Ect_SecretBaseAmulets_A_Emm" ? 2 : 0);
        if (windSurface == 6) emission = 4;
        if (windSurface is 8 or 9 or 10) emission = -1;
        if (desertSurface == 6 && result.Textures[2]?.Name == "DgnObj_Small_SwitchElectric_B_Emc") emission = 2;
        // KeyStone repeats the height field on two inputs; neither is the glyph mask.
        bool keyCrystal = postNormal == "3504875503" && baseName == "Rock_ZonauShrine_KeyStone_A_Alb" &&
            result.Textures[5]?.Name == "Rock_ZonauShrine_KeyStone_A_Emm";
        I("KeyCrystal",keyCrystal ? 1 : 0);
        if (keyCrystal) { emission = 5; mask = true; }
        I("EmissionSource", emission);
        I("EmissionEnabled", emission >= 0 || glass == 2 || soul || darkStone || spirit == 15 ? 1 : 0);
        I("EmissionIsMask", mask ? 1 : 0);
        int secondary = Enumerable.Range(0, slots).FirstOrDefault(i => Assigned(i) == "_e1" && result.Textures[i] != null, -1);
        I("SecondaryEmissionSource", !inlay && mask && O("o_emission_color", -1) is >= 200 and <= 207 &&
            !Parameter(m, "p_const_color1").IsEmpty && !assigned.Contains("_e2") && secondary != emission ? secondary : -1);
        result.Scalars["totkEmissionStrength"] = flower ? Float(m, "p_const_value4", 1) :
            lamp ? Float(m, window ? "p_const_value0" : "p_const_value2") :
            mask ? Float(m, "p_const_value1") : 0;
        for (int i = 0; i < 8; i++) result.Scalars[$"p_const_value{i}"] = Float(m, $"p_const_value{i}");
        for (int i = 0; i < 6; i++)
        {
            var bytes = Parameter(m, $"p_const_color{i}");
            result.Vectors[$"p_const_color{i}"] = bytes.Length >= 16 ? new(BinaryPrimitives.ReadSingleLittleEndian(bytes), BinaryPrimitives.ReadSingleLittleEndian(bytes[4..]), BinaryPrimitives.ReadSingleLittleEndian(bytes[8..]), BinaryPrimitives.ReadSingleLittleEndian(bytes[12..])) : Vector4.One;
        }
        mesh.Texture = albedo >= 0 ? result.Textures[albedo] : null;
        mesh.NormalTexture = nrm >= 0 ? result.Textures[nrm] : null;
        mesh.Material.UseAlbedo = mesh.Texture != null;
        mesh.Material.UseNormal = mesh.NormalTexture != null;
        mesh.Material.UseSpm = spec >= 0;
        mesh.Material.NormalUvSet = result.UvSets[Math.Clamp(nrm < 0 ? 0 : result.Integers[$"totkTextureMapping{nrm}"], 0, 3)];
    }
}
