using System.Numerics;
using HKCLTool;

namespace PhysicsTool.Core;

// Version 20 emitter sets share most of their images with GameResident.
// Keep only the decoded layers for this map, not the resident archive.
internal sealed class BotwPtcl
{
    internal enum Kind
    {
        Pad, Motes, Shaft, Rays, Barrier, Traces, Scan, BarrierDust, Standby,
        Haze, Ember, Blight, Vortex, Veil, Iris, Corona, Flare, Charge, Seal,
        ConsoleRing, ConsoleGlow, Stream, Corruption, Warp, Fountain, Spray, Alarm, Beam, EmitterGlow, Halo, Cascade, Wake, Splash, Jet,
        Wind, Gust, Rotor, WindShell, CannonShield, CannonLens,
        Plume, Smoke, Ejecta, Heat, Cinder, Lava, Spatter, Flame, TailFire, SearchCone, SearchLens, Vent,
        SandWall, FootDust, WeakFoot, Arc, Electrode, Strike, LockOn, Generator, Beamos, Ion, SandGust, Impact, HotSand,
        FallCrest, FallSplash, FallMist, FallFoam, FallDrop,
        SpringSteam, Fume, MoltenBurst, UpdraftAsh, AshCloud, BasinGlow, PoolBurst, AshFall
    }

    internal sealed record Layer(Kind Mode, Vector3 Position, Vector3 Size, Vector3 Color, float Life,
        int Count, VisualModelTexture? Image, VisualModelTexture? Detail);
    internal sealed record Instance(Matrix4x4 World, Layer[] Layers, float Phase, Vector3 Center, float Radius, float Range, int Surface = -1);
    private readonly Dictionary<string,Layer[]> _banks = new(StringComparer.Ordinal);
    internal bool HasEffects => _banks.Values.Any(b=>b.Length!=0);

    private const string EyeBank = "Enemy_Guardian_A_Fixed";
    private const string ChargeBank = "Enemy_Guardian_Mini";
    private const string Castle = "Grudge_HyruleCastle";
    internal static bool IsLavaMesh(string name) =>
        name is "FldObj_DeathMountain_A_BaseDungeon" or "FldObj_DeathMountain_Base" ||
        ((name.StartsWith("FldObj_DeathMtLavaFall_",StringComparison.Ordinal) ||
          name.StartsWith("FldObj_LavaPlane_",StringComparison.Ordinal)) && !name.EndsWith("_Far",StringComparison.Ordinal));

    private static string? Bank(string name, string section)
    {
        if (IsLavaMesh(name)) return "FldObj_DeathMountain_A_BaseDungeon";
        bool ruta = section == BotwMapSources.Ruta;
        if (name.EndsWith("_Far", StringComparison.Ordinal)) return null;
        if (name.StartsWith("EfLocater_GrudgeSolid_", StringComparison.Ordinal) ||
            name.StartsWith("EfLocater_GrudgeRib_", StringComparison.Ordinal))
        {
            string size = name.Split('_')[2];
            return size is "M" or "L" or "LL" or "LLL" ? "EfLocater_GrudgeSolid_" + size : null;
        }
        if (name.StartsWith("Enemy_Guardian_", StringComparison.Ordinal)) return EyeBank;
        return name switch
        {
            "FldObj_WaterFallBottom_A_01" or "FldObj_WaterFallBottom_A_02" or
            "FldObj_WaterFallAkkare_A_01" or "FldObj_WaterFallAkkare_A_02" or "FldObj_WaterFallAkkare_A_03" or
            "FldObj_WaterFallLakeFloria_A_01" or "FldObj_WaterFallLakeFloria_A_02" or "FldObj_WaterFallLakeFloria_A_03" or
            "FldObj_WaterFallLakeFloria_A_S_02" or "FldObj_WaterFallLakeHylia_A_01" or "FldObj_WaterFall_A_M_01" or
            "FldObj_WaterFallLanayru_A_01" or "FldObj_WaterFallLanayru_A_05" or
            "FldObj_WaterFallLanayru_A_S_01" or "FldObj_WaterFallLanayru_A_S_02" or
            "FldObj_WaterFallFirst_A_01" or "FldObj_WaterFallFirst_A_02" or "FX_CliffWhiteWaterFall_01" or
            "WaterfallGerudoBottom" or "WaterfallGerudoBottomCeiling" or "WaterfallGerudoSquare" or
            "TwnObj_City_GerudoWaterFall_A_03" or "TwnObj_WaterFallHyruleCastleGroundFade_A_02" => name,
            "DgnObj_IbutsuWaterFall_A_01" when !ruta => name,
            "RemainsElectric" or "SandStorm_Distance_Battle" or "SandStorm_Distance_Ibutsu" => name,
            "SitRemainsElec" => "Test_SitRemainsElec",
            "DgnObj_IbutsuElectricBeamos_A_01" when section==BotwMapSources.Naboris => name,
            "DgnObj_ElectricGenerator_A_01" when section==BotwMapSources.Naboris => "ElectricGenerator",
            "DgnObj_ElectricBallGenerator_A_01" when section==BotwMapSources.Naboris => "ElectricBall",
            "DgnObj_SwitchElectricity_A_01" when section==BotwMapSources.Naboris => "SwitchElectric",
            "RemainsFire" or "RemainsFire_Drone_A_01" or "VolcanoEruption" or "VolcanoEruptionField" or "LavaHaze_01" or "Steam_Hotspring_01" or
                "FldObj_DeathMtGeyser_01" or "FldObj_DeathMtGeyser_02" or "FldObj_DeathMtGeyser_YunboStorage" => name,
            "SitRemainsFire" => "Test_SitRemainsFire",
            "VolcanoPloom" => "FldObj_DeathMountain_A_Base",
            "DgnObj_FirePillar" or "DgnObj_FirePillar_B" when section == BotwMapSources.Rudania => "DgnObj_FirePillar",
            "RemainsWind_Barrier_A_01" or "RemainsWind_Battery_A_01" => name,
            "SitRemainsWind" => "Test_SitRemainsWind",
            "RemainsWind" => "AscendingCurrent_Side",
            "AscendingCurrent_Slow" or "AscendingCurrent_Side" or "AscendingCurrent_InRemains" or
                "DgnObj_IbutsuWindPropeller_A_01" or "DgnObj_IbutsuWindPropeller_A_02"
                when section == BotwMapSources.Medoh => "AscendingCurrent_Side",
            "RemainsWater" or "RemainsWater_WeakPoint" => name,
            "SitRemainsWater" => "Test_SitRemainsWater",
            "DgnObj_RemainsClearTerminalBody_A_01" or "DgnObj_WarpPoint_Remains" when BotwMapSources.IsBeast(section) => name,
            "DgnObj_IbutsuWaterPlane_A_06" or "DgnObj_WaterFallDungeon_A_01" when ruta => name,
            "DgnObj_IbutsuWaterBodyOutside_A_01" when ruta => name,
            "Test_NoseWaterPump" when ruta => "DgnObj_IbutsuWaterNose_A_01",
            "FldObj_Terminal_A_01" or "FldObj_DownloadTerminal_A_01" when BotwMapSources.IsBeast(section) => "DgnObj_RemainsDownloadTerminalBody_A",
            "FldObj_MapTower_A_01" or "FldObj_MapTower_A_01_First" => "FldObj_MapTower_A",
            "FldObj_MapTowerLong_A_01" or "DgnObj_Hrl_Warpin_2x2_01" or
            "DgnObj_GoalShield_A" or "DgnObj_GoalShield_B" or "DgnObj_DLC_GoalShield_A" or
            Castle or "CastleBarrier" or "TwnObj_HyruleCastle_GanonGrudge_A_01" => name,
            "TwnObj_GanonGrudgeSolid_Eyeball_A_01" or "TwnObj_GanonGrudgeSolid_Generator_A_01" or
            "Enemy_GanonGrudge" or "Enemy_GanonGrudge_01" or "Enemy_GanonGrudge_02" => "Enemy_GanonGrudge",
            _ => null
        };
    }

