using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using HKCLTool;
using PhysicsTool.Core;
using System.Text.Json;

namespace PhysicsTool.Desktop;

internal sealed partial class ShrineSceneView
{
    private sealed record MapOptions(string Mod = "", bool Highlight = false, bool Hide = false, bool Performance = false, bool Preload = false, int BakeSize = 768, bool MaterialAnimations = true, bool Shadows = true);
    private readonly CheckBox _sunShadows = new() { Content = "Shadows", IsChecked = true };
    private readonly CheckBox _materialAnimations = new() { Content = "Material Animations", IsChecked = true };
    private volatile bool _playMaterials = true;

    // Keep the current frame while paused, without catching up on resume.
    internal sealed class MaterialClock
    {
        private double last, time;
        internal double Advance(double seconds, bool playing)
        {
            if (seconds < last) last = time = 0;
            if (playing) time += seconds - last;
            last = seconds;
            return time;
        }
    }
    private readonly ComboBox _bake = new() { ItemsSource = new[] {"512", "768", "1024"} };
    private int BakeSize => _bake.SelectedIndex switch { 0 => 512, 2 => 1024, _ => 768 };
    private int _loadedBakeSize;
    private readonly TextBox _mod = new() { Name = "TotkModOverlay" };
    private readonly CheckBox _highlight = new() { Content = "Highlight Mod Sections" }, _hide = new() { Content = "Hide Shrines" },
        _performance = new() { Content = "Performance Mode" }, _preload = new() { Content = "Preload full map" };
    private Button _deleteOverride = null!, _browseMod = null!;
    private TotkMapOverlay? _overlay;
    private string? _scannedRoot, _scannedMod;
    private TotkSectionAtlas? _loadedAtlas;
    private HashSet<string> _modified = [];
    private bool _remember;
    private static string OptionsPath => AppDataPaths.SettingsFile("totk-map-picker.json");

