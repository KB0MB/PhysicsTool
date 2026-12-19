using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using HKCLTool;
using System.Numerics;

namespace PhysicsTool.Desktop;

public enum ModelDisplayMode { Textured, Wireframe, EdgedFaces }

public sealed partial class PhysicsViewport : Control
{
    internal bool ShowModelSelectionBounds { get; set; } = true;
    public VisualModelData? Model { get; private set; }
    internal HashSet<int> HighlightedEdges { get; } = new();
    public HashSet<int> HiddenMeshes { get; } = new();
    public bool GpuReady { get; set; }
    internal bool DeferSoftwarePreview { get; set; }
    internal bool HighPrecisionDepth { get; set; }
    private ModelDisplayMode _displayMode;
    public ModelDisplayMode DisplayMode
    {
        get => _displayMode;
        set
        {
            if (_displayMode == value) return;
            _displayMode = value;
            Changed();
        }
    }
    public bool Wireframe
    {
        get => DisplayMode == ModelDisplayMode.Wireframe;
        set => DisplayMode = value ? ModelDisplayMode.Wireframe : ModelDisplayMode.Textured;
    }
    public bool ShowPhysics { get; set; } = true;
    public bool ShowParticles { get; set; } = true;
    public bool ShowEmission { get; set; }
    public bool ReadOnlyActorView { get; set; }
    public event Action? CameraChanged;
    public void SetModel(VisualModelData? model) { Model = model; HiddenMeshes.Clear(); Fit(); }
    public void SetModelPose(VisualModelData model) { Model = model; Changed(); }
    public void SetMeshVisible(int index, bool visible)
    {
        if (Model == null || index < 0 || index >= Model.Meshes.Count) return;
        if (visible) HiddenMeshes.Remove(index); else HiddenMeshes.Add(index);
        Changed();
    }
    public Matrix4x4 CameraMatrix
    {
        get
        {
            if (FlyNavigation) return FlyMatrix;
            var w = Math.Max(1, Bounds.Width); var h = Math.Max(1, Bounds.Height);
            var scale = Math.Min(w, h) * .78 / _extent * _zoom;
            return Matrix4x4.CreateTranslation(-_center) * Rotation * Matrix4x4.CreateScale((float)(2 * scale / w), (float)(2 * scale / h), -1 / (_extent * 100))
                * Matrix4x4.CreateTranslation((float)(2 * _pan.X / w), (float)(-2 * _pan.Y / h), 0);
        }
    }
    public Matrix4x4 Rotation => Matrix4x4.CreateRotationY(_yaw) * Matrix4x4.CreateRotationX(_pitch);
    public Vector3 ViewDirection => Vector3.TransformNormal(Vector3.UnitZ, Matrix4x4.Transpose(Rotation));
    public void Orbit(float yaw, float pitch) { CancelCameraTransition(); _yaw = MathF.IEEERemainder(_yaw + yaw, MathF.Tau); _pitch = Math.Clamp(_pitch + pitch, -1.56f, 1.56f); Changed(); }
    private void Changed() { InvalidateVisual(); CameraChanged?.Invoke(); }
    public ParticlePreviewData Data { get; set; } = new();
    public IReadOnlyDictionary<int, Vector3>? Simulated { get; set; }
    public IReadOnlyDictionary<int, SimulatedBonePreviewPose>? SimulatedBones { get; set; }
    public IReadOnlyDictionary<int, ColliderPreviewShape>? SimulatedColliders { get; set; }
    private IEnumerable<ColliderPreviewShape> VisibleColliders => Data.Colliders.Select(c => SimulatedColliders?.GetValueOrDefault(c.Index, c) ?? c);
    private Vector3 BonePosition(BonePreviewPoint bone) => SimulatedBones?.GetValueOrDefault(bone.Index)?.Position ?? bone.Position;
    public HashSet<int> Selected { get; } = new();
    public HashSet<int> SelectedBones { get; } = new();
    public HashSet<int> SelectedColliders { get; } = new();
    public HashSet<int> SelectedRagdollConstraints { get; } = new();
    public bool ShowBones { get; set; } = true;
    public bool ShowColliders { get; set; } = true;
    private Vector3 _center;
    private float _extent = 1, _yaw = -.55f, _pitch = .35f;
    private double _zoom = 1;
    private Point _last;
    private Point _pan;
    private bool _orbit, _panning;
    public PhysicsViewport() { ClipToBounds = true; Focusable = true; ConfigureNavigation(); ConfigureCameraTransitions(); ConfigureFlyCamera(); ActualThemeVariantChanged += (_, _) => Changed(); }
    public void Fit()
    {
        var points = Data.Particles.Select(p => p.Position).Concat(Data.Bones.Select(b => b.Position))
            .Concat(VisibleColliders.SelectMany(ColliderGeometry.Create).SelectMany(line => new[] { line.Start, line.End })).ToArray();
        if (Model != null) points = points.Concat(BoundsCorners(Model.BoundsMinimum, Model.BoundsMaximum)).ToArray();
        Frame(points);
    }
    public Point Project(Vector3 p)
    {
        if (FlyNavigation)
        {
            var clip = Vector4.Transform(new Vector4(p, 1), CameraMatrix);
            if (clip.W <= .01f) return new Point(-100000, -100000);
            return new Point((clip.X / clip.W + 1) * Bounds.Width / 2, (1 - clip.Y / clip.W) * Bounds.Height / 2);
        }
        var v = Vector3.Transform(p - _center, _renderingOverlay ? _renderRotation : Rotation);
        var scale = _renderingOverlay ? _renderScale : Math.Min(Bounds.Width, Bounds.Height) * .78 / _extent * _zoom;
        return new Point(Bounds.Width / 2 + v.X * scale + _pan.X, Bounds.Height / 2 - v.Y * scale + _pan.Y);
    }
    private Vector3 Position(ParticlePreviewPoint p) => Simulated?.GetValueOrDefault(p.Index, p.Position) ?? p.Position;
    public override void Render(DrawingContext context)
    {
        _renderRotation = Rotation;
        _renderScale = Math.Min(Bounds.Width, Bounds.Height) * .78 / _extent * _zoom;
        _renderingOverlay = true;
        try { RenderOverlay(context); }
        finally { _renderingOverlay = false; }
    }
    private bool _renderingOverlay;
    private Matrix4x4 _renderRotation;
    private double _renderScale;
    private void RenderOverlay(DrawingContext context)
    {
        if (Model == null || !GpuReady) context.FillRectangle(new SolidColorBrush(ViewportBackground), Bounds.WithX(0).WithY(0));
        else context.FillRectangle(Brushes.Transparent, Bounds.WithX(0).WithY(0));
        if (ShowModelSelectionBounds && ModelSelectionBounds is { } selection)
        {
            var corners = BoundsCorners(selection.Minimum, selection.Maximum).Select(Project).ToArray();
            var pen = new Pen(Brushes.Orange, 1.5);
            for (int i = 0; i < 8; i++)
                foreach (int axis in new[] { 1, 2, 4 }) if ((i & axis) == 0 && corners[i].X != -100000 && corners[i | axis].X != -100000) context.DrawLine(pen, corners[i], corners[i | axis]);
        }
        if (Model == null || !GpuReady)
        foreach (var line in GridLines)
        {
            var color = Color.FromRgb((byte)(line.Color.X * 255), (byte)(line.Color.Y * 255), (byte)(line.Color.Z * 255));
            context.DrawLine(new Pen(new SolidColorBrush(color), 1), Project(line.Start), Project(line.End));
        }
        if (Model != null && !GpuReady && !DeferSoftwarePreview)
        {
            var normalWire = new Pen(new SolidColorBrush(ViewportColor("#8CADA6", "#4B6B65")), .7);
            var selectedWire = new Pen(Brushes.Gold, 1.5);
            var stride = Math.Max(1, (int)Math.Ceiling(Model.TriangleCount / 30000d)) * 3;
            for (int index = 0; index < Model.Meshes.Count; index++)
            {
                if (HiddenMeshes.Contains(index)) continue;
                var mesh = Model.Meshes[index];
                var wire = HighlightedEdges.Contains(index) ? selectedWire : normalWire;
                Point Vertex(uint i) { var offset = checked((int)i * 8); return Project(new(mesh.Vertices[offset], mesh.Vertices[offset + 1], mesh.Vertices[offset + 2])); }
                for (int i = 0; i + 2 < mesh.Indices.Length; i += stride)
                { var a = Vertex(mesh.Indices[i]); var b = Vertex(mesh.Indices[i + 1]); var c = Vertex(mesh.Indices[i + 2]); context.DrawLine(wire, a, b); context.DrawLine(wire, b, c); context.DrawLine(wire, c, a); }
            }
        }
        if (_selecting && _selectionRect.Width > 3 && _selectionRect.Height > 3)
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(35, 98, 174, 235)), new Pen(new SolidColorBrush(Color.Parse("#78B7E8")), 1), _selectionRect);
        if (!ShowPhysics) { ClearColliderDrawing(); DrawTransformGuides(context); return; }
        if (ShowColliders) { PrepareColliderDrawing(); DrawColliderSurfaces(context); }
        else ClearColliderDrawing();
        _projectedParticles.Clear();
        if (ShowParticles)
        {
            foreach (var p in Data.Particles)
            {
                var position = Position(p);
                if (!FlyNavigation || Vector3.Dot(FlyPosition - position, ViewDirection) > .25f)
                    _projectedParticles[p.Index] = Project(position);
            }
            var face = new Pen(new SolidColorBrush(ViewportColor("#59656A", "#87959C")), 1);
            DrawParticleEdges(context, face, true);
            var link = new Pen(new SolidColorBrush(ViewportColor("#92AAB6", "#506E7E")), 1.3);
            DrawParticleEdges(context, link, false);
        }
        if (ShowColliders)
        {
            if (Data.RagdollConstraints.Count > 0)
            {
                var bodies = VisibleColliders.ToDictionary(c => c.Index);
                foreach (var joint in Data.RagdollConstraints)
                    if (bodies.TryGetValue(joint.BodyA, out var a) && bodies.TryGetValue(joint.BodyB, out var b))
                        context.DrawLine(new Pen(SelectedRagdollConstraints.Contains(joint.Index) ? SelectionBrush : new SolidColorBrush(ViewportColor("#9EA4AC", "#69717B")), 1.5),
                            Project((a.Start + a.End) * .5f), Project((b.Start + b.End) * .5f));
            }
            var pen = new Pen(new SolidColorBrush(ViewportColor("#55C8AE", "#147D69")), 1);
            var selectedPen = new Pen(SelectionBrush, 1.5);
            foreach (var (shape, mesh) in _drawColliders)
            {
                var points = new SkiaSharp.SKPoint[mesh.Lines.Count * 2];
                for (int i = 0; i < mesh.Lines.Count; i++)
                {
                    var a = Project(mesh.Lines[i].Start); var b = Project(mesh.Lines[i].End);
                    points[i * 2] = new((float)a.X, (float)a.Y); points[i * 2 + 1] = new((float)b.X, (float)b.Y);
                }
                var wirePen = SelectedColliders.Contains(shape.Index) ? selectedPen : pen;
                context.Custom(new Rendering.OverlayPrimitiveBatch(new Rect(Bounds.Size), points, ((ISolidColorBrush)wirePen.Brush!).Color, (float)wirePen.Thickness));
            }
        }
        if (ShowBones) DrawBones(context);
        if (ShowParticles)
        {
            var fixedBrush = new SolidColorBrush(ViewportColor("#EF7C81", "#B33745"));
            var dynamicBrush = new SolidColorBrush(ViewportColor("#70B6EC", "#226EAC"));
            foreach (var p in Data.Particles)
            {
                if (!_projectedParticles.TryGetValue(p.Index, out var projected)) continue;
                var selected = Selected.Contains(p.Index);
                context.DrawEllipse(selected ? SelectionBrush : p.Fixed ? fixedBrush : dynamicBrush, null,
                    projected, selected ? 5 : 3.5, selected ? 5 : 3.5);
            }
        }
        DrawTransformGuides(context);
    }
}
