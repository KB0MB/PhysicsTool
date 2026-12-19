using Silk.NET.OpenGL;

namespace PhysicsTool.Desktop.Rendering;

// Avalonia's framebuffer can have only 16 depth bits. Map scenes and layered
// character meshes need more precision; the compositor still owns its target.
internal sealed class SceneRenderTarget(GL gl) : IDisposable
{
    private uint _framebuffer, _color, _depth;
    internal uint BaseColor { get; private set; }
    internal uint SurfaceNormal { get; private set; }
    private bool _fullPrecision;
    private int _width, _height;
    private bool _sampleable, _hdr;
    internal uint ColorTexture => _sampleable ? _color : throw new InvalidOperationException("Target is not sampleable.");
    internal uint DepthTexture => _sampleable ? _depth : throw new InvalidOperationException("Target is not sampleable.");

    internal unsafe void Bind(int width, int height, bool sampleable = false, bool hdr = false, bool fullPrecision = false, bool surfaces = false)
    {
        if (surfaces && !sampleable) throw new ArgumentException("Surface attachments require a sampleable target.");
        if (_framebuffer != 0 && width == _width && height == _height && sampleable == _sampleable && hdr == _hdr && fullPrecision == _fullPrecision && surfaces == (BaseColor != 0))
        {
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffer);
            return;
        }
        Dispose();
        _width = width; _height = height;
        _sampleable = sampleable;
        _hdr = hdr;
        _fullPrecision = fullPrecision;
        _framebuffer = gl.GenFramebuffer();
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffer);
        try
        {
            if (sampleable)
            {
                uint Texture(InternalFormat format, PixelFormat pixels, PixelType type, FramebufferAttachment attachment)
                {
                    uint texture = gl.GenTexture(); gl.BindTexture(TextureTarget.Texture2D, texture);
                    gl.TexImage2D(TextureTarget.Texture2D, 0, format, (uint)width, (uint)height, 0, pixels, type, null);
                    gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)GLEnum.Nearest);
                    gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)GLEnum.Nearest);
                    gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)GLEnum.ClampToEdge);
                    gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)GLEnum.ClampToEdge);
                    gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, attachment, TextureTarget.Texture2D, texture, 0);
                    return texture;
                }
                _color = Texture(fullPrecision ? InternalFormat.Rgba32f : hdr ? InternalFormat.Rgba16f : InternalFormat.Rgba8, PixelFormat.Rgba, fullPrecision ? PixelType.Float : hdr ? PixelType.HalfFloat : PixelType.UnsignedByte, FramebufferAttachment.ColorAttachment0);
                _depth = Texture(InternalFormat.DepthComponent24, PixelFormat.DepthComponent, PixelType.UnsignedInt, FramebufferAttachment.DepthAttachment);
                if (surfaces)
                {
                    BaseColor = Texture(InternalFormat.Rgba8, PixelFormat.Rgba, PixelType.UnsignedByte, FramebufferAttachment.ColorAttachment1);
                    SurfaceNormal = Texture(InternalFormat.Rgba8, PixelFormat.Rgba, PixelType.UnsignedByte, FramebufferAttachment.ColorAttachment2);
                    ReadOnlySpan<DrawBufferMode> targets = [DrawBufferMode.ColorAttachment0, DrawBufferMode.ColorAttachment1, DrawBufferMode.ColorAttachment2];
                    gl.DrawBuffers(targets);
                }
            }
            else
            {
            _color = gl.GenRenderbuffer();
            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _color);
            gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, hdr ? InternalFormat.Rgba16f : InternalFormat.Rgba8, (uint)width, (uint)height);
            gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, RenderbufferTarget.Renderbuffer, _color);
            _depth = gl.GenRenderbuffer();
            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _depth);
            gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.DepthComponent24, (uint)width, (uint)height);
            gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, _depth);
            }
            if (gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete)
                throw new InvalidOperationException("The viewport depth framebuffer could not be created.");
        }
        catch { Dispose(); throw; }
        finally { gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, 0); }
    }

    internal void Present(uint destination, bool copyDepth = false)
    {
        gl.Disable(EnableCap.ScissorTest);
        gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _framebuffer);
        gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, destination);
        var mask = ClearBufferMask.ColorBufferBit;
        if (copyDepth) mask |= ClearBufferMask.DepthBufferBit;
        gl.BlitFramebuffer(0, 0, _width, _height, 0, 0, _width, _height, mask, BlitFramebufferFilter.Nearest);
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, destination);
    }

    internal void CopyFromCurrent(int width,int height,bool copyDepth=true,bool hdr=false)
    {
        uint source=(uint)gl.GetInteger(GLEnum.FramebufferBinding);
        copyDepth |= _framebuffer == 0 || width != _width || height != _height || !_sampleable || hdr != _hdr;
        Bind(width,height,true,hdr);
        gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer,source);
        gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer,_framebuffer);
        var mask = copyDepth ? ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit : ClearBufferMask.ColorBufferBit;
        gl.BlitFramebuffer(0,0,width,height,0,0,width,height,mask,BlitFramebufferFilter.Nearest);
        gl.BindFramebuffer(FramebufferTarget.Framebuffer,source);
    }

    public void Dispose()
    {
        if (BaseColor != 0) gl.DeleteTexture(BaseColor);
        if (SurfaceNormal != 0) gl.DeleteTexture(SurfaceNormal);
        BaseColor = SurfaceNormal = 0;
        if (_depth != 0) { if (_sampleable) gl.DeleteTexture(_depth); else gl.DeleteRenderbuffer(_depth); }
        if (_color != 0) { if (_sampleable) gl.DeleteTexture(_color); else gl.DeleteRenderbuffer(_color); }
        if (_framebuffer != 0) gl.DeleteFramebuffer(_framebuffer);
        _depth = _color = _framebuffer = 0;
    }
}
