using HKCLTool;
using Silk.NET.OpenGL;
using System.Numerics;
using System.Reflection;
using System.Text.RegularExpressions;
using TotkPtcl = PhysicsTool.Core.TotkPtcl;

namespace PhysicsTool.Desktop.Rendering;

public sealed unsafe partial class ModelGlRenderer : IDisposable
{
    internal ISet<int>? HighlightedEdges { get; set; }
    internal ISet<int>? SelectedActors { get; set; }
    internal float EmissionIntensity { get; set; } = 1;
    internal long MeshUploadCount { get; private set; }
    internal long MeshReleaseCount { get; private set; }
    internal long TextureUploadCount { get; private set; }
    private readonly GL _gl;
    private readonly bool _es;
    private readonly float _terrainAnisotropy;
    private readonly Dictionary<string, uint> _compatibilityPrograms = new(StringComparer.Ordinal);
    private uint _program;
    private readonly GridGlRenderer _grid;
    private readonly BotwNativeRenderer _botwNative;
    private readonly TotkNativeRenderer _totkNative;
    private IconShadowMap? _iconShadow;
    private IconShadowMap? _fieldShadow;
    private readonly HashSet<int> _shadowHidden = new();
    private Vector3 _shadowEye, _shadowSun;
    private bool _shadowValid;
    internal int FieldShadowPasses { get; private set; }
    private MapSkinPass? _skinPass;
    private BotwFieldRenderer? _field;
    private BotwMapSky? _mapSky;
    private BotwHdrComposition? _hdr;
    private BotwTerrainSurface? _mapTerrain;
    private TotkTerrainGpu? _totkTerrain;
    private SceneRenderTarget? _groundSurfaces;
    internal bool FieldEnvironment { get; set; }
    internal bool PerformanceMode { get; init; }
    internal bool ShowSky { get; set; } = true;
    internal PhysicsTool.Core.TotkSkyAssets? TotkSky { get; set; }
    private uint _skyVao;
    internal VisualModelTexture? SunTexture { get; set; }
    internal float? FieldTimeOverride { get; set; }
    internal bool ForestAffected { get; set; }
    private readonly Dictionary<(uint Program, string Name), int> _locations = new();
    // Material uniforms persist on each linked program across draws. Compare the
    // live values (not material references), since animation edits them in place.
    private sealed class MaterialUniform(string name, int location)
    {
        internal readonly string Name = name;
        internal readonly int Location = location;
        internal int? Integer;
        internal float? Scalar;
        internal Vector4? Vector;
    }
    private readonly Dictionary<uint, Dictionary<string, MaterialUniform>> _materialUniforms = new();
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<TotkPreviewMaterial, MaterialLayout> _layouts = new();
    private sealed class MaterialLayout
    {
        internal uint Program;
        internal MaterialUniform?[] Slots = [];
    }
    private void BindParameters(TotkPreviewMaterial material, bool emission)
    {
        if (!_materialUniforms.TryGetValue(_program, out var slots))
            _materialUniforms[_program] = slots = new(StringComparer.Ordinal);
        var layout = _layouts.GetOrCreateValue(material);
        int count = material.Integers.Count + material.Scalars.Count + material.Vectors.Count + 1;
        if (layout.Program != _program || layout.Slots.Length < count)
        {
            layout.Program = _program;
            layout.Slots = new MaterialUniform?[count];
        }
        int index = 0;
        MaterialUniform Slot(string key)
        {
            // Reuse the ordered locations but still read live animated values.
            // A key check handles additions and removals even at unchanged count.
            var cached = layout.Slots[index];
            if (cached == null || cached.Name != key)
            {
                if (!slots.TryGetValue(key, out cached)) slots[key] = cached = new(key, Location(key));
                layout.Slots[index] = cached;
            }
            index++;
            return cached;
        }
        void Integer(string key, int value)
        {
            var slot = Slot(key);
            if (slot.Location < 0 || slot.Integer == value) return;
            _gl.Uniform1(slot.Location, value);
            slot.Integer = value;
        }
        foreach (var (key, value) in material.Integers)
            Integer(key, !emission && key == "totkEmissionEnabled" ? 0 : value);
        if (!emission && !material.Integers.ContainsKey("totkEmissionEnabled")) Integer("totkEmissionEnabled", 0);
        foreach (var (key, value) in material.Scalars)
        {
            var slot = Slot(key);
            if (slot.Location < 0 || slot.Scalar == value) continue;
            _gl.Uniform1(slot.Location, value);
            slot.Scalar = value;
        }
        foreach (var (key, value) in material.Vectors)
        {
            var slot = Slot(key);
            if (slot.Location < 0 || slot.Vector == value) continue;
            _gl.Uniform4(slot.Location, value.X, value.Y, value.Z, value.W);
            slot.Vector = value;
        }
    }
    private readonly Dictionary<(VisualModelTexture Texture, bool Srgb, BotwPreviewSampler? Sampler), uint> _textures = new();
    private readonly List<GpuMesh> _meshes = new();
    private sealed record GpuMesh(uint Vao, uint Vbo, uint Ebo, VisualModelMesh Source, uint[] Textures, uint WireEbo = 0, int WireIndexCount = 0)
    {
        internal Vector3 Minimum { get; init; }
        internal Vector3 Maximum { get; init; }
        internal float[]? PackedPose { get; set; }
        internal int[]? CaveSlices { get; set; }
        internal uint ShadowVbo { get; set; }
        internal int TerrainLodCount { get; set; }
        internal uint[][]? UploadedLevels { get; set; }
        internal bool NativeTotk { get; set; }
        internal Vector3[]? LampCenters { get; init; }
        internal bool Burning { get; init; }
    }
    private readonly HashSet<int> _excludedMeshes = [];
    private readonly List<int> _visibleWater = [];
    private readonly List<int> _visibleTranslucent = [];
    private bool _hasBotwRefraction;
    private float[] _poseBuffer = [];
    private uint[] _indexBuffer = [];
    private BotwTerrainLod? _terrainLod;
    private int[] _sceneOrder = [];
    private readonly List<int> _visibleOrder = [];
    private bool _hasHeightfield;
    private int[] _sealOrder = [];
    private int[] _lightrootCores = [];
    private int[] _depthsLamps = [];
    private int[] _arenaLights = [];
    private int[] _lavaMeshes = [];
    private int[] _splashMeshes = [];
    private readonly HashSet<int> _visibleCoats = [];
    public int LastVisibleMeshes { get; private set; }
    public int LastMaterialUpdates { get; private set; }
    internal bool HasVisibleWater { get; private set; }
    private static GpuMesh WithBounds(GpuMesh mesh)
    {
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);
        var v = mesh.Source.Vertices;
        for (int i = 0; i < v.Length; i += 8) { var p = new Vector3(v[i], v[i + 1], v[i + 2]); min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
        Vector3[]? lamps = null;
        // Use just one fuel or grate shape per lit fixture, including the
        // wall variant without a TOTK preview material.
        string name = mesh.Source.Name;
        bool burning = v.Length > 0 && (name.Contains(":DgnObj_Fire_WallBigTorchOn_A_01/Firewood_0__",StringComparison.Ordinal) ||
            name.Contains(":DgnObj_Fire_WallBigTorchOn_A_02/Firewood_0__",StringComparison.Ordinal) ||
            name.Contains(":DgnObj_Fire_BigTorchOn_A_01/Zonau__",StringComparison.Ordinal));
        if (v.Length > 0 && (name.Contains(":DgnObj_ElectricStandTorchOn_A_01/pCube31__",StringComparison.Ordinal) ||
            name.Contains(":TwnObj_City_GerudoBonfire_A_01/pCube10__",StringComparison.Ordinal) ||
            name.Contains(":DgnObj_ElectricCandle_A_",StringComparison.Ordinal) && name.EndsWith("__Mt_Rock_Ornament_B",StringComparison.Ordinal)))
            burning = true;
        if (burning)
            lamps = [(min+max)*.5f];
        else if (mesh.Source.Material.Totk?.Integers.GetValueOrDefault("totkDepthsBeacon") is 5 or 6 or 7 && v.Length > 0)
            lamps = [(min+max)*.5f];
        else if (mesh.Source.Material.Totk?.Integers.GetValueOrDefault("totkDepthsBeacon") > 0 && v.Length > 0)
        {
            // One BFRES shape can contain a row of separate lanterns. Cluster
            // their vertices when placement bounds change, not on every draw.
            var centers = new List<Vector3>();
            for (int i = 0; i < v.Length; i += 8)
            {
                var point = new Vector3(v[i],v[i+1],v[i+2]);
                int j = 0;
                while (j < centers.Count && Vector3.DistanceSquared(centers[j],point) > 2.25f) j++;
                if (j == centers.Count) centers.Add(point);
                else centers[j] = Vector3.Lerp(centers[j],point,.05f);
            }
            lamps = centers.ToArray();
        }
        return mesh with { Minimum = min, Maximum = max, LampCenters = lamps, Burning = burning };
    }
    private static bool Outside(GpuMesh mesh, Matrix4x4 camera)
    {
        int common = 63;
        for (int i = 0; i < 8; i++)
        {
            var p = Vector4.Transform(new Vector4((i & 1) == 0 ? mesh.Minimum.X : mesh.Maximum.X,
                (i & 2) == 0 ? mesh.Minimum.Y : mesh.Maximum.Y, (i & 4) == 0 ? mesh.Minimum.Z : mesh.Maximum.Z, 1), camera);
            int mask = (p.X < -p.W ? 1 : 0) | (p.X > p.W ? 2 : 0) | (p.Y < -p.W ? 4 : 0) | (p.Y > p.W ? 8 : 0) | (p.Z < -p.W ? 16 : 0) | (p.Z > p.W ? 32 : 0);
            common &= mask;
            if (common == 0) return false;
        }
        return common != 0;
    }
    private VisualModelData? _model;
    internal bool StageSceneUploads { get; set; }
    private bool _uploading, _warming;
    private readonly HashSet<int> _warmedMeshes = [];
    private nint _preparationFence;
    internal bool IsPreparing => _uploading || _warming || _preparationFence != 0;
    internal string PreparationStatus => _uploading
        ? $"Finishing rendering... uploading meshes {_meshes.Count:N0}/{_model?.Meshes.Count:N0}"
        : _warming ? $"Finishing rendering... preparing materials {_warmedMeshes.Count:N0}/{_meshes.Count:N0}"
        : "Finishing rendering... waiting for GPU";
    internal int PreparedMeshes => _warmedMeshes.Count;
    internal int CompiledMapVariants => _botwNative.CompiledVariants;
    public ModelGlRenderer(GL gl, bool es)
    {
        _gl = gl; _es = es;
        if (gl.IsExtensionPresent("GL_EXT_texture_filter_anisotropic") || gl.IsExtensionPresent("GL_ARB_texture_filter_anisotropic"))
            _terrainAnisotropy = Math.Min(8f, gl.GetFloat((GLEnum)0x84FF));
        _botwNative = new(gl, es);
        _totkNative = new(gl, es);
        _grid = new GridGlRenderer(gl, es);
    }
    internal int CompiledCompatibilityPrograms => _compatibilityPrograms.Count;
    private uint ProgramFor(string fragment)
    {
        if (!_compatibilityPrograms.TryGetValue(fragment, out uint program))
            _compatibilityPrograms.Add(fragment, program = CreateProgram(fragment, _es));
        return program;
    }
    private uint CreateProgram(string fragment, bool es)
    {
        var gl = _gl;
        string vertex = Source(fragment is "TOTK.frag" or "OOT.frag" ? "TOTK.vert" :
            fragment is "TotkSky.frag" or "TotkDepths.frag" or "TotkLightning.frag" or "TotkThunderhead.frag" ? "TotkSky.vert" :
            fragment == "TotkRaimei.frag" ? "TotkRaimei.vert" :
            fragment == "TotkClouds.frag" ? "TotkClouds.vert" :
            fragment == "TotkDive.frag" ? "TotkDive.vert" :
            fragment == "TotkPtcl.frag" ? "TotkPtcl.vert" :
            fragment == "BotwPtcl.frag" ? "BotwPtcl.vert" :
            fragment == "TotkTorch.frag" ? "TotkTorch.vert" :
            fragment == "TotkCave.frag" ? "TotkCave.vert" : "Model.vert", es);
        if (fragment is "TOTK.frag" or "MapLite.frag" or "MapLiteTerrain.frag") vertex = InstanceVertex(vertex);
        uint vs = Compile(ShaderType.VertexShader, vertex);
        uint fs = 0, program = 0;
        try
        {
            fs = Compile(ShaderType.FragmentShader, Source(fragment, es));
            program = gl.CreateProgram(); gl.AttachShader(program, vs); gl.AttachShader(program, fs);
            string[] names = ["aPosition", "aNormal", "aAlbedoUv", "aSpmUv", "aNormalUv", "aAmbientOcclusionUv", "aAuxiliaryUv", "aTangent", "aVertexColor"];
            for (uint i = 0; i < names.Length; i++) gl.BindAttribLocation(program, i, names[i]);
            gl.BindAttribLocation(program, 10, "ptInstance");
            if (!es && fragment is "TOTK.frag" or "TotkCave.frag")
            {
                gl.BindFragDataLocation(program, 0, fragment == "TOTK.frag" ? "fragColor" : "FragColor");
                gl.BindFragDataLocation(program, 1, "groundBase");
                gl.BindFragDataLocation(program, 2, "groundNormal");
            }
            gl.LinkProgram(program); gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out var linked);
            if (linked == 0) throw new InvalidOperationException(fragment + " link failed: " + gl.GetProgramInfoLog(program));
            return program;
        }
        catch { if (program != 0) gl.DeleteProgram(program); throw; }
        finally { gl.DeleteShader(vs); if (fs != 0) gl.DeleteShader(fs); }
    }
    internal static string Source(string name, bool es)
    {
        var assembly = typeof(ModelGlRenderer).Assembly;
        using var stream = assembly.GetManifestResourceStream(assembly.GetManifestResourceNames().Single(n => n.EndsWith("." + name)))!;
        var source = new StreamReader(stream).ReadToEnd();
        if (name is "TOTK.frag" or "TotkCave.frag")
            source = source.Replace("#include \"TotkFieldLight.glsl\"", Source("TotkFieldLight.glsl", es));
        if (name is "Model.frag" or "BOTW.frag" or "TOTK.frag" or "OOT.frag")
        {
            string output = name is "TOTK.frag" or "OOT.frag" ? "fragColor" : "FragColor";
            source = Regex.Replace(source, @"\bvoid\s+main\s*\(", "void MaterialMain(");
            // Apply exposure in linear space without changing alpha or the default render.
            source += "\nuniform float ptBrightness;\nuniform float ptSelected;\nuniform float ptLinearScene;\nvoid main() { MaterialMain(); if(ptBrightness != 1.0) { vec3 c=max(" + output + ".rgb,vec3(0)); " +
                "c=mix(c/12.92,pow((c+0.055)/1.055,vec3(2.4)),step(vec3(0.04045),c))*ptBrightness; " +
                output + ".rgb=mix(12.92*c,1.055*pow(c,vec3(1.0/2.4))-0.055,step(vec3(0.0031308),c)); } " + output + ".rgb=mix(" + output + ".rgb,vec3(1.0,0.65,0.12),ptSelected*0.45); if(ptLinearScene>0.5){vec3 c=max("+output+".rgb,vec3(0)); "+output+".rgb=mix(c/12.92,pow((c+0.055)/1.055,vec3(2.4)),step(vec3(0.04045),c));} }\n";
        }
        source = source.Replace("#version 330 core", es ? "#version 300 es\nprecision highp float;\nprecision highp int;" : "#version 150");
        return Regex.Replace(source, @"layout\(location = \d+\) ", "");
    }
    private uint Compile(ShaderType type, string source)
    {
        var shader = _gl.CreateShader(type); _gl.ShaderSource(shader, source); _gl.CompileShader(shader);
        _gl.GetShader(shader, ShaderParameterName.CompileStatus, out var success);
        if (success != 0) return shader;
        var log = _gl.GetShaderInfoLog(shader); _gl.DeleteShader(shader);
        throw new InvalidOperationException("Model shader compilation failed: " + log);
    }
    private int Location(string name) { var key = (_program, name); if (!_locations.TryGetValue(key, out var value)) _locations[key] = value = _gl.GetUniformLocation(_program, name); return value; }
    private void I(string name, int value) => _gl.Uniform1(Location(name), value);
    private void F(string name, float value) => _gl.Uniform1(Location(name), value);
    private void V(string name, Vector3 value) => _gl.Uniform3(Location(name), value.X, value.Y, value.Z);
    private void M(string name, Matrix4x4 value) => _gl.UniformMatrix4(Location(name), 1, false, (float*)&value);

    internal void Draw(VisualModelData? model, ISet<int> hidden, Matrix4x4 camera, Vector3 direction, int width, int height, IReadOnlyList<GridLine>? grid = null, Vector3? background = null, bool emission = false, ModelDisplayMode displayMode = ModelDisplayMode.Textured, bool staticScene = false, Vector3? keyLightOverride = null, Vector3? eyeOverride = null, float clearAlpha = 1, float directIntensity = 1, float ambientIntensity = 1, float brightness = 3, BotwLightingEnvironment? environment = null, bool castShadows = false, Matrix4x4? viewMatrix = null, Matrix4x4? projectionMatrix = null)
    {
        bool hdr=FieldEnvironment && !PerformanceMode && displayMode!=ModelDisplayMode.Wireframe;
        uint destination=(uint)_gl.GetInteger(GLEnum.FramebufferBinding);
        bool srgb=!_es && _gl.IsEnabled(EnableCap.FramebufferSrgb);
        try
        {
            if(hdr)
            {
                if(!_es)_gl.Disable(EnableCap.FramebufferSrgb);
                (_hdr??=new(_gl,_es)).Begin(width,height);
            }
            DrawScene(model,hidden,camera,direction,width,height,grid,background,emission,displayMode,staticScene,keyLightOverride,eyeOverride,clearAlpha,directIntensity,ambientIntensity,brightness,environment,castShadows,viewMatrix,projectionMatrix);
            if(hdr)_hdr!.Present(destination,width,height);
        }
        finally
        {
            if(hdr)_gl.BindFramebuffer(FramebufferTarget.Framebuffer,destination);
            if(srgb)_gl.Enable(EnableCap.FramebufferSrgb);
        }
    }

    // Collect transparent layers during culling, in original mesh order. That order
    // breaks tied depth/priority sorts and is different from opaque material order.
    private void PrepareVisibility(ISet<int> hidden, Matrix4x4 camera, float focalPixels, bool staticScene)
    {
        _excludedMeshes.Clear();
        if (!_warming) _excludedMeshes.UnionWith(hidden);
        _visibleWater.Clear();
        _visibleTranslucent.Clear();
        _hasBotwRefraction = false;

        var depthAxis = new Vector3(camera.M14, camera.M24, camera.M34);
        var absAxis = Vector3.Abs(depthAxis);
        for (int i = 0; i < _meshes.Count; i++)
        {
            if (_excludedMeshes.Contains(i)) continue;
            var mesh = _meshes[i];
            if (!_warming && _skinPass?.Parts.ContainsKey(i) != true &&
                (Outside(mesh, camera) || TooSmall(mesh)))
            {
                _excludedMeshes.Add(i);
                continue;
            }

            var source = mesh.Source;
            if (source.Material.Field is { Water: true }) _visibleWater.Add(i);
            if (!staticScene) continue;
            if (source.Material.Botw?.Translucent == true) _hasBotwRefraction = true;
            if (source.Material.Field == null && !SceneSeal(source) && SceneTranslucent(source))
                _visibleTranslucent.Add(i);
        }

        LastVisibleMeshes = _meshes.Count - _excludedMeshes.Count;
        HasVisibleWater = _visibleWater.Count != 0;

        bool TooSmall(GpuMesh mesh)
        {
            if (focalPixels <= 0 || mesh.Source.Material.Totk is not { IsOot: false }) return false;

            // Cull distant props only when their projected diagonal is below four pixels.
            var extent = mesh.Maximum - mesh.Minimum;
            float near = camera.M44 + .5f * (Vector3.Dot(mesh.Maximum + mesh.Minimum, depthAxis) - Vector3.Dot(extent, absAxis));
            return near > 60 && extent.LengthSquared() * focalPixels * focalPixels < 16 * near * near &&
                PhysicsTool.Core.ShrineSceneAssets.MeshActorIndex(mesh.Source) is { } actor &&
                SelectedActors?.Contains(actor) != true;
        }
    }

    private void DrawScene(VisualModelData? model, ISet<int> hidden, Matrix4x4 camera, Vector3 direction, int width, int height, IReadOnlyList<GridLine>? grid, Vector3? background, bool emission, ModelDisplayMode displayMode, bool staticScene, Vector3? keyLightOverride, Vector3? eyeOverride, float clearAlpha, float directIntensity, float ambientIntensity, float brightness, BotwLightingEnvironment? environment, bool castShadows, Matrix4x4? viewMatrix, Matrix4x4? projectionMatrix)
    {
        var gl = _gl;
        brightness = float.IsFinite(brightness) ? Math.Clamp(brightness, 0, 4) : 3;
        gl.Viewport(0, 0, (uint)width, (uint)height); gl.Disable(EnableCap.ScissorTest);
        if (_es) { gl.DepthRange(0f, 1f); gl.ClearDepth(1f); }
        else { gl.DepthRange(0d, 1d); gl.ClearDepth(1d); }
        gl.ColorMask(true, true, true, true); gl.DepthMask(true);
        var clear = background ?? new Vector3(36 / 255f, 40 / 255f, 41 / 255f);
        bool depths = staticScene && TotkSky?.Layer == PhysicsTool.Core.TotkSkyLayer.Depths;
        bool islands = staticScene && TotkSky?.Layer == PhysicsTool.Core.TotkSkyLayer.Islands;
        if (depths && clearAlpha != 0 && ShowSky) clear = new(.025f, .043f, .065f);
        else if (PerformanceMode && FieldEnvironment && ShowSky && clearAlpha != 0) clear = new(.47f, .61f, .66f);
        if(FieldEnvironment && !PerformanceMode && displayMode!=ModelDisplayMode.Wireframe)
            clear=new(Linear(clear.X),Linear(clear.Y),Linear(clear.Z));
        static float Linear(float c)=>c<=.04045f?c/12.92f:MathF.Pow((c+.055f)/1.055f,2.4f);
        gl.ClearColor(clear.X, clear.Y, clear.Z, clearAlpha); gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        if (FieldEnvironment && !PerformanceMode && clearAlpha != 0 && ShowSky)
            (_mapSky ??= new(gl,_es)).Draw(camera,eyeOverride??Vector3.Zero,
                SunTexture == null ? 0 : UploadTexture(SunTexture), directIntensity);
        if (grid != null) _grid.Draw(grid, camera);
        if (!ReferenceEquals(_model, model))
        {
            _shadowValid = false;
            ResetMapSkin();
            if (model != null && CanUpdatePose(model)) UpdatePose(model);
            else if (model != null && (FieldEnvironment || StageSceneUploads) && !IsPreparing && _model != null &&
                !string.IsNullOrEmpty(model.SourcePath) && model.SourcePath == _model.SourcePath)
                UpdateMap(model);
            else
            {
                ReleaseMeshes();
                if (model != null)
                {
                    if (FieldEnvironment || StageSceneUploads) _uploading = true;
                    else Upload(model);
                }
            }
            _model = model;
            _mapTerrain = model?.Meshes.Select(m=>m.Material.Field?.Surface).FirstOrDefault(s=>s!=null);
            var terrain = PerformanceMode ? null : model?.Meshes.Select(m=>m.Material.Terrain).FirstOrDefault(s=>s!=null);
            if (!ReferenceEquals(terrain, _totkTerrain?.Surface))
            {
                _totkTerrain?.Dispose();
                _totkTerrain = null;
                if (terrain != null) _totkTerrain = new(gl, terrain, _terrainAnisotropy);
            }
        }
        HasVisibleWater = false;
        bool waterSnapshotReady = false;
        if (model == null) return;
        if (_preparationFence != 0)
        {
            var result = gl.ClientWaitSync(_preparationFence, 0u, 0);
            if (result == GLEnum.TimeoutExpired) return;
            if (result == GLEnum.WaitFailed) throw new InvalidOperationException("Map GPU preparation failed.");
            gl.DeleteSync(_preparationFence); _preparationFence = 0;
        }
        if (_uploading)
        {
            long uploadStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            do { Upload(model, _meshes.Count, 1); }
            while (_meshes.Count < model.Meshes.Count && System.Diagnostics.Stopwatch.GetElapsedTime(uploadStarted).TotalMilliseconds < 12);
            if (_meshes.Count < model.Meshes.Count) return;
            RebuildSceneOrder();
            _uploading = false; _warming = !PerformanceMode && displayMode != ModelDisplayMode.Wireframe;
            if (_warming) return;
        }
        long warmStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!PerformanceMode && !IsPreparing)
        {
            double seconds = FieldTimeOverride ?? System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;
            if (model.MapSkins.Count != 0)
            {
                _skinPass ??= new(gl, _es, Compile);
                foreach (var loop in model.MapSkins) _skinPass.Update(loop, seconds, hidden, index => _meshes[index].Vao);
            }
            else if (model.SampleMapPose is {} sample)
                foreach (int index in sample(seconds, hidden)) UpdatePoseMesh(index, model.Meshes[index]);
        }
        int warmCount = _warmedMeshes.Count;
        _mapDraws = false;
        LastBatches = LastSavedDraws = LastLodMeshes = 0;
        LastLodSavings = 0;
        float focalPixels = staticScene && (StageSceneUploads || FieldEnvironment) && projectionMatrix is {} lens
            ? .5f * Math.Max(width * Math.Abs(lens.M11), height * Math.Abs(lens.M22)) : 0;
        PrepareVisibility(hidden, camera, focalPixels, staticScene);
        var excluded = _excludedMeshes;
        LastMaterialUpdates = 0;
        gl.Enable(EnableCap.DepthTest); gl.Disable(EnableCap.CullFace); gl.Disable(EnableCap.Blend);
        if (displayMode == ModelDisplayMode.Wireframe)
        {
            _warming=false;
            DrawWireframe(excluded, camera, clear);
            return;
        }
        var right = Vector3.Cross(Vector3.UnitY, direction);
        right = right.LengthSquared() > 1e-8f ? Vector3.Normalize(right) : Vector3.UnitX;
        var up = Vector3.Cross(direction, right);
        var keyLight = Vector3.Normalize(Vector3.Normalize(new(.35f, .8f, .45f)) * .28f + Vector3.Normalize(direction * .62f + right * .34f + up * .7f) * .72f);
        if (keyLightOverride is { } suppliedLight && suppliedLight.LengthSquared() > 1e-8f) keyLight = Vector3.Normalize(suppliedLight);
        else if (FieldEnvironment || StageSceneUploads) keyLight = BotwMapSky.Sun;
        var fillLight = Vector3.Normalize(direction * .45f - right * .72f + up * .22f);
        IconShadowMap? shadow = null;
        bool fieldShadows = StageSceneUploads && staticScene && !depths && castShadows && !PerformanceMode && !_warming && eyeOverride.HasValue;
        if (fieldShadows)
            PrepareFieldShadow(eyeOverride!.Value,keyLight,hidden,width,height);
        else if (!StageSceneUploads && !PerformanceMode && castShadows && _meshes.Any(m => m.Source.Material.Botw != null || m.Source.Material.Totk is { IsOot: false }))
        {
            var target = _iconShadow ??= new IconShadowMap(gl);
            int framebuffer = gl.GetInteger(GLEnum.FramebufferBinding);
            var originalCamera = camera; var originalDirection = direction;
            var originalExcluded = excluded;
            int originalWidth = width, originalHeight = height;
            try
            {
                target.Begin(model.BoundsMinimum, model.BoundsMaximum, keyLight);
                // The comparison filter spans neighbouring texels. Offset caster
                // depth by its raster slope so grazing faces do not shadow themselves.
                gl.Enable(EnableCap.PolygonOffsetFill);
                gl.PolygonOffset(1, 1);
                camera = target.Camera; direction = keyLight; width = height = IconShadowMap.Size;
                SetShadowPositions(true);
                excluded = new HashSet<int>(hidden);
                _program = 0;
                // Reuse each material's alpha test, including compatibility materials.
                // Keep shadow null here to avoid sampling the render attachment.
                DrawMeshes(Enumerable.Range(0, _meshes.Count).Where(i => !SceneTranslucent(_meshes[i].Source)), true);
            }
            finally
            {
                SetShadowPositions(false);
                camera = originalCamera; direction = originalDirection; width = originalWidth; height = originalHeight;
                excluded = originalExcluded;
                gl.Disable(EnableCap.PolygonOffsetFill);
                gl.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)framebuffer);
                gl.Viewport(0, 0, (uint)width, (uint)height);
                gl.ColorMask(true, true, true, true); gl.Disable(EnableCap.CullFace);
            }
            shadow = target;
        }
        if (!_warming && focalPixels > 0 && displayMode == ModelDisplayMode.Textured)
            PrepareMapDraws(excluded, camera, focalPixels);
        _program = 0;
        // Match the original complete-model depth prepass to avoid hair/cloth shell artifacts.
        var edgedFaces = displayMode == ModelDisplayMode.EdgedFaces;
        if (edgedFaces)
        {
            // Bias filled surfaces behind their edges to avoid flicker. Unlike
            // polygon line mode, fill offset also works on OpenGL ES.
            gl.Enable(EnableCap.PolygonOffsetFill);
            gl.PolygonOffset(1f, 1f);
        }
        try
        {
            if (staticScene)
            {
                _visibleOrder.Clear();
                foreach (int i in _sceneOrder)
                    if (!excluded.Contains(i) && (!_mapDraws || !_draws[i].Follower)) _visibleOrder.Add(i);
                // Seals are coplanar decorative layers, not occluders. Including
                // them in the character depth prepass punches holes in walls.
                gl.DepthFunc(DepthFunction.Lequal);
                bool Opaque(int i) => !SceneSeal(_meshes[i].Source) && !SceneTranslucent(_meshes[i].Source);
                bool Ground(int i) => _meshes[i].Source.Material.Botw is { TerrainRock: true, DepthWrite: true } && Opaque(i);
                bool Tile(int i) => _meshes[i].Source.Material.Field is { Water: false };
                _visibleCoats.Clear();
                if (!PerformanceMode && FieldEnvironment && _mapTerrain != null && _visibleOrder.Any(Ground))
                {
                    var field=_field ??= new(gl,_es);
                    field.CaptureTerrain(width,height,()=>DrawMeshes(_visibleOrder.Where(Tile),true,captureTerrain:true));
                    _botwNative.ContactTerrain=field.Terrain;
                    try { DrawMeshes(_visibleOrder.Where(Ground),true); }
                    finally { _botwNative.ContactTerrain=null; }
                    field.Snapshot(width,height,copyDepth:false);
                    gl.Enable(EnableCap.DepthTest); gl.DepthFunc(DepthFunction.Lequal); gl.Disable(EnableCap.Blend);
                    DrawMeshes(_visibleOrder.Where(Tile), true, terrainContact: true);
                    DrawMeshes(_visibleOrder.Where(i => !Ground(i) && !Tile(i) && Opaque(i)), true);
                }
                else if (!PerformanceMode && !FieldEnvironment && projectionMatrix.HasValue &&
                    _hasHeightfield)
                {
                    bool Heightfield(int i) => IsTotkGround(_meshes[i].Source);
                    // Only natural surfaces contribute to ground contact. Keep props,
                    // selection highlights and translucent passes out of the material buffers.
                    bool SelectedCliff(VisualModelMesh mesh) => SelectedActors is { Count: > 0 } selected &&
                        PhysicsTool.Core.ShrineSceneAssets.MeshActorIndex(mesh) is {} actor && selected.Contains(actor);
                    bool Under(int i)
                    {
                        var mesh = _meshes[i].Source;
                        if (mesh.Material.Cave != null) return true;
                        if (mesh.Material.Totk is not { IsOot: false, DepthWrite: true } ||
                            !mesh.Name.Contains("Cliff",StringComparison.OrdinalIgnoreCase) ||
                            !Opaque(i) || _meshes[i].NativeTotk) return false;
                        return !SelectedCliff(mesh);
                    }
                    bool contact = _visibleOrder.Any(Under);
                    if (contact)
                    {
                        var target = _groundSurfaces ??= new(gl);
                        uint destination = (uint)gl.GetInteger(GLEnum.FramebufferBinding);
                        try
                        {
                            target.Bind(width, height, sampleable:true, surfaces:true);
                            gl.ClearColor(clear.X, clear.Y, clear.Z, clearAlpha);
                            gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
                            DrawMeshes(_visibleOrder.Where(Under), true);
                            // The painted border belongs to the cliff. Include it in
                            // both material attachments before the terrain samples them.
                            foreach (int i in _sealOrder)
                                if (!excluded.Contains(i) && GroundCoat(_meshes[i].Source) && !SelectedCliff(_meshes[i].Source))
                                    _visibleCoats.Add(i);
                            if (_visibleCoats.Count != 0)
                            {
                                gl.Enable(EnableCap.Blend);
                                gl.DepthMask(false);
                                DrawMeshes(_sealOrder.Where(_visibleCoats.Contains), groundCoat:true);
                                gl.DepthMask(true);
                                gl.Disable(EnableCap.Blend);
                            }
                            target.Present(destination, copyDepth:true);
                        }
                        finally { gl.BindFramebuffer(FramebufferTarget.Framebuffer, destination); }
                    }
                    DrawMeshes(_visibleOrder.Where(Heightfield), true, terrainContact:contact);
                    DrawMeshes(_visibleOrder.Where(i => !Heightfield(i) && Opaque(i) && (!contact || !Under(i))),true);
                }
                else DrawMeshes(_visibleOrder.Where(Opaque), true);
                // The cliff pass replaces the framebuffer. Fill only untouched depth,
                // before water takes its refraction snapshot.
                Matrix4x4 inverse = default;
                bool undergroundPass = false;
                bool lightningPass = false;
                bool weatherPass = false;
                if (!_warming && (ShowSky || TotkSky?.LightningTemple == true) && clearAlpha != 0 && TotkSky is {} sky &&
                    viewMatrix is {} rotation && projectionMatrix is {} projection)
                {
                    rotation.Translation = Vector3.Zero;
                    if (Matrix4x4.Invert(rotation * projection, out inverse))
                    {
                        lightningPass = sky.LightningTemple && !PerformanceMode && eyeOverride.HasValue;
                        weatherPass = sky.Thunderhead != null && !PerformanceMode && eyeOverride.HasValue;
                        if (depths) undergroundPass = !PerformanceMode;
                        else if (ShowSky && sky.Layer != PhysicsTool.Core.TotkSkyLayer.Interior)
                            DrawTotkSky(sky, inverse, keyLight, directIntensity);
                    }
                }
                // Depth-aware seals must sample this camera frame, not last frame's water inputs.
                if (!PerformanceMode && FieldEnvironment) (_field ??= new(gl,_es)).Snapshot(width,height);
                gl.DepthMask(false); gl.Enable(EnableCap.Blend);
                gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
                // A metre-space separation alone falls below depth precision at
                // distance. Constant depth units avoid camera-dependent slope bias.
                gl.Enable(EnableCap.PolygonOffsetFill); gl.PolygonOffset(FieldEnvironment ? 0f : -1f, -2f);
                DrawMeshes(_sealOrder.Where(i => !_visibleCoats.Contains(i)));
                gl.Disable(EnableCap.PolygonOffsetFill);
                if (!PerformanceMode && (HasVisibleWater || FieldEnvironment && _hasBotwRefraction))
                    (_field ??= new(gl, _es)).Snapshot(width, height);
                // Field water is the underlying surface; native foam/refraction
                // overlays stay above it regardless of their mesh-centre order.
                // Draw mesh-aligned currents over the world-space pool they sit on.
                DrawMeshes(_visibleWater
                    .OrderBy(i => _meshes[i].Source.Material.Field?.Flow?.MeshUv != null).ThenByDescending(SceneDepth));
                // Foam can sit on or just below the lake surface. Keep opaque
                // scene depth so that the lake cannot erase its authored coverage.
                if (!PerformanceMode && HasVisibleWater)
                {
                    _field!.Snapshot(width,height);
                    waterSnapshotReady = true;
                }
                // Authored priorities take precedence over camera distance (Ruta foam 20, stream 21).
                int Priority(int index) => FieldEnvironment
                    ? _meshes[index].Source.Material.Botw?.Priority ?? 0
                    : _meshes[index].Source.Material.Totk?.Priority ?? 0;
                DrawMeshes(_visibleTranslucent.OrderBy(Priority).ThenByDescending(SceneDepth));
                if (FieldEnvironment && !_warming && !PerformanceMode && emission && EmissionIntensity>0 &&
                    BotwParticles is { Length:>0 } botwFx && eyeOverride is {} fieldEye && viewMatrix is {} fieldView)
                    DrawBotwParticles(botwFx,camera,fieldEye,fieldView);
                if (!undergroundPass && !lightningPass && !_warming && !PerformanceMode && staticScene && eyeOverride is {} particleEye &&
                    TotkSky?.Particles is {} particles && viewMatrix is {} particleView)
                {
                    // Suspended water can be visible without a pool in frame.
                    // Only take an extra refraction snapshot near an active tap.
                    if (!waterSnapshotReady && (particles.Libraries.ContainsKey(TotkPtcl.SmallTap) ||
                        particles.Libraries.ContainsKey(TotkPtcl.LargeTap)))
                    foreach (var fx in particles.Instances)
                    {
                        if (fx.Bubble is not {} tap) continue;
                        var bubble=tap.Sample(FieldTimeOverride ?? 0,fx.World);
                        if (bubble.Burst>=0 || Vector3.DistanceSquared(particleEye,bubble.Center)>180*180) continue;
                        var clip=Vector4.Transform(new Vector4(bubble.Center,1),camera);
                        if (clip.W<0 || Math.Max(Math.Abs(clip.X),Math.Abs(clip.Y))>clip.W+4*bubble.Radius) continue;
                        (_field ??= new(gl,_es)).Snapshot(width,height);
                        waterSnapshotReady=true;
                        break;
                    }
                    DrawParticles(particles,camera,particleEye,particleView,
                        waterSnapshotReady ? projectionMatrix : null,emission:emission);
                }
                if (!_warming && islands && eyeOverride is {} islandEye && TotkSky?.Effects is {} effects)
                {
                    bool banks = ShowSky && !PerformanceMode && (effects.Clouds.Length > 0 || TotkSky.Particles?.Puffs.Length>0) &&
                        TotkSky.Clouds != null && projectionMatrix is { M34:-1, M44:0 };
                    if (banks && !waterSnapshotReady) (_field ??= new(gl,_es)).Snapshot(width,height);
                    DrawIslandEffects(effects,camera,islandEye,keyLight,projectionMatrix.GetValueOrDefault(),banks ? TotkSky.Clouds : null);
                }
                if (weatherPass && eyeOverride is {} stormEye && TotkSky?.Thunderhead is {} weather)
                {
                    (_field ??= new(gl,_es)).Snapshot(width,height);
                    DrawThunderhead(weather,stormEye,inverse,TotkSky.Clouds);
                }
                if (!_warming && islands && eyeOverride is {} fallEye && TotkSky?.Thunderhead is { Water:not null } outlets)
                    DrawRaimei(outlets,fallEye,camera,weatherPass);
                // Draw local weather against the atmosphere's depth snapshot.
                // Drawing it in the earlier actor pass would fog the near rain twice.
                if (weatherPass && staticScene && eyeOverride is {} rainEye && viewMatrix is {} rainView &&
                    TotkSky is { Thunderhead: { Restored:false } activeStorm, Particles: { StormBank:not null } stormFx })
                    DrawParticles(stormFx,camera,rainEye,rainView,projectionMatrix,weather:activeStorm);
                if (lightningPass && eyeOverride is {} templeEye)
                {
                    (_field ??= new(gl,_es)).Snapshot(width,height);
                    _program = ProgramFor("TotkLightning.frag");
                    gl.UseProgram(_program);
                    M("inverseCamera",inverse);
                    BindDepthsLamps(templeEye,hidden,emission);
                    V("eye",templeEye);
                    int count = 0;
                    if (emission && TotkSky?.Beams is {} rays)
                    foreach (var beam in rays)
                    {
                        Vector3 axis = beam.End-beam.Start;
                        if (axis.LengthSquared() < .001f) continue;
                        V($"beamOrigin[{count}]",beam.Start-templeEye);
                        V($"beamAxis[{count}]",axis);
                        F($"beamRadius[{count}]",beam.Radius);
                        if (++count == 24) break;
                    }
                    I("beamCount",count);
                    I("sceneColor",0);
                    I("sceneDepth",1);
                    DrawAtmosphere(_field.Scene!.ColorTexture,_field.SceneDepthTexture,backgroundOnly:false);
                    if (staticScene && TotkSky?.Particles is {} sandFx && viewMatrix is {} templeView)
                        DrawParticles(sandFx,camera,templeEye,templeView,projectionMatrix,emission ? TotkSky.Beams : null);
                    if (emission) DrawTorches(camera,templeEye,hidden);
                }
                else if (undergroundPass)
                {
                    // Grade all materials together, leaving scene depth intact for overlays.
                    (_field ??= new(gl,_es)).Snapshot(width,height);
                    _program = ProgramFor("TotkDepths.frag");
                    gl.UseProgram(_program);
                    M("inverseCamera", inverse);
                    // Mesh bounds track placement edits even outside the frustum.
                    int roots = 0;
                    if (!PerformanceMode && eyeOverride is {} eye)
                    {
                        foreach (int i in _lightrootCores)
                        {
                            if (hidden.Contains(i)) continue;
                            var core = _meshes[i];
                            var offset = (core.Minimum + core.Maximum) * .5f - eye;
                            if (offset.LengthSquared() > 900 * 900) continue;
                            V($"rootOffset[{roots}]", offset);
                            if (++roots == 8) break;
                        }
                    }
                    I("rootCount", roots);
                    // The green authentication light sits at the mark, not
                    // the large amber core above it. Follow preview edits.
                    int marks = 0;
                    if (emission && !PerformanceMode && eyeOverride is {} markEye && TotkSky?.Particles is {} effectsAtRoots)
                    foreach (var point in effectsAtRoots.RootMarks)
                    {
                        var delta=point-markEye;
                        if (delta.LengthSquared()>95*95) continue;
                        V($"markOffset[{marks}]",delta);
                        if (++marks==8) break;
                    }
                    I("markCount",marks);
                    int panels = 0;
                    if (emission && !PerformanceMode && eyeOverride is {} observerEye)
                    foreach (int index in _arenaLights)
                    {
                        if (hidden.Contains(index)) continue;
                        var panel = _meshes[index];
                        var offset = (panel.Minimum+panel.Maximum)*.5f-observerEye;
                        if (offset.LengthSquared() > 160*160) continue;
                        V($"panelOffset[{panels}]",offset);
                        if (++panels == 4) break;
                    }
                    I("panelCount",panels);
                    BindDepthsLamps(eyeOverride,hidden,emission);
                    BindLava(eyeOverride,hidden,emission);
                    I("sceneColor", 0);
                    I("sceneDepth", 1);
                    DrawAtmosphere(_field.Scene!.ColorTexture, _field.SceneDepthTexture, backgroundOnly:false);
                    // Reuse the atmosphere snapshot for soft contacts even in
                    // sections without water. The original depth buffer is intact.
                    if (!PerformanceMode && staticScene && eyeOverride is {} depthsEye &&
                        TotkSky?.Particles is {} undergroundFx && viewMatrix is {} depthsView)
                        DrawParticles(undergroundFx,camera,depthsEye,depthsView,projectionMatrix,emission:emission);
                    if (emission && !PerformanceMode && eyeOverride is {} observer)
                        DrawTorches(camera,observer,hidden);
                }
            }
            else
            {
                gl.DepthFunc(DepthFunction.Less); gl.ColorMask(false, false, false, false);
                DrawMeshes(Enumerable.Range(0, _meshes.Count).Where(i => _meshes[i].Source.Material.Particle == null && _meshes[i].Source.Material.Totk is not { IsTranslucent: true } && _meshes[i].Source.Material.Botw is not { Translucent: true }));
                gl.ColorMask(true, true, true, true); gl.DepthMask(false); gl.DepthFunc(DepthFunction.Lequal);
                gl.Enable(EnableCap.Blend); gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
                if (clearAlpha == 0) gl.BlendFuncSeparate(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha, BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
                DrawMeshes(Enumerable.Range(0, _meshes.Count).OrderBy(i => _meshes[i].Source.Material.Particle != null ? 2 : _meshes[i].Source.Material.Totk is { IsTranslucent: true } || _meshes[i].Source.Material.Botw is { Translucent: true } ? 1 : 0));
            }
        }
        finally
        {
            gl.Disable(EnableCap.PolygonOffsetFill);
            gl.Disable(EnableCap.CullFace);
        }
        if (edgedFaces || HighlightedEdges?.Count > 0)
        {
            gl.Disable(EnableCap.Blend);
            DrawWireframe(excluded, camera, clear, overlay: true, selectedOnly: !edgedFaces);
        }
        gl.DepthMask(true); gl.Disable(EnableCap.Blend); gl.Disable(EnableCap.DepthTest); gl.BindVertexArray(0); gl.UseProgram(0);
        if (_warming && _warmedMeshes.Count == _meshes.Count)
        {
            _warming = false;
            _preparationFence = gl.FenceSync(GLEnum.SyncGpuCommandsComplete, 0u);
            gl.Flush();
        }

        float SceneDepth(int index)
        {
            var mesh = _meshes[index];
            var clip = Vector4.Transform(new Vector4((mesh.Minimum + mesh.Maximum) * .5f, 1), camera);
            return clip.W;
        }

        void DrawMeshes(IEnumerable<int>? drawOrder = null, bool writeDepth = false, bool terrainContact = false, bool captureTerrain = false, bool groundCoat = false)
        {
            // Terrain, sky and snapshot passes may change GL state between lists.
            _program = 0;
            _botwNative.BeginPass();
            _totkNative.BeginPass(staticScene);
            object? lastTotkMaterial = null;
            uint[]? lastTextures = null;
            object? lastBotwMaterial = null;
            GpuMesh? reusableBinding = null;
            bool bindingSelected = false;
            bool gloomBound = false;
            void BindTerrainContact(bool enabled)
            {
                bool valid = enabled && _groundSurfaces != null && projectionMatrix.HasValue;
                I("ptCliffContact",valid ? 1 : 0);
                if (!valid)
                {
                    // Do not sample an attachment while writing the cave underlay.
                    I("ptGroundBase",0); I("ptGroundNormal",0); I("ptGroundDepth",0);
                    return;
                }
                var ground = _groundSurfaces!;
                var projection = projectionMatrix!.Value;
                gl.ActiveTexture(TextureUnit.Texture8); gl.BindTexture(TextureTarget.Texture2D,ground.BaseColor); I("ptGroundBase",8);
                gl.ActiveTexture(TextureUnit.Texture9); gl.BindTexture(TextureTarget.Texture2D,ground.DepthTexture); I("ptGroundDepth",9);
                gl.ActiveTexture(TextureUnit.Texture15); gl.BindTexture(TextureTarget.Texture2D,ground.SurfaceNormal); I("ptGroundNormal",15);
                V("ptEye", eyeOverride ?? Vector3.Zero);
                gl.Uniform2(Location("ptTerrainProjection"),projection.M33,projection.M43);
            }
            IEnumerable<int> order = drawOrder ?? Enumerable.Range(0, _meshes.Count);
            foreach (int index in order)
            {
                if (excluded.Contains(index) || _mapDraws && _draws[index].Follower) continue;
                // Warm every mesh, including those behind the initial camera, without
                // monopolizing the UI/render thread for the whole section.
                if (_warming)
                {
                    if (_warmedMeshes.Contains(index)) continue;
                    if (_warmedMeshes.Count > warmCount && System.Diagnostics.Stopwatch.GetElapsedTime(warmStarted).TotalMilliseconds >= 12) continue;
                    _warmedMeshes.Add(index);
                }
                var gpu = _meshes[index];
                var m = gpu.Source.Material;
                bool selected = SelectedActors is { Count: > 0 } actors && PhysicsTool.Core.ShrineSceneAssets.MeshActorIndex(gpu.Source) is {} actorIndex && actors.Contains(actorIndex);
                // Static placements are already in world space. Adjacent identical bindings
                // can draw a different VAO without re-uploading material and light uniforms.
                if (staticScene && reusableBinding is {} prev && selected == bindingSelected &&
                    ReferenceEquals(prev.Source.Material, m) && ReferenceEquals(prev.Source.Texture, gpu.Source.Texture) &&
                    prev.Source.UseMissingTextureFallback == gpu.Source.UseMissingTextureFallback &&
                    (!PerformanceMode || prev.Source.BaseColor == gpu.Source.BaseColor) &&
                    prev.Textures.AsSpan().SequenceEqual(gpu.Textures))
                {
                    DrawPlacement(index);
                    continue;
                }
                reusableBinding = null;
                bindingSelected = selected;
                if (PhysicsTool.Core.BotwMapMarker.IsMarker(gpu.Source))
                {
                    uint marker = ProgramFor("EditorMarker.frag");
                    if (_program != marker)
                    {
                        _program = marker; gl.UseProgram(marker);
                        M("uMvp", camera); M("uModel", Matrix4x4.Identity);
                        I("albedo", 0); I("linearScene", FieldEnvironment && !PerformanceMode ? 1 : 0);
                    }
                    gl.Disable(EnableCap.CullFace); gl.FrontFace(FrontFaceDirection.Ccw);
                    gl.DepthMask(writeDepth);
                    gl.ActiveTexture(TextureUnit.Texture0); gl.BindTexture(TextureTarget.Texture2D, gpu.Textures[0]);
                    F("selection", selected ? 1 : 0);
                    gl.BindVertexArray(gpu.Vao);
                    gl.DrawElements(PrimitiveType.Triangles, (uint)gpu.Source.Indices.Length, DrawElementsType.UnsignedInt, null);
                    lastBotwMaterial = lastTotkMaterial = null;
                    continue;
                }
                bool heightfield = IsTotkGround(gpu.Source);
                if (m.Cave != null || heightfield)
                {
                    uint programCave = ProgramFor("TotkCave.frag");
                    if (_program != programCave)
                    {
                        _program=programCave; gl.UseProgram(_program);
                        BindFieldShadow(fieldShadows);
                        M("uMvp",camera); M("uModel",Matrix4x4.Identity);
                        for (int t=0;t<8;t++) I("layers["+t+"]",t);
                        // Distinct units even for caves: mixed sampler types cannot alias.
                        I("terrainNodes",10); I("terrainColor",11); I("terrainDetail",12); I("terrainLookup",13);
                        I("liveTerrain",_totkTerrain == null ? 0 : 1);
                        I("underground", depths ? 1 : 0);
                        if (_totkTerrain is {} terrainGpu)
                        {
                            terrainGpu.Bind();
                            var origin = terrainGpu.Surface.Origin;
                            gl.Uniform2(Location("terrainOrigin"),origin.X,origin.Y);
                        }
                        V("light",keyLight); F("ambient",ambientIntensity); F("direct",directIntensity); F("brightness",brightness);
                    }
                    I("heightfield",heightfield ? 1 : 0);
                    // Heightfields only use layer zero; reuse two of the unused
                    // projection slots without adding more fragment samplers.
                    if (heightfield && !gloomBound)
                    {
                        bool gloom = depths && !PerformanceMode && TotkSky is { Gloom: not null, Veins: not null };
                        I("hasGloom",gloom ? 1 : 0);
                        if (gloom)
                        {
                            gl.ActiveTexture(TextureUnit.Texture6);
                            gl.BindTexture(TextureTarget.Texture2D,UploadTexture(TotkSky!.Veins!));
                            gl.ActiveTexture(TextureUnit.Texture7);
                            gl.BindTexture(TextureTarget.Texture2D,UploadTexture(TotkSky.Gloom!));
                            F("gloomTime", FieldTimeOverride ?? 0);
                        }
                        gloomBound = true;
                    }
                    BindTerrainContact(heightfield && terrainContact);
                    if (gpu.CaveSlices is {} slices)
                    {
                        fixed (int* p = slices) gl.Uniform1(Location("caveSlices[0]"),(uint)slices.Length,p);
                    }
                    int available=0;
                    for(int t=0;t<(m.Cave?.Textures.Length ?? 1);t++)
                    {
                        if (gpu.Textures[t] == 0) continue;
                        gl.ActiveTexture(TextureUnit.Texture0+t); gl.BindTexture(TextureTarget.Texture2D,gpu.Textures[t]);
                        available|=1<<t;
                    }
                    I("available",available);
                    gl.ActiveTexture(TextureUnit.Texture0); gl.Disable(EnableCap.CullFace); gl.DepthMask(writeDepth);
                    gl.BindVertexArray(gpu.Vao); gl.DrawElements(PrimitiveType.Triangles,(uint)gpu.Source.Indices.Length,DrawElementsType.UnsignedInt,null);
                    lastBotwMaterial=lastTotkMaterial=null;
                    continue;
                }
                if (PerformanceMode)
                {
                    var ground = m.Field is { Water: false, Grid: not null } ? m.Field.Surface : null;
                    var nativeRock = m.Botw;
                    int layer = -1;
                    if (_mapTerrain != null && nativeRock?.Options.GetValueOrDefault("uking_sampler_use_array") == 1 &&
                        nativeRock.Options.GetValueOrDefault("uking_texture_array_texture0", -1) == 0 &&
                        nativeRock.Parameters.GetValueOrDefault("texture_array_index0") is [var slice, ..] && float.IsFinite(slice))
                        layer = Math.Clamp((int)MathF.Round(slice), 0, _mapTerrain.Albedo.Layers - 1);
                    if (ground != null || layer >= 0)
                    {
                        uint terrainProgram = ProgramFor("MapLiteTerrain.frag");
                        if (_program != terrainProgram)
                        {
                            _program = terrainProgram; gl.UseProgram(_program);
                            M("uMvp",camera); M("uModel",Matrix4x4.Identity);
                            I("atlas",0); I("grid",1); V("light",keyLight); F("direct",directIntensity);
                        }
                        (_field ??= new(gl,_es)).BindLiteTerrain(_program, ground ?? _mapTerrain!, ground == null ? null : m.Field!.Grid);
                        I("rockLayer",layer); F("selection",selected ? 1 : 0);
                        gl.DepthMask(writeDepth);
                        DrawPlacement(index);
                        continue;
                    }
                    var p = ProgramFor("MapLite.frag");
                    if (_program != p)
                    {
                        _program = p; gl.UseProgram(p);
                        M("uMvp", camera); M("uModel", Matrix4x4.Identity);
                        I("albedo", 0); I("foliageMask", 1); V("light", keyLight); F("direct", directIntensity);
                        gl.ActiveTexture(TextureUnit.Texture0);
                    }
                    gl.DepthMask(writeDepth);
                    gl.BindTexture(TextureTarget.Texture2D, gpu.Textures[0]);
                    I("textured", gpu.Textures[0] == 0 ? 0 : 1);
                    int molten=m.Totk?.Integers.GetValueOrDefault("totkLava") ?? 0;
                    I("surface", molten>0 ? (molten is 2 or 3 ? 5 : 4) :
                        m.Field is { SludgePreview:true } ? 3 : m.Field is { Water: true } ? 2 : m.Field != null ? 1 : 0);
                    bool cutout = m.Botw is {} native ? native.Options.GetValueOrDefault("gsys_alpha_test_enable") == 1 :
                        m.Totk?.Integers.GetValueOrDefault("totkAlphaTestEnabled") == 1 || gpu.Source.Texture?.AlphaMode == VisualModelAlphaMode.Cutout;
                    if (gpu.Textures[1] != 0)
                    {
                        gl.ActiveTexture(TextureUnit.Texture1);
                        gl.BindTexture(TextureTarget.Texture2D, gpu.Textures[1]);
                        gl.ActiveTexture(TextureUnit.Texture0);
                    }
                    I("cutout", gpu.Textures[1] != 0 ? 2 : cutout ? 1 : 0);
                    F("selection", selected ? 1 : 0);
                    var color = gpu.Source.BaseColor;
                    I("translucent", writeDepth ? 0 : 1);
                    if (m.Botw?.Parameters.GetValueOrDefault("const_color0") is [var cr, var cg, var cb, _]
                        && m.Botw.Options.GetValueOrDefault("uking_albedo_color") == 200
                        && m.Botw.Options.GetValueOrDefault("uking_color0_B") == 100)
                        color *= new Vector4(MathF.Sqrt(Math.Max(0, cr)), MathF.Sqrt(Math.Max(0, cg)), MathF.Sqrt(Math.Max(0, cb)), 1);
                    gl.Uniform4(Location("tint"), color.X, color.Y, color.Z, color.W);
                    if (m.Field == null) reusableBinding = gpu;
                    DrawPlacement(index);
                    continue;
                }
                if (m.Botw == null || m.Totk != null) lastBotwMaterial = null;
                if (m.Field is {} field)
                {
                    gl.DepthMask(!field.Water || writeDepth);gl.Disable(EnableCap.CullFace);
                    // The Sky framebuffer is composited again by the viewport. Keep
                    // opaque scenery opaque under overlapping water and spray.
                    if (islands) gl.BlendFuncSeparate(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha, BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
                    else gl.BlendFunc(BlendingFactor.SrcAlpha,BlendingFactor.OneMinusSrcAlpha);
                    (_field ??= new(gl,_es)).Bind(field,camera,viewMatrix??Matrix4x4.Identity,eyeOverride??Vector3.Zero,width,height,FieldTimeOverride??(float)(System.Diagnostics.Stopwatch.GetTimestamp()/(double)System.Diagnostics.Stopwatch.Frequency%4096),_mapSky ??= new(gl,_es),keyLight,(environment??BotwMapSky.Lighting).Direct*directIntensity,brightness,directIntensity,projectionMatrix,terrainContact,captureTerrain,gpu.Textures[0],gpu.Textures[2],selected,fieldShadows ? _fieldShadow : null,
                        skyPool: islands, coldPool: field.ColdWater);
                    DrawPlacement(index);
                    _program = 0;
                    lastTotkMaterial = lastBotwMaterial = null;
                    continue;
                }
                if (staticScene)
                    // The Time stone's translucent shell must occlude its back glow.
                    gl.DepthMask(writeDepth && (m.Totk?.DepthWrite ?? true) || LavaBody(m.Totk) ||
                        m.Totk is { DepthWrite:true } gem && gem.Integers.GetValueOrDefault("totkSpiritSurface")==17);
                if (staticScene || m.Totk is { IsOot: false })
                {
                    if (m.Totk?.DisplayFace is "front" or "back")
                    {
                        gl.Enable(EnableCap.CullFace); gl.FrontFace(FrontFaceDirection.Ccw);
                        gl.CullFace(m.Totk.DisplayFace == "front" ? TriangleFace.Back : TriangleFace.Front);
                    }
                    else gl.Disable(EnableCap.CullFace);
                }
                if (groundCoat)
                    gl.BlendFuncSeparate(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha, BlendingFactor.Zero, BlendingFactor.One);
                else if (m.Totk is { IsOot: true }) gl.BlendFunc(m.Totk.Additive ? BlendingFactor.One : BlendingFactor.SrcAlpha,
                    m.Totk.Additive ? BlendingFactor.One : BlendingFactor.OneMinusSrcAlpha);
                else if (clearAlpha == 0 || islands) gl.BlendFuncSeparate(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha, BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
                else gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
                if (m.Particle is { } particle)
                {
                    if (particle.Alpha <= 0) continue;
                    _program = ProgramFor("BotwParticle.frag"); gl.UseProgram(_program);
                    M("uMvp", camera); M("uModel", Matrix4x4.Identity);
                    gl.Disable(EnableCap.CullFace);
                    void Four(string name, Vector4 value) => gl.Uniform4(Location(name), value.X, value.Y, value.Z, value.W);
                    Four("uParticleColor0", particle.Color0); Four("uParticleColor1", particle.Color1);
                    Four("uTexture1Srt", particle.Texture1Srt); F("uParticleAlpha", particle.Alpha);
                    for (int t = 0; t < 2; t++)
                    {
                        gl.ActiveTexture((TextureUnit)((int)TextureUnit.Texture0 + t));
                        gl.BindTexture(TextureTarget.Texture2D, gpu.Textures[t]); I(t == 0 ? "uMask" : "uNoise", t);
                    }
                    gl.BindVertexArray(gpu.Vao); gl.DrawElements(PrimitiveType.Triangles, (uint)gpu.Source.Indices.Length, DrawElementsType.UnsignedInt, null);
                    lastTotkMaterial = null; LastMaterialUpdates++;
                    continue;
                }
                if (m.Totk is {} nativeTotk && (staticScene ? gpu.NativeTotk : TotkShaderSource.Supports(nativeTotk)))
                {
                    if (nativeTotk.DisplayFace is "front" or "back")
                    {
                        gl.Enable(EnableCap.CullFace); gl.FrontFace(FrontFaceDirection.Ccw);
                        gl.CullFace(nativeTotk.DisplayFace == "front" ? TriangleFace.Back : TriangleFace.Front);
                    }
                    else gl.Disable(EnableCap.CullFace);
                    _program = _totkNative.Bind(_program, nativeTotk, gpu.Textures, camera, direction, (model.BoundsMinimum + model.BoundsMaximum) * .5f,
                        Vector3.Distance(model.BoundsMinimum, model.BoundsMaximum), keyLight, width, height, emission,
                        directIntensity, ambientIntensity, brightness, environment, fieldShadows ? _fieldShadow : shadow, selected);
                    DrawPlacement(index);
                    lastTotkMaterial = lastBotwMaterial = null; reusableBinding = gpu; LastMaterialUpdates++;
                    continue;
                }
                if (m.Botw is {} botw && m.Totk == null)
                {
                    if (FieldEnvironment)
                    {
                        gl.DepthMask(botw.DepthWrite && !botw.IsSeal);
                        if (botw.DepthTest) gl.Enable(EnableCap.DepthTest); else gl.Disable(EnableCap.DepthTest);
                        gl.DepthFunc((DepthFunction)((int)DepthFunction.Never + botw.DepthFunction));
                    }
                    if (botw.DisplayFace is "front" or "back")
                    {
                        gl.Enable(EnableCap.CullFace); gl.FrontFace(FrontFaceDirection.Ccw);
                        gl.CullFace(botw.DisplayFace == "front" ? TriangleFace.Back : TriangleFace.Front);
                    }
                    else gl.Disable(EnableCap.CullFace);
                    if (!staticScene || !ReferenceEquals(lastBotwMaterial, m))
                    {
                        _botwNative.EmissionIntensity = FieldEnvironment ? EmissionIntensity : 1;
                        _program = _botwNative.Bind(_program, botw, gpu.Textures, camera, direction, (model.BoundsMinimum + model.BoundsMaximum) * .5f,
                            Vector3.Distance(model.BoundsMinimum, model.BoundsMaximum), keyLight, width, height, emission, directIntensity, ambientIntensity, brightness, environment, shadow,
                            FieldEnvironment ? _mapSky ??= new(gl,_es) : null,
                            FieldEnvironment && _mapTerrain!=null ? (_field??=new(gl,_es)).Albedo(_mapTerrain) : 0, viewMatrix,
                            FieldEnvironment && _mapTerrain!=null ? (_field??=new(gl,_es)).Detail(_mapTerrain) : 0,
                            FieldEnvironment && !writeDepth ? _field?.Scene : null,
                            FieldTimeOverride ?? (float)(System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency % 4096), projectionMatrix);
                        LastMaterialUpdates++;
                    }
                    _botwNative.Selection(selected);
                    gl.VertexAttrib4(9, 1f, 1f, 1f, 1f);
                    DrawPlacement(index);
                    gl.Disable(EnableCap.CullFace);
                    if (FieldEnvironment) { gl.Enable(EnableCap.DepthTest); gl.DepthFunc(DepthFunction.Lequal); }
                    lastTotkMaterial = null; lastBotwMaterial = m;
                    continue;
                }
                lastBotwMaterial = null;
                var program = ProgramFor(m.Totk is { IsOot: true } ? "OOT.frag" : m.Totk != null ? "TOTK.frag" : m.UseBotwPreviewShader ? "BOTW.frag" : "Model.frag");
                if (_program != program)
                {
                    lastTotkMaterial = null;
                    _program = program; gl.UseProgram(program);
                    if (m.Totk is {} preview)
                    {
                        for (int t = 0; t < 8; t++) I(preview.IsOot ? $"ootTex{t}" : $"Texture{t}", t);
                        V("specLightDirection", keyLight);
                        I("renderVertColor", 1); I("renderDiffuse", 1); I("renderFresnel", 1); I("colorOverride", 0);
                    }
                    F("ptBrightness", brightness);
                    F("ptLinearScene", FieldEnvironment ? 1 : 0);
                    M("uMvp", camera); M("uModel", Matrix4x4.Identity); F("uOpacity", 1);
                    V("uViewDirection", direction); V("uKeyLight", keyLight); V("uFillLight", fillLight);
                    if (m.Totk is { IsOot: false })
                    {
                        I("ptFieldLighting", StageSceneUploads ? 1 : 0);
                        I("ptUnderground", depths ? 1 : 0);
                        I("ptLightningTemple", TotkSky?.LightningTemple == true ? 1 : 0);
                        I("ptIslandWater", islands ? 1 : 0);
                        var banks=PerformanceMode ? null : TotkSky?.Particles?.Libraries;
                        I("ptShrineEffects",banks?.ContainsKey(TotkPtcl.WarpIn)==true ? 2 :
                            banks?.ContainsKey(TotkPtcl.Entrance)==true ? 1 : 0);
                        F("ptMaterialTime",FieldTimeOverride ?? 0);
                        I("ptForestAffected", ForestAffected ? 1 : 0);
                        if (projectionMatrix is { M34: -1, M44: 0 } perspective)
                            gl.Uniform2(Location("ptKorokProjection"), perspective.M33, perspective.M43);
                        else gl.Uniform2(Location("ptKorokProjection"), 0f, 0f);
                        BindFieldShadow(fieldShadows);
                        F("ptFieldAmbient", ambientIntensity);
                        F("ptFieldSun", directIntensity);
                        bool soften = waterSnapshotReady && projectionMatrix.HasValue && _field!.SceneDepthTexture != 0;
                        I("ptSoftFoam",soften ? 1 : 0);
                        if (soften)
                        {
                            var projection = projectionMatrix!.Value;
                            gl.ActiveTexture(TextureUnit.Texture8);
                            gl.BindTexture(TextureTarget.Texture2D,_field!.SceneDepthTexture);
                            I("ptFoamDepth",8);
                            gl.Uniform2(Location("ptFoamProjection"),projection.M33,projection.M43);
                        }
                    }
                    var center = (model.BoundsMinimum + model.BoundsMaximum) * .5f;
                    var eye = eyeOverride ?? center + direction * Math.Max(1, Vector3.Distance(model.BoundsMinimum, model.BoundsMaximum) * 2);
                    V("cameraPosition", eye); M("ootView", Matrix4x4.CreateLookAt(eye, center, Math.Abs(direction.Y) > .99f ? Vector3.UnitZ : Vector3.UnitY));
                }
                F("ptSelected", selected ? 1 : 0);
                if (m.Totk is { } totk)
                {
                    int cascade = totk.Integers.GetValueOrDefault("totkSkyCascade");
                    if (cascade == 1 || islands && cascade is 3 or 5)
                        F("ptWaterline", CascadeWaterline(gpu,hidden));
                    if (totk.Integers.GetValueOrDefault("totkWhirlpool") != 0)
                        V("ptWhirlCenter",(gpu.Minimum + gpu.Maximum)*.5f);
                    if (!ReferenceEquals(lastTotkMaterial, m))
                    {
                        if (!totk.IsOot) I("ptGroundCoat",groundCoat ? 1 : 0);
                        LastMaterialUpdates++;
                        I("useNormalMap", m.UseNormal ? 1 : 0);
                        I("renderSpecular", m.UseSpm ? 1 : 0);
                        BindParameters(totk, emission);
                        for (int t = 0; t < 8; t++)
                        {
                            if (lastTotkMaterial != null && lastTextures![t] == gpu.Textures[t]) continue;
                            gl.ActiveTexture((TextureUnit)((int)TextureUnit.Texture0 + t));
                            gl.BindTexture(TextureTarget.Texture2D, gpu.Textures[t]);
                        }
                        lastTextures = gpu.Textures;
                        lastTotkMaterial = m;
                    }
                    if (writeDepth && totk.Integers.GetValueOrDefault("totkWhirlpool") == 0) reusableBinding = gpu;
                    // At grazing angles the front lip of the funnel hides its
                    // throat. Resolve self-occlusion before blending over the lake.
                    if (staticScene && !writeDepth && totk.Integers.GetValueOrDefault("totkWhirlpool") != 0)
                    {
                        gl.ColorMask(false, false, false, false);
                        gl.DepthMask(true);
                        DrawPlacement(index);
                        gl.DepthMask(false);
                        gl.ColorMask(true, true, true, true);
                    }
                    DrawPlacement(index);
                    continue;
                }
                reusableBinding = gpu;
                string[] sampler = ["uTexture", "uSpecularTexture", "uNormalTexture", "uAmbientOcclusionTexture", "uAuxiliaryTexture", "uEyeGlintTexture"];
                string[] uses = ["uUseTexture", "uUseSpecularTexture", "uUseNormalTexture", "uUseAmbientOcclusionTexture", "uUseAuxiliaryTexture", "uUseEyeGlintTexture"];
                bool[] enabled = [m.UseAlbedo || gpu.Source.Texture == null && gpu.Source.UseMissingTextureFallback, m.UseSpm, m.UseNormal, m.UseAmbientOcclusion, m.UseAuxiliary, m.UseEyeGlint];
                for (int t = 0; t < 6; t++) { gl.ActiveTexture((TextureUnit)((int)TextureUnit.Texture0 + t)); gl.BindTexture(TextureTarget.Texture2D, gpu.Textures[t]); I(sampler[t], t); I(uses[t], enabled[t] && gpu.Textures[t] != 0 ? 1 : 0); }
                gl.Uniform4(Location("uColor"), m.Tint.X, m.Tint.Y, m.Tint.Z, m.Tint.W);
                I("uAlphaMode", (int)(gpu.Source.Texture?.AlphaMode ?? VisualModelAlphaMode.Opaque));
                I("uShaderModel", (int)m.ShaderModel); I("uMetalChannel", (int)m.MetalChannel); I("uSmoothnessChannel", (int)m.SmoothnessChannel);
                F("uMetalScale", m.MetalScale); F("uSmoothnessScale", m.SmoothnessScale); F("uNormalStrength", m.NormalStrength);
                F("uAmbientOcclusionStrength", m.AmbientOcclusionStrength); F("uAuxiliaryStrength", m.AuxiliaryStrength); F("uEyeGlintStrength", m.EyeGlintStrength);
                gl.BindVertexArray(gpu.Vao); gl.DrawElements(PrimitiveType.Triangles, (uint)gpu.Source.Indices.Length, DrawElementsType.UnsignedInt, null);
            }
        }
    }

    private static bool IsTotkGround(VisualModelMesh mesh) =>
        mesh.Name.StartsWith("terrain:MainField/", StringComparison.Ordinal) ||
        mesh.Name.StartsWith("terrain:MinusField/", StringComparison.Ordinal);

    private void DrawTotkSky(PhysicsTool.Core.TotkSkyAssets sky, Matrix4x4 inverse, Vector3 light, float intensity)
    {
        var gl = _gl;
        uint sun = sky.Sun == null ? 0 : UploadTexture(sky.Sun);
        uint clouds = PerformanceMode || sky.Clouds == null ? 0 : UploadTexture(sky.Clouds);
        _program = ProgramFor("TotkSky.frag");
        gl.UseProgram(_program);
        M("inverseCamera", inverse);
        V("sunDirection", light);
        F("direct", intensity);
        I("islands", sky.Layer == PhysicsTool.Core.TotkSkyLayer.Islands ? 1 : 0);
        I("windStorm", sky.WindStorm ? 1 : 0);
        F("stormTime", FieldTimeOverride ?? 0);
        I("hasClouds", clouds != 0 ? 1 : 0);
        I("hasSun", sun != 0 ? 1 : 0);
        I("cloudPattern", 1);
        I("sunImage", 0);
        DrawAtmosphere(sun, clouds, backgroundOnly:true);
    }

    private void DrawIslandEffects(PhysicsTool.Core.IslandEffects effects, Matrix4x4 camera, Vector3 eye,
        Vector3 sun, Matrix4x4 projection, VisualModelTexture? pattern)
    {
        if (pattern == null && effects.Rings.Length == 0) return;
        var gl = _gl;
        if (_skyVao == 0) _skyVao = gl.GenVertexArray();
        gl.BindVertexArray(_skyVao);
        gl.DepthMask(false);
        gl.Enable(EnableCap.Blend);
        gl.BlendFuncSeparate(BlendingFactor.SrcAlpha,BlendingFactor.OneMinusSrcAlpha,BlendingFactor.One,BlendingFactor.OneMinusSrcAlpha);
        gl.Enable(EnableCap.DepthTest);
        gl.Disable(EnableCap.CullFace);
        var particles=PerformanceMode ? null : TotkSky?.Particles;
        var layers=particles?.IslandLayers;
        var dust=layers?.GetValueOrDefault(TotkPtcl.Kind.HoopDust);
        void Map(string name,int unit,VisualModelTexture? texture,TotkPtcl.Animation? path=null)
        {
            gl.ActiveTexture(TextureUnit.Texture0+unit);
            gl.BindTexture(TextureTarget.Texture2D,path!=null ? ParticlePath(path) : texture!=null ? UploadTexture(texture) : 0);
            I(name,unit);
        }
        if (effects.Rings.Length != 0)
        {
            Bind("TotkDive.frag");
            var band=layers?.GetValueOrDefault(TotkPtcl.Kind.Hoop);
            var finish=layers?.GetValueOrDefault(TotkPtcl.Kind.FinishScript);
            I("hasBand",band?.Noise!=null ? 1 : 0);
            I("hasLetters",finish!=null ? 1 : 0);
            Map("bandMask",0,band?.Noise);
            Map("bandNoise",1,band?.Image);
            Map("letters",2,finish?.Image);
            Map("dustPath",3,null,dust?.Path);
            Map("dustImage",4,dust?.Image);
            I("dustCount",dust?.Count ?? 1);
            F("dustSize",dust?.Scale.X ?? 0);
            F("dustLife",dust?.Life ?? 1);
            Batch(true);
        }
        if (pattern != null && _field!.SceneDepthTexture != 0)
        {
            Bind("TotkClouds.frag");
            V("sun",sun);
            gl.Uniform2(Location("projection"),projection.M33,projection.M43);
            gl.ActiveTexture(TextureUnit.Texture1);
            gl.BindTexture(TextureTarget.Texture2D,_field.SceneDepthTexture);
            I("sceneDepth",1);
            gl.ActiveTexture(TextureUnit.Texture0);
            gl.BindTexture(TextureTarget.Texture2D,UploadTexture(pattern));
            I("cloudPattern",0);
            int count = Math.Min(32,effects.Zones.Length);
            I("zoneCount",count);
            for (int i=0; i<count; i++)
            {
                M($"zone[{i}]",effects.Zones[i].Local);
                F($"strength[{i}]",effects.Zones[i].Strength);
            }
            // Rasterize only box exits. The shader clips the ray to scene depth,
            // including when the camera starts inside the cloud.
            gl.Disable(EnableCap.DepthTest);
            gl.Enable(EnableCap.CullFace);
            gl.FrontFace(FrontFaceDirection.Ccw);
            gl.CullFace(TriangleFace.Front);
            I("impostor",0);
            Batch(false);
            gl.CullFace(TriangleFace.Back);
            gl.Disable(EnableCap.CullFace);
            gl.Enable(EnableCap.DepthTest);
            if (layers?.GetValueOrDefault(TotkPtcl.Kind.CloudPuff) is { Noise: {} cloud, Path: { Width:256, Height:>=13 } path } material &&
                particles?.Puffs is { Length:>0 })
            {
                I("impostor",1);
                Map("cloudImage",2,cloud);
                Map("cloudMotion",3,null,path);
                Map("cloudDetail",4,material.Image);
                Batch(false,true);
            }
        }
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.Disable(EnableCap.Blend);
        gl.DepthMask(true);
        gl.BindVertexArray(0);
        _program = 0;

        void Bind(string fragment)
        {
            _program = ProgramFor(fragment);
            gl.UseProgram(_program);
            M("camera",camera);
            V("eye",eye);
            F("time",FieldTimeOverride ?? 0);
        }

        void Batch(bool dive,bool puff=false)
        {
            var puffs=particles?.Puffs;
            int total = puff ? puffs!.Length : dive ? effects.Rings.Length : effects.Clouds.Length;
            // Sort an index buffer, never the shared scene or its placement data.
            Span<int> order = total <= 128 ? stackalloc int[total] : new int[total];
            Span<float> distances = total <= 128 ? stackalloc float[total] : new float[total];
            for (int i=0; i<total; i++)
            {
                order[i] = i;
                distances[i] = -Vector3.DistanceSquared(eye,puff ? puffs![i].Center :
                    (dive ? effects.Rings[i].Transform : effects.Clouds[i].Transform).Translation);
            }
            distances.Sort(order);
            Matrix4x4* transforms = stackalloc Matrix4x4[32];
            Vector2* settings = stackalloc Vector2[32];
            for (int start=0; start<total; start+=32)
            {
                uint count = (uint)Math.Min(32,total-start);
                for (int j=0; j<count; j++)
                {
                    int i = order[start+j];
                    if (puff)
                    {
                        var item=puffs![i];
                        transforms[j]=Matrix4x4.CreateScale(item.Size.X,item.Size.Y,1);
                        transforms[j].Translation=item.Center;
                        settings[j]=new(item.Phase,item.Life);
                    }
                    else if (dive)
                    {
                        var ring = effects.Rings[i];
                        transforms[j] = ring.Transform;
                        settings[j] = new(ring.Speed * (MathF.PI/180), ring.Finish ? 1 : 0);
                    }
                    else
                    {
                        var cloud = effects.Clouds[i];
                        transforms[j] = cloud.Transform;
                        settings[j] = new(cloud.Single ? 1 : 0, cloud.Transform.GetDeterminant() < 0 ? -1 : 1);
                    }
                }
                gl.UniformMatrix4(Location("placement[0]"),count,false,(float*)transforms);
                gl.Uniform2(Location("settings[0]"),count,(float*)settings);
                if (dive)
                {
                    I("dustPass",0);
                    gl.DrawArraysInstanced(PrimitiveType.TriangleStrip,0,4,count);
                    if (dust?.Path!=null && distances[start+(int)count-1]>-360*360)
                    {
                        I("dustPass",1);
                        gl.DrawArraysInstanced(PrimitiveType.TriangleStrip,0,4,count*(uint)dust.Count);
                    }
                }
                else if (puff) gl.DrawArraysInstanced(PrimitiveType.TriangleFan,0,14,count);
                else gl.DrawArraysInstanced(PrimitiveType.Triangles,0,36,count);
            }
        }
    }

    private void DrawThunderhead(PhysicsTool.Core.ThunderheadWeather weather, Vector3 eye, Matrix4x4 inverse, VisualModelTexture? clouds)
    {
        var gl = _gl;
        _program = ProgramFor("TotkThunderhead.frag");
        gl.UseProgram(_program);
        M("inverseCamera",inverse);
        V("eye",eye);
        I("sceneColor",0);
        I("sceneDepth",1);
        gl.ActiveTexture(TextureUnit.Texture2);
        gl.BindTexture(TextureTarget.Texture2D, clouds == null ? 0 : UploadTexture(clouds));
        I("cloudPattern",2);
        I("hasClouds", clouds == null ? 0 : 1);
        I("restored",weather.Restored ? 1 : 0);
        int volumes = Math.Min(weather.CloudVolumes.Length,2);
        I("volumeCount",volumes);
        for (int i=0; i<volumes; i++) M($"cloudSpace[{i}]",weather.CloudVolumes[i]);
        float time = FieldTimeOverride ?? 0;
        F("time",time);
        F("rainAmount",weather.RainAt(eye));
        var strike=weather.StrikeAt(time);
        if (strike is {} hit) V("target",hit-eye);
        F("strikeFlash",strike!=null && TotkSky?.Particles?.StormBank!=null ? StrikeFlash(time) : 0);
        DrawAtmosphere(_field!.Scene!.ColorTexture,_field.SceneDepthTexture,backgroundOnly:false);
    }

    private void DrawRaimei(PhysicsTool.Core.ThunderheadWeather weather, Vector3 eye, Matrix4x4 camera, bool atmosphere)
    {
        var gl = _gl;
        if (_skyVao == 0) _skyVao = gl.GenVertexArray();
        _program = ProgramFor("TotkRaimei.frag");
        gl.UseProgram(_program);
        M("camera",camera);
        V("eye",eye);
        F("time",FieldTimeOverride ?? 0);
        I("storm",atmosphere && !weather.Restored ? 1 : 0);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D,UploadTexture(weather.Water!));
        I("ribbons",0);
        gl.BindVertexArray(_skyVao);
        gl.Enable(EnableCap.DepthTest);
        gl.Disable(EnableCap.CullFace);
        gl.DepthMask(false);
        gl.Enable(EnableCap.Blend);
        gl.BlendFuncSeparate(BlendingFactor.SrcAlpha,BlendingFactor.OneMinusSrcAlpha,BlendingFactor.One,BlendingFactor.OneMinusSrcAlpha);
        Batch(weather.Outlets,false);
        Batch(weather.Splashes,true);
        gl.Disable(EnableCap.Blend);
        gl.DepthMask(true);
        gl.BindVertexArray(0);
        _program = 0;

        void Batch(Matrix4x4[] transforms, bool spray)
        {
            I("spray",spray ? 1 : 0);
            for (int start=0; start<transforms.Length; start+=32)
            {
                uint count=(uint)Math.Min(32,transforms.Length-start);
                fixed (Matrix4x4* data = &transforms[start])
                    gl.UniformMatrix4(Location("outlet[0]"),count,false,(float*)data);
                // Three joined strips across the curved sheet or sixteen spray quads.
                gl.DrawArraysInstanced(PrimitiveType.TriangleStrip,0,spray ? 4u : 66u,count*(spray ? 16u : 3u));
            }
        }
    }

    private void DrawAtmosphere(uint first, uint second, bool backgroundOnly)
    {
        var gl = _gl;
        if (_skyVao == 0) _skyVao = gl.GenVertexArray();
        gl.ActiveTexture(TextureUnit.Texture1);
        gl.BindTexture(TextureTarget.Texture2D, second);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, first);
        if (backgroundOnly) gl.Enable(EnableCap.DepthTest);
        else gl.Disable(EnableCap.DepthTest);
        gl.DepthFunc(DepthFunction.Lequal);
        gl.DepthMask(false);
        gl.Disable(EnableCap.Blend);
        gl.Disable(EnableCap.CullFace);
        gl.BindVertexArray(_skyVao);
        gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
        gl.BindVertexArray(0);
        gl.Enable(EnableCap.DepthTest);
        gl.DepthMask(true);
        _program = 0;
    }

    internal static bool GroundCoat(VisualModelMesh mesh) =>
        mesh.Material.Totk is { IsSeal:true, IsTranslucent:true, DepthWrite:false } mat &&
        mat.Integers.GetValueOrDefault("totkVertexCoverage") == 1 &&
        mesh.Texture?.Name == "MaterialAlb" && mesh.NormalTexture?.Name == "MaterialCmb" &&
        mesh.Name.Contains("Cliff",StringComparison.OrdinalIgnoreCase) && !TotkShaderSource.Supports(mat);

    internal static bool SceneSeal(VisualModelMesh mesh) => mesh.Material.Totk?.IsSeal == true || mesh.Material.Botw?.IsSeal == true;
    internal static bool SceneTranslucent(VisualModelMesh mesh) => mesh.Material.Field is { Water: true } || mesh.Material.Particle != null || mesh.Material.Cave == null && (mesh.Material.Totk?.IsTranslucent ?? mesh.Material.Botw?.Translucent
        ?? (mesh.Texture?.AlphaMode == VisualModelAlphaMode.Blend || mesh.Material.Tint.W < 1));

    private void PrepareFieldShadow(Vector3 eye, Vector3 sun, ISet<int> hidden, int width, int height)
    {
        if (_shadowValid && _shadowSun == sun && Vector3.DistanceSquared(_shadowEye,eye) < 16*16 &&
            _shadowHidden.SetEquals(hidden)) return;

        _shadowValid = false;
        var gl = _gl;
        var target = _fieldShadow ??= new IconShadowMap(gl);
        int framebuffer = gl.GetInteger(GLEnum.FramebufferBinding);
        try
        {
            target.BeginField(eye,sun);
            gl.Enable(EnableCap.PolygonOffsetFill);
            gl.PolygonOffset(1.5f,2f);
            // The constant-colour program only needs position; colour writes are disabled.
            _program = ProgramFor("Wireframe.frag");
            gl.UseProgram(_program);
            M("uMvp",target.Camera);
            M("uModel",Matrix4x4.Identity);
            for (int i=0; i<_meshes.Count; i++)
            {
                var mesh = _meshes[i];
                var source = mesh.Source;
                // Do not turn cutout vegetation, invisible markers or effect cards into solid blockers.
                if (hidden.Contains(i) || Outside(mesh,target.Camera) || SceneTranslucent(source) || SceneSeal(source) ||
                    PhysicsTool.Core.BotwMapMarker.IsMarker(source) || source.Material.Totk is { DepthWrite:false } ||
                    source.Material.Totk?.Integers.GetValueOrDefault("totkAlphaTestEnabled") == 1) continue;
                gl.BindVertexArray(mesh.Vao);
                gl.DrawElements(PrimitiveType.Triangles,(uint)source.Indices.Length,DrawElementsType.UnsignedInt,null);
            }
            _shadowHidden.Clear();
            _shadowHidden.UnionWith(hidden);
            _shadowEye = eye;
            _shadowSun = sun;
            _shadowValid = true;
            FieldShadowPasses++;
        }
        finally
        {
            gl.Disable(EnableCap.PolygonOffsetFill);
            gl.BindFramebuffer(FramebufferTarget.Framebuffer,(uint)framebuffer);
            gl.Viewport(0,0,(uint)width,(uint)height);
            gl.ColorMask(true,true,true,true);
            gl.DepthFunc(DepthFunction.Lequal);
        }
    }

    private void BindFieldShadow(bool enabled)
    {
        // 0-7: material, 8-9: contacts, 10-13: terrain arrays.
        I("ptSunDepth",14);
        I("ptSunEnabled",enabled ? 1 : 0);
        if (!enabled) return;
        _gl.ActiveTexture(TextureUnit.Texture14);
        _gl.BindTexture(TextureTarget.Texture2DArray,_fieldShadow!.Texture);
        M("ptSunCamera",_fieldShadow.Camera);
    }

    private void DrawWireframe(ISet<int> hidden, Matrix4x4 camera, Vector3 background, bool overlay = false, bool selectedOnly = false)
    {
        var gl = _gl;
        _program = ProgramFor("Wireframe.frag");
        gl.UseProgram(_program);
        M("uMvp", camera);
        M("uModel", Matrix4x4.Identity);
        var normalColor = overlay ? new Vector3(.06f, .08f, .1f) :
            background.X > .5f ? new Vector3(.2f, .38f, .34f) : new Vector3(.55f, .75f, .7f);
        V("uWireColor", normalColor);
        bool gold = false;
        gl.DepthFunc(DepthFunction.Lequal);

        for (var index = 0; index < _meshes.Count; index++)
        {
            if (hidden.Contains(index)) continue;
            bool selected = HighlightedEdges?.Contains(index) == true;
            if (selectedOnly && !selected) continue;
            if (gold != selected) { gold = selected; V("uWireColor", gold ? new Vector3(1,.843f,0) : normalColor); }
            var gpu = _meshes[index];
            gl.BindVertexArray(gpu.Vao);
            if (gpu.WireEbo == 0)
            {
                // Cache topology separately from the vertex buffer so animation
                // updates reuse the same edges on desktop OpenGL and OpenGL ES.
                var edges = ModelWireframe.Edges(gpu.Source.Indices);
                gpu = gpu with { WireEbo = gl.GenBuffer(), WireIndexCount = edges.Length };
                _meshes[index] = gpu;
                gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, gpu.WireEbo);
                fixed (uint* data = edges)
                    gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(edges.Length * sizeof(uint)), data, BufferUsageARB.StaticDraw);
            }
            else gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, gpu.WireEbo);

            gl.DrawElements(PrimitiveType.Lines, (uint)gpu.WireIndexCount, DrawElementsType.UnsignedInt, null);
            gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, gpu.Ebo);
        }

        gl.Disable(EnableCap.DepthTest);
        gl.BindVertexArray(0);
        gl.UseProgram(0);
    }

    internal static int[] ReusableMeshIndices(IReadOnlyList<VisualModelMesh> previous, IReadOnlyList<VisualModelMesh> next)
    {
        // Walk backwards so duplicate placements reuse their buffers in original order.
        var first = new Dictionary<VisualModelMesh, int>(previous.Count, ReferenceEqualityComparer.Instance);
        var nextDuplicate = new int[previous.Count];
        for (int i = previous.Count - 1; i >= 0; i--)
        {
            nextDuplicate[i] = first.GetValueOrDefault(previous[i], -1);
            first[previous[i]] = i;
        }

        var reuse = new int[next.Count];
        for (int i = 0; i < next.Count; i++)
        {
            int index = first.GetValueOrDefault(next[i], -1);
            reuse[i] = index;
            if (index >= 0) first[next[i]] = nextDuplicate[index];
        }
        return reuse;
    }

    private void UpdateMap(VisualModelData model)
    {
        // Placement edits can insert actor meshes ahead of terrain and markers.
        // Match identity, not position, to retain buffers and native material caches.
        var previous = _meshes.ToArray();
        var reuse = ReusableMeshIndices(previous.Select(m => m.Source).ToArray(), model.Meshes);
        var next = new List<GpuMesh>(model.Meshes.Count);
        var warmed = new HashSet<int>();
        var retained = new bool[previous.Length];
        for (int i = 0; i < reuse.Length; i++)
        {
            if (reuse[i] >= 0)
            {
                retained[reuse[i]] = true;
                next.Add(previous[reuse[i]]);
                if (_warmedMeshes.Contains(reuse[i])) warmed.Add(i);
            }
            else
            {
                Upload(model, i, 1, updateOrder: false);
                next.Add(_meshes[^1]);
            }
        }
        for (int i = 0; i < previous.Length; i++)
            if (!retained[i]) ReleaseMesh(previous[i]);
        _meshes.Clear(); _meshes.AddRange(next);
        _warmedMeshes.Clear(); _warmedMeshes.UnionWith(warmed);
        RebuildSceneOrder();
    }

    private bool CanUpdatePose(VisualModelData model)
    {
        if (_meshes.Count != model.Meshes.Count) return false;
        for (int i = 0; i < _meshes.Count; i++)
        {
            var current = _meshes[i].Source;
            var next = model.Meshes[i];
            if (ReferenceEquals(current, next)) continue;
            if (!ReferenceEquals(current.Indices, next.Indices) ||
                !ReferenceEquals(current.Material, next.Material) ||
                !ReferenceEquals(current.Texture, next.Texture) ||
                !ReferenceEquals(current.SpecularTexture, next.SpecularTexture) ||
                !ReferenceEquals(current.NormalTexture, next.NormalTexture) ||
                !ReferenceEquals(current.AmbientOcclusionTexture, next.AmbientOcclusionTexture) ||
                !ReferenceEquals(current.AuxiliaryTexture, next.AuxiliaryTexture) ||
                !ReferenceEquals(current.EyeGlintTexture, next.EyeGlintTexture))
                return false;
        }
        return true;
    }

    private ReadOnlySpan<float> CompactVertices(VisualModelMesh mesh)
    {
        if (PerformanceMode || mesh.Material.Field?.Stream is not { } flow)
            return mesh.Vertices;

        const int vertexSize = 8;
        const int stride = vertexSize + 2;
        int length = checked(flow.Length * stride);
        if (_poseBuffer.Length < length) _poseBuffer = new float[length];
        var vertices = _poseBuffer.AsSpan(0, length);
        for (int i = 0; i < flow.Length; i++)
        {
            var vertex = vertices.Slice(i * stride, stride);
            mesh.Vertices.AsSpan(i * vertexSize, vertexSize).CopyTo(vertex);
            vertex[vertexSize] = flow[i].X;
            vertex[vertexSize + 1] = flow[i].Y;
        }
        return vertices;
    }

    private void UpdatePose(VisualModelData model)
    {
        for (int i = 0; i < _meshes.Count; i++)
            UpdatePoseMesh(i, model.Meshes[i]);
    }
    private void UpdatePoseMesh(int index, VisualModelMesh source)
    {
        var gpu = _meshes[index];
        if (ReferenceEquals(gpu.Source, source)) return;

        ReadOnlySpan<float> vertices;
        if ((PerformanceMode && source.Material.Cave == null) || source.Material.Field != null)
        {
            vertices = CompactVertices(source);
        }
        else if (source.Material.Totk?.IsOot == true)
        {
            // OoT retains per-mesh UVs and updates only the animated components.
            if (gpu.PackedPose == null || !ModelVertices.UpdateOotPose(gpu.Source, source, gpu.PackedPose))
                gpu.PackedPose = ModelVertices.Build(source);
            vertices = gpu.PackedPose;
        }
        else
        {
            vertices = ModelVertices.Pack(source, ref _poseBuffer);
        }

        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, gpu.Vbo);
        fixed (float* data = vertices)
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(vertices.Length * sizeof(float)), data, BufferUsageARB.DynamicDraw);
        _meshes[index] = WithBounds(gpu with { Source = source });
        if (!PerformanceMode) UploadShadowPositions(_meshes[index]);
    }

    private void Upload(VisualModelData model, int start = 0, int count = int.MaxValue, bool updateOrder = true)
    {
        int end = start + Math.Min(count, model.Meshes.Count - start);
        for (int i = start; i < end; i++)
        {
            var source = model.Meshes[i];
            var gpu = WithBounds(new GpuMesh(_gl.GenVertexArray(), _gl.GenBuffer(), _gl.GenBuffer(), source, new uint[8]));
            _meshes.Add(gpu);
            MeshUploadCount++;
            UploadGeometry(gpu);
            UploadMaterialTextures(gpu);
        }
        if (!_uploading && updateOrder) RebuildSceneOrder();
    }

    private void UploadGeometry(GpuMesh gpu)
    {
        var source = gpu.Source;
        bool compact = (PerformanceMode && source.Material.Cave == null) || source.Material.Field != null;
        bool hasFlow = !PerformanceMode && source.Material.Field?.Stream != null;
        bool extended = source.Material.Totk != null || source.Material.Botw != null;

        _gl.BindVertexArray(gpu.Vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, gpu.Vbo);
        ReadOnlySpan<float> vertices;
        if (compact)
            vertices = CompactVertices(source);
        else if (source.Material.Totk?.IsOot == true)
            vertices = gpu.PackedPose = ModelVertices.Build(source);
        else
            vertices = ModelVertices.Pack(source, ref _poseBuffer);

        fixed (float* data = vertices)
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(vertices.Length * sizeof(float)), data, BufferUsageARB.StaticDraw);

        _gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, gpu.Ebo);
        ReadOnlySpan<uint> elements = source.Indices;
        if (FieldEnvironment && source.Material.Field is { Water: false, Grid: not null } &&
            source.Name.StartsWith("Terrain/", StringComparison.Ordinal))
        {
            int side = (int)Math.Sqrt(source.Vertices.Length / 8);
            if (side >= 65 && source.Indices.Length == (side - 1) * (side - 1) * 6)
            {
                var reduced = (_terrainLod ??= new()).Build(source.Vertices, PerformanceMode ? .16f : .08f);
                if (reduced.Length > 0 && reduced.Length < source.Indices.Length * .8f)
                {
                    int length = checked(source.Indices.Length + reduced.Length);
                    if (_indexBuffer.Length < length) _indexBuffer = new uint[length];
                    source.Indices.CopyTo(_indexBuffer, 0);
                    reduced.CopyTo(_indexBuffer.AsSpan(source.Indices.Length));
                    gpu.TerrainLodCount = reduced.Length;
                    elements = _indexBuffer.AsSpan(0, length);
                }
            }
        }
        else if ((StageSceneUploads || FieldEnvironment) && source.PlacementKey != null && source.DetailLevels.Length > 0)
        {
            // All detail levels share this mesh's vertex buffer.
            gpu.UploadedLevels = source.DetailLevels;
            int length = source.Indices.Length;
            foreach (var level in source.DetailLevels) length = checked(length + level.Length);
            if (_indexBuffer.Length < length) _indexBuffer = new uint[length];
            elements = _indexBuffer.AsSpan(0, length);
            source.Indices.CopyTo(_indexBuffer, 0);
            int cursor = source.Indices.Length;
            foreach (var level in source.DetailLevels)
            {
                level.CopyTo(_indexBuffer, cursor);
                cursor += level.Length;
            }
        }
        fixed (uint* data = elements)
            _gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(elements.Length * sizeof(uint)), data, BufferUsageARB.StaticDraw);

        if (hasFlow) SetVertexLayout([3, 3, 2, 2]);
        else if (compact) SetVertexLayout([3, 3, 2]);
        else if (extended) SetVertexLayout([3, 3, 2, 2, 2, 2, 2, 4, 4]);
        else SetVertexLayout([3, 3, 2, 2, 2, 2, 2, 4]);
    }

    private void SetVertexLayout(ReadOnlySpan<int> components)
    {
        uint stride = 0;
        foreach (int size in components) stride += (uint)size * sizeof(float);

        int offset = 0;
        for (int slot = 0; slot < components.Length; slot++)
        {
            _gl.VertexAttribPointer((uint)slot, components[slot], VertexAttribPointerType.Float, false, stride, (void*)offset);
            _gl.EnableVertexAttribArray((uint)slot);
            offset += components[slot] * sizeof(float);
        }
    }

    private void UploadMaterialTextures(GpuMesh gpu)
    {
        var source = gpu.Source;
        var material = source.Material;
        if (IsTotkGround(source) && source.Texture is { } terrainBake)
        {
            gpu.Textures[0] = UploadTexture(terrainBake, true);
            return;
        }
        if (material.Cave is { } cave)
        {
            var slices = gpu.CaveSlices = new int[cave.Textures.Length];
            Array.Fill(slices, -1);
            for (int slot = 0; slot < cave.Textures.Length; slot++)
            {
                if (cave.Textures[slot] is not { } texture) continue;
                if (!PerformanceMode && material.Terrain is { } surface)
                    slices[slot] = Array.IndexOf(surface.Albedo, texture);
                if (slices[slot] < 0) gpu.Textures[slot] = UploadTexture(texture, true);
            }
            return;
        }
        if (PerformanceMode)
        {
            UploadLiteTextures(gpu);
            return;
        }

        UploadShadowPositions(gpu);
        var botw = material.Totk == null ? material.Botw : null;
        var totk = material.Totk is { } native && TotkShaderSource.Supports(native) ? native : null;
        gpu.NativeTotk = totk != null;
        var textures = material.Totk?.Textures ?? botw?.Textures;
        for (int slot = 0; slot < (textures?.Length ?? 6); slot++)
        {
            var texture = textures == null ? StandardTexture(source, slot) : textures[slot];
            if (texture == null) continue;
            bool srgb = totk != null
                ? texture.IsSrgb || (totk.ColorTextures[slot] && !texture.IsSingleChannel)
                : botw != null && texture.IsSrgb;
            var sampler = botw?.Samplers[slot] ?? totk?.Samplers[slot] ?? PreviewMirror(material.Totk, slot);
            if (sampler == null && material.Particle is { } particle && slot < particle.Samplers.Length)
                sampler = particle.Samplers[slot];
            gpu.Textures[slot] = UploadTexture(texture, srgb, sampler);
        }
    }

    private static VisualModelTexture? StandardTexture(VisualModelMesh source, int slot) => slot switch
    {
        0 => source.Texture ?? (source.UseMissingTextureFallback ? ModelTextures.Default : null),
        1 => source.SpecularTexture,
        2 => source.NormalTexture,
        3 => source.AmbientOcclusionTexture,
        4 => source.AuxiliaryTexture,
        5 => source.EyeGlintTexture,
        _ => null
    };

    private void UploadLiteTextures(GpuMesh gpu)
    {
        var source = gpu.Source;
        var totk = source.Material.Totk;
        var botw = source.Material.Botw;
        var albedo = totk != null && totk.Integers.GetValueOrDefault("totkLava") > 0
            ? totk.Textures[0] : botw?.Textures[0] ?? source.Texture;
        if (albedo != null)
            gpu.Textures[0] = UploadTexture(albedo, false, PreviewMirror(totk, 0) ?? botw?.Samplers[0]);

        // Tree cards still need the separate transparency mask in performance mode.
        if (totk != null && totk.Integers.GetValueOrDefault("totkMaterialBehavior") == 105 &&
            totk.Integers.GetValueOrDefault("totkAlphaTestEnabled") == 1 &&
            totk.Integers.TryGetValue("totkTransparencySource", out int slot) && slot is >= 0 and < 8 &&
            totk.Textures[slot] is { } mask && mask != albedo)
            gpu.Textures[1] = UploadTexture(mask, false, totk.Samplers[slot]);
    }

    private static float TorchSize(GpuMesh mesh) =>
        Math.Clamp((mesh.Maximum-mesh.Minimum).Length()*.40f,.25f,4);

    private void DrawTorches(Matrix4x4 camera, Vector3 eye, ISet<int> hidden)
    {
        if (_depthsLamps.Length == 0) return;
        var gl = _gl;
        const int capacity = 64;
        Vector4* batch = stackalloc Vector4[capacity];
        int count = 0;
        void Flush()
        {
            gl.Uniform4(Location("torches[0]"), (uint)count, (float*)batch);
            gl.DrawArraysInstanced(PrimitiveType.TriangleStrip, 0, 4, (uint)count);
            count = 0;
        }
        bool started = false;
        foreach (int index in _depthsLamps)
        {
            var mesh = _meshes[index];
            if (!mesh.Burning || hidden.Contains(index)) continue;
            var center = mesh.LampCenters![0];
            if (Vector3.DistanceSquared(eye,center) > 320*320) continue;
            if (!started)
            {
                _program = ProgramFor("TotkTorch.frag");
                gl.UseProgram(_program);
                M("camera",camera);
                V("eye",eye);
                F("time",FieldTimeOverride ?? 0);
                gl.BindVertexArray(_skyVao);
                gl.DepthMask(false);
                gl.Enable(EnableCap.Blend);
                gl.BlendFunc(BlendingFactor.One,BlendingFactor.One);
                started = true;
            }
            batch[count++] = new(center,TorchSize(mesh));
            if (count == capacity) Flush();
        }
        if (!started) return;
        if (count != 0) Flush();
        gl.Disable(EnableCap.Blend);
        gl.DepthMask(true);
        gl.BindVertexArray(0);
        _program = 0;
    }

    private void BindDepthsLamps(Vector3? eye, ISet<int> hidden, bool emission)
    {
        // Keep the nearest eight. The ninth sets a soft cutoff to avoid
        // popping as the camera moves along a crowded mine walkway.
        Span<(float Distance, Vector3 Offset, int Kind)> nearest = stackalloc (float, Vector3, int)[9];
        int count = 0;
        if (emission && !PerformanceMode && eye is {} camera)
        {
            foreach (int index in _depthsLamps)
            {
                if (hidden.Contains(index) || _meshes[index].LampCenters is not {} centers) continue;
                var mesh = _meshes[index];
                var kind = mesh.Burning ? 4 : mesh.Source.Material.Totk!.Integers["totkDepthsBeacon"];
                foreach (var center in centers)
                {
                    Vector3 delta = center-camera;
                    if (mesh.Burning) delta.Y += TorchSize(mesh);
                    float d2 = delta.LengthSquared();
                    if (d2 >= 100*100) continue;
                    int j = count;
                    while (j > 0 && nearest[j-1].Distance > d2)
                    {
                        if (j < nearest.Length) nearest[j] = nearest[j-1];
                        j--;
                    }
                    if (j < nearest.Length) nearest[j] = (d2,delta,kind);
                    count = Math.Min(count+1,nearest.Length);
                }
            }
        }
        float limit = count == 9 ? MathF.Sqrt(nearest[8].Distance) : 100;
        I("lampCount",Math.Min(count,8));
        for (int i = 0; i < Math.Min(count,8); i++)
        {
            var (distance,offset,kind) = nearest[i];
            float fade = Math.Clamp((limit-MathF.Sqrt(distance))/Math.Min(12,Math.Max(1,limit*.2f)),0,1);
            Vector3 tint = kind switch
            {
                1 => new(.52f,1,.76f), 2 => new(1,.56f,.18f), 4 => new(1.65f,.82f,.20f),
                5 => new(.64f,.27f,.05f), 6 => new(.12f,.88f,.55f), 7 => new(.86f,.34f,1.4f),
                _ => new(1,.23f,.13f)
            };
            if (kind == 4)
            {
                float time = FieldTimeOverride ?? 0;
                float phase = Vector3.Dot(offset+eye.GetValueOrDefault(),new(.31f,.17f,.73f));
                tint *= 1+.075f*MathF.Sin(time*7+phase)+.044f*MathF.Sin(time*13-phase);
            }
            V($"lampOffset[{i}]",offset);
            V($"lampTint[{i}]",tint*fade);
        }
    }
    // A sheet can extend many metres into the basin. The separate splash
    // skirt marks the receiving surface even when it is outside the frustum.
    private float CascadeWaterline(GpuMesh sheet, ISet<int> hidden)
    {
        var center = (sheet.Minimum + sheet.Maximum) * .5f;
        float level = sheet.Minimum.Y;
        float nearest = float.PositiveInfinity;
        foreach (int index in _splashMeshes)
        {
            if (hidden.Contains(index)) continue;
            var skirt = _meshes[index];
            if (skirt.Minimum.Y < sheet.Minimum.Y || skirt.Minimum.Y >= center.Y ||
                center.X < skirt.Minimum.X || center.X > skirt.Maximum.X ||
                center.Z < skirt.Minimum.Z || center.Z > skirt.Maximum.Z) continue;
            var delta = (skirt.Minimum + skirt.Maximum) * .5f - center;
            float distance = delta.X * delta.X + delta.Z * delta.Z;
            if (distance >= nearest) continue;
            nearest = distance;
            level = skirt.Minimum.Y;
        }
        return level;
    }

    private static bool LavaBody(TotkPreviewMaterial? material) =>
        material?.Integers.GetValueOrDefault("totkLava") is 1 or 2 or 4;

    private void BindLava(Vector3? eye, ISet<int> hidden, bool emission)
    {
        // Measure to the sheet, not its origin: the large lake spans several hundred metres.
        Span<(float Distance, Vector3 Center, Vector3 Extent)> nearest = stackalloc (float, Vector3, Vector3)[13];
        int count = 0;
        if (emission && !PerformanceMode && eye is {} camera)
        {
            foreach (int index in _lavaMeshes)
            {
                if (hidden.Contains(index)) continue;
                var mesh = _meshes[index];
                Vector3 center = (mesh.Minimum+mesh.Maximum)*.5f-camera;
                Vector3 extent = (mesh.Maximum-mesh.Minimum)*.5f;
                float d2 = Vector3.DistanceSquared(center,Vector3.Clamp(center,-extent,extent));
                if (d2 >= 280*280) continue;
                int j = count;
                while (j > 0 && nearest[j-1].Distance > d2)
                {
                    if (j < nearest.Length) nearest[j] = nearest[j-1];
                    j--;
                }
                if (j < nearest.Length) nearest[j] = (d2,center,extent);
                count = Math.Min(count+1,nearest.Length);
            }
        }
        float limit = count == 13 ? MathF.Sqrt(nearest[12].Distance) : 280;
        I("lavaCount",Math.Min(count,12));
        F("lavaTime",FieldTimeOverride ?? 0);
        for (int i = 0; i < Math.Min(count,12); i++)
        {
            var (distance,center,extent) = nearest[i];
            V($"lavaCenter[{i}]",center);
            V($"lavaExtent[{i}]",extent);
            F($"lavaFade[{i}]",Math.Clamp((limit-MathF.Sqrt(distance))/Math.Clamp(limit*.15f,1,28),0,1));
        }
    }
    private void RebuildSceneOrder()
    {
        _draws = [];
        _leaders.Clear();
        var indices = Enumerable.Range(0, _meshes.Count);
        _hasHeightfield = _meshes.Any(m => IsTotkGround(m.Source));
        _depthsLamps = indices.Where(i => _meshes[i].LampCenters != null).ToArray();
        _arenaLights = indices.Where(i => _meshes[i].Source.Material.Totk?.Integers.GetValueOrDefault("totkSpiritSurface") == 15).ToArray();
        _lavaMeshes = indices.Where(i => LavaBody(_meshes[i].Source.Material.Totk)).ToArray();
        _splashMeshes = indices.Where(i=>_meshes[i].Source.Material.Totk?.Integers.GetValueOrDefault("totkSplashCoverage")==1).ToArray();
        _lightrootCores = indices.Where(i => _meshes[i].Source.Name.Contains(
            "/CheckPoint_CoreA__", StringComparison.Ordinal)).ToArray();
        _sceneOrder = indices.GroupBy(i => _meshes[i].Source.Material, ReferenceEqualityComparer.Instance)
            .SelectMany(g => g).ToArray();
        _sealOrder = indices.Where(i => SceneSeal(_meshes[i].Source))
            .OrderBy(i => _meshes[i].Source.Material.Totk?.Priority ?? 0).ToArray();
    }
    private void UploadShadowPositions(GpuMesh gpu)
    {
        var offsets = gpu.Source.ShadowOffsets;
        if (offsets.Length == 0)
        {
            if (gpu.ShadowVbo != 0) _gl.DeleteBuffer(gpu.ShadowVbo);
            gpu.ShadowVbo = 0;
            return;
        }
        if (offsets.Length != gpu.Source.Vertices.Length / 8) throw new InvalidDataException("Shadow vertex count mismatch: " + gpu.Source.Name);
        var positions = new float[offsets.Length * 3];
        for (int i = 0; i < offsets.Length; i++)
        {
            positions[i * 3] = gpu.Source.Vertices[i * 8] + offsets[i].X;
            positions[i * 3 + 1] = gpu.Source.Vertices[i * 8 + 1] + offsets[i].Y;
            positions[i * 3 + 2] = gpu.Source.Vertices[i * 8 + 2] + offsets[i].Z;
        }
        if (gpu.ShadowVbo == 0) gpu.ShadowVbo = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, gpu.ShadowVbo);
        fixed (float* p = positions) _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(positions.Length * 4), p, BufferUsageARB.DynamicDraw);
    }
    private void SetShadowPositions(bool shadow)
    {
        foreach (var gpu in _meshes.Where(m => m.ShadowVbo != 0))
        {
            _gl.BindVertexArray(gpu.Vao);
            _gl.BindBuffer(BufferTargetARB.ArrayBuffer, shadow ? gpu.ShadowVbo : gpu.Vbo);
            uint stride = shadow ? 12u : gpu.Source.Material.Totk != null || gpu.Source.Material.Botw != null ? 96u : 80u;
            _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, null);
        }
        if (_skinPass != null)
            foreach (var (i, part) in _skinPass.Parts)
            {
                _gl.BindVertexArray(_meshes[i].Vao);
                _gl.BindBuffer(BufferTargetARB.ArrayBuffer, part.Output);
                _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 52, shadow ? (void*)40 : null);
            }
    }

    private void ResetMapSkin()
    {
        if (_skinPass == null) return;
        // Map edits reuse mesh VAOs. Detach feedback streams before those VAOs change owners.
        foreach (var index in _skinPass.Parts.Keys)
        {
            var gpu = _meshes[index];
            uint stride = gpu.Source.Material.Totk != null || gpu.Source.Material.Botw != null ? 96u : 80u;
            _gl.BindVertexArray(gpu.Vao); _gl.BindBuffer(BufferTargetARB.ArrayBuffer, gpu.Vbo);
            _gl.VertexAttribPointer(0,3,VertexAttribPointerType.Float,false,stride,null);
            _gl.VertexAttribPointer(1,3,VertexAttribPointerType.Float,false,stride,(void*)12);
            _gl.VertexAttribPointer(7,4,VertexAttribPointerType.Float,false,stride,(void*)64);
        }
        _gl.BindVertexArray(0);
        _skinPass.Dispose(); _skinPass = null;
    }
    // Mirrored atlases (e.g. the Time door seal) address the second half
    // with 2-u. Keep preview filtering, but preserve the sampler's addressing.
    private static BotwPreviewSampler? PreviewMirror(TotkPreviewMaterial? material, int slot) =>
        material is { IsOot:false } && material.Samplers[slot] is {} s && (s.WrapU==1 || s.WrapV==1)
            ? new(s.WrapU,s.WrapV) : null;

    private uint UploadTexture(VisualModelTexture texture, bool srgb = false, BotwPreviewSampler? sampler = null)
    {
        // The same pixels can be sampled as color or data with different wrapping.
        var key = (texture, srgb, sampler);
        if (_textures.TryGetValue(key, out var existing)) return existing;

        uint id = _gl.GenTexture();
        try
        {
            _gl.BindTexture(TextureTarget.Texture2D, id);
            _gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
            ConfigureSampler(texture, sampler);
            UploadTextureLevels(texture, srgb ? InternalFormat.Srgb8Alpha8 : InternalFormat.Rgba);
            _textures.Add(key, id);
            TextureUploadCount++;
            return id;
        }
        catch
        {
            _gl.DeleteTexture(id);
            throw;
        }
    }

    private void ConfigureSampler(VisualModelTexture texture, BotwPreviewSampler? sampler)
    {
        static GLEnum Wrap(int mode) => mode switch
        {
            0 => GLEnum.Repeat,
            1 => GLEnum.MirroredRepeat,
            _ => GLEnum.ClampToEdge
        };

        var minification = (sampler?.MipFilter, sampler?.MinLinear) switch
        {
            (0, true) => GLEnum.Linear,
            (0, false) => GLEnum.Nearest,
            (1, true) => GLEnum.LinearMipmapNearest,
            (1, false) => GLEnum.NearestMipmapNearest,
            (_, false) => GLEnum.NearestMipmapLinear,
            _ => GLEnum.LinearMipmapLinear
        };
        var magnification = sampler?.MagLinear == false ? GLEnum.Nearest : GLEnum.Linear;
        const TextureTarget target = TextureTarget.Texture2D;
        _gl.TexParameter(target, TextureParameterName.TextureMinFilter, (int)minification);
        _gl.TexParameter(target, TextureParameterName.TextureMagFilter, (int)magnification);
        _gl.TexParameter(target, TextureParameterName.TextureWrapS, (int)Wrap(sampler?.WrapU ?? 0));
        _gl.TexParameter(target, TextureParameterName.TextureWrapT, (int)Wrap(sampler?.WrapV ?? 0));

        if (_terrainAnisotropy > 1 && (texture.Name.StartsWith("terrain:", StringComparison.Ordinal) ||
            texture.Name.StartsWith("Cave material ", StringComparison.Ordinal)))
            _gl.TexParameter(target, (TextureParameterName)0x84FE, _terrainAnisotropy);

        if (sampler == null) return;
        _gl.TexParameter(target, TextureParameterName.TextureMinLod, sampler.MinLod);
        _gl.TexParameter(target, TextureParameterName.TextureMaxLod, sampler.MaxLod);
        if (!_es) _gl.TexParameter(target, TextureParameterName.TextureLodBias, sampler.LodBias);
    }

    private void UploadTextureLevels(VisualModelTexture texture, InternalFormat format)
    {
        for (int level = 0; level <= texture.MipPixels.Count; level++)
        {
            int width = Math.Max(1, texture.Width >> level);
            int height = Math.Max(1, texture.Height >> level);
            byte[] pixels = level == 0 ? texture.Pixels : texture.MipPixels[level - 1];
            if (pixels.Length != checked(width * height * 4))
                throw new InvalidDataException($"Invalid mip level {level} for {texture.Name}.");
            fixed (byte* data = pixels)
                _gl.TexImage2D(TextureTarget.Texture2D, level, format, (uint)width, (uint)height, 0,
                    PixelFormat.Rgba, PixelType.UnsignedByte, data);
        }

        if (texture.MipPixels.Count == 0)
            _gl.GenerateMipmap(TextureTarget.Texture2D);
        else
            _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMaxLevel, texture.MipPixels.Count);
    }

    private void ReleaseMesh(GpuMesh mesh)
    {
        _gl.DeleteVertexArray(mesh.Vao);
        _gl.DeleteBuffer(mesh.Vbo);
        _gl.DeleteBuffer(mesh.Ebo);
        if (mesh.WireEbo != 0) _gl.DeleteBuffer(mesh.WireEbo);
        if (mesh.ShadowVbo != 0) _gl.DeleteBuffer(mesh.ShadowVbo);
        MeshReleaseCount++;
    }

    private void ReleaseMeshes()
    {
        ReleaseParticles();
        ResetMapSkin();
        _poseBuffer = [];
        _indexBuffer = [];
        _terrainLod = null;
        _uploading = _warming = false;
        _warmedMeshes.Clear();
        _sceneOrder = [];
        _sealOrder = [];
        _visibleOrder.Clear();
        _lightrootCores = [];
        _depthsLamps = [];
        _arenaLights = [];
        _lavaMeshes = [];
        _splashMeshes = [];
        _hasHeightfield = false;
        _layouts.Clear();
        if (_preparationFence != 0)
        {
            _gl.DeleteSync(_preparationFence);
            _preparationFence = 0;
        }

        ReleaseFieldResources();
        _botwNative.ReleaseMaterials();
        _totkNative.ReleaseMaterials();
        _leaders.Clear();
        _instances = [];
        _draws = [];
        if (_instanceBuffer != 0)
        {
            _gl.DeleteBuffer(_instanceBuffer);
            _instanceBuffer = 0;
        }

        foreach (var mesh in _meshes) ReleaseMesh(mesh);
        foreach (var texture in _textures.Values) _gl.DeleteTexture(texture);
        _meshes.Clear();
        _textures.Clear();
    }

    private void ReleaseFieldResources()
    {
        _field?.ReleaseTextures();
        if (_skyVao != 0)
        {
            _gl.DeleteVertexArray(_skyVao);
            _skyVao = 0;
        }
        _totkTerrain?.Dispose();
        _totkTerrain = null;
        _groundSurfaces?.Dispose();
        _groundSurfaces = null;
        _shadowValid = false;
        _shadowHidden.Clear();
        _fieldShadow?.Dispose();
        _fieldShadow = null;
    }

    public void Dispose()
    {
        ReleaseMeshes();
        _model = null;
        _mapTerrain = null;
        SunTexture = null;
        _hdr?.Dispose();
        _mapSky?.Dispose();
        _field?.Dispose();
        _iconShadow?.Dispose();
        _grid.Dispose();
        _botwNative.Dispose();
        _totkNative.Dispose();
        foreach (uint program in _compatibilityPrograms.Values) _gl.DeleteProgram(program);
        _compatibilityPrograms.Clear();
    }
}
