using Silk.NET.OpenGL;

namespace PhysicsTool.Desktop.Rendering;

// Keep scene radiance intact until all opaque, refractive and blended draws finish.
internal sealed class BotwHdrComposition(GL gl, bool es) : IDisposable
{
    private readonly SceneRenderTarget _scene = new(gl);
    private uint _program, _vao;
    internal const string LinearColor = """
        vec3 ptLinearColor(vec3 c) {
            c=max(c,vec3(0));
            return mix(c/12.92,pow((c+0.055)/1.055,vec3(2.4)),step(vec3(0.04045),c));
        }
        """;
    internal const string ToneMap = """
        vec3 ptToneMap(vec3 c) {
            c=max(c,vec3(0));
            // Original hdr_compose (37040a485a29d54e), not the Clarity override.
            float y=dot(c,vec3(0.2989000082,0.5866000056,0.1143999994));
            float t=1.0-exp(-y);
            vec3 luminanceMapped=c*(y>0.00001?t/y:1.0);
            return clamp(mix(luminanceMapped,1.0-exp(-c),t*t),0.0,1.0);
        }
        """;

    internal void Begin(int width, int height) => _scene.Bind(width,height,true,true);
    internal void Present(uint destination, int width, int height)
    {
        EnsureProgram();
        gl.BindFramebuffer(FramebufferTarget.Framebuffer,destination);
        gl.Viewport(0,0,(uint)width,(uint)height);
        gl.Disable(EnableCap.ScissorTest); gl.Disable(EnableCap.DepthTest);
        gl.Disable(EnableCap.Blend); gl.Disable(EnableCap.CullFace);
        gl.DepthMask(false); gl.ColorMask(true,true,true,true);
        gl.UseProgram(_program);
        gl.ActiveTexture(TextureUnit.Texture0); gl.BindTexture(TextureTarget.Texture2D,_scene.ColorTexture);
        gl.Uniform1(gl.GetUniformLocation(_program,"sceneColor"),0);
        gl.BindVertexArray(_vao); gl.DrawArrays(PrimitiveType.Triangles,0,3);
        gl.BindVertexArray(0); gl.UseProgram(0); gl.DepthMask(true);
    }
    private void EnsureProgram()
    {
        if(_program!=0)return;
        string header=es?"#version 300 es\nprecision highp float;\n":"#version 150\n";
        uint Compile(ShaderType type,string text)
        {
            uint shader=gl.CreateShader(type); gl.ShaderSource(shader,header+text); gl.CompileShader(shader);
            gl.GetShader(shader,ShaderParameterName.CompileStatus,out int ok);
            if(ok!=0)return shader;
            string log=gl.GetShaderInfoLog(shader); gl.DeleteShader(shader);
            throw new InvalidOperationException("Map HDR composition: "+log);
        }
        uint vs=Compile(ShaderType.VertexShader,"""
            void main(){vec2 p=vec2((gl_VertexID<<1)&2,gl_VertexID&2);gl_Position=vec4(p*2.0-1.0,0.0,1.0);}
            """),fs=0,program=0;
        try
        {
            fs=Compile(ShaderType.FragmentShader,ToneMap+"""
                uniform sampler2D sceneColor;
                out vec4 color;
                void main(){
                    color=texelFetch(sceneColor,ivec2(gl_FragCoord.xy),0);
                    vec3 c=ptToneMap(color.rgb);
                    color.rgb=mix(12.92*c,1.055*pow(c,vec3(1.0/2.4))-0.055,step(vec3(0.0031308),c));
                }
                """);
            program=gl.CreateProgram();gl.AttachShader(program,vs);gl.AttachShader(program,fs);gl.LinkProgram(program);
            gl.GetProgram(program,ProgramPropertyARB.LinkStatus,out int ok);
            if(ok==0)throw new InvalidOperationException("Map HDR composition: "+gl.GetProgramInfoLog(program));
            _vao=gl.GenVertexArray();_program=program;
        }
        catch{if(program!=0)gl.DeleteProgram(program);throw;}
        finally{gl.DeleteShader(vs);if(fs!=0)gl.DeleteShader(fs);}
    }
    public void Dispose()
    {
        _scene.Dispose();if(_program!=0)gl.DeleteProgram(_program);if(_vao!=0)gl.DeleteVertexArray(_vao);
    }
}
