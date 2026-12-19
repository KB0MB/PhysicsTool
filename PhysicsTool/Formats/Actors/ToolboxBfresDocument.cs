using System.Buffers.Binary;
using System.Collections;
using System.Numerics;
using ResU = Syroot.NintenTools.Bfres;
using ResS = Syroot.NintenTools.NSW.Bfres;

namespace HKCLTool;

// The two Toolbox readers expose different collection types. Normalize them at
// the format boundary; the viewer and animation runtime use our own data types.
internal sealed class ToolboxBfresDocument
{
    private static readonly object StringTableGate = new();
    public object Resource { get; }
    public bool IsSwitch { get; }
    public ToolboxBfresDocument(byte[] source, string? sourcePath = null) : this(source, sourcePath, null) { }
    public ToolboxBfresDocument(byte[] source, string? sourcePath, byte[]? externalStrings, ResourceCompressionGame? compressionGame = ResourceCompressionGame.Totk)
    {
        var bytes = source.AsSpan().StartsWith("Yaz0"u8) ? BotwYaz0.Decode(source) : source;
        if (bytes.Length < 32 || !bytes.AsSpan().StartsWith("FRES"u8)) throw new InvalidDataException("The referenced model resource is not BFRES.");
        IsSwitch = bytes[0xc] == 0xff && bytes[0xd] == 0xfe;
        using var stream = new MemoryStream(bytes, false);
        ResS.ResFile ReadSwitch()
        {
            var strings = ResS.StringCache.Strings;
            var temporary = new List<long>();
            try
            {
                foreach (long id in ExternalAnimationParameterIds(bytes))
                    if (strings.TryAdd(id, $"__external_parameter_{id:x16}")) temporary.Add(id);
                return new ResS.ResFile(stream);
            }
            finally { foreach (long id in temporary) strings.Remove(id); }
        }
        lock (StringTableGate)
        {
            if (IsSwitch && externalStrings != null)
            {
                var previous = ResS.StringCache.Strings;
                try
                {
                    ResS.StringCache.Strings = new();
                    using var names = new MemoryStream(externalStrings, false);
                    _ = new ResS.ResFile(names);
                    Resource = ReadSwitch();
                }
                finally { ResS.StringCache.Strings = previous; }
            }
            else if (IsSwitch && sourcePath != null && bytes.Length > 0xee && bytes[10] >= 10 && (bytes[0xee] & 2) != 0)
            {
                var table = TotkResourceCompression.Roots(sourcePath).Select(r => Path.Combine(r, "Shader", "ExternalBinaryString.bfres.zs")).FirstOrDefault(File.Exists)
                    ?? throw new FileNotFoundException("This model needs its matching Shader/ExternalBinaryString.bfres.zs. Open it from the extracted romfs.");
                var previous = ResS.StringCache.Strings;
                try
                {
                    ResS.StringCache.Strings = new();
                    using var names = new MemoryStream(new TotkResourceCompression(compressionGame).Decode(File.ReadAllBytes(table), TotkResourceCompression.Roots(table)));
                    _ = new ResS.ResFile(names);
                    Resource = ReadSwitch();
                }
                finally { ResS.StringCache.Strings = previous; }
            }
            else Resource = IsSwitch ? ReadSwitch() : new ResU.ResFile(stream);
        }
        if (IsSwitch) OotAnimationTracks.Read(bytes, SkeletalAnimations);
        else if (Resource is ResU.ResFile wii && bytes[4] == 4 && bytes[5] == 5)
        {
            // BotW v4.5 FVIS defaults are packed in big-endian 32-bit words.
            // The bundled reader instead exposes all-false defaults for short tracks.
            RestoreVisibilityDefaults(bytes, wii);
        }
    }
    // Some v10 FMAA tracks reference shader parameters absent from the external
    // strings file. The legacy reader would seek to the 64-bit ID as a file offset.
    // Keep those tracks unbound without affecting model, sampler or texture names.
    private static IEnumerable<long> ExternalAnimationParameterIds(byte[] data)
    {
        if (data.Length < 0xf0 || data[10] != 10 || (data[0xee] & 2) == 0) yield break;
        int U16(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset));
        long I64(int offset) => BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(offset));
        int Table(int offset, int count, int stride)
        {
            long start = I64(offset);
            return start >= 0xf0 && start <= data.Length - (long)count * stride ? (int)start : -1;
        }
        int animations = U16(0xe4), first = Table(0x68, animations, 112);
        for (int i = 0; first >= 0 && i < animations; i++)
        {
            int animation = first + i * 112;
            if (!data.AsSpan(animation,4).SequenceEqual("FMAA"u8)) yield break;
            int tracks = U16(animation+98), trackTable = Table(animation+40,tracks,64);
            for (int j = 0; trackTable >= 0 && j < tracks; j++)
            {
                int track = trackTable + j * 64;
                int parameters = U16(track+50), paramTable = Table(track+8,parameters,24);
                for (int k = 0; paramTable >= 0 && k < parameters; k++)
                {
                    long id = I64(paramTable+k*24);
                    if (id < 0 || id > int.MaxValue) yield return id;
                }
            }
        }
    }

    private static void RestoreVisibilityDefaults(byte[] bytes, ResU.ResFile wii)
    {
        if (wii.BoneVisibilityAnims.Count + wii.MatVisibilityAnims.Count == 0) return;
        int Int(int offset) => System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(offset));
        for (int p = 0; p < bytes.Length - 52; p += 4)
        {
            int delta = bytes.AsSpan(p).IndexOf("FVIS"u8);
            if (delta < 0) break;
            p += delta;
            if (p > bytes.Length - 52) break;
            long name = (long)p + 4 + Int(p+4), bits = (long)p + 44 + Int(p+44);
            int count = System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(p+20));
            if (name < 0 || name >= bytes.Length || bits < 0 || bits + 4L*((count+31)/32) > bytes.Length) continue;
            int length = bytes.AsSpan((int)name, Math.Min(256,bytes.Length-(int)name)).IndexOf((byte)0);
            if (length <= 0) continue;
            string key = System.Text.Encoding.UTF8.GetString(bytes,(int)name,length);
            if (!wii.BoneVisibilityAnims.TryGetValue(key,out var anim) && !wii.MatVisibilityAnims.TryGetValue(key,out anim)) continue;
            if (anim.Names.Count != count || anim.BaseDataList.Length != count || Int(p+44)==0) continue;
            for (int i=0;i<count;i++) anim.BaseDataList[i]=(Int((int)bits+4*(i/32)) & (1<<(i%32)))!=0;
        }
    }
    public dynamic[] Models => Items(((dynamic)Resource).Models);
    public dynamic[] SkeletalAnimations => Items(((dynamic)Resource).SkeletalAnims);
    public static dynamic[] Items(object? collection)
    {
        // String tables and texture-only BFRES resources legitimately omit these sections.
        if (collection == null) return [];
        var values = collection.GetType().GetProperties().FirstOrDefault(p => p.Name == "Values")?.GetValue(collection) ?? collection;
        return ((IEnumerable)values).Cast<object>().Select(value => value.GetType().IsGenericType && value.GetType().GetGenericTypeDefinition() == typeof(KeyValuePair<,>)
            ? value.GetType().GetProperty("Value")!.GetValue(value)! : value).ToArray();
    }

    public void ReadTextures(Dictionary<string, VisualModelTexture> textures, List<string> warnings, ToolboxBfresDocument? mipDocument = null, IReadOnlySet<string>? only = null)
    {
        if (Resource is ResU.ResFile wii)
        {
            foreach (var tex in wii.Textures.Values)
                Try(tex.Name, () =>
                {
                    if (mipDocument?.Resource is ResU.ResFile mipFile && mipFile.Textures.TryGetValue(tex.Name, out var mip))
                    {
                        try { return ToolboxActorTexture.Decode(tex, mipSource: mip); }
                        catch (Exception ex) when (ex is not OutOfMemoryException)
                        { warnings.Add($"Mipmaps {tex.Name}: {ex.Message}; using generated levels."); }
                    }
                    return ToolboxActorTexture.Decode(tex);
                });
        }
        else if (Resource is ResS.ResFile nx)
        {
            foreach (var ext in nx.ExternalFiles)
            {
                if (!ext.Data.AsSpan().StartsWith("BNTX"u8)) continue;
                using var stream = new MemoryStream(ext.Data, false);
                var bntx = new Syroot.NintenTools.NSW.Bntx.BntxFile(stream);
                foreach (var tex in bntx.Textures) Try(tex.Name, () => ToolboxActorTexture.Decode(tex));
            }
        }
        void Try(string name, Func<VisualModelTexture> decode)
        {
            if (textures.ContainsKey(name) || only != null && !only.Contains(name)) return;
            try { textures[name] = decode(); }
            catch (Exception ex) { warnings.Add($"Texture {name}: {ex.GetType().Name}"); }
        }
    }
}

