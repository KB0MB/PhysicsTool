using System.Buffers.Binary;
using ResS = Syroot.NintenTools.NSW.Bfres;
using ResU = Syroot.NintenTools.Bfres;

namespace HKCLTool;

// Material clocks are independent of skeletal animation and each auto clip loops at its own length.
internal sealed class ToolboxAutoMaterialAnimation
{
    private enum Wrap { Clamp, Repeat, Mirror, RelativeRepeat }
    // The bundled Wii U reader retains the packed wrap bits but exposes no wrap properties.
    private static readonly System.Reflection.FieldInfo WiiCurveFlags = typeof(ResU.AnimCurve).GetField("_flags",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance) ?? throw new MissingFieldException("Wii U AnimCurve._flags");
    private sealed record MaterialCurve(ToolboxActorAnimation.Curve Keys, float Start, float End, Wrap Pre, Wrap Post, float Delta)
    {
        public float Sample(double frame)
        {
            // The final quantized key can differ from first + delta by a full
            // quantization step. Sample repeated ranges as [Start, End).
            if (frame >= Start && frame < End) return Keys.Sample(frame);
            var mode = frame < Start ? Pre : Post;
            double span = (double)End - Start;
            if (span <= 0 || mode == Wrap.Clamp) return Keys.Sample(frame < Start ? Start : End);
            double cycles = Math.Floor((frame - Start) / span);
            double phase = frame - Start - cycles * span;
            double local = mode == Wrap.Mirror && cycles % 2 != 0 ? End - phase : Start + phase;
            return Keys.Sample(local) + (mode == Wrap.RelativeRepeat ? (float)(cycles * Delta) : 0);
        }
    }
    private sealed record Channel(int Component, float Constant, MaterialCurve? Curve);
    private sealed record Track(double Length, bool Loop, Channel[] Channels, double? FixedFrame);
    private sealed record Parameter(string Material, string Name, bool TexSrt, float[] Base, List<Track> Tracks);
    private sealed record Binding(Parameter Parameter, Dictionary<string, float[]> Parameters, float[] Values,
        TotkPreviewMaterial? Preview, int[] SrtSlots);
    private readonly List<Parameter> _parameters = new();
    private readonly List<Binding> _bindings = new();
    private readonly List<(string Name, VisualModelMesh Mesh)> _meshes = new();
    private readonly ToolboxBfresDocument _document;
    private readonly string _modelName;
    internal bool HasTracks => _bindings.Any(b => b.Parameter.Tracks.Any(t => t.FixedFrame == null));
    internal static bool IsAutomatic(string name)
    {
        int index = name.IndexOf("_auto", StringComparison.OrdinalIgnoreCase);
        return index >= 0 && (index + 5 == name.Length || name[index + 5] == '_');
    }

    internal static bool MatchesModel(string animation, string model, IEnumerable<string> modelNames)
    {
        // Shared archives can contain several variants with identically named materials.
        string? owner = modelNames.Where(name => animation.StartsWith(name + "_", StringComparison.Ordinal))
            .OrderByDescending(name => name.Length).FirstOrDefault();
        return owner == null || owner == model;
    }

    internal ToolboxAutoMaterialAnimation(ToolboxBfresDocument document, string modelName, List<string>? warnings)
    {
        _document = document; _modelName = modelName;
        Read(document, modelName, warnings, document, null, null);
    }

    internal void ApplyState(ToolboxBfresDocument source, string clip, double frame, List<string> warnings)
    {
        Read(_document, _modelName, warnings, source, clip, frame);
        _bindings.Clear();
        foreach (var (name, mesh) in _meshes) BindParameters(name, mesh);
        Sample(0);
    }
    internal void AddAutomatic(ToolboxBfresDocument source, List<string> warnings)
    {
        Read(_document, _modelName, warnings, source, null, null);
        _bindings.Clear();
        foreach (var (name, mesh) in _meshes) BindParameters(name, mesh);
        Sample(0);
    }

