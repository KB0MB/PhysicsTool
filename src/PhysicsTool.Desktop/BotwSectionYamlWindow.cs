using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using BymlLibrary;
using HKCLTool;
using PhysicsTool.Core;

namespace PhysicsTool.Desktop;

internal sealed class BotwSectionYamlWindow : Window
{
    private sealed class Draft(BotwMapSource file, string text)
    {
        internal BotwMapSource File = file;
        internal string Text = text;
        internal string Saved = text;
        internal bool Dirty => Text != Saved;
    }
    private readonly ComboBox _layer = new() { ItemsSource = new[] { "Dynamic", "Static" }, SelectedIndex = 0 };
    private readonly TextBox _find = new() { Watermark = "Find in YAML", MinWidth = 160 };
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _source = new() { TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBox _text = new() { AcceptsReturn = true, IsInactiveSelectionHighlightEnabled = true,
        FontFamily = FontFamily.Parse("Consolas, Menlo, monospace"), TextWrapping = TextWrapping.NoWrap };
    private readonly Button _copy = new() { Content = "Copy all" }, _match = new() { Content = "Find next" }, _save = new() { Content = "Save" };
    private readonly Dictionary<string,Draft> _drafts = [];
    private readonly BotwMapSources _sources;
    private readonly string _section, _dump;
    private string _mod;
    private Draft? _draft;
    private int _lastMatch=-1, _generation;
    private bool _switching, _saving, _closing, _discard;
    internal bool WroteFiles { get; private set; }

    internal BotwSectionYamlWindow(BotwMapSources sources, string section, string dump, string mod)
    {
        _sources=sources; _section=section; _dump=dump; _mod=mod;
        Title = section + " placement YAML"; Width = 980; Height = 720; MinWidth = 710; MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new DockPanel { Margin = new Thickness(12) };
        var header = new StackPanel { Spacing = 6, Margin = new Thickness(0,0,0,8) };
        header.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _layer, _find, _match, _copy, _save } });
        header.Children.Add(_source);
        DockPanel.SetDock(header,Dock.Top); root.Children.Add(header);
        DockPanel.SetDock(_status,Dock.Bottom); root.Children.Add(_status); root.Children.Add(_text); Content = root;
        ScrollViewer.SetVerticalScrollBarVisibility(_text, ScrollBarVisibility.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(_text, ScrollBarVisibility.Auto);
        _text.PropertyChanged += (_,e) =>
        {
            if (!_switching && _draft is {} d && e.Property==TextBox.TextProperty)
            {
                d.Text=_text.Text??""; _lastMatch=-1; UpdateControls();
            }
        };
        _copy.Click += async (_,_) => { try { if (Clipboard != null && _draft!=null) await Clipboard.SetTextAsync(_draft.Text); } catch (Exception ex) { _status.Text = ex.Message; } };
        _save.Click += async (_,_) => await Save();
        _match.Click += (_,_) => Find(false);
        _find.TextChanged += (_,_) => _lastMatch=-1;
        _find.AddHandler(KeyDownEvent, (_,e) =>
        {
            if (e.Key==Key.Enter) { e.Handled=true; Find(e.KeyModifiers.HasFlag(KeyModifiers.Shift)); }
        },RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent,async (_,e) =>
        {
            if ((e.KeyModifiers & (KeyModifiers.Control|KeyModifiers.Meta))==0) return;
            if (e.Key==Key.F) { e.Handled=true; _find.Focus(); _find.SelectAll(); }
            if (e.Key==Key.S) { e.Handled=true; await Save(); }
        },RoutingStrategies.Tunnel);
        Opened += async (_,_) => await LoadLayer();
        _layer.SelectionChanged += async (_,_) => await LoadLayer();
        Closing += async (_,e) =>
        {
            if (_discard) return;
            if (_saving || _closing) { e.Cancel=true; return; }
            var dirty = _drafts.Where(p=>p.Value.Dirty).Select(p=>p.Key).ToArray();
            if (dirty.Length==0) return;
            e.Cancel=true; _closing=true;
            try { if (await Dialogs.Confirm(this,"Unsaved YAML","Discard unsaved changes to "+string.Join(" and ",dirty)+"?")) { _discard=true; Close(); } }
            finally { _closing=false; }
        };
        Closed += (_,_) => _generation++;
    }
    private async Task LoadLayer()
    {
        int version=++_generation;
        if (_layer.SelectedItem is not string layer) return;
        _draft=null; Display(); _source.Text="Loading "+layer+"...";
        try
        {
            if (!_drafts.TryGetValue(layer,out var d))
            {
                d=await Task.Run(() => _sources.Section(_section,layer) is {} file ? new Draft(file,FormatYaml(file.Bytes)) : null);
                if (version!=_generation) return;
                if (d==null) { _source.Text=layer+" layer not present"; return; }
                _drafts[layer]=d;
            }
            _draft=d; ShowSource(); Display();
        }
        catch(Exception ex) { if(version==_generation) _source.Text=UserFacingExceptionFormatter.Format(ex); }
    }
    internal static string FormatYaml(byte[] bytes) => Byml.FromBinary(BotwMapDocument.Decode(bytes)).ToYaml();
    private void ShowSource()
    {
        var f=_draft!.File; _source.Text=f.Entry==null?f.Path:f.Path+" :: "+f.Entry; ToolTip.SetTip(_source,_source.Text);
    }
    private void UpdateControls()
    {
        var d=_draft;
        _text.IsReadOnly=d==null || _saving; _layer.IsEnabled=!_saving;
        _match.IsEnabled=_copy.IsEnabled=d!=null; _save.IsEnabled=d?.Dirty==true && !_saving;
        _status.Text=d?.Dirty==true?"Modified":"";
    }
    private void Display()
    {
        _switching=true;
        try { _text.IsUndoEnabled=false; _text.Text=_draft?.Text??""; _text.CaretIndex=0; }
        finally { _text.IsUndoEnabled=true; _switching=false; }
        _lastMatch=-1; UpdateControls();
    }
    private void Find(bool backwards)
    {
        if (_find.Text is not {Length:>0} query || _draft is not {} d) return;
        string all=d.Text;
        int start=_lastMatch>=0 ? Math.Min(all.Length,_lastMatch+(backwards?0:query.Length)) : 0;
        int pos=backwards ? all.AsSpan(0,start).LastIndexOf(query,StringComparison.OrdinalIgnoreCase)
            : all.IndexOf(query,start,StringComparison.OrdinalIgnoreCase);
        if (pos<0) pos=backwards?all.LastIndexOf(query,StringComparison.OrdinalIgnoreCase):all.IndexOf(query,StringComparison.OrdinalIgnoreCase);
        if (pos<0) { _status.Text="No matches"; return; }
        _lastMatch=pos; _text.CaretIndex=pos;
        _text.SelectionStart=pos; _text.SelectionEnd=pos+query.Length;
        _text.ScrollToLine(all.AsSpan(0,pos).Count('\n'));
        UpdateControls();
    }
    private async Task Save()
    {
        if (_saving || _draft is not {} d || !d.Dirty || _layer.SelectedItem is not string layer) return;
        _saving=true; UpdateControls();
        string message="";
        try
        {
            if (_mod.Length==0)
            {
                var picked=await StorageProvider.OpenFolderPickerAsync(new(){ Title="Choose mod overlay for edited placements" });
                if (picked.FirstOrDefault()?.TryGetLocalPath() is not {} mod) return;
                _mod=mod;
            }
            var plan=!BotwMapSources.IsIndoor(_section) && BotwMapDocument.CemuMainFieldRoot(_mod)!=null ?
                await Task.Run(()=>BotwMapDocument.ExportPackPlan(_mod,_dump)):null;
            if (plan?.Unreadable==true && !await Dialogs.Confirm(this,"Prepare loose MainField",plan.Message+"\n\n"+plan.Target)) return;
            string text=d.Text;
            d.File=await Task.Run(()=>BotwSectionYaml.Save(_dump,_mod,_section,layer,d.File,text,plan));
            d.Saved=text; WroteFiles=true; ShowSource(); message="Saved "+layer;
        }
        catch(Exception ex)
        {
            await Dialogs.Show(this,"Could not save "+layer,new StackPanel { Margin=new Thickness(16), MaxWidth=620, Children = { new TextBlock { Text=UserFacingExceptionFormatter.Format(ex), TextWrapping=TextWrapping.Wrap } } });
        }
        finally { _saving=false; UpdateControls(); if(message.Length>0) _status.Text=message; }
    }
}
