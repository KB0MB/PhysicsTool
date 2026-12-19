using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HKCLTool;
using PhysicsTool.Core;
using PhysicsTool.Desktop.Rendering;
using System.Numerics;
using System.Text.Json;

namespace PhysicsTool.Desktop;

internal sealed class BotwMapView : UserControl
{
    private readonly Window _owner;
    private readonly CheckBox _highlightMods = new() { Content = "Highlight Mod Sections", IsEnabled = false };
    private bool _hasModScan;
    private readonly PhysicsViewport _view = new() { ShowPhysics = false, ShowParticles = false, ShowColliders = false, ShowBones = false, ShowGrid = false, ShowEmission = true, FlyNavigation = true, CanTransform = false, ShowModelSelectionBounds = false };
    private readonly BotwMapVisibility _visibility = new();
    private int? _previewPastPole;
    private readonly BotwMapOverlay _overlay;
    private readonly CheckBox _showCollision = new() { Content = "Show collision" };
    private readonly TextBlock _collisionStatus = new() { VerticalAlignment = VerticalAlignment.Center };
    private CancellationTokenSource? _collisionRead;
    private Task? _preparation;
    private CancellationTokenSource? _atlasCancellation;
    private BotwMapSources? _detailSources;
    private IReadOnlyList<string>? _overviewRoots;
    private readonly HashSet<(string,int)> _missingDetail = [];
    private bool _loadingDetail;
    private static string AtlasCache => AppDataPaths.CacheFile("botw-section-tiles-v2");
    internal Task AtlasReady { get; private set; } = Task.CompletedTask;
    private readonly TextBox _root = new(), _mod = new(), _search = new() { Watermark = "Search actors" };
    private readonly TextBlock _status = new() { Text = "Choose a section", TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis, VerticalAlignment=VerticalAlignment.Center };
    private readonly TextBlock _saveNotice = new() { VerticalAlignment = VerticalAlignment.Center, FontWeight = Avalonia.Media.FontWeight.SemiBold, IsVisible = false };
    private readonly DispatcherTimer _noticeTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly ListBox _actors = new() { SelectionMode = SelectionMode.Multiple };
    private readonly StackPanel _details = new() { Spacing = 8, Margin = new Thickness(10) };
    private readonly Grid _pages = new();
    private readonly Border _loadingCover = new() { Background = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(36,40,41)), IsVisible = false };
    private readonly Control _browser, _editor;
    private readonly BotwMapSelector _map = new();
    private readonly TabControl _locations = new();
    private readonly TextBox _shrineSearch = new() { Watermark = "Search shrines and dungeons", Margin = new Thickness(0, 8) };
    private readonly ListBox _shrines = new();
    private BotwShrineMap.Entry[] _shrineEntries = [];
    private bool ShrineTab => _locations.SelectedIndex == 1;
    private readonly Button _generateCollision;
    private bool _cemuOverlay;
    private readonly Button _openSection, _viewYaml, _deleteSection;
    private HashSet<string> _loosePlacements = [];
    private IReadOnlyList<string> _modRoots = [];
    private readonly TextBlock _spawnLabel = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _cancel, _save, _undo, _redo, _addActor, _duplicateActor, _deleteActor, _deselect;
    private readonly List<Control> _inputs = [];
    private BotwMapAssets? _assets;
    private BotwMapSources? _sources, _loadedSources;
    private Paths? _scannedPaths;
    private (string File,long Length,long Modified)[] _overlayFiles = [];
    private Vector2? _loadedSpawn;
    private Paths InputPaths => new(_root.Text?.Trim() ?? "", _mod.Text?.Trim() ?? "");
    private VisualModelData? _model;
    private ShrineModelPicking? _picking;
    private CancellationTokenSource? _cancellation;
    private bool _selecting;
    private int[] _moving = [];
    private bool _refreshingViewport;
    private (Key Key,KeyModifiers Modifiers)? _nextTransform;
    internal bool Busy { get; private set; }
    internal bool LoadingCoverVisible => _loadingCover.IsVisible;
    internal PhysicsViewport Viewport => _view;
    internal ModelGlControl? ModelSurface { get; }
    internal CheckBox ParticleEffects { get; } = new() { Content="Particle effects", IsChecked=true, IsVisible=false };
    internal ComboBox RudaniaStage { get; } = new()
    {
        ItemsSource = Enum.GetValues<BotwMapVisibility.FireStage>(), SelectedIndex = 0, MinWidth = 132
    };
    private readonly StackPanel _rudaniaSettings = new() { Orientation = Orientation.Horizontal, Spacing = 8, IsVisible = false };
    internal CheckBox MedohDefeated { get; }
    internal Task ParticleLoad { get; private set; } = Task.CompletedTask;
    private CancellationTokenSource? _particleLoad;
    private BotwPtcl? _effects;
    private string[] _effectBanks=[];
    internal BotwMapAssets? Assets => _assets;
    internal BotwMapVisibility Visibility => _visibility;
    private sealed record Paths(string Root, string Mod, string Update = "");
    private static string SettingsPath => AppDataPaths.SettingsFile("botw-map-folders.json");

    private readonly bool _persistPaths;
    internal BotwMapView(Window owner, bool graphics = true, string? initialRoot = null, string? initialOverlay = null)
    {
        _owner = owner;
        _map.ViewChanged += () =>
        {
            if (_loadingDetail) _map.NextDetail(_missingDetail); // Restore resident tiles even during another read.
            else _ = RefineAtlasAsync();
        };
        _overlay = new(_view, _visibility);
        _actors.ItemTemplate = new FuncDataTemplate<BotwMapActor>((actor, _) => { var text = new TextBlock { Text = actor?.ToString(), TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis }; ToolTip.SetTip(text, actor?.ToString()); return text; });
        var shell = new DockPanel();
        var footer = new DockPanel { Margin = new Thickness(12, 6), Height=32 };
        _cancel = Command("Cancel", () => { _cancellation?.Cancel(); return Task.CompletedTask; });
        _openSection = Command("Open section", OpenLocation);
        _cancel.IsVisible = false;
        _cancel.MinWidth = _openSection.MinWidth = 120;
        _viewYaml = Command("View YAML", ViewSectionYaml);
        var sectionAction = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _viewYaml, _openSection, _cancel } };
        DockPanel.SetDock(sectionAction, Dock.Right); footer.Children.Add(sectionAction);
        DockPanel.SetDock(_saveNotice, Dock.Right); footer.Children.Add(_saveNotice); footer.Children.Add(_status);
        _noticeTimer.Tick += (_,_) => ClearSaveNotice();
        DetachedFromVisualTree += (_,_) => ClearSaveNotice();
        DockPanel.SetDock(footer, Dock.Bottom); shell.Children.Add(footer); shell.Children.Add(_pages); Content = shell;

        var browser = new DockPanel { Margin = new Thickness(16) };
        var folders = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 16) };
        AddFolder("Game dump folder", _root, folders);
        AddFolder("Mod overlay (optional)", _mod, folders);
        var scanRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        scanRow.Children.Add(Command("Reload", Scan));
        _deleteSection = Command("Delete mod section", DeleteModSection);
        ToolTip.SetTip(_deleteSection,"Remove loose placement overrides for this section from the selected mod.");
        scanRow.Children.Add(_deleteSection);
        ToolTip.SetTip(_highlightMods, "Changed sections stay in color and changed shrines glow blue. Untouched sections are dimmed and untouched shrines are orange. All can still be opened.");
        var preferences = DesktopPreferences.Load();
        var memory = GC.GetGCMemoryInfo();
        bool defaultPreload = Environment.Is64BitProcess && memory.TotalAvailableMemoryBytes >= 16_000_000_000L &&
            memory.HighMemoryLoadThresholdBytes - memory.MemoryLoadBytes >= 6_000_000_000L;
        var preload = new CheckBox { Content="Preload full map", IsChecked=preferences.PreloadFullMap ?? defaultPreload };
        ToolTip.SetTip(preload,"Keep all highest-detail tiles in memory while the map editor is open. Uses about 2.9 GB for the Switch map.");
        scanRow.Children.Add(preload);
        _map.PreloadFull(preload.IsChecked==true);
        preload.IsCheckedChanged += (_,_) =>
        {
            bool enabled=preload.IsChecked==true;
            _map.PreloadFull(enabled);
            if (!_persistPaths) return;
            try { (DesktopPreferences.Load() with { PreloadFullMap=enabled }).Save(); }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException)
            { _status.Text=UserFacingExceptionFormatter.Format(ex); }
        };
        var mapMode = new CheckBox { Content = "Performance Mode", IsChecked = preferences.BotwMapPerformanceMode };
        ToolTip.SetTip(mapMode, "Uses simpler shaders and pauses automatic material and actor animations to reduce rendering load. Terrain and cliff textures stay visible.");
        _inputs.Add(mapMode);
        var hideShrines=new CheckBox { Content="Hide Shrines", IsChecked=preferences.HideShrines };
        ToolTip.SetTip(hideShrines,"Hide shrine icons on the overworld map. Shrines remain available in the Shrines tab.");
        _inputs.Add(hideShrines);
        _map.HideShrines(preferences.HideShrines);
        hideShrines.IsCheckedChanged+=(_,_) =>
        {
            bool hide=hideShrines.IsChecked==true;
            _map.HideShrines(hide);
            if(!_persistPaths)return;
            try { (DesktopPreferences.Load() with { HideShrines=hide }).Save(); }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException)
            { _status.Text=UserFacingExceptionFormatter.Format(ex); }
        };
        _highlightMods.IsChecked = preferences.HighlightModSections;
        _map.HighlightMods(preferences.HighlightModSections);
        _highlightMods.IsCheckedChanged += (_, _) =>
        {
            bool enabled = _highlightMods.IsChecked == true;
            _map.HighlightMods(enabled);
            if (_persistPaths)
            {
                try { (DesktopPreferences.Load() with { HighlightModSections = enabled }).Save(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                { _status.Text = UserFacingExceptionFormatter.Format(ex); }
            }
        };
        var toolbar = new Grid { ColumnDefinitions = new("*,Auto,Auto,Auto"), ColumnSpacing = 12 };
        toolbar.Children.Add(scanRow);
        Grid.SetColumn(hideShrines,1); toolbar.Children.Add(hideShrines);
        Grid.SetColumn(mapMode,2); toolbar.Children.Add(mapMode);
        Grid.SetColumn(_highlightMods,3); toolbar.Children.Add(_highlightMods);
        folders.Children.Add(toolbar);

        DockPanel.SetDock(folders, Dock.Top); browser.Children.Add(folders);
        var mapBar = new StackPanel { Orientation=Orientation.Horizontal, Spacing=12, Margin=new Thickness(0,8) };
        mapBar.Children.Add(_spawnLabel);DockPanel.SetDock(mapBar,Dock.Bottom);browser.Children.Add(mapBar);
        var shrineBrowser = new DockPanel();
        _shrines.ItemTemplate = new FuncDataTemplate<BotwShrineMap.Entry>((entry,_) =>
        {
            if(entry==null)return null;
            var row=new Grid { ColumnDefinitions=new("Auto,*"), ColumnSpacing=8 };
            row.Children.Add(new BotwMapSelector.ShrineBadge(_map,entry.Dungeon){Width=32,Height=32,IsHitTestVisible=false});
            var label=new TextBlock { Text=entry.ToString(), VerticalAlignment=Avalonia.Layout.VerticalAlignment.Center,
                TextTrimming=Avalonia.Media.TextTrimming.CharacterEllipsis };
            Grid.SetColumn(label,1);row.Children.Add(label);ToolTip.SetTip(row,label.Text);
            return row;
        });
        DockPanel.SetDock(_shrineSearch, Dock.Top); shrineBrowser.Children.Add(_shrineSearch); shrineBrowser.Children.Add(_shrines);
        _locations.ItemsSource = new[] { new TabItem { Header = "Overworld", Content = _map }, new TabItem { Header = "Shrines and dungeons", Content = shrineBrowser } };
        _locations.SelectedIndex = 0;
        browser.Children.Add(_locations); _browser = browser; _pages.Children.Add(browser);
        _inputs.Add(_locations);
        _map.SelectionChanged+=()=>{_spawnLabel.Text=_map.Shrine?.Label ?? (_map.Spawn is {} p?$"{_map.Section}  /  X {p.X:0.0}  Z {p.Y:0.0}":"");Actions();};
        _map.OpenRequested+=async()=>{try{await OpenLocation();}catch(Exception ex){await Error(ex);}};
        var editor = new DockPanel { IsVisible = false };
        var bar = new WrapPanel { Margin = new Thickness(8) };
        bar.Children.Add(Command("Sections", () => { _view.FinishTransform(false); ShowBrowser(true); return Task.CompletedTask; }));
        _save = Command("Export placements", Export); bar.Children.Add(_save);
        _undo = Command("Undo", () => History(false)); bar.Children.Add(_undo);
        _redo = Command("Redo", () => History(true)); bar.Children.Add(_redo);
        _addActor = ViewportTools.Icon("Plus", "Add actor", async () => { try { await AddActor(); } catch (Exception ex) { await Error(ex); } });
        _duplicateActor = ViewportTools.Icon("Copy", "Duplicate selected placements and supported Wii U MainField baked collision (Shift+D)", async () => { try { await DuplicateActors(); } catch (Exception ex) { await Error(ex); } });
        _deleteActor = ViewportTools.Icon("Trash2", "Delete selected actors", async () => { try { await DeleteActors(); } catch (Exception ex) { await Error(ex); } });
        _deselect = Command("Deselect", () => { _view.FinishTransform(false); Select([]); return Task.CompletedTask; });
        _inputs.Add(_addActor); _inputs.Add(_duplicateActor); _inputs.Add(_deleteActor);
        bar.Children.Add(_addActor); bar.Children.Add(_duplicateActor); bar.Children.Add(_deleteActor); bar.Children.Add(_deselect);
        bar.Children.Add(ViewportTools.Icon("Focus", "Frame selected", _view.FrameSelected));
        var options = new StackPanel { Spacing = 8, Margin = new Thickness(12) };
        CheckBox Option(string label, bool initial, Action<bool> change)
        {
            var check = new CheckBox { Content = label, IsChecked = initial };
            check.IsCheckedChanged += (_, _) => { change(check.IsChecked == true); ApplyVisibility(); };
            options.Children.Add(check);
            return check;
        }

        Option("Show visible actors", true, v => _visibility.Actors = v);
        Option("Show invisible actors", false, v => _visibility.Invisible = v);
        Option("Show far-LOD actors", false, v => _visibility.Far = v);
        Option("Show actor links", false, v => _visibility.Links = v);
        Option("Show map model", true, v => _visibility.Terrain = v);
        Option("Show 3D map model", false, v => _visibility.MapModel = v);
        MedohDefeated = Option("Medoh defeated", false, v => _visibility.MedohDefeated = v);
        MedohDefeated.IsVisible = false;
        _rudaniaSettings.Children.Add(new TextBlock { Text = "Vah Rudania", VerticalAlignment = VerticalAlignment.Center });
        _rudaniaSettings.Children.Add(RudaniaStage);
        options.Children.Add(_rudaniaSettings);
        RudaniaStage.SelectionChanged += (_,_) =>
        {
            if (!_rudaniaSettings.IsVisible) return;
            _visibility.Rudania = RudaniaStage.SelectedItem as BotwMapVisibility.FireStage?;
            ApplyVisibility();
        };
        Option("Sunlight", true, v => { if (ModelSurface != null) ModelSurface.DirectIntensity = v ? 1 : 0; });
        bool performanceMode = preferences.BotwMapPerformanceMode;
        var emission = graphics ? Option("Emission", true, v => { if (ModelSurface != null) ModelSurface.EmissionIntensity = v ? 1 : 0; }) : null;
        if (emission != null) emission.IsVisible = !performanceMode;
        options.Children.Add(ParticleEffects);
        ParticleEffects.IsCheckedChanged += (_,_) => UpdateParticles();
        mapMode.IsCheckedChanged += (_, _) =>
        {
            bool enabled = mapMode.IsChecked == true;
            if (ModelSurface != null) ModelSurface.PerformanceMode = enabled;
            if (emission != null) emission.IsVisible = !enabled;
            UpdateParticles();
            if (_persistPaths)
            {
                try { (DesktopPreferences.Load() with { BotwMapPerformanceMode = enabled }).Save(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                { _status.Text = UserFacingExceptionFormatter.Format(ex); }
            }
        };
        bar.Children.Add(new Button { Content = "Render settings", Flyout = new Flyout { Content = options } });
        ToolTip.SetTip(_showCollision, "Actor physics: green. Saved Wii U overworld collision: cyan.");
        _showCollision.IsCheckedChanged += (_, _) => RefreshCollision();
        var speed = new Slider { Minimum = 1, Maximum = 200, Value = 30, Width = 160 };
        ToolTip.SetTip(speed, "Camera speed"); speed.ValueChanged += (_, _) => _view.CameraSpeed = speed.Value; bar.Children.Add(speed); _view.CameraSpeed = 30;
        foreach (var control in bar.Children) control.Margin = new Thickness(0, 0, 8, 8);
        var collisionOptions = Command("Collision Options", () => Busy ? Task.CompletedTask : CollisionView.OpenMapWindow(owner,this,graphics));
        collisionOptions.Name = "MapCollisionTools";
        var top = new DockPanel();
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0,8,8,0) };
        _generateCollision = Command("Generate collision", GenerateCollision);
        ToolTip.SetTip(_generateCollision,"Bake collision for the selected actor into the mod's overworld tile.");
        tools.Children.Add(_showCollision); tools.Children.Add(_generateCollision); tools.Children.Add(collisionOptions);
        DockPanel.SetDock(tools,Dock.Right); top.Children.Add(tools); top.Children.Add(bar);
        DockPanel.SetDock(top,Dock.Top); editor.Children.Add(top);
        var split = new Grid { ColumnDefinitions = new("250,5,*,5,260") };
        var left = new DockPanel { Margin = new Thickness(8) }; DockPanel.SetDock(_search, Dock.Top); left.Children.Add(_search); left.Children.Add(_actors); split.Children.Add(left);
        var scene = new Grid();
        _collisionStatus.Margin = new Thickness(8,0);
        DockPanel.SetDock(_collisionStatus,Dock.Right); footer.Children.Insert(0,_collisionStatus);
        if (graphics) { ModelSurface = new(_view) { FieldEnvironment = true, PerformanceMode = performanceMode }; ModelSurface.RenderFailed += message => _status.Text = message; scene.Children.Add(ModelSurface); }
        scene.Children.Add(_view); scene.Children.Add(_overlay); scene.Children.Add(new ViewportAxes(_view));
        scene.Children.Add(new BotwMapSelector.CameraMap(_view, () => _assets is {} a && !BotwMapSources.IsIndoor(a.Document.Section) ? _map : null, _map));
        scene.Children.Add(_loadingCover); Grid.SetColumn(scene, 2); split.Children.Add(scene);
        for (int i = 1; i <= 3; i += 2) { var divider = new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch, ResizeDirection = GridResizeDirection.Columns }; Grid.SetColumn(divider, i); split.Children.Add(divider); }
        var details = new ScrollViewer { Content = _details }; Grid.SetColumn(details, 4); split.Children.Add(details); editor.Children.Add(split);
        _editor = editor; _pages.Children.Add(editor);
        _search.TextChanged += (_, _) => Filter(); _actors.SelectionChanged += (_, _) => Selected(); _actors.DoubleTapped += (_, _) => _view.FrameSelected();
        _view.SelectionRequested += (ids, operation) =>
        {
            var selected = operation == SelectionOperation.Replace ? new HashSet<int>() : SelectedIds().ToHashSet();
            foreach (int id in ids) if (operation != SelectionOperation.Toggle || !selected.Remove(id)) selected.Add(id);
            _search.Text = ""; Select(selected);
        };
        _view.SelectionOrientation = () => (_actors.SelectedItem as BotwMapActor)?.RotationMatrix;
        _view.TransformStarted += () => _moving = SelectedIds();
        AddHandler(KeyDownEvent,async (_,e) =>
        {
            if (e.Key != Key.D || e.KeyModifiers != KeyModifiers.Shift || Busy || !_editor.IsVisible ||
                _view.TransformActive || _view.FlyLooking || SelectedIds().Length == 0 ||
                !(_view.IsKeyboardFocusWithin || _actors.IsKeyboardFocusWithin)) return;
            e.Handled = true;
            try { await DuplicateActors(); } catch (Exception ex) { await Error(ex); }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _view.TransformPreview += delta => {
            _overlay.ActorDelta=delta; _overlay.InvalidateVisual();
            if (_model != null) _view.SetModelPose(BotwMapAssets.Preview(_model, _moving, delta));
        };
        _view.AddHandler(KeyDownEvent,(_,e)=>
        {
            if(!_refreshingViewport && !_view.TransformActive) return;
            bool scale=e.Key==Key.S && e.KeyModifiers==KeyModifiers.None;
            if(_view.IsTransformShortcut(e) || scale)
            {
                _nextTransform=(e.Key,scale?KeyModifiers.Shift:e.KeyModifiers);
                e.Handled=true;
                if(!_refreshingViewport) _view.FinishTransform(true);
            }
            else if(_refreshingViewport) { if(e.Key==Key.Escape)_nextTransform=null; e.Handled=true; }
        },Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _view.TransformFinished += async delta =>
        {
            _overlay.ActorDelta=Matrix4x4.Identity; _overlay.InvalidateVisual();
            if (delta == null) { _moving = []; if (_model != null) _view.SetModelPose(_model); return; }
            try { if (delta is { } transform) _assets?.Document.Transform(_moving, transform); await RefreshModel(); }
            catch (Exception ex) { _nextTransform=null; await Error(ex); }
            finally
            {
                _moving = [];
                var next=_nextTransform; _nextTransform=null;
                if(next is {} key && _view.IsFocused && !Busy)
                    _view.TransformKey(new KeyEventArgs {Key=key.Key,KeyModifiers=key.Modifiers});
            }
        };
        AddHandler(KeyDownEvent, async (_, e) =>
        {
            if (Busy || _assets == null || e.Handled || e.Source is TextBox or NumericUpDown) return;
            if (e.Key == Key.Delete) { e.Handled = true; try { await DeleteActors(); } catch (Exception ex) { await Error(ex); } return; }
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.S) { e.Handled = true; try { await Export(); } catch (Exception ex) { await Error(ex); } }
            else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.Z) { e.Handled = true; await History(e.KeyModifiers.HasFlag(KeyModifiers.Shift)); }
            else if (_view.IsTransformShortcut(e) && e.Source is Control control && (control == _actors || control.GetVisualAncestors().Contains(_actors))) { _view.Focus(); e.Handled = _view.TransformKey(e); }
        });
        _root.Text = ActorBrowserPaths.Read(AppDataPaths.SettingsFile("actor-folders.json")).Botw;
        try { if (File.Exists(SettingsPath) && JsonSerializer.Deserialize<Paths>(File.ReadAllBytes(SettingsPath)) is { } paths) { _root.Text = paths.Root; _mod.Text = paths.Mod; } } catch (IOException) { } catch (JsonException) { }
        _persistPaths = initialRoot == null;
        if (initialRoot != null) { _root.Text = initialRoot; _mod.Text = initialOverlay ?? ""; }
        _locations.SelectionChanged += (_, _) => { _spawnLabel.IsVisible = !ShrineTab; Actions(); };
        _shrines.SelectionChanged += (_, _) => Actions();
        _shrines.DoubleTapped += async (_, _) => { try { await OpenLocation(); } catch (Exception ex) { await Error(ex); } };
        _shrineSearch.TextChanged += (_, _) => FilterShrines();
        AttachedToVisualTree += async (_, _) => await PrepareAsync();
        Actions();
    }
    internal Task PrepareAsync() => _preparation ??= PrepareCore();
    private string? SelectedLocation => ShrineTab ? (_shrines.SelectedItem as BotwShrineMap.Entry)?.Dungeon : _map.Shrine?.Dungeon ?? _map.Section;
    private Task OpenLocation() => SelectedLocation is {} location ?
        LoadSectionAsync(location,BotwMapSources.IsIndoor(location)?null:_map.Spawn) : Task.CompletedTask;
    private void FilterShrines()
    {
        var selected = (_shrines.SelectedItem as BotwShrineMap.Entry)?.Dungeon;
        var query=(_shrineSearch.Text??"").Trim();
        var visible = _shrineEntries.Where(s => s.Matches(query)).ToArray();
        _shrines.ItemsSource = visible;
        _shrines.SelectedItem = visible.FirstOrDefault(s=>s.Dungeon==selected) ?? visible.FirstOrDefault();
        Actions();
    }
    private async Task ViewSectionYaml()
    {
        var section = SelectedLocation;
        if (section == null || _sources == null || _scannedPaths != InputPaths) return;
        if (_assets?.Document.Section == section && _assets.Document.Dirty)
        {
            if (!await Dialogs.Confirm(_owner,"Unsaved map placements","Discard unsaved 3D edits and open the saved YAML for "+section+"?")) return;
            ClearSection();
        }
        var editor=new BotwSectionYamlWindow(_sources,section,InputPaths.Root,InputPaths.Mod);
        await editor.ShowDialog(_owner);
        if (editor.WroteFiles)
        {
            if (_assets?.Document.Section==section) ClearSection();
            await Scan();
        }
    }
    private async Task PrepareCore()
    {
        if (string.IsNullOrWhiteSpace(_root.Text)) return;
        try { await Scan(); } catch (Exception ex) { _status.Text = UserFacingExceptionFormatter.Format(ex); }
    }
    internal void UpdateParticles()
    {
        if (ModelSurface==null) return;
        ParticleEffects.IsVisible=!ModelSurface.PerformanceMode && _effectBanks.Length!=0;
        bool show=ParticleEffects.IsVisible && ParticleEffects.IsChecked==true && _visibility.Actors;
        if (!show && _effects==null && _particleLoad!=null)
        {
            _particleLoad.Cancel();
            _particleLoad.Dispose();
            _particleLoad=null;
        }
        ModelSurface.BotwParticles=show && _assets!=null ? _effects?.Place(_assets, _visibility) : null;
        ModelSurface.RequestNextFrameRendering();
        if (!show || _assets==null || _sources==null || _effects!=null || _particleLoad!=null) return;
        _particleLoad=new();
        ParticleLoad=LoadParticles(_assets,new BotwMapSources(_sources.Roots).ForScene(_assets.Document.Section),
            _effectBanks,_particleLoad.Token);
    }

    private async Task LoadParticles(BotwMapAssets assets,BotwMapSources sources,string[] banks,CancellationToken token)
    {
        List<string> warnings=[];
        try
        {
            var effects=await Task.Run(()=>BotwPtcl.Load(sources,banks,warnings,token),token);
            if (token.IsCancellationRequested || _assets!=assets) return;
            assets.Warnings.AddRange(warnings);
            _effects=effects;
            if (!effects.HasEffects) _effectBanks=[];
            UpdateParticles();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (token.IsCancellationRequested || _assets!=assets) return;
            assets.Warnings.Add("PTCL: "+ex.Message);
            _effectBanks=[];
            UpdateParticles();
        }
    }

    private void ResetParticles()
    {
        _particleLoad?.Cancel();
        _particleLoad?.Dispose();
        _particleLoad=null;
        ParticleLoad=Task.CompletedTask;
        _effects=null;
        _effectBanks=[];
        if (ModelSurface!=null) ModelSurface.BotwParticles=null;
    }

    private void ApplyVisibility()
    {
        if (_model != null && _assets != null)
        {
            _visibility.ResolveCastlePoles(_assets.Document.Actors, _assets.HasModel, _previewPastPole);
            UpdateParticles();
            _view.HiddenMeshes.Clear();
            for (int i=0; i<_model.Meshes.Count; i++)
                if (!_visibility.MeshVisible(_model.Meshes[i], _assets.Document.Actors)) _view.HiddenMeshes.Add(i);
        }
        _overlay.InvalidateVisual(); _view.InvalidateVisual(); ModelSurface?.RequestNextFrameRendering();
    }
    private Button Command(string text, Func<Task> action, bool track = true)
    {
        var button = new Button { Content = text };
        button.Click += async (_, _) => { if (Busy && button != _cancel) return; try { await action(); } catch (Exception ex) { await Error(ex); } };
        if (track) _inputs.Add(button); return button;
    }
    private void AddFolder(string title, TextBox input, StackPanel panel)
    {
        var row = new Grid { ColumnDefinitions = new("240,*,Auto") };
        row.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(input, 1); row.Children.Add(input); _inputs.Add(input);
        var browse = Command("Browse", async () => { var folders = await _owner.StorageProvider.OpenFolderPickerAsync(new() { Title = title }); if (folders.FirstOrDefault()?.TryGetLocalPath() is { } path) input.Text = path; });
        Grid.SetColumn(browse, 2); row.Children.Add(browse); panel.Children.Add(row);
    }
    private async Task Error(Exception ex)
    {
        _status.Text = UserFacingExceptionFormatter.Format(ex);
        await Dialogs.Show(_owner, "BotW map editor", new StackPanel { Margin = new Thickness(20), Spacing = 14, Children = { new TextBlock { Text = _status.Text, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 480 } } });
    }
    private void SetBusy(bool busy)
    {
        Busy = busy; foreach (var control in _inputs) control.IsEnabled = !busy;
        _actors.IsEnabled = _details.IsEnabled = _map.IsEnabled = !busy;
        _view.IsEnabled = !busy || _refreshingViewport;
        _view.IsHitTestVisible = !busy;
        _cancel.IsVisible = busy; _cancel.IsEnabled = true;
        if (busy) _cancellation = new(); else { _cancellation?.Dispose(); _cancellation = null; }
        Actions();
    }
    private void Actions()
    {
        _save.IsEnabled = !Busy && _assets != null; _undo.IsEnabled = !Busy && _assets?.Document.CanUndo == true; _redo.IsEnabled = !Busy && _assets?.Document.CanRedo == true;
        _highlightMods.IsEnabled = _hasModScan && !Busy;
        _openSection.Content = SelectedLocation switch
        {
            BotwMapSources.Naboris => "Open Vah Naboris",
            BotwMapSources.Rudania => "Open Vah Rudania",
            BotwMapSources.Medoh => "Open Vah Medoh",
            BotwMapSources.Ruta => "Open Vah Ruta",
            _ => ShrineTab || _map.Shrine!=null ? "Open shrine" : "Open section"
        };
        _openSection.IsEnabled = !Busy && _sources != null && SelectedLocation!=null;
        _openSection.IsVisible = !Busy && _browser.IsVisible;
        _viewYaml.IsVisible = _openSection.IsVisible;
        _viewYaml.IsEnabled = _openSection.IsEnabled && _scannedPaths == InputPaths;
        var selected = SelectedLocation;
        _deleteSection.IsEnabled = _viewYaml.IsEnabled && selected != null && _modRoots.Any(r =>
            new[]{"Static","Dynamic"}.Any(l => _loosePlacements.Contains(Path.GetFullPath(Path.Combine(r,BotwMapSources.PlacementPath(selected,l))))));
        _addActor.IsEnabled = !Busy && _assets != null;
        _duplicateActor.IsEnabled = _deleteActor.IsEnabled = !Busy && SelectedIds().Length > 0;
        _generateCollision.IsEnabled = !Busy && _cemuOverlay && _assets != null &&
            BotwMapSources.Sections.Contains(_assets.Document.Section) && _actors.SelectedItems?.Count == 1;
        _deselect.IsEnabled = !Busy && SelectedIds().Length > 0;
    }
    private void ShowBrowser(bool value) { _browser.IsVisible = value; _editor.IsVisible = !value; Actions(); RefreshCollision(); }
    private async Task DeleteModSection()
    {
        var paths = InputPaths;
        var section = SelectedLocation;
        if (Busy || section == null || paths != _scannedPaths || paths.Mod.Length == 0) return;
        SetBusy(true);
        string backup;
        try
        {
            var files = await Task.Run(() => BotwMapSources.InspectSectionRemoval(paths.Root, paths.Mod, section));
            if (files.Length == 0) throw new IOException("No loose mod placements remain. Reload the section list.");
            string unsaved = _assets?.Document.Section == section && _assets.Document.Dirty ? "\nUnsaved edits to this section will also be discarded." : "";
            if (!await Dialogs.Confirm(_owner, "Delete mod section " + section,
                "Back up and remove these mod placements? Game files and packs will not change."+unsaved+"\n\n"+string.Join("\n", files.Select(f=>f.Path)))) return;
            _cancel.IsEnabled = false;
            backup = await Task.Run(() => BotwMapSources.RemoveSection(paths.Root, paths.Mod, section, files, AppDataPaths.SettingsFile("section-backups")));
            if (_assets?.Document.Section == section) ClearSection();
        }
        finally { SetBusy(false); }
        await Scan();
        _status.Text = $"Removed {section} mod placements. Backup: {backup}";
    }

    internal async Task Scan()
    {
        if (Busy) return;
        string root = _root.Text?.Trim() ?? "", mod = _mod.Text?.Trim() ?? "";
        _atlasCancellation?.Cancel();
        _detailSources = null;
        SetBusy(true); _status.Text = "Finding BotW sections...";
        try
        {
            _status.Text = await RefreshSectionCatalog(root, mod, _cancellation!.Token, afterSave:false);
            if (_persistPaths) AtomicFile.WriteAllBytes(SettingsPath, JsonSerializer.SerializeToUtf8Bytes(new Paths(root, mod)));
        }
        catch (OperationCanceledException) { _atlasCancellation?.Cancel(); _detailSources = null; _status.Text = "Scan cancelled."; }
        finally { SetBusy(false); }
    }

    private async Task<string> RefreshSectionCatalog(string root, string mod, CancellationToken token, bool afterSave)
    {
        var (vanilla,overlay) = await Task.Run(() =>
        {
            return (new BotwMapSources(BotwMapSources.FindRoots(root)),
                mod.Length == 0 ? null : new BotwMapSources(BotwMapSources.ModRoots(mod)));
        });
        var combined = overlay == null ? vanilla : new BotwMapSources(overlay, vanilla);
        var modRoots = overlay?.Roots ?? [];
        if (!afterSave)
            AtlasReady = LoadAtlasAsync(BotwMapAtlas.Sources(root,modRoots,vanilla.Roots), _atlasCancellation = new());
        var (sections, changed, files) = await Task.Run(() =>
        {
            HashSet<string> available = [];
            HashSet<string>? modified = mod.Length == 0 ? null : [];
            foreach (string section in BotwMapSources.Sections)
            {
                token.ThrowIfCancellationRequested();
                if (!combined.HasFieldSection(section)) continue;
                available.Add(section);
                if (overlay?.PlacementsDiffer(section, vanilla) == true) modified!.Add(section);
            }
            if (overlay != null)
                foreach (var shrine in overlay.Shrines())
                {
                    token.ThrowIfCancellationRequested();
                    if (overlay.PlacementsDiffer(shrine, vanilla)) modified!.Add(shrine);
                }
            // Rescanning an unchanged overlay should keep the live document and its undo history.
            var files = (overlay?.Roots ?? []).SelectMany(r => new DirectoryInfo(r).EnumerateFiles("*",
                new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                .Select(f => { token.ThrowIfCancellationRequested(); return (f.FullName, f.Length, f.LastWriteTimeUtc.Ticks); })
                .OrderBy(f => f.FullName, StringComparer.Ordinal).ToArray();
            return (available, modified, files);
        });
        bool sameRoots = _sources?.Roots.SequenceEqual(combined.Roots) == true;
        bool keepScene = afterSave && _assets != null && ReferenceEquals(_loadedSources,_sources);
        if (!sameRoots || !_overlayFiles.SequenceEqual(files)) _sources = combined;
        if (keepScene) _loadedSources = _sources;
        _overlayFiles = files;
        _modRoots = modRoots;
        _loosePlacements = files.Select(f => f.FullName).Where(p => p.EndsWith(".smubin",StringComparison.Ordinal))
            .ToHashSet(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        _scannedPaths = new(root, mod);
        _cemuOverlay = BotwMapDocument.CemuMainFieldRoot(mod) != null;
        _hasModScan = changed != null;

        _map.SetSections(sections, clearMap: false, modSections: changed);
        var catalog=await Task.Run(()=>BotwShrineMap.Catalog(combined,combined.Shrines()));
        _shrineEntries=catalog.Entries; FilterShrines();
        _map.SetShrines(catalog.Pins);
        if(!afterSave) _map.SetShrineIcon(await Task.Run(()=>BotwShrineMap.Icon(combined)));
        int modShrines = changed?.Count(BotwMapSources.IsIndoor) ?? 0;
        string modCount = changed == null ? "" : $" / {changed.Count-modShrines} mod sections / {modShrines} mod dungeons";
        return $"{sections.Count} MainField sections{modCount} / {_shrineEntries.Length} shrines and dungeons / {combined.Roots.Count} resource folders";
    }
    private async Task LoadAtlasAsync(BotwMapSources sources, CancellationTokenSource cancellation)
    {
        _map.ClearTiles(keepOverview:_overviewRoots?.SequenceEqual(sources.Roots)==true);
        _overviewRoots=sources.Roots;
        _missingDetail.Clear();
        string cache = AtlasCache;
        try
        {
            foreach (string section in BotwMapSources.Sections)
            {
                var tile = await Task.Run(() =>
                {
                    for (int l=3; l>=0; l--)
                    {
                        cancellation.Token.ThrowIfCancellationRequested();
                        if (BotwMapAtlas.ReadTile(sources,section,l,cache) is {} image)
                            return l == 3 ? image : BotwMapAtlas.Preview(image);
                    }
                    return null;
                });
                cancellation.Token.ThrowIfCancellationRequested();
                if (tile != null) _map.SetTile(section,3,BotwMapSelector.CreateTile(tile),overview:true);
                else _map.RemoveOverview(section);
            }
            if (_map.TileCount == 0) throw new FileNotFoundException("No UI/MapTex/MainField map textures found in the selected resources.");
            _detailSources = sources;
            _ = RefineAtlasAsync();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex) { if (!cancellation.IsCancellationRequested && _browser.IsVisible) _status.Text = UserFacingExceptionFormatter.Format(ex); }
        finally
        {
            if (_atlasCancellation == cancellation) _atlasCancellation = null;
            cancellation.Dispose();
        }
    }

    private async Task RefineAtlasAsync()
    {
        if (_loadingDetail || _detailSources == null) return;
        _loadingDetail = true;
        try
        {
            while (_detailSources is {} sources && (_map.NextDetail(_missingDetail) ?? _map.NextWarm(_missingDetail)) is {} next)
            {
                try
                {
                    string cache = AtlasCache;
                    var tile = await Task.Run(() => BotwMapAtlas.ReadTile(sources,next.Section,next.Level,cache) is {} texture
                        ? BotwMapSelector.CreateTile(texture) : null);
                    if (_detailSources != sources) { tile?.Dispose(); continue; }
                    if (tile == null) _missingDetail.Add(next);
                    else if (_map.NextDetail(_missingDetail) == next)
                        _map.SetTile(next.Section,next.Level,tile,overview:false);
                    else
                        _map.CacheDetail(next.Section,next.Level,tile);
                }
                catch(Exception ex) when (ex is not OutOfMemoryException)
                {
                    if (_detailSources != sources) continue;
                    _missingDetail.Add(next);
                    if (_browser.IsVisible) _status.Text = UserFacingExceptionFormatter.Format(ex);
                }
            }
        }
        finally { _loadingDetail = false; }
    }

    internal static async Task ReclaimClosedSectionAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        await Task.Run(() => GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true));
    }

    internal async Task LoadSectionAsync(string section, Vector2? spawn = null)
    {
        if (Busy) return;
        if (_scannedPaths != InputPaths) await Scan();
        if (_sources == null || _scannedPaths != InputPaths) return;
        if (ReferenceEquals(_loadedSources, _sources) && _assets?.Document.Section == section)
        {
            ShowBrowser(false);
            if (spawn is {} drop && spawn != _loadedSpawn)
            {
                var ground = _picking!.HighestSurface(drop, _view.HiddenMeshes);
                _view.StartFlyAt(new(drop.X, ground + 2f ?? BotwMapSources.Center(section).Y, drop.Y));
            }
            _loadedSpawn = spawn;
            Summary(); _view.Focus(); ModelSurface?.RequestNextFrameRendering();
            return;
        }
        if (!await CanCloseAsync()) return;
        SetBusy(true);
        _loadingCover.IsVisible = true;
        ClearSection();
        ShowBrowser(false); _status.Text = "Loading " + section + "...";
        try
        {
            var progress = new Progress<string>(s => _status.Text = s);
            var assets = await Task.Run(() => BotwMapAssets.Load(_sources, section, progress, _cancellation!.Token));
            var prepared = await Task.Run(() => { var model = assets.BuildModel(); return (Model: model, Picking: new ShrineModelPicking(model)); });
            _cancellation!.Token.ThrowIfCancellationRequested();
            if (ModelSurface != null) ModelSurface.ShowSky = BotwMapSources.IsBeast(section) || !BotwMapSources.IsIndoor(section);
            _assets = assets; SetModel(prepared.Model, prepared.Picking); Filter(); ShowBrowser(false);
            var center=BotwMapSources.Center(section);
            var entry=spawn is {} p ? new Vector3(p.X,center.Y,p.Y) : center;
            if (BotwMapSources.IsIndoor(section))
            {
                var entrance = assets.Document.Actors.FirstOrDefault(a => a.Name is "DgnObj_EntranceElevator_A_01" or "DgnObj_WarpPoint_Remains")
                    ?? assets.Document.Actors.FirstOrDefault(a => a.Name == "Entrance" || a.Name == "DestinationAnchor");
                entry = entrance != null ? entrance.Transform.Position + new Vector3(0, 2, 0)
                    : (prepared.Model.BoundsMinimum + prepared.Model.BoundsMaximum) * .5f;
            }
            else if (prepared.Picking.HighestSurface(new(entry.X,entry.Z), _view.HiddenMeshes) is {} surfaceY)
                entry.Y = surfaceY + 2f;
            _view.StartFlyAt(entry);
            _loadedSources = _sources; _loadedSpawn = spawn;
            if (ModelSurface != null)
            {
                _status.Text = "Finishing rendering...";
                await ModelSurface.PrepareMapAsync(new Progress<string>(message => _status.Text = message), _cancellation!.Token);
                await ParticleLoad.WaitAsync(_cancellation.Token);
            }
            Dispatcher.UIThread.Post(() => _view.Focus(), DispatcherPriority.Loaded);
            Summary();
        }
        catch (OperationCanceledException) { ClearSection(); _status.Text = "Map loading cancelled."; ShowBrowser(true); }
        catch { ClearSection(); ShowBrowser(true); throw; }
        finally { _loadingCover.IsVisible = false; SetBusy(false); }
    }
    internal void Unload()
    {
        _detailSources = null;
        _atlasCancellation?.Cancel();
        ClearSection();
        _sources = null; _scannedPaths = null; _cemuOverlay = false; _overlayFiles = [];
        _map.SetSections([]);
        _map.SetShrines([]);_map.SetShrineIcon(null);
        _shrines.ItemsSource = null;
        _shrineEntries = [];
    }
    private void ClearSection()
    {
        ResetParticles();
        ParticleEffects.IsVisible=false;
        _loadedSources = null; _loadedSpawn = null;
        ClearCollision();
        _view.SetModel(null); _view.ModelItemPicker = null; _view.ModelSelectionBounds = null;
        MedohDefeated.IsVisible = false;
        _visibility.MedohDefeated = null;
        _rudaniaSettings.IsVisible = false;
        _visibility.Rudania = null;
        _view.Selected.Clear(); _view.HiddenMeshes.Clear(); _view.Data = new(); _model = null; _assets = null; _picking = null;
        _overlay.Assets = null; _actors.ItemsSource = null; _details.Children.Clear();
        if (ModelSurface != null) { ModelSurface.SampleMaterials = null; ModelSurface.SunTexture = null; ModelSurface.RequestNextFrameRendering(); }
    }
    private void SetModel(VisualModelData model, ShrineModelPicking picking, bool frame = true)
    {
        _model = model; _picking = picking;
        if (ModelSurface != null)
        {
            ModelSurface.SunTexture = _assets!.SunTexture;
            var banks=BotwPtcl.Banks(_assets.Document);
            if (!_effectBanks.SequenceEqual(banks))
            {
                ResetParticles();
                _effectBanks=banks;
            }
            ModelSurface.KeyLightDirection = null;
            ModelSurface.LightingEnvironment = null;
            ModelSurface.Brightness = _assets.ShrineLightLongitude.HasValue ? 1 : 3;
            if (_assets.ShrineLightLongitude.HasValue)
            {
                ModelSurface.LightingEnvironment = BotwLightingEnvironment.Indoor(_assets.ShrineBounce);
                ModelSurface.KeyLightDirection = _assets.ShrineLightDirection;
            }
        }
        var placements = _assets!.Document.Actors;
        _rudaniaSettings.IsVisible = placements.Any(a => a.Name == "RemainsFire") && placements.Any(a => a.Name == "SitRemainsFire");
        _visibility.Rudania = _rudaniaSettings.IsVisible ? RudaniaStage.SelectedItem as BotwMapVisibility.FireStage? : null;
        MedohDefeated.IsVisible = placements.Any(a => a.Name == "RemainsWind") && placements.Any(a => a.Name == "SitRemainsWind");
        _visibility.MedohDefeated = MedohDefeated.IsVisible ? MedohDefeated.IsChecked == true : null;
        foreach (var mesh in model.Meshes.Where(BotwMapMarker.IsMarker)) mesh.Texture = ModelTextures.ActorMarker;
        if (frame) _view.SetModel(model); else _view.SetModelPose(model);
        _view.ModelItemPicker = (origin, direction) => _picking.Pick(origin, direction, _view.HiddenMeshes);
        _overlay.Assets = _assets;
        if (ModelSurface != null) ModelSurface.SampleMaterials = _assets!.HasAnimatedMaterials ? _assets.SampleMaterials : null;
        _view.Data = new();
        foreach (var actor in _assets!.Document.Actors) _view.Data.Particles.Add(new() { Index = actor.Index, Position = actor.Transform.Position, Radius = .5f });
        ApplyVisibility();
    }
    private async Task RefreshModel()
    {
        if (_assets == null || Busy) return;
        int[] selected = SelectedIds();
        _refreshingViewport=_view.IsFocused && _moving.Length>0;
        SetBusy(true);
        try { var prepared = await Task.Run(() => { var model = _assets.BuildModel(); return (Model: model, Picking: new ShrineModelPicking(model)); }); SetModel(prepared.Model, prepared.Picking, frame: false); Filter(); Select(selected); Summary(); }
        finally { _refreshingViewport=false; SetBusy(false); }
    }
    private void Summary()
    {
        if (_assets == null) return;
        _status.Text = $"{_assets.Document.Section} / {_assets.Document.Actors.Count:N0} placements / {_assets.RenderedActors:N0} modeled actors / {_model?.TriangleCount:N0} triangles" + (_assets.Document.Dirty ? " / Modified" : "") + (_assets.Warnings.Count > 0 ? $" / {_assets.Warnings.Count} asset notices" : "");
        ToolTip.SetTip(_status, string.Join("\n", _assets.Warnings.Take(40)));
    }
    private int[] SelectedIds() => _actors.SelectedItems?.OfType<BotwMapActor>().Select(a => a.Index).ToArray() ?? [];
    private void Filter()
    {
        if (_assets == null) return;
        var selected = SelectedIds(); _selecting = true;
        _actors.ItemsSource = _assets.Document.Actors.Where(a => a.ToString().Contains(_search.Text ?? "", StringComparison.OrdinalIgnoreCase)).ToArray();
        _selecting = false; Select(selected);
    }
    private void Select(IEnumerable<int> selected)
    {
        var ids = selected.ToHashSet(); _selecting = true; _actors.SelectedItems?.Clear();
        foreach (var actor in (_actors.ItemsSource as IEnumerable<BotwMapActor>) ?? []) if (ids.Contains(actor.Index)) _actors.SelectedItems?.Add(actor);
        _selecting = false; Selected();
    }
    private void ClearCollision()
    {
        _collisionRead?.Cancel();
        _collisionRead = null;
        _collisionStatus.Text = "";
        _overlay.Collision = [];
        _overlay.InvalidateVisual();
    }
    internal (BotwMapSources Sources, BotwMapActor Actor, string Section)? CollisionSelection()
    {
        if (!_editor.IsVisible || _assets==null || _sources==null || _actors.SelectedItems?.Count!=1 ||
            _actors.SelectedItem is not BotwMapActor actor) return null;
        return (new BotwMapSources(_sources.Roots).ForScene(_assets.Document.Section),actor,_assets.Document.Section);
    }
    internal VisualModelData? CollisionSourceModel(string actor) => _assets?.LocalModel(actor);
    internal (string Dump,string Mod)? ActorCollisionOverlay => _scannedPaths is { Mod.Length: > 0 } p ? (p.Root,p.Mod) : null;
    internal void RefreshActorCollision() => RefreshCollision();
    private async void RefreshCollision()
    {
        ClearCollision();
        if (_editor?.IsVisible != true || _assets == null || _sources == null) return;
        string section = _assets.Document.Section;
        if (_showCollision.IsChecked != true) return;
        if (_actors.SelectedItems?.Count != 1 || _actors.SelectedItem is not BotwMapActor actor)
        {
            _collisionStatus.Text = "Select one actor to view collision.";
            return;
        }
        using var read = new CancellationTokenSource();
        _collisionRead = read;
        var token = read.Token;
        var roots = _sources.Roots;
        string? mod = _scannedPaths?.Mod;
        _collisionStatus.Text = "Reading collision...";
        try
        {
            await Task.Delay(90,token);
            var (wires, summary, detail) = await Task.Run(() =>
            {
                // Generating a mod's first tile may have created its content directory since the scan.
                var sources = new BotwMapSources(string.IsNullOrEmpty(mod) ? roots : BotwMapSources.ModRoots(mod).Concat(roots));
                var drawn = new List<BotwMapOverlay.Wire>();
                var notes = new List<string>();
                if (BotwMapSources.Sections.Contains(section))
                    try { drawn.AddRange(BotwPlacementCollision.ReadSaved(sources,section,actor.Hash,token).Select(BotwMapOverlay.Wire.From)); }
                    catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException) { notes.Add("Baked: "+ex.Message); }
                int baked=drawn.Count;
                token.ThrowIfCancellationRequested();
                try
                {
                    var geometry=BotwPlacementCollision.ReadActor(sources.ForScene(section),actor.Name,token);
                    var matrix=Matrix4x4.CreateScale(geometry.Scale)*actor.Matrix;
                    foreach (var mesh in geometry.Meshes)
                    {
                        var wire=BotwMapOverlay.Wire.From(mesh);
                        drawn.Add(wire with { ActorOwned=true, Vertices=Array.ConvertAll(wire.Vertices,v=>Vector3.Transform(v,matrix)) });
                    }
                    if (geometry.Partial) notes.Add("Some actor shapes are unsupported or bone-bound.");
                }
                catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException) { notes.Add("Actor: "+ex.Message); }
                return (drawn.ToArray(), $"Actor: {drawn.Count-baked}   Baked: {baked}"+(notes.Count>0 ? " (partial)" : ""),string.Join("\n",notes));
            }, token);
            if (token.IsCancellationRequested) return;
            _overlay.Collision = wires;
            _overlay.InvalidateVisual();
            _collisionStatus.Text = summary;
            ToolTip.SetTip(_collisionStatus,detail.Length==0 ? "Actor physics in green; baked collision in cyan." : detail);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!token.IsCancellationRequested) _collisionStatus.Text = UserFacingExceptionFormatter.Format(ex);
        }
        finally { if (_collisionRead == read) _collisionRead = null; }
    }
    private void Selected()
    {
        if (_selecting) return;
        RefreshCollision();
        _details.Children.Clear(); _view.Selected.Clear(); _view.ModelSelectionBounds = null;
        int[] ids = SelectedIds(); foreach (int id in ids) _view.Selected.Add(id); _view.CanTransform = ids.Length > 0;
        int? pastPole = ids.Length == 1 && _actors.SelectedItem is BotwMapActor { Name: BotwMapVisibility.PastPole } past ? past.Index : null;
        if (_previewPastPole != pastPole)
        {
            _previewPastPole = pastPole;
            ApplyVisibility();
        }
        var bounds = ids.Select(i => _picking?.Bounds(i)).OfType<(Vector3, Vector3)>().ToArray();
        if (bounds.Length > 0) _view.ModelSelectionBounds = (bounds.Select(b => b.Item1).Aggregate(Vector3.Min), bounds.Select(b => b.Item2).Aggregate(Vector3.Max));
        if (_actors.SelectedItem is BotwMapActor actor)
        {
            _details.Children.Add(new TextBlock { Text = ids.Length == 1 ? actor.Name : $"{ids.Length} selected", TextWrapping = Avalonia.Media.TextWrapping.Wrap });
            if (ids.Length == 1)
            {
                _details.Children.Add(new TextBlock { Text = $"{actor.Layer} / {actor.Hash:x8}" });
                var position = Fields("Position", actor.Transform.Position); var rotation = Fields("Rotation (degrees)", actor.Transform.Rotation * (180 / MathF.PI)); var scale = Fields("Scale", actor.Transform.Scale);
                _details.Children.Add(Command("Apply transform", async () =>
                {
                    Vector3 Value(NumericUpDown[] fields) => new((float)(fields[0].Value ?? throw new ArgumentException("Enter all coordinates.")), (float)(fields[1].Value ?? throw new ArgumentException("Enter all coordinates.")), (float)(fields[2].Value ?? throw new ArgumentException("Enter all coordinates.")));
                    _assets!.Document.SetTransform(actor.Index, new(Value(position), Value(rotation) * (MathF.PI / 180), Value(scale))); await RefreshModel();
                }, track: false));
                _details.Children.Add(new TextBlock { Text = "Actor name" });
                var actorName = new TextBox { Text = actor.Name };
                _details.Children.Add(actorName);
                var edits=new Dictionary<string,Func<string>>();
                foreach(var property in _assets!.Document.Properties(actor))
                {
                    var label=property.Path == BotwMapDocument.ChestContentsPath && _assets.Document.IsChest(actor) ? "Contents (DropActor)" : property.Path.Replace("~1","/").Replace("~0","~").Replace("/"," / ");
                    if (_assets.Document.IsChest(actor) && property.Path is "!Parameters/EnableRevival" or "!Parameters/IsInGround")
                        label = property.Path.Split('/')[1];
                    if(property.Type==BymlLibrary.BymlNodeType.Bool)
                    {
                        var field=new CheckBox {Content=new TextBlock {Text=label,TextWrapping=Avalonia.Media.TextWrapping.Wrap},IsChecked=property.Value=="true",IsEnabled=property.Editable};
                        _details.Children.Add(field);if(property.Editable)edits[property.Path]=()=>field.IsChecked==true?"true":"false";
                    }
                    else
                    {
                        _details.Children.Add(new TextBlock {Text=label,TextWrapping=Avalonia.Media.TextWrapping.Wrap});
                        var field=new TextBox {Text=property.Value,IsReadOnly=!property.Editable};ToolTip.SetTip(field,property.Path + " (" + property.Type + ")");
                        _details.Children.Add(field);if(property.Editable)edits[property.Path]=()=>field.Text??"";
                    }
                }
                _details.Children.Add(Command("Apply properties", () => ApplyProperties(actor, actorName.Text?.Trim() ?? "",
                    edits.ToDictionary(p => p.Key, p => p.Value())), track:false));
            }
        }
        _view.InvalidateVisual(); ModelSurface?.RequestNextFrameRendering(); Actions();
    }
    private async Task GenerateCollision()
    {
        if (Busy || !_generateCollision.IsEnabled || _assets == null || _scannedPaths is not {} paths ||
            _actors.SelectedItem is not BotwMapActor actor) return;
        var doc = _assets.Document;
        if(CollisionSelection() is not {} selected) return;
        bool bake;
        SetBusy(true);
        try { bake=await Task.Run(()=>BotwPlacementCollision.UsesPlacementBake(selected.Sources,actor.Name)); }
        finally { SetBusy(false); }
        if(!bake)
        {
            await CollisionView.OpenMapWindow(_owner,this,ModelSurface!=null,generateMissing:true);
            return;
        }
        if (doc.Dirty) throw new InvalidOperationException("Export placements before generating collision.");
        if (!await Dialogs.Confirm(_owner, "Generate baked collision",
            $"Bake the authored fixed collision for {actor.Name} ({actor.Hash:x8}) into {doc.Section} now? This updates the mod's collision tile and its RSTB if needed.")) return;
        SetBusy(true);
        try
        {
            var message = await Task.Run(() => BotwPlacementCollision.Generate(doc, actor, paths.Root, paths.Mod));
            if (_showCollision.IsChecked == true) RefreshCollision();
            else _showCollision.IsChecked = true;
            _saveNotice.Text = message; _saveNotice.IsVisible = true; _noticeTimer.Stop(); _noticeTimer.Start();
        }
        finally { SetBusy(false); }
    }
    private async Task ApplyProperties(BotwMapActor actor, string name, Dictionary<string,string> edits)
    {
        if (Busy || _assets == null || _sources == null) return;
        if (name == actor.Name)
        {
            _assets.Document.SetProperties(actor.Index, edits); Filter(); Summary(); Actions(); return;
        }
        if (!_assets.ActorNames.Contains(name, StringComparer.Ordinal))
            throw new ArgumentException("Actor not found in the selected game dump or overlay: " + name);
        SetBusy(true);
        try
        {
            if (ModelSurface != null) ModelSurface.SampleMaterials = null;
            var token = _cancellation!.Token;
            await Task.Run(() => _assets.LoadModels(_sources, [name], cancellation: token));
            token.ThrowIfCancellationRequested(); _cancel.IsEnabled = false;
            _assets.Document.SetProperties(actor.Index, edits, name);
            var prepared = await Task.Run(() => { var m = _assets.BuildModel(); return (m, new ShrineModelPicking(m)); });
            SetModel(prepared.m, prepared.Item2, frame: false);
            if (!_assets.Document.Actors[actor.Index].ToString().Contains(_search.Text ?? "", StringComparison.OrdinalIgnoreCase)) _search.Text = "";
            Filter(); Select([actor.Index]); Summary();
        }
        catch (OperationCanceledException) { Summary(); }
        finally { if (ModelSurface != null) ModelSurface.SampleMaterials = _assets.HasAnimatedMaterials ? _assets.SampleMaterials : null; SetBusy(false); }
    }
    private async Task AddActor()
    {
        if (Busy || _assets == null || _sources == null) return;
        _view.FinishTransform(false);
        var position = _actors.SelectedItem is BotwMapActor selected ? selected.Transform.Position :
            _picking!.PointInFront(_view.FlyPosition, -_view.ViewDirection, _view.HiddenMeshes);
        var dialog = new Window { Title = "Add actor", Width = 500, Height = 620, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new DockPanel { Margin = new Thickness(16) };
        var search = new TextBox { Watermark = "Search actor names" };
        DockPanel.SetDock(search, Dock.Top); panel.Children.Add(search);
        var footer = new StackPanel { Spacing = 10, Margin = new Thickness(0,12,0,0) };
        var layers = _assets.Document.Sources.Select(s => s.Relative.EndsWith("_Static.smubin") ? "Static" : "Dynamic").Distinct().ToArray();
        var layer = new ComboBox { ItemsSource = layers, SelectedItem = layers.Contains("Dynamic") ? "Dynamic" : layers[0], HorizontalAlignment = HorizontalAlignment.Stretch };
        static string LayerTip(string? value) => value == "Static"
            ? "Use for linked actors or rails, such as a chest unlocked by defeating a camp. Placement data stays loaded with the stage."
            : "Use for standalone actors, such as a chest with a fixed reward. The overworld loads these placements when Link is nearby.";
        layer.ItemTemplate = new FuncDataTemplate<string>((value,_) =>
        {
            var item = new TextBlock { Text = value, HorizontalAlignment = HorizontalAlignment.Stretch };
            ToolTip.SetTip(item,LayerTip(value)); return item;
        });
        ToolTip.SetTip(layer,LayerTip(layer.SelectedItem as string));
        layer.SelectionChanged += (_,_) => ToolTip.SetTip(layer,LayerTip(layer.SelectedItem as string));
        footer.Children.Add(new TextBlock { Text = "Layer" }); footer.Children.Add(layer);
        var xyz = new Grid { ColumnDefinitions = new("*,*,*") }; var coordinates = new NumericUpDown[3];
        for (int i=0;i<3;i++) { var field = coordinates[i] = new() { Value=(decimal)position[i], FormatString="0.###", ShowButtonSpinner=false, Margin=new Thickness(0,0,4,0) }; ToolTip.SetTip(field,"XYZ"[i].ToString()); Grid.SetColumn(field,i); xyz.Children.Add(field); }
        footer.Children.Add(new TextBlock { Text = "Position (X / Y / Z)" }); footer.Children.Add(xyz);
        var buttons = new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right, Spacing=8 };
        var cancel = new Button { Content="Cancel", IsCancel=true }; var add = new Button { Content="Add actor", IsDefault=true, IsEnabled=false };
        buttons.Children.Add(cancel); buttons.Children.Add(add); footer.Children.Add(buttons); DockPanel.SetDock(footer,Dock.Bottom); panel.Children.Add(footer);
        var list = new ListBox { Margin=new Thickness(0,8,0,0), ItemsSource=_assets.ActorNames }; panel.Children.Add(list); dialog.Content=panel;
        search.TextChanged += (_,_) => list.ItemsSource = _assets.ActorNames.Where(n => n.Contains(search.Text??"",StringComparison.OrdinalIgnoreCase)).ToArray();
        list.SelectionChanged += (_,_) => add.IsEnabled=list.SelectedItem is string && coordinates.All(c=>c.Value!=null);
        foreach(var c in coordinates)c.ValueChanged+=(_,_)=>add.IsEnabled=list.SelectedItem is string && coordinates.All(v=>v.Value!=null);
        cancel.Click+=(_,_)=>dialog.Close();
        add.Click+=(_,_)=>dialog.Close(list.SelectedItem as string);
        dialog.Opened+=(_,_)=>search.Focus();
        if (await dialog.ShowDialog<string?>(_owner) is not {} name) return;
        SetBusy(true);
        try
        {
            if (ModelSurface != null) ModelSurface.SampleMaterials = null;
            await Task.Run(()=>_assets.LoadModels(_sources,[name],new Progress<string>(s=>Dispatcher.UIThread.Post(()=>_status.Text=s)),_cancellation!.Token));
            _cancellation!.Token.ThrowIfCancellationRequested();
            _cancel.IsEnabled=false;
            var actor = _assets.Document.Add(name,(string)layer.SelectedItem!,new((float)coordinates[0].Value!,(float)coordinates[1].Value!,(float)coordinates[2].Value!));
            _search.Text=""; Select([]);
            var prepared=await Task.Run(()=>{var model=_assets.BuildModel();return (Model:model,Picking:new ShrineModelPicking(model));});
            SetModel(prepared.Model,prepared.Picking,frame:false); Filter(); Select([actor.Index]);
            if (ModelSurface != null) await ModelSurface.WaitForMapUpdateAsync(CancellationToken.None);
            Summary();
        }
        catch(OperationCanceledException) { Summary(); }
        finally { if (ModelSurface != null) ModelSurface.SampleMaterials = _assets.HasAnimatedMaterials ? _assets.SampleMaterials : null; SetBusy(false); }
    }
    private async Task History(bool redo)
    {
        if (Busy || _assets == null) return;
        _view.FinishTransform(false);
        var hashes = _actors.SelectedItems?.OfType<BotwMapActor>().Select(a=>a.Hash).ToHashSet() ?? [];
        Select([]);
        if(redo)_assets.Document.Redo();else _assets.Document.Undo();
        await RefreshModel(); Select(_assets.Document.Actors.Where(a=>hashes.Contains(a.Hash)).Select(a=>a.Index));
    }
    private async Task DuplicateActors()
    {
        if (Busy || _assets == null || SelectedIds().Length == 0) return;
        _view.FinishTransform(false);
        var copies = _assets.Document.Duplicate(SelectedIds());
        if (copies.Any(i => !_assets.Document.Actors[i].ToString().Contains(_search.Text ?? "", StringComparison.OrdinalIgnoreCase)))
            _search.Text = "";
        await RefreshModel();
        Select(copies);
        _view.Focus();
    }
    private async Task DeleteActors()
    {
        if (Busy || _assets == null || SelectedIds().Length == 0) return;
        _view.FinishTransform(false);
        var ids = SelectedIds(); Select([]); _assets.Document.Delete(ids); await RefreshModel();
    }
    private NumericUpDown[] Fields(string label, Vector3 value)
    {
        _details.Children.Add(new TextBlock { Text = label }); var grid = new Grid { ColumnDefinitions = new("*,*,*") }; var result = new NumericUpDown[3];
        for (int i = 0; i < 3; i++) { var field = result[i] = new() { Value = (decimal)value[i], FormatString = "0.###", ShowButtonSpinner = false, Margin = new Thickness(0, 0, 4, 0) }; ToolTip.SetTip(field, "XYZ"[i].ToString()); Grid.SetColumn(field, i); grid.Children.Add(field); }
        _details.Children.Add(grid); return result;
    }
    internal Task<bool> CanCloseAsync() => Busy ? Task.FromResult(false) : _assets?.Document.Dirty == true ? Dialogs.Confirm(_owner, "Unsaved map placements", "Discard the unsaved placement changes?") : Task.FromResult(true);
    private void ClearSaveNotice() { _noticeTimer.Stop(); _saveNotice.IsVisible = false; }
    private async Task Export()
    {
        if (Busy || _assets == null) return;
        ClearSaveNotice();
        var doc = _assets.Document;
        var paths = _scannedPaths ?? throw new InvalidOperationException("Scan the map folders first.");
        bool field = BotwMapSources.Sections.Contains(doc.Section);
        string path = paths.Mod;
        if (BotwMapDocument.CemuMainFieldRoot(path) == null)
        {
            var folders = await _owner.StorageProvider.OpenFolderPickerAsync(new() { Title = "Export placements to folder" });
            if (folders.FirstOrDefault()?.TryGetLocalPath() is not { } selected) return;
            path = selected;
        }
        SetBusy(true);
        try
        {
            if (field && BotwMapDocument.CemuMainFieldRoot(path) != null)
            {
                var plan = await Task.Run(() => BotwMapDocument.ExportPackPlan(path, paths.Root));
                if (plan?.Unreadable == true && !await Dialogs.Confirm(_owner, "Prepare loose MainField", plan.Message+"\n\n"+plan.Target)) return;
                await Task.Run(() => doc.ExportCemuMainField(path, paths.Root, plan));
            }
            else if (!field && BotwMapDocument.CemuShrineTarget(path, doc.Section) != null)
                await Task.Run(() => doc.ExportCemuShrine(path, paths.Root));
            else await Task.Run(() => doc.Export(path, _sources!.Roots.Append(paths.Root)));
            string? refreshWarning = null;
            string? relative = paths.Mod.Length == 0 ? null : Path.GetRelativePath(paths.Mod, path);
            if (relative != null && !Path.IsPathRooted(relative) && relative != ".." &&
                !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                try { await RefreshSectionCatalog(paths.Root, paths.Mod, CancellationToken.None, afterSave:true); }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                { refreshWarning = "Section list could not refresh: " + UserFacingExceptionFormatter.Format(ex); }
            }
            _saveNotice.Text = $"{doc.Section} saved";
            RefreshCollision();
            ToolTip.SetTip(_saveNotice, path);
            _saveNotice.IsVisible = true;
            _noticeTimer.Start();
            if(doc.LastTransferCount!=0)
            {
                Select([]);
                var prepared=await Task.Run(()=>{var m=_assets.BuildModel();return (m,new ShrineModelPicking(m));});
                SetModel(prepared.m,prepared.Item2,frame:false);Filter();
            }
            Summary();
            if(doc.LastTransferCount!=0) _status.Text+=$" / Transferred {doc.LastTransferCount} to other sections";
            if(refreshWarning!=null) _status.Text+=" / "+refreshWarning;
        }
        finally { SetBusy(false); }
    }
}