    internal void PlayState(ToolboxBfresDocument source, string clip, List<string> warnings, bool mergedCopies = false,
        (string Target, string Source)? trackAlias = null)
    {
        Read(_document, _modelName, warnings, source, clip, null, mergedCopies, trackAlias);
        _bindings.Clear();
        foreach (var (name, mesh) in _meshes) BindParameters(name, mesh);
        Sample(0);
    }

    private void Read(ToolboxBfresDocument document, string modelName, List<string>? warnings,
        ToolboxBfresDocument animationSource, string? clip, double? fixedFrame, bool mergedCopies = false,
        (string Target, string Source)? trackAlias = null)
    {
        dynamic? model = document.Models.FirstOrDefault(m => (string)m.Name == modelName);
        if (model == null) return;
        var materials = ToolboxBfresDocument.Items((object)model.Materials).ToDictionary(m => (string)m.Name);
        if (!materials.Values.Any(m => (string?)m.ShaderAssign?.ShaderArchiveName == "uking_mat" ||
            ((string?)m.ShaderAssign?.ShaderArchiveName)?.StartsWith("material", StringComparison.OrdinalIgnoreCase) == true)) return;
        IEnumerable<object> animations = animationSource.Resource is ResS.ResFile nx ? nx.MaterialAnims.Cast<object>()
            : animationSource.Resource is ResU.ResFile wii ? wii.ShaderParamAnims.Values.Cast<object>().Concat(wii.TexSrtAnims.Values).Concat(wii.ColorAnims.Values) : [];
        foreach (dynamic animation in animations)
        {
            string animationName = animation.Name;
            if (clip == null ? !IsAutomatic(animationName) : animationName != clip && animationName != clip + "_fsp" && animationName != clip + "_fts" && animationName != clip + "_fcl") continue;
            if (clip == null && !MatchesModel(animationName, modelName, document.Models.Select(m => (string)m.Name))) continue;
            var tracks = ToolboxBfresDocument.Items(animationSource.IsSwitch ? (object)animation.MaterialAnimDataList : (object)animation.ShaderParamMatAnims);
            var byName = tracks.ToLookup(t => (string)t.Name, StringComparer.Ordinal);
            foreach (var (materialName, material) in materials)
            {
                string trackName = materialName;
                if (trackAlias is {} alias && trackName == alias.Target && !byName.Contains(trackName))
                    trackName = alias.Source;
                if (mergedCopies && !byName.Contains(trackName))
                {
                    int split = trackName.LastIndexOf("_DUP", StringComparison.Ordinal);
                    if (split > 0 && split + 4 < trackName.Length && trackName[(split + 4)..].All(char.IsAsciiDigit))
                        trackName = trackName[..split];
                }
                foreach (dynamic materialTrack in byName[trackName])
                foreach (dynamic info in ToolboxBfresDocument.Items((object)materialTrack.ParamAnimInfos))
                {
                    try
                    {
                        string name = info.Name;
                        dynamic? definition = ToolboxBfresDocument.Items((object)material.ShaderParams).FirstOrDefault(p => (string)p.Name == name);
                        if (definition == null) continue;
                        string type = definition.Type.ToString();
                        bool srt = type.Contains("TexSrt", StringComparison.Ordinal);
                        if (!srt && !type.StartsWith("Float", StringComparison.Ordinal)) continue;
                        int offset = (int)definition.DataOffset, size = (int)definition.DataSize;
                        byte[] bytes = material.ShaderParamData;
                        if (size < (srt ? 24 : 4) || offset < 0 || offset > bytes.Length - size) throw new InvalidDataException("Invalid parameter data");
                        var parameter = _parameters.FirstOrDefault(p => p.Material == materialName && p.Name == name);
                        if (parameter == null)
                        {
                            var values = new float[size / 4];
                            for (int i = 0; i < values.Length; i++)
                            {
                                var word = bytes.AsSpan(offset + i * 4, 4);
                                values[i] = srt && i == 0 ? document.IsSwitch ? BinaryPrimitives.ReadUInt32LittleEndian(word) : BinaryPrimitives.ReadUInt32BigEndian(word)
                                    : document.IsSwitch ? BinaryPrimitives.ReadSingleLittleEndian(word) : BinaryPrimitives.ReadSingleBigEndian(word);
                            }
                            parameter = new(materialName, name, srt, values, []); _parameters.Add(parameter);
                        }
                        var channels = new List<Channel>();
                        for (int i = 0; i < (int)info.ConstantCount; i++)
                        {
                            dynamic constant = materialTrack.Constants[(int)info.BeginConstant + i];
                            int component = checked((int)constant.AnimDataOffset) / 4;
                            if ((uint)component >= parameter.Base.Length) throw new InvalidDataException("Constant outside parameter");
                            channels.Add(new(component, srt && component == 0 ? (uint)constant.Value : (float)constant.Value, null));
                        }
                        for (int i = 0; i < (int)info.FloatCurveCount; i++)
                        {
                            dynamic curve = materialTrack.Curves[(int)info.BeginCurve + i];
                            uint target = curve.AnimDataOffset;
                            int component = checked((int)target) / 4;
                            var frames = (float[])curve.Frames; var keys = (float[,])curve.Keys;
                            string curveType = curve.CurveType.ToString();
                            int coefficients = curveType == "Cubic" ? 4 : curveType == "Linear" ? 2 : 1;
                            if (target % 4 != 0 || (uint)component >= parameter.Base.Length || frames.Length == 0 || keys.GetLength(0) < frames.Length || keys.GetLength(1) < coefficients)
                                throw new InvalidDataException("Invalid material curve");
                            if (curveType is not ("Cubic" or "Linear" or "StepFloat")) throw new InvalidDataException("Unsupported material curve " + curveType);
                            ushort flags = (object)curve is ResU.AnimCurve wiiCurve
                                ? (ushort)WiiCurveFlags.GetValue(wiiCurve)! : (ushort)curve.SourceFlags;
                            channels.Add(new(component, 0, new(new(target, frames, keys, (float)curve.Scale, (float)curve.Offset, curveType),
                                (float)curve.StartFrame, (float)curve.EndFrame, (Wrap)((flags >> 8) & 3), (Wrap)((flags >> 12) & 3), (float)curve.Delta)));
                        }
                        if (channels.Count > 0) parameter.Tracks.Add(new(Math.Max(1, (int)animation.FrameCount), animation.Flags.ToString().Contains("Loop"), channels.ToArray(), fixedFrame));
                    }
                    catch (Exception ex) when (ex is ArgumentException or InvalidDataException or IndexOutOfRangeException or OverflowException)
                    { warnings?.Add($"Auto material animation {animation.Name}/{info.Name}: {ex.Message}"); }
                }
            }
        }
    }

