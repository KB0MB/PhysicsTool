using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Avalonia.Interactivity;

using PhysicsTool.Desktop;
using PhysicsTool.Core;
using System.Numerics;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using SkiaSharp;
using HKCLTool;

internal sealed class BotwMapGpuChecks : Application
{
    internal static string Root = "", Section = "D-5", Output = "";
    internal static int Result = 1;
    private static async Task CheckMarker(Window window)
    {
        var viewport = new PhysicsViewport { FlyNavigation = true, ShowGrid = false };
        var surface = new PhysicsTool.Desktop.Rendering.ModelGlControl(viewport) { FieldEnvironment = true, ShowSky = false };
        var model = new VisualModelData();
        BotwMapMarker.Add(model,new(0,1,"Area","Static",0,new(Vector3.Zero,Vector3.Zero,new Vector3(10))));
        model.Meshes[0].Texture = PhysicsTool.Desktop.Rendering.ModelTextures.ActorMarker;
        viewport.SetModel(model);
        window.Content = surface;
        foreach (bool lite in new[] { true, false })
        {
            surface.PerformanceMode = lite;
            foreach (bool inside in new[] { false, true })
            {
                Vector3 eye = inside ? Vector3.Zero : new(0,0,45);
                Vector3 target = inside ? new(1, .15f, -1) : Vector3.Zero;
                surface.FixedCamera = Matrix4x4.CreateLookAt(eye,target,Vector3.UnitY) *
                    Matrix4x4.CreatePerspectiveFieldOfView(1,1.6f,.1f,100);
                async Task<byte[]> Frame(bool hidden)
                {
                    viewport.SetMeshVisible(0,!hidden);
                    await surface.WaitForMapUpdateAsync(default);
                    var done = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
                    void Capture(byte[] pixels,int w,int h) => done.TrySetResult(pixels);
                    surface.FrameCaptured += Capture;
                    try { surface.CaptureNextFrame = true; surface.RequestNextFrameRendering(); return await done.Task.WaitAsync(TimeSpan.FromSeconds(10)); }
                    finally { surface.FrameCaptured -= Capture; }
                }
                var clear = await Frame(true);
                var visible = await Frame(false);
                int count = 0;
                for (int i=0;i<clear.Length;i+=4)
                    if (Math.Abs(clear[i]-visible[i])+Math.Abs(clear[i+1]-visible[i+1])+Math.Abs(clear[i+2]-visible[i+2]) > 12) count++;
                Console.WriteLine($"Marker lite={lite} inside={inside}: {count} changed pixels");
                if (inside ? count < 100 || count > clear.Length/4*.03 : count < clear.Length/4*.035)
                    throw new Exception("Unexpected marker face/edge coverage");
            }
        }
    }
    public override void Initialize() { Styles.Add(new FluentTheme()); RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark; }
    public override void OnFrameworkInitializationCompleted()
    {
        var lifetime = (IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!;
        var window = new Window { Width = 1440, Height = 900, Title = "BotW section checks", ShowInTaskbar = false };
        string? overlay = Environment.GetEnvironmentVariable("PHYSICSTOOL_MAP_TEST_OVERLAY");
        var view = new BotwMapView(window, initialRoot: Root, initialOverlay: overlay);
        if (!string.IsNullOrEmpty(overlay)) window.WindowState = WindowState.Maximized;
        window.Content = view; lifetime.MainWindow = window;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(4) }; bool finished = false; int stage = -1, warmedVariants = 0; byte[]? first = null, skyFrame = null;
        bool lifecycle = Environment.GetEnvironmentVariable("PHYSICSTOOL_MAP_LIFECYCLE") == "1";
        var entryTime = Stopwatch.StartNew();
        long initialRam = Environment.WorkingSet;
        bool forestLite = Section == "F-2" && Environment.GetEnvironmentVariable("PHYSICSTOOL_LITE_CHECK") == "1";
        bool cliffLite = Section == "E-2" && Environment.GetEnvironmentVariable("PHYSICSTOOL_LITE_CHECK") == "1";
        view.ModelSurface!.PerformanceMode = forestLite || cliffLite || lifecycle;
        var hidden = new HashSet<int>(); byte[]? emissionFrame = null;
        bool blendChecks = Environment.GetEnvironmentVariable("PHYSICSTOOL_BLEND_CHECK") == "1";
        bool emissionChecks = Environment.GetEnvironmentVariable("PHYSICSTOOL_EMISSION_CHECK") == "1";
        bool shrineChecks = BotwMapSources.IsIndoor(Section);
        bool plateauChecks = Section == "D-6";
        Vector3 emissionCenter = default;
        timer.Tick += (_, _) => Finish("Map viewport timed out"); timer.Start();
        view.ModelSurface!.RenderFailed += Finish;
        window.Opened += async (_, _) =>
        {
            try
            {
                while (view.Busy) await Task.Delay(20);
                var pickerTime = entryTime.ElapsedMilliseconds;
                var selector = view.GetVisualDescendants().OfType<BotwMapSelector>().Single();
                if (!selector.Select(Vector2.Zero)) throw new Exception("Section picker unavailable while atlas loads");
                while (!view.AtlasReady.IsCompleted)
                {
                    if (selector.TileCount is not (0 or 80)) throw new Exception("Partially published world map");
                    await Task.Delay(1);
                }
                await view.AtlasReady;
                Console.WriteLine($"Picker ready {pickerTime} ms; atlas finished {entryTime.ElapsedMilliseconds} ms");
                await Task.Delay(80);
                using (var frame = new RenderTargetBitmap(new PixelSize(1440,900))) { frame.Render(window); frame.Save(Path.Combine(Output,"sections.png")); }
                if(selector.TileCount!=80)throw new Exception("Missing vanilla map tiles");
                var midpoint=BotwMapSources.Center(Section);var spawn=new Vector2(midpoint.X+123,midpoint.Z-87);selector.Select(spawn);
                if (!shrineChecks && (selector.Section!=Section || Vector2.Distance(selector.WorldAt(selector.ScreenAt(spawn)),spawn)>.01f))throw new Exception("Map click coordinates changed");
                if (shrineChecks)
                {
                    var tabs = view.GetVisualDescendants().OfType<TabControl>().Single();
                    tabs.SelectedIndex = 1;
                    await Task.Delay(80);
                    var list = view.GetVisualDescendants().OfType<ListBox>().Single(l => l.Items.OfType<BotwShrineMap.Entry>().Any());
                    list.SelectedItem = list.Items.OfType<BotwShrineMap.Entry>().Single(e => e.Dungeon == Section);
                    using var frame = new RenderTargetBitmap(new PixelSize(1440,900)); frame.Render(window); frame.Save(Path.Combine(Output,"shrines.png"));
                }
                var open = view.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, shrineChecks ? "Open shrine" : "Open section"));
                var cancel = view.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Cancel"));
                if (!open.IsVisible || open.Parent != cancel.Parent) throw new Exception("Section actions must share the footer slot");
                var openPosition = open.TranslatePoint(default, window);
                var watch = Stopwatch.StartNew();
                var opening = view.LoadSectionAsync(Section,selector.Spawn);
                if (open.IsVisible || !cancel.IsVisible) throw new Exception("Cancel did not replace Open section during loading");
                await Task.Delay(80);
                if (openPosition != cancel.TranslatePoint(default, window)) throw new Exception("Open section and Cancel moved between footer positions");
                await opening;
                if (open.IsVisible || cancel.IsVisible) throw new Exception("Section actions remained visible over the editor");
                if (view.Assets == null) throw new Exception("No map loaded");
                if(!shrineChecks && (Math.Abs(view.Viewport.FlyPosition.X-spawn.X)>.01f || Math.Abs(view.Viewport.FlyPosition.Z-spawn.Y)>.01f))throw new Exception("Map spawn ignored");
                if (shrineChecks && view.ModelSurface.ShowSky) throw new Exception("Outdoor sky rendered inside shrine");
                if (shrineChecks)
                {
                    var light = view.ModelSurface.LightingEnvironment;
                    if (light?.RoomBounce is not {} bounce || bounce.LengthSquared() <= 0 ||
                        light.Sky.LengthSquared() <= 0 || light.Ground.LengthSquared() <= 0)
                        throw new Exception("Indoor preview lost its indirect lighting");
                    foreach (var monk in view.Assets.Document.Actors.Where(a => a.Name.StartsWith("Npc_DungeonPriest", StringComparison.Ordinal)))
                        if (!view.Assets.HasModel(monk)) throw new Exception("Shrine priest rendered as an editor marker: " + monk.Name);
                }
                Console.WriteLine($"UI section load: {watch.Elapsed.TotalSeconds:0.00}s");
                if (Section==BotwMapSources.FinalTrial)
                {
                    var gear = view.Assets.Document.Actors.Single(a => a.Hash == 0x1261df67);
                    var surfaces = view.Viewport.Model!.Meshes.Select((mesh, i) => (mesh, i))
                        .Where(p => ShrineSceneAssets.MeshActorIndex(p.mesh) == gear.Index).ToArray();
                    if (!surfaces.Any(p => BotwMapVisibility.IsMapModel(p.mesh) && view.Viewport.HiddenMeshes.Contains(p.i)) ||
                        !surfaces.Any(p => !BotwMapVisibility.IsMapModel(p.mesh) && !view.Viewport.HiddenMeshes.Contains(p.i)) ||
                        surfaces.Any(p => BotwMapVisibility.IsMapModel(p.mesh) && !view.Viewport.HiddenMeshes.Contains(p.i)))
                        throw new Exception("Final Trial gear did not separate its map and physical geometry");
                    foreach(var (name,eye) in new[]{("altar",new Vector3(0,3.7f,-85)),("hall",new Vector3(0,13,35)),("gear",new Vector3(-9,19,26))})
                    {
                        view.Viewport.StartFlyAt(eye);
                        if(name=="gear")view.Viewport.Orbit(-1.2f,.09f);
                        var done=new TaskCompletionSource<(byte[],int,int)>(TaskCreationOptions.RunContinuationsAsynchronously);
                        void Frame(byte[] p,int w,int h)=>done.TrySetResult((p,w,h));
                        view.ModelSurface.FrameCaptured+=Frame;
                        try
                        {
                            Request();var (pixels,w,h)=await done.Task.WaitAsync(TimeSpan.FromSeconds(30));
                            using var bitmap=new SKBitmap(w,h,SKColorType.Rgba8888,SKAlphaType.Unpremul);
                            for(int y=0;y<h;y++)Marshal.Copy(pixels,y*w*4,bitmap.GetPixels()+(h-1-y)*bitmap.RowBytes,w*4);
                            using var image=SKImage.FromBitmap(bitmap);using var png=image.Encode(SKEncodedImageFormat.Png,100);
                            File.WriteAllBytes(Path.Combine(Output,name+".png"),png.ToArray());
                        }
                        finally{view.ModelSurface.FrameCaptured-=Frame;}
                    }
                    Result=0;Finish(null);return;
                }
                if (lifecycle)
                {
                    var assets = new WeakReference(view.Assets);
                    var model = new WeakReference(view.Viewport.Model);
                    long loadedRam = Environment.WorkingSet;
                    view.Unload();
                    window.Content = null;
                    await BotwMapView.ReclaimClosedSectionAsync();
                    Console.WriteLine($"Working set MiB: initial {initialRam >> 20}, loaded {loadedRam >> 20}, after Back {Environment.WorkingSet >> 20}; live managed {GC.GetTotalMemory(false) >> 20}");
                    if (assets.IsAlive || model.IsAlive) throw new Exception("Closed map still reachable");
                    await CheckMarker(window);
                    Result = 0; Finish(null); return;
                }
                if (Section=="I-7")
                {
                    var assets = view.Assets;
                    var model = view.Viewport.Model!;
                    var camera = view.Viewport.FlyPosition;
                    view.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content,"Sections")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await view.LoadSectionAsync(Section,selector.Spawn);
                    if (!ReferenceEquals(assets,view.Assets) || !ReferenceEquals(model,view.Viewport.Model) || camera != view.Viewport.FlyPosition)
                        throw new Exception("Reopening the section replaced the scene or moved the camera.");
                    var xy = new Vector2(3443,2054);
                    var mask=view.Viewport.HiddenMeshes.ToHashSet();
                    var h = new ShrineModelPicking(model).HighestSurface(xy,mask) ?? 230;
                    view.Viewport.StartFlyAt(new(xy.X,h+48,xy.Y+3)); view.Viewport.Orbit(0,1.50f);
                    foreach (var pass in new[]{"field","terrain-only"})
                    {
                        if (pass=="terrain-only")
                            for(int i=0;i<model.Meshes.Count;i++)
                                if(model.Meshes[i].Material.Field is not {Water:false})view.Viewport.HiddenMeshes.Add(i);
                        var done=new TaskCompletionSource<(byte[],int,int)>(TaskCreationOptions.RunContinuationsAsynchronously);
                        void Frame(byte[] p,int w,int h)=>done.TrySetResult((p,w,h));
                        view.ModelSurface.FrameCaptured+=Frame;
                        try {
                            Request();var (pixels,w,n)=await done.Task.WaitAsync(TimeSpan.FromSeconds(25));
                            using var bitmap=new SKBitmap(w,n,SKColorType.Rgba8888,SKAlphaType.Unpremul);
                            for(int y=0;y<n;y++)Marshal.Copy(pixels,y*w*4,bitmap.GetPixels()+(n-1-y)*bitmap.RowBytes,w*4);
                            using var image=SKImage.FromBitmap(bitmap);using var png=image.Encode(SKEncodedImageFormat.Png,100);
                            File.WriteAllBytes(Path.Combine(Output,pass+".png"),png.ToArray());
                        } finally { view.ModelSurface.FrameCaptured-=Frame; }
                    }
                    Console.WriteLine("PASS: I-7 section reuse and Hateno field isolation captures.");Result=0;Finish(null);return;
                }
                if (Section=="B-2")
                {
                    var meshes=view.Viewport.Model!.Meshes;
                    var picker=new ShrineModelPicking(view.Viewport.Model);
                    var height=picker.HighestSurface(spawn,view.Viewport.HiddenMeshes);
                    if(height==null || Math.Abs(view.Viewport.FlyPosition.Y-height.Value-2)>.01f)throw new Exception("Drop point did not land above the visible surface");
                    var target=view.Assets.Document.Actors.FirstOrDefault(a=>a.Name.Contains("FlightTr"))?.Transform.Position ?? new Vector3(-3792,280,-2316);
                    var eye=target+new Vector3(0,120,260);
                    view.Viewport.StartFlyAt(eye);view.Viewport.Orbit(0,MathF.Atan2(120,260));
                    var excluded=view.Viewport.HiddenMeshes.ToHashSet();
                    Console.WriteLine($"Camera ground: {picker.HighestSurface(new(eye.X,eye.Z),excluded)} eye: {eye}");
                    foreach(string pass in new[]{"full","no-water","terrain","cliffs","no-contact","above","below","far"})
                    {
                        if(pass is "above" or "below" or "far"){
                            var h=picker.HighestSurface(new(eye.X,eye.Z),excluded)??eye.Y;
                            var offset=pass=="far"?360:110;
                            view.Viewport.StartFlyAt(new(eye.X,h+(pass=="below"?-offset:offset),eye.Z));
                            view.Viewport.Orbit(0,pass=="below"?-1.1f:1.1f);
                        }
                        view.Viewport.HiddenMeshes.Clear();view.Viewport.HiddenMeshes.UnionWith(excluded);
                        for(int i=0;i<meshes.Count;i++)
                        {
                            var mat=meshes[i].Material;
                            if(pass=="no-water" && mat.Field is {Water:true} || pass=="terrain" && mat.Field is not {Water:false} ||
                                pass=="cliffs" && mat.Field!=null || pass=="no-contact" && mat.Botw is {TerrainRock:true})
                                view.Viewport.HiddenMeshes.Add(i);
                        }
                        var done=new TaskCompletionSource<(byte[],int,int)>(TaskCreationOptions.RunContinuationsAsynchronously);
                        void Frame(byte[] p,int w,int h)=>done.TrySetResult((p,w,h));
                        view.ModelSurface.FrameCaptured+=Frame;
                        try{
                            Request();var (pixels,w,h)=await done.Task.WaitAsync(TimeSpan.FromSeconds(25));
                            using var bmp=new SKBitmap(w,h,SKColorType.Rgba8888,SKAlphaType.Unpremul);
                            for(int y=0;y<h;y++)Marshal.Copy(pixels,y*w*4,bmp.GetPixels()+(h-1-y)*bmp.RowBytes,w*4);
                            using var image=SKImage.FromBitmap(bmp); using var png=image.Encode(SKEncodedImageFormat.Png,100);
                            File.WriteAllBytes(Path.Combine(Output,pass+".png"),png.ToArray());
                            if (pass is "above" or "far")
                            {
                                int snowy=0, samples=0;
                                for(int y=h/4;y<3*h/4;y+=4)for(int x=w/4;x<3*w/4;x+=4)
                                {
                                    int i=(y*w+x)*4; samples++;
                                    if(Math.Min(pixels[i],Math.Min(pixels[i+1],pixels[i+2]))>120)snowy++;
                                }
                                Console.WriteLine($"B-2 {pass}: {snowy*100.0/samples:F1}% bright terrain");
                                if(snowy<samples/4)throw new Exception("Flight Range snow disappeared at a distance");
                            }
                        }finally{view.ModelSurface.FrameCaptured-=Frame;}
                    }
                    Console.WriteLine($"B-2 checked drop Y {height+2}, flight range {target}");
                    Result=0;Finish(null);return;
                }
                if (Section=="G-2")
                {
                    var meshes=view.Viewport.Model!.Meshes;
                    if (!meshes.Any(m=>m.Name.Contains("Mt_Rock_DeathMt_Wall") && m.Material.Botw is {TerrainRock:true,DepthWrite:true,IsSeal:false}))
                        throw new Exception("Missing Death Mountain terrain contact material");
                    async Task<byte[]> Capture(string name)
                    {
                        var done=new TaskCompletionSource<(byte[],int,int)>(TaskCreationOptions.RunContinuationsAsynchronously);
                        void Frame(byte[] p,int w,int h)=>done.TrySetResult((p,w,h));
                        view.ModelSurface.FrameCaptured+=Frame;
                        try
                        {
                            Request();var (pixels,w,h)=await done.Task.WaitAsync(TimeSpan.FromSeconds(25));
                            using var bitmap=new SKBitmap(w,h,SKColorType.Rgba8888,SKAlphaType.Unpremul);
                            for(int y=0;y<h;y++)Marshal.Copy(pixels,y*w*4,bitmap.GetPixels()+(h-1-y)*bitmap.RowBytes,w*4);
                            using var image=SKImage.FromBitmap(bitmap);using var png=image.Encode(SKEncodedImageFormat.Png,100);
                            File.WriteAllBytes(Path.Combine(Output,name+".png"),png.ToArray());
                            return pixels;
                        }
                        finally { view.ModelSurface.FrameCaptured-=Frame; }
                    }
                    view.Viewport.StartFlyAt(new(1556,540,-2775));view.Viewport.Orbit(0,.75f);
                    await Capture("goron-road");
                    float dist=float.MaxValue;Vector3 point=default;int selected=-1;
                    for(int i=0;i<meshes.Count;i++)if(meshes[i].Material.Field is {Water:true})
                    {
                        var m=meshes[i];var v=m.Vertices;
                        foreach(uint index in m.Indices)
                        {
                            int j=(int)index*8;if(v[j+6]<3 || v[j+7]!=1)continue;
                            var pos=new Vector3(v[j],v[j+1],v[j+2]);
                            float d=Vector2.DistanceSquared(new(pos.X,pos.Z),new(1468,-2016));
                            if(d<dist){dist=d;point=pos;selected=i;}
                        }
                    }
                    if(dist>80*80)throw new Exception("Missing native lava at the G-2 bridge");
                    if(meshes[selected].Texture?.Name!="WaterEmm" || meshes[selected].NormalTexture?.Name!="WaterNrm")
                        throw new Exception("Terrain lava did not load its native emission and normal maps");
                    view.Viewport.StartFlyAt(point+new Vector3(0,18,20));view.Viewport.Orbit(0,MathF.Atan2(18,20));
                    view.ModelSurface.FieldTimeOverride=0;
                    await Capture("pool");
                    view.Viewport.HiddenMeshes.Clear();
                    for(int i=0;i<meshes.Count;i++)if(i!=selected)view.Viewport.HiddenMeshes.Add(i);
                    view.Viewport.StartFlyAt(point+new Vector3(0,5,1));view.Viewport.Orbit(0,MathF.Atan(5));
                    foreach(bool lite in new[]{false,true})
                    {
                        view.ModelSurface.PerformanceMode=lite;
                        var p=await Capture(lite?"lava-lite":"lava");
                        var levels=new HashSet<byte>();
                        int warm=0;for(int i=0;i<p.Length;i+=4)if(p[i]>100 && p[i]>p[i+2]*2){warm++;levels.Add(p[i+1]);}
                        if(levels.Count<25)throw new Exception("Terrain lava lost its surface detail");
                        view.ModelSurface.FieldTimeOverride=3;
                        var later=await Capture(lite?"lava-lite-later":"lava-later");
                        int changed=0;for(int i=0;i<p.Length;i+=4)if(Math.Abs(p[i+1]-later[i+1])>4)changed++;
                        if(lite ? changed!=0 : changed<warm/20)throw new Exception("Unexpected terrain lava animation");
                        view.ModelSurface.FieldTimeOverride=0;
                        Console.WriteLine($"G-2 lava at {point}: {warm} warm pixels (lite={lite})");
                        if(warm<p.Length/4*.08)throw new Exception("Lava rendered as water");
                    }
                    Result=0;Finish(null);return;
                }
                if (Section=="A-1")
                {
                    var meshes=view.Viewport.Model!.Meshes;
                    if(meshes.Count(m=>m.Material.Field is {Water:false}) < 4) throw new Exception("A-1 fell back to a single coarse tile");
                    foreach(bool cliff in new[]{false,true})
                    {
                        Vector3 point=default;float best=0;int selected=-1;
                        for(int i=0;i<meshes.Count;i++)
                        {
                            var m=meshes[i];var g=m.Material.Field?.Grid;
                            if(cliff ? !m.Name.Contains("Mt_Snow_SnowPowder_A") : g==null)continue;
                            var v=m.Vertices;
                            for(int j=0;j<m.Indices.Length;j+=3)
                            {
                                int a=(int)m.Indices[j]*8,b=(int)m.Indices[j+1]*8,c=(int)m.Indices[j+2]*8;
                                Vector3 P(int k)=>new(v[k],v[k+1],v[k+2]);
                                var area=Vector3.Cross(P(b)-P(a),P(c)-P(a));var mid=(P(a)+P(b)+P(c))/3;
                                if (area.Y<=best || Math.Abs(mid.X+4500)>490 || Math.Abs(mid.Z+3500)>490)continue;
                                if(!cliff){int grid=g!.Length==4 ? 0 : 4*((int)MathF.Round(v[a+7]*257)*258+(int)MathF.Round(v[a+6]*257));if(g[grid+(g[grid+2]>127?1:0)]!=8)continue;}
                                best=area.Y;point=mid;selected=i;
                            }
                        }
                        if(selected<0)throw new Exception("Missing A-1 snow fixture");
                        view.Viewport.HiddenMeshes.Clear();
                        for(int i=0;i<meshes.Count;i++)if(i!=selected)view.Viewport.HiddenMeshes.Add(i);
                        view.Viewport.StartFlyAt(point+new Vector3(0,8,1));
                        view.Viewport.Orbit(0,MathF.Atan(8));
                        var done=new TaskCompletionSource<(byte[],int,int)>(TaskCreationOptions.RunContinuationsAsynchronously);
                        void Frame(byte[] p,int w,int h)=>done.TrySetResult((p,w,h));
                        view.ModelSurface.FrameCaptured+=Frame;Request();
                        var (pixels,w,h)=await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        view.ModelSurface.FrameCaptured-=Frame;
                        int at=((h/2)*w+w/2)*4;
                        Console.WriteLine($"A-1 {(cliff?"cliff":"terrain")} snow RGB: {pixels[at]},{pixels[at+1]},{pixels[at+2]}, {meshes[selected].Name}, position {point}");
                        using var bitmap=new SKBitmap(w,h,SKColorType.Rgba8888,SKAlphaType.Unpremul);
                        for(int y=0;y<h;y++)Marshal.Copy(pixels,y*w*4,bitmap.GetPixels()+(h-1-y)*bitmap.RowBytes,w*4);
                        using var image=SKImage.FromBitmap(bitmap);using var png=image.Encode(SKEncodedImageFormat.Png,100);
                        File.WriteAllBytes(Path.Combine(Output,cliff?"cliff-snow.png":"terrain-snow.png"),png.ToArray());
                        if(Math.Min(pixels[at],pixels[at+1])<100)throw new Exception("Dark snow fixture");
                    }
                    Result=0;Finish(null);return;
                }
                if (cliffLite)
                {
                    var actor = view.Assets.Document.Actors.Single(a => a.Hash == 0x6fa14326);
                    var meshes = view.Viewport.Model!.Meshes;
                    var cliff = meshes.Where(m => ShrineSceneAssets.MeshActorIndex(m) == actor.Index).ToList();
                    if (!cliff.Any(m => m.Material.Botw?.Parameters.GetValueOrDefault("texture_array_index0") is [57, ..]))
                        throw new Exception("E-2 fixture does not use terrain albedo layer 57");
                    Vector3 min=new(float.MaxValue),max=new(float.MinValue);
                    foreach (var mesh in cliff)
                    for (int j=0;j<mesh.Vertices.Length;j+=8)
                    {
                        var v = new Vector3(mesh.Vertices[j],mesh.Vertices[j+1],mesh.Vertices[j+2]);
                        min = Vector3.Min(min,v); max = Vector3.Max(max,v);
                    }
                    var center=(min+max)*.5f;
                    float distance=Vector3.Distance(min,max);
                    view.Viewport.SetView(CameraView.Front,false);
                    view.Viewport.StartFlyAt(center + new Vector3(0,distance*.45f,distance));
                    view.Viewport.Orbit(0,MathF.Atan(.45f));
                    foreach (bool tiles in new[]{false,true})
                    {
                        view.Viewport.HiddenMeshes.Clear();
                        for(int i=0;i<meshes.Count;i++)
                            if (tiles ? meshes[i].Material.Field is not {Water:false} : !cliff.Contains(meshes[i]))
                                view.Viewport.HiddenMeshes.Add(i);
                        var shot = new TaskCompletionSource<(byte[],int,int)>(TaskCreationOptions.RunContinuationsAsynchronously);
                        void Frame(byte[] p,int w,int h) => shot.TrySetResult((p,w,h));
                        view.ModelSurface.FrameCaptured += Frame;
                        Request();
                        var (pixels,w,h) = await shot.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        view.ModelSurface.FrameCaptured -= Frame;
                        int detail = 0;
                        for(int i=4;i<pixels.Length;i+=4)
                            if (Math.Abs(pixels[i]-pixels[i-4]) > 5) detail++;
                        if (detail < 1500) throw new Exception($"Flat {(tiles ? "terrain" : "cliff")}: {detail} contrasting neighbors");
                        using var bitmap = new SKBitmap(w,h,SKColorType.Rgba8888,SKAlphaType.Unpremul);
                        for(int y=0;y<h;y++) Marshal.Copy(pixels,y*w*4,bitmap.GetPixels()+(h-1-y)*bitmap.RowBytes,w*4);
                        using var image = SKImage.FromBitmap(bitmap);
                        using var png = image.Encode(SKEncodedImageFormat.Png,100);
                        File.WriteAllBytes(Path.Combine(Output,tiles ? "terrain-lite.png" : "cliff-lite.png"),png.ToArray());
                    }
                    if(view.ModelSurface.CompiledMapVariants!=0) throw new Exception("Unexpected native shader compilation");
                    Console.WriteLine("PASS: E-2 field and layer-57 cliff independently textured in performance mode");
                    Result=0;Finish(null);return;
                }
                if (forestLite)
                {
                    var residents = view.Assets.Document.Actors.Where(a => a.Name.StartsWith("Npc_kokiri", StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (residents.Select(a => a.Name).Distinct().Count() != 11 || residents.Any(a => !view.Assets.HasModel(a))) throw new Exception("Unresolved F-2 resident");
                    var k = residents.First(a => a.Name == "Npc_kokiri003");
                    if (!view.Viewport.Model!.Meshes.Any(m => m.Name.Contains(k.Name + "/") && m.Name.Contains("Face_M_004"))) throw new Exception("Incorrect Korok mask");
                    if (view.ModelSurface.CompiledMapVariants != 0) throw new Exception("Performance mode compiled native material variants");
                    int samples = 0;
                    view.ModelSurface.SampleMaterials = _ => samples++;
                    PlantView(k.Name);
                    foreach (var (mesh, i) in view.Viewport.Model.Meshes.Select((m, i) => (m, i)))
                        if (!view.Visibility.MeshVisible(mesh, view.Assets.Document.Actors)) view.Viewport.HiddenMeshes.Add(i);
                    await view.ModelSurface.WaitForMapUpdateAsync(default);
                    await Task.Delay(300);
                    long idle = view.ModelSurface.RenderedFrames;
                    await Task.Delay(350);
                    if (samples != 0 || view.ModelSurface.RenderedFrames != idle) throw new Exception("Idle map is still animating");
                    var capture = new TaskCompletionSource<(byte[] Pixels, int Width, int Height)>(TaskCreationOptions.RunContinuationsAsynchronously);
                    view.ModelSurface.FrameCaptured += (pixels, w, h) => capture.TrySetResult((pixels, w, h));
                    Request();
                    var (pixels, width, height) = await capture.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    if (pixels.Where((v,i) => i % 4 == 0).Distinct().Count() < 12) throw new Exception("Empty lightweight Korok render");
                    using (var bitmap = new SKBitmap(width,height,SKColorType.Rgba8888,SKAlphaType.Unpremul))
                    {
                        for (int y=0;y<height;y++) Marshal.Copy(pixels,y*width*4,bitmap.GetPixels()+(height-1-y)*bitmap.RowBytes,width*4);
                        using var image = SKImage.FromBitmap(bitmap);
                        using var png = image.Encode(SKEncodedImageFormat.Png,100);
                        File.WriteAllBytes(Path.Combine(Output, "forest-korok-lite.png"), png.ToArray());
                    }
                    var original = view.Assets;
                    view.ModelSurface.PerformanceMode = false;
                    await view.ModelSurface.WaitForMapUpdateAsync(default);
                    if (samples == 0 || view.ModelSurface.CompiledMapVariants == 0 || view.Assets != original)
                        throw new Exception("Normal rendering did not resume on the same document");
                    var normalCapture = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
                    view.ModelSurface.FrameCaptured += (p, _, _) => normalCapture.TrySetResult(p);
                    Request();
                    var normal = await normalCapture.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    using (var bitmap = new SKBitmap(width,height,SKColorType.Rgba8888,SKAlphaType.Unpremul))
                    {
                        for (int y=0;y<height;y++) Marshal.Copy(normal,y*width*4,bitmap.GetPixels()+(height-1-y)*bitmap.RowBytes,width*4);
                        using var image = SKImage.FromBitmap(bitmap);
                        using var png = image.Encode(SKEncodedImageFormat.Png,100);
                        File.WriteAllBytes(Path.Combine(Output, "forest-korok-normal.png"), png.ToArray());
                    }
                    view.Unload();
                    window.Content = null;
                    if (view.Assets != null || view.Viewport.Model != null || selector.TileCount != 0 || view.ModelSurface.SampleMaterials != null) throw new Exception("Back retained map resources");
                    var reopened = new BotwMapView(window, initialRoot: "");
                    window.Content = reopened;
                    if (reopened.Assets != null || reopened.Viewport.Model != null) throw new Exception("Reopened stale section");
                    Console.WriteLine("PASS: 11 F-2 residents, native mask, lightweight textured draw, idle clock, unload and clean reentry.");
                    Result = 0; Finish(null); return;
                }
                if(view.ModelSurface.PreparingMap || view.ModelSurface.PreparedMeshes != view.Viewport.Model!.Meshes.Count) throw new Exception("Section shown before all meshes were warmed");
                warmedVariants=view.ModelSurface.CompiledMapVariants;
                Console.WriteLine($"Off-screen warm-up: {view.ModelSurface.PreparedMeshes} meshes, {warmedVariants} native variants");
                File.WriteAllLines(Path.Combine(Output,"assets.txt"),view.Assets.Warnings.Concat(view.Viewport.Model!.Meshes.Select(m =>
                    $"{m.Name}: {m.Indices.Length/3} triangles; field={m.Material.Field != null}; textures={string.Join(',', m.Material.Botw?.Textures.Select(t=>t?.Name??"MISSING")??[])}; mimicry={string.Join(',',m.Material.Botw?.Parameters.GetValueOrDefault("uk_mimicly_ratio")??[])}")));
                File.WriteAllText(Path.Combine(Output,"materials.json"),System.Text.Json.JsonSerializer.Serialize(
                    view.Viewport.Model.Meshes.Where(m=>m.Material.Botw!=null).DistinctBy(m=>m.Material).Select(m=>new{m.Name,m.Material.Botw!.Options,m.Material.Botw.Parameters})));
                if (!blendChecks && !emissionChecks && !shrineChecks && !plateauChecks) await CheckEditing();
                if (blendChecks && Environment.GetEnvironmentVariable("PHYSICSTOOL_NATIVE_TERRAIN_CHECK") == "1") NativeTerrainView();
                File.WriteAllLines(Path.Combine(Output,"non-color-passes.txt"),view.Viewport.Model!.Meshes.Where(m=>m.Material.Botw is {MainPass:false}).Select(m=>m.Name));
                Request();
            }
            catch (Exception ex) { Finish(ex.ToString()); }
        };
        view.ModelSurface.FrameCaptured += (pixels, width, height) =>
        {
            if (forestLite || cliffLite || lifecycle || Section is "A-1" or "B-2" or "G-2" or "I-7" or BotwMapSources.FinalTrial) return;
            try
            {
                if (stage < 0)
                {
                    hidden = new HashSet<int>(view.Viewport.HiddenMeshes);
                    if (plateauChecks) { stage=0; PlateauView(); Dispatcher.UIThread.Post(Request,DispatcherPriority.Background); return; }
                    if (shrineChecks) { stage = 0; Dispatcher.UIThread.Post(Request,DispatcherPriority.Background); return; }
                    if (emissionChecks)
                    {
                        var meshes = view.Viewport.Model!.Meshes;
                        var shrine = meshes.First(m => m.Name.Contains(":DgnObj_DungeonEntranceSP/") && m.Name.Contains("Mt_DgnObj_DungeonEntrance_A_02"));
                        string prefix = shrine.Name[..(shrine.Name.IndexOf('/') + 1)];
                        var min = new Vector3(float.MaxValue); var max = new Vector3(float.MinValue);
                        for (int i = 0; i < meshes.Count; i++)
                        {
                            var mesh = meshes[i];
                            if (!mesh.Name.StartsWith(prefix, StringComparison.Ordinal)) { view.Viewport.HiddenMeshes.Add(i); continue; }
                            for (int v = 0; v < mesh.Vertices.Length; v += 8)
                            { var p = new Vector3(mesh.Vertices[v], mesh.Vertices[v + 1], mesh.Vertices[v + 2]); min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
                        }
                        emissionCenter = (min + max) * .5f;
                        view.Assets!.SampleMaterials(0); view.ModelSurface.SampleMaterials = null;
                        stage = 0; EmissionView(); Dispatcher.UIThread.Post(Request,DispatcherPriority.Background); return;
                    }
                    if (blendChecks) { stage = 0; BlendView(); Dispatcher.UIThread.Post(Request,DispatcherPriority.Background); return; }
                    stage = Environment.GetEnvironmentVariable("PHYSICSTOOL_MARKER_CHECK") == "1" ? 16 : 0;
                    var actor = view.Assets!.Document.Actors.FirstOrDefault(a => a.Name.Contains("HyliaStoneRuin") && !a.Name.EndsWith("Far")) ?? view.Assets.Document.Actors[0];
                    view.Viewport.StartFlyAt(actor.Transform.Position + new Vector3(0,6,18));
                    Dispatcher.UIThread.Post(Request,DispatcherPriority.Background); return;
                }
                Console.WriteLine($"GPU {stage}: {view.ModelSurface.LastVisibleMeshes} visible meshes, {view.ModelSurface.LastMaterialUpdates} material updates, {view.ModelSurface.LastRenderMilliseconds:0.00}ms submission; {view.ModelSurface.DepthBits}-bit depth");
                if(view.ModelSurface.CompiledMapVariants!=warmedVariants)throw new Exception("Camera movement compiled a new map shader");
                if (view.ModelSurface.DepthBits < 24) throw new Exception("Insufficient map depth precision");
                var bg = view.Viewport.ViewportBackground;
                int colored = Enumerable.Range(0,pixels.Length/4).Count(i => Math.Abs(pixels[i*4]-bg.R)+Math.Abs(pixels[i*4+1]-bg.G)+Math.Abs(pixels[i*4+2]-bg.B)>20);
                using var bitmap = new SKBitmap(width,height,SKColorType.Rgba8888,SKAlphaType.Unpremul);
                for (int y=0;y<height;y++) Marshal.Copy(pixels,y*width*4,bitmap.GetPixels()+(height-1-y)*bitmap.RowBytes,width*4);
                using var image = SKImage.FromBitmap(bitmap); using var png = image.Encode(SKEncodedImageFormat.Png,100);
                File.WriteAllBytes(Path.Combine(Output,$"map-{stage}.png"),png.ToArray());
                if(blendChecks && stage is 0 or 1 && Environment.GetEnvironmentVariable("PHYSICSTOOL_CONTACT_BASELINE") is {} baseline)
                {
                    using var old=SKBitmap.Decode(Path.Combine(baseline,$"map-{stage}.png"));
                    if(old.Width!=width || old.Height!=height)throw new Exception("Contact comparison requires matched camera and image size.");
                    static bool Grass(SKColor c)=>c.Green>c.Blue+10 && c.Green>c.Red+6;
                    static bool Rock(SKColor c)=>c.Blue>c.Green+3 && c.Red>60;
                    static int Contrast(SKColor a,SKColor b)=>Math.Abs(a.Red-b.Red)+Math.Abs(a.Green-b.Green)+Math.Abs(a.Blue-b.Blue);
                    long before=0,after=0;int samples=0;
                    for(int y=height*13/100;y<height*29/100;y++)for(int x=width*8/100;x<width*78/100;x++)
                    {
                        var a=old.GetPixel(x,y);var b=old.GetPixel(x,y+1);
                        if(!(Grass(a)&&Rock(b) || Rock(a)&&Grass(b)))continue;
                        before+=Contrast(a,b);after+=Contrast(bitmap.GetPixel(x,y),bitmap.GetPixel(x,y+1));samples++;
                    }
                    Console.WriteLine($"I-4 grass/rock boundary {stage}: {samples} adjacent pixel pairs; contrast {before} -> {after}.");
                    if(samples<200 || after>before*.8)throw new Exception("Hard terrain intersection remains at the matched cliff boundary.");
                }
                if (colored < 500) throw new Exception("Blank map viewport");
                if (plateauChecks)
                {
                    if (++stage < 3) { PlateauView(); Dispatcher.UIThread.Post(Request,DispatcherPriority.Background); return; }
                    Console.WriteLine("PASS: D-6 charged sword and near/far cliff captures."); Result=0;Finish(null);return;
                }
                if (shrineChecks)
                {
                    if (stage == 0) { first = SHA256.HashData(pixels); view.Viewport.Orbit(.4f,.1f); stage++; Dispatcher.UIThread.Post(Request,DispatcherPriority.Background); return; }
                    if (stage == 1 && view.Assets!.Document.Actors.FirstOrDefault(a => a.Name.StartsWith("Npc_DungeonPriest", StringComparison.Ordinal)) is {} monk)
                    {
                        if (first!.SequenceEqual(SHA256.HashData(pixels))) throw new Exception("Shrine camera did not change rendering");
                        view.Viewport.StartFlyAt(monk.Transform.Position + Vector3.TransformNormal(new(0,1.1f,3), monk.Matrix));
                        view.Viewport.Orbit(-monk.Transform.Rotation.Y,0);
                        stage++; Dispatcher.UIThread.Post(Request,DispatcherPriority.Background); return;
                    }
                    if (first!.SequenceEqual(SHA256.HashData(pixels))) throw new Exception("Shrine camera did not change rendering");
                    Console.WriteLine("PASS: shrine tab, packed room rendering, off-screen warmup and camera movement.");
                    Result = 0; Finish(null); return;
                }
                if (emissionChecks)
                {
                    if (stage % 2 == 0) { emissionFrame = pixels.ToArray(); view.ModelSurface.EmissionIntensity = 0; }
                    else
                    {
                        int changed = 0, bright = 0;
                        for (int p = 0; p < pixels.Length; p += 4)
                        {
                            int delta = Math.Abs(pixels[p]-emissionFrame![p]) + Math.Abs(pixels[p+1]-emissionFrame[p+1]) + Math.Abs(pixels[p+2]-emissionFrame[p+2]);
                            if (delta > 20) changed++;
                            if (delta > 20 && Math.Max(emissionFrame![p], Math.Max(emissionFrame[p+1],emissionFrame[p+2])) > 245) bright++;
                        }
                        Console.WriteLine($"Emission distance {new[]{30,80,200,500}[stage/2]}: affected={changed}, bright={bright}; native gain unchanged.");
                        if (changed == 0) throw new Exception("No visible shrine emission at the tested distance.");
                        view.ModelSurface.EmissionIntensity = 1;
                        if (stage == 7) { Result=0; Finish(null); return; }
                    }
                    stage++; if (stage % 2 == 0) EmissionView();
                    Dispatcher.UIThread.Post(Request,DispatcherPriority.Background); return;
                }
                if (blendChecks)
                {
                    if (stage == 11)
                    {
                        // Isolate refractive materials from ordinary glowing actors.
                        for (int i=0;i<view.Viewport.Model!.Meshes.Count;i++)
                            if (view.Viewport.Model.Meshes[i].Material.Botw is {} material && material.Options.GetValueOrDefault("gsys_enable_color_buffer") == 0)
                                view.Viewport.HiddenMeshes.Add(i);
                    }
                    else if (stage == 12) { emissionFrame=pixels.ToArray(); view.ModelSurface.EmissionIntensity=0; }
                    else if (stage == 13)
                    {
                        if (!pixels.SequenceEqual(emissionFrame!)) throw new Exception("Emission control changed refracted scene color.");
                        Console.WriteLine("PASS: cliff and water near/far/motion captures without shader compilation; emission control preserves refraction.");
                        Result=0; Finish(null); return;
                    }
                    if (++stage < 12) BlendView();
                    Dispatcher.UIThread.Post(Request,DispatcherPriority.Background); return;
                }
                using (var layout = new RenderTargetBitmap(new PixelSize((int)window.Width,(int)window.Height))) { layout.Render(window); layout.Save(Path.Combine(Output,$"layout-{stage}.png")); }
                if (stage == 0) { first = SHA256.HashData(pixels); view.Viewport.Orbit(.25f,.05f); }
                else if (stage == 1)
                {
                    if (first!.SequenceEqual(SHA256.HashData(pixels))) throw new Exception("Orbit did not change the map");
                    window.Width=1000;window.Height=700;
                }
                else if(stage==2)
                {
                    var water=view.Viewport.Model!.Meshes.Where(m=>m.Material.Field is {Water:true}).OrderByDescending(m=>m.Indices.Length).First();
                    int vertex=water.Indices.Select(i=>(int)i).OrderByDescending(i=>water.Vertices[i*8+6]).First()*8;
                    var p=new Vector3(water.Vertices[vertex],water.Vertices[vertex+1],water.Vertices[vertex+2]);
                    view.Viewport.SetView(CameraView.Front,false);
                    view.Viewport.StartFlyAt(p+new Vector3(0,8,3));view.Viewport.Orbit(0,1.2f);view.ModelSurface.FieldTimeOverride=0;
                }
                else if(stage==3){first=SHA256.HashData(pixels);view.ModelSurface.FieldTimeOverride=1.7f;}
                else if(stage==4)
                {
                    if(first!.SequenceEqual(SHA256.HashData(pixels)))throw new Exception("Water did not animate");
                    view.Viewport.SetView(CameraView.Front,false);
                    var c=BotwMapSources.Center(Section);
                    view.Viewport.StartFlyAt(new(c.X,650,c.Z+600));view.Viewport.Orbit(0,.3f);
                }
                else if(stage==5) { /* Repeat the broad view after shader compilation. */ }
                else if(stage==6)
                {
                    skyFrame=pixels.ToArray();
                    view.ModelSurface.ShowSky=false;
                }
                else if(stage==7)
                {
                    int changed=0,unchanged=0;
                    for(int i=0;i<pixels.Length;i+=4)
                    {
                        int delta=Math.Abs(pixels[i]-skyFrame![i])+Math.Abs(pixels[i+1]-skyFrame[i+1])+Math.Abs(pixels[i+2]-skyFrame[i+2]);
                        if(delta>20)changed++;else if(delta==0)unchanged++;
                    }
                    if(changed<500 || unchanged<500)throw new Exception("Sky toggle did not preserve geometry while changing the background");
                    view.ModelSurface.ShowSky=true;
                    hidden = new HashSet<int>(view.Viewport.HiddenMeshes);
                    for(int i=0;i<view.Viewport.Model!.Meshes.Count;i++)if(view.Viewport.Model.Meshes[i].Material.Field==null)view.Viewport.HiddenMeshes.Add(i);
                }
                else if(stage==8)
                {
                    first=SHA256.HashData(pixels);
                    var previous=view.Viewport.Model!;
                    var updated=new VisualModelData { BoundsMinimum=previous.BoundsMinimum, BoundsMaximum=previous.BoundsMaximum, TriangleCount=previous.TriangleCount };
                    updated.Meshes.AddRange(previous.Meshes.Select(m=>m.Material.Field==null ? m : new VisualModelMesh { Name=m.Name, Vertices=m.Vertices.ToArray(), Indices=m.Indices, Material=m.Material }));
                    view.Viewport.SetModelPose(updated);
                }
                else if(stage==9)
                {
                    if(!first!.SequenceEqual(SHA256.HashData(pixels)))throw new Exception("Field vertex-buffer update changed the image");
                    view.Viewport.HiddenMeshes.Clear();
                    view.Viewport.HiddenMeshes.UnionWith(hidden);
                    var waterfall=view.Assets!.Document.Actors.FirstOrDefault(a=>a.Name=="FldObj_WaterFallLanayru_A_03");
                    if(waterfall!=null)
                    {
                        view.Viewport.SetView(CameraView.Right,false);
                        view.Viewport.StartFlyAt(waterfall.Transform.Position+new Vector3(32,-7,0));
                    }
                }
                else if (Section == "I-4" && stage == 10)
                {
                    window.Width=1440;window.Height=900;
                    view.Viewport.SetView(CameraView.Front,false);
                    view.Viewport.StartFlyAt(new(3300,360,-600));
                    view.Viewport.Orbit(0,.35f);
                }
                else if (Section == "I-4" && stage == 11)
                {
                    for(int i=0;i<view.Viewport.Model!.Meshes.Count;i++)
                        if(view.Viewport.Model.Meshes[i].Material.Field is {Water:false})view.Viewport.HiddenMeshes.Add(i);
                }
                else if (Section == "I-4" && stage == 12)
                {
                    view.Viewport.HiddenMeshes.Clear();view.Viewport.HiddenMeshes.UnionWith(hidden);
                    for(int i=0;i<view.Viewport.Model!.Meshes.Count;i++)
                        if(view.Viewport.Model.Meshes[i].Name.Contains("Obj_TreeZoraLow"))view.Viewport.HiddenMeshes.Add(i);
                }
                else if(Section=="I-4" && stage==13)
                {
                    view.Viewport.HiddenMeshes.Clear();view.Viewport.HiddenMeshes.UnionWith(hidden);
                    view.Viewport.StartFlyAt(new(3398,535,-690));view.Viewport.Orbit(-.46f,.28f);
                }
                else if(Section=="I-4" && stage==14){view.Viewport.Orbit(.12f,0);}
                else if(Section=="I-4" && stage==15){view.Viewport.Orbit(-.12f,0);}
                else if(Section=="I-4" && stage==16)
                {
                    var marker=view.Assets!.Document.Actors.First(a=>a.Name=="LinkTagAnd" && a.Transform.Scale==Vector3.One);
                    view.Viewport.HiddenMeshes.Clear();
                    for(int i=0;i<view.Viewport.Model!.Meshes.Count;i++)
                        if(ShrineSceneAssets.MeshActorIndex(view.Viewport.Model.Meshes[i])!=marker.Index)view.Viewport.HiddenMeshes.Add(i);
                    view.Viewport.SetView(CameraView.Front,false);
                    view.Viewport.StartFlyAt(marker.Transform.Position+new Vector3(2,1.5f,3));view.Viewport.Orbit(-.588f,.395f);
                    view.GetVisualDescendants().OfType<ListBox>().Single().SelectedItem=marker;
                }
                else if(Section=="I-4" && stage==17)
                {
                    if(view.ModelSurface.LastVisibleMeshes<1)throw new Exception("Invisible actor box was not rendered");
                    if(view.Assets!.SunTexture==null)throw new Exception("Native sun texture was not loaded");
                    for(int i=0;i<view.Viewport.Model!.Meshes.Count;i++)view.Viewport.HiddenMeshes.Add(i);
                    var sun=PhysicsTool.Desktop.Rendering.BotwMapSky.Sun;
                    view.Viewport.SetView(CameraView.Front,false);view.Viewport.StartFlyAt(new(0,1000,0));
                    view.Viewport.Orbit(MathF.Atan2(sun.X,-sun.Z),-MathF.Asin(sun.Y));
                }
                else if(Section=="I-4" && stage==18)
                {
                    first=pixels.ToArray();view.ModelSurface.DirectIntensity=0;
                }
                else if(Section=="I-4" && stage==19)
                {
                    int changed=0;for(int i=0;i<pixels.Length;i+=4)if(Math.Abs(pixels[i]-first![i])+Math.Abs(pixels[i+1]-first[i+1])+Math.Abs(pixels[i+2]-first[i+2])>20)changed++;
                    if(changed<20)throw new Exception("Native sun is not visible or does not follow the sunlight toggle");
                    Console.WriteLine($"PASS: textured invisible actor boxes and native sun toggle ({changed} pixels).");
                    view.ModelSurface.DirectIntensity=1;
                    PlantView("Item_Plant_B");
                }
                else if(Section=="I-4" && stage==20)
                {
                    PlantView("Obj_Plant_HopBush_A_02");
                }
                else if(Section=="I-4" && stage==21)
                {
                    view.ModelSurface.ShowSky=true;
                    view.Viewport.HiddenMeshes.Clear();view.Viewport.HiddenMeshes.UnionWith(hidden);
                    view.Viewport.SetView(CameraView.Front,false);
                    view.Viewport.StartFlyAt(new(3300,360,-400));view.Viewport.Orbit(0,.15f);
                }
                else if(Section=="I-4" && stage==22)
                {
                    view.Viewport.Orbit(.04f,0);
                }
                else if(Section=="I-4" && stage==23)
                {
                    WaterfallView(0);
                }
                else if(Section=="I-4" && stage is >=24 and <=26)
                {
                    WaterfallView(stage == 26 ? -.4f : (stage-23)*.6f);
                }
                else if(Section=="I-4" && stage==27)
                {
                    var ruta = view.Assets!.Document.Actors.First(a => a.Name == "DgnObj_IbutsuWaterFall_A_01");
                    var points = view.Viewport.Model!.Meshes.Where(m => ShrineSceneAssets.MeshActorIndex(m) == ruta.Index && m.Material.Botw is { DepthWrite: true })
                        .SelectMany(m => Enumerable.Range(0, m.Vertices.Length / 8).Select(i => new Vector3(m.Vertices[i*8], m.Vertices[i*8+1], m.Vertices[i*8+2]))).ToArray();
                    float bottom = points.Min(p => p.Y);
                    var basePoints = points.Where(p => p.Y < bottom + 2).ToArray();
                    var min = basePoints.Aggregate(Vector3.Min); var max = basePoints.Aggregate(Vector3.Max);
                    var contact = new Vector3((min.X + max.X) * .5f, min.Y + .5f, (min.Z + max.Z) * .5f);
                    float distance = max.Z - contact.Z + 12;
                    view.Viewport.SetView(CameraView.Front, false);
                    view.Viewport.StartFlyAt(contact + new Vector3(0, 7, distance)); view.Viewport.Orbit(0, MathF.Atan2(7, distance));
                }
                else if(Section=="I-4" && stage==28) { view.Viewport.Orbit(.08f, 0); }
                else if(Section=="I-4" && stage==29) { CheckReplacement(); return; }
                else if (Section == "D-5" && stage == 10)
                {
                    var shrine = view.Assets!.Document.Actors.First(a => a.Name.StartsWith("DgnObj_DungeonEntrance") && !a.Name.EndsWith("Far"));
                    window.Width=1440;window.Height=900;
                    view.Viewport.SetView(CameraView.Front,false);
                    view.Viewport.StartFlyAt(shrine.Transform.Position+new Vector3(0,4,18));view.Viewport.Orbit(0,-.1f);
                }
                else if (Section == "D-5" && stage == 11)
                {
                    emissionFrame = pixels.ToArray(); view.ModelSurface.EmissionIntensity = 0;
                }
                else if (Section == "D-5" && stage == 12)
                {
                    int changed = 0, unchanged = 0;
                    for (int i = 0; i < pixels.Length; i += 4)
                    {
                        int delta = Math.Abs(pixels[i] - emissionFrame![i]) + Math.Abs(pixels[i + 1] - emissionFrame[i + 1]) + Math.Abs(pixels[i + 2] - emissionFrame[i + 2]);
                        if (delta > 20) changed++; else if (delta == 0) unchanged++;
                    }
                    if (changed < 100 || unchanged < 500) throw new Exception("Emission strength did not change shrine emission independently of surface lighting");
                    Console.WriteLine($"PASS: shrine emission control ({changed} changed, {unchanged} unchanged pixels).");
                    view.ModelSurface.EmissionIntensity = 1;
                    var chuchu = view.Assets!.Document.Actors.FirstOrDefault(a => a.Name.StartsWith("Enemy_Chuchu"));
                    if(chuchu==null) { CheckReplacement(); return; }
                    view.Viewport.SetView(CameraView.Front,false);
                    view.Viewport.StartFlyAt(chuchu.Transform.Position+new Vector3(0,2,6));view.Viewport.Orbit(0,.2f);
                }
                else
                {
                    CheckReplacement(); return;
                }
                stage++; Dispatcher.UIThread.Post(Request,DispatcherPriority.Background);
            }
            catch(Exception ex) { Finish(ex.ToString()); }
        };
        void EmissionView()
        {
            view.Viewport.SetView(CameraView.Front, false);
            view.Viewport.StartFlyAt(emissionCenter + new Vector3(0, 0, new[]{30,80,200,500}[stage/2]));
        }
        void PlateauView()
        {
            var actor = stage == 0 ? view.Assets!.Document.Actors.Single(a=>a.Hash==0x815b6497)
                : view.Assets!.Document.Actors.First(a=>a.Name=="FldObj_CliffWhiteWall_A_02");
            // Isolate the cliff for texture inspection; the near camera can be inside adjacent terrain.
            if(stage>0) for(int i=0;i<view.Viewport.Model!.Meshes.Count;i++)
                if(ShrineSceneAssets.MeshActorIndex(view.Viewport.Model.Meshes[i])!=actor.Index) view.Viewport.HiddenMeshes.Add(i);
            Vector3 min=new(float.MaxValue), max=new(float.MinValue);
            foreach(var mesh in view.Viewport.Model!.Meshes.Where(m=>ShrineSceneAssets.MeshActorIndex(m)==actor.Index))
                for(int i=0;i<mesh.Vertices.Length;i+=8)
                {var p=new Vector3(mesh.Vertices[i],mesh.Vertices[i+1],mesh.Vertices[i+2]);min=Vector3.Min(min,p);max=Vector3.Max(max,p);}
            float distance=(max-min).Length()*(stage==2?1.8f:.75f);
            var center=(min+max)*.5f;
            float side=stage==0?1f:-1f;
            view.Viewport.SetView(CameraView.Front,false);view.Viewport.StartFlyAt(center+new Vector3(0,distance*.4f,side*distance));
            view.Viewport.Orbit(stage==0?0:MathF.PI, MathF.Atan(.4f));
        }
        void Request() { view.ModelSurface.CaptureNextFrame=true; view.ModelSurface.RequestNextFrameRendering(); }
        void NativeTerrainView()
        {
            var sources=new BotwMapSources(BotwMapSources.FindRoots(Root));
            var tiles=BotwMapTerrain.Tiles(sources.Read("Terrain/A/MainField.tscb")!.Bytes).ToDictionary(t=>t.Name);
            var original=view.Viewport.Model!;
            var copy=new VisualModelData {BoundsMinimum=original.BoundsMinimum,BoundsMaximum=original.BoundsMaximum};
            var cliff=view.Assets!.Document.Actors.Single(a=>a.Hash==0x493fdce4);
            int replaced=0;
            foreach(var mesh in original.Meshes)
            {
                if(!mesh.Name.StartsWith("Terrain/") || !tiles.TryGetValue(mesh.Name[8..],out var tile) ||
                    Math.Abs(tile.X-cliff.Transform.Position.X)>90 || Math.Abs(tile.Z-cliff.Transform.Position.Z)>90)
                {copy.Meshes.Add(mesh);continue;}
                string archiveName=(Convert.ToUInt64(tile.Name,16)/4*4).ToString("X")+".hght.sstera";
                var archive=BotwSarcArchive.Parse(sources.Read("Terrain/A/MainField/"+archiveName)!.Bytes);
                var heights=archive.Read(archive.Entries.Single(e=>e.Name==tile.Name+".hght")).ToArray();
                const int n=256;var vertices=new float[n*n*8];
                int oldSide=(int)Math.Sqrt(mesh.Vertices.Length/8);float maximumError=0;
                for(int z=0;z<n;z++)for(int x=0;x<n;x++)
                {
                    int p=(z*n+x)*8;float u=x/255f,v=z/255f;
                    vertices[p]=tile.X+(u-.5f)*tile.Size;
                    vertices[p+1]=System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(heights.AsSpan((z*n+x)*2))*BotwMapTerrain.HeightScale;
                    vertices[p+2]=tile.Z+(v-.5f)*tile.Size;vertices[p+6]=u;vertices[p+7]=v;
                    float gx=u*(oldSide-1),gz=v*(oldSide-1);int ix=Math.Min((int)gx,oldSide-2),iz=Math.Min((int)gz,oldSide-2);
                    float a=mesh.Vertices[(iz*oldSide+ix)*8+1],b=mesh.Vertices[((iz+1)*oldSide+ix)*8+1];
                    float c=mesh.Vertices[((iz+1)*oldSide+ix+1)*8+1],d=mesh.Vertices[(iz*oldSide+ix+1)*8+1];
                    float fx=gx-ix,fz=gz-iz;
                    float approximate=fz>=fx ? a+(b-a)*fz+(c-b)*fx : a+(d-a)*fx+(c-d)*fz;
                    maximumError=Math.Max(maximumError,Math.Abs(approximate-vertices[p+1]));
                }
                var replacement=new VisualModelMesh {Name=mesh.Name,Vertices=vertices,Indices=BotwMapTerrain.GridIndices(n),Material=mesh.Material};
                BotwMapTerrain.Normals(replacement);copy.Meshes.Add(replacement);replaced++;
                Console.WriteLine($"NATIVE GRID {tile.Name}: {oldSide} -> 256; maximum height error {maximumError:0.000}m");
            }
            copy.TriangleCount=copy.Meshes.Sum(m=>m.Indices.Length/3);view.Viewport.SetModelPose(copy);
            Console.WriteLine($"Native terrain diagnostic: {replaced} tiles; {copy.TriangleCount} triangles");
        }
        void BlendView()
        {
            view.ModelSurface.FieldTimeOverride = 0;
            var cliff = view.Assets!.Document.Actors.Single(a => a.Hash == 0x493fdce4);
            var actor = stage < 6 ? cliff : view.Assets.Document.Actors.Where(a => a.Name == "FldObj_WaterFallBottom_A_01")
                .MinBy(a => Vector3.DistanceSquared(a.Transform.Position, cliff.Transform.Position))!;
            var meshes = view.Viewport.Model!.Meshes.Where(m => ShrineSceneAssets.MeshActorIndex(m) == actor.Index).ToArray();
            var points = meshes.SelectMany(m => Enumerable.Range(0,m.Vertices.Length/8).Select(i => new Vector3(m.Vertices[i*8],m.Vertices[i*8+1],m.Vertices[i*8+2]))).ToArray();
            var min=points.Aggregate(Vector3.Min);var max=points.Aggregate(Vector3.Max);
            var center=(min+max)*.5f;
            if(stage<6) center.Y=max.Y-2;
            else center.Y=min.Y+1;
            float distance = stage%6 < 2 ? 12 : stage%6 < 4 ? 55 : 220;
            float yaw = stage%2==0 ? 0 : .025f;
            float height=stage<6 ? Math.Max(14,distance*.65f) : stage%6<2 ? 2 : distance*.2f;
            var offset=new Vector3(MathF.Sin(yaw)*distance,height,MathF.Cos(yaw)*distance);
            view.Viewport.SetView(CameraView.Front,false);
            view.Viewport.StartFlyAt(center+offset);view.Viewport.Orbit(yaw,MathF.Atan2(offset.Y,distance));
            Console.WriteLine($"BLEND {stage}: {actor.Name}/{actor.Hash:x8} bounds {min} {max} eye {center+offset}");
        }
        void PlantView(string name)
        {
            // A solid background makes the nonblank pixel assertion detect
            // plants displaced out of their CPU bounds by a vertex shader.
            view.ModelSurface.ShowSky=false;
            var actor = view.Assets!.Document.Actors.First(a => a.Name == name);
            view.Viewport.HiddenMeshes.Clear();
            for(int i=0;i<view.Viewport.Model!.Meshes.Count;i++)
                if(ShrineSceneAssets.MeshActorIndex(view.Viewport.Model.Meshes[i])!=actor.Index)view.Viewport.HiddenMeshes.Add(i);
            view.Viewport.SetView(CameraView.Front,false);
            view.Viewport.StartFlyAt(actor.Transform.Position+new Vector3(0,1,3));view.Viewport.Orbit(0,.2f);
        }
        void WaterfallView(float angle)
        {
            var actor = view.Assets!.Document.Actors.First(a => a.Name == "DgnObj_IbutsuWaterFall_A_01");
            var meshes = view.Viewport.Model!.Meshes.Where(m => ShrineSceneAssets.MeshActorIndex(m) == actor.Index).ToArray();
            var points = meshes.SelectMany(m => Enumerable.Range(0, m.Vertices.Length / 8)
                .Select(i => new Vector3(m.Vertices[i*8],m.Vertices[i*8+1],m.Vertices[i*8+2]))).ToArray();
            var min = points.Aggregate(Vector3.Min); var max = points.Aggregate(Vector3.Max);
            var center = (min + max) * .5f;
            float distance = Math.Max(8, (max-min).Length());
            var offset = new Vector3(MathF.Sin(angle)*distance, 2, MathF.Cos(angle)*distance);
            view.Viewport.SetView(CameraView.Front,false);
            view.Viewport.StartFlyAt(center+offset);view.Viewport.Orbit(-angle,MathF.Atan2(2,distance));
            Console.WriteLine($"Waterfall target {actor.Index}: {min} - {max}, angle {angle}");
        }
        async void CheckReplacement()
        {
            try
            {
                var reused=view.Assets;
                await view.LoadSectionAsync(Section);
                if(!ReferenceEquals(view.Assets,reused) || view.LoadingCoverVisible)throw new Exception("Same section was reloaded");
                var loading=view.LoadSectionAsync(Section=="Dungeon000" ? "Dungeon001" : "Dungeon000");
                if(view.Viewport.Model!=null || !view.LoadingCoverVisible)throw new Exception("Previous section remained visible during replacement");
                await loading;
                if(view.LoadingCoverVisible || view.Busy || view.ModelSurface.PreparingMap)throw new Exception("Section did not finish preparing");
                Console.WriteLine("PASS: complete off-screen warm-up, no camera-triggered compilation, old section hidden during replacement, map tiles, water, field pose updates and editing.");
                Result=0;Finish(null);
            }
            catch(Exception ex){Finish(ex.ToString());}
        }
        async Task CheckEditing()
        {
            var doc = view.Assets!.Document;
            var actor = doc.Actors.First(a => a.Name.Contains("HyliaStoneRuin") && !a.Name.EndsWith("Far"));
            view.GetVisualDescendants().OfType<ListBox>().Single().SelectedItem = actor;
            await Task.Delay(30);
            if (!view.Viewport.Selected.Contains(actor.Index) || !view.Viewport.CanTransform) throw new Exception("Map actor selection not wired");
            foreach(var key in new[]{Avalonia.Input.Key.G,Avalonia.Input.Key.R})
            {
                if(!view.Viewport.TransformKey(new Avalonia.Input.KeyEventArgs {Key=key})||!view.Viewport.TransformActive)throw new Exception("Model transform shortcut was blocked with physics hidden");
                view.Viewport.FinishTransform(false);
            }
            view.Viewport.StartFlyAt(actor.Transform.Position + new Vector3(0,6,18));
            var camera = (view.Viewport.FlyPosition, view.Viewport.CameraState);
            var fields = view.GetVisualDescendants().OfType<NumericUpDown>().ToArray();
            if (fields.Length != 9) throw new Exception("Missing map transform fields");
            fields[0].Value += 1;
            async Task Click(string label)
            {
                view.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content,label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                while (view.Busy) await Task.Delay(20);
            }
            await Click("Apply transform");
            if (Math.Abs(doc.Actors[actor.Index].Transform.Position.X - actor.Transform.Position.X - 1) > .001f || !doc.Dirty) throw new Exception("Map transform not applied");
            if ((view.Viewport.FlyPosition, view.Viewport.CameraState) != camera) throw new Exception("Map transform reset the camera");
            await Click("Undo");
            if (doc.Dirty || doc.Actors[actor.Index] != actor) throw new Exception("Map UI undo failed");
            await Click("Redo");
            if (!doc.Dirty) throw new Exception("Map UI redo failed");
            await Click("Undo");
            int count = doc.Actors.Count;
            await view.ModelSurface.PrepareMapAsync(new Progress<string>(), CancellationToken.None);
            long uploads = view.ModelSurface.MeshUploadCount, releases = view.ModelSurface.MeshReleaseCount, textures = view.ModelSurface.TextureUploadCount;
            var previousMeshes = view.Viewport.Model!.Meshes.ToArray();
            var toolbar = view.GetVisualDescendants().OfType<WrapPanel>().Single(p => p.Children.OfType<Button>().Any(b => Equals(b.Content, "Export placements")));
            if (toolbar.Children.Any(c => c.Margin != new Thickness(0, 0, 8, 8))) throw new Exception("Map toolbar spacing is inconsistent");
            var addButton=view.GetVisualDescendants().OfType<Button>().Single(b=>Avalonia.Automation.AutomationProperties.GetName(b)=="Add actor");
            addButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(50);
            var dialog=window.OwnedWindows.Single();
            dialog.GetVisualDescendants().OfType<TextBox>().Single(t=>Equals(t.Watermark,"Search actor names")).Text=actor.Name;
            dialog.GetVisualDescendants().OfType<ListBox>().Single().SelectedItem=actor.Name;
            await Task.Delay(50);
            using(var frame=new RenderTargetBitmap(new PixelSize(500,620))){frame.Render(dialog);frame.Save(Path.Combine(Output,"add-actor.png"));}
            dialog.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"Add actor")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(30);while(view.Busy)await Task.Delay(20);
            if(doc.Actors.Count!=count+1 || view.Viewport.Selected.Count!=1)throw new Exception("Add actor UI did not create/select a placement");
            var added=doc.Actors.Last();
            int addedMeshes = view.Viewport.Model!.Meshes.Count(m => ShrineSceneAssets.MeshActorIndex(m) == added.Index);
            if (view.ModelSurface.MeshUploadCount - uploads != addedMeshes || view.ModelSurface.MeshReleaseCount != releases || view.ModelSurface.TextureUploadCount != textures)
                throw new Exception("Adding an actor reuploaded or released existing GPU resources");
            if (previousMeshes.Any(m => !view.Viewport.Model.Meshes.Contains(m))) throw new Exception("Adding an actor rebuilt existing CPU meshes");
            if ((view.Viewport.FlyPosition, view.Viewport.CameraState) != camera) throw new Exception("Adding an actor reset the camera");
            if(!view.Viewport.Model!.Meshes.Any(m=>ShrineSceneAssets.MeshActorIndex(m)==added.Index))throw new Exception("Added actor has no preview mesh");
            view.GetVisualDescendants().OfType<Button>().Single(b=>Avalonia.Automation.AutomationProperties.GetName(b)=="Delete selected actors").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            while(view.Busy)await Task.Delay(20);
            if(doc.Actors.Count!=count)throw new Exception("Delete actor UI did not remove placement");
            await Click("Undo");if(doc.Actors.Count!=count+1)throw new Exception("Actor delete undo failed");
            await Click("Undo");if(doc.Dirty || doc.Actors.Count!=count)throw new Exception("Actor add undo failed");
            view.GetVisualDescendants().OfType<ListBox>().Single().SelectedItem=actor;
            if(view.Viewport.ShowModelSelectionBounds)throw new Exception("Map still uses selection bounding boxes");
            var deselect=view.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"Deselect"));
            if(!deselect.IsVisible)throw new Exception("Missing Deselect action");
            await Click("Deselect");
            if(view.Viewport.Selected.Count!=0 || deselect.IsVisible)throw new Exception("Deselect left active selection");
            view.GetVisualDescendants().OfType<ListBox>().Single().SelectedItem=actor;
            Console.WriteLine("PASS: actor add/delete UI, preview meshes, undo, selection tint mode and Deselect.");
            Console.WriteLine("PASS: map selection, numeric placement editing, undo/redo and camera retention.");
        }
        void Finish(string? error) { if(finished)return;finished=true;timer.Stop();if(error!=null)Console.Error.WriteLine(error);lifetime.Shutdown(Result); }
        base.OnFrameworkInitializationCompleted();
    }
}
