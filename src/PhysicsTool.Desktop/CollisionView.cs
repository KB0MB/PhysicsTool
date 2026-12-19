using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using HKCLTool;
using PhysicsTool.Core;
using PhysicsTool.Desktop.Rendering;
using System.Numerics;

namespace PhysicsTool.Desktop;

internal sealed class CollisionView : UserControl
{
    private readonly PhysicsViewport _view = new() { ShowPhysics = false, CanSelect = true, CanTransform = false, Wireframe = true };
    private const int OverlayOutput = 4;
    private BotwActorCollisionSave? _actorSave;
    private bool _generated, _precise;
    private readonly ComboBox _generationMode = new() {Name="CollisionGenerationMode",ItemsSource=new[]{"Simple","Precise"},SelectedIndex=0};
    private readonly Dictionary<BotwCollisionMesh,bool> _noClimbEdits = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<BotwCollisionMesh> _hiddenRows = new(ReferenceEqualityComparer.Instance);
    private BotwCollisionMesh[] _originalShapes = [];
    private Action? _afterActorSave;
    private readonly ComboBox _target = new() { Name = "CollisionTarget", ItemsSource = new[] { "BotW - Wii U actor (.hkrb)", "BotW - Switch actor (.hkrb)", "BotW - Wii U static (.hksc)", "TotK - Polytope (.bgyml)" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _coordinates = new() { ItemsSource = new[] { "Game / Y up", "Blender / Z up" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly NumericUpDown _scale = Number("CollisionScale", 1, .000001m);
    private readonly NumericUpDown[] _offset = [Number("CollisionX", 0), Number("CollisionY", 0), Number("CollisionZ", 0)];
    private readonly TextBox _bodyName = new() { Text = "RigidBody_0" };
    private readonly CheckBox _compress = new() { Content = "Yaz0 compression (.shksc)" };
    private readonly ListBox _meshRows = new();
    private readonly ContentControl _shapeMaterial = new();
    private readonly TextBlock _source = new() { Text = "No source", TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _summary = new() { Text = "No collision loaded", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { Name = "CollisionStatus", Text = "Ready", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 6) };
    private readonly ProgressBar _progress = new() { IsIndeterminate = true, IsVisible = false, Height = 3 };
    private readonly Button _generate, _export, _fromModel, _delete;
    private (Vector3 Min,Vector3 Max,int Triangles)[] _metrics = [];
    private int[] _owners = [];
    private int _revision;
    internal Task PreviewReady { get; private set; } = Task.CompletedTask;
    private (string Name, IReadOnlyList<VisualModelMesh> Meshes, Matrix4x4 ToLocal)? _sourceModel;
    private readonly Control _inputs;
    private readonly WrapPanel _settings;
    private readonly StackPanel _bodyField;
    private IReadOnlyList<BotwCollisionMesh> _meshes = [];
    private CollisionPreview? _prepared;
    private CollisionSettings? _preparedSettings;
    private string _path = "";
    private bool _busy, _updating;
    internal PhysicsViewport Viewport => _view;
    internal ModelGlControl? ModelSurface { get; }
    internal bool Busy => _busy;
    internal Func<string?, Task>? OpenStaticCompound { get; set; }
    private Window OwnerWindow => TopLevel.GetTopLevel(this) as Window ?? throw new InvalidOperationException("Collision workspace is not attached.");
    private IStorageProvider StorageProvider => OwnerWindow.StorageProvider;

    internal static async Task OpenMapWindow(Window owner,BotwMapView? map,bool graphics,ShrineSceneView? totk=null,bool generateMissing=false)
    {
        var tools=new CollisionView(graphics);
        if (map==null) tools._target.SelectedIndex=3;
        var screen = owner.Screens.ScreenFromWindow(owner);
        var width = .7 * (screen == null ? owner.Bounds.Width : screen.WorkingArea.Width / screen.Scaling);
        var height = .7 * (screen == null ? owner.Bounds.Height : screen.WorkingArea.Height / screen.Scaling);
        var window=new Window { Title="Collision tools",Width=width,Height=height,MinWidth=Math.Min(700,width),MinHeight=Math.Min(480,height),
            WindowStartupLocation=WindowStartupLocation.CenterScreen,Content=tools };
        window.Closing+=(_,e)=> { if (tools.Busy) e.Cancel=true; };
        tools.OpenStaticCompound=async path=>
        {
            var child=new Window {Title="Static compound",Width=900,Height=620,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var editor=new BphscView(child);
            child.Content=editor;
            bool approved=false, confirming=false;
            child.Closing+=async (_,e)=>
            {
                if (approved) return;
                e.Cancel=true;
                if (editor.Busy || confirming) return;
                confirming=true;
                try { if (await editor.CanCloseAsync()) { approved=true; Avalonia.Threading.Dispatcher.UIThread.Post(child.Close); } }
                finally { confirming=false; }
            };
            child.Opened+=async (_,_)=> { if (path!=null) try { await editor.LoadPathAsync(path); } catch(Exception ex) { tools.Error(ex); child.Close(); } };
            await child.ShowDialog(window);
        };
        if (totk?.CollisionSourceModel() is {} source)
        {
            tools._sourceModel = (source.Name, source.Meshes, source.ToLocal);
            tools._source.Text = source.Name;
        }
        if (map?.CollisionSelection() is {} selected)
            window.Opened+=async (_,_)=> await tools.Work("Reading selected actor...",async ()=>
            {
                if (map.CollisionSourceModel(selected.Actor.Name) is {} model)
                    tools._sourceModel = (selected.Actor.Name, model.Meshes, Matrix4x4.Identity);
                var overlay=map.ActorCollisionOverlay;
                var (geometry,save,reason)=await Task.Run(() =>
                {
                    string name=selected.Actor.Name;
                    var pack=selected.Sources.Read($"Actor/Pack/{name}.sbactorpack");
                    if (pack==null) return (new BotwPlacementCollision.ActorGeometry([],1,false),null,(string?)null);
                    var shapes=BotwPlacementCollision.ReadActorPack(BotwSarcArchive.Parse(pack.Bytes),name,default,selected.Sources);
                    BotwActorCollisionSave? save=null; string? reason=null;
                    if (overlay is {} paths && !shapes.Switch)
                    {
                        try { save=new(name,paths.Dump,paths.Mod,pack); }
                        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException) { reason=ex.Message; }
                    }
                    return (shapes,save,reason);
                });
                tools._afterActorSave=map.RefreshActorCollision;
                await tools.LoadActorGeometry(selected.Actor.Name,geometry,save,reason);
                if(generateMissing && save!=null)
                {
                    if(geometry.Meshes.Count==0 && tools._sourceModel is {} src)
                        await tools.GenerateModelPreview(src.Name,src.Meshes,src.ToLocal);
                    else if(geometry.Meshes.Count>0)
                        tools._status.Text="Showing existing actor collision. Generate from Model to replace it.";
                }
            });
        await window.ShowDialog(owner);
    }

    internal async Task LoadActorGeometry(string name,BotwPlacementCollision.ActorGeometry geometry,BotwActorCollisionSave? save,string? reason)
    {
        _source.Text=_path=name;
        _meshes=geometry.Meshes;
        if (save != null)
        {
            _actorSave=save; _originalShapes=geometry.Meshes.ToArray();
            _target.ItemsSource=((string[])_target.ItemsSource!).Append("Selected actor (mod overlay)").ToArray();
        }
        _target.SelectedIndex=save!=null ? OverlayOutput : geometry.Switch ? 1 : 0;
        PopulateMeshes();
        await Rebuild(true);
        if (reason!=null) _status.Text="File export only: "+reason;
        else if (geometry.Meshes.Count==0) _status.Text=save!=null ? "No actor shapes loaded. Generate from Model to create collision for "+name+"." : "No supported actor shapes. Standalone export only.";
        else if (save is {ResourceBody:true,GeneratedResource:false}) _status.Text="Resource-backed body. Generate from Model to replace its collision.";
        else if (geometry.Partial) _status.Text="Some actor shapes are unsupported or bone-bound.";
    }

    internal CollisionView(bool graphics = true)
    {
        var shell = new DockPanel();
        var bar = new WrapPanel { Margin = new Thickness(8) };
        _fromModel = Button("Generate from Model", GenerateFromModelAsync);
        _fromModel.Name = "CollisionFromModel";
        bar.Children.Add(_fromModel);
        ToolTip.SetTip(_generationMode,"Simple fits one box around the model. Precise uses the model triangles (convex hulls for TotK polytope output).");
        bar.Children.Add(_generationMode);
        var wire = new CheckBox { Content = "Wireframe", IsChecked = true, Margin = new Thickness(10,0,0,0) };
        wire.IsCheckedChanged += (_,_) => { _view.Wireframe = wire.IsChecked == true; _view.InvalidateVisual(); };
        bar.Children.Add(wire);
        DockPanel.SetDock(bar, Dock.Top); shell.Children.Add(bar);
        var footer = new StackPanel(); footer.Children.Add(_progress); footer.Children.Add(_status); DockPanel.SetDock(footer, Dock.Bottom); shell.Children.Add(footer);
        var split = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,5,2*") }; split.ColumnDefinitions[0].MinWidth = 200; split.ColumnDefinitions[2].MinWidth = 240;
        var scene = new Grid();
        if (graphics) { var gl = ModelSurface = new ModelGlControl(_view); gl.RenderFailed += _ => _status.Text = "GPU preview unavailable; showing wireframe."; scene.Children.Add(gl); }
        var camera = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        camera.Children.Add(ViewportTools.Icon("Maximize", "Frame collision (Home)", _view.Fit));
        camera.Children.Add(ViewportTools.Icon("ZoomIn", "Zoom in", () => _view.ZoomAt(1, new(_view.Bounds.Width / 2, _view.Bounds.Height / 2))));
        camera.Children.Add(ViewportTools.Icon("ZoomOut", "Zoom out", () => _view.ZoomAt(-1, new(_view.Bounds.Width / 2, _view.Bounds.Height / 2))));
        scene.Children.Add(_view); scene.Children.Add(camera); scene.Children.Add(new ViewportAxes(_view)); split.Children.Add(scene);
        var separator = new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch, ResizeDirection = GridResizeDirection.Columns }; Grid.SetColumn(separator, 1); split.Children.Add(separator);
        var right = new DockPanel { Margin = new Thickness(12) };
        var settings = _settings = new WrapPanel { Margin = new Thickness(12,6), VerticalAlignment = VerticalAlignment.Center };
        void AddSetting(string label, Control control, double width)
        {
            var field = Field(label,control); field.Width = width; field.Margin = new Thickness(0,0,10,4); settings.Children.Add(field);
        }
        AddSetting("Output",_target,220); AddSetting("Coordinates",_coordinates,138);
        AddSetting("Scale",_scale,85);
        for (int i=0;i<3;i++) AddSetting("Offset "+"XYZ"[i],_offset[i],85);
        _bodyField = Field("Rigid body name",_bodyName); _bodyField.Width = 160; settings.Children.Add(_bodyField);
        settings.Children.Add(_compress);
        DockPanel.SetDock(settings,Dock.Bottom); shell.Children.Add(settings);
        var commands = new WrapPanel { Margin = new Thickness(12,4) };
        _generate = Button("Save collision...", () => Save(false)); _generate.Name = "CollisionGenerate";
        _export = Button("Export mesh...", () => Save(true)); _export.Name = "CollisionExport";
        commands.Children.Add(_generate); commands.Children.Add(_export); commands.Children.Add(_summary);
        DockPanel.SetDock(commands,Dock.Bottom); shell.Children.Add(commands);
        var inputs = new DockPanel(); _inputs = inputs;
        var header = new DockPanel { Margin = new Thickness(0,0,0,8) };
        _delete = ViewportTools.Icon("Trash2","Delete selected collision mesh",DeleteSelected);
        _delete.Name = "CollisionDelete"; DockPanel.SetDock(_delete,Dock.Right); header.Children.Add(_delete);
        _source.VerticalAlignment = VerticalAlignment.Center; header.Children.Add(_source);
        DockPanel.SetDock(header,Dock.Top); inputs.Children.Add(header);
        _shapeMaterial.Margin = new Thickness(0,8,0,0);
        DockPanel.SetDock(_shapeMaterial,Dock.Bottom); inputs.Children.Add(_shapeMaterial);
        _meshRows.Name = "CollisionMeshes";
        inputs.Children.Add(_meshRows);
        right.Children.Add(inputs); Grid.SetColumn(right, 2); split.Children.Add(right); shell.Children.Add(split); Content = shell;
        _meshRows.SelectionChanged+=(_,_)=> { UpdateShapeMaterial(); HighlightSelection(); UpdateActions(); };
        _view.SelectionRequested += (ids,_) => SelectMesh(ids.Count == 0 ? -1 : ids[0]);
        void DeleteKey(object? sender, Avalonia.Input.KeyEventArgs e)
        {
            if (e.Key == Avalonia.Input.Key.Delete && !_busy) { DeleteSelected(); e.Handled = true; }
        }
        _meshRows.KeyDown += DeleteKey; _view.KeyDown += DeleteKey;
        DetachedFromVisualTree += (_,_) => ++_revision;
        _target.SelectionChanged += (_, _) => { if (_updating) return; UpdateTarget(); UpdateShapeMaterial(); InvalidatePreview(); };
        _coordinates.SelectionChanged += (_, _) => InvalidatePreview(); _scale.ValueChanged += (_, _) => InvalidatePreview();
        foreach (var number in _offset) number.ValueChanged += (_, _) => InvalidatePreview();
        // These settings change the file writer, not the preview geometry.
        _compress.IsCheckedChanged += (_, _) => UpdateWriterSettings(); _bodyName.TextChanged += (_, _) => UpdateWriterSettings();
        UpdateTarget(); UpdateActions();
    }
    private static NumericUpDown Number(string name, decimal value, decimal minimum = -1000000) => new()
    { Name = name, Value = value, Minimum = minimum, Maximum = 1000000, Increment = .01m, FormatString = "0.######", ShowButtonSpinner = false, HorizontalAlignment = HorizontalAlignment.Stretch };
    private static StackPanel Field(string title, Control control)
    { var panel = new StackPanel { Spacing = 4 }; panel.Children.Add(new TextBlock { Text = title }); panel.Children.Add(control); return panel; }
    private Button Button(string title, Func<Task> action)
    { var b = new Button { Content = title, Margin = new Thickness(0, 0, 6, 0), HorizontalAlignment = HorizontalAlignment.Stretch }; b.Click += async (_, _) => { try { await action(); } catch (Exception ex) { Error(ex); } }; return b; }
    private void Error(Exception ex) => _status.Text = UserFacingExceptionFormatter.Format(ex);
    private void UpdateTarget()
    {
        _compress.IsVisible = _target.SelectedIndex == 2; _bodyField.IsVisible = _target.SelectedIndex is 0 or 1;
        bool direct = _target.SelectedIndex == OverlayOutput;
        _generate.Content = direct ? "Save to actor" : "Export collision...";
        ToolTip.SetTip(_target, direct ? "Save the previewed convex shapes into this actor type's pack in the mod overlay." : _target.SelectedIndex == 3 ? "One convex hull per connected mesh component. Concave gaps may be filled; inspect the hull preview before generating. Material preset names must exist in your game resources." : "Standalone collision output. Actor-pack registration is not changed. Switch HKSC generation is not supported.");
    }
    private CollisionSettings Settings()
    {
        float Value(NumericUpDown n) => n.Value.HasValue ? (float)n.Value.Value : throw new InvalidOperationException("Complete all numeric fields.");
        return new(_target.SelectedIndex == OverlayOutput ? CollisionOutput.WiiUActor : (CollisionOutput)_target.SelectedIndex, Value(_scale), new(Value(_offset[0]), Value(_offset[1]), Value(_offset[2])), _coordinates.SelectedIndex == 1, _compress.IsChecked == true, _bodyName.Text ?? "");
    }
    private void UpdateWriterSettings()
    {
        if (_preparedSettings != null)
            _preparedSettings = _preparedSettings with { Compress = _compress.IsChecked == true, BodyName = _bodyName.Text ?? "" };
    }
    private void InvalidatePreview()
    {
        if (_updating) return;
        PreviewReady = Rebuild(false, true);
    }
    private void UpdateActions()
    {
        _fromModel.IsEnabled = _inputs.IsEnabled = _settings.IsEnabled = !_busy;
        _delete.IsEnabled = !_busy && _meshRows.SelectedIndex >= 0;
        _export.IsEnabled = !_busy && _prepared != null;
        _generate.IsEnabled = _export.IsEnabled && (_target.SelectedIndex!=OverlayOutput || _actorSave is not {ResourceBody:true,GeneratedResource:false} || _generated);
        _generationMode.IsEnabled=!_busy;
        _progress.IsVisible = _busy;
    }
    private async Task Work(string status, Func<Task> action)
    {
        if (_busy) return;
        _busy = true; _status.Text = status; UpdateActions();
        try { await action(); } catch (Exception ex) { Error(ex); } finally { _busy = false; UpdateActions(); }
    }
    private async Task Open(bool model)
    {
        var extensions = model ? PortableModelImporter.Extensions.Select(e => "*" + e).ToArray() : new[] { "*.sbactorpack", "*.hkrb", "*.hksc", "*.shksc", "*.bgyml", "*.yaml", "*.yml", "*.bphsc", "*.bphsc.zs" };
        var files = await StorageProvider.OpenFilePickerAsync(new() { Title = model ? "Import collision source mesh" : "Open actor or collision", FileTypeFilter = [new(model ? "Source meshes" : "Collision resources") { Patterns = extensions }] });
        if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) await LoadPathAsync(path, model,generate:model);
    }
    internal async Task LoadPathAsync(string path, bool model, string? actorEntry = null,bool generate=false)
    {
        if (!model && BphscDocument.IsPath(path))
        {
            if (!_busy && OpenStaticCompound != null) await OpenStaticCompound(path);
            return;
        }
        await Work("Loading collision source...", async () =>
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            var polytope = extension is ".bgyml" or ".yaml" or ".yml";
            bool precise=_generationMode.SelectedIndex==1;
            var loaded = await Task.Run(() =>
            {
                if (!model && actorEntry==null && extension==".sbactorpack")
                {
                    var archive=BotwSarcArchive.Open(path);
                    var actor=Path.GetFileNameWithoutExtension(path);
                    if (archive.Entries.Any(e=>e.Name==$"Actor/ActorLink/{actor}.bxml"))
                    {
                        var geometry=BotwPlacementCollision.ReadActorPack(archive,actor,default);
                        if (geometry.Meshes.Count>0) return ((IReadOnlyList<BotwCollisionMesh>)geometry.Meshes,geometry.Switch ? BotwCollisionPlatform.Switch : BotwCollisionPlatform.WiiU);
                    }
                }
                return model ? (generate ? CollisionWorkflow.GenerateModel(ImportModel(path),precise) : ImportModel(path), BotwCollisionPlatform.WiiU)
                : polytope ? (TotkPolytopeImporter.Import(path), BotwCollisionPlatform.WiiU)
                : BotwCollisionFileImporter.ImportWithPlatform(path, actorEntry);
            });
            var meshes = loaded.Item1;
            var switchSource = !model && !polytope && loaded.Item2 == BotwCollisionPlatform.Switch;
            _updating = true;
            try
            {
                _generated=generate; _precise=generate && precise;
                _meshes = meshes; _path = path; _source.Text = Path.GetFileName(actorEntry ?? path); ToolTip.SetTip(_source, _source.Text);
                _scale.Value = 1; foreach (var value in _offset) value.Value = 0; _coordinates.SelectedIndex = 0;
                if (!model) _target.SelectedIndex = polytope ? 3 : switchSource ? 1 : extension is ".hksc" or ".shksc" ? 2 : 0;
                _compress.IsChecked = extension == ".shksc"; _bodyName.Text = Path.GetFileNameWithoutExtension(path);
                _prepared = null; _preparedSettings = null; PopulateMeshes(); UpdateTarget();
            }
            finally { _updating = false; }
            await Rebuild(true);
            if (switchSource && extension is ".hksc" or ".shksc") _status.Text = "Switch HKSC preview loaded. Switch output is HKRB only; HKSC generation is not supported.";
        });
    }
    private static IReadOnlyList<BotwCollisionMesh> ImportModel(string path)
    {
        if (Path.GetExtension(path).ToLowerInvariant() is not (".bfres" or ".sbfres")) return BotwCollisionMeshImporter.Import(path);
        var model = PortableModelImporter.Load(path);
        return FromMeshes(model.Meshes, Matrix4x4.Identity);
    }

    private static IReadOnlyList<BotwCollisionMesh> FromMeshes(IEnumerable<VisualModelMesh> meshes, Matrix4x4 local)
        => meshes.Where(m => m.Indices.Length >= 3 && !BotwMapMarker.IsMarker(m) && m.Material.Botw is not { MainPass:false }).Select(m => new BotwCollisionMesh { Name = m.Name, Indices = m.Indices.Select(i => checked((int)i)).ToArray(),
            Vertices = Enumerable.Range(0, m.Vertices.Length / 8).Select(i => Vector3.Transform(new Vector3(m.Vertices[i * 8], m.Vertices[i * 8 + 1], m.Vertices[i * 8 + 2]), local)).ToArray() }).ToArray();

    internal async Task GenerateFromModelAsync()
    {
        if (_sourceModel is not {} source) { await Open(true); return; }
        await Work("Generating collision from model...",()=>GenerateModelPreview(source.Name,source.Meshes,source.ToLocal));
    }
    private async Task GenerateModelPreview(string name,IReadOnlyList<VisualModelMesh> model,Matrix4x4 local)
    {
            bool precise=_generationMode.SelectedIndex==1;
            var meshes = await Task.Run(() => CollisionWorkflow.GenerateModel(FromMeshes(model,local),precise));
            if (meshes.Count == 0) throw new InvalidOperationException("The selected model has no collision source triangles.");
            _generated=true; _precise=precise;
            _meshes = meshes; _source.Text = _path = name;
            PopulateMeshes(); await Rebuild(true);
    }
    internal void DeleteSelected()
    {
        int index = _meshRows.SelectedIndex;
        if (_busy || (uint)index >= _meshes.Count) return;
        _hiddenRows.Remove(_meshes[index]); _noClimbEdits.Remove(_meshes[index]);
        _meshes = _meshes.Where((_,i) => i != index).ToArray();
        _meshRows.ItemsSource = _meshes;
        SelectMesh(Math.Min(index,_meshes.Count-1));
        InvalidatePreview();
    }
    private void SelectMesh(int index)
    {
        _meshRows.SelectedIndex = index;
        if (_meshRows.SelectedItem is {} item) _meshRows.ScrollIntoView(item);
    }
    private void HighlightSelection()
    {
        _view.HighlightedEdges.Clear();
        int selected = _meshRows.SelectedIndex;
        if (_prepared != null && selected >= 0)
            for (int i=0;i<_owners.Length;i++)
                if (_owners[i]==selected && !_view.HiddenMeshes.Contains(i)) _view.HighlightedEdges.Add(i);
        _view.InvalidateVisual();
        ModelSurface?.RequestNextFrameRendering();
    }

    private void ApplyVisibility()
    {
        if (_prepared == null) return;
        _view.HiddenMeshes.Clear();
        var lo = new Vector3(float.MaxValue); var hi = new Vector3(float.MinValue);
        int count=0, triangles=0;
        for (int i=0;i<_owners.Length;i++)
        {
            if (_hiddenRows.Contains(_meshes[_owners[i]])) { _view.HiddenMeshes.Add(i); continue; }
            count++; triangles+=_metrics[i].Triangles;
            lo=Vector3.Min(lo,_metrics[i].Min); hi=Vector3.Max(hi,_metrics[i].Max);
        }
        var size=hi-lo;
        _summary.Text=$"{count:N0} of {_owners.Length:N0} meshes visible" +
            (count==0 ? "" : $" / {triangles:N0} triangles   Size: {size.X:G5} x {size.Y:G5} x {size.Z:G5}");
        HighlightSelection(); UpdateActions();
    }

    private void PopulateMeshes()
    {
        _hiddenRows.Clear(); _noClimbEdits.Clear();
        _meshRows.ItemsSource = null;
        _meshRows.ItemTemplate = new FuncDataTemplate<BotwCollisionMesh>((mesh, _) =>
        {
            if (mesh == null) return new TextBlock();
            var row = new Grid { ColumnDefinitions=new("Auto,*") };
            var check=new CheckBox {IsChecked=!_hiddenRows.Contains(mesh),MinWidth=24};
            ToolTip.SetTip(check,"Show in viewport. Hidden meshes are still saved.");
            check.IsCheckedChanged+=(_,_)=>
            {
                if (check.IsChecked==true) _hiddenRows.Remove(mesh); else _hiddenRows.Add(mesh);
                ApplyVisibility();
            };
            var label=new TextBlock {Text=mesh.Name,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
            ToolTip.SetTip(label,$"{mesh.Name}: {mesh.TriangleCount:N0} triangles"); Grid.SetColumn(label,1);
            row.Children.Add(check); row.Children.Add(label); return row;
        });
        _meshRows.ItemsSource = _meshes;
        if (_meshes.Count>0) _meshRows.SelectedIndex=0;
    }
    private void UpdateShapeMaterial()
    {
        if (_meshRows.SelectedItem is not BotwCollisionMesh mesh) { _shapeMaterial.Content=null; return; }
        if (_target.SelectedIndex==3)
        {
            var edit=new TextBox { Text=mesh.Material };
            edit.TextChanged+=(_,_)=> { if (mesh.Material != (edit.Text??"")) { mesh.Material=edit.Text??""; InvalidatePreview(); } };
            _shapeMaterial.Content=Field("Selected shape material",edit);
        }
        else
        {
            var edit=new ComboBox { ItemsSource=BotwCollisionMaterials.Names,SelectedItem=mesh.Material,HorizontalAlignment=HorizontalAlignment.Stretch };
            edit.SelectionChanged+=(_,_)=> { if (edit.SelectedItem is string value && mesh.Material != value) {mesh.Material=value; InvalidatePreview();} };
            var field=Field("Selected shape material",edit);
            if (_target.SelectedIndex==OverlayOutput && !_precise && _actorSave is { ResourceBody:false } save)
            {
                bool authored=save.HasNoClimb(Array.IndexOf(_originalShapes,mesh));
                var noClimb=new CheckBox { Name="CollisionNoClimb", Content="NoClimb",
                    IsChecked=_noClimbEdits.GetValueOrDefault(mesh,authored) };
                ToolTip.SetTip(noClimb,"Prevent climbing on this collision shape.");
                noClimb.IsCheckedChanged+=(_,_)=>
                {
                    bool value=noClimb.IsChecked==true;
                    if (value==authored) _noClimbEdits.Remove(mesh); else _noClimbEdits[mesh]=value;
                };
                field.Children.Add(noClimb);
            }
            _shapeMaterial.Content=field;
        }
    }
    internal Task PrepareAsync() => PreviewReady;
    private async Task Rebuild(bool frame, bool debounce = false)
    {
        int revision = ++_revision;
        _prepared = null; _preparedSettings = null; _view.ModelItemPicker = null; HighlightSelection(); UpdateActions();
        if (_meshes.Count == 0)
        {
            _view.SetModel(null); _summary.Text = "0 meshes"; _status.Text = "No meshes included."; return;
        }
        try
        {
            if (debounce) await Task.Delay(120);
            if (revision != _revision) return;
            var settings = Settings(); var path = _path; bool direct = _target.SelectedIndex == OverlayOutput && !_precise && _actorSave?.ResourceBody!=true;
            // Coordinates and indices are immutable; only the row settings can change while preparing.
            var inputs = _meshes.Select(m => new BotwCollisionMesh { Name=m.Name, Material=m.Material,
                Included=true, Vertices=m.Vertices, Indices=m.Indices }).ToArray();
            var result = await Task.Run(() =>
            {
                var preview = CollisionWorkflow.Prepare(inputs,settings);
                if (direct) preview = new(preview.Meshes.Select(m=>TotkPolytopeBuilder.Hull(m.Name,m.Vertices,m.Material)).ToArray(),null);
                var owners = preview.Polytope?.SourceIndices.ToArray() ?? Enumerable.Range(0,inputs.Length).ToArray();
                var model = BotwCollisionVisualModel.Create(preview.Meshes,path);
                var metrics=preview.Meshes.Select(m=>(m.Vertices.Aggregate(Vector3.Min),m.Vertices.Aggregate(Vector3.Max),m.TriangleCount)).ToArray();
                return (preview,owners,model,metrics,picking:new ShrineModelPicking(model,owners));
            });
            if (revision != _revision) return;
            _prepared = result.preview; _preparedSettings = settings; UpdateWriterSettings(); _owners = result.owners;
            if (frame || _view.Model == null) _view.SetModel(result.model);
            else _view.SetModelPose(result.model);
            _view.ModelItemPicker = (o,d) => result.picking.Pick(o,d,_view.HiddenMeshes);
            _metrics=result.metrics;
            ApplyVisibility();
            _status.Text = "Collision preview ready.";
        }
        catch (Exception ex) when (revision == _revision) { _view.SetModel(null); _summary.Text = ""; Error(ex); }
        catch (Exception) when (revision != _revision) { }
        finally { if (revision == _revision) UpdateActions(); }
    }
    internal async Task Save(bool meshExport)
    {
        if (_prepared == null || _preparedSettings == null) await PrepareAsync();
        if (_prepared == null || _preparedSettings == null) return;
        if (!meshExport && _target.SelectedIndex == OverlayOutput && _actorSave is {} save)
        {
            var preview = _prepared;
            var shapeSources = _owners.Select(i=>new BotwActorCollisionSave.ShapeSource(
                Array.IndexOf(_originalShapes,_meshes[i]),_noClimbEdits.TryGetValue(_meshes[i],out bool value) ? value : null)).ToArray();
            var enable=save.RuntimeProfile is {} next ? new CheckBox { Name="EnableRuntimeCollision", Content="Enable runtime collision",IsChecked=false } : null;
            string profileNote=enable==null ? "" : $"\n\n{save.Profile} may leave this shape inactive in-game. Enable runtime collision to switch to {save.RuntimeProfile}, or leave it unchecked to keep the current profile.";
            if (!await Dialogs.Confirm(OwnerWindow,"Save actor collision",
                $"Apply {preview.Meshes.Count} collision meshes to {Path.GetFileNameWithoutExtension(save.Destination)} in the mod overlay? This affects every placement of this actor type.{profileNote}\n\n{save.Destination}",enable)) return;
            bool convert=enable?.IsChecked==true;
            await Work("Saving actor collision...",async () =>
            {
                await Task.Run(()=>save.Save(preview.Meshes,shapeSources,_precise,_generated && !_precise,convert));
                _status.Text=(convert ? $"Enabled runtime collision ({save.Profile}). " : "")+"Saved actor collision to "+save.Destination;
                _afterActorSave?.Invoke();
            });
            return;
        }
        var extension = meshExport ? ".dae" : CollisionWorkflow.Extension(_preparedSettings);
        var file = await StorageProvider.SaveFilePickerAsync(new() { Title = meshExport ? "Export collision mesh" : "Generate collision", ShowOverwritePrompt = true,
            SuggestedFileName = Path.GetFileNameWithoutExtension(_path) + "_collision" + extension, DefaultExtension = extension.TrimStart('.'),
            FileTypeChoices = meshExport ? [new("Collada") { Patterns = ["*.dae"] }, new("FBX") { Patterns = ["*.fbx"] }] : [new("Collision") { Patterns = ["*" + extension] }] });
        if (file?.TryGetLocalPath() is { } path) await WriteAsync(path, meshExport);
    }
    internal Task WriteAsync(string path, bool meshExport = false) => Work("Writing and validating collision...", async () =>
    {
        var preview = _prepared ?? throw new InvalidOperationException("No valid collision preview is available.");
        var settings = _preparedSettings ?? throw new InvalidOperationException("No valid collision preview is available.");
        await Task.Run(() => CollisionWorkflow.Write(preview, settings, path, _path, meshExport));
        _status.Text = "Saved " + Path.GetFileName(path);
    });
}
