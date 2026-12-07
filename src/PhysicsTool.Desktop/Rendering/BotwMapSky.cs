using System.Numerics;
using Silk.NET.OpenGL;

namespace PhysicsTool.Desktop.Rendering;

// Daylight preview using Ice Spear's water sky palette, not a weather simulation.
internal sealed unsafe class BotwMapSky(GL gl, bool es) : IDisposable
{
    internal static readonly Vector3 Sun = Vector3.Normalize(new(.3f, .7f, .6f));
    internal static readonly BotwLightingEnvironment Lighting =
        new("Field daylight", new(.65f,.63f,.60f), new(.65f,.63f,.60f), new(.3f,.32f,.36f), new(.18f));
    private uint _program, _vao, _cube, _analyzed;
    private Vector3? _roomBounce;
    internal void SetRoomBounce(Vector3? value)
    {
        if (_roomBounce == value) return;
        _roomBounce = value;
        if (_cube != 0) gl.DeleteTexture(_cube);
        if (_analyzed != 0) gl.DeleteTexture(_analyzed);
        _cube = _analyzed = 0;
    }
    internal static Vector3 Color(Vector3 ray)
    {
        float t = Math.Clamp(ray.Y / .85f, 0, 1); t = t*t*(3-2*t);
        return Vector3.Lerp(new(.53f,.66f,.70f), new(.19f,.39f,.53f), t);
    }
    private static Vector3 Linear(Vector3 value) => new(Channel(value.X),Channel(value.Y),Channel(value.Z));
    private static float Channel(float x) => x <= .04045f ? x/12.92f : MathF.Pow((x+.055f)/1.055f,2.4f);
    internal uint Cube
    {
        get
        {
            if (_cube != 0) return _cube;
            _cube=gl.GenTexture(); gl.BindTexture(TextureTarget.TextureCubeMap,_cube);
            const int size=32;
            var pixels=new float[size*size*4];
            for(int face=0;face<6;face++)
            {
                for(int y=0;y<size;y++)for(int x=0;x<size;x++)
                {
                    float u=2*(x+.5f)/size-1,v=2*(y+.5f)/size-1;
                    var ray=Vector3.Normalize(face switch {
                        0=>new Vector3(1,-v,-u),1=>new Vector3(-1,-v,u),
                        2=>new Vector3(u,1,v),3=>new Vector3(u,-1,-v),
                        4=>new Vector3(u,-v,1),_=>new Vector3(-u,-v,-1) });
                    var color=_roomBounce ?? (ray.Y>=0 ? Linear(Color(ray)) : Vector3.Lerp(Linear(Color(ray)),Lighting.Ground,Math.Clamp(-ray.Y,0,1)));
                    int p=(y*size+x)*4;pixels[p]=color.X;pixels[p+1]=color.Y;pixels[p+2]=color.Z;pixels[p+3]=1;
                }
                fixed(float* p=pixels)gl.TexImage2D(TextureTarget.TextureCubeMapPositiveX+face,0,InternalFormat.Rgba16f,size,size,0,PixelFormat.Rgba,PixelType.Float,p);
            }
            gl.TexParameter(TextureTarget.TextureCubeMap,TextureParameterName.TextureMinFilter,(int)GLEnum.LinearMipmapLinear);
            gl.TexParameter(TextureTarget.TextureCubeMap,TextureParameterName.TextureMagFilter,(int)GLEnum.Linear);
            foreach(var wrap in new[]{TextureParameterName.TextureWrapS,TextureParameterName.TextureWrapT,TextureParameterName.TextureWrapR})
                gl.TexParameter(TextureTarget.TextureCubeMap,wrap,(int)GLEnum.ClampToEdge);
            gl.GenerateMipmap(TextureTarget.TextureCubeMap);
            return _cube;
        }
    }
    internal uint Analyzed
    {
        get
        {
            if(_analyzed!=0)return _analyzed;
            _analyzed=gl.GenTexture();gl.BindTexture(TextureTarget.Texture2D,_analyzed);
            var pixels=new float[12*4];
            for(int i=0;i<12;i++)
            {
                // Slots zero/one control analysis; remaining slots are irradiance.
                var c=i<2?Vector3.One:(_roomBounce ?? (Lighting.Sky+Lighting.Ground)*.5f);
                pixels[i*4]=c.X;pixels[i*4+1]=c.Y;pixels[i*4+2]=c.Z;pixels[i*4+3]=1;
            }
            fixed(float* p=pixels)gl.TexImage2D(TextureTarget.Texture2D,0,InternalFormat.Rgba16f,12,1,0,PixelFormat.Rgba,PixelType.Float,p);
            gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureMinFilter,(int)GLEnum.Linear);
            gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureMagFilter,(int)GLEnum.Linear);
            gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureWrapS,(int)GLEnum.ClampToEdge);
            gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureWrapT,(int)GLEnum.ClampToEdge);
            return _analyzed;
        }
    }
    internal void Draw(Matrix4x4 camera,Vector3 eye,uint sunTexture,float sunIntensity)
    {
        if(!Matrix4x4.Invert(camera,out var inverse))return;
        if(_program==0)
        {
            string header=es?"#version 300 es\nprecision highp float;\n":"#version 330 core\n";
            uint Compile(ShaderType type,string source)
            {
                uint shader=gl.CreateShader(type);gl.ShaderSource(shader,header+source);gl.CompileShader(shader);
                gl.GetShader(shader,ShaderParameterName.CompileStatus,out int ok);
                if(ok!=0)return shader;
                string error=gl.GetShaderInfoLog(shader);gl.DeleteShader(shader);throw new InvalidOperationException("Map sky: "+error);
            }
            uint vertex=Compile(ShaderType.VertexShader,"""
                out vec2 clip;
                void main(){clip=vec2((gl_VertexID<<1)&2,gl_VertexID&2)*2.0-1.0;gl_Position=vec4(clip,1.0,1.0);}
                """);
            uint fragment=0,program=0;
            try
            {
                fragment=Compile(ShaderType.FragmentShader,BotwHdrComposition.LinearColor+"""
                    in vec2 clip;out vec4 color;
                    uniform mat4 inverseCamera;uniform vec3 eye;
                    uniform sampler2D sunImage;
                    uniform vec3 sunDirection;
                    uniform float sunIntensity;
                    void main(){
                        vec4 p=inverseCamera*vec4(clip,0.5,1.0);
                        vec3 ray=normalize(p.xyz/p.w-eye);
                        color=vec4(ptLinearColor(mix(vec3(0.53,0.66,0.70),vec3(0.19,0.39,0.53),smoothstep(0.0,0.85,ray.y))),1.0);
                        vec3 right=normalize(cross(vec3(0,1,0),sunDirection));
                        vec3 up=cross(sunDirection,right);
                        float forward=dot(ray,sunDirection);
                        vec2 uv=vec2(dot(ray,right),dot(ray,up))/max(forward,0.001)/0.08+0.5;
                        if(sunIntensity>0.0 && forward>0.0 && all(greaterThanEqual(uv,vec2(0))) && all(lessThanEqual(uv,vec2(1)))) {
                            vec4 sun=texture(sunImage,uv);
                            // Obj_Sun_A's native material uses source-alpha/additive blending.
                            color.rgb+=sun.rgb*sun.a*sunIntensity;
                        }
                    }
                    """);
                program=gl.CreateProgram();gl.AttachShader(program,vertex);gl.AttachShader(program,fragment);gl.LinkProgram(program);
                gl.GetProgram(program,ProgramPropertyARB.LinkStatus,out int ok);
                if(ok==0)throw new InvalidOperationException("Map sky: "+gl.GetProgramInfoLog(program));
                _program=program;_vao=gl.GenVertexArray();
            }
            catch{if(program!=0)gl.DeleteProgram(program);throw;}
            finally{gl.DeleteShader(vertex);if(fragment!=0)gl.DeleteShader(fragment);}
        }
        gl.Disable(EnableCap.DepthTest);gl.Disable(EnableCap.Blend);gl.Disable(EnableCap.CullFace);gl.DepthMask(false);
        gl.UseProgram(_program);gl.UniformMatrix4(gl.GetUniformLocation(_program,"inverseCamera"),1,false,(float*)&inverse);
        gl.Uniform3(gl.GetUniformLocation(_program,"eye"),eye.X,eye.Y,eye.Z);
        gl.Uniform3(gl.GetUniformLocation(_program,"sunDirection"),Sun.X,Sun.Y,Sun.Z);
        gl.Uniform1(gl.GetUniformLocation(_program,"sunIntensity"),sunTexture==0?0f:Math.Max(0,sunIntensity));
        gl.ActiveTexture(TextureUnit.Texture0);gl.BindTexture(TextureTarget.Texture2D,sunTexture);
        gl.Uniform1(gl.GetUniformLocation(_program,"sunImage"),0);
        gl.BindVertexArray(_vao);gl.DrawArrays(PrimitiveType.Triangles,0,3);
        gl.BindVertexArray(0);gl.DepthMask(true);
    }
    public void Dispose()
    {
        if(_program!=0)gl.DeleteProgram(_program);if(_vao!=0)gl.DeleteVertexArray(_vao);
        if(_cube!=0)gl.DeleteTexture(_cube);if(_analyzed!=0)gl.DeleteTexture(_analyzed);
    }
}
