using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using HKCLTool;
using PhysicsTool.Desktop;
using PhysicsTool.Desktop.Rendering;
using SkiaSharp;
using System.Numerics;
using System.Runtime.InteropServices;

internal sealed class ZoraFinSquatGpu : Application
{
    internal static string Actor="",Animation="",Candidate="",Output="";
    internal static int Result=1;
    public override void Initialize()=>Styles.Add(new FluentTheme());
    public override void OnFrameworkInitializationCompleted()
    {
        var life=(IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!;
        var view=new PhysicsViewport {ShowPhysics=false,ShowEmission=true,FlyNavigation=true};
        var eye=new Vector3(3,1.15f,-2);
        var surface=new ModelGlControl(view) {FixedCamera=Matrix4x4.CreateLookAt(eye,new(0,.65f,-.05f),Vector3.UnitY)*Matrix4x4.CreateOrthographic(1.9f,1.425f,.01f,10),CameraPosition=eye,FixedViewDirection=Vector3.Normalize(new Vector3(0,.65f,-.05f)-eye)};
        if(Environment.GetEnvironmentVariable("ZORA_FIN_CLIP")!=null)
        {
            var target=new Vector3(0,1,-.05f);eye=new(3,1.5f,-2);
            surface.FixedCamera=Matrix4x4.CreateLookAt(eye,target,Vector3.UnitY)*Matrix4x4.CreateOrthographic(3.2f,2.4f,.01f,10);
            surface.CameraPosition=eye;surface.FixedViewDirection=Vector3.Normalize(target-eye);
        }
        life.MainWindow=new Window {Width=960,Height=720,Content=surface,ShowInTaskbar=false,Title="Fin crouch validation"};
        var timeout=new DispatcherTimer {Interval=TimeSpan.FromSeconds(60)};
        timeout.Tick+=(_,_)=>Finish("GPU timeout");timeout.Start();
        var models=new List<VisualModelData>();int stage=0;
        surface.RenderFailed+=Finish;
        life.MainWindow.Opened+=async(_,_)=>
        {
            try
            {
                await Task.Run(()=> {
                    using var scene=BotwActorScene.Load(Actor);
                    var doc=new ToolboxBfresDocument(File.ReadAllBytes(Animation));
                    string clipName=Environment.GetEnvironmentVariable("ZORA_FIN_CLIP")??"Squat_Move_Walk";
                    var original=doc.SkeletalAnimations.Where(a=>(string)a.Name==clipName).Select(a=>new ToolboxActorAnimation(a,Animation)).FirstOrDefault()
                        ??scene.Animations.First(a=>a.Name==clipName);
                    bool cloth=Candidate.EndsWith(".hkcl",StringComparison.OrdinalIgnoreCase);
                    var corrected=cloth?original:PhysicsTool.Core.IconBfska.Load(File.ReadAllBytes(Candidate));
                    int variant=0;
                    foreach(var clip in new[]{original,corrected})
                    {
                        if(cloth&&variant++==1)
                        {
                            var service=new HkclService();service.Load(Candidate);
                            int index=Enumerable.Range(0,service.GetClothSummaries().Count).Single(i=>service.GetClothName(i)=="Head_Fin_Havok");
                            var layers=((System.Collections.IEnumerable)typeof(BotwActorScene).GetField("_layers",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(scene)!).Cast<object>();
                            var layer=layers.Single(l=>((HkclPreviewSimulator)l.GetType().GetProperty("Solver")!.GetValue(l)!).WindProfile?.Cloth.Name.Contains("Head_Fin")==true);
                            var old=(HkclPreviewSimulator)layer.GetType().GetProperty("Solver")!.GetValue(layer)!;
                            var data=service.GetParticlePreview(index);
                            BotwActorScene.AddParticlePoseReferences(data,service.GetParticleBoneAttachments(index));
                            BotwActorScene.BindPreviewBoneNames(data,scene.RestModel.Bones);
                            var solver=new HkclPreviewSimulator(data);solver.SetWindProfile(old.WindProfile);
                            layer.GetType().GetProperty("Source")!.SetValue(layer,data);layer.GetType().GetProperty("Solver")!.SetValue(layer,solver);
                        }
                        for(int step=0;step<=original.FrameCount*6+14;step++)scene.Update(clip,step*.5%original.FrameCount,true,1f/60,step==0);
                        models.Add(scene.CurrentModel);
                    }
                });
                view.SetModel(models[stage]);Request();
            }
            catch(Exception ex){Finish(ex.ToString());}
        };
        surface.FrameCaptured+=(pixels,width,height)=> {
            try
            {
                if(pixels.Chunk(4).Count(p=>p[0]>80||p[1]>80||p[2]>80)<1000)throw new Exception("Blank fin render");
                using var bitmap=new SKBitmap(width,height,SKColorType.Rgba8888,SKAlphaType.Unpremul);
                for(int y=0;y<height;y++)Marshal.Copy(pixels,y*width*4,bitmap.GetPixels()+(height-1-y)*bitmap.RowBytes,width*4);
                using var image=SKImage.FromBitmap(bitmap);using var png=image.Encode(SKEncodedImageFormat.Png,100);
                string prefix=Environment.GetEnvironmentVariable("ZORA_FIN_CLIP")??"squat";
                File.WriteAllBytes(Path.Combine(Output,prefix+(stage==0?"-original.png":"-corrected.png")),png.ToArray());
                if(++stage==models.Count){Result=0;Finish(null);return;}
                view.SetModel(models[stage]);Dispatcher.UIThread.Post(Request,DispatcherPriority.Background);
            }
            catch(Exception ex){Finish(ex.ToString());}
        };
        void Request(){surface.CaptureNextFrame=true;surface.RequestNextFrameRendering();}
        void Finish(string? error){timeout.Stop();if(error!=null)Console.Error.WriteLine(error);life.Shutdown(Result);}
        base.OnFrameworkInitializationCompleted();
    }
}