internal sealed class ToolboxActorModel
{
    private sealed record Bone(string Name, int Parent, Vector3 Position, Vector4 Rotation, Vector3 Scale, bool Euler, bool SegmentScale, bool Rigid);
    private sealed record Mesh(VisualModelMesh Visual, Vector3[] Positions, Vector3[] Normals, int[][] Bones, float[][] Weights, int SkinCount);
    private readonly Bone[] _bones;
    private readonly Matrix4x4[] _restWorld;
    private readonly Matrix4x4[] _inverseRest;
    private readonly List<Mesh> _meshes = new();
    private readonly bool _mapGeometry;
    public string Name { get; }
    public VisualModelData RestPose { get; }
    private MapSkinPart[]? _skinParts;
    internal MapSkinPart[] SkinParts => _skinParts ??= _meshes.Select((m, i) =>
        new MapSkinPart(RestPose.Meshes[i], m.Bones, m.Weights)).ToArray();

    internal Matrix4x4[] SkinPalette(ToolboxActorAnimation clip, int frame)
    {
        var matrices = WorldMatrices(clip, frame, null, null);
        for (int i = 0; i < matrices.Length; i++) matrices[i] = _inverseRest[i] * matrices[i];
        return matrices;
    }
    internal ToolboxAutoMaterialAnimation AutoMaterials { get; }

