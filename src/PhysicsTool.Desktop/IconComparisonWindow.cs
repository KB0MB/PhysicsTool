using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace PhysicsTool.Desktop;

internal sealed class IconComparisonWindow : Window, IDisposable
{
    private readonly Bitmap _reference, _draft;
    private bool _disposed;
    internal IconComparisonWindow(byte[] reference, byte[] draft, string label)
    {
        using var a = new MemoryStream(reference); using var b = new MemoryStream(draft);
        _reference = new Bitmap(a);
        try { _draft = new Bitmap(b); } catch { _reference.Dispose(); throw; }
        Title = "Compare icons"; Width = 860; Height = 520; MinWidth = 480; MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var shell = new DockPanel { Margin = new Thickness(16) };
        var close = new Button { Content = "Close", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,12,0,0) };
        close.Click += (_,_)=>Close(); DockPanel.SetDock(close,Dock.Bottom); shell.Children.Add(close);
        var pair = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 16 };
        pair.Children.Add(Panel(label,_reference));
        var right = Panel("Viewport draft",_draft); Grid.SetColumn(right,1); pair.Children.Add(right);
        shell.Children.Add(pair); Content = shell; Closed += (_,_)=>Dispose();
    }
    private static Control Panel(string label, Bitmap bitmap)
    {
        var panel = new DockPanel();
        var title = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0,0,0,10) };
        ToolTip.SetTip(title,label); DockPanel.SetDock(title,Dock.Top); panel.Children.Add(title);
        var square = new Grid { Width = 512, Height = 512 };
        square.Children.Add(new TransparencyBackground());
        square.Children.Add(new Image { Source = bitmap, Stretch = Stretch.Uniform });
        panel.Children.Add(new Viewbox { Stretch = Stretch.Uniform, Child = square });
        return panel;
    }
    public void Dispose() { if (_disposed) return; _disposed = true; _reference.Dispose(); _draft.Dispose(); }
    private sealed class TransparencyBackground : Control
    {
        public override void Render(DrawingContext context)
        {
            context.FillRectangle(Brushes.DimGray,new Rect(Bounds.Size));
            for(int y=0;y<Bounds.Height;y+=16) for(int x=0;x<Bounds.Width;x+=16)
                if((x/16+y/16)%2==0) context.FillRectangle(Brushes.Gray,new Rect(x,y,Math.Min(16,Bounds.Width-x),Math.Min(16,Bounds.Height-y)));
        }
    }
}
