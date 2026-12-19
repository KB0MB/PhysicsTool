using HKCLTool;
using Silk.NET.OpenGL;
using System.Numerics;
using System.Reflection;
using System.Text.RegularExpressions;

namespace PhysicsTool.Desktop.Rendering;

internal sealed unsafe class BotwFieldRenderer(GL gl,bool es) : IDisposable
{
    private readonly Dictionary<bool,uint> _programs=new();
    private readonly Dictionary<(uint,string),int> _locations=new();
    private readonly Dictionary<BotwTerrainArray,uint> _arrays=new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<byte[],uint> _grids=new(ReferenceEqualityComparer.Instance);
    private SceneRenderTarget? _scene;
    internal SceneRenderTarget? Scene => _scene;
    private SceneRenderTarget? _terrain;
    internal SceneRenderTarget Terrain => _terrain ??= new(gl);

    internal void CaptureTerrain(int width, int height, Action draw)
    {
        uint source=(uint)gl.GetInteger(GLEnum.FramebufferBinding);
        try
        {
            Terrain.Bind(width,height,true,true,fullPrecision:true);
            gl.DepthMask(true); gl.ClearColor(0,0,0,1);
            gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
            draw();
        }
        finally { gl.BindFramebuffer(FramebufferTarget.Framebuffer,source); }
    }
    private BotwTerrainSurface? _configuredSurface;
    private uint _program;
    private uint _linearAlbedo;
    internal uint Detail(BotwTerrainSurface surface) => surface.Detail is {} detail ? ArrayTexture(detail) : 0;
    internal uint Albedo(BotwTerrainSurface surface)
    {
        if(_linearAlbedo!=0)return _linearAlbedo;
        var a=surface.Albedo;
        _linearAlbedo=gl.GenTexture();gl.BindTexture(TextureTarget.Texture2DArray,_linearAlbedo);
        gl.PixelStore(PixelStoreParameter.UnpackAlignment,1);
        if(a.Mips.Count==0 && es)
        {
            // GLES can sample SRGB8 but cannot generate mips for it. Use the
            // color-renderable format only when there is no authored chain.
            gl.TexImage3D(TextureTarget.Texture2DArray,0,(int)InternalFormat.Srgb8Alpha8,(uint)a.Width,(uint)a.Height,(uint)a.Layers,0,PixelFormat.Rgba,PixelType.UnsignedByte,null);
            var rgba=new byte[checked(a.Width*a.Height*4)];
            fixed(byte* p=rgba) for(int z=0,src=0;z<a.Layers;z++)
            {
                for(int dst=0;dst<rgba.Length;dst+=4)
                {
                    rgba[dst]=a.Pixels[src++];rgba[dst+1]=a.Pixels[src++];rgba[dst+2]=a.Pixels[src++];rgba[dst+3]=255;
                }
                gl.TexSubImage3D(TextureTarget.Texture2DArray,0,0,0,z,(uint)a.Width,(uint)a.Height,1,PixelFormat.Rgba,PixelType.UnsignedByte,p);
            }
        }
        else fixed(byte* p=a.Pixels)gl.TexImage3D(TextureTarget.Texture2DArray,0,(int)InternalFormat.Srgb8,(uint)a.Width,(uint)a.Height,(uint)a.Layers,0,PixelFormat.Rgb,PixelType.UnsignedByte,p);
        gl.TexParameter(TextureTarget.Texture2DArray,TextureParameterName.TextureMinFilter,(int)GLEnum.LinearMipmapLinear);
        gl.TexParameter(TextureTarget.Texture2DArray,TextureParameterName.TextureMagFilter,(int)GLEnum.Linear);
        gl.TexParameter(TextureTarget.Texture2DArray,TextureParameterName.TextureWrapS,(int)GLEnum.Repeat);
        gl.TexParameter(TextureTarget.Texture2DArray,TextureParameterName.TextureWrapT,(int)GLEnum.Repeat);
        UploadMips(a, InternalFormat.Srgb8, PixelFormat.Rgb);return _linearAlbedo;
    }
    internal uint SceneDepthTexture => _scene?.DepthTexture ?? 0;
    internal void Snapshot(int width,int height,bool copyDepth=true) => (_scene??=new(gl)).CopyFromCurrent(width,height,copyDepth,hdr:true);
    internal static string Read(string name)
    {
        var assembly=Assembly.GetExecutingAssembly();
        using var stream=assembly.GetManifestResourceStream(assembly.GetManifestResourceNames().Single(n=>n.EndsWith("BotwField."+name,StringComparison.Ordinal)))!;
        using var reader=new StreamReader(stream);return reader.ReadToEnd();
    }
    private uint Program(bool water)
    {
        if(_programs.TryGetValue(water,out var found))return found;
        string header=es?"#version 300 es\nprecision highp float;\nprecision highp int;\n":"#version 330 core\n";
        uint Compile(ShaderType type,string text)
        {
            if(!es)text=Regex.Replace(text,@"precision\s+\w+\s+\w+\s*;","").Replace("highp ","");
            uint shader=gl.CreateShader(type);gl.ShaderSource(shader,header+text);gl.CompileShader(shader);gl.GetShader(shader,ShaderParameterName.CompileStatus,out int ok);
            if(ok!=0)return shader;string log=gl.GetShaderInfoLog(shader);gl.DeleteShader(shader);throw new InvalidOperationException("Ice Spear field shader: "+log);
        }
        uint vs=Compile(ShaderType.VertexShader,Read("field.vert")),fs=0,program=0;
        try
        {
            string fragment=Read(water?"water.frag":"terrain.frag");
            if (water) fragment = "#define PT_POOL\n" + ModelGlRenderer.Source("TotkFieldLight.glsl",es) + "\n" + fragment;
            string terrainLight=water ? "" : "\n#define fma(a,b,c) ((a)*(b)+(c))\n"+BotwShaderSource.Read("Common.glsl")
                +"\n"+Read("terrain_lighting.glsl").Replace("#include \"Lighting.glsl\"",BotwShaderSource.Read("Lighting.glsl"))+"\n";
            fs=Compile(ShaderType.FragmentShader,"uniform vec3 cameraPosition;\nuniform mat4 viewMatrix;\nuniform float sunIntensity;\nlayout(location=0) out vec4 fragmentColor;\n"+BotwHdrComposition.LinearColor+(water?Read("scene_sampling.glsl"):Read("ground_light.glsl"))+terrainLight+fragment);
            program=gl.CreateProgram();gl.AttachShader(program,vs);gl.AttachShader(program,fs);gl.LinkProgram(program);gl.GetProgram(program,ProgramPropertyARB.LinkStatus,out int ok);
            if(ok==0)throw new InvalidOperationException(gl.GetProgramInfoLog(program));
            _programs[water]=program;return program;
        }
        catch{if(program!=0)gl.DeleteProgram(program);throw;}
        finally{gl.DeleteShader(vs);if(fs!=0)gl.DeleteShader(fs);}
    }
    private int L(string name)
    {if(!_locations.TryGetValue((_program,name),out int loc))_locations[(_program,name)]=loc=gl.GetUniformLocation(_program,name);return loc;}
    private void M(string name,Matrix4x4 matrix)=>gl.UniformMatrix4(L(name),1,false,(float*)&matrix);
    private void V(string name,Vector3 vector)=>gl.Uniform3(L(name),vector.X,vector.Y,vector.Z);
    private void Texture(string name,int unit,uint id,TextureTarget target=TextureTarget.Texture2D)
    {gl.ActiveTexture(TextureUnit.Texture0+unit);gl.BindTexture(target,id);gl.Uniform1(L(name),unit);}
    internal void Bind(BotwFieldMaterial material,Matrix4x4 camera,Matrix4x4 view,Vector3 eye,int width,int height,float time,BotwMapSky sky, Vector3 sun, Vector3 directColor,float exposure,float directIntensity = 1,Matrix4x4? actualProjection = null,bool terrainContact = false,bool captureTerrain = false,uint lavaEmission = 0,uint lavaNormal = 0,bool selected = false, IconShadowMap? shadow = null,bool skyPool = false,bool coldPool = false)
    {
        Matrix4x4.Invert(view,out var inverseView);var projection=actualProjection??inverseView*camera;
        _program=Program(material.Water);gl.UseProgram(_program);M("fieldProjection",projection);M("viewMatrix",view);V("cameraPosition",eye);
        gl.Uniform1(L("sunIntensity"),directIntensity);
        if(material.Water)
        {
            gl.Uniform1(L("displaySrgb"),material.DisplaySrgb?1:0);
            gl.Uniform1(L("skyPool"),skyPool && material.DisplaySrgb && !material.SludgePreview ? 1 : 0);
            gl.Uniform1(L("coldPool"),coldPool ? 1 : 0);
            V("poolSun",sun);
            gl.Uniform1(L("ptSunDepth"),4);
            gl.Uniform1(L("ptSunEnabled"),shadow != null ? 1 : 0);
            if (shadow != null)
            {
                Texture("ptSunDepth",4,shadow.Texture,TextureTarget.Texture2DArray);
                M("ptSunCamera",shadow.Camera);
            }
            gl.Uniform1(L("sludgePreview"),material.SludgePreview?1:0);
            gl.Uniform1(L("flowMapping"),material.Flow == null ? 0 : material.Flow.MeshUv == null ? 1 : 2);
            if (material.Flow is {} flow)
            {
                V("flowU0",new(flow.First[0],flow.First[2],flow.First[4]));
                V("flowV0",new(flow.First[1],flow.First[3],flow.First[5]));
                V("flowU1",new(flow.Second[0],flow.Second[2],flow.Second[4]));
                V("flowV1",new(flow.Second[1],flow.Second[3],flow.Second[5]));
            }
            gl.Uniform1(L("selectedWater"),selected?1f:0f);
            Matrix4x4.Invert(projection,out var inverseProjection);
            M("iceProjection",projection);M("iceInvProjection",inverseProjection);
            // Extract near/far from the actual OpenGL perspective projection.
            float near=projection.M43/(projection.M33-1),far=projection.M43/(projection.M33+1);
            V("iceCamera",new(near,far,0));gl.Uniform2(L("iceViewport"),(float)width,(float)height);gl.Uniform1(L("waterTime"),time);
            Texture("lavaEmission",2,lavaEmission);Texture("surfaceNormalMap",3,lavaNormal);
            gl.Uniform1(L("hasLavaEmission"),lavaEmission!=0?1:0);gl.Uniform1(L("hasSurfaceNormal"),lavaNormal!=0?1:0);
            gl.Uniform1(L("iceSceneReady"),_scene==null?0:1);
            if(_scene!=null){Texture("iceSceneColor",0,_scene.ColorTexture);Texture("iceSceneDepth",1,_scene.DepthTexture);}
        }
        else
        {
            uint cube=sky.Cube,analyzed=sky.Analyzed;
            var surface=material.Surface!;uint albedo=Albedo(surface),detail=ArrayTexture(surface.Detail??surface.Albedo),grid=GridTexture(material.Grid!);
            Texture("cGSys07_CubeEnvMap",5,cube,TextureTarget.TextureCubeMap);Texture("ptAnalyzed",6,analyzed);
            V("ptSun",sun);gl.Uniform1(L("ptExposure"),exposure);
            gl.Uniform4(L("env.cLightColor"),directColor.X,directColor.Y,directColor.Z,1f);
            gl.Uniform4(L("env.cHemiSkyColor"),0f,0f,0f,1f);
            Texture("texTerrain",0,albedo,TextureTarget.Texture2DArray);
            Texture("texTerrainDetail",1,detail,TextureTarget.Texture2DArray);gl.Uniform1(L("hasTerrainDetail"),surface.Detail==null?0:1);
            if(!ReferenceEquals(_configuredSurface,surface))
            {
                for(int i=0;i<surface.Config.Length;i++)V($"materialConfig[{i}]",surface.Config[i]);
                _configuredSurface=surface;
            }
            Texture("terrainMaterials",2,grid);
            gl.Uniform1(L("ptContact"), terrainContact ? 1 : 0);
            gl.Uniform1(L("ptCapture"), captureTerrain ? 1 : 0);
            Texture("ptTileSurface",4,terrainContact ? Terrain.ColorTexture : 0);
            Texture("ptGroundColor", 3, terrainContact ? _scene!.ColorTexture : 0);
            gl.Uniform1(L("ptFovScale"), Math.Abs(projection.M22));
        }
    }
    private BotwTerrainSurface? _liteSurface;
    private uint _liteAlbedo;
    internal void BindLiteTerrain(uint program, BotwTerrainSurface surface, byte[]? grid)
    {
        gl.ActiveTexture(TextureUnit.Texture0);
        if (!ReferenceEquals(_liteSurface, surface))
        {
            // The authored mip chain is already decoded. Upload a view of its tail,
            // never a second copy of the full atlas or the normal/detail array.
            var a = surface.Albedo;
            int level = 0;
            while (level < a.Mips.Count && Math.Max(a.Width, a.Height) >> level > 256) level++;
            var atlas = level == 0 ? a : new BotwTerrainArray(Math.Max(1,a.Width >> level), Math.Max(1,a.Height >> level),
                a.Layers, a.Channels, a.Mips[level - 1]) { Mips = a.Mips.Skip(level).ToArray() };
            _liteAlbedo = ArrayTexture(atlas);
            fixed (Vector3* configs = surface.Config)
                gl.Uniform3(gl.GetUniformLocation(program, "materialConfig[0]"), (uint)surface.Config.Length, (float*)configs);
            _liteSurface = surface;
        }
        gl.BindTexture(TextureTarget.Texture2DArray,_liteAlbedo);
        if (grid != null)
        {
            gl.ActiveTexture(TextureUnit.Texture1);
            gl.BindTexture(TextureTarget.Texture2D, GridTexture(grid));
            gl.ActiveTexture(TextureUnit.Texture0);
        }
    }
    private uint ArrayTexture(BotwTerrainArray array)
    {
        if(_arrays.TryGetValue(array,out uint id))return id;
        id=gl.GenTexture();_arrays.Add(array,id);gl.BindTexture(TextureTarget.Texture2DArray,id);gl.PixelStore(PixelStoreParameter.UnpackAlignment,1);
        var format=array.Channels switch {2=>InternalFormat.RG8,3=>InternalFormat.Rgb8,4=>InternalFormat.Rgba8,_=>throw new InvalidDataException("Unsupported terrain channel count.")};
        var channels=array.Channels switch {2=>PixelFormat.RG,3=>PixelFormat.Rgb,_=>PixelFormat.Rgba};
        fixed(byte* p=array.Pixels)gl.TexImage3D(TextureTarget.Texture2DArray,0,(int)format,(uint)array.Width,(uint)array.Height,(uint)array.Layers,0,channels,PixelType.UnsignedByte,p);
        gl.TexParameter(TextureTarget.Texture2DArray,TextureParameterName.TextureMinFilter,(int)GLEnum.LinearMipmapLinear);gl.TexParameter(TextureTarget.Texture2DArray,TextureParameterName.TextureMagFilter,(int)GLEnum.Linear);
        gl.TexParameter(TextureTarget.Texture2DArray,TextureParameterName.TextureWrapS,(int)GLEnum.Repeat);gl.TexParameter(TextureTarget.Texture2DArray,TextureParameterName.TextureWrapT,(int)GLEnum.Repeat);
        UploadMips(array,format,channels);return id;
    }
    private void UploadMips(BotwTerrainArray a, InternalFormat format, PixelFormat channels)
    {
        if (a.Mips.Count == 0) { gl.GenerateMipmap(TextureTarget.Texture2DArray); return; }
        for (int i=0; i<a.Mips.Count; i++)
        {
            int level=i+1, w=Math.Max(1,a.Width>>level), h=Math.Max(1,a.Height>>level);
            var bytes=a.Mips[i];
            if(bytes.Length!=checked(w*h*a.Layers*a.Channels))throw new InvalidDataException("Invalid terrain mip dimensions.");
            fixed(byte* p=bytes)gl.TexImage3D(TextureTarget.Texture2DArray,level,(int)format,(uint)w,(uint)h,(uint)a.Layers,0,channels,PixelType.UnsignedByte,p);
        }
        gl.TexParameter(TextureTarget.Texture2DArray,TextureParameterName.TextureMaxLevel,a.Mips.Count);
    }
    private uint GridTexture(byte[] grid)
    {
        if(_grids.TryGetValue(grid,out uint id))return id;int side=grid.Length switch {4=>1,258*258*4=>258,256*256*4=>256,_=>throw new InvalidDataException("Unexpected terrain material grid size.")};
        id=gl.GenTexture();_grids.Add(grid,id);gl.BindTexture(TextureTarget.Texture2D,id);
        fixed(byte* p=grid)gl.TexImage2D(TextureTarget.Texture2D,0,InternalFormat.Rgba8,(uint)side,(uint)side,0,PixelFormat.Rgba,PixelType.UnsignedByte,p);
        gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureMinFilter,(int)GLEnum.Nearest);gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureMagFilter,(int)GLEnum.Nearest);
        gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureWrapS,(int)GLEnum.ClampToEdge);gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureWrapT,(int)GLEnum.ClampToEdge);return id;
    }
    internal void ReleaseTextures(){foreach(uint id in _arrays.Values.Concat(_grids.Values))gl.DeleteTexture(id);if(_linearAlbedo!=0)gl.DeleteTexture(_linearAlbedo);_linearAlbedo=0;_arrays.Clear();_grids.Clear();_configuredSurface=null;_liteSurface=null;_liteAlbedo=0;}
    public void Dispose(){ReleaseTextures();_scene?.Dispose();_terrain?.Dispose();foreach(uint program in _programs.Values)gl.DeleteProgram(program);_programs.Clear();}
}