    internal static string[] Banks(BotwMapDocument document)
    {
        var names = document.Actors.Select(a=>Bank(a.Name,document.Section)).OfType<string>().Distinct().ToList();
        if (document.Section==BotwMapSources.Rudania && names.Contains("FldObj_DeathMountain_A_BaseDungeon") && !names.Contains("FldObj_DeathMountain_A_Base"))
            names.Add("FldObj_DeathMountain_A_Base");
        if (names.Contains("LavaHaze_01") && !names.Contains("FldObj_DeathMountain_A_BaseDungeon"))
            names.Add("FldObj_DeathMountain_A_BaseDungeon");
        if (names.Contains("FldObj_DeathMountain_A_BaseDungeon") &&
            document.Actors.Any(a=>a.Name.StartsWith("FldObj_DeathMtLavaFall_B_",StringComparison.Ordinal)))
            names.Add("BlackSmoke");
        if (names.Contains("RemainsElectric"))
            names.AddRange(["RemainsElectricCannon","RemainsElectric_WeakPoint"]);
        if (names.Contains(EyeBank)) names.Add(ChargeBank);
        return names.ToArray();
    }

    private readonly Dictionary<VisualModelData,Vector3?> _eyeOffsets = new();
    private Vector3? Lens(VisualModelData model)
    {
        if (_eyeOffsets.TryGetValue(model,out var found)) return found;
        var eye = model.Meshes.FirstOrDefault(m=>m.Name.Contains("__Mt_Eye__",StringComparison.Ordinal));
        if (eye == null || eye.Vertices.Length < 8) return _eyeOffsets[model] = null;
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        for (int i=0;i+7<eye.Vertices.Length;i+=8)
        {
            var p = new Vector3(eye.Vertices[i],eye.Vertices[i+1],eye.Vertices[i+2]);
            min = Vector3.Min(min,p);
            max = Vector3.Max(max,p);
        }
        return _eyeOffsets[model] = new Vector3((min.X+max.X)*.5f,(min.Y+max.Y)*.5f,max.Z+.025f);
    }