    public ToolboxActorModel(ToolboxBfresDocument document, string name, Dictionary<string, VisualModelTexture> textures,
        IReadOnlyDictionary<(string Material, string Sampler), string>? textureOverrides = null, List<string>? warnings = null,
        IReadOnlySet<string>? hiddenMaterials = null, bool compactOotVertices = true, IReadOnlySet<string>? hiddenBones = null,
        bool mapGeometry = false)
    {
        _mapGeometry = mapGeometry;
        dynamic model = document.Models.FirstOrDefault(m => (string)m.Name == name)
            ?? throw new InvalidDataException($"BFRES does not contain the referenced model '{name}'. Available: {string.Join(", ", document.Models.Select(m => (string)m.Name))}");
        Name = name;
        AutoMaterials = new(document, name, warnings);
        var boneObjects = ToolboxBfresDocument.Items((object)model.Skeleton.Bones);
        _bones = boneObjects.Select(b => new Bone((string)b.Name, (int)b.ParentIndex, V3(b.Position), V4(b.Rotation), V3(b.Scale),
            b.FlagsRotation.ToString().Contains("Euler"), b.FlagsTransform.ToString().Contains("SegmentScaleCompensate"), (int)b.RigidMatrixIndex >= 0)).ToArray();
        _restWorld = WorldMatrices(null, 0, null, null);
        _inverseRest = _restWorld.Select(m => Matrix4x4.Invert(m, out var inv) ? inv : Matrix4x4.Identity).ToArray();
        // Rigid equipment can omit the palette entirely and use shape.BoneIndex.
        var matrixBones = ((IEnumerable?)model.Skeleton.MatrixToBoneList)?.Cast<object>().Select(Convert.ToInt32).ToArray() ?? [];
        var materials = ToolboxBfresDocument.Items((object)model.Materials);
        foreach (dynamic shape in ToolboxBfresDocument.Items((object)model.Shapes))
        {
            if (hiddenMaterials?.Contains((string)materials[(int)shape.MaterialIndex].Name) == true) continue;
            if (hiddenBones?.Contains(_bones[(int)shape.BoneIndex].Name) == true) continue;
            dynamic buffer = model.VertexBuffers[(int)shape.VertexBufferIndex];
            dynamic helper = document.IsSwitch
                ? new ResS.Helpers.VertexBufferHelper((ResS.VertexBuffer)buffer)
                : (object)new ResU.Helpers.VertexBufferHelper((ResU.VertexBuffer)buffer, Syroot.BinaryData.ByteOrder.BigEndian);
            var attributes = ToolboxBfresDocument.Items((object)helper.Attributes).ToDictionary(a => (string)a.Name, a => (Syroot.Maths.Vector4F[])a.Data);
            if (!attributes.TryGetValue("_p0", out var positions)) continue;
            var lods = ToolboxBfresDocument.Items((object)shape.Meshes);
            if (lods.Length == 0) continue;
            dynamic lod = lods[0];
            var faces = ((IEnumerable)lod.GetIndices()).Cast<object>().Select(i => checked(Convert.ToUInt32(i) + (uint)lod.FirstVertex)).ToArray();
            if (!lod.PrimitiveType.ToString().Contains("Triangles")) throw new InvalidDataException($"Mesh {shape.Name} uses unsupported primitive type {lod.PrimitiveType}.");
            if (faces.Any(i => i >= positions.Length)) throw new InvalidDataException($"Mesh {shape.Name} has an invalid vertex index.");
            dynamic material = materials[(int)shape.MaterialIndex];
            // OoT buffers also contain vertices for other LODs. Skin only the
            // vertices actually referenced by the displayed shape, without welding seams.
            int[] sourceVertices = compactOotVertices && (object)material is ResS.Material oot && ToolboxOotMaterial.IsOot(oot)
                ? faces.Select(i => (int)i).Distinct().Order().ToArray()
                : Enumerable.Range(0, positions.Length).ToArray();
            if (sourceVertices.Length != positions.Length)
            {
                var remap = new int[positions.Length];
                for (int i = 0; i < sourceVertices.Length; i++) remap[sourceVertices[i]] = i;
                for (int i = 0; i < faces.Length; i++) faces[i] = (uint)remap[faces[i]];
            }
            var count = sourceVertices.Length;
            var verts = new float[count * 8];
            var sourcePositions = new Vector3[count];
            var normals = new Vector3[count];
            var indices = new int[count][];
            var weights = new float[count][];
            var skinCount = (int)shape.VertexSkinCount;
            Vector4 Attribute(string attr, int vertex, Vector4 fallback) => attributes.TryGetValue(attr, out var values) && sourceVertices[vertex] < values.Length ? V4(values[sourceVertices[vertex]]) : fallback;
            for (var v = 0; v < count; v++)
            {
                var p = V3(positions[sourceVertices[v]]);
                var n = new Vector3(Attribute("_n0", v, new Vector4(0, 1, 0, 0)).X, Attribute("_n0", v, Vector4.UnitY).Y, Attribute("_n0", v, Vector4.UnitY).Z);
                indices[v] = new int[Math.Max(1, skinCount)]; weights[v] = new float[indices[v].Length];
                for (var j = 0; j < indices[v].Length; j++)
                {
                    var palette = (int)Component(Attribute(j < 4 ? "_i0" : "_i1", v, Vector4.Zero), j % 4);
                    indices[v][j] = skinCount == 0 ? (int)shape.BoneIndex : palette >= 0 && palette < matrixBones.Length ? matrixBones[palette] : (int)shape.BoneIndex;
                    if (indices[v][j] < 0 || indices[v][j] >= _bones.Length) throw new InvalidDataException($"Mesh {shape.Name} has an invalid bone index.");
                    weights[v][j] = skinCount <= 1 ? 1 : Component(Attribute(j < 4 ? "_w0" : "_w1", v, Vector4.Zero), j % 4);
                }
                var sum = weights[v].Sum();
                if (sum <= 0) weights[v][0] = 1;
                else for (var j = 0; j < weights[v].Length; j++) weights[v][j] /= sum;
                if (skinCount == 0 || (skinCount == 1 && _bones[indices[v][0]].Rigid))
                { p = Vector3.Transform(p, _restWorld[indices[v][0]]); n = Vector3.TransformNormal(n, _restWorld[indices[v][0]]); }
                sourcePositions[v] = p; normals[v] = SafeNormal(n);
                var uv = Attribute("_u0", v, Vector4.Zero);
                verts[v * 8 + 6] = uv.X; verts[v * 8 + 7] = uv.Y;
            }
            VisualModelMesh visual = MakeMaterial((string)shape.Name, material, textures, verts, faces, textureOverrides, warnings);
            if (mapGeometry && lods.Length > 1 && sourceVertices.Length == positions.Length)
                visual.DetailLevels = ReadDetailLevels(lods, positions.Length, faces.Length);
            foreach (var attr in attributes.Where(a => a.Key.StartsWith("_u", StringComparison.Ordinal)).OrderBy(a => a.Key))
                visual.UvSets.Add(new VisualModelUvSet { Name = attr.Key, Coordinates = sourceVertices.SelectMany(v => new[] { attr.Value[v].X, attr.Value[v].Y }).ToArray() });
            BotwPreviewMaterial.Apply((object)material, visual, textures, textureOverrides, warnings);
            ToolboxBotwMaterial.Apply((object)material, visual, visual.Material.Botw == null ? warnings : null);
            if (visual.Material.Botw is { } botw)
                botw.VertexColors = Enumerable.Range(0, count).Select(v => Attribute("_c0", v, Vector4.One)).ToArray();
            ToolboxTotkMaterial.Apply((object)material, visual, textures, textureOverrides);
            ToolboxOotMaterial.Apply((object)material, visual, textures);
            AutoMaterials.Bind((string)material.Name, visual);
            if (visual.Material.Totk is { } totk)
                totk.VertexColors = Enumerable.Range(0, count).Select(v => Attribute("_c0", v, Vector4.One)).ToArray();
            if (attributes.ContainsKey("_t0"))
            {
                visual.Tangents = new Vector4[count];
                visual.TangentUvSet = visual.Material.NormalUvSet;
                for (int v = 0; v < count; v++)
                {
                    var raw = Attribute("_t0", v, Vector4.UnitX);
                    var t = new Vector3(raw.X, raw.Y, raw.Z);
                    var n = Attribute("_n0", v, Vector4.UnitY);
                    var b = Vector3.Cross(new(n.X, n.Y, n.Z), t) * (raw.W < 0 ? -1 : 1);
                    if (attributes.ContainsKey("_b0")) { var bitangent = Attribute("_b0", v, Vector4.Zero); b = new(bitangent.X, bitangent.Y, bitangent.Z); }
                    if (skinCount == 0 || skinCount == 1 && _bones[indices[v][0]].Rigid)
                    { t = Vector3.TransformNormal(t, _restWorld[indices[v][0]]); b = Vector3.TransformNormal(b, _restWorld[indices[v][0]]); }
                    t = SafeNormal(t - normals[v] * Vector3.Dot(normals[v], t));
                    visual.Tangents[v] = new(t, Vector3.Dot(Vector3.Cross(normals[v], t), b) < 0 ? -1 : 1);
                }
            }
            _meshes.Add(new(visual, sourcePositions, normals, indices, weights, skinCount));
        }
        AutoMaterials.Sample(0);
        RestPose = Pose(null, 0);
    }

