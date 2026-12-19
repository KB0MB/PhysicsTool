using System.Numerics;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using PhysicsTool.Core;

namespace PhysicsTool.Desktop;

internal sealed partial class ShrineSceneView
{
    private readonly TabStrip _layers = new() { Name = "TotkLayers", SelectedIndex = 1,
        ItemsSource = new[] { "Sky", "Ground", "Depths", "Shrines" } };
    private readonly BotwMapSelector[] _maps = CreateMapLayers();
    private static BotwMapSelector[] CreateMapLayers()
    {
        var camera = new BotwMapSelector.MapCamera();
        return [new(camera), new(camera), new(camera)];
    }
    private readonly ComboBox _islands = new() { Name = "SkyScenes", HorizontalAlignment = HorizontalAlignment.Left,
        MaxWidth = 500, IsVisible = false };
    private readonly HashSet<(string,int)>[] _missing = [[],[],[]];
    private TotkSectionAtlas? _atlas;
    private bool _painting, _refreshing;
    private int Layer => _layers.SelectedIndex;
    private BotwMapSelector? ActiveMap => Layer is >=0 and <3 ? _maps[Layer] : null;
    private bool ShowingMap => ActiveMap != null;
    // These interiors live in the world BANC. Keep YAML, edits and exports
    // attached to the real section, even when opening a landmark directly.
    internal sealed record DepthsView(ShrineSceneEntry Section, string Label, Vector3 Eye, float Yaw, float Pitch)
    {
        public override string ToString() => Label;
    }
    private DepthsView? SelectedView => Layer == 2 && _islands.IsVisible ? _islands.SelectedItem as DepthsView : null;
    private ShrineSceneEntry? SelectedEntry => !ShowingMap ? _scenes.SelectedItem as ShrineSceneEntry :
        ActiveMap?.Shrine is {} pin ? _entries.FirstOrDefault(e=>e.RelativePath.Replace('\\','/')=="SmallDungeon/"+pin.Dungeon) :
        SelectedView is {} landmark ? landmark.Section :
        Layer == 0 || _islands.IsVisible ? _islands.SelectedItem as ShrineSceneEntry :
        _entries.FirstOrDefault(e => e.RelativePath.Replace('\\','/') == (Layer == 1 ? "MainField/" : "MinusField/") + ActiveMap?.Section);

    private Control BuildPicker()
    {
        var panel = new Grid();
        foreach (var map in _maps)
        {
            panel.Children.Add(map);
            map.SelectionChanged += () => { if (!_refreshing && map == ActiveMap) RefreshPicker(); };
            map.OpenRequested += async () =>
            {
                try { await LoadSelected(); } catch (Exception ex) { _catalogStatus.Text = ex.Message; }
            };
            map.ViewChanged += () => PaintMaps();
        }
        panel.Children.Add(_scenes);
        _layers.SelectedIndex = 1;
        _layers.SelectionChanged += (_, _) => RefreshPicker();
        _islands.SelectionChanged += (_, _) => UpdateOpen();
        AttachedToVisualTree += (_,_) => PaintMaps();
        RefreshPicker();
        return panel;
    }

    private void ConfigureMaps()
    {
        if(_atlas is not {} atlas)return;
        _refreshing=true;
        try {
            for(int i=0;i<3;i++) {
                var map=_maps[i]; var prefix=i==1?"MainField/":"MinusField/";
                var available=_entries.Select(e=>e.RelativePath.Replace('\\','/')).Where(p=>p.StartsWith(prefix)).Select(p=>p[prefix.Length..]).Where(BotwMapSources.Sections.Contains);
                var mods=_modified.Select(p=>p.Replace('\\','/')).Where(p=>p.StartsWith("SmallDungeon/") || (i!=0 && p.StartsWith(prefix))).Select(Path.GetFileName).OfType<string>().ToHashSet();
                if(i==0) mods.UnionWith(atlas.Islands.Where(k=>k.Value.Any(x=>_modified.Contains(x.Scene.RelativePath))).Select(k=>k.Key));
                map.SetSections(i==0?atlas.Islands.Keys:available,false,_overlay==null?null:mods);
                map.SetShrines(atlas.Pins.Where(p=>i<2 && p.Sky==(i==0)).Select(p=>p.Pin).ToArray());
                map.SetShrineIcon(i<2?atlas.Icon:null); map.HighlightMods(_overlay!=null && _highlight.IsChecked==true);
            }
        } finally { _refreshing=false; }
    }