    private void SaveOptions()
    {
        if (!_remember) return;
        var options = new MapOptions(_scannedMod ?? "", _highlight.IsChecked == true, _hide.IsChecked == true,
            _performance.IsChecked == true, _preload.IsChecked == true, BakeSize, _playMaterials, _sunShadows.IsChecked == true);
        try { AtomicFile.WriteAllBytes(OptionsPath, JsonSerializer.SerializeToUtf8Bytes(options)); }
        catch (IOException ex) { _catalogStatus.Text = ex.Message; }
    }
    private void BuildOptions(StackPanel header, Button browse, Button reload, bool remember)
    {
        _remember = remember;
        MapOptions prefs = new();
        try { if (remember && File.Exists(OptionsPath)) prefs = JsonSerializer.Deserialize<MapOptions>(File.ReadAllBytes(OptionsPath)) ?? prefs; }
        catch (Exception e) when (e is IOException or JsonException) { }
        _mod.Text = prefs.Mod; _highlight.IsChecked = prefs.Highlight; _hide.IsChecked = prefs.Hide;
        _performance.IsChecked = prefs.Performance; _preload.IsChecked = prefs.Preload;
        _bake.SelectedIndex = prefs.BakeSize switch {512=>0,1024=>2,_=>1};
        _bake.SelectionChanged += (_,_) => SaveOptions();
        _materialAnimations.IsChecked = _playMaterials = prefs.MaterialAnimations;
        _sunShadows.IsChecked = prefs.Shadows;
        _sunShadows.IsEnabled = !prefs.Performance;
        if (ModelSurface != null) ModelSurface.CastShadows = prefs.Shadows;
        _sunShadows.IsCheckedChanged += (_,_) =>
        {
            if (ModelSurface != null) ModelSurface.CastShadows = _sunShadows.IsChecked == true;
            SaveOptions();
            ModelSurface?.RequestNextFrameRendering();
        };
        _materialAnimations.IsCheckedChanged += (_,_) =>
        {
            _playMaterials = _materialAnimations.IsChecked == true;
            SaveOptions();
            ModelSurface?.RequestNextFrameRendering();
        };
        void Row(string label, TextBox field, Button button)
        {
            var row = new Grid { ColumnDefinitions = new("180,*,Auto") };
            row.Children.Add(new TextBlock { Text=label, VerticalAlignment=VerticalAlignment.Center });
            Grid.SetColumn(field,1); row.Children.Add(field); Grid.SetColumn(button,2); row.Children.Add(button);
            header.Children.Add(row);
        }
        Row("Game dump folder", _root, browse);
        _browseMod = Command("Browse", async () => {
            var folders = await _owner.StorageProvider.OpenFolderPickerAsync(new() {Title="TotK mod overlay"});
            if(folders.FirstOrDefault()?.TryGetLocalPath() is {} path) { _mod.Text=path; await Scan(); }
        });
        Row("Mod overlay (optional)", _mod, _browseMod);
        var tools = new DockPanel();
        var right = new WrapPanel { HorizontalAlignment=HorizontalAlignment.Right };
        foreach(var box in new[]{_hide,_performance,_highlight}) { box.Margin=new Thickness(8,0,0,0); right.Children.Add(box); }
        DockPanel.SetDock(right,Dock.Right); tools.Children.Add(right);
        var left=new WrapPanel(); left.Children.Add(reload);
        _deleteOverride=Command("Delete mod section", DeleteOverride); left.Children.Add(_deleteOverride); left.Children.Add(_preload);
        left.Children.Add(new TextBlock { Text="Terrain bake", Margin=new Thickness(12,0,6,0), VerticalAlignment=VerticalAlignment.Center });
        left.Children.Add(_bake);
        ToolTip.SetTip(_bake,"Texture width per 100 m of terrain. Higher values use more memory and take longer to load.");
        tools.Children.Add(left); header.Children.Add(tools);
        ToolTip.SetTip(_hide,"Hide map pins without removing shrines from the Shrines tab.");
        ToolTip.SetTip(_highlight,"Keep modded sections in color and modded shrines blue. Dim other sections and show untouched shrines in orange.");
        ToolTip.SetTip(_performance,"Use simpler materials and skip shadows, particles and material animations in the 3D editor.");
        ToolTip.SetTip(_preload,"Keep the active layer's full-resolution map tiles in memory. Uses extra RAM.");
        foreach(var map in _maps) { map.HideShrines(prefs.Hide); }
        if(ModelSurface!=null) ModelSurface.PerformanceMode=prefs.Performance;
        _hide.IsCheckedChanged+=(_,_)=>{ foreach(var map in _maps) map.HideShrines(_hide.IsChecked==true); SaveOptions(); };
        _highlight.IsCheckedChanged+=(_,_)=>{ foreach(var map in _maps) map.HighlightMods(_overlay!=null && _highlight.IsChecked==true); SaveOptions(); };
        _performance.IsCheckedChanged+=(_,_)=>
        {
            _sunShadows.IsEnabled=_performance.IsChecked!=true;
            if(ModelSurface!=null) ModelSurface.PerformanceMode=_performance.IsChecked==true;
            UpdateParticleMode();
            SaveOptions();
        };
        _preload.IsCheckedChanged+=(_,_)=>{ RefreshPicker(); SaveOptions(); };
    }
    private bool SourcesCurrent => _scannedRoot!=null && _scannedRoot==_root.Text?.Trim() && _scannedMod==(_mod.Text?.Trim() ?? "");
    private async Task DeleteOverride()
    {
        if(Busy || !SourcesCurrent || _overlay is not {} overlay || SelectedEntry is not {} entry || !_modified.Contains(entry.RelativePath))return;
        if(!await Dialogs.Confirm(_owner,"Delete mod section",$"Remove the placement and collision overrides for {entry.RelativePath} from this mod? The game dump will not change."))return;
        if(!await CanCloseAsync())return;
        foreach(var file in overlay.Overrides(entry)) File.Delete(file);
        await ScanCore();
    }
    private string ShrineLabel(ShrineSceneEntry entry)
    {
        string id=Path.GetFileName(entry.RelativePath);
        return _atlas?.Pins.FirstOrDefault(x=>x.Pin.Dungeon==id).Pin?.Label ?? id;
    }
}
