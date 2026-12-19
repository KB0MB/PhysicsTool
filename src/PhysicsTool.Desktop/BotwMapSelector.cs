using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using HKCLTool;
using PhysicsTool.Core;
using System.Numerics;
using System.Runtime.InteropServices;
using Vector = Avalonia.Vector;

namespace PhysicsTool.Desktop;

internal sealed class BotwMapSelector : Control
{
    private sealed record Tile(int Level, WriteableBitmap Image);
    private readonly Dictionary<string,Tile> _tiles = new(), _detail = new();
    private const long IdleBudget = 256L * 1024 * 1024;
    private readonly Dictionary<(string,int),(Tile Tile,long Used)> _idle = new();
    private readonly HashSet<string> _warmed = [];
    private readonly Dictionary<string,Tile> _resident = new();
    private bool _preloadFull, _catalogReady;
    private static readonly IBrush PendingTile = new SolidColorBrush(Color.FromRgb(62,78,81));
    internal int FullTileCount => _resident.Count + _detail.Values.Count(t => t.Level==0);
    internal void PreloadFull(bool enabled)
    {
        if (_preloadFull==enabled) return;
        _preloadFull=enabled;
        if (enabled)
        {
            foreach (var key in _idle.Keys.Where(k=>k.Item2==0).ToArray())
                Park(key.Item1,TakeIdle(key)!);
        }
        else
        {
            foreach (var section in _resident.Keys.ToArray())
                Park(section,TakeIdle((section,0))!);
        }
        ViewChanged?.Invoke();
    }
    private long _idleBytes, _clock;
    private static long Bytes(Tile tile) => (long)tile.Image.PixelSize.Width * tile.Image.PixelSize.Height * 4;
    internal event Action? ViewChanged;
    private event Action? TilesChanged;
    private HashSet<string> _available=[];
    private HashSet<string>? _modSections;
    private bool _highlightMods;
    private static readonly IBrush UnchangedWash = new SolidColorBrush(Color.FromArgb(197, 74, 76, 78));
    private event Action? ShrineStyleChanged;
    internal void HighlightMods(bool value) { _highlightMods = value; InvalidateVisual(); _flash.InvalidateVisual(); ShrineStyleChanged?.Invoke(); }
    internal bool IsDimmed(string section) => _highlightMods && _modSections != null && !_modSections.Contains(section);
    internal sealed class MapCamera
    {
        internal double Zoom = 1;
        // World coordinates under the viewport center, independent of the control's size.
        internal Vector Center;
    }
    private readonly MapCamera _camera;
    // Wii U v208 pause map: 0x02EA6A4C indexes the four scales at 0x10469920.
    // Our fit view is the game's widest stop (0.045), rather than scale 1.0.
    private const double MaxZoom = 1.0 / .045;
    internal static int DetailLevel(double zoom) =>
        zoom >= MaxZoom ? 0 : zoom >= .28/.045 ? 1 : zoom >= .10/.045 ? 2 : 3;
    private Point _down,_last;
    private bool _dragging,_moved;
    private string? _hover;
    private BotwShrinePin[] _pins=[];
    private bool _hideShrines;
    private BotwShrinePin[] VisiblePins => _hideShrines ? [] : _pins;
    internal void HideShrines(bool hide)
    {
        _hideShrines=hide;
        _flash.IsVisible=!hide;
        if(hide)
        {
            _hoverPin=null;ToolTip.SetTip(this,null);
            if(Shrine is {} pin && !Select(pin.Position)){Shrine=null;SelectionChanged?.Invoke();}
        }
        InvalidateVisual();_flash.InvalidateVisual();
    }
    private WriteableBitmap? _shrineIcon;
    private WriteableBitmap? _shrineGlow,_shrineFlash,_orangeIcon,_orangeGlow;
    private readonly FlashOverlay _flash;
    internal BotwMapSelector(MapCamera? camera = null)
    {
        _camera = camera ?? new();
        SizeChanged += (_,_) => InvalidateMapView();
        PropertyChanged += (_,e) => { if(e.Property == IsVisibleProperty && IsVisible) InvalidateMapView(); };
        EffectiveViewportChanged += (_,_) => ViewChanged?.Invoke();
        _flash=new FlashOverlay(this){IsHitTestVisible=false};
        LogicalChildren.Add(_flash);
        VisualChildren.Add(_flash);
    }
    private void InvalidateMapView()
    {
        InvalidateVisual();
        _flash.InvalidateVisual();
        ViewChanged?.Invoke();
    }