    internal void Bind(string name, VisualModelMesh mesh)
    {
        _meshes.Add((name, mesh)); BindParameters(name, mesh);
    }

    private void BindParameters(string name, VisualModelMesh mesh)
    {
        var parameters = mesh.Material.Totk is { Native: true } totk ? totk.Parameters : mesh.Material.Botw?.Parameters;
        if (parameters == null) return;
        // The stripped splash skirt shares the animated splash's B-albedo layer.
        string? flowMaterial = name switch { "Mt_WaterFallBottom_C" => "Mt_WaterFallBottom_A", "Mt_WaterFall_M_C" => "Mt_WaterFall_M_B", _ => null };
        if (flowMaterial != null && mesh.Material.Totk is {} foam &&
            foam.Integers.GetValueOrDefault("totkFoamProxy") == 1 &&
            _parameters.FirstOrDefault(p => p.Material == flowMaterial && p.Name == "p_tex_srt1" && p.TexSrt) is {} flow)
        {
            var scratch = new Dictionary<string,float[]> { [flow.Name] = new float[8] };
            _bindings.Add(new(flow,scratch,(float[])flow.Base.Clone(),foam,[0]));
        }
        foreach (var parameter in _parameters.Where(p => p.Material == name && p.Tracks.Count > 0 && parameters.ContainsKey(p.Name)))
        {
            var preview=mesh.Material.Totk;
            var slots=preview==null || !parameter.TexSrt ? [] : Enumerable.Range(0,8).Where(i=>{
                int uv=ToolboxTotkMaterial.Coordinate(preview.Options.GetValueOrDefault($"o_texture{i}_texcoord",0));
                long index=preview.Options.GetValueOrDefault($"o_texcoord{uv}_srt",-1);
                return index>=0 && (parameter.Name==$"p_tex_srt{index}" || parameter.Name==$"tex_srt{index}" || parameter.Name==$"texsrt{index}");
            }).ToArray();
            if (preview?.Integers.GetValueOrDefault("totkLava") > 0 &&
                parameter.Tracks.Any(t => t.FixedFrame == null && t.Channels.Any(c => c.Component is 4 or 5 && c.Curve != null)))
                foreach (int slot in slots) preview.Integers["totkLavaTracks"] |= 1 << slot;
            _bindings.Add(new(parameter, parameters, (float[])parameter.Base.Clone(),preview,slots));
        }
    }