    private void RefreshPicker()
    {
        _refreshing = true;
        try
        {
            var query = _sceneSearch.Text?.Trim() ?? "";
            bool mapVisible = ShowingMap;
            for (int i=0;i<3;i++) {
                _maps[i].IsVisible=mapVisible && i==Layer;
                _maps[i].PreloadFull(i==Layer && _preload.IsChecked==true);
            }
            _sceneSearch.IsVisible=!mapVisible;
            _scenes.IsVisible = !mapVisible;
            _sceneSearch.PlaceholderText = Layer == 3 ? "Search shrines" : "Search map scenes";
            if (!mapVisible)
            {
                var result = _entries.Where(e => (Layer != 3 || e.RelativePath.Replace('\\','/').StartsWith("SmallDungeon/Dungeon", StringComparison.OrdinalIgnoreCase))
                    && (e.RelativePath.Contains(query,StringComparison.OrdinalIgnoreCase) || ShrineLabel(e).Contains(query,StringComparison.OrdinalIgnoreCase))).ToArray();
                var old = _scenes.SelectedItem;
                _scenes.ItemsSource = result;
                _scenes.SelectedItem = old is ShrineSceneEntry previous && result.Contains(previous) ? previous : result.FirstOrDefault();
                _catalogStatus.Text = $"{result.Length:N0} {(Layer == 3 ? "shrines" : "scenes")}";
            }
            var map = ActiveMap;
            _islands.IsVisible = false;
            if (mapVisible && map != null)
            {
                _catalogStatus.Text = map.Shrine?.Label ?? (map.Spawn is {} p ? $"{map.Section}  /  X {p.X:0.0}  Z {p.Y:0.0}" : "");
                var temple = (Layer,map.Section) switch
                {
                    (2,"G-2") => _entries.FirstOrDefault(e=>e.IsFireTemple),
                    (1,"A-8") => _entries.FirstOrDefault(e=>e.IsLightningTemple),
                    _ => null
                };
                if (temple != null && map.Shrine == null && _entries.FirstOrDefault(e=>
                    e.RelativePath.Replace('\\','/') == (Layer == 1 ? "MainField/" : "MinusField/") + map.Section) is {} world)
                {
                    _islands.ItemsSource = new[] { world, temple };
                    _islands.SelectedIndex = 0;
                    _islands.IsVisible = true;
                }
                if (Layer == 2 && map.Section is "G-8" or "F-7" &&
                    _entries.FirstOrDefault(e=>e.RelativePath.Replace('\\','/') == "MinusField/" + map.Section) is {} cell)
                {
                    _islands.ItemsSource = map.Section == "G-8" ? new object[] { cell,
                        new DepthsView(cell,"Spirit Temple",new(1450,-410,3080),-2.79f,.38f),
                        new DepthsView(cell,"Spirit Temple / Arena",new(1381,-626,3275),-2.79f,.24f),
                        new DepthsView(cell,"Spirit Temple / Sanctuary",new(1350,-626,3359),-2.79f,.17f) }
                        : new object[] { cell,
                        new DepthsView(cell,"Construct Factory",new(868,-407,2240),0,.35f),
                        new DepthsView(cell,"Construct Factory / Assembly",new(868,-448,2159),0,.17f),
                        new DepthsView(cell,"Construct Factory / Lava depot",new(724,-420,2422),-2.9f,.28f) };
                    _islands.SelectedIndex = 0;
                    _islands.IsVisible = true;
                }
                if (Layer == 0 && map.Shrine==null)
                {
                    var choices = map.Section is {} section && _atlas?.Islands.GetValueOrDefault(section) is {} islands
                        ? islands.OrderBy(i=>Vector2.DistanceSquared(i.Center,map.Spawn ?? default)).Select(i=>i.Scene).ToArray() : [];
                    _islands.ItemsSource = choices; _islands.SelectedIndex = choices.Length > 0 ? 0 : -1;
                    _islands.IsVisible = choices.Length > 0;
                }
            }
            UpdateOpen();
        }
        finally { _refreshing = false; }
        PaintMaps();
    }

    private void UpdateOpen()
    {
        _load.Content = Layer == 3 || ActiveMap?.Shrine!=null ? "Open shrine" :
            SelectedView is {} landmark ? (landmark.Section.RelativePath.EndsWith("G-8") ? "Open temple" : "Open factory") :
            SelectedEntry?.IsTemple == true ? "Open temple" : "Open section";
        _viewYaml.IsEnabled = _load.IsEnabled = !Busy && SourcesCurrent && SelectedEntry != null;
        _deleteOverride.IsEnabled=_load.IsEnabled && SelectedEntry is {} entry && _modified.Contains(entry.RelativePath);
        _highlight.IsEnabled=_overlay!=null;
    }

    private async void PaintMaps()
    {
        if (_painting || _refreshing || _atlas == null || VisualRoot == null) return;
        _painting = true;
        try
        {
            while (_atlas is {} atlas && (_editor.IsVisible ? _sceneMap : ActiveMap) is {} map && VisualRoot != null)
            {
                int layer = Array.IndexOf(_maps,map);
                var misses = _missing[layer];
                var batch=BotwMapSources.Sections.Where(s=>map.TilePixels(s)==0 && !misses.Contains((s,3))).Take(8).Select(s=>(Section:s,Level:3)).ToArray();
                var detail=_editor.IsVisible ? null : map.NextDetail(misses); bool warm=false;
                if(batch.Length==0) {
                    if (_editor.IsVisible) break;
                    if(detail==null && _preload.IsChecked==true) { detail=map.NextWarm(misses); warm=true; }
                    if(detail is not {} next)break;
                    batch=[next];
                }
                var result=await Task.Run(()=>batch.AsParallel().WithDegreeOfParallelism(Math.Min(4,batch.Length)).Select(t=>{
                    try { return (t,image:atlas.Read("SGU"[layer],t.Section,t.Level),error:(string?)null); }
                    catch(Exception ex) when(ex is not OutOfMemoryException){ return (t,image:null,error:(string?)ex.Message); }
                }).ToArray());
                if(atlas!=_atlas)continue;
                foreach(var (tile,image,error) in result) {
                    if(image==null){misses.Add(tile); if(error!=null)_catalogStatus.Text=tile.Section+": "+error;}
                    else if(warm || (tile.Level!=3 && ActiveMap!=map))map.CacheDetail(tile.Section,tile.Level,BotwMapSelector.CreateTile(image));
                    else map.SetTile(tile.Section,tile.Level,BotwMapSelector.CreateTile(image),tile.Level==3);
                }
            }
        }
        finally { _painting = false; }
    }
}