    internal sealed class CameraMap : Control
    {
        private readonly PhysicsViewport _view;
        private readonly Func<BotwMapSelector?> _source;
        private static readonly Geometry Arrow = Geometry.Parse("M 0,-10 L 7,8 L 0,4 L -7,8 Z");
        private static readonly IBrush Gold = new SolidColorBrush(Color.FromRgb(255,222,99));
        private static readonly IBrush Back = new SolidColorBrush(Color.FromRgb(32,46,46));
        private static readonly Pen Rim = new(new SolidColorBrush(Color.FromRgb(195,186,148)),2);
        private static readonly Pen Ink = new(Brushes.Black,1.6);
        private static readonly FormattedText North = new("N", System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, Typeface.Default, 12, Brushes.White);

        internal CameraMap(PhysicsViewport view, Func<BotwMapSelector?> source, params BotwMapSelector[] layers)
        {
            _view=view; _source=source; Name="SceneMinimap";
            Width=Height=156; Margin=new Thickness(12);
            HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Right;
            VerticalAlignment=Avalonia.Layout.VerticalAlignment.Bottom;
            IsHitTestVisible=false; Focusable=false;
            AttachedToVisualTree+=(_,_)=>{
                view.CameraChanged+=InvalidateVisual;
                foreach(var layer in layers) layer.TilesChanged+=InvalidateVisual;
            };
            DetachedFromVisualTree+=(_,_)=>{
                view.CameraChanged-=InvalidateVisual;
                foreach(var layer in layers) layer.TilesChanged-=InvalidateVisual;
            };
        }
        public override void Render(DrawingContext ctx)
        {
            if (_source() is not {} atlas) return;
            var camera=_view.FlyPosition;
            var center=new Rect(Bounds.Size).Center;
            double radius=Math.Min(center.X,center.Y)-3;
            if(radius<4) return;
            var disc=new Rect(center.X-radius,center.Y-radius,2*radius,2*radius);
            // Each atlas cell spans 1000 world units; keep a 300-unit radius around the camera.
            double k=radius/300;
            var world=new Rect(center.X-(5000+camera.X)*k,center.Y-(4000+camera.Z)*k,10000*k,8000*k);
            using(ctx.PushGeometryClip(new EllipseGeometry(disc)))
            {
                ctx.FillRectangle(Back,disc);
                foreach(string section in BotwMapSources.Sections)
                {
                    var rect=atlas.TileRect(section,world);
                    if(!rect.Intersects(disc)) continue;
                    var tile=atlas._detail.GetValueOrDefault(section) ?? atlas._resident.GetValueOrDefault(section) ?? atlas._tiles.GetValueOrDefault(section);
                    if(tile!=null) ctx.DrawImage(tile.Image,new Rect(tile.Image.Size),rect);
                }
            }
            ctx.DrawEllipse(null,Rim,center,radius,radius);
            ctx.DrawEllipse(Back,null,new Point(center.X,disc.Y+9),9,9);
            ctx.DrawText(North,new Point(center.X-North.Width/2,disc.Y+9-North.Height/2));
            var look=-_view.ViewDirection;
            using(ctx.PushTransform(Matrix.CreateRotation(Math.Atan2(look.X,-look.Z))*Matrix.CreateTranslation(center.X,center.Y)))
                ctx.DrawGeometry(Gold,Ink,Arrow);
        }
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        _flash.Arrange(new Rect(finalSize));
        return finalSize;
    }
    private sealed class FlashOverlay(BotwMapSelector map) : Control
    {
        private bool _pending;
        public override void Render(DrawingContext context)
        {
            if(!IsEffectivelyVisible || map.VisiblePins.Length==0 || map._shrineFlash==null)return;
            bool anyBlue=false;
            using(context.PushOpacity(FlashOpacity()))
            using(context.PushClip(new Rect(Bounds.Size)))
                foreach(var pin in map.VisiblePins)
                {
                    if(map.IsDimmed(pin.Dungeon))continue;
                    anyBlue=true;
                    var dst=ArtworkRect(map.ScreenAt(pin.Position),map.PinRadius);
                    if(dst.Intersects(new Rect(Bounds.Size)))context.DrawImage(map._shrineFlash,new Rect(map._shrineFlash.Size),dst);
                }
            if(anyBlue && !_pending && TopLevel.GetTopLevel(this) is {} top)
            {
                _pending=true;
                top.RequestAnimationFrame(_=>{_pending=false;if(IsEffectivelyVisible)InvalidateVisual();});
            }
        }
    }
    private static double FlashOpacity()
    {
        double frame=System.Diagnostics.Stopwatch.GetTimestamp()/(double)System.Diagnostics.Stopwatch.Frequency*30%30;
        double t=Math.Abs(frame-15)/15;
        // PaMapIconDungeon_00_Loop: zero-slope Hermite alpha keys (0,32), (15,0), (30,32).
        return 32/255d*t*t*(3-2*t);
    }
    private static Rect ArtworkRect(Point p,double radius)
    {
        double r=radius*1.5;
        return new Rect(p.X-r,p.Y-r,2*r,2*r);
    }
    private static readonly IBrush PinBackground = new SolidColorBrush(Color.FromRgb(13,42,61));
    private static readonly Pen PinBorder = new(Brushes.DeepSkyBlue,1.25);
    private static readonly Pen OrangeBorder = new(Brushes.DarkOrange,1.25);
    private static readonly Pen ActivePinBorder = new(Brushes.White,2);
    private static readonly Geometry PinDiamond = Geometry.Parse("M 0,-1 L 1,0 0,1 -1,0 Z");
    private BotwShrinePin? _hoverPin;
    internal BotwShrinePin? Shrine { get; private set; }
    internal void SetShrines(BotwShrinePin[] pins)
    {
        _pins=pins;
        Shrine=Shrine is {} previous ? pins.FirstOrDefault(p=>p.Dungeon==previous.Dungeon) : null;
        _hoverPin=null;ToolTip.SetTip(this,null);
        InvalidateVisual();_flash.InvalidateVisual();SelectionChanged?.Invoke();
    }
    internal void SetShrineIcon(BotwShrineMap.Artwork? art)
    {
        static WriteableBitmap Tint(VisualModelTexture texture,byte red,byte green,byte blue)
        {
            var pixels=(byte[])texture.Pixels.Clone();
            for(int i=0;i<pixels.Length;i+=4){pixels[i]=red;pixels[i+1]=green;pixels[i+2]=blue;}
            return CreateTile(new VisualModelTexture{Name=texture.Name,Width=texture.Width,Height=texture.Height,Pixels=pixels});
        }
        _shrineIcon?.Dispose();_shrineGlow?.Dispose();_shrineFlash?.Dispose();
        _orangeIcon?.Dispose();_orangeGlow?.Dispose();
        // PaMapIconDungeon_00_Color uses the same artwork with different material colors.
        _orangeIcon=art==null?null:Tint(art.Symbol,255,150,0);
        _orangeGlow=art?.Glow is {} warm?Tint(warm,255,80,0):null;
        _shrineIcon=art==null?null:Tint(art.Symbol,0,150,255);
        _shrineGlow=art?.Glow is {} glow?Tint(glow,0,72,255):null;
        _shrineFlash=art==null?null:Tint(art.Symbol,255,255,255);
        InvalidateVisual();_flash.InvalidateVisual();ShrineStyleChanged?.Invoke();
    }
    internal string? Section {get;private set;}
    internal Vector2? Spawn {get;private set;}
    internal event Action? SelectionChanged;
    internal event Action? OpenRequested;
    internal int TileCount=>_tiles.Count;
    internal int TilePixels(string section) => (_detail.GetValueOrDefault(section) ?? _tiles.GetValueOrDefault(section))?.Image.PixelSize.Width ?? 0;
    private double MapScale => Math.Min(Bounds.Width / 10000, Bounds.Height / 8000) * _camera.Zoom;
    private Rect MapRect
    {
        get
        {
            double scale = MapScale;
            var size = new Size(10000 * scale, 8000 * scale);
            return new Rect(new Point((Bounds.Width-size.Width)/2,(Bounds.Height-size.Height)/2) - _camera.Center * scale, size);
        }
    }
    internal void SetSections(IEnumerable<string> available, bool clearMap = true, HashSet<string>? modSections = null)
    {
        if (clearMap) ClearTiles();
        _available=available.ToHashSet(); _modSections=modSections; _catalogReady=true;
        if(Section!=null && !_available.Contains(Section)){Section=null;Spawn=null;}
        InvalidateVisual();_flash.InvalidateVisual();ShrineStyleChanged?.Invoke();SelectionChanged?.Invoke();
    }
    internal void RemoveOverview(string section)
    {
        if (_tiles.Remove(section,out var old)) { old.Image.Dispose(); InvalidateVisual(); }
    }
    internal void ClearTiles(bool keepOverview=false)
    {
        if (!keepOverview)
        {
            foreach (var tile in _tiles.Values) tile.Image.Dispose();
            _tiles.Clear();
        }
        foreach (var tile in _detail.Values) tile.Image.Dispose();
        foreach (var entry in _idle.Values) entry.Tile.Image.Dispose();
        foreach (var tile in _resident.Values) tile.Image.Dispose();
        _resident.Clear(); _catalogReady=false;
        _idle.Clear(); _warmed.Clear(); _idleBytes = _clock = 0;
        _detail.Clear();
        InvalidateVisual();
    }
    internal void SetTile(string section, int level, WriteableBitmap image, bool overview)
    {
        var tiles = overview ? _tiles : _detail;
        if (tiles.Remove(section,out var old))
        {
            if (overview) old.Image.Dispose();
            else Park(section,old);
        }
        tiles[section] = new(level,image);
        if (!overview && level==2) _warmed.Add(section);
        TilesChanged?.Invoke();
        InvalidateVisual();
    }
    internal void CacheDetail(string section, int level, WriteableBitmap image)
    {
        if (level==2) _warmed.Add(section);
        Park(section,new(level,image));
    }
    private void Park(string section,Tile tile)
    {
        var key=(section,tile.Level);
        if (TakeIdle(key) is {} old) old.Image.Dispose();
        if (tile.Level==0 && _preloadFull) { _resident.Add(section,tile); return; }
        _idle.Add(key,(tile,++_clock));
        _idleBytes+=Bytes(tile);
        while (_idleBytes>IdleBudget)
            TakeIdle(_idle.MinBy(kv=>kv.Value.Used).Key)!.Image.Dispose();
    }
    private Tile? TakeIdle((string,int) key)
    {
        if (key.Item2==0 && _resident.Remove(key.Item1,out var full)) return full;
        if (!_idle.Remove(key,out var entry)) return null;
        _idleBytes-=Bytes(entry.Tile);
        return entry.Tile;
    }
    internal (string Section,int Level)? NextWarm(HashSet<(string,int)> missing)
    {
        if (IsEffectivelyVisible && Bounds.Width>0)
        {
            foreach (var section in _tiles.Keys)
                if (!_warmed.Contains(section) && !missing.Contains((section,2))) return (section,2);
            if (_preloadFull)
                foreach (var section in _tiles.Keys)
                    if (!_resident.ContainsKey(section) && _detail.GetValueOrDefault(section)?.Level!=0 && !missing.Contains((section,0)))
                        return (section,0);
        }
        return null;
    }
    private Rect TileRect(string section, Rect map) => new(map.X+(section[0]-'A')*map.Width/10,
        map.Y+(section[2]-'1')*map.Height/8,map.Width/10,map.Height/8);

