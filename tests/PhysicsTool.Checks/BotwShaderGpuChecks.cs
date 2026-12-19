using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using HKCLTool;
using PhysicsTool.Desktop.Rendering;
using Silk.NET.OpenGL;
using System.Numerics;

internal sealed class BotwShaderGpuChecks : Application
{
    internal static int Result = 1;
    public override void OnFrameworkInitializationCompleted()
    {
        var lifetime = (IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!;
        var surface = new Surface();
        lifetime.MainWindow = new Window { Width = 160, Height = 160, ShowInTaskbar = false, Content = surface };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(90) };
        timer.Tick += (_, _) => Finish("BotW shader GPU check timed out."); timer.Start();
        surface.Finished += Finish;
        void Finish(string? error)
        {
            timer.Stop(); Result = error == null ? 0 : 1;
            if (error != null) Console.Error.WriteLine(error);
            lifetime.Shutdown(Result);
        }
        base.OnFrameworkInitializationCompleted();
    }
    private sealed class Surface : OpenGlControlBase
    {
        internal event Action<string?>? Finished;
        private bool _done;
        protected override unsafe void OnOpenGlRender(GlInterface context, int framebuffer)
        {
            if (_done) return; _done = true;
            try
            {
                using var gl = GL.GetApi(context.GetProcAddress);
                using var renderer = new ModelGlRenderer(gl, context.Version?.Contains("OpenGL ES") == true);
                gl.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)framebuffer);
                var native = new BotwPreviewMaterial();
                native.Options["uking_albedo_color"] = 100;
                native.Options["uking_enable_normalmap"] = 0;
                native.Parameters["const_color0"] = [1, .1f, .05f, 1];
                var mesh = new VisualModelMesh {
                    Vertices = [-1,-1,0, 0,0,1, 0,0, 3,-1,0, 0,0,1, 1,0, -1,3,0, 0,0,1, 0,1],
                    Indices = [0,1,2], Material = new() { Botw = native }
                };
                var model = new VisualModelData { BoundsMinimum = new(-1,-1,0), BoundsMaximum = new(3,3,0) };
                model.Meshes.Add(mesh);
                byte[] Sample(bool emission = false)
                {
                    renderer.Draw(model, new HashSet<int>(), Matrix4x4.Identity, Vector3.UnitZ, 32, 32, background: Vector3.Zero, emission: emission, brightness: 1);
                    var pixel = new byte[4]; fixed(byte* p = pixel) gl.ReadPixels(8,8,1,1,PixelFormat.Rgba,PixelType.UnsignedByte,p);
                    var error = gl.GetError(); if (error != GLEnum.NoError) throw new Exception("BotW GPU error: " + error);
                    return pixel;
                }
                foreach (int behavior in new[] { 0, 2, 100, 101, 104 })
                {
                    native.Options["uking_material_behave"] = behavior;
                    byte[] red = Sample();
                    if (red.Take(3).Max() < 10) throw new Exception($"BotW behavior {behavior} rendered blank: {string.Join(',',red)}");
                    if (behavior == 104) { Console.WriteLine("PASS: native eye material compiles and renders."); continue; }
                    native.Parameters["const_color0"] = [.05f, .1f, 1, 1];
                    byte[] blue = Sample();
                    if (red.SequenceEqual(blue)) throw new Exception("BotW authored material constants did not affect pixels.");
                    native.Parameters["const_color0"] = [1, .1f, .05f, 1];
                    if (!red.SequenceEqual(Sample())) throw new Exception("BotW material restoration changed pixels.");
                    Console.WriteLine($"PASS: BotW behavior {behavior}, nonblank GPU render, live constants and exact restoration ({string.Join(',',red)}).");
                }
                native.Options["uking_material_behave"] = 0;
                var baseline = Sample();
                int variants = renderer.CompiledMapVariants;
                var animated = native.Parameters["const_color0"];
                (animated[0], animated[2]) = (animated[2], animated[0]);
                if (Sample().SequenceEqual(baseline)) throw new Exception("In-place material animation was missed.");
                (animated[0], animated[2]) = (animated[2], animated[0]);
                if (!Sample().SequenceEqual(baseline) || renderer.CompiledMapVariants != variants)
                    throw new Exception("Restoring a live parameter changed pixels or recompiled the shader.");
                Console.WriteLine("PASS: in-place material updates reuse the linked shader and restore exact pixels.");
                int skinFrame = 0, paletteUpdates = 0;
                model.MapSkins.Add(new(0, [new(mesh, [[0,1],[0,1],[0,1]], [[.5f,.5f],[.5f,.5f],[.5f,.5f]])],
                    Matrix4x4.Identity, _ => skinFrame, frame =>
                    {
                        paletteUpdates++;
                        return [Matrix4x4.Identity, Matrix4x4.CreateTranslation(8 * frame, 0, 0)];
                    }));
                if (!Sample().SequenceEqual(baseline) || !Sample().SequenceEqual(baseline) || paletteUpdates != 1)
                    throw new Exception("Skinning changed the bind pose or resampled an unchanged frame.");
                skinFrame = 1;
                if (Sample().Take(3).Any(v => v != 0)) throw new Exception("Animated vertices did not leave the test pixel.");
                skinFrame = 2;
                renderer.Draw(model, new HashSet<int> { 0 }, Matrix4x4.Identity, Vector3.UnitZ, 32, 32);
                if (paletteUpdates != 2) throw new Exception("Hidden actor still sampled its skeleton.");
                var unanimated = new VisualModelData();
                unanimated.Meshes.Add(mesh);
                model = unanimated;
                if (!Sample().SequenceEqual(baseline)) throw new Exception("Reused VAO retained the previous actor's pose.");
                Console.WriteLine("PASS: GPU skinning, frame reuse, hidden actor and static VAO restoration.");
                native.Options["gsys_alpha_test_enable"] = 1;
                native.Options["gsys_alpha_test_func"] = 6;
                native.Options["uking_transparency_color"] = 104;
                native.Options["uking_transparency_channel"] = 0;
                native.Parameters["gsys_alpha_test_ref_value"] = [.5f];
                native.Parameters["const_value0"] = [0];
                if (Sample().Take(3).Any(v => v > 0)) throw new Exception("Alpha test failed to discard.");
                native.Parameters["const_value0"] = [1];
                if (Sample().Take(3).Max() < 10) throw new Exception("Alpha test discarded opaque material.");
                // Cutouts discard below threshold but must not dim accepted fragments.
                native.Options["gsys_renderstate"] = 1;
                var covered = Sample();
                native.Parameters["const_value0"] = [.25f];
                if (Sample().Take(3).Any(v=>v!=0)) throw new Exception("Mask kept a rejected fragment.");
                native.Parameters["const_value0"] = [.75f];
                if (!Sample().SequenceEqual(covered)) throw new Exception("Mask applied fractional opacity after alpha test.");
                foreach (int mode in new[] { 2, 3 })
                {
                    native.Options["gsys_renderstate"] = mode;
                    var blended = Sample();
                    for (int c=0; c<3; c++)
                        if (Math.Abs(blended[c] - covered[c]*.75f) > 2)
                            throw new Exception($"Render state {mode} lost fractional opacity.");
                }
                native.Options.Remove("gsys_renderstate");
                native.Parameters["const_value0"] = [1];
                Console.WriteLine("PASS: native cutout coverage and translucent/custom alpha blending.");
                native.Options["gsys_alpha_test_enable"] = 0;
                native.Options["uking_albedo_color"] = 0;
                native.Options["uking_texcoord0_srt"] = 0;
                native.Textures[0] = new() { Width = 2, Height = 1, Pixels = [255,0,0,255, 0,0,255,255] };
                mesh.UvSets.Add(new() { Name = "_u0", Coordinates = [.25f,.5f, .25f,.5f, .25f,.5f] });
                mesh.UvSets.Add(new() { Name = "_u1", Coordinates = [.75f,.5f, .75f,.5f, .75f,.5f] });
                renderer.Draw(null, new HashSet<int>(), Matrix4x4.Identity, Vector3.UnitZ, 32, 32);
                var uv0 = Sample();
                native.Options["uking_texcoord0_mapping"] = 1;
                var uv1 = Sample();
                if (uv0[0] <= uv0[2] || uv1[2] <= uv1[0]) throw new Exception("Native UV selection failed.");
                native.Options["uking_texcoord0_mapping"] = 0;
                native.Parameters["tex_srt0"] = [1,0,0,1,.5f,0,0,0];
                var transformed = Sample();
                if (!transformed.SequenceEqual(uv1)) throw new Exception("Native SRT did not match UV1 sampling.");
                native.Parameters["tex_srt0"] = [1,0,0,1,0,0,0,0];
                if (!Sample().SequenceEqual(uv0)) throw new Exception("Native UV restoration changed pixels.");
                Console.WriteLine("PASS: native sampler, UV0/UV1 routing and texture SRT pixel equivalence.");
                native.Options["uking_enable_emission"] = 1;
                native.Options["uking_emission_color"] = 101;
                native.Parameters["const_color1"] = [0,1,0,1];
                if (Sample(true)[1] <= Sample()[1] + 20) throw new Exception("Emission toggle did not change pixels.");
                Console.WriteLine("PASS: native emission toggle changes rendered pixels.");
                native.Options["uking_enable_emission"] = 0;
                native.Options["uking_enable_specular"] = 0;
                native.Options["uking_albedo_color"] = 100;
                float encoded = 128f / 255;
                float linear = MathF.Pow((encoded + .055f) / 1.055f, 2.4f);
                native.Parameters["const_color0"] = [linear, linear, linear, 1];
                var reference = Sample();
                byte[] TextureSample(bool srgb)
                {
                    native.Options["uking_albedo_color"] = 0;
                    native.Textures[0] = new() { Width = 1, Height = 1, Pixels = [128,128,128,255], IsSrgb = srgb };
                    renderer.Draw(null, new HashSet<int>(), Matrix4x4.Identity, Vector3.UnitZ, 32, 32);
                    return Sample();
                }
                var srgbPixel = TextureSample(true);
                var linearPixel = TextureSample(false);
                if (Enumerable.Range(0, 3).Any(i => Math.Abs(srgbPixel[i] - reference[i]) > 2))
                    throw new Exception("sRGB texture does not match its decoded linear material constant.");
                if (linearPixel[0] < srgbPixel[0] + 30)
                    throw new Exception("Linear data texture was incorrectly sRGB-decoded.");
                Console.WriteLine($"PASS: sRGB midgray matches linear reference ({string.Join(',', srgbPixel)}); linear data remains unchanged ({string.Join(',', linearPixel)}).");
                native.Options["uking_albedo_color"] = 0;
                native.Samplers[0] = new(MinLod: 1, MaxLod: 1);
                native.Textures[0] = new() { Width = 2, Height = 2,
                    Pixels = [255,0,0,255,255,0,0,255,255,0,0,255,255,0,0,255], MipPixels = [new byte[] {0,0,255,255}] };
                renderer.Draw(null, new HashSet<int>(), Matrix4x4.Identity, Vector3.UnitZ, 32, 32);
                var authoredMip = Sample();
                if (authoredMip[2] < authoredMip[0] + 30) throw new Exception("Authored mip level was replaced by generated pixels.");
                native.Samplers[0] = new(MinLod: 0, MaxLod: 0);
                renderer.Draw(null, new HashSet<int>(), Matrix4x4.Identity, Vector3.UnitZ, 32, 32);
                var baseMip = Sample();
                if (baseMip[0] < baseMip[2] + 30) throw new Exception("Authored mips changed the base texture.");
                Console.WriteLine("PASS: native mip chain survives GPU upload and LOD selection; base level unchanged.");
                CheckHdr(gl, context.Version?.Contains("OpenGL ES") == true);
                CaptureEdgeChecks.Run(gl, context.Version?.Contains("OpenGL ES") == true);
                CheckGroundContact(gl, context.Version?.Contains("OpenGL ES") == true);
                Dispatcher.UIThread.Post(() => Finished?.Invoke(null));
            }
            catch (Exception e) { Dispatcher.UIThread.Post(() => Finished?.Invoke(e.ToString())); }
        }
        private static unsafe void CheckGroundContact(GL gl,bool es)
        {
            uint destination=(uint)gl.GetInteger(GLEnum.FramebufferBinding);
            using var tile=new SceneRenderTarget(gl);
            using var result=new SceneRenderTarget(gl);
            uint vao=gl.GenVertexArray(), pack=0, blend=0;
            string header=es?"#version 300 es\nprecision highp float; precision highp sampler2D;\n":"#version 150\n";
            string helpers=BotwHdrComposition.LinearColor+"\n"+BotwFieldRenderer.Read("ground_light.glsl");
            uint Program(string fragment)
            {
                uint Shader(ShaderType type,string source)
                {
                    uint sh=gl.CreateShader(type);gl.ShaderSource(sh,header+source);gl.CompileShader(sh);
                    gl.GetShader(sh,ShaderParameterName.CompileStatus,out int ok);
                    if(ok!=0)return sh;
                    string log=gl.GetShaderInfoLog(sh);gl.DeleteShader(sh);throw new Exception(log);
                }
                uint vs=Shader(ShaderType.VertexShader,"void main(){vec2 p=vec2((gl_VertexID<<1)&2,gl_VertexID&2);gl_Position=vec4(p*2.0-1.0,0,1);}");
                uint fs=0,prog=0;
                try {
                    fs=Shader(ShaderType.FragmentShader,helpers+"\n"+fragment);
                    prog=gl.CreateProgram();gl.AttachShader(prog,vs);gl.AttachShader(prog,fs);gl.LinkProgram(prog);
                    gl.GetProgram(prog,ProgramPropertyARB.LinkStatus,out int ok);
                    if(ok==0)throw new Exception(gl.GetProgramInfoLog(prog));return prog;
                } catch {if(prog!=0)gl.DeleteProgram(prog);throw;}
                finally {gl.DeleteShader(vs);if(fs!=0)gl.DeleteShader(fs);}
            }
            try
            {
                gl.BindVertexArray(vao);gl.Viewport(0,0,5,1);gl.Disable(EnableCap.DepthTest);
                gl.Disable(EnableCap.Blend);gl.Disable(EnableCap.CullFace);gl.Disable(EnableCap.ScissorTest);
                tile.Bind(5,1,true,true,fullPrecision:true);
                pack=Program("""
                    out vec4 pixel;
                    void main(){
                        int x=int(gl_FragCoord.x);
                        float d=x==0?1.0:x==2?0.0:x==3?0.6:1.0/6.0;
                        pixel=ptPackTile(vec3(0,1,0),vec3(x==4?-1.0:1.0,0,0),0.25,x==2?15.0:4.0,d);
                    }
                    """);
                gl.UseProgram(pack);gl.DrawArrays(PrimitiveType.Triangles,0,3);
                result.Bind(5,1,true,true,fullPrecision:true);
                blend=Program("""
                    #define PT_GROUND_MATERIAL 1
                    struct SurfaceData { vec3 albedo,N,V; float NdotV,NdotV1; };
                    struct Ctx {mat3 cView,cViewInv;}; Ctx context;
                    vec3 MulRowsDir(mat3 m,vec3 n){return m*n;}
                    float Saturate(float x){return clamp(x,0.0,1.0);}
                    """+"\n"+BotwFieldRenderer.Read("ground_material.glsl")+"\n"+"""
                    out vec4 pixel;
                    void main(){
                        context.cView=mat3(1);context.cViewInv=mat3(1);
                        SurfaceData s;s.albedo=vec3(1,0,0);s.N=vec3(0,0,1);s.V=-s.N;
                        ptBlendGround(s);pixel=vec4(s.albedo.r,s.N.x,s.N.z,ptHasContact?1:0);
                    }
                    """);
                gl.UseProgram(blend);
                gl.ActiveTexture(TextureUnit.Texture0);gl.BindTexture(TextureTarget.Texture2D,tile.ColorTexture);
                gl.Uniform1(gl.GetUniformLocation(blend,"ptTileSurface"),0);
                gl.Uniform4(gl.GetUniformLocation(blend,"ptGroundProjection"),-2f,-1f,1f,1f);
                gl.DrawArrays(PrimitiveType.Triangles,0,3);
                float[] pixels=new float[5*4];
                fixed(float* ptr=pixels)gl.ReadPixels(0,0,5,1,PixelFormat.Rgba,PixelType.Float,ptr);
                for(int i=0;i<5;i++){
                    var actual=new Vector4(pixels[i*4],pixels[i*4+1],pixels[i*4+2],pixels[i*4+3]);
                    var expected=i is 1 or 4?new Vector4(.5f,i==1?.7071f:-.7071f,.7071f,1):new Vector4(1,0,1,0);
                    if(!(Vector4.Distance(actual,expected)<.003f))throw new Exception($"Terrain material sample {i}: expected {expected}, got {actual}");
                }
                Console.WriteLine("PASS: terrain and cliff albedo and signed normals blend before lighting; missing, occluded and fully covered samples bypass the contact shader.");
            }
            finally {
                gl.BindFramebuffer(FramebufferTarget.Framebuffer,destination);gl.UseProgram(0);
                gl.BindVertexArray(0);gl.DeleteVertexArray(vao);if(pack!=0)gl.DeleteProgram(pack);if(blend!=0)gl.DeleteProgram(blend);
            }
        }
        private static unsafe void CheckHdr(GL gl,bool es)
        {
            uint destination=(uint)gl.GetInteger(GLEnum.FramebufferBinding);
            using var hdr=new BotwHdrComposition(gl,es);
            using var snapshot=new SceneRenderTarget(gl);
            using var output=new SceneRenderTarget(gl);
            try
            {
                output.Bind(32,32,true);
                uint display=(uint)gl.GetInteger(GLEnum.FramebufferBinding);
                hdr.Begin(32,32);
                gl.Disable(EnableCap.ScissorTest);gl.ColorMask(true,true,true,true);
                gl.ClearColor(8,2,.25f,1);gl.Clear(ClearBufferMask.ColorBufferBit);
                snapshot.CopyFromCurrent(32,32,hdr:true);
                snapshot.Bind(32,32,true,true);
                var radiance=new float[4];
                fixed(float* p=radiance)gl.ReadPixels(8,8,1,1,PixelFormat.Rgba,PixelType.Float,p);
                if(Math.Abs(radiance[0]-8)>.01f || Math.Abs(radiance[1]-2)>.01f || Math.Abs(radiance[2]-.25f)>.001f)
                    throw new Exception("HDR scene snapshot clipped radiance: "+string.Join(',',radiance));
                hdr.Begin(32,32);
                gl.Enable(EnableCap.ScissorTest);gl.Scissor(16,0,16,32);
                gl.ClearColor(0,0,0,1);gl.Clear(ClearBufferMask.ColorBufferBit);
                hdr.Present(display,32,32);
                var pixel=new byte[4];
                fixed(byte* p=pixel)gl.ReadPixels(15,8,1,1,PixelFormat.Rgba,PixelType.UnsignedByte,p);
                double y=8*.2989000082+2*.5866000056+.25*.1143999994,t=1-Math.Exp(-y);
                double[] input=[8,2,.25];
                for(int i=0;i<3;i++)
                {
                    double c=Math.Clamp(input[i]*t/y*(1-t*t)+(1-Math.Exp(-input[i]))*t*t,0,1);
                    double encoded=c<=.0031308?12.92*c:1.055*Math.Pow(c,1/2.4)-.055;
                    if(Math.Abs(pixel[i]-encoded*255)>2)throw new Exception("Native HDR tone-map mismatch: "+string.Join(',',pixel));
                }
                fixed(byte* p=pixel)gl.ReadPixels(16,8,1,1,PixelFormat.Rgba,PixelType.UnsignedByte,p);
                if(pixel.Take(3).Any(c=>c!=0))throw new Exception("HDR resolve spread emission into a neighbouring pixel.");
                if(gl.GetError()!=GLEnum.NoError)throw new Exception("HDR composition produced an OpenGL error.");
                Console.WriteLine("PASS: HDR snapshots preserve values above one; native tone-map matches CPU reference; no resolve halo.");
            }
            finally{gl.Disable(EnableCap.ScissorTest);gl.BindFramebuffer(FramebufferTarget.Framebuffer,destination);}
        }
    }
}