    internal Instance[] Place(BotwMapAssets assets, BotwMapVisibility? visibility = null)
    {
        List<Instance> instances=[];
        // Surface overlays go first so they cannot paint over smoke or sparks.
        List<Instance> molten=[];
        var fume=_banks.GetValueOrDefault("BlackSmoke")?.FirstOrDefault(l=>l.Mode==Kind.Fume);
        if (_banks.ContainsKey("LavaHaze_01") &&
            _banks.GetValueOrDefault("FldObj_DeathMountain_A_BaseDungeon")?.FirstOrDefault(l=>l.Mode==Kind.Spatter) is {} splash)
        {
            // One expanding ring for each group of four droplets in the shader.
            Layer[] pool=[splash with { Mode=Kind.BasinGlow,Count=3 },splash with { Mode=Kind.PoolBurst,Count=12 }];
            foreach (var p in assets.LavaPools())
            {
                float seed=MathF.Abs(p.X*.137f+p.Z*.349f)%1;
                instances.Add(new(Matrix4x4.CreateTranslation(p),pool,seed,Vector3.Zero,14,155));
            }
        }
        foreach (var actor in assets.Document.Actors)
        {
            if (Bank(actor.Name,assets.Document.Section) is not {} bank) continue;
            var layers=_banks.GetValueOrDefault(bank) ?? [];
            if (layers.Length==0 && bank!="RemainsElectric") continue;
            if (visibility?.VariantVisible(actor) == false) continue;
            var world = bank=="RemainsElectric" ? assets.PreviewMatrix(actor) : actor.Matrix;
            float phase=(actor.Hash%4096)/4096f;
            if (layers.Length!=0 && layers[0].Mode is Kind.FallSplash or Kind.FallCrest or Kind.FallMist or Kind.FallFoam)
            {
                // Some waterfall placements are effect locators with no renderable mesh.
                float fallRadius=layers.Max(l=>l.Position.Length()+l.Size.X+MathF.Abs(l.Size.Z));
                instances.Add(new(world,layers,phase,Vector3.Zero,fallRadius,Math.Clamp(fallRadius*12,85,590)));
                continue;
            }
            if (bank=="RemainsFire_Drone_A_01" || bank=="DgnObj_IbutsuElectricBeamos_A_01")
            {
                if (!assets.HasModel(actor)) continue;
                float Parameter(string key,float fallback,float max)
                {
                    var value=actor.Properties.FirstOrDefault(p=>p.Path=="!Parameters/"+key)?.Value;
                    return float.TryParse(value,System.Globalization.CultureInfo.InvariantCulture,out float v)
                        && float.IsFinite(v) && v>=0 && v<=max ? v : fallback;
                }
                if (bank=="DgnObj_IbutsuElectricBeamos_A_01")
                {
                    float reach=Parameter("BeamRange",60,500);
                    if (reach>0)
                        instances.Add(new(Matrix4x4.CreateTranslation(0,-3.27f,1.42f)*world,
                            layers.Select(l=>l with { Size=new(l.Size.X,reach,l.Size.Z) }).ToArray(),
                            phase,new(0,0,reach*.5f),reach*.5f+1,210));
                    continue;
                }
                float length=Parameter("LightLength",25,500), width=Parameter("LightRadius",7.5f,100);
                if (length==0 || width==0) continue;
                var cone=layers.Select(l=>l with { Size=new(width,length,Parameter("SearchLightType",0,1)) }).ToArray();
                world=Matrix4x4.CreateTranslation(assets.SearchlightSocket)*world;
                instances.Add(new(world,cone,phase,new(0,-length*.5f,0),length*.6f+width,340));
                continue;
            }
            if (bank is "SandStorm_Distance_Battle" or "SandStorm_Distance_Ibutsu")
            {
                instances.Add(new(world,layers,phase,new(0,95,0),470,1700));
                continue;
            }
            if (bank=="RemainsElectric")
            {
                if (!assets.HasModel(actor)) continue;
                Layer[] feet=[..layers.Where(l=>l.Mode==Kind.FootDust),..(_banks.GetValueOrDefault("RemainsElectric_WeakPoint") ?? [])];
                if (feet.Length!=0)
                    foreach (var foot in assets.ElectricFeet)
                        instances.Add(new(Matrix4x4.CreateTranslation(foot)*world,feet,phase+foot.Z*.012f,new(0,6,0),38,560));
                if (assets.ElectricRods is not {} rods || !_banks.TryGetValue("RemainsElectricCannon",out var cannon)) continue;
                bool battle=actor.Properties.Any(p=>p.Path=="!Parameters/IsJoinRemainsBattle" && p.Value=="true");
                // The cannon is normally spawned by AI. Preview a single repeating attack in local space.
                var origin=Matrix4x4.CreateTranslation(rods.Back)*world;
                var span=rods.Front-rods.Back;
                Vector3 target=new(111,0,58);
                if (battle && Matrix4x4.Invert(origin,out var inverse))
                {
                    var ground=Vector3.Transform(target,world);
                    ground.Y=(assets.TerrainHeight(ground) ?? ground.Y)+.4f;
                    target=Vector3.Transform(ground,inverse);
                }
                var bolt=cannon.Where(l=>battle || l.Mode is Kind.Arc or Kind.Electrode)
                    .Select(l=>l.Mode switch
                    {
                        Kind.Arc or Kind.Electrode=>l with { Position=span },
                        Kind.Strike=>l with { Position=target, Size=span },
                        _=>l with { Position=target }
                    }).ToArray();
                instances.Add(new(origin,bolt,phase,new(0,-72,30),201,990));
                continue;
            }
            if (bank is "ElectricGenerator" or "ElectricBall" or "SwitchElectric")
            {
                if (!assets.HasModel(actor)) continue;
                bool main=bank=="ElectricGenerator";
                var scale=main ? 1f : .33f;
                float height=main ? 2.3f : bank=="ElectricBall" ? .66f : 1.5f;
                var socket=Matrix4x4.CreateScale(scale)*Matrix4x4.CreateTranslation(0,height,0)*world;
                instances.Add(new(socket,layers,phase,Vector3.Zero,5,110));
                continue;
            }
            if (bank=="FldObj_DeathMountain_A_BaseDungeon")
            {
                if (!assets.CraterSurfaces.TryGetValue(actor.Index,out var surfaces)) continue;
                bool dungeon=actor.Name=="FldObj_DeathMountain_A_BaseDungeon";
                // B meshes curve over the falling sheet. Coating both gives a dark double band.
                bool apronMesh=actor.Name.StartsWith("FldObj_DeathMtLavaFall_B_",StringComparison.Ordinal);
                if (!apronMesh && layers.FirstOrDefault(l=>l.Mode==Kind.Lava) is {} surfaceLayer)
                {
                    Layer[] lava=[surfaceLayer];
                    float lavaRadius=actor.Name.StartsWith("FldObj_DeathMtLavaFall_",StringComparison.Ordinal) ? 145 : 620;
                    foreach (int surface in surfaces)
                        molten.Add(new(world,lava,phase,Vector3.Zero,lavaRadius,950,surface));
                }
                if (apronMesh && surfaces.Count>0 &&
                    assets.LocalModel(actor.Name) is {} apron && layers.FirstOrDefault(l=>l.Mode==Kind.Spatter) is {} spray)
                {
                    float width=Math.Clamp((apron.BoundsMaximum.X-apron.BoundsMinimum.X)*.5f,1,40);
                    // The lip is recessed by a different amount on each variant. The
                    // frontmost upper vertex marks the exposed side of the contact line.
                    float lip=apron.BoundsMinimum.Z;
                    foreach (var mesh in apron.Meshes)
                    {
                        var v=mesh.Vertices;
                        for (int i=0;i+7<v.Length;i+=8)
                            if (v[i+1]>=apron.BoundsMaximum.Y-.08f) lip=Math.Max(lip,v[i+2]);
                    }
                    var size=new Vector3(width,Math.Clamp(width*.26f,.65f,8),apron.BoundsMaximum.Y);
                    var origin=new Vector3(0,0,lip);
                    Layer[] impact=[
                        (fume ?? spray) with { Mode=Kind.Fume,Position=origin,Size=size,Count=12 },
                        spray with { Mode=Kind.MoltenBurst,Position=origin,Size=size,Count=56 }
                    ];
                    instances.Add(new(world,impact,phase,origin,width+15,295));
                }
                if (!dungeon) continue;
                // Group the low edge of the authored lava sheets into separate vents.
                if (_banks.TryGetValue("FldObj_DeathMountain_A_Base",out var smoke) &&
                    smoke.FirstOrDefault(l=>l.Mode==Kind.Plume) is {} plume &&
                    assets.LocalModel(actor.Name)?.Meshes.FirstOrDefault(m=>m.Name.Contains("__Mt_LavaFall_",StringComparison.Ordinal)) is {} falls)
                {
                    var points=new List<Vector3>();
                    var v=falls.Vertices;
                    Layer[] steam=[plume with { Count=10 }];
                    for (int i=0;i+7<v.Length && points.Count<18;i+=8)
                    {
                        var point=new Vector3(v[i],v[i+1],v[i+2]);
                        if (point.Y>4 || points.Any(p=>Vector3.DistanceSquared(point,p)<32*32)) continue;
                        points.Add(point);
                        instances.Add(new(Matrix4x4.CreateScale(.16f)*Matrix4x4.CreateTranslation(point)*world,
                            steam,phase+points.Count*.137f,new(0,112,0),248,580));
                    }
                }
                instances.Add(new(world,layers.Where(l=>l.Mode!=Kind.Lava).ToArray(),phase,Vector3.Zero,210,540));
                continue;
            }
            if (bank=="AscendingCurrent_Side")
            {
                if (actor.Name.StartsWith("AscendingCurrent_",StringComparison.Ordinal))
                {
                    // Volumes extend along local Y; a quarter-turn makes the wing ducts horizontal.
                    var current=layers.Where(l=>l.Mode!=Kind.Rotor).ToArray();
                    instances.Add(new(world,current,phase,new(0,.5f,0),1,180));
                }
                else if (assets.HasModel(actor))
                {
                    var wash=layers.Where(l=>l.Mode==Kind.Rotor).ToArray();
                    if (actor.Name=="RemainsWind")
                    {
                        foreach (var hub in assets.WindRotors)
                            instances.Add(new(Matrix4x4.CreateScale(.7f)*Matrix4x4.CreateTranslation(hub)*world,
                                wash,phase+hub.X*.01f,new(0,-6,0),21,620));
                    }
                    else instances.Add(new(world,wash,phase,new(0,-6,0),21,320));
                }
                continue;
            }
            bool locator = bank.StartsWith("EfLocater_",StringComparison.Ordinal);
            if (bank=="VolcanoEruptionField")
            {
                // Field locators are in the air above the valleys, not at the crater.
                instances.Add(new(world,layers,phase,new(0,-60,0),142,420));
                continue;
            }
            bool effectOnly = actor.Name=="Test_NoseWaterPump" || bank=="DgnObj_WaterFallDungeon_A_01" || locator || bank.Contains("GoalShield",StringComparison.Ordinal) || bank is Castle or "CastleBarrier";
            effectOnly |= bank is "FldObj_DeathMountain_A_Base" or "VolcanoEruption" or "LavaHaze_01" or "Steam_Hotspring_01" or "DgnObj_FirePillar"
                || bank.StartsWith("FldObj_DeathMtGeyser_",StringComparison.Ordinal);
            if (!effectOnly && !assets.HasModel(actor)) continue;
            Vector3 center = new(0,3,0);
            float radius = 9, range = 180;
            if (bank=="RemainsWind_Barrier_A_01")
            {
                if (assets.WindShells.TryGetValue(actor.Index,out int mesh))
                    instances.Add(new(world,layers,phase,Vector3.Zero,184,1600,mesh));
                continue;
            }
            if (bank=="RemainsFire")
            {
                if (assets.FireTail is not {} tail) continue;
                world=Matrix4x4.CreateTranslation(tail)*world;
                radius=44;
                range=980;
            }
            else if (bank=="FldObj_DeathMountain_A_Base")
            {
                center.Y=192;
                radius=450;
                range=2200;
            }
            else if (bank=="VolcanoEruption")
            {
                center.Y=72;
                radius=240;
                range=1600;
            }
            else if (bank=="Steam_Hotspring_01")
            {
                center.Y=4;
                radius=26;
                range=185;
            }
            else if (bank=="LavaHaze_01")
            {
                radius=65;
                range=285;
            }
            else if (bank.StartsWith("FldObj_DeathMtGeyser_",StringComparison.Ordinal))
            {
                center.Y=10;
                radius=26;
                range=265;
            }
            else if (bank=="RemainsWind_Battery_A_01")
            {
                center.Y=10;
                radius=21;
                range=750;
            }
            else if (bank=="RemainsWater")
            {
                if (assets.FountainTip is not {} tip) continue;
                world=Matrix4x4.CreateTranslation(tip)*world;
                center.Y=54;
                radius=85;
                range=1050;
            }
            else if (bank is "Test_SitRemainsWater" or "Test_SitRemainsWind" or "Test_SitRemainsFire" or "Test_SitRemainsElec")
            {
                if (assets.BeamSocket is not {} socket) continue;
                world=Matrix4x4.CreateFromQuaternion(socket.Rotation)*Matrix4x4.CreateTranslation(socket.Position)*world;
                float length=bank=="Test_SitRemainsElec" ? 4000 : 3440;
                layers=layers.Select(l=>l.Mode==Kind.Beam ? l with { Size=new(l.Size.X,Math.Min(l.Size.Y,length),l.Size.Z) } : l).ToArray();
                center=new(0,0,length*.5f);
                radius=center.Z+40;
                range=1800;
            }
            else if (bank=="RemainsWater_WeakPoint")
            {
                world=Matrix4x4.CreateTranslation(0,9.45f,2.4f)*world;
                range=700;
            }
            else if (bank=="DgnObj_IbutsuWaterBodyOutside_A_01")
            {
                radius=110;
                range=430;
            }
            else if (bank is "DgnObj_IbutsuWaterNose_A_01" or "DgnObj_WaterFallDungeon_A_01")
            {
                radius=56;
                range=285;
            }
            else if (bank==EyeBank)
            {
                if (assets.LocalModel(actor.Name) is not {} model || Lens(model) is not {} lens) continue;
                world = Matrix4x4.CreateTranslation(lens)*world;
                center = Vector3.Zero;
                radius = 2;
                range = 145;
            }
            else if (bank==Castle)
            {
                center = new(0,220,-65);
                radius = 370;
                range = 3200;
            }
            else if (bank.StartsWith("FldObj_MapTower",StringComparison.Ordinal))
            {
                float half=layers[0].Size.Y*.5f;
                center.Y=70-half;
                radius=half+24;
                range=950;
            }
            else if (locator)
            {
                float scale = bank.Split('_')[2] switch { "M"=>.65f, "LL"=>1.45f, "LLL"=>2, _=>1 };
                world=Matrix4x4.CreateScale(scale)*world;
                range=115;
            }
            instances.Add(new(world,layers,phase,center,radius,range));
        }
        return [..molten,..instances];
    }

