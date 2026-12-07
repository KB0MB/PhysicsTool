using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using PhysicsTool.Core;
using System.Numerics;

namespace PhysicsTool.Desktop;

internal sealed class BotwMapOverlay : Control
{
    private readonly PhysicsViewport _view;
    private readonly BotwMapVisibility _options;
    internal BotwMapAssets? Assets { get; set; }
    internal BotwMapOverlay(PhysicsViewport view, BotwMapVisibility options)
    {
        _view=view; _options=options; IsHitTestVisible=false; ClipToBounds=true;
        view.CameraChanged += InvalidateVisual;
    }
    public override void Render(DrawingContext context)
    {
        if(Assets is not {} assets)return;
        var pen=new Pen(Brushes.LightSkyBlue,1);
        if(_options.Links)
        {
            var actors=assets.Document.Actors.GroupBy(a=>a.Hash).ToDictionary(g=>g.Key,g=>g.First());
            foreach(var link in assets.Document.Links)
                if(actors.TryGetValue(link.Source,out var a)&&actors.TryGetValue(link.Target,out var b))
                {
                    var x=_view.Project(a.Transform.Position); var y=_view.Project(b.Transform.Position);
                    if(x.X!=-100000 && y.X!=-100000)context.DrawLine(pen,x,y);
                }
        }
    }
}