    internal void OverrideMaterial(string name, VisualModelMesh appearance)
    {
        foreach (var mesh in _meshes.Select(m=>m.Visual).Concat(RestPose.Meshes).Where(m=>m.Name.EndsWith("__"+name,StringComparison.Ordinal)))
        {
            var colors = mesh.Material.Totk?.VertexColors ?? mesh.Material.Botw?.VertexColors ?? [];
            mesh.Texture=appearance.Texture; mesh.SpecularTexture=appearance.SpecularTexture;
            mesh.NormalTexture=appearance.NormalTexture; mesh.AmbientOcclusionTexture=appearance.AmbientOcclusionTexture;
            mesh.AuxiliaryTexture=appearance.AuxiliaryTexture; mesh.EyeGlintTexture=appearance.EyeGlintTexture;
            mesh.Material=appearance.Material.Clone();
            if (appearance.Material.Totk is {} native)
            {
                mesh.Material.Totk = native.Clone();
                mesh.Material.Totk.VertexColors = colors;
            }
            if (appearance.Material.Botw is {} botw)
            {
                mesh.Material.Botw = botw.Clone();
                mesh.Material.Botw.VertexColors = colors;
            }
        }
    }

    private static uint[][] ReadDetailLevels(dynamic[] meshes, int vertexCount, int previous)
    {
        var levels = new List<uint[]>();
        foreach (dynamic mesh in meshes.Skip(1).Take(4))
        {
            // Optional stripped, empty or unsupported levels must not hide a valid LOD0.
            if (mesh.PrimitiveType.ToString() != "Triangles") continue;
            try
            {
                uint first = (uint)mesh.FirstVertex;
                var indices = ((IEnumerable)mesh.GetIndices()).Cast<object>().Take(previous)
                    .Select(i => checked(Convert.ToUInt32(i) + first)).ToArray();
                if (indices.Length == 0 || indices.Length >= previous || indices.Length % 3 != 0 ||
                    indices.Any(i => i >= vertexCount)) continue;
                levels.Add(indices);
                previous = indices.Length;
            }
            catch (Exception ex) when (ex is OverflowException or IOException or ArgumentException or InvalidDataException) { }
        }
        return levels.ToArray();
    }

