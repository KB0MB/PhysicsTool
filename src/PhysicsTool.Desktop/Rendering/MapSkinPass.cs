using System.Numerics;
using HKCLTool;
using Silk.NET.OpenGL;

namespace PhysicsTool.Desktop.Rendering;

// Transform feedback lets the native, fallback, wire and shadow shaders consume the same pose.
internal sealed unsafe class MapSkinPass : IDisposable
{
    private readonly GL gl;
    private readonly uint program, texture;
    private readonly int placement, normals;
    private int paletteHeight;
    internal sealed record Part(uint Input, uint Bind, uint Output, uint Count);
    private readonly Dictionary<int, Part> parts = new();
    private readonly Dictionary<int, int> frames = new();
    internal IReadOnlyDictionary<int, Part> Parts => parts;

    internal MapSkinPass(GL gl, bool es, Func<ShaderType, string, uint> compile)
    {
        this.gl = gl;
        string header = es ? "#version 300 es\nprecision highp float;\nprecision highp int;\nprecision highp sampler2D;\n" : "#version 150\n";
        uint vs = compile(ShaderType.VertexShader, header + """
            uniform sampler2D palette;
            uniform mat4 placement, normals;
            in vec3 pos, normal, offset;
            in vec4 tangent, bones0, bones1, weights0, weights1;
            out vec3 worldPos, worldNormal, shadowPos;
            out vec4 worldTangent;
            mat4 bone(float id) {
                int y = int(id);
                return mat4(texelFetch(palette,ivec2(0,y),0),texelFetch(palette,ivec2(1,y),0),
                            texelFetch(palette,ivec2(2,y),0),texelFetch(palette,ivec2(3,y),0));
            }
            vec3 unit(vec3 v) { return dot(v,v)>1e-12 ? normalize(v) : vec3(0,1,0); }
            void main() {
                mat4 m=mat4(0);
                for(int i=0;i<4;i++){
                    if(weights0[i]!=0.0) m+=weights0[i]*bone(bones0[i]);
                    if(weights1[i]!=0.0) m+=weights1[i]*bone(bones1[i]);
                }
                vec3 p=(m*vec4(pos,1)).xyz;
                worldPos=(placement*vec4(p,1)).xyz;
                shadowPos=worldPos+mat3(placement)*mat3(m)*offset;
                vec3 n=unit(mat3(m)*normal);
                vec3 t=mat3(m)*tangent.xyz;
                t=unit(t-n*dot(n,t));
                float signB=dot(cross(n,t),mat3(m)*(cross(normal,tangent.xyz)*tangent.w))<0.0?-1.0:1.0;
                worldNormal=unit(mat3(normals)*n);
                t=mat3(placement)*t;
                worldTangent=vec4(unit(t-worldNormal*dot(worldNormal,t)),signB*sign(determinant(mat3(placement))));
                gl_Position=vec4(worldPos,1);
            }
            """);
        uint fs = 0;
        program = gl.CreateProgram();
        try
        {
            fs = compile(ShaderType.FragmentShader, header + "out vec4 color; void main(){color=vec4(0);}");
            gl.AttachShader(program, vs); gl.AttachShader(program, fs);
            string[] inputs = ["pos","normal","tangent","offset","bones0","bones1","weights0","weights1"];
            for (uint i = 0; i < inputs.Length; i++) gl.BindAttribLocation(program, i, inputs[i]);
            gl.TransformFeedbackVaryings(program, 4, new string[] {"worldPos","worldNormal","worldTangent","shadowPos"}, TransformFeedbackBufferMode.InterleavedAttribs);
            gl.LinkProgram(program); gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out int ok);
            if (ok == 0) throw new InvalidOperationException("Map skinning: " + gl.GetProgramInfoLog(program));
        }
        catch { gl.DeleteProgram(program); throw; }
        finally { gl.DeleteShader(vs); if (fs != 0) gl.DeleteShader(fs); }
        placement = gl.GetUniformLocation(program, "placement"); normals = gl.GetUniformLocation(program, "normals");
        texture = gl.GenTexture();
    }

    private Part Upload(MapSkinPart part)
    {
        var mesh = part.BindMesh;
        var packed = ModelVertices.Build(mesh);
        int count = mesh.Vertices.Length / 8, stride = packed.Length / count;
        var bind = new float[count * 29];
        for (int i = 0; i < count; i++)
        {
            int k = i * 29;
            Array.Copy(packed, i*stride, bind, k, 6);
            Array.Copy(packed, i*stride+16, bind, k+6, 4);
            if (mesh.ShadowOffsets.Length != 0)
            {
                var o = mesh.ShadowOffsets[i]; bind[k+10]=o.X; bind[k+11]=o.Y; bind[k+12]=o.Z;
            }
            for (int j=0; j<part.Bones[i].Length; j++)
            {
                bind[k+13+j]=part.Bones[i][j]; bind[k+21+j]=part.Weights[i][j];
            }
        }
        var p = new Part(gl.GenVertexArray(), gl.GenBuffer(), gl.GenBuffer(), (uint)count);
        gl.BindVertexArray(p.Input); gl.BindBuffer(BufferTargetARB.ArrayBuffer, p.Bind);
        fixed (float* ptr = bind) gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(bind.Length*4),ptr,BufferUsageARB.StaticDraw);
        int[] widths=[3,3,4,3,4,4,4,4]; int off=0;
        for(uint i=0;i<widths.Length;i++)
        {
            gl.VertexAttribPointer(i,widths[i],VertexAttribPointerType.Float,false,29*4,(void*)(off*4));
            gl.EnableVertexAttribArray(i); off+=widths[i];
        }
        gl.BindBuffer(BufferTargetARB.ArrayBuffer,p.Output);
        gl.BufferData(BufferTargetARB.ArrayBuffer,(nuint)(count*52),null,BufferUsageARB.DynamicCopy);
        return p;
    }

    internal void Update(MapSkinLoop loop, double seconds, ISet<int> hidden, Func<int,uint> vao)
    {
        if (hidden.Contains(loop.First))
        {
            int i = 1;
            while (i < loop.Parts.Length && hidden.Contains(loop.First + i)) i++;
            if (i == loop.Parts.Length) return;
        }
        int frame = loop.FrameAt(seconds);
        if (frames.TryGetValue(loop.First,out int last) && last==frame) return;
        var palette = loop.Palette(frame);
        var transform = loop.Placement;
        if (!Matrix4x4.Invert(transform,out var inverse)) return;
        var n = Matrix4x4.Transpose(inverse);
        gl.UseProgram(program);
        gl.UniformMatrix4(placement,1,false,(float*)&transform);
        gl.UniformMatrix4(normals,1,false,(float*)&n);
        int previousUnit=gl.GetInteger(GLEnum.ActiveTexture);
        gl.ActiveTexture(TextureUnit.Texture0);
        uint previousTexture=(uint)gl.GetInteger(GLEnum.TextureBinding2D);
        gl.BindTexture(TextureTarget.Texture2D,texture);
        fixed(Matrix4x4* ptr=palette)
        {
            if(paletteHeight!=palette.Length)
            {
                gl.TexImage2D(TextureTarget.Texture2D,0,InternalFormat.Rgba32f,4,(uint)palette.Length,0,PixelFormat.Rgba,PixelType.Float,ptr);
                gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureMinFilter,(int)GLEnum.Nearest);
                gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureMagFilter,(int)GLEnum.Nearest);
                paletteHeight=palette.Length;
            }
            else gl.TexSubImage2D(TextureTarget.Texture2D,0,0,0,4,(uint)palette.Length,PixelFormat.Rgba,PixelType.Float,ptr);
        }
        gl.Enable(EnableCap.RasterizerDiscard);
        try
        {
            for(int i=0;i<loop.Parts.Length;i++)
            {
                if (loop.Parts[i].BindMesh.Vertices.Length == 0) continue;
                int index=loop.First+i;
                if (!parts.TryGetValue(index,out var part))
                {
                    parts.Add(index,part=Upload(loop.Parts[i]));
                    gl.BindVertexArray(vao(index)); gl.BindBuffer(BufferTargetARB.ArrayBuffer,part.Output);
                    gl.VertexAttribPointer(0,3,VertexAttribPointerType.Float,false,52,null);
                    gl.VertexAttribPointer(1,3,VertexAttribPointerType.Float,false,52,(void*)12);
                    gl.VertexAttribPointer(7,4,VertexAttribPointerType.Float,false,52,(void*)24);
                }
                gl.BindVertexArray(part.Input);
                gl.BindBufferBase(BufferTargetARB.TransformFeedbackBuffer,0,part.Output);
                gl.BeginTransformFeedback(PrimitiveType.Points);
                gl.DrawArrays(PrimitiveType.Points,0,part.Count);
                gl.EndTransformFeedback();
            }
            frames[loop.First]=frame;
        }
        finally
        {
            gl.BindBufferBase(BufferTargetARB.TransformFeedbackBuffer,0,0);
            gl.Disable(EnableCap.RasterizerDiscard); gl.BindVertexArray(0); gl.UseProgram(0);
            gl.BindTexture(TextureTarget.Texture2D,previousTexture); gl.ActiveTexture((TextureUnit)previousUnit);
        }
    }

    public void Dispose()
    {
        foreach(var p in parts.Values){gl.DeleteVertexArray(p.Input);gl.DeleteBuffer(p.Bind);gl.DeleteBuffer(p.Output);}
        gl.DeleteTexture(texture);gl.DeleteProgram(program);
    }
}