    internal void Sample(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        foreach (var binding in _bindings)
        {
            var parameter = binding.Parameter; var values = binding.Values;
            parameter.Base.CopyTo(values, 0);
            foreach (var track in parameter.Tracks)
            {
                double elapsed = track.FixedFrame ?? seconds * ToolboxActorAnimation.BaseFramesPerSecond;
                bool looping = track.FixedFrame == null && track.Loop;
                double frame = looping ? elapsed % track.Length : Math.Clamp(elapsed, 0, track.Length);
                foreach (var channel in track.Channels)
                {
                    // A relative UV curve accumulates displacement on its own clock.
                    // Restarting it with the clip drops fractional turns of the texture.
                    float value = channel.Curve?.Sample(frame) ?? channel.Constant;
                    if (looping && elapsed >= track.Length && _document.IsSwitch && parameter.TexSrt &&
                        channel.Component is 4 or 5 && channel.Curve is { Post: Wrap.RelativeRepeat, Start: 0, End: > 0 } curve &&
                        curve.End < track.Length && track.Length % curve.End == 0 && values[3] == 0)
                    {
                        float scale = values[channel.Component - 3];
                        double turns = curve.Delta * (track.Length / curve.End) * scale;
                        double residual = turns - Math.Round(turns);
                        // Ignore BFRES quantization noise around a complete turn.
                        if (scale != 0 && Math.Abs(residual) > .001)
                            value += (float)((Math.Floor(elapsed / track.Length) * residual % 1.0) / scale);
                    }
                    values[channel.Component] = value;
                }
            }
            if (!values.All(float.IsFinite)) continue;
            var destination = binding.Parameters[parameter.Name];
            if (parameter.TexSrt)
                BotwPreviewMaterial.TextureMatrix((uint)values[0], values[1], values[2], values[3], values[4], values[5]).CopyTo(destination, 0);
            else values.CopyTo(destination, 0);
            if(binding.Preview is {} preview)
            {
                if(binding.SrtSlots.Length>0)
                {
                    var srt=new System.Numerics.Vector4(values[1],values[2],destination[4],destination[5]);
                    float angle=(uint)values[0]==2 ? -values[3] : values[3];
                    foreach(int slot in binding.SrtSlots) {
                        preview.Vectors[$"totkTextureSrt{slot}"]=srt; preview.Scalars[$"totkTextureRotation{slot}"]=angle;
                    }
                }
                else if(!parameter.TexSrt && values.Length>=4 && preview.Vectors.ContainsKey(parameter.Name))
                    preview.Vectors[parameter.Name]=new(values[0],values[1],values[2],values[3]);
                else if(!parameter.TexSrt && values.Length==1 && preview.Scalars.ContainsKey(parameter.Name))
                    preview.Scalars[parameter.Name]=values[0];
            }
        }
    }
}
