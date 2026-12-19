using System.Numerics;
using PhysicsTool.Core;
using Silk.NET.OpenGL;
using Kind = PhysicsTool.Core.BotwPtcl.Kind;

namespace PhysicsTool.Desktop.Rendering;

public sealed unsafe partial class ModelGlRenderer
{
    internal BotwPtcl.Instance[]? BotwParticles { get; set; }
    internal float ParticleTime { get; set; }

    private void DrawBotwParticles(BotwPtcl.Instance[] effects,Matrix4x4 camera,Vector3 eye,Matrix4x4 view)
    {
        var gl=_gl;
        bool started=false;
        foreach (var instance in effects)
        {
            float scale=Math.Max(Vector3.TransformNormal(Vector3.UnitY,instance.World).Length(),.001f);
            var center=Vector3.Transform(instance.Center,instance.World);
            float extent=scale*instance.Radius;
            float distance=Vector3.Distance(eye,center)-extent;
            float range=instance.Range;
            if (distance>=range) continue;
            var clip=Vector4.Transform(new Vector4(center,1),camera);
            if (clip.W < -extent || Math.Max(Math.Abs(clip.X),Math.Abs(clip.Y))>clip.W+extent*4) continue;
            if (!started)
            {
                started=true;
                _program=ProgramFor("BotwPtcl.frag");
                gl.UseProgram(_program);
                M("camera",camera);
                V("eyePoint",eye);
                V("rightAxis",new(view.M11,view.M21,view.M31));
                V("upAxis",new(view.M12,view.M22,view.M32));
                I("imageMap",0);
                I("detailMap",1);
                I("sceneDepth",2);
                F("time",ParticleTime);
                gl.Enable(EnableCap.DepthTest);
                gl.DepthFunc(DepthFunction.Lequal);
                gl.Disable(EnableCap.CullFace);
                gl.DepthMask(false);
                gl.Enable(EnableCap.Blend);
                gl.BlendFuncSeparate(BlendingFactor.One,BlendingFactor.OneMinusSrcAlpha,BlendingFactor.Zero,BlendingFactor.One);
                if (_skyVao==0) _skyVao=gl.GenVertexArray();
                gl.BindVertexArray(_skyVao);
            }
            M("world",instance.World);
            F("phase",instance.Phase);
            foreach (var layer in instance.Layers)
            {
                var mode=layer.Mode;
                float limit=mode switch
                {
                    Kind.Motes or Kind.BarrierDust or Kind.Ember or Kind.Charge=>65,
                    Kind.Flare or Kind.Corona=>95,
                    Kind.MoltenBurst or Kind.UpdraftAsh=>Math.Min(range,138),
                    Kind.BasinGlow=>Math.Min(range,105),
                    Kind.FallDrop=>Math.Min(range,92),
                    Kind.FallFoam=>Math.Min(range,245),
                    Kind.FallSplash=>Math.Min(range,320),
                    _=>range
                };
                if (distance>=limit) continue;
                F("visibility",Math.Clamp((limit-distance)*4/limit,0,1));
                I("kind",(int)mode);
                I("count",layer.Count);
                F("life",layer.Life);
                V("offset",layer.Position);
                V("size",layer.Size);
                V("tint",layer.Color);
                gl.ActiveTexture(TextureUnit.Texture1);
                gl.BindTexture(TextureTarget.Texture2D,layer.Detail==null ? 0 : UploadTexture(layer.Detail));
                gl.ActiveTexture(TextureUnit.Texture0);
                gl.BindTexture(TextureTarget.Texture2D,layer.Image==null ? 0 : UploadTexture(layer.Image));
                if (mode==Kind.SearchCone)
                {
                    uint depth=HasVisibleWater ? _field?.SceneDepthTexture ?? 0 : 0;
                    bool project=false;
                    if (depth!=0 && Matrix4x4.Invert(instance.World*camera,out var inverse))
                    {
                        M("clipToLamp", inverse);
                        gl.ActiveTexture(TextureUnit.Texture2);
                        gl.BindTexture(TextureTarget.Texture2D,depth);
                        gl.ActiveTexture(TextureUnit.Texture0);
                        project=true;
                    }
                    I("projectLamp",project ? 1 : 0);
                }
                if (mode is Kind.WindShell or Kind.Lava)
                {
                    // Reuse the placed VAO: its positions and normals are already world-space.
                    if ((uint)instance.Surface >= (uint)_meshes.Count) continue;
                    var shell=_meshes[instance.Surface];
                    string signature=mode==Kind.Lava ? "__Mt_Lava" : ":RemainsWind_Barrier_A_01/";
                    if (!shell.Source.Name.Contains(signature,StringComparison.Ordinal)) continue;
                    gl.BindVertexArray(shell.Vao);
                    gl.DrawElements(PrimitiveType.Triangles,(uint)shell.Source.Indices.Length,DrawElementsType.UnsignedInt,null);
                    gl.BindVertexArray(_skyVao);
                    continue;
                }
                uint vertices=mode switch
                {
                    Kind.Arc or Kind.Strike or Kind.Ion or Kind.Beamos or Kind.WeakFoot=>98,
                    Kind.Wind or Kind.Gust or Kind.Rotor=>34,
                    Kind.CannonShield or Kind.SearchCone=>98,
                    Kind.Barrier or Kind.Traces or Kind.Scan=>10,
                    Kind.Vortex or Kind.Veil=>194,
                    Kind.Pad or Kind.Shaft or Kind.Standby or Kind.Beam or Kind.Warp or
                    Kind.Cascade or Kind.Fountain or Kind.Jet or Kind.Corruption or Kind.Wake=>98,
                    _=>4
                };
                gl.DrawArraysInstanced(PrimitiveType.TriangleStrip,0,vertices,(uint)layer.Count);
            }
        }
        if (!started) return;
        gl.BindVertexArray(0);
        gl.Disable(EnableCap.Blend);
        gl.DepthMask(true);
        _program=0;
    }
}