    private static VisualModelMesh MakeMaterial(string shape, dynamic material, Dictionary<string, VisualModelTexture> textures, float[] vertices, uint[] indices,
        IReadOnlyDictionary<(string Material, string Sampler), string>? textureOverrides, List<string>? warnings)
    {
        var refs = ToolboxBfresDocument.Items((object)material.TextureRefs).Select(t => t is string text ? text : (string)t.Name).ToArray();
        string? albedoOverride = null;
        if (textureOverrides?.Count > 0)
        {
            var samplers = (object)material is ResS.Material nx
                ? Enumerable.Range(0, nx.SamplerDict.Count).Select(nx.SamplerDict.GetKey).ToArray()
                : ((ResU.Material)material).Samplers.Keys.ToArray();
            foreach (var pair in textureOverrides.Where(p => p.Key.Material == (string)material.Name))
            {
                var index = Array.IndexOf(samplers, pair.Key.Sampler);
                if (index < 0 || index >= refs.Length)
                { warnings?.Add($"Material {material.Name}: variation sampler {pair.Key.Sampler} was not found."); continue; }
                // Change only this model's bindings, never the shared BFRES or decoded textures.
                refs[index] = pair.Value;
                if (pair.Key.Sampler == "_a0") albedoOverride = pair.Value;
                if (!textures.ContainsKey(pair.Value)) warnings?.Add($"Material {material.Name}: missing variation texture {pair.Value}.");
            }
        }
        VisualModelTexture? Find(string suffix) => refs.Select(n => textures.GetValueOrDefault(n)).FirstOrDefault(t => t != null && t.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
        var alb = Find("_Alb") ?? refs.Select(n => textures.GetValueOrDefault(n)).FirstOrDefault(t => t != null && !t.Name.EndsWith("_Nrm") && !t.Name.EndsWith("_Spm"));
        if (albedoOverride != null) alb = textures.GetValueOrDefault(albedoOverride);
        var spm = Find("_Spm"); var nrm = Find("_Nrm"); var ao = Find("_Ao");
        var name = (string)material.Name;
        var shader = name.Contains("Eyelash", StringComparison.OrdinalIgnoreCase) ? VisualModelShaderModel.Eyelash
            : name.Contains("Eye", StringComparison.OrdinalIgnoreCase) ? VisualModelShaderModel.Eye
            : name.Contains("Hair", StringComparison.OrdinalIgnoreCase) ? VisualModelShaderModel.Hair
            : name.Contains("Skin", StringComparison.OrdinalIgnoreCase) || name.Contains("Face", StringComparison.OrdinalIgnoreCase) ? VisualModelShaderModel.Skin : VisualModelShaderModel.Cloth;
        return new VisualModelMesh
        {
            Name = shape + "__" + name, Vertices = vertices, Indices = indices, BaseColor = Vector4.One, UseMissingTextureFallback = true,
            CullingMode = VisualModelCullingMode.Off, Texture = alb, SpecularTexture = spm, NormalTexture = nrm, AmbientOcclusionTexture = ao,
            EyeGlintTexture = shader == VisualModelShaderModel.Eye ? VisualModelImporter.GetPackagedEyeGlintTexture() : null,
            Material = new() { ShaderModel = shader, UseAlbedo = alb != null, UseSpm = spm != null, UseNormal = nrm != null, UseAmbientOcclusion = ao != null,
                AlbedoUvSet = "_u0", SpmUvSet = "_u1", NormalUvSet = "_u1", AmbientOcclusionUvSet = "_u0", UseEyeGlint = shader == VisualModelShaderModel.Eye }
        };
    }

    public VisualModelData Pose(ToolboxActorAnimation? animation, double frame, IReadOnlyDictionary<string, VisualBoneOverride>? overrides = null, ISet<string>? unanimatedBones = null, Matrix4x4? attachment = null,
        IReadOnlyDictionary<string, Matrix4x4>? restDeltas = null)
    {
        var world = WorldMatrices(animation, frame, overrides, unanimatedBones, attachment, restDeltas);
        var delta = world.Select((m, i) => _inverseRest[i] * m).ToArray();
        var pose = new VisualModelData { SourcePath = Name + ".bfres", AnimationFrame = frame, AnimationSourcePath = animation?.Name ?? "",
            BoundsMinimum = new Vector3(float.MaxValue), BoundsMaximum = new Vector3(float.MinValue) };
        for (var i = 0; i < world.Length; i++)
        {
            pose.Bones.Add(VisualBoneTransform.Bone(i, _bones[i].Parent, _bones[i].Name, world[i]));
        }
        foreach (var mesh in _meshes)
        {
            var vertices = (float[])mesh.Visual.Vertices.Clone();
            var tangents = new Vector4[mesh.Visual.Tangents.Length];
            var shadowOffsets = ToolboxShadowGeometry.Offsets(mesh.Visual);
            for (var v = 0; v < mesh.Positions.Length; v++)
            {
                var p = Vector3.Zero; var n = Vector3.Zero; var t = Vector3.Zero; var b = Vector3.Zero;
                var restT = tangents.Length > v ? new Vector3(mesh.Visual.Tangents[v].X, mesh.Visual.Tangents[v].Y, mesh.Visual.Tangents[v].Z) : Vector3.Zero;
                var restB = tangents.Length > v ? Vector3.Cross(mesh.Normals[v], restT) * mesh.Visual.Tangents[v].W : Vector3.Zero;
                var blended = new Matrix4x4();
                for (var j = 0; j < mesh.Bones[v].Length; j++)
                {
                    var weight = mesh.Weights[v][j];
                    if (weight != 0) blended += delta[mesh.Bones[v][j]] * weight;
                }
                p = Vector3.Transform(mesh.Positions[v], blended); n = Vector3.TransformNormal(mesh.Normals[v], blended);
                if (shadowOffsets.Length > v)
                {
                    var offset = shadowOffsets[v];
                    if (mesh.SkinCount == 0 || mesh.SkinCount == 1 && _bones[mesh.Bones[v][0]].Rigid)
                        offset = Vector3.TransformNormal(offset, _restWorld[mesh.Bones[v][0]]);
                    shadowOffsets[v] = Vector3.TransformNormal(offset, blended);
                }
                if (tangents.Length > v) { t = Vector3.TransformNormal(restT, blended); b = Vector3.TransformNormal(restB, blended); }
                n = SafeNormal(n);
                if (tangents.Length > v) { t = SafeNormal(t - n * Vector3.Dot(n, t)); tangents[v] = new(t, Vector3.Dot(Vector3.Cross(n, t), b) < 0 ? -1 : 1); }
                vertices[v * 8] = p.X; vertices[v * 8 + 1] = p.Y; vertices[v * 8 + 2] = p.Z;
                vertices[v * 8 + 3] = n.X; vertices[v * 8 + 4] = n.Y; vertices[v * 8 + 5] = n.Z;
                pose.BoundsMinimum = Vector3.Min(pose.BoundsMinimum, p); pose.BoundsMaximum = Vector3.Max(pose.BoundsMaximum, p);
            }
            var src = mesh.Visual;
            pose.Meshes.Add(new() { Name = src.Name, Vertices = vertices, Indices = src.Indices, BaseColor = src.BaseColor, CullingMode = src.CullingMode,
                DetailLevels = src.DetailLevels, PlacementKey = _mapGeometry ? new object() : null,
                Tangents = tangents, TangentUvSet = src.TangentUvSet, ShadowOffsets = shadowOffsets,
                UseMissingTextureFallback = src.UseMissingTextureFallback,
                Texture = src.Texture, SpecularTexture = src.SpecularTexture, NormalTexture = src.NormalTexture, AmbientOcclusionTexture = src.AmbientOcclusionTexture,
                EyeGlintTexture = src.EyeGlintTexture, UvSets = src.UvSets, Material = src.Material });
            pose.TriangleCount += src.Indices.Length / 3;
        }
        return pose;
    }

    public VisualModelData SkeletonPose(ToolboxActorAnimation? animation, double frame, IReadOnlyDictionary<string, VisualBoneOverride>? overrides, ISet<string>? unanimatedBones, Matrix4x4? attachment = null,
        IReadOnlyDictionary<string, Matrix4x4>? restDeltas = null)
    {
        var world = WorldMatrices(animation, frame, overrides, unanimatedBones, attachment, restDeltas);
        var pose = new VisualModelData();
        for (var i = 0; i < world.Length; i++)
        {
            pose.Bones.Add(VisualBoneTransform.Bone(i, _bones[i].Parent, _bones[i].Name, world[i]));
        }
        return pose;
    }

    private Matrix4x4[] WorldMatrices(ToolboxActorAnimation? animation, double frame, IReadOnlyDictionary<string, VisualBoneOverride>? overrides, ISet<string>? unanimated, Matrix4x4? attachment = null,
        IReadOnlyDictionary<string, Matrix4x4>? restDeltas = null)
    {
        var matrices = new Matrix4x4[_bones.Length]; var visited = new byte[_bones.Length];
        Matrix4x4 Visit(int i)
        {
            if (visited[i] == 2) return matrices[i];
            if (visited[i] == 1) throw new InvalidDataException("BFRES skeleton contains a parent cycle.");
            visited[i] = 1;
            var bone = _bones[i];
            var parent = bone.Parent >= 0 && bone.Parent < _bones.Length ? Visit(bone.Parent) : attachment ?? Matrix4x4.Identity;
            if (overrides != null && overrides.TryGetValue(bone.Name, out var pose))
                matrices[i] = pose.WorldMatrix;
            else if (restDeltas != null && restDeltas.TryGetValue(bone.Name, out var delta))
                matrices[i] = _restWorld[i] * delta;
            else
            {
                var position = bone.Position; var scale = bone.Scale; var rotation = bone.Rotation; var euler = bone.Euler;
                if (animation != null && !(unanimated?.Contains(bone.Name) ?? false)) animation.Sample(bone.Name, frame, ref position, ref rotation, ref scale, ref euler);
                var q = euler ? Quaternion.CreateFromRotationMatrix(Matrix4x4.CreateRotationX(rotation.X) * Matrix4x4.CreateRotationY(rotation.Y) * Matrix4x4.CreateRotationZ(rotation.Z))
                    : Quaternion.Normalize(new Quaternion(rotation.X, rotation.Y, rotation.Z, rotation.W));
                var local = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(q);
                if (bone.SegmentScale && bone.Parent >= 0)
                {
                    Matrix4x4.Decompose(parent, out var parentScale, out _, out _);
                    local *= Matrix4x4.CreateScale(new Vector3(Inv(parentScale.X), Inv(parentScale.Y), Inv(parentScale.Z)));
                }
                matrices[i] = local * Matrix4x4.CreateTranslation(position) * parent;
            }
            visited[i] = 2; return matrices[i];
        }
        for (var i = 0; i < matrices.Length; i++) Visit(i);
        return matrices;
    }
    private static float Inv(float v) => MathF.Abs(v) < 1e-8f ? 1 : 1 / v;
    private static Vector3 SafeNormal(Vector3 n) => n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.UnitY;
    internal static Vector3 V3(dynamic v) => new((float)v.X, (float)v.Y, (float)v.Z);
    internal static Vector4 V4(dynamic v) => new((float)v.X, (float)v.Y, (float)v.Z, (float)v.W);
    private static float Component(Vector4 v, int i) => i switch { 0 => v.X, 1 => v.Y, 2 => v.Z, _ => v.W };
}
