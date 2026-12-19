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
    internal sealed record Wire(Vector3[] Vertices, (int A,int B)[] Edges, bool ActorOwned=false)
    {
        internal static Wire From(HKCLTool.BotwCollisionMesh mesh)
        {
            var edges = new HashSet<(int,int)>();
            for (int i=0;i<mesh.Indices.Count;i+=3)
                for (int j=0;j<3;j++)
                {
                    int a=mesh.Indices[i+j], b=mesh.Indices[i+(j+1)%3];
                    if (a!=b) edges.Add(a<b ? (a,b) : (b,a));
                }
            return new(mesh.Vertices.ToArray(), edges.ToArray());
        }
    }
    internal Wire[] Collision { get; set; } = [];
    internal Matrix4x4 ActorDelta { get; set; } = Matrix4x4.Identity;
    private static readonly Pen CollisionPen = new(Brushes.Cyan, 1.5);
    private static readonly Pen ActorPen = new(Brushes.LimeGreen, 1.7);
    internal BotwMapOverlay(PhysicsViewport view, BotwMapVisibility options)
    {
        _view=view; _options=options; IsHitTestVisible=false; ClipToBounds=true;
        view.CameraChanged += InvalidateVisual;
    }
    public override void Render(DrawingContext context)
    {
        if(Assets is not {} assets)return;
        foreach (var wire in Collision)
        {
            var points = Array.ConvertAll(wire.Vertices, v=>_view.Project(wire.ActorOwned && ActorDelta!=Matrix4x4.Identity ? Vector3.Transform(v,ActorDelta) : v));
            foreach (var (a,b) in wire.Edges)
                if (points[a].X != -100000 && points[b].X != -100000)
                    context.DrawLine(wire.ActorOwned ? ActorPen : CollisionPen, points[a], points[b]);
        }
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
