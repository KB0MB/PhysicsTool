using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using HKCLTool;
using PhysicsTool.Core;
using PhysicsTool.Desktop.Rendering;
using System.Numerics;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace PhysicsTool.Desktop;

internal sealed partial class ShrineSceneView : UserControl
{
    private readonly Window _owner;
    private readonly PhysicsViewport _view = new() { ShowPhysics=false, ShowEmission = true, ShowGrid = false, ShowBones = false, ShowColliders = false, ShowParticles = false, ShowModelSelectionBounds = false, CanTransform = false, FlyNavigation = true, ContextMenu = null };
    private readonly TextBox _search = new() { Name = "ShrineActorSearch", PlaceholderText = "Search actor, name, hash or group" };
    private readonly ListBox _actors = new() { Name = "ShrineActors", SelectionMode = SelectionMode.Multiple };
    private readonly StackPanel _details = new() { Spacing = 10, Margin = new Thickness(12) };
    private readonly TextBlock _status = new() { Text = "No map scene loaded", TextWrapping = TextWrapping.Wrap };
    private readonly Button _open, _deselect;
    private readonly Grid _pages = new();
    private readonly Control _browser, _editor;
    private readonly Border _loadingCover = new() { Background = new SolidColorBrush(Color.FromRgb(36,40,41)), IsVisible = false };
    private readonly TextBox _root = new() { Name = "ShrineRoot", PlaceholderText = "TOTK romfs folder" };
    private readonly TextBox _sceneSearch = new() { Name = "ShrineSceneSearch", PlaceholderText = "Search map scenes" };
    private readonly ListBox _scenes = new() { Name = "ShrineScenes" };
    private readonly TextBlock _catalogStatus = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _scan, _browse, _load, _viewYaml;
    private readonly Button _cancel;
    private readonly Button _editorCancel;
    private TaskCompletionSource? _busyComplete;
    private CancellationTokenSource? _cancellation;
    private IReadOnlyList<ShrineSceneEntry> _entries = [];
    private ShrineSceneAssets? _assets;
    private CancellationTokenSource? _particleLoad;
    private BotwMapSelector? _sceneMap;
    private ShrineModelPicking? _picking;
    internal ShrineSceneAssets? Assets => _assets;
    internal ModelGlControl? ModelSurface { get; }
    private ShrineSceneDocument? _document;
    private ShrinePlacementEditor? _editing;
    internal ShrinePlacementEditor? Editing => _editing;
    private int[] _moving = [];
    private readonly Button _save, _undo, _redo, _duplicate, _delete, _addActor;
    private readonly CheckBox _showMarkers = new() { Content = "Show invisible actors" };
    private (int Mesh,int Actor)[] _markers = [];
    private readonly CheckBox _restored = new() { Name="RestoredRegion", Content="Restored region", IsChecked=true, IsVisible=false };
    private enum PreviewRegion { Other, Desert, Thunderhead, Hebra, Eldin }
    private PreviewRegion _previewRegion;
    private readonly Dictionary<PreviewRegion,bool> _restoredStates = new() { [PreviewRegion.Other] = true };
    private readonly HashSet<int> _inactiveActors = [];
    internal CheckBox ParticleEffects { get; } = new() { Content = "Particle Effects", IsChecked = true, IsVisible = false };
    internal CheckBox OpenShrines { get; } = new() { Content = "Open shrines", IsVisible = false };
    internal CheckBox ActiveDevices { get; } = new() { Content = "Active Zonai devices", IsVisible = false };
    private readonly ComboBox _relief = new() { ItemsSource=new[] {"Broken Zora relief","Repaired Zora relief","All relief placements"}, SelectedIndex=0, IsVisible=false };
    internal ComboBox SanctumState { get; } = new() {
        Name="SanctumState", ItemsSource=new[] { "Sanctum: Approach", "Sanctum: Battle", "Sanctum: Cleared", "All sanctum placements" },
        SelectedIndex=(int)SanctumPhase.Cleared, IsVisible=false };
    private readonly HashSet<int> _inactiveMeshes = [];
    private bool _selecting;
    internal bool Busy { get; private set; }
    internal PhysicsViewport Viewport => _view;
    internal CheckBox RegionalState => _restored;
    internal ComboBox ReliefState => _relief;
    internal Func<string?, Task>? OpenCompound { get; set; }

