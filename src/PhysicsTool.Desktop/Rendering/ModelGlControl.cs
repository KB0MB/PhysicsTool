using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using Silk.NET.OpenGL;

namespace PhysicsTool.Desktop.Rendering;

public sealed class ModelGlControl : OpenGlControlBase
{
    private readonly PhysicsViewport _view;
    private GL? _gl;
    private ModelGlRenderer? _renderer;
    private SceneRenderTarget? _sceneTarget;
    private CaptureEdgeRenderer? _edges;
    internal bool EdgeHighlights { get; set; }
    private bool _failed;
    private readonly DispatcherTimer _frameTimer = ViewportFrameRate.CreateTimer();
    private bool _framePending;
    public string? Failure { get; private set; }
    public event Action<string>? RenderFailed;
    public event Action<byte[], int, int>? FrameCaptured;
    public bool CaptureNextFrame { get; set; }
    internal bool CaptureTransparentBackground { get; set; }
    internal System.Numerics.Matrix4x4? FixedCamera { get; set; }
    internal System.Numerics.Vector3? KeyLightDirection { get; set; }
    internal System.Numerics.Vector3? CameraPosition { get; set; }
    internal System.Numerics.Vector3? FixedViewDirection { get; set; }
    internal float DirectIntensity { get; set; } = 1;
    internal float AmbientIntensity { get; set; } = 1;
    internal float EmissionIntensity { get; set; } = 1f;
    internal float Brightness { get; set; } = 3;
    internal BotwLightingEnvironment? LightingEnvironment { get; set; }
    internal bool CastShadows { get; set; }
    internal bool TintSceneActors { get; set; }
    internal bool StageSceneUploads { get; init; }
    internal bool FieldEnvironment { get; set; }
    private bool _performanceMode;
    internal bool PerformanceMode
    {
        get => _performanceMode;
        set
        {
            if (_performanceMode == value) return;
            _performanceMode = value;
            _framePending = true;
            if (IsLoaded) { _frameTimer.Start(); RequestNextFrameRendering(); }
        }
    }
    internal bool ShowSky { get; set; } = true;
    internal PhysicsTool.Core.TotkSkyAssets? TotkSky { get; set; }
    internal PhysicsTool.Core.BotwPtcl.Instance[]? BotwParticles
    {
        get;
        set
        {
            field = value;
            if (value is { Length: > 0 } && IsLoaded) _frameTimer.Start();
        }
    }
    private readonly System.Diagnostics.Stopwatch _particleClock = System.Diagnostics.Stopwatch.StartNew();
    internal float? BotwParticleTimeOverride { get; set; }
    internal HKCLTool.VisualModelTexture? SunTexture { get; set; }
    internal float? FieldTimeOverride { get; set; }
    internal bool ForestAffected { get; set; }
    internal float? PoolTime { get; set; }
    private Action<double>? _sampleMaterials;
    private readonly System.Diagnostics.Stopwatch _materialClock = new();
    internal Action<double>? SampleMaterials
    {
        get => _sampleMaterials;
        set { _sampleMaterials=value; PoolTime=null; _materialClock.Restart(); }
    }
    private TaskCompletionSource? _mapPreparation;
    private IProgress<string>? _preparationProgress;
    internal bool PreparingMap => _mapPreparation != null;
    internal int PreparedMeshes => _renderer?.PreparedMeshes ?? 0;
    internal int CompiledMapVariants => _renderer?.CompiledMapVariants ?? 0;
    internal long MeshUploadCount => _renderer?.MeshUploadCount ?? 0;
    internal int FieldShadowPasses => _renderer?.FieldShadowPasses ?? 0;
    internal long MeshReleaseCount => _renderer?.MeshReleaseCount ?? 0;
    internal long TextureUploadCount => _renderer?.TextureUploadCount ?? 0;
    internal Task PrepareMapAsync(IProgress<string> progress, CancellationToken cancellation) => WaitForMapFrameAsync(progress, cancellation);
    internal Task WaitForMapUpdateAsync(CancellationToken cancellation) => WaitForMapFrameAsync(null, cancellation);
    private async Task WaitForMapFrameAsync(IProgress<string>? progress, CancellationToken cancellation)
    {
        // This is a frame-completion waiter only. It never sets the renderer's
        // upload/warm-up flags, so placement updates retain the incremental path.
        if (_failed) throw new InvalidOperationException(Failure ?? "Model renderer failed.");
        _mapPreparation?.TrySetCanceled();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _mapPreparation = completion; _preparationProgress = progress;
        _framePending = true; _frameTimer.Start(); RequestNextFrameRendering();
        try { await completion.Task.WaitAsync(cancellation); }
        finally
        {
            if (ReferenceEquals(_mapPreparation, completion)) { _mapPreparation = null; _preparationProgress = null; }
        }
    }
    internal float ProjectionZoom { get; set; } = 1;
    internal int? CaptureResolution { get; set; }
    internal int LastVisibleMeshes => _renderer?.LastVisibleMeshes ?? 0;
    internal int LastSavedDraws => _renderer?.LastSavedDraws ?? 0;
    internal int LastLodMeshes => _renderer?.LastLodMeshes ?? 0;
    internal bool HasReducedSelectedMesh => _renderer?.HasReducedSelectedMesh == true;
    internal int LastBatches => _renderer?.LastBatches ?? 0;
    internal long LastLodSavings => _renderer?.LastLodSavings ?? 0;
    internal int LastMaterialUpdates => _renderer?.LastMaterialUpdates ?? 0;
    internal double LastRenderMilliseconds { get; private set; }
    internal long RenderedFrames { get; private set; }
    internal int DepthBits { get; private set; }
    public ModelGlControl(PhysicsViewport view)
    {
        _view = view; IsHitTestVisible = false;
        view.CameraChanged += () => { _framePending = true; if (!_frameTimer.IsEnabled) _frameTimer.Start(); };
        _frameTimer.Tick += (_, _) =>
        {
            bool animated = IsEffectivelyVisible && (!PerformanceMode && (_renderer?.HasVisibleWater == true ||
                BotwParticles is { Length:>0 } || SampleMaterials != null || _view.Model?.SampleMapPose != null) ||
                PreparingMap || _renderer?.IsPreparing == true);
            if (!_framePending && !animated) { _frameTimer.Stop(); return; }
            _framePending = false;
            RequestNextFrameRendering();
        };
        DetachedFromVisualTree += (_, _) => { _frameTimer.Stop(); _framePending = false; };
        AttachedToVisualTree += (_, _) => { _framePending=true;_frameTimer.Start(); };
    }
    protected override void OnOpenGlInit(GlInterface gl)
    {
        try { _gl = GL.GetApi(gl.GetProcAddress); _renderer = new ModelGlRenderer(_gl, gl.Version?.Contains("OpenGL ES", StringComparison.Ordinal) == true); }
        catch (Exception ex) { Fail(ex.Message); }
    }
    protected override void OnOpenGlLost() { _edges = null; _sceneTarget = null; _renderer = null; _gl = null; _failed = false; _view.GpuReady = false; }
    protected override void OnOpenGlDeinit(GlInterface gl) { _edges?.Dispose(); _edges = null; _sceneTarget?.Dispose(); _sceneTarget = null; _renderer?.Dispose(); _renderer = null; _gl?.Dispose(); _gl = null; _view.GpuReady = false; }
    protected override unsafe void OnOpenGlRender(GlInterface gl, int fb)
    {
        if (_failed || _renderer == null || _gl == null) return;
        try
        {
            var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            int width = Math.Max(1, (int)Math.Ceiling(Bounds.Width * scaling)), height = Math.Max(1, (int)Math.Ceiling(Bounds.Height * scaling));
            _gl.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)fb);
            bool separateDepth = _view.FlyNavigation || _view.HighPrecisionDepth || EdgeHighlights;
            if (separateDepth) (_sceneTarget ??= new(_gl)).Bind(width, height, EdgeHighlights);
            var background = _view.ViewportBackground;
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var zoom = float.IsFinite(ProjectionZoom) ? Math.Clamp(ProjectionZoom, .25f, 4) : 1;
            var camera = (FixedCamera ?? _view.CameraMatrix) * System.Numerics.Matrix4x4.CreateScale(zoom, zoom, 1);
            if (_renderer.PerformanceMode != PerformanceMode)
            {
                _renderer.Dispose();
                _renderer = new ModelGlRenderer(_gl, gl.Version?.Contains("OpenGL ES", StringComparison.Ordinal) == true) { PerformanceMode = PerformanceMode };
            }
            _renderer.FieldEnvironment=FieldEnvironment;
            _renderer.StageSceneUploads=StageSceneUploads;
            _renderer.HighlightedEdges=_view.HighlightedEdges;
            _renderer.SelectedActors=FieldEnvironment || TintSceneActors ? _view.Selected : null;
            _renderer.EmissionIntensity=EmissionIntensity;
            _renderer.ShowSky=ShowSky;
            _renderer.TotkSky=TotkSky;
            _renderer.BotwParticles=PerformanceMode ? null : BotwParticles;
            _renderer.ParticleTime=BotwParticleTimeOverride ?? FieldTimeOverride ?? (float)_particleClock.Elapsed.TotalSeconds;
            _renderer.SunTexture=SunTexture;
            if (!PerformanceMode) SampleMaterials?.Invoke(FieldTimeOverride ?? _materialClock.Elapsed.TotalSeconds);
            _renderer.FieldTimeOverride=FieldTimeOverride ?? PoolTime;
            _renderer.ForestAffected=ForestAffected;
            void Draw(int w, int h, bool transparent) => _renderer.Draw(_view.Model, _view.HiddenMeshes, camera,
                FixedViewDirection ?? _view.ViewDirection, w, h, transparent || _view.FlyNavigation ? null : _view.GridLines,
                transparent ? System.Numerics.Vector3.Zero : new System.Numerics.Vector3(background.R / 255f, background.G / 255f, background.B / 255f),
                _view.ShowEmission, _view.DisplayMode, _view.FlyNavigation, KeyLightDirection, CameraPosition ?? (_view.FlyNavigation ? _view.FlyPosition : null), transparent ? 0 : 1, DirectIntensity, AmbientIntensity, Brightness, LightingEnvironment, CastShadows,
                _view.FlyNavigation ? System.Numerics.Matrix4x4.CreateTranslation(-_view.FlyPosition)*_view.Rotation : null,
                _view.FlyNavigation && FixedCamera == null ? _view.FlyProjection * System.Numerics.Matrix4x4.CreateScale(zoom, zoom, 1) : null);
            Draw(width, height, false);
            if (_renderer.IsPreparing)
            {
                _preparationProgress?.Report(_renderer.PreparationStatus);
                // Keep all warm-up draws off screen. Never present an old or
                // partially prepared section while the loading status is active.
                _gl.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)fb);
                _gl.ClearColor(background.R / 255f, background.G / 255f, background.B / 255f, 1);
                _gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
                Dispatcher.UIThread.Post(() => { _framePending = true; _frameTimer.Start(); }, DispatcherPriority.Background);
                return;
            }
            SceneRenderTarget ProcessEdges(SceneRenderTarget target, int w, int h) =>
                (_edges ??= new(_gl, gl.Version?.Contains("OpenGL ES") == true)).Apply(target, w, h, camera,
                    _view.Model is { } model ? System.Numerics.Vector3.Distance(model.BoundsMinimum, model.BoundsMaximum) : 1,
                    KeyLightDirection ?? new System.Numerics.Vector3(.35f, .8f, .45f), DirectIntensity * Math.Clamp(Brightness, 0, 1));
            if (separateDepth) (EdgeHighlights ? ProcessEdges(_sceneTarget!, width, height) : _sceneTarget!).Present((uint)fb);
            LastRenderMilliseconds = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            RenderedFrames++;
            _mapPreparation?.TrySetResult();
            if (!_view.GpuReady) Dispatcher.UIThread.Post(() => { _view.GpuReady = true; _view.InvalidateVisual(); });
            if (CaptureNextFrame)
            {
                using var exportTarget = CaptureTransparentBackground || CaptureResolution.HasValue || separateDepth && !FieldEnvironment ? new SceneRenderTarget(_gl) : null;
                if (exportTarget == null && separateDepth && !EdgeHighlights)
                    _sceneTarget!.Bind(width,height);
                if (exportTarget != null)
                {
                    if (CaptureResolution.HasValue) width = height = Math.Clamp(CaptureResolution.Value, 32, 4096);
                    exportTarget.Bind(width, height, EdgeHighlights); Draw(width, height, CaptureTransparentBackground || CaptureResolution.HasValue);
                    if (EdgeHighlights) ProcessEdges(exportTarget, width, height);
                }
                DepthBits = _gl.GetInteger((GetPName)0x0D56); // GL_DEPTH_BITS; diagnostics only.
                CaptureNextFrame = false; var pixels = new byte[checked(width * height * 4)];
                fixed (byte* p = pixels) _gl.ReadPixels(0, 0, (uint)width, (uint)height, PixelFormat.Rgba, PixelType.UnsignedByte, p);
                Dispatcher.UIThread.Post(() => FrameCaptured?.Invoke(pixels, width, height));
            }
        }
        catch (Exception ex) { Fail(ex.Message); }
        finally { _gl.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)fb); }
    }
    private void Fail(string message)
    {
        _failed = true; Failure = message;
        _mapPreparation?.TrySetException(new InvalidOperationException(message));
        Dispatcher.UIThread.Post(() => { _view.GpuReady = false; _view.InvalidateVisual(); RenderFailed?.Invoke(message); });
    }
}
