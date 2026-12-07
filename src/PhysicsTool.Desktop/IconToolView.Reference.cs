using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using HKCLTool;
using PhysicsTool.Core;

namespace PhysicsTool.Desktop;

internal sealed partial class IconToolView
{
    private readonly Button _compare;
    private readonly TextBlock _referenceLabel = new() { Text = "No game icon available", TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    internal bool CustomReference { get; private set; }
    internal VisualModelTexture? ReferenceTexture { get; private set; }
    private string _referenceName = "Game icon";

    private Control ReferencePanel()
    {
        var open = Command("Open custom icon", OpenCustomIcon); open.Name = "OpenCustomIcon";
        return new StackPanel { Spacing = 8, Children = { _reference, open, _referenceLabel } };
    }
    private void SetReference(VisualModelTexture? texture, bool custom, string label)
    {
        Bitmap? replacement = null;
        if(texture != null)
        {
            using var png = new MemoryStream(Encode(texture.Pixels,texture.Width,texture.Height,false));
            replacement = new Bitmap(png);
        }
        var previous = _referenceBitmap;
        _reference.Source = _referenceBitmap = replacement; previous?.Dispose();
        ReferenceTexture = texture; CustomReference = custom; _referenceName = label;
        _referenceLabel.Text = texture == null ? "No game icon available for this dye" : label;
        UpdateCompareButton();
    }
    private void UpdateCompareButton() => _compare.IsEnabled = !Busy && Asset != null && Surface != null && ReferenceTexture != null;
    private async Task OpenCustomIcon()
    {
        var files = await _owner.StorageProvider.OpenFilePickerAsync(new() { Title = "Open custom icon", AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Game icons") { Patterns = ["*.bntx", "*.bntx.zs", "*.sbitemico", "*.sbitmeco"] }] });
        if(files.FirstOrDefault()?.TryGetLocalPath() is {} path) await LoadCustomIconAsync(path);
    }
    internal async Task LoadCustomIconAsync(string path)
    {
        if(Busy) return;
        Busy = true; LockCaptureControls(true);
        try
        {
            var roots = Asset?.ResourceRoots ?? [];
            var texture = await Task.Run(()=>IconReference.Read(path,roots));
            SetReference(texture,true,Path.GetFileName(path));
        }
        finally { Busy = false; LockCaptureControls(false); }
    }
    private void ConfigureIconDrop()
    {
        DragDrop.SetAllowDrop(this,true);
        AddHandler(DragDrop.DragOverEvent,(_,e)=>
        {
            e.DragEffects = !Busy && GetIconDropPath(e.DataTransfer)!=null ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true;
        },RoutingStrategies.Bubble);
        AddHandler(DragDrop.DropEvent,async (_,e)=>
        {
            string? path = GetIconDropPath(e.DataTransfer); e.Handled = true;
            e.DragEffects = !Busy && path!=null ? DragDropEffects.Copy : DragDropEffects.None;
            if(path!=null)await RunCommandAsync("Open custom icon",()=>LoadCustomIconAsync(path));
        },RoutingStrategies.Bubble);
    }
    internal static string? GetIconDropPath(IDataTransfer data)
    {
        var files = data.TryGetFiles()?.Take(2).ToArray();
        return files is { Length: 1 } && files[0] is IStorageFile && files[0].TryGetLocalPath() is {} path && IconReference.Supports(path) ? path : null;
    }
    internal async Task<IconComparisonWindow> CreateComparisonAsync()
    {
        if(Busy || ReferenceTexture is not {} reference || Asset == null || Surface == null) throw new InvalidOperationException("Load an actor and a reference icon first.");
        Busy = true; LockCaptureControls(true);
        try
        {
            var draft = await CapturePngAsync(CaptureSize);
            return new IconComparisonWindow(Encode(reference.Pixels,reference.Width,reference.Height,false),draft,CustomReference ? "Custom icon: "+_referenceName : _referenceName);
        }
        finally { Busy = false; LockCaptureControls(false); }
    }
    private async Task CompareIcons()
    {
        using var comparison = await CreateComparisonAsync();
        await comparison.ShowDialog(_owner);
    }
}