    internal ShrineSceneView(Window owner, bool graphics = true, string? initialRoot = null)
    {
        _owner = owner;
        var shell = new DockPanel { Margin = new Thickness(12) };
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        _open = Command("Sections", Open); bar.Children.Add(_open);
        _save = Command("Export placements", Save); bar.Children.Add(_save);
        _undo = Command("Undo", () => { _view.FinishTransform(false); _editing?.Undo(); RefreshEdit(); return Task.CompletedTask; }); bar.Children.Add(_undo);
        _redo = Command("Redo", () => { _view.FinishTransform(false); _editing?.Redo(); RefreshEdit(); return Task.CompletedTask; }); bar.Children.Add(_redo);
        Button Icon(string name, string tip, Func<Task> action) => ViewportTools.Icon(name, tip, async () =>
        {
            try { await action(); } catch (Exception ex) { _status.Text = ex.Message; }
        });
        _addActor = Icon("Plus", "Add actor", AddActorAsync); bar.Children.Add(_addActor);
        _duplicate = Icon("Copy", "Duplicate selected actors (Shift+D)", DuplicateActors); _duplicate.Name = "DuplicateActor"; bar.Children.Add(_duplicate);
        _delete = Icon("Trash2", "Delete selected actors", DeleteActors); _delete.Name = "DeleteActor"; bar.Children.Add(_delete);
        _deselect = Command("Deselect", () => { _view.FinishTransform(false); SetSelection([]); _view.Focus(); return Task.CompletedTask; }); bar.Children.Add(_deselect);
        bar.Children.Add(ViewportTools.Icon("Focus", "Frame selected", _view.FrameSelected));
        var options = new StackPanel { Spacing = 8, Margin = new Thickness(10) };
        options.Children.Add(_showMarkers);
        options.Children.Add(_restored);
        options.Children.Add(_relief);
        options.Children.Add(SanctumState);
        options.Children.Add(_materialAnimations);
        options.Children.Add(ParticleEffects);
        options.Children.Add(OpenShrines);
        OpenShrines.IsCheckedChanged += (_,_) => RefreshRegion();
        options.Children.Add(ActiveDevices);
        ActiveDevices.IsCheckedChanged += (_,_) => RefreshRegion();
        ParticleEffects.IsCheckedChanged += (_,_) => RefreshRegion();
        options.Children.Add(_sunShadows);
        _relief.SelectionChanged += (_,_) => RefreshRegion();
        SanctumState.SelectionChanged += (_,_) => RefreshRegion();
        _restored.IsCheckedChanged += (_,_) => RefreshRegion();
        _showMarkers.IsCheckedChanged += (_,_) => ApplyMarkerVisibility();
        var emission = new CheckBox { Content = "Emission", IsChecked = true };
        emission.IsCheckedChanged += (_,_) => { _view.ShowEmission = emission.IsChecked == true; ModelSurface?.RequestNextFrameRendering(); };
        options.Children.Add(emission);
        bar.Children.Add(new Button { Content = "Render settings", Flyout = new Flyout { Content = options } });
        var speed = new Slider { Name = "SceneCameraSpeed", Minimum = 1, Maximum = 100, Value = 12, Width = 160, Margin = new Thickness(6, 0) };
        speed.ValueChanged += (_, _) => _view.CameraSpeed = speed.Value;
        ToolTip.SetTip(speed, "Camera speed"); bar.Children.Add(speed);
        foreach (var control in bar.Children)
        {
            control.Margin = new Thickness(0, 0, 8, 4);
            control.VerticalAlignment = VerticalAlignment.Center;
        }
        var collisionOptions = Command("Collision Options", () => Busy ? Task.CompletedTask : CollisionView.OpenMapWindow(owner,null,graphics,this));
        collisionOptions.Name = "MapCollisionTools";
        var top = new DockPanel();
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0,0,0,0) };
        tools.Children.Add(collisionOptions);
        DockPanel.SetDock(tools,Dock.Right); top.Children.Add(tools); top.Children.Add(bar);
        DockPanel.SetDock(top,Dock.Top); shell.Children.Add(top);
        var footer = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        _editorCancel = Command("Cancel", CancelLoad);
        _editorCancel.Name = "CancelMapLoad";
        _editorCancel.MinWidth = 90;
        _editorCancel.IsVisible = false;
        DockPanel.SetDock(_editorCancel, Dock.Right);
        footer.Children.Add(_editorCancel);
        footer.Children.Add(_status);
        DockPanel.SetDock(footer, Dock.Bottom);
        shell.Children.Add(footer);
        var grid = new Grid { ColumnDefinitions = new("240,5,*,5,250"), Margin = new Thickness(0, 8, 0, 0) };
        grid.ColumnDefinitions[0].MinWidth = 180; grid.ColumnDefinitions[2].MinWidth = 280; grid.ColumnDefinitions[4].MinWidth = 180;
        var left = new DockPanel(); var filters = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 8) };
        filters.Children.Add(_search); DockPanel.SetDock(filters, Dock.Top); left.Children.Add(filters); left.Children.Add(_actors); grid.Children.Add(left);
        _actors.ItemTemplate = new FuncDataTemplate<ShrineActor>((a, _) => new TextBlock { Text = a?.ToString(), TextTrimming = TextTrimming.CharacterEllipsis });
        foreach (int column in new[] { 1, 3 }) { var split = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, HorizontalAlignment = HorizontalAlignment.Stretch }; Grid.SetColumn(split, column); grid.Children.Add(split); }
        var scene = new Grid();
        if (graphics) { ModelSurface = new ModelGlControl(_view) { TintSceneActors = true, StageSceneUploads = true, Brightness = 1 }; ModelSurface.RenderFailed += message => _status.Text = "Model renderer: " + message; scene.Children.Add(ModelSurface); }
        scene.Children.Add(_view); scene.Children.Add(new ViewportAxes(_view));
        scene.Children.Add(new BotwMapSelector.CameraMap(_view, () => _sceneMap, _maps));
        scene.Children.Add(_loadingCover); Grid.SetColumn(scene, 2); grid.Children.Add(scene);
        var detail = new ScrollViewer { Content = _details }; Grid.SetColumn(detail, 4); grid.Children.Add(detail); shell.Children.Add(grid);
        _editor = shell; _editor.IsVisible = false;
        var browser = new DockPanel { Margin = new Thickness(16), HorizontalAlignment = HorizontalAlignment.Stretch };
        var heading = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 12) };
        _browse = Command("Browse", BrowseRoot); _scan = Command("Reload", Scan);
        BuildOptions(heading, _browse, _scan, initialRoot == null);
        heading.Children.Add(_layers); heading.Children.Add(_sceneSearch); DockPanel.SetDock(heading, Dock.Top); browser.Children.Add(heading);
        var actions = new StackPanel { Spacing = 10, Margin = new Thickness(0, 12, 0, 0) };
        actions.Children.Add(_islands); actions.Children.Add(_catalogStatus);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        _viewYaml=Command("View YAML",ViewSectionYaml); buttons.Children.Add(_viewYaml);
        _load = Command("Open scene", LoadSelected); _load.IsEnabled = false; buttons.Children.Add(_load);
        _cancel = Command("Cancel", CancelLoad); _cancel.IsVisible = false; buttons.Children.Add(_cancel);
        actions.Children.Add(buttons); DockPanel.SetDock(actions, Dock.Bottom); browser.Children.Add(actions); browser.Children.Add(BuildPicker());
        _scenes.ItemTemplate = new FuncDataTemplate<ShrineSceneEntry>((entry, _) => entry == null ? null : new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new BotwMapSelector.ShrineBadge(_maps[1],Path.GetFileName(entry.RelativePath)) { Width=28,Height=28 }, new TextBlock { Text = ShrineLabel(entry), VerticalAlignment=VerticalAlignment.Center } } });
        _scenes.SelectionChanged += (_, _) => UpdateOpen();
        _scenes.DoubleTapped += async (_, _) => { try { await LoadSelected(); } catch (Exception ex) { _catalogStatus.Text = ex.Message; } };
        _scenes.KeyDown += async (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { e.Handled = true; try { await LoadSelected(); } catch (Exception ex) { _catalogStatus.Text = ex.Message; } } };
        _sceneSearch.TextChanged += (_, _) => FilterScenes();
        _root.Text = initialRoot ?? ActorBrowserPaths.Read(AppDataPaths.SettingsFile("actor-folders.json")).Totk;
        _root.TextChanged += (_,_)=>UpdateOpen(); _mod.TextChanged += (_,_)=>UpdateOpen();
        _browser = browser; _pages.Children.Add(_browser); _pages.Children.Add(_editor); Content = _pages;
        bool attempted = false;
        AttachedToVisualTree += async (_, _) => { if (!attempted && !string.IsNullOrWhiteSpace(_root.Text)) { attempted = true; try { await Scan(); } catch (Exception ex) { _catalogStatus.Text = ex.Message; } } };
        _search.TextChanged += (_, _) => Filter();
        _actors.SelectionChanged += (_, _) => Selected(); _actors.DoubleTapped += (_, _) => _view.FrameSelected();
        _view.SelectionRequested += (ids, operation) =>
        {
            if (_document == null) return;
            if (_actors.ItemsSource is IEnumerable<ShrineActor> visible && ids.Except(visible.Select(a => a.Index)).Any()) { _search.Text = ""; }
            var selected = operation == SelectionOperation.Replace ? new HashSet<int>() : SelectedActors().Select(a => a.Index).ToHashSet();
            foreach (int id in ids) if (operation != SelectionOperation.Toggle || !selected.Remove(id)) selected.Add(id);
            SetSelection(selected);
            if (_actors.SelectedItem != null) _actors.ScrollIntoView(_actors.SelectedItem);
        };
        _deselect.IsEnabled = false;
        _view.SelectionOrientation = () => _actors.SelectedItem is ShrineActor a &&
            Matrix4x4.Decompose(a.WorldTransform, out _, out var rotation, out _) ? Matrix4x4.CreateFromQuaternion(rotation) : null;
        _save.IsEnabled = _undo.IsEnabled = _redo.IsEnabled = _duplicate.IsEnabled = _delete.IsEnabled = false;
        _view.TransformStarted += () => _moving = SelectedActors().Select(a => a.Index).ToArray();
        _view.TransformPreview += delta =>
        {
            if (_editing != null && _moving.Length > 0) _view.SetModelPose(_editing.PreviewTransform(_moving, delta));
        };
        _view.AddHandler(KeyDownEvent, (_,e) =>
        {
            if (!_view.TransformActive || !(_view.IsTransformShortcut(e) || e.Key == Key.S && e.KeyModifiers == KeyModifiers.None)) return;
            e.Handled = true; _view.FinishTransform(true);
            _view.TransformKey(new KeyEventArgs { Key=e.Key, KeyModifiers=e.Key==Key.S ? KeyModifiers.Shift : e.KeyModifiers });
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _view.TransformFinished += delta =>
        {
            try
            {
                if (_editing != null && _moving.Length > 0 && delta is { } transform)
                    _editing.TransformTogether(_moving, transform);
            }
            catch (Exception ex) { _status.Text = ex.Message; }
            finally { _moving = []; RefreshEdit(); }
        };
        AddHandler(KeyDownEvent,async (_,e)=>
        {
            if(Busy || !_editor.IsVisible || _view.TransformActive || _view.FlyLooking || !_view.IsTransformShortcut(e) ||
                _editing is not {} editor || _actors.SelectedItem==null || e.Source is not Control source ||
                source is TextBox or NumericUpDown or ComboBox || source.GetVisualAncestors().Any(p=>p is TextBox or NumericUpDown or ComboBox or AutoCompleteBox))return;
            e.Handled=true;
            if(!_view.CanTransform && !editor.PlacementOnly && editor.CanChangeEditMode &&
                SelectedActors().Select(a => editor.EditRestriction(a.Index)).FirstOrDefault(r => r != null)
                    ?.Contains("Enable Placement only", StringComparison.Ordinal) == true)
            {
                if(!await Dialogs.Confirm(_owner,"Edit placement only","This scene has no editable baked collision. Edit placements without moving collision?"))return;
                editor.SetPlacementOnly(true); Selected();
            }
            if(!_view.CanTransform)
            {
                _status.Text=SelectedActors().Select(a=>editor.EditRestriction(a.Index)).FirstOrDefault(m=>m!=null) ?? "This selection cannot be transformed.";
                return;
            }
            _view.Focus(); _view.TransformKey(e);
        },Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, async (_, e) =>
        {
            if (e.Key != Key.D || e.KeyModifiers != KeyModifiers.Shift || Busy || !_editor.IsVisible ||
                _view.TransformActive || _view.FlyLooking || !_duplicate.IsEnabled || !(_view.IsKeyboardFocusWithin || _actors.IsKeyboardFocusWithin)) return;
            e.Handled = true;
            try { await DuplicateActors(); } catch (Exception ex) { _status.Text = ex.Message; }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, async (_, e) =>
        {
            bool sceneFocus = e.Source is Control source && (source == _view || source == _actors || source.GetVisualAncestors().Contains(_actors));
            if (!Busy && !e.Handled && sceneFocus && !_view.TransformActive)
            {
                if (e.Key == Key.D && e.KeyModifiers == KeyModifiers.Control && !_view.FlyLooking && _duplicate.IsEnabled)
                { e.Handled = true; try { await DuplicateActors(); } catch (Exception ex) { _status.Text = ex.Message; } return; }
                if (e.Key == Key.Delete && e.KeyModifiers == KeyModifiers.None && _delete.IsEnabled)
                { e.Handled = true; try { await DeleteActors(); } catch (Exception ex) { _status.Text = ex.Message; } return; }
            }
            if (Busy || _editing == null || !e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
            if (e.Key == Key.S) { e.Handled = true; await Save(); }
            else if (e.Key == Key.Z && e.Source is not TextBox)
            { e.Handled = true; _view.FinishTransform(false); if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) _editing.Redo(); else _editing.Undo(); RefreshEdit(); }
        }, Avalonia.Interactivity.RoutingStrategies.Bubble);
    }
    private Button Command(string text, Func<Task> action)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0) };
        b.Click += async (_, _) => { try { await action(); } catch (Exception ex) { _catalogStatus.Text = _status.Text = ex.Message; } }; return b;
    }
    private Task Open()
    {
        _view.FinishTransform(false); ShowBrowser(true); return Task.CompletedTask;
    }
    private Task DuplicateActors()
    {
        if (Busy || _editing == null) return Task.CompletedTask;
        _view.FinishTransform(false);
        var added = _editing.Duplicate(SelectedActors().Select(a => a.Index));
        RefreshEdit(); SetSelection(added);
        if (_actors.SelectedItem != null) _actors.ScrollIntoView(_actors.SelectedItem);
        _status.Text = _editing.UpdatesCompound ? $"Duplicated {added.Count} actor(s), including their supported collision. The copies are selected." : $"Duplicated {added.Count} actor placement(s).";
        _view.Focus(); return Task.CompletedTask;
    }
    private async Task DeleteActors()
    {
        if (Busy || _editing == null) return;
        _view.FinishTransform(false);
        var selected = SelectedActors(); if (selected.Length == 0) return;
        string message = _editing.PlacementOnly ? $"Delete {selected.Length} selected actor placement(s)? Baked collision will not be removed. You can undo this change."
            : _editing.UpdatesCompound ? $"Delete {selected.Length} selected actor(s) and their collision? You can undo this change."
            : $"Delete {selected.Length} selected actor(s)? You can undo this change.";
        if (!await Dialogs.Confirm(_owner, "Delete actors", message)) return;
        _editing.Delete(selected.Select(a => a.Index)); RefreshEdit();
        SetSelection(_editing.Scene.Actors.Skip(Math.Min(selected.Min(a => a.Index), Math.Max(0, _editing.Scene.Actors.Count - 1))).Take(1).Select(a => a.Index));
        _status.Text = _editing.UpdatesCompound ? $"Deleted {selected.Length} actor(s) and their supported collision." : $"Deleted {selected.Length} actor placement(s)."; _view.Focus();
    }
    private void ShowBrowser(bool browser) { _browser.IsVisible = browser; _editor.IsVisible = !browser; if(browser) PaintMaps(); else if(!Busy) _view.Focus(); }
    private async Task BrowseRoot()
    {
        var folders = await _owner.StorageProvider.OpenFolderPickerAsync(new() { Title = "TOTK romfs folder" });
        if (folders.FirstOrDefault()?.TryGetLocalPath() is { } path) { _root.Text = path; await Scan(); }
    }
    internal async Task Scan()
    {
        if (!Busy && await CanCloseAsync()) await ScanCore();
    }
    private void ClearCachedScene()
    {
        _particleLoad?.Cancel();
        _particleLoad=null;
        _chestItems = null;
        _sceneMap=null; _loadedAtlas=null; _editing=null; _assets=null; _document=null; _picking=null;
        ParticleEffects.IsVisible = false;
        OpenShrines.IsVisible = false;
        ActiveDevices.IsVisible = false;
        if (ModelSurface != null)
        {
            ModelSurface.SampleMaterials = null;
            ModelSurface.TotkSky = null;
        }
        _moving=[]; _markers=[]; _actors.ItemsSource=null; _details.Children.Clear();
        _view.SetModel(null); _view.ModelItemPicker=null; _view.ModelSelectionBounds=null;
        _view.Selected.Clear(); _view.HiddenMeshes.Clear(); _view.Data=new(); _view.CanTransform=false;
    }
    internal void Unload()
    {
        _atlas=null; _entries=[]; _overlay=null; _scannedRoot=null; _modified.Clear();
        ClearCachedScene();
        _refreshing=true;
        try {
            foreach(var map in _maps) { map.SetSections([]); map.SetShrines([]); map.SetShrineIcon(null); }
            _scenes.ItemsSource=null; _islands.ItemsSource=null;
        } finally { _refreshing=false; }
    }
    private async Task ViewSectionYaml()
    {
        if (Busy || !SourcesCurrent || SelectedEntry is not {} entry) return;
        bool sameScene = _assets?.Model.SourcePath==entry.Path;
        if (_editing?.Dirty==true && (sameScene || _overlay==null))
        {
            if (!await Dialogs.Confirm(_owner,"Unsaved 3D edits","Discard unsaved 3D changes and open the placement YAML from disk?")) return;
            ClearCachedScene();
        }
        string root=ShrineSceneCatalog.Root(_scannedRoot!);
        var title=entry.RelativePath.Replace('\\','/').StartsWith("SmallDungeon/") ? ShrineLabel(entry) : entry.RelativePath;
        var editor=new TotkSectionYamlWindow(root,_overlay,_scannedMod??"",entry,title);
        await editor.ShowDialog(_owner);
        if (!editor.WroteFiles) return;
        if (editor.ModPath!=_scannedMod)
        {
            _mod.Text=editor.ModPath;
            await ScanCore();
        }
        else
        {
            if (sameScene) ClearCachedScene();
            _modified.Add(entry.RelativePath);
            ConfigureMaps(); RefreshPicker();
        }
        _catalogStatus.Text="Saved placement YAML: "+title;
    }
    private async Task ScanCore()
    {
        _scannedRoot=null; ClearCachedScene();
        SetBusy(true); _catalogStatus.Text = "Finding map scenes...";
        try
        {
            var root = ShrineSceneCatalog.Root(_root.Text?.Trim() ?? "");
            var scan = _cancellation!;
            var progress = new Progress<string>(message => {
                if (ReferenceEquals(scan, _cancellation) && !scan.IsCancellationRequested) _catalogStatus.Text = message;
            });
            var cache = AppDataPaths.SettingsFile("totk-section-catalog.json");
            var token=scan.Token;
            var mod=_mod.Text?.Trim() ?? "";
            _overlay=mod.Length==0 ? null : new TotkMapOverlay(root,mod);
            _atlas=await Task.Run(()=>new TotkSectionAtlas(root,_overlay,AppDataPaths.SettingsFile("totk-map-tiles"),token),token);
            foreach(var misses in _missing) misses.Clear();
            foreach(var map in _maps) map.ClearTiles();
            PaintMaps();
            var entries=await Task.Run(()=>ShrineSceneCatalog.Scan(root,token,progress,cache,mapLayersOnly:true,overlay:_overlay),token);
            await Task.Run(()=>_atlas.IndexScenes(entries,token),token);
            _entries=entries;
            _modified=await Task.Run(()=>entries.Where(e=>_overlay?.Overrides(e).Any()==true).Select(e=>e.RelativePath).ToHashSet(),token);
            token.ThrowIfCancellationRequested();
            ConfigureMaps();
            _scannedMod=mod; _scannedRoot=_root.Text?.Trim(); SaveOptions();
            if (_remember) {
                var settings=AppDataPaths.SettingsFile("actor-folders.json"); var paths=ActorBrowserPaths.Read(settings); paths.Totk=root;
                HKCLTool.AtomicFile.WriteAllBytes(settings,System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(paths));
            }
            FilterScenes();
        }
        catch (OperationCanceledException) { _catalogStatus.Text = "Scan cancelled."; }
        finally { SetBusy(false); }
    }
    private void FilterScenes()
    {
        RefreshPicker();
    }
    private async Task LoadSelected()
    {
        if (!Busy && SourcesCurrent && SelectedEntry is { } entry)
        {
            var landmark = SelectedView;
            if (_document != null && _loadedAtlas == _atlas && _assets?.Model.SourcePath == entry.Path &&
                (_loadedBakeSize == BakeSize || !TotkTerrain.TryCell(entry.Path,out _,out _)))
            {
                RegionalVisibility(_editing!.Model); Filter(); ShowBrowser(false);
            }
            else await LoadPathAsync(entry.Path, landmark == null && ShowingMap && !entry.IsTemple ? ActiveMap?.Spawn : null);
            if (landmark != null && _assets?.Model.SourcePath == entry.Path && !_browser.IsVisible)
            {
                _view.StartFlyAt(landmark.Eye);
                _view.Orbit(landmark.Yaw,landmark.Pitch);
            }
        }
    }
    internal Task CancelLoad()
    {
        var completed = _busyComplete?.Task ?? Task.CompletedTask;
        _cancellation?.Cancel();
        return completed;
    }
    private void SetBusy(bool busy, bool cancellable = true)
    {
        Busy = busy; _open.IsEnabled = _scan.IsEnabled = _browse.IsEnabled = _root.IsEnabled = _mod.IsEnabled = _browseMod.IsEnabled = !busy;
        UpdateOpen(); _editorCancel.IsVisible = _cancel.IsVisible = busy && cancellable;
        _view.IsEnabled = _actors.IsEnabled = _details.IsEnabled = !busy;
        _save.IsEnabled = !busy && _editing != null; _undo.IsEnabled = !busy && _editing?.CanUndo == true; _redo.IsEnabled = !busy && _editing?.CanRedo == true;
        _addActor.IsEnabled = !busy && _editing != null;
        if (busy) _duplicate.IsEnabled = _delete.IsEnabled = false;
        else UpdatePopulationActions();
        if (busy && cancellable)
        {
            _cancellation = new();
            _busyComplete = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        else if (!busy)
        {
            _cancellation?.Dispose(); _cancellation = null;
            _busyComplete?.TrySetResult(); _busyComplete = null;
        }
    }
    internal async Task LoadPathAsync(string path, Vector2? spawn = null)
    {
        if (Busy) return;
        if (!await CanCloseAsync()) return;
        SetBusy(true);
        bool published=false;
        var load = _cancellation!;
        var token = load.Token;
        _loadingCover.IsVisible = true;
        _restored.IsVisible = _relief.IsVisible = SanctumState.IsVisible = false;
        _actors.IsVisible = _details.IsVisible = false;
        ShowBrowser(false);
        string section = ShrineSceneCatalog.SceneName(Path.GetFileName(path));
        bool surface = Path.GetFileName(Path.GetDirectoryName(path)) == "MainField";
        bool desert = section == "A-8" && surface;
        var region = TotkPtcl.ClimateFor(surface ? section : null) switch
        {
            TotkPtcl.Climate.Gerudo => PreviewRegion.Desert,
            TotkPtcl.Climate.Hebra => PreviewRegion.Hebra,
            _ when surface && section is "G-2" or "H-2" => PreviewRegion.Eldin,
            _ when section is ShrineSceneCatalog.Thunderhead or ShrineSceneCatalog.Dragonhead => PreviewRegion.Thunderhead,
            _ => PreviewRegion.Other
        };
        if (_previewRegion != region)
        {
            _restoredStates[_previewRegion] = _restored.IsChecked == true;
            _previewRegion = region;
            _restored.IsChecked = _restoredStates.GetValueOrDefault(region);
        }
        bool skipExterior = desert && _restored.IsChecked != true;
        int bakeSize = BakeSize;
        bool deferParticles = ModelSurface?.PerformanceMode==true;
        _status.Text = $"Loading {section}...";
        try
        {
            string root;
            try { root = ShrineSceneCatalog.Root(path); } catch (DirectoryNotFoundException) { root = ShrineSceneCatalog.Root(_root.Text ?? ""); }
            var progress=new Progress<string>(text=>{ if (ReferenceEquals(_cancellation,load) && !token.IsCancellationRequested) _status.Text=text; });
            var placements = new Progress<IReadOnlyList<ShrineActor>>(actors =>
            {
                if (!published && ReferenceEquals(_cancellation, load) && !token.IsCancellationRequested)
                    SectionOptions(actors);
            });
            var (assets,editing,picking,start)=await Task.Run(()=>{
                var scene=ShrineSceneAssets.Load(path,root,progress,token,_overlay,bakeSize,placements,deferParticles);
                ((IProgress<string>)progress).Report("Loading map collision...");
                var editor=new ShrinePlacementEditor(scene,root,token);
                token.ThrowIfCancellationRequested();
                ((IProgress<string>)progress).Report("Preparing selection and camera...");
                var index=new ShrineModelPicking(scene.Model);
                var center=(scene.Model.BoundsMinimum+scene.Model.BoundsMaximum)*.5f;
                var hidden = new HashSet<int>();
                if (skipExterior && spawn != null)
                    foreach (var actor in scene.Scene.Actors.Where(a=>a.LightningExterior)) hidden.UnionWith(index.Meshes(actor.Index));
                var camera=spawn is {} p && index.HighestSurface(p,hidden) is {} y
                    ? new Vector3(p.X,y+1.7f,p.Y) : scene.TerrainStartPosition ?? center+Vector3.UnitY*1.7f;
                return (scene,editor,index,camera);
            },token);
            token.ThrowIfCancellationRequested();
            published=true; ClearCachedScene(); _loadedAtlas=_atlas; _loadedBakeSize=bakeSize; _editing=editing;
            BindMarkers(assets.Model);
            SetSelection([]);
            _assets = assets; _document = assets.Scene;
            if (ModelSurface != null) ModelSurface.TotkSky = assets.Sky;
            ParticleEffects.IsVisible = ModelSurface?.PerformanceMode!=true && assets.Sky?.Particles != null;
            var directory=Path.GetFileName(Path.GetDirectoryName(path));
            _sceneMap = directory switch { "Sky" or "Castle" => _maps[0], "MainField" => _maps[1], "MinusField" => _maps[2], _ => null };
            PaintMaps();
            if (ModelSurface != null && (assets.Animations.Count != 0 || assets.Sky?.Gloom != null || assets.Sky?.WindStorm == true || assets.Sky?.LightningTemple == true || assets.Sky?.Thunderhead != null ||
                assets.Sky?.Effects != null || assets.Sky?.Particles != null || assets.DeferredParticles != null || assets.Model.Meshes.Any(m => m.Material.Field is { Water:true } ||
                    m.Material.Totk?.Integers.GetValueOrDefault("totkKeyCrystal") == 1 || m.Material.Totk?.Integers.GetValueOrDefault("totkLava") > 0 ||
                    m.Material.Totk?.Integers.GetValueOrDefault("totkWindSurface") == 4)))
            {
                var clock = new MaterialClock();
                double lastSample = -1;
                ModelSurface.SampleMaterials = seconds =>
                {
                    double time = clock.Advance(seconds, _playMaterials);
                    ModelSurface.PoolTime = (float)(time % 4096);
                    if (time == lastSample) return;
                    lastSample = time;
                    foreach (var clip in assets.Animations) clip.Sample(time);
                };
            }
            _picking = picking;
            _view.ModelItemPicker = (origin, direction) => _picking.Pick(origin, direction, _view.HiddenMeshes);
            _view.DeferSoftwarePreview=ModelSurface!=null;
            _view.SetModel(assets.Model); RegionalVisibility(assets.Model); Filter(); ShowBrowser(false); _view.StartFlyAt(start);
            if (directory == "LargeDungeon" && assets.Sky != null)
                _view.Orbit(assets.Sky.Layer == TotkSkyLayer.Islands ? MathF.PI : 0, .35f);
            else if (directory == "Sky" && assets.TerrainStartPosition == start)
                _view.Orbit(0, .32f);
            if (ModelSurface!=null) {
                _status.Text="Finishing rendering...";
                await ModelSurface.PrepareMapAsync(progress,token);
                token.ThrowIfCancellationRequested();
            }
            _status.Text = $"{ShrineSceneCatalog.SceneName(Path.GetFileName(path))} / {_document.Actors.Count:N0} placements / {assets.RenderedActors:N0} modeled actors / {assets.Model.TriangleCount:N0} triangles";
            ToolTip.SetTip(_status, string.Join("\n", assets.Warnings.Take(30)));
        }
        catch (OperationCanceledException) { if(published) ClearCachedScene(); ShowBrowser(true); _catalogStatus.Text=_status.Text="Map loading cancelled."; }
        catch { if(published) ClearCachedScene(); ShowBrowser(true); throw; }
        finally
        {
            _view.DeferSoftwarePreview=false; _loadingCover.IsVisible=false; _actors.IsVisible=_details.IsVisible=true;
            SetBusy(false);
            if (_regionPending && _editor.IsVisible) RefreshRegion();
            if (published && _assets?.DeferredParticles!=null && ModelSurface?.PerformanceMode==false) UpdateParticleMode();
            if (_editor.IsVisible) _view.Focus();
        }
    }
    private void BindMarkers(VisualModelData model)
    {
        _markers = model.Meshes.Select((mesh,index)=>(mesh,index)).Where(p=>BotwMapMarker.IsMarker(p.mesh))
            .Select(p=>
            {
                p.mesh.Texture = ModelTextures.ActorMarker;
                return (p.index,ShrineSceneAssets.MeshActorIndex(p.mesh) ?? -1);
            }).ToArray();
        _view.HiddenMeshes.Clear();
    }
    private void ApplyMarkerVisibility()
    {
        foreach (var (mesh,actor) in _markers)
        {
            if (!_inactiveActors.Contains(actor) && (_showMarkers.IsChecked == true || _view.Selected.Contains(actor))) _view.HiddenMeshes.Remove(mesh);
            else _view.HiddenMeshes.Add(mesh);
        }
        _view.InvalidateVisual(); ModelSurface?.RequestNextFrameRendering();
    }
    private void Filter()
    {
        if (_document == null) return;
        var selected = SelectedActors().Select(a => a.Index).ToHashSet(); string query = _search.Text ?? "";
        var actors = _document.Actors.Where(a => !a.IsMergeParts && !_inactiveActors.Contains(a.Index) &&
            (query.Length==0 || $"{a} {a.Hash:x16} {a.Hash} {a.GroupId} {a.GroupGuid:x16}".Contains(query, StringComparison.OrdinalIgnoreCase))).ToArray();
        _selecting = true; _actors.ItemsSource = actors; _selecting = false;
        var data = new ParticlePreviewData();
        foreach (var actor in actors) data.Particles.Add(new() { Index = actor.Index, Position = actor.Position, Fixed = actor.Name.StartsWith("GroundControlActor", StringComparison.Ordinal), Radius = .5f });
        _view.Data = data;
        SetSelection(selected);
    }
    internal (string Name, VisualModelMesh[] Meshes, Matrix4x4 ToLocal)? CollisionSourceModel()
    {
        if (SelectedActors() is not [var actor] || _view.Model == null ||
            !Matrix4x4.Invert(actor.WorldTransform, out var local)) return null;
        var meshes = _view.Model.Meshes.Where((m,i) => ShrineSceneAssets.MeshActorIndex(m) == actor.Index &&
            !_view.HiddenMeshes.Contains(i) && !BotwMapMarker.IsMarker(m)).ToArray();
        return meshes.Length == 0 ? null : (actor.Name, meshes, local);
    }

    private ShrineActor[] SelectedActors() => _actors.SelectedItems?.Cast<ShrineActor>().ToArray() ?? [];
    private void SetSelection(IEnumerable<int> indices)
    {
        var ids = indices.ToHashSet();
        _selecting = true;
        _actors.SelectedItems?.Clear();
        if (_actors.ItemsSource is IEnumerable<ShrineActor> actors)
            foreach (var actor in actors) if (ids.Contains(actor.Index)) _actors.SelectedItems?.Add(actor);
        _selecting = false; Selected();
    }
    private void Selected()
    {
        if (_selecting) return;
        UpdatePopulationActions();
        _details.Children.Clear(); _view.Selected.Clear(); _view.Data.Links.Clear();
        _deselect.IsEnabled = _actors.SelectedItem != null;
        foreach (var item in SelectedActors()) _view.Selected.Add(item.Index);
        ApplyMarkerVisibility();
        _view.ModelSelectionBounds = null;
        _view.CanTransform = false;
        if (_actors.SelectedItem is ShrineActor actor)
        {
            var selected = SelectedActors(); bool multiple = selected.Length > 1;
            bool controller = actor.Name.StartsWith("GroundControlActor_", StringComparison.Ordinal);
            Label(multiple ? $"{selected.Length} actors selected" : controller ? "GroundControl" : actor.Name, 18);
            if (!multiple && controller) Label(actor.Name["GroundControlActor_".Length..]);
            if (!multiple) Label($"Hash: 0x{actor.Hash:x16}");
            var bounds = selected.Select(a => _picking?.Bounds(a.Index)).Where(b => b != null).Select(b => b!.Value).ToArray();
            if (bounds.Length > 0) _view.ModelSelectionBounds = (bounds.Select(b => b.Item1).Aggregate(Vector3.Min), bounds.Select(b => b.Item2).Aggregate(Vector3.Max));
            if (!multiple && actor.Name.StartsWith("GroundControlActor", StringComparison.Ordinal))
            { GroundControlInspector(actor); _view.InvalidateVisual(); return; }
            if (!multiple && _editing?.GroundControl(actor.Index) is { } group)
                _details.Children.Add(Command("Edit GroundControl group", () => { ShowController(group.Controller); return Task.CompletedTask; }));
            string? restriction = selected.Select(a => _editing?.EditRestriction(a.Index)).FirstOrDefault(r => r != null);
            _view.CanTransform = _editing != null && restriction == null;

            Func<Vector3> Fields(string label, string id, Vector3 initial)
            {
                Label(label);
                var row = new Grid { ColumnDefinitions = new("*,*,*"), ColumnSpacing = 4 };
                var fields = new NumericUpDown[3];
                for (int i = 0; i < 3; i++)
                {
                    fields[i] = new NumericUpDown { Name = id + "XYZ"[i], Value = (decimal)initial[i], FormatString = "0.###",
                        ShowButtonSpinner = false, MinWidth = 0, Padding = new Thickness(3,2), IsEnabled = _view.CanTransform };
                    ToolTip.SetTip(fields[i], label + " " + "XYZ"[i]);
                    Grid.SetColumn(fields[i],i); row.Children.Add(fields[i]);
                }
                _details.Children.Add(row);
                float Value(int i) => fields[i].Value is not {} value ? throw new ArgumentException("Enter all coordinates.") :
                    value==(decimal)initial[i] ? initial[i] : (float)value;
                return () => new(Value(0),Value(1),Value(2));
            }
            var position = Fields(multiple ? "World offset" : actor.ParentIndex >= 0 ? "Local position" : "Position",
                "ShrinePosition", multiple ? Vector3.Zero : actor.LocalPosition);
            var originalDegrees = multiple ? Vector3.Zero : actor.Rotation * (180f / MathF.PI);
            var degrees = Fields(multiple ? "Rotation offset (degrees)" : "Rotation (degrees)", "ShrineRotation", originalDegrees);
            var scale = Fields(multiple ? "Scale factor" : "Scale", "ShrineScale", multiple ? Vector3.One : actor.Scale);
            if (_view.CanTransform)
            {
                var apply = Command("Apply transform", () =>
                {
                    var d = degrees();
                    var r = d * (MathF.PI / 180);
                    if (multiple)
                    {
                        var pivot = selected.Aggregate(Vector3.Zero, (sum,a)=>sum+a.Position) / selected.Length;
                        var change = Matrix4x4.CreateScale(scale()) * Matrix4x4.CreateFromQuaternion(BoneRotationAngles.FromRadians(r));
                        _editing!.TransformTogether(selected.Select(a=>a.Index), Matrix4x4.CreateTranslation(-pivot) * change *
                            Matrix4x4.CreateTranslation(pivot) * Matrix4x4.CreateTranslation(position()));
                    }
                    else
                    {
                        // Leave untouched angles bit-exact when editing position or scale.
                        for(int i=0;i<3;i++) if(d[i]==originalDegrees[i]) r[i]=actor.Rotation[i];
                        _editing!.SetTransform(actor.Index, ShrineTransform.Local(actor) with { Position=position(), Rotation=r, Scale=scale() });
                    }
                    RefreshEdit(); return Task.CompletedTask;
                });
                apply.Name = "ShrineTransformApply"; _details.Children.Add(apply);
            }
            else if (_editing is { PlacementOnly:false, CanChangeEditMode:true } edit &&
                restriction?.Contains("Enable Placement only",StringComparison.Ordinal)==true)
                _details.Children.Add(Command("Edit placement only...",async () =>
                {
                    if (!await Dialogs.Confirm(_owner,"Edit placement only","Edit placements without moving their baked collision?")) return;
                    edit.SetPlacementOnly(true); Selected();
                }));
            else if(restriction!=null) Label(restriction);
            if (multiple) { _view.InvalidateVisual(); return; }
            if(actor.Hash != actor.PlacementId) Label($"Placement ID: 0x{actor.PlacementId:x16}");
            if(actor.GroupId != 0) Label($"Group ID: {actor.GroupId}");
            if(actor.GroupGuid != 0) Label($"Group GUID: 0x{actor.GroupGuid:x16}");
            if (actor.MergedPath.Length > 0) Label("Merged scene: " + actor.MergedPath);
            Label("Source: " + Path.GetFileName(actor.SourceScene));
            if (!multiple && actor.Chest is { } chest && _editing != null) ChestInspector(actor, chest, _editing);
            foreach (string parameter in actor.Parameters) Label(parameter);
            foreach (var link in actor.Links)
            {
                var target = _document == null ? null : new ShrineActorConnections(_document).Resolve(actor, link.Destination);
                Label($"{link.Name}: {target?.Name ?? "External actor"} / 0x{link.Destination:x16}");
            }
            foreach (var aiGroup in actor.Groups.Where(g => g.Members.Contains(actor.Hash)))
                Label("AI group: " + Path.GetFileName(aiGroup.Logic) + $" ({aiGroup.Members.Count} actor references)");
        }
        _view.InvalidateVisual();
    }
    private void Label(string text, double size = 14) => _details.Children.Add(new SelectableTextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap });
    private Task<string[]>? _chestItems;
    private async void ChestInspector(ShrineActor actor, ChestSettings chest, ShrinePlacementEditor editor)
    {
        Label("Chest contents");
        var drop = new AutoCompleteBox { Name = "ChestDrop", Text = chest.Drop, FilterMode = AutoCompleteFilterMode.Contains,
            MinimumPrefixLength = 1, HorizontalAlignment = HorizontalAlignment.Stretch };
        _details.Children.Add(drop);
        Label("Mimic texture");
        // Distinct Dynamic.MimicTexture strings on TBox placements in the game BANCs.
        var names = new List<string> { "None", "Rock_DeathMountain_C", "Sand_HardMad_A", "Snow_SnowPowder_A" };
        if (chest.Mimic.Length > 0 && !names.Contains(chest.Mimic)) names.Add(chest.Mimic);
        var mimic = new ComboBox { Name = "ChestMimic", ItemsSource = names, SelectedIndex = Math.Max(0,names.IndexOf(chest.Mimic)),
            HorizontalAlignment = HorizontalAlignment.Stretch };
        _details.Children.Add(mimic);
        _details.Children.Add(Command("Apply chest", () =>
        {
            if (Busy || editor != _editing || _actors.SelectedItem != actor) return Task.CompletedTask;
            editor.SetChest(actor.Index, new(drop.Text?.Trim() ?? "", mimic.SelectedIndex <= 0 ? "" : names[mimic.SelectedIndex]));
            RefreshEdit();
            return Task.CompletedTask;
        }));
        var mod = _assets?.Overlay?.Root;
        try
        {
            _chestItems ??= Task.Run(() => new[] { editor.ResourceRoot, mod }.OfType<string>()
                .Select(root => Path.Combine(root,"Pack","Actor")).Where(Directory.Exists)
                .SelectMany(folder => Directory.EnumerateFiles(folder,"*.pack.zs"))
                .Select(path => Path.GetFileName(path)[..^8]).Distinct().Order(StringComparer.Ordinal).ToArray());
            drop.ItemsSource = await _chestItems;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (editor == _editing) _status.Text = "Chest suggestions unavailable: " + ex.Message;
        }
    }
    private void RefreshEdit()
    {
        if (_editing == null) return;
        if (_document?.Actors.Count != _editing.Scene.Actors.Count) _view.HiddenMeshes.Clear();
        BindMarkers(_editing.Model);
        _document = _editing.Scene; _picking = new(_editing.Model); _view.SetModelPose(_editing.Model);
        RegionalVisibility(_editing.Model);
        Filter();
        _undo.IsEnabled = _editing.CanUndo; _redo.IsEnabled = _editing.CanRedo;
    }
    private bool _regionPending;
    internal async void UpdateParticleMode()
    {
        _particleLoad?.Cancel();
        _particleLoad=null;
        bool normal=ModelSurface?.PerformanceMode!=true;
        ParticleEffects.IsVisible=normal && _assets?.Sky?.Particles!=null;
        if (!normal || _assets is not { DeferredParticles: {} source, Sky: {} sky } assets)
        {
            RefreshRegion();
            return;
        }
        using var load = new CancellationTokenSource();
        _particleLoad=load;
        try
        {
            var warnings=new List<string>();
            var effects=await Task.Run(()=>source.Decode(warnings,load.Token),load.Token);
            if (load.IsCancellationRequested || !ReferenceEquals(_assets,assets)) return;
            assets.DeferredParticles=null;
            _assets=assets with { Sky=sky with { Particles=effects }, Warnings=[..assets.Warnings,..warnings] };
            ParticleEffects.IsVisible=effects!=null;
            if (warnings.Count!=0) ToolTip.SetTip(_status,string.Join("\n",_assets.Warnings.Take(30)));
            RefreshRegion();
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!load.IsCancellationRequested) _status.Text="Particle effects: "+ex.Message;
        }
        finally { if (_particleLoad==load) _particleLoad=null; }
    }
    private void RefreshRegion()
    {
        // Choices made during GPU preparation belong to the incoming map.
        _regionPending = _loadingCover.IsVisible;
        if (_regionPending || _editing == null) return;
        RegionalVisibility(_editing.Model);
        Filter();
    }
    private ShrineActor[] SectionOptions(IReadOnlyList<ShrineActor> actors)
    {
        _restored.IsVisible = _previewRegion is PreviewRegion.Desert or PreviewRegion.Hebra || actors.Any(a=>a.RegionalCondition);
        SanctumState.IsVisible = actors.Any(a=>a.CastleBattleCondition);
        const string whole="FldObj_RockZoraRelief_Unite_A_01", broken="FldObj_RockZoraRelief_Base_A_01", piece="Obj_RockZoraRelief_Piece_A_01";
        var reliefGroups = actors.Where(a => a.Name is whole or broken or piece)
            .SelectMany(a=>a.Groups.Select(g=>(Group:g,Actor:a))).GroupBy(x=>x.Group)
            .Where(g=>g.Select(x=>x.Actor.Name).Distinct().Count()==3).SelectMany(g=>g.Select(x=>x.Actor)).ToArray();
        _relief.IsVisible=reliefGroups.Length!=0;
        return reliefGroups;
    }
    private void RegionalVisibility(VisualModelData model)
    {
        _view.HiddenMeshes.ExceptWith(_inactiveMeshes);
        OpenShrines.IsVisible=ParticleEffects.IsVisible && ParticleEffects.IsChecked==true &&
            _assets?.Sky?.Particles?.OpenEntrance.Length>0;
        ActiveDevices.IsVisible=ParticleEffects.IsVisible && ParticleEffects.IsChecked==true &&
            _assets?.Sky?.Particles?.HasDevices==true;
        _inactiveActors.Clear(); _inactiveMeshes.Clear();
        if (_document == null) return;
        var reliefGroups = SectionOptions(_document.Actors);
        if (ModelSurface != null)
            ModelSurface.ForestAffected = _restored.IsChecked != true && _document.Actors.Any(a => a.ForestRestored.HasValue);
        if (_relief.SelectedIndex is 0 or 1)
            foreach (var member in reliefGroups)
                if ((member.Name == "FldObj_RockZoraRelief_Unite_A_01") == (_relief.SelectedIndex == 0)) _inactiveActors.Add(member.Index);
        var sanctum = SanctumState.IsVisible ? (SanctumPhase)SanctumState.SelectedIndex : SanctumPhase.All;
        foreach (var a in _document.Actors)
            if (a.HiddenInRegion(_restored.IsChecked == true) || a.HiddenInSanctum(sanctum) || _inactiveActors.Contains(a.ParentIndex))
                _inactiveActors.Add(a.Index);
        bool sludge = _restored.IsChecked != true && _document.Actors.Any(a => a.RegionalCondition &&
            a.PresenceFlag.StartsWith("SageOfZora_", StringComparison.Ordinal));
        for (int i=0; i<model.Meshes.Count; i++)
        {
            var mesh = model.Meshes[i];
            if (mesh.Material.Field is { Water:true, DisplaySrgb:true } field && field.SludgePreview != sludge)
                mesh.Material.Field = field with { SludgePreview=sludge };
            if (ShrineSceneAssets.MeshActorIndex(mesh) is int owner && _inactiveActors.Contains(owner)) _inactiveMeshes.Add(i);
        }
        _view.HiddenMeshes.UnionWith(_inactiveMeshes);
        if (ModelSurface?.TotkSky is { LightningTemple:true } sky && _picking != null)
            ModelSurface.TotkSky = sky with { Beams = _picking.TraceTempleLight(_document.Actors,_view.HiddenMeshes) };
        if (ModelSurface?.TotkSky is { Thunderhead: {} weather } islands)
            ModelSurface.TotkSky = islands with { Thunderhead = ThunderheadWeather.From(_document.Actors,weather.Water,_restored.IsChecked == true) };
        if (ModelSurface?.TotkSky is { Layer:TotkSkyLayer.Islands } aerial)
            ModelSurface.TotkSky = aerial with { Effects = IslandEffects.From(_document.Actors,_inactiveActors) };
        if (ModelSurface?.TotkSky is {} environment && _assets?.Sky?.Particles is {} ptcl)
            ModelSurface.TotkSky = environment with { Particles = !ModelSurface.PerformanceMode && ParticleEffects.IsChecked == true ?
                ptcl.Place(_document.Actors,_inactiveActors,_restored.IsChecked==true,OpenShrines.IsChecked==true,
                    ActiveDevices.IsChecked==true) : null };
    }
    private void UpdatePopulationActions()
    {
        var selected = SelectedActors();
        foreach (var (button, delete) in new[] { (_duplicate, false), (_delete, true) })
        {
            string? reason = _editing == null || selected.Length == 0 ? "Select an actor first." :
                selected.Select(a => _editing.PopulationRestriction(a.Index, delete)).FirstOrDefault(r => r != null);
            button.IsEnabled = !Busy && reason == null;
            ToolTip.SetShowOnDisabled(button, true);
            ToolTip.SetTip(button, reason ?? (_editing?.PlacementOnly == true
                ? (delete ? "Delete selected placements. Collision unchanged. Delete" : "Duplicate selected placements. Collision unchanged. Shift+D")
                : (delete ? "Delete selected actors and their collision. Delete" : "Duplicate selected actors and their collision. Shift+D")));
        }
    }
    internal Task<bool> CanCloseAsync() => Busy ? Task.FromResult(false) : _editing?.Dirty == true
        ? Dialogs.Confirm(_owner, "Unsaved map scene", "Discard unsaved map placement changes?") : Task.FromResult(true);
    private async Task Save()
    {
        if (Busy || _editing == null) return;
        _view.FinishTransform(false);
        try
        {
            string? path=_assets?.Overlay?.Root;
            if(path==null) {
                var folders=await _owner.StorageProvider.OpenFolderPickerAsync(new() { Title="Save map scene mod folder" });
                if(folders.FirstOrDefault()?.TryGetLocalPath() is not {} picked)return;
                path=picked;
            }
            SetBusy(true, cancellable: false);
            string output=await Task.Run(()=>_editing.Save(path,_assets?.Overlay!=null));
            if(_overlay!=null && _loadedAtlas==_atlas) {
                _modified=await Task.Run(()=>_entries.Where(e=>_overlay.Overrides(e).Any()).Select(e=>e.RelativePath).ToHashSet());
                ConfigureMaps();
            }
            _status.Text = (_editing.PlacementOnly ? "Saved BANC placements only; collision unchanged: " :
                _editing.UpdatesCompound || _editing.HasFieldChanges ? "Saved placements and rebuilt collision: " : "Saved actor placements: ") + output;
        }
        catch (Exception ex) { _status.Text = ex.Message; }
        finally { SetBusy(false); }
    }
}
