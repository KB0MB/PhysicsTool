using System.Numerics;
using PhysicsTool.Core;
using Silk.NET.OpenGL;

namespace PhysicsTool.Desktop.Rendering;

public sealed unsafe partial class ModelGlRenderer
{
    private readonly Dictionary<TotkPtcl.Geometry,(uint Vao,uint Vbo)> _ptclGeometry = [];
    private readonly Dictionary<TotkPtcl.Animation,uint> _ptclPaths = [];

    private void ReleaseParticles()
    {
        foreach (var (vao,vbo) in _ptclGeometry.Values)
        {
            _gl.DeleteVertexArray(vao);
            _gl.DeleteBuffer(vbo);
        }
        foreach (var map in _ptclPaths.Values) _gl.DeleteTexture(map);
        _ptclGeometry.Clear();
        _ptclPaths.Clear();
    }

    private uint ParticleGeometry(TotkPtcl.Geometry mesh)
    {
        if (_ptclGeometry.TryGetValue(mesh,out var buffers)) return buffers.Vao;
        var gl = _gl;
        var vao = gl.GenVertexArray();
        var vbo = gl.GenBuffer();
        _ptclGeometry.Add(mesh,(vao,vbo));
        gl.BindVertexArray(vao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer,vbo);
        fixed (float* data=mesh.Vertices)
            gl.BufferData(BufferTargetARB.ArrayBuffer,(nuint)(mesh.Vertices.Length*4),data,BufferUsageARB.StaticDraw);
        gl.EnableVertexAttribArray(0);
        gl.EnableVertexAttribArray(2);
        gl.EnableVertexAttribArray(8);
        gl.VertexAttribPointer(0,4,VertexAttribPointerType.Float,false,40,null);
        gl.VertexAttribPointer(2,2,VertexAttribPointerType.Float,false,40,(void*)16);
        gl.VertexAttribPointer(8,4,VertexAttribPointerType.Float,false,40,(void*)24);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer,0);
        return vao;
    }

    private uint ParticlePath(TotkPtcl.Animation path)
    {
        if (_ptclPaths.TryGetValue(path,out var id)) return id;
        var gl = _gl;
        id = gl.GenTexture();
        _ptclPaths.Add(path,id);
        gl.BindTexture(TextureTarget.Texture2D,id);
        fixed (byte* pixels=path.HalfPixels)
            gl.TexImage2D(TextureTarget.Texture2D,0,InternalFormat.Rgba16f,(uint)path.Width,(uint)path.Height,0,
                PixelFormat.Rgba,PixelType.HalfFloat,pixels);
        gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureMinFilter,(int)GLEnum.Nearest);
        gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureMagFilter,(int)GLEnum.Nearest);
        return id;
    }

    private static float StrikeFlash(float time)
    {
        float age=time%8-1;
        return age<0 ? Math.Clamp(1+age*10,0,1) : MathF.Exp(-age*7);
    }

    private void DrawParticles(TotkPtcl effects, Matrix4x4 camera, Vector3 eye, Matrix4x4 view, Matrix4x4? projection,
        IReadOnlyList<TempleBeam>? beams=null,bool emission=true,ThunderheadWeather? weather=null)
    {
        var gl = _gl;
        if (_skyVao==0) _skyVao=gl.GenVertexArray();
        _program=ProgramFor("TotkPtcl.frag");
        gl.UseProgram(_program);
        M("camera",camera);
        V("rightAxis",new(view.M11,view.M21,view.M31));
        V("upAxis",new(view.M12,view.M22,view.M32));
        I("imageMap",0);
        I("positionMap",1);
        I("motionMap",2);
        I("surfaceDepth",3);
        I("refractedScene",4);
        I("hasScene",0);
        I("droplets",0);
        V("eye",eye);
        if (projection is { M34:-1, M44:0 } lens && _field is { SceneDepthTexture: not 0 } field)
        {
            gl.ActiveTexture(TextureUnit.Texture3);
            gl.BindTexture(TextureTarget.Texture2D,field.SceneDepthTexture);
            gl.Uniform2(Location("projection"),lens.M33,lens.M43);
            if (field.Scene is {} snapshot && (effects.Libraries.ContainsKey(TotkPtcl.SmallTap) ||
                effects.Libraries.ContainsKey(TotkPtcl.LargeTap)))
            {
                gl.ActiveTexture(TextureUnit.Texture4);
                gl.BindTexture(TextureTarget.Texture2D,snapshot.ColorTexture);
                I("hasScene",1);
            }
        }
        else gl.Uniform2(Location("projection"),0f,0f);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.Enable(EnableCap.DepthTest);
        gl.DepthFunc(DepthFunction.Lequal);
        gl.Disable(EnableCap.CullFace);
        gl.DepthMask(false);
        gl.Enable(EnableCap.Blend);
        // Premultiplied mist and emissive glyphs share the pass. Preserve destination alpha.
        gl.BlendFuncSeparate(BlendingFactor.One,BlendingFactor.OneMinusSrcAlpha,BlendingFactor.Zero,BlendingFactor.One);
        // Coarse patches follow their actors. Pack only visible sources across
        // actors into fixed-size upload buffers (ground and lit fixtures).
        Vector4* ground=stackalloc Vector4[64];
        Vector4* torch=stackalloc Vector4[64];
        Vector4* hearths=stackalloc Vector4[64];
        int groundCount=0, torchCount=0;
        TotkPtcl.Instance? groundBank=null, torchBank=null;
        float groundNear=float.MaxValue, torchNear=float.MaxValue;
        float seconds=FieldTimeOverride ?? 0;
        float strikeAge=seconds%8-1;
        float rain=weather?.RainAt(eye) ?? 0;
        var strike=weather?.StrikeAt(seconds);
        if (weather!=null && effects.StormBank is {} storm)
        {
            V("stormCenter",weather.CloudOrigin);
            V("strikePoint",strike ?? weather.CloudOrigin);
            F("strikeFlash",strike!=null ? StrikeFlash(seconds) : 0);
            DrawLayers(storm,Vector3.Distance(eye,weather.CloudOrigin),1);
        }
        else foreach (var instance in effects.Instances)
        {
            if (instance.Layers[0].Mode==TotkPtcl.Kind.HearthFlame && instance.Drifts is {} fixtures)
            {
                int visible=0;
                float nearest=float.MaxValue;
                bool signal=instance.Layers[^1].Mode==TotkPtcl.Kind.SignalSmoke;
                foreach (var point in fixtures)
                {
                    float d2=Vector3.DistanceSquared(point.AsVector3(),eye);
                    float range=signal ? 480 : Math.Clamp(125*point.W*instance.Layers[0].Scale.Y,55,360);
                    if (d2>range*range) continue;
                    var clip=Vector4.Transform(new Vector4(point.AsVector3(),1),camera);
                    float extent=signal ? 25 : 3*point.W*instance.Layers[0].Scale.Y;
                    if (clip.W < -extent || Math.Max(Math.Abs(clip.X),Math.Abs(clip.Y))>clip.W+extent*4) continue;
                    hearths[visible++]=point;
                    nearest=Math.Min(nearest,d2);
                }
                if (visible!=0) Flush(instance,hearths,ref visible,ref nearest);
                continue;
            }
            if (instance.Layers[0].Mode is >=TotkPtcl.Kind.SpringMist and <=TotkPtcl.Kind.TableSteam)
            {
                float range=Vector3.Distance(instance.World.Translation,eye);
                float extent=instance.Layers[0].Mode==TotkPtcl.Kind.TableSteam ? 6 : 100;
                if (range<800 && Vector4.Transform(new Vector4(instance.World.Translation,1),camera).W > -extent)
                    DrawLayers(instance,range,1);
                continue;
            }
            if (instance.Layers[0].Mode is >=TotkPtcl.Kind.ChasmBed and <=TotkPtcl.Kind.GroundSpark)
            {
                float range=Vector3.Distance(instance.World.Translation,eye);
                if (instance.Drifts is {} group)
                {
                    bool near=false;
                    foreach (var point in group)
                    {
                        float limit=117+1.5f*point.W;
                        if (Vector3.DistanceSquared(point.AsVector3(),eye)<limit*limit) { near=true; break; }
                    }
                    if (!near) continue;
                    fixed (Vector4* points=group)
                        gl.Uniform4(Location("sources[0]"),(uint)group.Length,(float*)points);
                    DrawLayers(instance,range,group.Length);
                }
                else
                {
                    var clip=Vector4.Transform(new Vector4(instance.World.Translation,1),camera);
                    float extent=instance.Layers[0].Mode is TotkPtcl.Kind.GloomCoil or TotkPtcl.Kind.GloomHaze ? 800 : 170;
                    if (range<extent*5 && clip.W>-extent && Math.Max(Math.Abs(clip.X),Math.Abs(clip.Y))<clip.W+extent*3)
                        DrawLayers(instance,range,1);
                }
                continue;
            }
            if (instance.Layers[0].Mode is >=TotkPtcl.Kind.CrystalGlow and <=TotkPtcl.Kind.GuideBeam)
            {
                if (!emission) continue;
                var start=instance.World.Translation;
                if (instance.Layers[0].Mode==TotkPtcl.Kind.GuideBeam)
                {
                    // Cull by the nearest point on the segment, not the crystal.
                    var delta=instance.Layers[0].Position-start;
                    if (delta.LengthSquared()<.01f) continue;
                    start+=delta*Math.Clamp(Vector3.Dot(eye-start,delta)/delta.LengthSquared(),0,1);
                }
                float range=Vector3.Distance(start,eye);
                if (range<600) DrawLayers(instance,range,1);
                continue;
            }
            if (instance.Layers[0].Mode is >=TotkPtcl.Kind.BarrierScreen and <=TotkPtcl.Kind.SocketTrace)
            {
                if (!emission) continue;
                bool arena=instance.Layers[0].Mode is TotkPtcl.Kind.BarrierScreen or TotkPtcl.Kind.WireSpark;
                float range=Vector3.Distance(instance.World.Translation,eye);
                if (range>(arena ? 205 : 95)) continue;
                var clip=Vector4.Transform(new Vector4(instance.World.Translation,1),camera);
                float extent=arena ? 40 : 10;
                if (clip.W < -extent || Math.Max(Math.Abs(clip.X),Math.Abs(clip.Y))>clip.W+4*extent) continue;
                DrawLayers(instance,range,1);
                continue;
            }
            if (instance.Layers[0].Mode==TotkPtcl.Kind.AirDust)
            {
                DrawLayers(instance,0,1);
                continue;
            }
            if (instance.Layers[0].Mode is >=TotkPtcl.Kind.WindColumn and <=TotkPtcl.Kind.WindArc)
            {
                // Weather wraps around the eye even when the ship is behind it.
                // The hatch is a separate, local column up to 200 m tall.
                if (instance.Drifts is {} drifts)
                {
                    fixed (Vector4* points=drifts)
                        gl.Uniform4(Location("sources[0]"),(uint)drifts.Length,(float*)points);
                }
                DrawLayers(instance,Vector3.Distance(instance.World.Translation,eye),instance.Drifts?.Length ?? 1);
                continue;
            }
            if (instance.Bubble is {} tap)
            {
                var bubble=tap.Sample(FieldTimeOverride ?? 0,instance.World);
                if (bubble.Burst>=1.7f || bubble.Radius<.02f) continue;
                float range=Vector3.Distance(bubble.Center,eye);
                var screen=Vector4.Transform(new Vector4(bubble.Center,1),camera);
                if (range>180 || screen.W< -bubble.Radius ||
                    Math.Max(Math.Abs(screen.X),Math.Abs(screen.Y))>screen.W+8*bubble.Radius) continue;
                V("bubbleCenter",bubble.Center);
                V("bubbleState",new(bubble.Radius,bubble.Age,bubble.Burst));
                DrawLayers(instance,range,1,bubble.Burst);
                continue;
            }
            var patch=instance.Gloom ?? instance.Heat ?? instance.Sand;
            var center=patch==null ? instance.World.Translation : Vector3.Transform(patch.Center,instance.World);
            float distance=Vector3.Distance(center,eye);
            bool waterfall=instance.Layers[0].Water!=null;
            if (patch!=null)
            {
                float radius=patch.Radius*Math.Max(Vector3.TransformNormal(Vector3.UnitX,instance.World).Length(),
                    Math.Max(Vector3.TransformNormal(Vector3.UnitY,instance.World).Length(),Vector3.TransformNormal(Vector3.UnitZ,instance.World).Length()));
                var clip=Vector4.Transform(new Vector4(center,1),camera);
                distance-=radius;
                if (distance>155 || clip.W < -radius || Math.Max(Math.Abs(clip.X),Math.Abs(clip.Y))>clip.W+4*radius) continue;
                if (instance.Heat!=null || instance.Sand!=null)
                {
                    bool lit=patch.Points[0].W>=2;
                    if (lit) torchBank=instance; else groundBank=instance;
                    foreach (var p in patch.Points)
                    {
                        var position=Vector3.Transform(p.AsVector3(),instance.World);
                        float d2=Vector3.DistanceSquared(position,eye);
                        if (d2>(instance.Sand!=null ? 80*80 : 155*155)) continue;
                        var screen=Vector4.Transform(new Vector4(position,1),camera);
                        if (screen.W < -12 || Math.Max(Math.Abs(screen.X),Math.Abs(screen.Y))>screen.W+36) continue;
                        if (lit)
                        {
                            torch[torchCount++]=new(position,p.W);
                            torchNear=Math.Min(torchNear,d2);
                            if (torchCount==64) Flush(instance,torch,ref torchCount,ref torchNear);
                        }
                        else
                        {
                            ground[groundCount++]=new(position,p.W);
                            groundNear=Math.Min(groundNear,d2);
                            if (groundCount==64) Flush(instance,ground,ref groundCount,ref groundNear);
                        }
                    }
                    continue;
                }
                fixed (Vector4* points=patch.Points)
                    gl.Uniform4(Location("sources[0]"),(uint)patch.Points.Length,(float*)points);
            }
            else if (!waterfall)
            {
                if (instance.Layers[0].Mode>=TotkPtcl.Kind.TearPool)
                {
                    var clip=Vector4.Transform(new Vector4(center,1),camera);
                    if (distance>260 || Math.Max(Math.Abs(clip.X),Math.Abs(clip.Y))>clip.W+48) continue;
                }
                float extent = instance.Layers[0].Mode switch
                {
                    TotkPtcl.Kind.BandLine or TotkPtcl.Kind.BandVeil or TotkPtcl.Kind.ForestMist => 800,
                    TotkPtcl.Kind.DarkMist or TotkPtcl.Kind.PaleMist => 590,
                    _ => 35
                };
                if (distance>3000 || Vector4.Transform(new Vector4(center,1),camera).W < -extent) continue;
            }
            DrawLayers(instance,distance,patch?.Points.Length ?? 1);
        }
        if (groundCount>0) Flush(groundBank!,ground,ref groundCount,ref groundNear);
        if (torchCount>0) Flush(torchBank!,torch,ref torchCount,ref torchNear);
        if (weather==null && effects.Weather is {} front)
            DrawLayers(front.Effects,Vector3.Distance(eye,front.Effects.World.Translation),1);
        if (beams!=null && effects.LightBank is {} light)
        {
            // Use the same finite paths and cap as the atmosphere pass. Pack
            // start/radius and delta/reflection into two vec4s per segment.
            int n=0;
            foreach (var beam in beams)
            {
                var axis=beam.End-beam.Start;
                if (axis.LengthSquared()<.001f) continue;
                ground[n++]=new(beam.Start,beam.Radius);
                ground[n++]=new(axis,beam.Redirected ? 1 : 0);
                if (n==48) break;
            }
            if (n>0)
            {
                gl.Uniform4(Location("sources[0]"),(uint)n,(float*)ground);
                DrawLayers(light,0,n/2);
            }
        }

        void Flush(TotkPtcl.Instance bank, Vector4* points, ref int count, ref float nearest)
        {
            gl.Uniform4(Location("sources[0]"),(uint)count,(float*)points);
            DrawLayers(bank,MathF.Sqrt(nearest),count);
            count=0;
            nearest=float.MaxValue;
        }
        void DrawLayers(TotkPtcl.Instance instance, float distance, int sourceCount, float burstAge=0)
        {
            if (instance.Layers[0].Mode==TotkPtcl.Kind.ShrineBack)
            {
                if (distance>=95 || !Matrix4x4.Invert(instance.World,out var inverse)) return;
                var local=Vector3.Transform(eye,inverse);
                if (local.Z<=-2.2f) return;
                V("portalEye",local);
            }
            M("world",instance.Heat==null ? instance.World : Matrix4x4.Identity);
            // Keep the spiral's paths, glyphs, dust and UV scroll on one clock.
            // Other banks, including the Temple door's shared seal, run at 30 Hz.
            F("time",(FieldTimeOverride ?? 0) * ((instance.Shrine ? 15f : 30f) / 60f));
            if (instance.Layers[0].Water!=null) I("dirtyWater",instance.Dirty ? 1 : 0);
            // OnWait_ZonauSpiral crossfades at 500-600 m. The farthest
            // effect uses the same string mesh and material as the far one.
            float far = Math.Clamp((distance-500)/100,0,1);
            for (int i=0;i<instance.Layers.Length;i++)
            {
                var layer=instance.Layers[i];
                float fade;
                float flecks=0;
                if (weather!=null)
                {
                    fade=layer.Mode switch
                    {
                        TotkPtcl.Kind.Supercell or TotkPtcl.Kind.CloudFlash or TotkPtcl.Kind.SheetBolt =>
                            Math.Clamp((2200-distance)/650,0,1),
                        TotkPtcl.Kind.RainNear or TotkPtcl.Kind.RainFar or TotkPtcl.Kind.RainMist => rain,
                        _ when strike==null || (layer.Mode==TotkPtcl.Kind.Charge ? strikeAge is < -.75f or > 0 :
                            strikeAge<0 || strikeAge>Math.Min(layer.Life/30f,2.5f)) => 0,
                        _ => Math.Clamp((760-Vector3.Distance(eye,strike.Value))/490,0,1)
                    };
                    F("layerSeed",i*7.61f);
                }
                else if (instance.Bubble!=null)
                {
                    if (layer.Mode==TotkPtcl.Kind.Bubble ? burstAge>=0 : burstAge<0 || burstAge*30>=layer.Life) continue;
                    fade=Math.Clamp((180-distance)/60,0,1);
                    F("layerSeed",i*7.61f);
                }
                else if (layer.Water is {} water)
                {
                    // A sky waterfall's actor origin can be a kilometre above its spray.
                    var origin=Vector3.Transform(layer.Position,instance.World);
                    float scale=Math.Max(Vector3.TransformNormal(Vector3.UnitX,instance.World).Length(),
                        Math.Max(Vector3.TransformNormal(Vector3.UnitY,instance.World).Length(),Vector3.TransformNormal(Vector3.UnitZ,instance.World).Length()));
                    float extent=(layer.Radius.Length()+layer.Scale.Length())*scale;
                    float range=Vector3.Distance(origin,eye)-extent;
                    var clip=Vector4.Transform(new Vector4(origin,1),camera);
                    if (range>=620 || clip.W < -extent || Math.Max(Math.Abs(clip.X),Math.Abs(clip.Y))>clip.W+extent*4) continue;
                    fade=Math.Clamp((620-range)/220,0,1);
                    if (layer.Mode==TotkPtcl.Kind.Impact)
                        flecks=Math.Clamp((145-range)/65,0,1);
                    V("gravity",water.Gravity);
                    V("launch",new(water.Scatter,water.Spread,water.Jitter));
                    V("volume",new(water.Sweep,water.Start,water.Drag));
                    F("layerSeed",i*13.79f);
                    I("meshSprite",layer.Mesh!=null ? 1 : 0);
                    I("detailMask",water.Detail!=null ? 1 : 0);
                    gl.ActiveTexture(TextureUnit.Texture1);
                    gl.BindTexture(TextureTarget.Texture2D,UploadTexture(water.Noise));
                    gl.ActiveTexture(TextureUnit.Texture2);
                    gl.BindTexture(TextureTarget.Texture2D,water.Detail==null ? 0 : UploadTexture(water.Detail));
                }
                else fade = layer.Mode switch
                {
                    TotkPtcl.Kind.HearthFlame or TotkPtcl.Kind.HearthGlow or TotkPtcl.Kind.SignalSmoke=>1,
                    TotkPtcl.Kind.TearPool or TotkPtcl.Kind.GoalLights or TotkPtcl.Kind.BlockRay =>
                        Math.Clamp((260-distance)/80,0,1),
                    TotkPtcl.Kind.Leaves or TotkPtcl.Kind.Twinkle or TotkPtcl.Kind.RocketChip or TotkPtcl.Kind.StartTrail =>
                        Math.Clamp((60-distance)/22,0,1),
                    TotkPtcl.Kind.HearthEmber=>Math.Clamp((65-distance)/20,0,1),
                    TotkPtcl.Kind.HearthSmoke=>Math.Clamp((105-distance)/35,0,1),
                    TotkPtcl.Kind.TableSteam=>Math.Clamp((95-distance)/30,0,1),
                    TotkPtcl.Kind.SpringMist or TotkPtcl.Kind.CaveSteam=>Math.Clamp((345-distance)/90,0,1),
                    TotkPtcl.Kind.SpringBubble=>Math.Clamp((140-distance)/45,0,1),
                    TotkPtcl.Kind.SpringPlume=>Math.Clamp((290-distance)/125,0,1),
                    TotkPtcl.Kind.SpringDistant=>Math.Clamp((distance-165)/125,0,1)*Math.Clamp((800-distance)/200,0,1),
                    TotkPtcl.Kind.ChasmBed or TotkPtcl.Kind.ChasmSmoke or TotkPtcl.Kind.ChasmRibbon =>
                        Math.Clamp((820-distance)/240,0,1),
                    TotkPtcl.Kind.GloomCoil=>Math.Clamp((2400-distance)/600,0,1),
                    TotkPtcl.Kind.ChasmSpark or TotkPtcl.Kind.GloomHaze=>Math.Clamp((530-distance)/165,0,1),
                    TotkPtcl.Kind.GroundSpark=>1,
                    TotkPtcl.Kind.SandRoof or TotkPtcl.Kind.SandWall=>Math.Clamp((2400-distance)/500,0,1),
                    >=TotkPtcl.Kind.SandGust and <=TotkPtcl.Kind.SnowLocal=>effects.Weather!.Strength(eye),
                    TotkPtcl.Kind.BandLine or TotkPtcl.Kind.BandVeil or TotkPtcl.Kind.ForestMist =>
                        Math.Clamp((1300-distance)/400,0,1),
                    TotkPtcl.Kind.SunShaft=>Math.Clamp((155-distance)/60,0,1),
                    TotkPtcl.Kind.GuideBeam=>Math.Clamp((600-distance)/180,0,1),
                    TotkPtcl.Kind.CrystalGlow=>Math.Clamp((270-distance)/85,0,1),
                    TotkPtcl.Kind.BarrierScreen or TotkPtcl.Kind.WireSpark => Math.Clamp((205-distance)/65,0,1),
                    TotkPtcl.Kind.StormWall => Math.Clamp((940-distance)/260,0,1),
                    TotkPtcl.Kind.Squall or TotkPtcl.Kind.Snowfall or TotkPtcl.Kind.Spindrift => Math.Clamp((650-distance)/150,0,1),
                    TotkPtcl.Kind.WindColumn or TotkPtcl.Kind.WindTrail or TotkPtcl.Kind.LiftSnow or TotkPtcl.Kind.WindArc => Math.Clamp((470-distance)/140,0,1),
                    TotkPtcl.Kind.LavaEmber or TotkPtcl.Kind.TorchSpark or TotkPtcl.Kind.MiasmaAsh or TotkPtcl.Kind.MiasmaSpark
                        when distance>76 => 0,
                    TotkPtcl.Kind.SandGrain when distance>36 => 0,
                    _ when instance.Gloom!=null || instance.Heat!=null || instance.Sand!=null => 1,
                    TotkPtcl.Kind.DarkMist or TotkPtcl.Kind.PaleMist => Math.Clamp((800-distance)/200,0,1),
                    TotkPtcl.Kind.CastleHaze or TotkPtcl.Kind.CastleAsh or TotkPtcl.Kind.CastleSpark => Math.Clamp((210-distance)/80,0,1),
                    TotkPtcl.Kind.Furnace or TotkPtcl.Kind.FurnaceChip => layer.Life>500 ?
                        Math.Clamp((distance-75)/50,0,1)*Math.Clamp((500-distance)/140,0,1) : Math.Clamp((125-distance)/50,0,1),
                    TotkPtcl.Kind.RootAura or TotkPtcl.Kind.RootStripe or TotkPtcl.Kind.RootGlow => Math.Clamp((550-distance)/160,0,1),
                    TotkPtcl.Kind.RootFall or TotkPtcl.Kind.RootCircle => Math.Clamp((65-distance)/30,0,1),
                    TotkPtcl.Kind.Far => far,
                    TotkPtcl.Kind.Aura or TotkPtcl.Kind.String or TotkPtcl.Kind.Sparks or TotkPtcl.Kind.Glyphs => 1-far,
                    _ => Math.Clamp((95-distance)/35,0,1)
                };
                if (fade<=0) continue;
                I("kind",(int)layer.Mode);
                F("visibility",fade);
                F("life",layer.Life);
                I("count",layer.Count);
                I("shape",layer.Shape);
                V("translation",layer.Position);
                V("size",layer.Scale);
                V("radius",layer.Radius);
                V("velocity",layer.Velocity);
                M("orient",TotkPtcl.Orient(layer.Rotation));
                V("primary",layer.Primary.AsVector3());
                V("secondary",layer.Secondary.AsVector3());
                Curve("colors[0]","colorCount",layer.Colors);
                Curve("opacity[0]","alphaCount",layer.Opacity);
                Curve("sizes[0]","scaleCount",layer.Sizes);
                if (layer.Noise!=null || layer.Detail!=null)
                {
                    gl.ActiveTexture(TextureUnit.Texture2);
                    gl.BindTexture(TextureTarget.Texture2D,UploadTexture(layer.Detail ?? layer.Image));
                }
                else if (layer.Motion!=null)
                {
                    gl.ActiveTexture(TextureUnit.Texture2);
                    gl.BindTexture(TextureTarget.Texture2D,ParticlePath(layer.Motion));
                }
                if (layer.Water==null)
                {
                    gl.ActiveTexture(TextureUnit.Texture1);
                    gl.BindTexture(TextureTarget.Texture2D,layer.Noise!=null ? UploadTexture(layer.Noise) :
                        layer.Path==null ? 0 : ParticlePath(layer.Path));
                }
                I("hasPath",layer.Path==null ? 0 : 1);
                gl.ActiveTexture(TextureUnit.Texture0);
                gl.BindTexture(TextureTarget.Texture2D,UploadTexture(layer.Image));
                if (layer.Mesh is {} mesh)
                {
                    gl.BindVertexArray(ParticleGeometry(mesh));
                    if (layer.Mode==TotkPtcl.Kind.ShrineInterior) gl.DepthMask(true);
                    gl.DrawArraysInstanced(PrimitiveType.Triangles,0,(uint)(mesh.Vertices.Length/10),(uint)layer.Count);
                    if (layer.Mode==TotkPtcl.Kind.ShrineInterior) gl.DepthMask(false);
                }
                else
                {
                    gl.BindVertexArray(_skyVao);
                    if (layer.Anchors is {} anchors)
                        fixed (Vector4* points=anchors)
                            gl.Uniform4(Location("sources[0]"),(uint)anchors.Length,(float*)points);
                    uint vertices=layer.Mode switch
                    {
                        TotkPtcl.Kind.WindArc or TotkPtcl.Kind.SocketTrace=>66u,
                        TotkPtcl.Kind.FanWind or TotkPtcl.Kind.WingTip or TotkPtcl.Kind.ShockArc=>66u,
                        TotkPtcl.Kind.BarrierScreen=>130u,
                        _=>4u
                    };
                    gl.DrawArraysInstanced(PrimitiveType.TriangleStrip,0,vertices,(uint)(layer.Count*sourceCount));
                }
                if (flecks>0)
                {
                    int drops=Math.Min(layer.Count*6,768);
                    I("droplets",1);
                    F("visibility",flecks);
                    I("count",drops);
                    F("life",Math.Clamp(layer.Life*.67f,10,23));
                    gl.BindVertexArray(_skyVao);
                    gl.DrawArraysInstanced(PrimitiveType.TriangleStrip,0,4,(uint)drops);
                    I("droplets",0);
                }
            }
        }
        gl.BindVertexArray(0);
        gl.Disable(EnableCap.Blend);
        gl.DepthMask(true);
        _program=0;

        void Curve(string name,string length,Vector4[] keys)
        {
            I(length,keys.Length);
            if (keys.Length!=0)
                fixed (Vector4* data=keys) gl.Uniform4(Location(name),(uint)keys.Length,(float*)data);
        }
    }
}