    private readonly record struct Recipe(Kind Mode,int Count=1);
    private static Recipe? Select(string set,string emitter) => (set,emitter) switch
    {
        ("Dgn_Entrance","Glow_Cylinder_omote")=>new(Kind.Shaft),
        ("Dgn_Entrance","Glow_Cylinder_under")=>new(Kind.Pad),
        ("Dgn_Entrance","Ptcl_01")=>new(Kind.Motes,72),
        ("Dgn_Entrance","Ptcl_02")=>new(Kind.Motes,24),
        ("Dgn_Entrance","Line")=>new(Kind.Rays,30),
        ("Dgn_DoushiBarrier" or "DLC_Doushi_LastBarrier","Wall_ura")=>new(Kind.Barrier),
        ("Dgn_DoushiBarrier" or "DLC_Doushi_LastBarrier","Wall_Moyou01")=>new(Kind.Traces),
        ("Dgn_DoushiBarrier" or "DLC_Doushi_LastBarrier","Wall_Line")=>new(Kind.Scan),
        ("Dgn_DoushiBarrier" or "DLC_Doushi_LastBarrier","Ptcl")=>new(Kind.BarrierDust,80),
        ("MapTower_Light_Wait" or "MapTower_LongLight_Wait","Light")=>new(Kind.Standby),
        ("Obj_OnnenBaseA02" or "Obj_OnnenBaseA04","Haze")=>new(Kind.Haze,4),
        ("Obj_OnnenBaseA02" or "Obj_OnnenBaseA04","ptcl")=>new(Kind.Ember,22),
        ("EnemyGrudge","Haze_main")=>new(Kind.Blight,3),
        ("EnemyGrudge","ptcl")=>new(Kind.Ember,10),
        ("Grudge_HyruleCastle_Lv03","main_mini1")=>new(Kind.Vortex,5),
        ("Grudge_HyruleCastle_Lv03","main_omote")=>new(Kind.Veil,3),
        ("Dgn_TerminalOpen","Ring")=>new(Kind.ConsoleRing),
        ("Dgn_TerminalOpen","Glow")=>new(Kind.ConsoleGlow),
        ("Dgn_TerminalOpen","Ptcl_01")=>new(Kind.Stream,18),
        ("Grudge_RemainsTerminal_Game_02","Haze_1")=>new(Kind.Corruption,5),
        ("WarpPointActive_Remains","GlowCylinder_01")=>new(Kind.Warp),
        ("WarpPointActive_Remains","Ptcl_01")=>new(Kind.Stream,40),
        ("SandStorm_Distance_Ibutsu" or "SandStorm_Distance_Battle","Cloud")=>new(Kind.SandWall,38),
        ("RemElec_SandStorm01","Emitter1")=>new(Kind.FootDust,14),
        ("ElecIbutsu_Foot","Emitter1")=>new(Kind.WeakFoot),
        ("RemElec_AttackChargeElect","Elect00")=>new(Kind.Arc,3),
        ("RemElec_AttackCharge","Glow")=>new(Kind.Electrode,2),
        ("RemElec_Attack","Core")=>new(Kind.Impact),
        ("Thunder_Hit","Hinoko")=>new(Kind.HotSand,48),
        ("RemElec_AttackBeam","BeamMain")=>new(Kind.Strike,5),
        ("RemElec_LockOnCore","Circle")=>new(Kind.LockOn),
        ("DgnLight_Green","Light")=>new(Kind.Generator),
        ("Beamoss_Beam","White")=>new(Kind.Beamos,2),
        ("BlackSmoke","Near")=>new(Kind.Fume,12),
        ("Steam_Hotspring","Haze")=>new(Kind.SpringSteam,15),
        ("Volcano_Light","Xlu_Plume_1")=>new(Kind.AshCloud,15),
        ("DeathMtGeyser_Updraft","ptcl")=>new(Kind.UpdraftAsh,29),
        ("Volcano_Light","Near_Plume")=>new(Kind.Plume,20),
        ("Volcano_Light","Plume_Top")=>new(Kind.Smoke,26),
        ("Volcano_Explosion","Debris")=>new(Kind.Ejecta,84),
        ("LavaHaze_01","Haze")=>new(Kind.Heat,6),
        ("RemainsFire_VolcanoStep","Splash")=>new(Kind.Lava),
        ("RemainsFire_VolcanoStep","Splash_Copy1")=>new(Kind.Spatter,165),
        ("RemainsFire_Fire_Bone","Fire")=>new(Kind.TailFire,12),
        ("FirePiller","Fire")=>new(Kind.Flame,9),
        ("Gdn_Searchlight","Cone")=>new(Kind.SearchCone),
        ("Gdn_Searchlight","SpotLight")=>new(Kind.SearchLens),
        ("DeathMtGeyser_Updraft","Wind_main")=>new(Kind.Vent,11),
        ("Chemical_Updraft_horizontal","Wind_main")=>new(Kind.Wind,12),
        ("Chemical_Updraft_horizontal","Wind_sub")=>new(Kind.Gust,22),
        ("Chemical_Updraft_horizontal","Wind_Cylinder")=>new(Kind.Rotor,14),
        ("RemainsWind_Barrier_A_01","InfinityStill")=>new(Kind.WindShell),
        ("RemWind_CannonBarrier","InfinityStill")=>new(Kind.CannonShield,24),
        ("Gdn_Aim","Emitter1")=>new(Kind.CannonLens),
        ("RemainsWater_Fountain","Water_center")=>new(Kind.Fountain,3),
        ("RemainsWater_Fountain","Water_top")=>new(Kind.Spray,104),
        ("RemainsWater_AlarmRed","Glow")=>new(Kind.Alarm),
        ("SitRemains_Beam01","Beam_Glow")=>new(Kind.Beam,3),
        ("SitRemains_Beam01","Core_Glow")=>new(Kind.EmitterGlow),
        ("SitRemains_Beam01","Ring")=>new(Kind.Halo,4),
        (var waterfall,"SplashTop_Far") when waterfall.StartsWith("WaterFall_FldObj_",StringComparison.Ordinal)=>new(Kind.FallCrest,24),
        ("WaterFall_M" or "FldObj_WaterFallFirst_A_02","SplashTop_Far_Copy1")=>new(Kind.FallCrest,24),
        ("WaterFallBottom_L","Splash_Near")=>new(Kind.FallSplash,28),
        ("WaterFallBottom_L","Steam")=>new(Kind.FallMist,12),
        ("WaterFallBottom_S","Splash_Near_Copy1")=>new(Kind.FallSplash,18),
        ("WaterFall_Lanayru" or "WaterFall_Lanayru_L","Top")=>new(Kind.FallCrest,9),
        ("WaterFall_Lanayru" or "WaterFall_Lanayru_L","Bottom")=>new(Kind.FallSplash,10),
        ("WaterFall_Gerudo_Bottom" or "WaterFall_Gerudo_BottomCeiling" or "WaterFall_Gerudo_Square" or
            "WaterFall_Gerudo_Melon","Splash_Near")=>new(Kind.FallSplash,12),
        ("WaterFall","splash_top" or "splash_top_Copy1")=>new(Kind.FallCrest,9),
        ("WaterFall_HyruleCastle_Fade","Bottom")=>new(Kind.FallSplash,20),
        ("IbutsuWaterfall","Splash_1_Near" or "Splash_2_Near")=>new(Kind.FallCrest,14),
        ("IbutsuWaterfall","Splash_Near")=>new(Kind.FallSplash,20),
        ("WaterFall_Dungeon","SplashTop_Far")=>new(Kind.Cascade),
        ("WaterFall_Dungeon_Bottom","Splash_Near")=>new(Kind.Splash,22),
        ("RemainsWater_SideSplash","Splash_Near")=>new(Kind.Splash,16),
        ("RemainsWater_Wave_Dungeon","Wave")=>new(Kind.Wake,3),
        ("RemainsWater_DgnShower","Bill_Copy1")=>new(Kind.Jet,3),
        ("CastleBarrier","Barrier")=>new(Kind.Seal),
        ("Gdn_Bootup_Eye","Emitter1")=>new(Kind.Iris),
        ("Gdn_Bootup_Eye","Emitter4")=>new(Kind.Corona),
        ("Gdn_Bootup_Eye","Flare00")=>new(Kind.Flare),
        ("Gdn_Charge","Furikake_Copy1")=>new(Kind.Charge,18),
        _=>null
    };

