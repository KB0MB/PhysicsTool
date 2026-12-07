using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Themes.Fluent;
using Avalonia.VisualTree;
using PhysicsTool.Core;
using PhysicsTool.Desktop;
using HKCLTool;
using SkiaSharp;

internal sealed class IconReferenceChecks : Application
{
    internal static string Root = "", Output = "";
    internal static int Result = 1;
    public override void Initialize() => Styles.Add(new FluentTheme());
    public override void OnFrameworkInitializationCompleted()
    {
        var lifetime = (IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!;
        var window = new Window { Width=1150, Height=850, ShowInTaskbar=false };
        var view = new IconToolView(window,botwMannequinRoot:Root,preferencesPath:Path.Combine(Output,"preferences.json"));
        window.Content=view; lifetime.MainWindow=window;
        window.Opened += async (_,_)=>
        {
            try
            {
                Directory.CreateDirectory(Output);
                bool totk=Directory.Exists(Path.Combine(Root,"Pack/Actor"));
                string name=totk?"Armor_009_Upper":"Armor_001_Upper";
                string path=Path.Combine(Root,totk?"Pack/Actor":"Actor/Pack",name+(totk?".pack.zs":".sbactorpack"));
                await view.LoadPathAsync(path,Root);
                var asset=view.Asset ?? throw new Exception("Actor did not load");
                CheckSupersamplingPixels();
                int renderedWidth=0,renderedHeight=0;
                void Captured(byte[] pixels,int width,int height){renderedWidth=width;renderedHeight=height;}
                view.Surface!.FrameCaptured+=Captured;
                try
                {
                    foreach(int size in new[]{144,256,512})
                    {
                        var png=await view.CapturePngAsync(size);
                        using var decoded=SKBitmap.Decode(png);
                        Check(renderedWidth==size*2 && renderedHeight==size*2,"Capture was not rendered at 2x resolution");
                        Check(decoded.Width==size && decoded.Height==size,"Supersampling changed output dimensions");
                        Check(decoded.Pixels.Any(p=>p.Alpha==0) && decoded.Pixels.Any(p=>p.Alpha>0 && p.Alpha<255),"Capture lost transparent or antialiased coverage");
                        File.WriteAllBytes(Path.Combine(Output,$"supersampled-{size}.png"),png);
                    }
                }
                finally { view.Surface.FrameCaptured-=Captured; }
                var initial=view.ReferenceTexture ?? throw new Exception("No default reference");
                var compare=view.GetVisualDescendants().OfType<Button>().Single(b=>b.Name=="CompareIcon");
                var capture=view.GetVisualDescendants().OfType<Button>().Single(b=>b.Name=="CaptureIcon");
                Check(compare.Parent==capture.Parent && Grid.GetColumn(compare)+1==Grid.GetColumn(capture),"Compare is not immediately before Capture");
                Check(compare.IsEnabled,"Compare is disabled with a valid reference");
                await view.SelectDyeAsync(asset.Dyes!.Choices.Single(d=>d.Frame==1));
                Check(!view.CustomReference && view.ReferenceTexture!=null && !initial.Pixels.SequenceEqual(view.ReferenceTexture.Pixels),"Vanilla reference did not change with dye");
                await view.SelectDyeAsync(asset.Dyes.Choices.Single(d=>d.Frame==0));
                Check(view.ReferenceTexture!.Pixels.SequenceEqual(initial.Pixels),"Default dye did not restore reference");
                string custom=Path.Combine(Output,totk?"custom.bntx.zs":"custom.sbitmeco");
                File.Copy((totk?asset.BntxTemplate:asset.IconTemplate)!,custom,true);
                var file=await window.StorageProvider.TryGetFileFromPathAsync(custom) ?? throw new Exception("No storage file");
                using(var transfer=new DataTransfer())
                {
                    transfer.Add(DataTransferItem.CreateFile(file));
                    Check(IconToolView.GetIconDropPath(transfer)==custom,"Native icon drop path not recognized");
                    transfer.Add(DataTransferItem.CreateFile(file));
                    Check(IconToolView.GetIconDropPath(transfer)==null,"Multi-file drop accepted");
                }
                using(var text=new DataTransfer()) { text.Add(DataTransferItem.CreateText(custom)); Check(IconToolView.GetIconDropPath(text)==null,"Text accepted as a file"); }
                await view.LoadCustomIconAsync(custom);
                var pinned=view.ReferenceTexture;
                Check(view.CustomReference,"Custom reference was not marked custom");
                await view.SelectDyeAsync(asset.Dyes.Choices.Single(d=>d.Frame==2));
                Check(ReferenceEquals(pinned,view.ReferenceTexture),"Dye replaced custom reference");
                if(totk)
                {
                    string raw=Path.Combine(Output,"custom.bntx");
                    File.WriteAllBytes(raw,new TotkResourceCompression().Decode(File.ReadAllBytes(custom),[Root]));
                    Check(IconReference.Read(raw,[Root]).Pixels.SequenceEqual(pinned!.Pixels),"Raw/compressed BNTX differ");
                }
                string invalid=Path.Combine(Output,"invalid.bntx"); File.WriteAllBytes(invalid,[1,2,3]);
                try { await view.LoadCustomIconAsync(invalid); throw new Exception("Invalid icon was accepted"); }
                catch(Exception ex) when(ex.Message!="Invalid icon was accepted") { }
                Check(ReferenceEquals(pinned,view.ReferenceTexture) && !view.Busy,"Failed import replaced reference or left busy state");
                var pose=view.Viewport.Model; var state=view.Viewport.CameraState;
                using(var comparison=await view.CreateComparisonAsync())
                {
                    var closed=comparison.ShowDialog(window); comparison.UpdateLayout();
                    using(var shot=new RenderTargetBitmap(new PixelSize(860,520))) { shot.Render(comparison); shot.Save(Path.Combine(Output,"compare.png")); }
                    Check(comparison.GetVisualDescendants().OfType<Image>().Count()==2,"Comparison is missing an image");
                    comparison.Width=500;comparison.Height=350;comparison.UpdateLayout();
                    using(var shot=new RenderTargetBitmap(new PixelSize(500,350))) { shot.Render(comparison); shot.Save(Path.Combine(Output,"compare-compact.png")); }
                    comparison.Close();await closed;
                }
                Check(ReferenceEquals(pose,view.Viewport.Model) && state==view.Viewport.CameraState && !view.Busy,"Comparison changed viewport state");
                Check(IconReference.Supports("test.BNTX.ZS") && IconReference.Supports("test.sbitemico") && IconReference.Supports("test.sbitmeco") && !IconReference.Supports("test.bfres"),"Drop extension filtering failed");
                Console.WriteLine("PASS: "+(totk?"TotK":"BotW")+" custom native icons, vanilla dye sync, pinned custom reference, invalid-file preservation, compare capture/layout and unchanged viewport.");
                Result=0;
            }
            catch(Exception ex){Console.Error.WriteLine(ex);}
            finally{lifetime.Shutdown(Result);}
        };
        base.OnFrameworkInitializationCompleted();
    }
    private static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
    private static void CheckSupersamplingPixels()
    {
        byte[] pixels=[255,0,0,255, 0,0,0,0, 0,0,0,0, 0,0,0,0];
        using var image=SKBitmap.Decode(IconToolView.Encode(pixels,2,2,true,1));
        var sample=image.GetPixel(0,0);
        Check(sample.Red>=250 && sample.Green==0 && sample.Blue==0 && Math.Abs(sample.Alpha-64)<=1,"Downsampling darkened transparent edges or lost 2x2 coverage");
        byte[] rows=[0,255,0,255, 0,255,0,255, 255,0,0,255, 255,0,0,255];
        using var orientation=SKBitmap.Decode(IconToolView.Encode(rows,2,2,true));
        Check(orientation.GetPixel(0,0).Red==255 && orientation.GetPixel(0,1).Green==255,"Capture orientation changed");
    }
}