    internal (string Section,int Level)? NextDetail(HashSet<(string,int)> missing)
    {
        var map = MapRect;
        var viewport = new Rect(Bounds.Size);
        int target = DetailLevel(_camera.Zoom);
        var visible = IsEffectivelyVisible && target < 3 && map.Width > 0
            ? _tiles.Keys.Where(s => TileRect(s,map).Intersects(viewport))
                .OrderBy(s => ((Vector)(TileRect(s,map).Center - viewport.Center)).Length).ToArray() : [];
        bool changed = false;
        var fullResolution = (_preloadFull ? visible : visible.Take(6)).ToHashSet();
        foreach (var section in _detail.Keys.Where(s => _detail[s].Level < target || !visible.Contains(s) ||
            _detail[s].Level==0 && !fullResolution.Contains(s)).ToArray())
        {
            _detail.Remove(section,out var tile); Park(section,tile!); changed = true;
        }
        foreach (var section in visible)
        {
            var current = _detail.GetValueOrDefault(section) ?? _tiles[section];
            for (int level=fullResolution.Contains(section)?target:Math.Max(target,1);level<current.Level;level++)
            {
                if (TakeIdle((section,level)) is not {} cached) continue;
                if (_detail.Remove(section,out var old)) Park(section,old);
                _detail[section]=cached;
                changed=true;
                break;
            }
        }
        if (changed) InvalidateVisual();
        // Refine all visible tiles one tier at a time; bound the largest tier on wide displays.
        for (int level=2; level>=target; level--)
        for (int i=0; i<visible.Length; i++)
        {
            var section=visible[i];
            var current=_detail.GetValueOrDefault(section) ?? _tiles[section];
            if (level==0 && !fullResolution.Contains(section)) continue;
            if (level < current.Level && !missing.Contains((section,level)))
                return (section,level);
        }
        return null;
    }
    internal static WriteableBitmap CreateTile(VisualModelTexture texture)
    {
        var image=new WriteableBitmap(new(texture.Width,texture.Height),new(96,96),PixelFormat.Rgba8888,AlphaFormat.Unpremul);
        try
        {
            using(var buffer=image.Lock())
            {
                if (buffer.RowBytes == texture.Width*4) Marshal.Copy(texture.Pixels,0,buffer.Address,texture.Pixels.Length);
                else for(int y=0;y<texture.Height;y++)Marshal.Copy(texture.Pixels,y*texture.Width*4,buffer.Address+y*buffer.RowBytes,texture.Width*4);
            }
            return image;
        }
        catch { image.Dispose(); throw; }
    }
    internal bool Select(Vector2 world)
    {
        var section=BotwMapSources.SectionAt(world.X,world.Y);if(section==null || !_available.Contains(section))return false;
        Shrine=null;Section=section;Spawn=world;SelectionChanged?.Invoke();InvalidateVisual();
        return true;
    }
    internal Vector2 WorldAt(Point point)
    {var rect=MapRect;return new((float)((point.X-rect.X)/rect.Width*10000-5000),(float)((point.Y-rect.Y)/rect.Height*8000-4000));}
    internal Point ScreenAt(Vector2 world)
    {var rect=MapRect;return new(rect.X+(world.X+5000)/10000*rect.Width,rect.Y+(world.Y+4000)/8000*rect.Height);}
    private double PinRadius => Math.Clamp(MapRect.Width/100,8,14);
    private BotwShrinePin? PinAt(Point point)
    {
        double best=PinRadius+2;BotwShrinePin? hit=null;
        foreach(var pin in VisiblePins)
        {
            var d=ScreenAt(pin.Position)-point;var distance=Math.Sqrt(d.X*d.X+d.Y*d.Y);
            if(distance<=best){best=distance;hit=pin;}
        }
        return hit;
    }
    private bool SelectAt(Point point)
    {
        if(PinAt(point) is not {} pin) return Select(WorldAt(point));
        Section=null;Spawn=null;Shrine=pin;SelectionChanged?.Invoke();InvalidateVisual();return true;
    }
    public override void Render(DrawingContext context)
    {
        base.Render(context);context.FillRectangle(new SolidColorBrush(Color.Parse("#182326")),new Rect(Bounds.Size));
        using var clip=context.PushClip(new Rect(Bounds.Size));var map=MapRect;
        foreach(string section in BotwMapSources.Sections)
        {
            var rect=TileRect(section,map);
            if(!rect.Intersects(new Rect(Bounds.Size)))continue;
            if((_detail.GetValueOrDefault(section) ?? _tiles.GetValueOrDefault(section)) is {} tile)
                context.DrawImage(tile.Image,new Rect(tile.Image.Size),rect);
            else context.FillRectangle(PendingTile,rect);
            if (_catalogReady && IsDimmed(section)) context.FillRectangle(UnchangedWash,rect);
            if(_catalogReady && !_available.Contains(section))context.FillRectangle(new SolidColorBrush(Color.FromArgb(170,0,0,0)),rect);
            if(section==Section || section==_hover)context.FillRectangle(new SolidColorBrush(Color.FromArgb(45,100,200,255)),rect);
            context.DrawRectangle(null,new Pen(section==Section?Brushes.DeepSkyBlue:new SolidColorBrush(Color.FromArgb(100,170,210,220)),section==Section?2:1),rect);
            var text=new FormattedText(section,System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,Typeface.Default,12,Brushes.White);
            context.FillRectangle(new SolidColorBrush(Color.FromArgb(150,0,0,0)),new Rect(rect.X+3,rect.Y+3,32,19));context.DrawText(text,new Point(rect.X+6,rect.Y+4));
        }
        double radius=PinRadius;
        foreach(var pin in VisiblePins)
        {
            var p=ScreenAt(pin.Position);
            var rect=new Rect(p.X-radius,p.Y-radius,2*radius,2*radius);
            if(!rect.Intersects(new Rect(Bounds.Size))) continue;
            DrawShrine(context,p,radius,pin.Dungeon,pin==Shrine||pin==_hoverPin);
        }
        if(Spawn is {} spawn){var p=ScreenAt(spawn);context.DrawEllipse(Brushes.White,new Pen(Brushes.Black,2),p,5,5);context.DrawLine(new Pen(Brushes.DeepSkyBlue,2),p-new Vector(12,0),p+new Vector(12,0));context.DrawLine(new Pen(Brushes.DeepSkyBlue,2),p-new Vector(0,12),p+new Vector(0,12));}
    }
    private void DrawShrine(DrawingContext context,Point p,double radius,string dungeon,bool active)
    {
            var rect=new Rect(p.X-radius,p.Y-radius,2*radius,2*radius);
            using(context.PushTransform(Matrix.CreateScale(radius,radius)*Matrix.CreateTranslation(p.X,p.Y)))
                context.DrawGeometry(PinBackground,null,PinDiamond);
            var dst=ArtworkRect(p,radius);
            bool orange=IsDimmed(dungeon);
            var glow=orange?_orangeGlow:_shrineGlow;
            var icon=orange?_orangeIcon:_shrineIcon;
            if(glow!=null)
                using(context.PushOpacity(.45))context.DrawImage(glow,new Rect(glow.Size),dst);
            if(icon!=null)context.DrawImage(icon,new Rect(icon.Size),dst);
            if(icon!=null && !active)return;
            var border=active?ActivePinBorder:orange?OrangeBorder:PinBorder;
            var top=new Point(p.X,rect.Y);var right=new Point(rect.Right,p.Y);
            var bottom=new Point(p.X,rect.Bottom);var left=new Point(rect.X,p.Y);
            context.DrawLine(border,top,right);context.DrawLine(border,right,bottom);
            context.DrawLine(border,bottom,left);context.DrawLine(border,left,top);
            if(icon==null)context.DrawEllipse(orange?Brushes.DarkOrange:Brushes.DeepSkyBlue,null,p,radius*.35,radius*.35);
    }
    internal sealed class ShrineBadge(BotwMapSelector map,string dungeon) : Control
    {
        private bool _pending;
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        { base.OnAttachedToVisualTree(e);map.ShrineStyleChanged+=InvalidateVisual; }
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        { map.ShrineStyleChanged-=InvalidateVisual;base.OnDetachedFromVisualTree(e); }
        public override void Render(DrawingContext context)
        {
            var center=new Point(Bounds.Width/2,Bounds.Height/2);
            double radius=Math.Min(Bounds.Width,Bounds.Height)/3;
            map.DrawShrine(context,center,radius,dungeon,false);
            if(map.IsDimmed(dungeon) || map._shrineFlash is not {} flash)return;
            using(context.PushOpacity(FlashOpacity()))context.DrawImage(flash,new Rect(flash.Size),ArtworkRect(center,radius));
            if(!_pending && TopLevel.GetTopLevel(this) is {} top)
            {
                _pending=true;
                top.RequestAnimationFrame(_=>{_pending=false;if(IsEffectivelyVisible)InvalidateVisual();});
            }
        }
    }
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);if(!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)return;
        _down=_last=e.GetPosition(this);_dragging=true;_moved=false;e.Pointer.Capture(this);e.Handled=true;
        if(e.ClickCount==2)
        {
            _dragging=false;e.Pointer.Capture(null);
            if(SelectAt(_down))OpenRequested?.Invoke();
        }
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);var point=e.GetPosition(this);
        if(_dragging){if(Math.Abs(point.X-_down.X)+Math.Abs(point.Y-_down.Y)>4)_moved=true;if(_moved && MapScale>0){_camera.Center-=(point-_last)/MapScale; InvalidateMapView();}_last=point;}
        var pin=_dragging?null:PinAt(point);
        if(pin!=_hoverPin){_hoverPin=pin;ToolTip.SetTip(this,pin?.Label);}
        var world=WorldAt(point);_hover=BotwMapSources.SectionAt(world.X,world.Y);InvalidateVisual();
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);if(!_dragging)return;if(!_moved)SelectAt(e.GetPosition(this));_dragging=false;e.Pointer.Capture(null);e.Handled=true;
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e){_dragging=false;base.OnPointerCaptureLost(e);}
    protected override void OnPointerExited(PointerEventArgs e){_hover=null;_hoverPin=null;ToolTip.SetTip(this,null);InvalidateVisual();base.OnPointerExited(e);}
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if(MapScale<=0)return;
        var point=e.GetPosition(this);
        var offset=point-new Rect(Bounds.Size).Center;
        double oldScale=MapScale;
        _camera.Zoom=Math.Clamp(_camera.Zoom*Math.Pow(1.2,e.Delta.Y),1,MaxZoom);
        _camera.Center+=offset/oldScale-offset/MapScale;
        InvalidateMapView();e.Handled=true;
    }
}