    private sealed record Emitter(Recipe Recipe,Vector3 Position,Vector3 Size,Vector3 Color,float Life,ulong Mask,ulong Detail);

    internal static BotwPtcl Load(BotwMapSources sources,string[] banks,List<string> warnings,CancellationToken token)
    {
        BotwPtcl library=new();
        Dictionary<string,List<Emitter>> requests=[];
        Dictionary<ulong,VisualModelTexture> textures=[];
        HashSet<ulong> needed=[];
        foreach (string bank in banks)
        {
            token.ThrowIfCancellationRequested();
            if (sources.Read("Effect/"+bank+".sesetlist") is not {} file) continue;
            try
            {
                var archive=new Archive(file.Bytes);
                var layers=archive.Emitters(token);
                if (bank=="VolcanoEruptionField")
                    layers=layers.Where(e=>e.Recipe.Mode==Kind.Ejecta)
                        .Select(e=>e with { Recipe=new(Kind.AshFall,112) }).ToList();
                if (bank!="RemainsElectricCannon")
                    layers.RemoveAll(e=>e.Recipe.Mode is Kind.HotSand or Kind.Impact);
                if (bank is not ("ElectricGenerator" or "ElectricBall" or "SwitchElectric"))
                    layers.RemoveAll(e=>e.Recipe.Mode==Kind.Generator);
                if (bank!="RemainsFire_Drone_A_01")
                    layers.RemoveAll(e=>e.Recipe.Mode is Kind.SearchCone or Kind.SearchLens);
                // Battery archives also include Guardian combat bursts. Keep just the steady preview.
                if (bank=="RemainsWind_Battery_A_01")
                    layers.RemoveAll(e=>e.Recipe.Mode is not (Kind.CannonShield or Kind.CannonLens));
                else layers.RemoveAll(e=>e.Recipe.Mode==Kind.CannonLens);
                if (layers.Count==0) continue;
                requests.Add(bank,layers);
                foreach (var l in layers)
                {
                    if (l.Mask!=ulong.MaxValue && !textures.ContainsKey(l.Mask)) needed.Add(l.Mask);
                    if (l.Detail!=ulong.MaxValue && !textures.ContainsKey(l.Detail)) needed.Add(l.Detail);
                }
                archive.Decode(needed,textures,token);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            { warnings.Add("PTCL "+bank+": "+ex.Message); }
        }
        foreach (var root in sources.Roots)
        {
            if (needed.Count==0) break;
            token.ThrowIfCancellationRequested();
            try
            {
                const string resident="Effect/GameResident.sesetlist";
                string loose=Path.Combine(root,resident), boot=Path.Combine(root,"Pack","Bootup.pack");
                byte[] data;
                if (File.Exists(loose)) data=File.ReadAllBytes(loose);
                else
                {
                    if (!File.Exists(boot)) continue;
                    var sarc=BotwSarcArchive.OpenIndexed(boot);
                    if (sarc.Entries.FirstOrDefault(e=>e.Name==resident) is not {} entry) continue;
                    data=sarc.Read(entry).ToArray();
                }
                new Archive(data).Decode(needed,textures,token);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            { warnings.Add("PTCL GameResident: "+ex.Message); }
        }
        foreach (var (name,emitters) in requests)
        {
            List<Layer> layers=[];
            foreach (var e in emitters)
            {
                if (needed.Contains(e.Mask) || needed.Contains(e.Detail)) continue;
                if (name=="DgnObj_RemainsClearTerminalBody_A_01" && e.Recipe.Mode!=Kind.Corruption) continue;
                layers.Add(new(e.Recipe.Mode,e.Position,e.Size,e.Color,e.Life,e.Recipe.Count,
                    textures.GetValueOrDefault(e.Mask),textures.GetValueOrDefault(e.Detail)));
            }
            if (layers.FirstOrDefault(l=>l.Mode==Kind.FallSplash) is {} splash)
            {
                // Water-level froth uses the same scrolling masks as the native splash.
                if (name!="WaterfallGerudoBottomCeiling")
                    layers.Insert(0,splash with { Mode=Kind.FallFoam,Count=3 });
                if (!layers.Any(l=>l.Mode==Kind.FallMist))
                    layers.Add(splash with { Mode=Kind.FallMist,Count=6 });
                layers.Add(splash with { Mode=Kind.FallDrop,Count=splash.Count*3 });
            }
            if (layers.FirstOrDefault(l=>l.Mode==Kind.SandWall) is {} dust)
                layers.Add(dust with { Mode=Kind.SandGust, Count=80 });
            if (layers.FirstOrDefault(l=>l.Mode==Kind.Generator) is {} glow && name!="SwitchElectric")
                layers.Add(glow with { Mode=Kind.Ion, Count=6 });
            if (name is "LavaHaze_01" or "FldObj_DeathMountain_A_BaseDungeon" && layers.Count!=0)
                layers.Add(layers[0] with { Mode=Kind.Cinder, Count=name=="LavaHaze_01" ? 62 : 460 });
            library._banks.Add(name,[..layers]);
        }
        // The shared charge sprites and the large lens flare live in separate banks.
        if (library._banks.TryGetValue(EyeBank,out var eye) && library._banks.TryGetValue(ChargeBank,out var sparks))
            library._banks[EyeBank]=[..eye,..sparks];
        if (needed.Count!=0) warnings.Add("PTCL: missing "+needed.Count+" effect textures.");
        return library;
    }

    private sealed class Archive
    {
        private readonly BotwEffectBinary _data;
        private readonly bool _wii;
        private readonly List<int> _sections=[];

        internal Archive(byte[] packed)
        {
            var bytes=BotwMapDocument.Decode(packed);
            _wii=bytes.AsSpan().StartsWith("EFTB"u8);
            _data=new(bytes,_wii);
            if (_wii ? _data.U32(4)!=20 : _data.Magic(0)!="VFXB" || _data.U16(10)!=20)
                throw new NotSupportedException("Expected a version 20 BOTW effect archive.");
            Visit(_wii ? 48 : 64,0);
            void Visit(int offset,int depth)
            {
                if (depth>16) throw new InvalidDataException("Invalid PTCL nesting.");
                foreach (var s in _data.Sections(offset))
                {
                    if (_sections.Count>=100000) throw new InvalidDataException("Too many PTCL sections.");
                    _sections.Add(s);
                    Visit(_data.Relative(s,8),depth+1);
                }
            }
        }

        internal List<Emitter> Emitters(CancellationToken token)
        {
            List<Emitter> result=[];
            var r=_data;
            foreach (int set in _sections.Where(s=>r.Magic(s)=="ESET"))
            {
                token.ThrowIfCancellationRequested();
                string effect=r.Text(r.Relative(set,20)+16,64);
                foreach (int node in r.Sections(r.Relative(set,8)))
                {
                    if (r.Magic(node)!="EMTR") continue;
                    int p=r.Relative(node,20);
                    r.Span(p,0xa38);
                    if (Select(effect,r.Text(p+16,64)) is not {} recipe) continue;
                    var scale=r.V3(p+0x9c8)*r.V3(p+0x7a0);
                    // The Z sprite dimension is unused on billboards. Pass the authored
                    // X extent of the emitter volume along with the two sprite dimensions.
                    if (recipe.Mode==Kind.SpringSteam) scale.Z=Math.Clamp(r.F(p+0x85c),1,50);
                    if (recipe.Mode is Kind.FallCrest or Kind.FallSplash or Kind.FallMist)
                    {
                        float extent=Math.Clamp(r.F(p+0x85c),0,100);
                        bool wideCrest=recipe.Mode==Kind.FallCrest && (effect.StartsWith("WaterFall_FldObj_",StringComparison.Ordinal)
                            || effect is "WaterFall_M" or "FldObj_WaterFallFirst_A_02");
                        // A negative span denotes the square spillway around the town fountain.
                        if (effect=="WaterFall_Gerudo_Square") scale.Z=-extent;
                        else if (effect=="WaterFall_Gerudo_Bottom")
                        {
                            scale*=.7f;
                            scale.Z=.26f*scale.X;
                        }
                        else scale.Z=wideCrest ? extent : Math.Clamp(extent,.12f*scale.X,.83f*scale.X);
                    }
                    var rgb=r.V3(p+0x9a8)*r.V3(p+0x7ac);
                    result.Add(new(recipe,r.V3(p+0x770),scale,rgb,Math.Clamp(r.I32(p+0x8b8),1,3600),
                        r.U64(p+0x9f8),r.U64(p+0xa18)));
                }
            }
            return result;
        }

        internal void Decode(HashSet<ulong> needed,Dictionary<ulong,VisualModelTexture> decoded,CancellationToken token)
        {
            var r=_data;
            if (!_wii)
            {
                int table=_sections.FirstOrDefault(s=>r.Magic(s)=="GTNT",-1);
                if (table<0) return;
                Dictionary<ulong,string> names=[];
                for (int t=r.Relative(table,20); t>=0;)
                {
                    ulong id=r.U64(t);
                    if (needed.Contains(id)) names[id]=r.Text(t+16);
                    int step=r.I32(t+8);
                    if (step==0) break;
                    if (step<16) throw new InvalidDataException("Invalid PTCL texture table.");
                    t=checked(t+step);
                }
                if (names.Count==0) return;
                int start=r.Relative(_sections.First(s=>r.Magic(s)=="GRTF"),20);
                using var stream=new MemoryStream(r.Bytes,start,r.Bytes.Length-start);
                var bntx=new Syroot.NintenTools.NSW.Bntx.BntxFile(stream);
                foreach (var (id,name) in names)
                {
                    token.ThrowIfCancellationRequested();
                    if (bntx.Textures.FirstOrDefault(t=>t.Name==name) is not {} texture) continue;
                    try { decoded[id]=ToolboxActorTexture.DecodeEffectSurface(texture); }
                    catch (NotSupportedException) { continue; }
                    needed.Remove(id);
                }
                return;
            }
            foreach (int node in _sections.Where(s=>r.Magic(s)=="TEXR"))
            {
                token.ThrowIfCancellationRequested();
                int t=r.Relative(node,20);
                ulong id=r.U32(t+36);
                if (!needed.Contains(id)) continue;
                int image=r.Sections(r.Relative(node,8)).First(s=>r.Magic(s)=="GX2B");
                try
                {
                    // TEXR+28 is not a byte count. Only GX2B records the packed
                    // length, including padding and mip levels on large surfaces.
                    int bytes=r.I32(image+4);
                    decoded[id]=ToolboxActorTexture.DecodeEffectSurface(id.ToString(),r.U16(t),r.U16(t+2),r.U32(t+16),r.U32(t+20),
                        r.Span(r.Relative(image,20),bytes).ToArray());
                }
                catch (NotSupportedException) { continue; }
                needed.Remove(id);
            }
        }
    }
}
