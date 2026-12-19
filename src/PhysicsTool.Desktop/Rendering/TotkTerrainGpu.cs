using HKCLTool;
using PhysicsTool.Core;
using Silk.NET.OpenGL;
using System.Numerics;

namespace PhysicsTool.Desktop.Rendering;

// One set per open section. The lookup holds 16 rows of page transforms
// followed by eight rows mapping the 7-bit material IDs to UV scales/slices.
internal sealed unsafe class TotkTerrainGpu : IDisposable
{
    private readonly GL gl;
    private readonly uint[] textures = new uint[4];
    internal TotkTerrainSurface Surface { get; }

    internal TotkTerrainGpu(GL gl, TotkTerrainSurface surface, float anisotropy)
    {
        this.gl = gl;
        Surface = surface;
        try
        {
            for (int i = 0; i < textures.Length; ++i) textures[i] = gl.GenTexture();
            gl.ActiveTexture(TextureUnit.Texture0);
            gl.PixelStore(PixelStoreParameter.UnpackAlignment,1);
            Upload(0, TotkTerrainFormat.Width, TotkTerrainFormat.Width, surface.Nodes, InternalFormat.Rgba8, 1);
            Upload(1, surface.Albedo[0].Width, surface.Albedo[0].Height,
                surface.Albedo.Select(t => t.Pixels).ToArray(), InternalFormat.Srgb8Alpha8, anisotropy);
            Upload(2, surface.Detail[0].Width, surface.Detail[0].Height,
                surface.Detail.Select(t => t.Pixels).ToArray(), InternalFormat.Rgba8, anisotropy);
            gl.BindTexture(TextureTarget.Texture2D, textures[3]);
            Vector4[] lookup = [.. surface.Pages, .. surface.Materials];
            fixed (Vector4* p = lookup)
                gl.TexImage2D(TextureTarget.Texture2D,0,InternalFormat.Rgba32f,16,24,0,PixelFormat.Rgba,PixelType.Float,p);
            gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureMinFilter,(int)GLEnum.Nearest);
            gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureMagFilter,(int)GLEnum.Nearest);
        }
        catch { Dispose(); throw; }
    }

    private void Upload(int index, int width, int height, byte[][] layers, InternalFormat format, float anisotropy)
    {
        const TextureTarget target = TextureTarget.Texture2DArray;
        gl.BindTexture(target,textures[index]);
        gl.TexImage3D(target,0,(int)format,(uint)width,(uint)height,(uint)layers.Length,0,PixelFormat.Rgba,PixelType.UnsignedByte,null);
        for (int i = 0; i < layers.Length; ++i)
        {
            if (layers[i].Length != checked(width * height * 4)) throw new InvalidDataException("Invalid terrain texture slice size.");
            fixed (byte* p = layers[i])
                gl.TexSubImage3D(target,0,0,0,i,(uint)width,(uint)height,1,PixelFormat.Rgba,PixelType.UnsignedByte,p);
        }
        bool page = index == 0;
        gl.TexParameter(target,TextureParameterName.TextureMinFilter,(int)(page ? GLEnum.Linear : GLEnum.LinearMipmapLinear));
        gl.TexParameter(target,TextureParameterName.TextureMagFilter,(int)GLEnum.Linear);
        gl.TexParameter(target,TextureParameterName.TextureWrapS,(int)(page ? GLEnum.ClampToEdge : GLEnum.Repeat));
        gl.TexParameter(target,TextureParameterName.TextureWrapT,(int)(page ? GLEnum.ClampToEdge : GLEnum.Repeat));
        if (anisotropy > 1) gl.TexParameter(target,(TextureParameterName)0x84FE,anisotropy);
        if (!page) gl.GenerateMipmap(target);
    }

    internal void Bind()
    {
        for (int i = 0; i < textures.Length; i++)
        {
            gl.ActiveTexture(TextureUnit.Texture10 + i);
            gl.BindTexture(i == 3 ? TextureTarget.Texture2D : TextureTarget.Texture2DArray,textures[i]);
        }
        gl.ActiveTexture(TextureUnit.Texture0);
    }

    public void Dispose()
    {
        foreach (uint texture in textures) if (texture != 0) gl.DeleteTexture(texture);
    }
}
