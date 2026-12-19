using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using BymlLibrary;
using HKCLTool;
using Res = Syroot.NintenTools.NSW.Bfres;

namespace PhysicsTool.Core;

// Static map previews use the standing effects only, not event or cutscene triggers.
internal sealed record TotkPtcl(Dictionary<string,TotkPtcl.Layer[]> Libraries, TotkPtcl.Instance[] Instances)
{
    internal const string Entrance = "DgnObj_ZonauShrineEntrance_A_01", Gate = "DgnObj_ZonauShrineEntranceGate_A_01";
    internal const string WarpIn = "DgnObj_Small_Warpin_B_02", Goal = "DgnObj_Hrl_GoalSystem_B_01",
        Band = "EftLoc_ZonauBand_01";
    private const string Terminal = "DgnObj_Terminal_A_01", HalfTerminal = "DgnObj_Terminal_A_04",
        ForestDome = "EftLoc_LostForest_BlackMist";
    internal const string TimeDoor = "SkyObj_TempleOfTimeDoor_A_01", TimeStone = "Obj_SecretStone_A_02";
    internal const string Lightroot = "FldObj_MinusFieldCheckPoint_A_01";
    private const string Barrier="DgnObj_RaumiLabo_A_03", Fence="DgnObj_RaumiLabo_A_06",
        Sage="Npc_Zonau_RaumiGolem", Storage="MinusObj_Zonau_RaumiGolem_Storage_A_01",
        HeadA="RaumiGolem_Parts_Head_A", HeadB="RaumiGolem_Parts_Head_B",
        SpiritStone="Obj_SecretStone_A_03", Compass="RaumiGolem_CompassBeam",
        Lamp="MinusObj_RaumiFacility_Lamp_A_06";
    private static bool Capsule(string name) => name is "Obj_ZonauContainer_A_01" or "Obj_ZonauContainer_A_02"
        or "Obj_ZonauContainer_A_03" or "Obj_ZonauContainer_A_04";
    internal static bool SpiritModel(string name) => name is Fence or Sage or Storage || Capsule(name);
    private static bool FacilityLamp(string name) => !name.EndsWith("_OFF",StringComparison.Ordinal) &&
        (name==Lamp || name.StartsWith("MinusObj_RaumiFacility_Lamp_A_01",StringComparison.Ordinal) ||
        name.StartsWith("MinusObj_RaumiFacility_Lamp_A_05",StringComparison.Ordinal));
    internal const string SmallTap="DgnObj_FloatingWaterTap_A_01", LargeTap="DgnObj_FloatingWaterTap_A_02";
    internal const string TempleBottom="DgnObj_LargeDungeonWater_WaterFallBottom_A_01";
    internal const string Pyramid="DgnObj_LargeDungeonGerudo_A_01";
    private const string SandPile="DgnObj_ElectricFragmentsSand_A_03", LightSource="DgnObj_LightSource",
        Mirror="SpObj_LightMirror_A_01", SandVent="AscendingCurrent_LargeDungeonThunder";
    internal const string WindShip="DgnObj_LargeDungeonWind_A_01", Updraft="AscendingCurrent_LargeDungeonWind",
        WeakUpdraft="AscendingCurrent_LargeDungeonWind_Weak";
    private const string SplashBank="EftLoc_DgnObj_WaterFall_Splash";
    internal const string StormCloud="EftLoc_ThuderCloud_Hide_DragonHead";
    private const string FieldWeather="static";
    private const string RingBank="ChallengeChainRing", CloudBank="Ef_Cloud_Single_01",
        FirstIsland="Ef_SeaOfClouds_MiddleFirstIsland", Nest="EftLoc_DrakeNestCloud_Far",
        Crystal="FldObj_ZonauShrine_KeyCrystal", Guide="ZonauShrine_CompassBeam";
    private static bool SkyCrystal(string name) => name==Crystal || name.StartsWith(Crystal+"_",StringComparison.Ordinal);
    private static bool SkyCloud(string name) => name is CloudBank or "Ef_Cloud_Single_02" or
        "Ef_CloudPlacementArea_01" or "Ef_CloudPlacementArea_02" or FirstIsland or Nest;
    private const string SparksBank = "Ef_Env_MiasmaArea_00", SmokeBank = "Ef_Env_MiasmaArea_01";
    private const string RootEffect = "Obj_MinusFieldCheckPoint_AuthenticationMark_Stab";
    private const string HazeBank = "EftLoc_LavaHaze_01", EmberBank = "EftLoc_WellMouth_FireSpark",
        PlumeBank = "EftLoc_BlackSmoke", TorchBank = "DgnObj_Fire_WallBigTorchOn_A_01";
    internal enum Kind { Aura, String, Far, Sparks, Dust, Warp, Mark, Letters, GateDust, Glyphs, Ring,
        Impact, Mist, Spray, Plume, StoneGlow, StoneRing, StoneDust,
        RootGlow, RootAura, RootStripe, RootFall, RootCircle, RootRing, RootLine, RootMark,
        MiasmaSmoke, MiasmaCrawl, MiasmaAsh, MiasmaSpark,
        DarkMist, PaleMist, Furnace, FurnaceChip, CastleHaze, CastleAsh, CastleSpark,
        LavaHaze, LavaSmoke, LavaEmber, TorchSpark,
        Bubble, BurstRing, BurstSheet, BurstDrop,
        WindColumn, WindTrail, LiftSnow, StormWall, Squall, Snowfall, Spindrift, WindArc,
        SandHaze, SandGrain, AirDust, SandLift, VentGrain, BeamDust, BeamGlow, MirrorAura,
        BarrierScreen, WireSpark, LampCone, LampDust, SpiritGlow, SpiritRing, SpiritWave, SpiritDust,
        ConstructDust, EyeGlow, EyeHalo, SocketTrace,
        Supercell, CloudFlash, SheetBolt, Strike, Charge, StrikeSpike, StrikeSpark, StrikeSteam,
        RainMist, RainFar, RainNear,
        CloudPuff, Hoop, HoopDust, FinishScript, CrystalGlow, CrystalDust, CrystalAura, GuideBeam,
        Portal, PortalMotes, Screen, BandVeil, BandLine, SunShaft, ForestMist, Chimney,
        ChasmBed, ChasmRibbon, ChasmSmoke, ChasmSpark, GloomCoil, GloomHaze, GroundSpark,
        SandRoof, SandWall, SandGust, SandGrainAir, SnowSquall, SnowDistant, SnowLocal,
        HearthFlame, HearthGlow, HearthEmber, HearthSmoke, SignalSmoke,
        SpringMist, SpringPlume, SpringDistant, CaveSteam, SpringBubble, TableSteam,
        ShrineInterior, ShrineRim, ShrineBack,
        TearPool, TearMotes, GoalLights, GoalSwirl, BlockRing, BlockRay, PuzzleGlow, Leaves, Twinkle, StartTrail,
        LampLens, LampBeam, FanWind, WingTip, RocketFlame, RocketGlow, RocketChip, ShockGlow, ShockArc,
        HoverRing, HoverWind, StakeGlow }

    private const string Fan="SpObj_WindGenerator_A_01", Wing="SpObj_LiftGeneratorWing_A_01";
    private static string? PuzzleBank(string actor) => actor switch
    {
        "FldObj_KorokGoalBlock_A_02"=>"FldObj_KorokGoalBlock_A_01",
        "FldObj_KorokCatchSeed_A_01"=>"HiddenKorok",
        Fan=>Wing,
        "FldObj_DragonTears_01" or "FldObj_KorokGoalBlock_A_01" or "FldObj_KorokGoal_A_01" or
        "FldObj_KorokStartingBlock_A_01" or "FldObj_KorokPinwheel_A_01" or "Obj_Plant_Korok_A_01" or
        Wing or "SpObj_FlashLight_A_01" or "SpObj_Rocket_A_01" or "SpObj_ElectricBoxGenerator" or
        "SpObj_FloatingStone_A_01" or "SpObj_Pile_A_01"=>actor,
        _=>null
    };

    // InitialBurn fixtures only. Offsets are local fuel positions measured on
    // the models; transform them with the parent before letting heat rise.
    private readonly record struct Hearth(string Bank, float Y, float Width, float Height, float Z=0);
    private const string Stand="Obj_SmallTorch_LowCalc", Brazier="TwnObj_HyruleCastleObject_BigTorchOn_A_01";
    private static Hearth? FireSource(string actor) => actor switch
    {
        "FireWood" or "FireWoodLong"=>new("FireWood",.12f,1.24f,1.38f),
        "FireWood_Uotori" or "SignalFireWood" or "SignalFireWood_ForWell"=>new(actor,.12f,1.24f,1.38f),
        "Item_CookSetOnFire" or "Item_CookSetOnFire_C"=>new("Item_CookSet",-.25f,1.14f,.75f),
        "Item_CookSetOnFire_PanOnly"=>new("Item_CookSet",-.09f,.95f,.58f),
        "TwnObj_BaseCampPoleTorch_A_01"=>new(Stand,2.94f,.67f,.87f),
        "TwnObj_BaseCampBonfire_A_01"=>new(actor,1.09f,2.25f,3.1f),
        "TwnObj_BaseCampBonfire_A_02"=>new(Brazier,1.13f,1.04f,1.29f),
        "TwnObj_BaseCampBonfire_A_03"=>new(Brazier,1.27f,.72f,1.03f),
        "TwnObj_HyruleCastleObject_WallTorchOn_B_01"=>new(Stand,.42f,.51f,.82f,.73f),
        "TwnObj_HyruleCastleObject_WallTorchOn_A_01" or
        "TwnObj_HyruleCastleObject_WallTorchOn_A_01_LowCalc"=>new(Stand,.87f,.54f,.81f,.17f),
        "TwnObj_HyruleCastleObject_TableTorchOn_A_01"=>new(actor,.81f,.16f,.26f),
        "TwnObj_HyruleCastleObject_StandTorchOn_A_01"=>new(Stand,1.76f,.43f,.62f),
        "TwnObj_HyruleCastleObject_BigTorchOn_B_01"=>new(Brazier,.92f,1.42f,1.95f),
        "FidObj_TorchStandOn_A_01"=>new(Stand,1.29f,.78f,1.12f),
        "FldObj_ForestCandle"=>new(actor,1.29f,.78f,1.12f),
        "DgnObj_ElectricStandTorchOn_A_01"=>new(Stand,1.4f,.51f,.78f),
        "TwnObj_City_GerudoTorchStand_A_01"=>new(Stand,1.46f,.61f,.94f,.14f),
        "TwnObj_City_GerudoBonfire_A_01"=>new(actor,.14f,.83f,1.12f),
        "TwnObj_GerudoBonfireStone_A_01"=>new(Brazier,1.65f,1.95f,2.57f,-1.19f),
        "TwnObj_Village_Fishing_FireTorchOn_A_01"=>new("TwnObj_Village_Fishing_FireTorchOn_A_02",2.82f,1.02f,1.32f),
        "TwnObj_Village_Fishing_FireTorchOn_A_02"=>new(actor,4.25f,1.05f,1.37f,1.6f),
        "FldObj_Rito_CampBonfire_A_01" or "FldObj_EnemyBaseCampBonfire_A_01"=>new("FldObj_Rito_CampBonfire_A_01",.48f,4.7f,6.4f),
        _=>null
    };
    private const string CaveBath="EftLoc_HotWater_Steam_CaveHebura", HotPlane="FldObj_HotWaterPlane_A_01";
    private static bool SteamSource(string actor)=>actor is "Steam_Hotspring_01" or "EftLoc_Steam_Hotspring_01" or
        "EftLoc_Goron_Steam_HotSpring_01" or CaveBath or "EftLoc_GoronTable_Steam_00";
    internal enum Climate { Clear, Gerudo, Hebra }
    internal static Climate ClimateFor(string? section) => section switch
    {
        ['A' or 'B' or 'C','-','7' or '8'] => Climate.Gerudo,
        ['A' or 'B' or 'C','-','1' or '2' or '3'] or "D-1" or "D-2" => Climate.Hebra,
        _ => Climate.Clear
    };
    private const string SandOrigin = "SandStorm_Distance_Before_Pyramid", Hazard="Miasma_Sphere_5";
    private static bool Chasm(string name) => name.StartsWith("EftLoc_MiasmaAppear",StringComparison.Ordinal);
    internal sealed record Front(Climate Region, Instance Effects)
    {
        internal float Strength(Vector3 eye)
        {
            // Keep a continuous field across cell boundaries. The snow line rises
            // south of Rito Village; the desert bank stops below the highlands.
            static float Fade(float a,float b,float v)=>Math.Clamp((v-a)/(b-a),0,1);
            if (Region==Climate.Gerudo)
            {
                var p=eye-Effects.World.Translation;
                float edge=new Vector2(p.X/1870,p.Z/1240).Length();
                return Fade(1.05f,.73f,edge)*Fade(275,105,p.Y)*Fade(-56,-8,p.Y);
            }
            float edgeSnow=Fade(-950,-1700,eye.Z)*Fade(-1150,-2400,eye.X);
            return edgeSnow*Fade(105,225,eye.Y)*Fade(1240,840,eye.Y);
        }
    }
    private Front? WeatherSource { get; init; }
    internal Front? Weather { get; private init; }
    internal sealed record WaterTap(Vector3 StartSpeed,float Interval);
    internal readonly record struct BubbleFrame(Vector3 Center,float Radius,float Age,float Burst);
    internal sealed record BubbleSource(WaterTap Tap,bool Large,float Phase)
    {
        // The tap holds one actor. Use its creation offset, move frame and drag;
        // preview a free flight rather than simulating puzzle collisions or rewind.
        internal const float Flight=10;
        internal float Release => (Large ? 43 : 42)/30f;
        internal BubbleFrame Sample(float seconds,Matrix4x4 world)
        {
            float cycle=Release+Flight+Math.Max(1.7f,Tap.Interval);
            float age=(seconds+Phase)%cycle;
            float elapsed=Math.Clamp(age-Release,0,Flight);
            const float drag=.998f;
            float travel=(1-MathF.Pow(drag,elapsed*30))/(30*(1-drag));
            float growth=Math.Clamp(age/Release,0,1);
            growth=growth*growth*(3-2*growth);
            var local=Vector3.UnitY*(1+growth*(Large ? 4 : 2))+Tap.StartSpeed*travel;
            return new(Vector3.Transform(local,world),(Large ? 4 : 2)*growth*Vector3.TransformNormal(Vector3.UnitX,world).Length(),
                age,age-Release-Flight);
        }
    }
    internal sealed record WaterMotion(VisualModelTexture Noise, VisualModelTexture? Detail,
        Vector3 Gravity, float Drag, float Scatter, float Spread, float Jitter, float Sweep, float Start);
    internal sealed record Geometry(float[] Vertices);
    internal sealed record Animation(int Width, int Height, byte[] HalfPixels);
    internal sealed record Layer(Kind Mode, Geometry? Mesh, VisualModelTexture Image, Animation? Path,
        Vector3 Position, Vector3 Rotation, Vector3 Scale, Vector3 Radius, Vector3 Velocity,
        Vector4 Primary, Vector4 Secondary, Vector4[] Colors, Vector4[] Opacity, Vector4[] Sizes,
        float Life, int Count, int Shape, Animation? Motion = null, WaterMotion? Water = null,
        VisualModelTexture? Noise = null, VisualModelTexture? Detail = null, Vector4[]? Anchors = null);
    internal sealed record Patch(Vector4[] Points, Vector3 Center, float Radius);
    internal sealed record Instance(Matrix4x4 World, Layer[] Layers, bool Dirty, bool Shrine, Patch? Gloom = null,
        Patch? Heat = null, BubbleSource? Bubble = null, Vector4[]? Drifts = null, Patch? Sand = null);
    internal Instance? LightBank { get; private init; }
    internal Instance? StormBank { get; private init; }
    internal Dictionary<Kind,Layer> IslandLayers { get; } = [];
    internal readonly record struct Puff(Vector3 Center, Vector2 Size, float Phase, float Life);
    internal Puff[] Puffs { get; private init; } = [];
    private sealed record SurfaceSource(string Actor, Matrix4x4 Inverse, Layer[] Layers, Patch[] Patches, bool Sand=false);
    private Dictionary<int,SurfaceSource> Surfaces { get; } = [];
    private Instance[] Ground { get; init; } = [];
    private ShrineActor[] BathContext { get; init; } = [];
    internal Vector3[] RootMarks { get; private init; } = [];
    private Dictionary<string,Patch[]> Bark { get; } = new();

    internal Layer[] OpenEntrance { get; private init; } = [];
    internal bool HasDevices => Libraries.Values.Any(l=>l.Length>0 && l[0].Mode>=Kind.LampLens);
    internal TotkPtcl Place(IReadOnlyList<ShrineActor> actors, IReadOnlySet<int>? hidden = null, bool restored=false,
        bool openShrines=false, bool activeDevices=false)
    {
        List<Instance> result = [..Ground];
        List<Vector3> marks = [];
        List<Puff> puffs=[];
        var front=restored ? null : WeatherSource;
        if (front?.Region==Climate.Gerudo && actors.FirstOrDefault(a=>a.Name==SandOrigin) is {} anchor)
            front=hidden?.Contains(anchor.Index)==true ? null :
                front with { Effects=front.Effects with { World=anchor.WorldTransform } };
        List<Vector4> hazards=[];
        Dictionary<Layer[],List<Vector4>> fires=[];
        var baths=BathContext.Length>0 ? BathContext :
            Libraries.ContainsKey(CaveBath) ? actors.Where(a=>a.Name==HotPlane).ToArray() : [];
        // The two hatch states occupy the same spot. Keep the weaker stream
        // available if the full current is hidden, without doubling the column.
        var currents=Libraries.ContainsKey(Updraft) ? actors.Where(a=>a.Name==Updraft &&
            hidden?.Contains(a.Index)!=true).Select(a=>a.WorldTransform.Translation).ToArray() : [];
        foreach (var a in actors)
        {
            if (hidden?.Contains(a.Index) == true) continue;
            if (Surfaces.TryGetValue(a.Index,out var source) && source.Actor==a.Name)
            {
                var delta=source.Inverse*a.WorldTransform;
                foreach (var patch in source.Patches)
                    result.Add(source.Sand ? new(delta,source.Layers,false,false,Sand:patch) :
                        new(delta,source.Layers,false,false,Heat:patch));
            }
            if (Libraries.TryGetValue(a.Name,out var layers))
            {
                if (!activeDevices && layers[0].Mode>=Kind.LampLens) continue;
                if (openShrines && OpenEntrance.Length!=0)
                {
                    if (a.Name==Gate) continue;
                    // The room is front-facing and near-only. The beacon is visible from all sides.
                    if (a.Name==Entrance) result.Add(new(a.WorldTransform,OpenEntrance,false,true));
                }
                if (a.Name==CaveBath && PlaceBath(a,layers,baths,hidden,result)) continue;
                if (layers[0].Mode==Kind.HearthFlame)
                {
                    if (!fires.TryGetValue(layers,out var batch)) fires.Add(layers,batch=[]);
                    var center=Vector3.Transform(layers[0].Position,a.WorldTransform);
                    batch.Add(new(center,Vector3.TransformNormal(Vector3.UnitY,a.WorldTransform).Length()));
                    continue;
                }
                if (a.Name==Hazard)
                {
                    hazards.Add(new(a.WorldTransform.Translation,5*Vector3.TransformNormal(Vector3.UnitX,a.WorldTransform).Length()));
                    continue;
                }
                if (layers[0].Mode==Kind.CloudPuff)
                {
                    PlaceClouds(a,layers,puffs);
                    continue;
                }
                if (SkyCrystal(a.Name) && a.DungeonIndex.Length!=0 && IslandLayers.TryGetValue(Kind.GuideBeam,out var beam))
                {
                    // A map can contain several shrine challenges. Never infer the
                    // destination from distance, especially after placement edits.
                    var matches=actors.Where(s=>s.Name==Entrance && s.DungeonIndex==a.DungeonIndex &&
                        hidden?.Contains(s.Index)!=true).Take(2).ToArray();
                    if (matches.Length==1)
                    {
                        var socket=Vector3.Transform(new(0,2.0364f,-2.45f),matches[0].WorldTransform);
                        result.Add(new(a.WorldTransform,[beam with { Position=socket }],false,false));
                    }
                }
                if (a.Name==WeakUpdraft && currents.Any(p=>Vector3.DistanceSquared(p,a.WorldTransform.Translation)<.01f)) continue;
                if (a.WaterTap is {} tap)
                    result.Add(new(a.WorldTransform,layers,false,false,Bubble:new(tap,a.Name==LargeTap,(a.Hash%8000)*.001f)));
                else if (Bark.TryGetValue(a.Name,out var patches))
                    foreach (var patch in patches) result.Add(new(a.WorldTransform,layers,false,false,patch));
                else
                {
                    result.Add(new(a.WorldTransform,layers,a.Name.Contains("Dirty_",StringComparison.Ordinal),a.Name is Entrance or Gate or Goal or WarpIn or Band));
                    if (a.Name==Lightroot && layers.FirstOrDefault(l=>l.Mode==Kind.RootMark) is {} mark)
                        marks.Add(Vector3.Transform(mark.Position,a.WorldTransform));
                }
            }
        }
        if (Libraries.ContainsKey(WindShip) &&
            result.FirstOrDefault(i=>i.Layers==Libraries[WindShip]) is {} ship &&
            ship.Layers.FirstOrDefault(l=>l.Mode==Kind.Squall) is {} mist)
        {
            Layer[] drift=[mist with { Mode=Kind.Spindrift,Count=3 }];
            foreach (var group in actors.Where(a=>a.Name.StartsWith("FldObj_Rito_Snow_A_",StringComparison.Ordinal)
                && !a.Name.EndsWith("_Far",StringComparison.Ordinal) && hidden?.Contains(a.Index)!=true)
                .Select(a=>new Vector4(a.WorldTransform.Translation,(a.Hash%8192)/8192f)).Chunk(64))
                result.Add(new(ship.World,drift,false,false,Drifts:group));
        }
        foreach (var (bank,points) in fires)
            foreach (var group in points.Chunk(64))
                result.Add(new(Matrix4x4.Identity,bank,false,false,Drifts:group));
        if (hazards.Count>0)
        {
            static Vector3 Center(Vector4 p)=>new(p.X,p.Y,p.Z);
            var cancels=actors.Where(a=>a.Name.StartsWith("MiasmaCancel_Sphere_5",StringComparison.Ordinal) &&
                hidden?.Contains(a.Index)!=true).Select(a=>new Vector4(a.WorldTransform.Translation,5*Vector3.TransformNormal(Vector3.UnitX,a.WorldTransform).Length())).ToArray();
            foreach (var group in hazards.Where(p=>!cancels.Any(c=>Vector3.DistanceSquared(Center(p),Center(c))<c.W*c.W))
                .GroupBy(p=>(MathF.Floor(p.X/96),MathF.Floor(p.Y/96),MathF.Floor(p.Z/96))).SelectMany(g=>g.Chunk(64)))
                result.Add(new(Matrix4x4.CreateTranslation(Center(group[0])),Libraries[Hazard],false,false,Drifts:group));
        }
        return this with { Instances = [..result], RootMarks = [..marks], Puffs=[..puffs], Weather=front };
    }

    // Hebra's emitter origins are above the chamber. Use their XZ footprints
    // to select the pool tiles, then emit at the actual surface of each tile.
    private static bool PlaceBath(ShrineActor locator,Layer[] layers,ShrineActor[] baths,
        IReadOnlySet<int>? hidden,List<Instance> result)
    {
        bool found=false;
        foreach (var bath in baths)
        {
            var world=bath.WorldTransform;
            var center=world.Translation;
            var nearest=layers.MinBy(l=>Vector3.DistanceSquared(Vector3.Transform(l.Position,locator.WorldTransform),center))!;
            if (Vector3.DistanceSquared(Vector3.Transform(nearest.Position,locator.WorldTransform),center)>40*40 ||
                !Matrix4x4.Decompose(world,out var scale,out var rotation,out _)) continue;
            found=true;
            if (hidden?.Contains(bath.Index)==true) continue;
            // FldObj_HotWaterPlane_A_01 spans [-5,5] on both local axes.
            var radius=Vector3.Abs(scale)*4.9f;
            float density=Math.Clamp(radius.X*radius.Z/625,.15f,1);
            var patch=layers.Where(l=>l.Position==nearest.Position).Select(l=>l with {
                Position=Vector3.Zero,Radius=radius,Count=(int)MathF.Ceiling(l.Count*density)
            }).ToArray();
            result.Add(new(Matrix4x4.CreateFromQuaternion(rotation)*Matrix4x4.CreateTranslation(center),patch,false,false));
        }
        return found;
    }

    private static void PlaceClouds(ShrineActor actor,Layer[] layers,List<Puff> puffs)
    {
        var world=actor.WorldTransform;
        var random=new Random(unchecked((int)actor.Hash));
        float Signed()=>random.NextSingle()*2-1;
        var axes=new Vector3(Vector3.TransformNormal(Vector3.UnitX,world).Length(),
            Vector3.TransformNormal(Vector3.UnitY,world).Length(),Vector3.TransformNormal(Vector3.UnitZ,world).Length());
        bool area=actor.Name is "Ef_CloudPlacementArea_01" or "Ef_CloudPlacementArea_02";
        bool single=actor.Name is CloudBank or "Ef_Cloud_Single_02";
        foreach (var layer in layers)
        {
            int count=area ? Math.Clamp((int)(axes.Length()/125),3,32) : single ? 1 : layer.Count;
            for (int i=0;i<count;i++)
            {
                var p=layer.Position;
                var size=new Vector2(layer.Scale.X,layer.Scale.Y);
                if (area)
                {
                    // Distribute small banks along the long axis of tall dive volumes.
                    p=new Vector3(Signed(),axes.Y>axes.X ? (i+.5f)*2/count-1 : Signed(),Signed())*.38f;
                    size*=Math.Clamp(axes.Length()/1400,.6f,2.8f);
                }
                else
                {
                    if (!single) p+=new Vector3(Signed(),Signed(),Signed())*layer.Radius*.45f;
                    size*=new Vector2(Math.Max(axes.X,axes.Z),axes.Y);
                    if (actor.Name=="Ef_Cloud_Single_02") size*=new Vector2(1.25f,.54f);
                }
                if (size.X>0 && size.Y>0)
                    puffs.Add(new(Vector3.Transform(p,world),size,random.NextSingle(),layer.Life));
            }
        }
    }

    internal static TotkPtcl? Load(IReadOnlyList<ShrineActor> actors, string root, Func<string,string> resolve,
        Func<string,VisualModelTexture?> texture, List<string> warnings, CancellationToken cancel,
        Func<string,VisualModelData?> localModel, VisualModelData? depths = null, VisualModelTexture? coverage = null,
        bool islands=false,string? surface=null)
    {
        var library = new Dictionary<string,Layer[]>();
        var images = new Dictionary<string,VisualModelTexture?>();
        var banks = new Dictionary<string,Layer[]>();
        var names = actors.Select(a=>a.Name).Distinct(StringComparer.Ordinal);
        var climate=ClimateFor(surface);
        if (climate!=Climate.Clear) names=names.Append(FieldWeather).Distinct(StringComparer.Ordinal);
        if (climate==Climate.Gerudo) names=names.Append(SandOrigin).Distinct(StringComparer.Ordinal);
        List<Layer> regional=[];
        // These three locators live in separate DeepHole files. Import no
        // underground geometry or editable actors into the surface scene.
        string? holeFile=surface switch
        {
            "E-4"=>"Cave_CentralHyrule_0004_Static",
            "E-5"=>"Cave_CentralHyrule_0003_Static",
            "J-1"=>"Cave_Akkala_GroupSet_0000_Dynamic",
            _=>null
        };
        List<ShrineActor> context=[];
        if (holeFile!=null)
        {
            var path=resolve(Path.Combine(root,"Banc","MainField","DeepHole",holeFile+".bcett.byml.zs"));
            if (File.Exists(path))
            try
            {
                context.AddRange(ShrineSceneDocument.Load(path,[root],true).Actors.Where(a=>Chasm(a.Name) &&
                    !actors.Any(b=>b.Name==a.Name && Vector3.DistanceSquared(b.Position,a.Position)<1)));
                names=names.Concat(context.Select(a=>a.Name)).Distinct(StringComparer.Ordinal);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            { warnings.Add("PTCL "+holeFile+": "+ex.Message); }
        }
        if (islands && names.Any(SkyCrystal)) names=names.Append(Guide).Distinct(StringComparer.Ordinal);
        bool storm=depths==null && actors.Any(a=>a.ThunderheadCondition && a.Name=="Ef_CloudPlacementArea_03");
        if (storm) names=names.Concat([StormCloud,FieldWeather]).Distinct(StringComparer.Ordinal);
        List<Layer> weather=[];
        if (depths!=null && names.Contains(Storage)) names=names.Append(Compass).Distinct(StringComparer.Ordinal);
        bool pyramid=depths==null && names.Contains(Pyramid);
        if (pyramid) names=names.Concat([SandPile,LightSource,Mirror]).Distinct(StringComparer.Ordinal);
        bool temple=depths==null && names.Contains(TempleBottom);
        if (temple) names=names.Append(SplashBank).Distinct(StringComparer.Ordinal);
        bool molten = depths != null && (names.Any(n=>n.Contains("Lava",StringComparison.Ordinal) || LitTorch(n)) ||
            depths.Meshes.Any(LavaTile));
        if (depths != null && coverage != null) names = names.Append(SmokeBank).Append(SparksBank);
        if (molten) names = names.Concat([HazeBank,EmberBank,PlumeBank,TorchBank]).Distinct(StringComparer.Ordinal);
        List<Layer> heat = [];
        List<Layer> miasma = [];
        foreach (var name in names)
        {
            bool waterfall = name.Contains("WaterFall",StringComparison.OrdinalIgnoreCase);
            bool terminal = name is Goal or Terminal or HalfTerminal;
            bool weatherBank=storm && name is StormCloud or FieldWeather;
            bool climateBank=climate!=Climate.Clear && name is FieldWeather or SandOrigin;
            bool gloomBank=surface!=null && (Chasm(name) || name==Hazard);
            var hearth=FireSource(name);
            var puzzle=PuzzleBank(name);
            bool thermal=hearth!=null || SteamSource(name);
            bool skyBank=islands && (SkyCloud(name) || SkyCrystal(name) || name is Guide or RingBank or "ChallengeChainRing_Last");
            bool spirit=depths!=null && (SpiritModel(name) || FacilityLamp(name) ||
                name is Barrier or HeadA or HeadB or SpiritStone or Compass);
            if (puzzle==null && !thermal && (depths != null ? !spirit && name is not (Lightroot or SmokeBank or SparksBank or HazeBank or EmberBank or PlumeBank or TorchBank or "EftLoc_LostForest_BlackMist_UnderGround" or
                "EftLoc_LostForest_WhiteMist_UnderGround" or "EftLoc_Blast_Furnace_Smoke" or "EftLoc_MiasmaAppearance_15") :
                name is not (Entrance or Gate or TimeDoor or TimeStone or SmallTap or LargeTap or Updraft or WeakUpdraft or WindShip) &&
                name is not (WarpIn or Band or "KorokRayShaft" or "KorokRayShaftNarrow" or ForestDome) &&
                name is not ("EftLoc_AncientCivilLabo_ChimneySmoke" or "EftLoc_CookSet_Smoke_InWell" or "EftLoc_StableHostel_Effect") &&
                !(pyramid && name is SandPile or LightSource or Mirror or SandVent) && !skyBank && !weatherBank && !waterfall && !terminal &&
                !climateBank && !gloomBank)) continue;
            if (name!=Nest && name.EndsWith("_Far",StringComparison.Ordinal) || Path.GetFileName(name)!=name) continue;
            string FileFor(string bank) => resolve(Path.Combine(root,"Effect",bank+".Nin_NX_NVN.esetb.byml.zs"));
            // Taps create FloatingWater actors. Only the child has a disappearance bank.
            var file = FileFor(puzzle ?? hearth?.Bank ?? name switch { SmallTap=>"DgnObj_FloatingWater_A_01", LargeTap=>"DgnObj_FloatingWater_A_02",
                "Steam_Hotspring_01"=>"EftLoc_Steam_Hotspring_01",
                Hazard=>SparksBank,
                "KorokRayShaft" or "KorokRayShaftNarrow"=>"EftLoc_"+name,
                _ when skyBank && SkyCrystal(name)=>Crystal,
                "ChallengeChainRing_Last"=>RingBank,
                "Ef_Cloud_Single_02" or "Ef_CloudPlacementArea_01" or "Ef_CloudPlacementArea_02"=>CloudBank,
                _ when spirit && FacilityLamp(name)=>Lamp,
                _ when spirit && (name is HeadA or HeadB or Sage or Storage || Capsule(name))=>"Npc_RaumiGolem_Sage",
                WindShip=>"EftLoc_SeaOfClouds_HeburaMountain", _=>name });
            if (!File.Exists(file) && name.Contains("Dirty_",StringComparison.Ordinal))
                file = FileFor(name.Replace("Dirty_","_",StringComparison.Ordinal));
            if (!File.Exists(file)) continue;
            try
            {
                cancel.ThrowIfCancellationRequested();
                if (!banks.TryGetValue(file,out var layers))
                {
                    var map = Byml.FromBinary(BphscDocument.ReadResource(file,[root])).GetMap();
                    var (data,_) = map["PtclBin"].GetBinaryAligned();
                    var ids = map["Textures"].GetArray().Select(x=>x.GetMap())
                        .ToDictionary(t=>t["guid"].GetUInt32(),t=>t["name"].GetString());
                    banks[file]=layers=Read(data,ids,root,resolve,texture,warnings,cancel,waterfall,images,weatherBank,skyBank,name,
                        climateBank ? climate : Climate.Clear,gloomBank);
                }
                if (layers.Length == 0) continue;
                if (puzzle!=null)
                {
                    library.Add(name,name==Fan ? [layers[0] with { Mode=Kind.FanWind, Count=6 }] : layers);
                    continue;
                }
                if (hearth is {} fire)
                {
                    if (layers.FirstOrDefault(l=>l.Mode==Kind.HearthFlame) is not {} flame) continue;
                    flame=flame with { Position=new(0,fire.Y,fire.Z),Scale=new(fire.Width,fire.Height,1),Count=4 };
                    var spark=layers.FirstOrDefault(l=>l.Mode==Kind.HearthEmber) ?? flame with { Life=37 };
                    List<Layer> fitted=[flame,flame with { Mode=Kind.HearthGlow,Count=1 }];
                    if (fire.Height>.3f) fitted.Add(spark with { Mode=Kind.HearthEmber,Scale=flame.Scale,
                        Count=Math.Clamp((int)(fire.Height*13),6,48) });
                    foreach (var smoke in layers.Where(l=>l.Mode is Kind.HearthSmoke or Kind.SignalSmoke))
                        fitted.Add(smoke);
                    library.Add(name,[..fitted]);
                    continue;
                }
                if (climateBank) { regional.AddRange(layers); continue; }
                if (weatherBank) { weather.AddRange(layers); continue; }
                if (name is SmallTap or LargeTap)
                {
                    var fx=texture("DgnObj_FloatingWater_A_Fx");
                    var ind=texture("DgnObj_FloatingWater_A_Ind");
                    if (fx==null || ind==null) continue;
                    var shell=new Layer(Kind.Bubble,null,fx,null,Vector3.Zero,Vector3.Zero,Vector3.One,Vector3.Zero,
                        Vector3.Zero,Vector4.One,Vector4.One,[],[],[],1,1,0,Noise:ind);
                    layers=[shell,..layers];
                }
                if (name is HazeBank or EmberBank or PlumeBank or TorchBank) { heat.AddRange(layers); continue; }
                if (name is SmokeBank or SparksBank) { miasma.AddRange(layers); continue; }
                if (name.Contains("WaterFallBottom",StringComparison.OrdinalIgnoreCase) && localModel(name) is {} model)
                    layers=FitImpact(layers,model);
                library.Add(name,layers);
            }
            catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException)
            { warnings.Add($"PTCL {name}: {e.Message}"); }
        }
        if (depths!=null)
        {
            library.Remove(Compass,out var trace);
            foreach (var name in library.Keys.Where(n=>SpiritModel(n) || FacilityLamp(n) || n is HeadA or HeadB).ToArray())
            {
                cancel.ThrowIfCancellationRequested();
                var fitted=FitSpirit(name,library[name],SpiritModel(name) ? localModel(name) : null,trace);
                if (fitted.Length==0) library.Remove(name);
                else library[name]=fitted;
            }
        }
        // The temple ring bank contains only the contact sheet. Reuse the dungeon
        // splash bank's spray and mist on that ring, not its standalone locator.
        if (temple && library.TryGetValue(TempleBottom,out var bottom) &&
            bottom.FirstOrDefault(l=>l.Mode==Kind.Impact) is {} ring && library.TryGetValue(SplashBank,out var spray))
        {
            var extra=spray.Where(l=>l.Mode is Kind.Mist or Kind.Spray).DistinctBy(l=>l.Mode)
                .Select(l=>l with { Position=ring.Position+Vector3.UnitY*.28f,Radius=ring.Radius,Shape=ring.Shape,
                    Rotation=ring.Rotation,Mesh=null,Count=l.Mode==Kind.Mist ? 17 : 32,
                    Scale=l.Mode==Kind.Mist ? new(5.6f) : new(2.5f),
                    Velocity=Vector3.UnitY*(l.Mode==Kind.Mist ? .046f : .14f),
                    Water=ring.Water! with { Noise=l.Water!.Noise,Detail=null,Gravity=l.Mode==Kind.Mist ? Vector3.Zero : new(0,-.009f,0),
                        Scatter=.042f,Spread=.38f,Jitter=.25f,Drag=.993f } });
            library[TempleBottom]=[..bottom,..extra];
            if (!actors.Any(a=>a.Name==SplashBank)) library.Remove(SplashBank);
        }
        // Extend the hatch's ice chips into a bounded, camera-near weather
        // volume. The environmental bank itself only supplies cloud layers.
        if (actors.Any(a=>a.Name==WindShip) && (library.GetValueOrDefault(Updraft) ??
            library.GetValueOrDefault(WeakUpdraft))?.FirstOrDefault(l=>l.Mode==Kind.LiftSnow) is {} snow)
            library[WindShip]=[..(library.GetValueOrDefault(WindShip) ?? []).OrderBy(l=>l.Mode),
                snow with { Mode=Kind.Snowfall,Count=4096 }];
        var result = new TotkPtcl(library,[]);
        if (library.TryGetValue(Entrance,out var entrance) && entrance.FirstOrDefault(l=>l.Mode==Kind.Aura) is {} spiral)
        {
            try
            {
                var room=ShrineRoom(root,resolve,texture,cancel);
                if (room.Length!=0)
                {
                    var rim=library.GetValueOrDefault(Gate)?.FirstOrDefault(l=>l.Mode==Kind.Warp) ?? spiral;
                    var edge=rim with { Mode=Kind.ShrineRim,Mesh=null,Path=null,Count=1 };
                    result=result with { OpenEntrance=[edge with { Mode=Kind.ShrineBack },..room,edge] };
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            { warnings.Add("Shrine interior: "+ex.Message); }
        }
        // The surface owns the locator, but the cave owns the water planes.
        // Keep these read-only anchors out of the section's placement index.
        if (library.ContainsKey(CaveBath))
            result=result with { BathContext=[..actors.Where(a=>a.Index<0 && a.Name==HotPlane)] };
        if (regional.Count>0)
        {
            // B-7 owns the storm. Other desert sections see the same volume.
            var origin=climate==Climate.Gerudo ? new Vector3(-4040.65f,113,2903.8f) : Vector3.Zero;
            result=result with { WeatherSource=new(climate,new(Matrix4x4.CreateTranslation(origin),
                [..regional.OrderBy(l=>l.Mode)],false,false)) };
        }
        if (context.Count!=0)
            result=result with { Ground=[..context.Where(a=>library.ContainsKey(a.Name)).Select(a=>new Instance(
                Matrix4x4.CreateScale(a.Scale)*Orient(a.Rotation)*Matrix4x4.CreateTranslation(a.Position),library[a.Name],false,false))] };
        if (islands)
        {
            foreach (string name in new[]{RingBank,"ChallengeChainRing_Last",Guide})
                if (library.Remove(name,out var shared))
                    foreach (var layer in shared) result.IslandLayers.TryAdd(layer.Mode,layer);
            foreach (var layers in library.Values)
                if (layers[0].Mode==Kind.CloudPuff) result.IslandLayers.TryAdd(Kind.CloudPuff,layers[0]);
        }
        if (weather.Count>0)
            result=result with { StormBank=new(Matrix4x4.Identity,[..weather.OrderBy(l=>l.Mode)],false,false) };
        if (pyramid)
        {
            // Light is attached to traced segments, not every mirror actor.
            library.Remove(LightSource,out var glow);
            library.Remove(Mirror,out var reflected);
            Layer[] lights=[..glow ?? [],..reflected ?? []];
            if (lights.Length>0) result=result with { LightBank=new(Matrix4x4.Identity,lights,false,false) };
            if (library.Remove(SandPile,out var sand))
            {
                var chip=sand.FirstOrDefault(l=>l.Mode==Kind.SandGrain);
                if (chip!=null)
                {
                    library[Pyramid]=[chip with { Mode=Kind.AirDust,Count=1536 }];
                    if (library.TryGetValue(SandVent,out var vent))
                        library[SandVent]=[..vent,chip with { Mode=Kind.VentGrain,Count=154,Life=vent[0].Life }];
                }
                foreach (var actor in actors)
                {
                    if (!SandFloor(actor.Name) || localModel(actor.Name) is not {} floor ||
                        !Matrix4x4.Invert(actor.WorldTransform,out var inverse)) continue;
                    var patches=SurfacePatches(floor.Meshes,actor.WorldTransform,false,cancel,sand:true,pile:actor.Name==SandPile);
                    if (patches.Length!=0) result.Surfaces[actor.Index]=new(actor.Name,inverse,sand,patches,true);
                }
            }
        }
        if (depths != null && miasma.Count != 0)
        {
            Layer[] layers = [..miasma];
            if (coverage != null)
                result = result with { Ground = GloomPatches(depths,coverage,cancel)
                    .Select(p=>new Instance(Matrix4x4.Identity,layers,false,false,p)).ToArray() };
            foreach (string name in actors.Select(a=>a.Name).Distinct(StringComparer.Ordinal))
            {
                if (!name.StartsWith("MinusObj_MiasmaRoots_",StringComparison.Ordinal) ||
                    name.EndsWith("_Far",StringComparison.Ordinal) || localModel(name) is not {} model) continue;
                var patches = GloomPatches(model,null,cancel).ToArray();
                if (patches.Length == 0) continue;
                result.Bark.Add(name,patches);
                library.Add(name,layers);
            }
        }
        if (depths != null && heat.Count != 0)
        {
            var lava = heat.Where(l=>l.Mode!=Kind.TorchSpark).ToArray();
            var torch = heat.Where(l=>l.Mode is Kind.TorchSpark or Kind.LavaSmoke).ToArray();
            if (lava.Length>0)
                result = result with { Ground = [..result.Ground, ..SurfacePatches(depths.Meshes.Where(LavaTile),Matrix4x4.Identity,false,cancel)
                    .Select(p=>new Instance(Matrix4x4.Identity,lava,false,false,Heat:p))] };
            foreach (var actor in actors)
            {
                bool lit = LitTorch(actor.Name);
                if (!lit && !actor.Name.Contains("Lava",StringComparison.Ordinal) || actor.Name.EndsWith("_Far",StringComparison.Ordinal) ||
                    localModel(actor.Name) is not {} model || !Matrix4x4.Invert(actor.WorldTransform,out var inverse)) continue;
                var layers = lit ? torch : lava;
                if (layers.Length==0) continue;
                var patches=SurfacePatches(model.Meshes,actor.WorldTransform,lit,cancel);
                if (patches.Length>0) result.Surfaces[actor.Index]=new(actor.Name,inverse,layers,patches);
            }
        }
        return library.Count==0 && result.Ground.Length==0 && result.Surfaces.Count==0 && result.LightBank==null &&
            result.StormBank==null && result.WeatherSource==null && result.IslandLayers.Count==0 ? null : result.Place(actors);
    }

    internal static bool SandFloor(string name) => name==SandPile || name.StartsWith("DgnObj_ElectricMerge_A_",StringComparison.Ordinal) ||
        name.StartsWith("DgnObj_LargeDungeonGerudo_",StringComparison.Ordinal);

    private static bool LitTorch(string name) => name is "DgnObj_Fire_WallBigTorchOn_A_01" or
        "DgnObj_Fire_WallBigTorchOn_A_02" or "DgnObj_Fire_BigTorchOn_A_01";
    private static bool LavaTile(VisualModelMesh m) => m.Name.StartsWith("water:",StringComparison.Ordinal) &&
        m.Name.EndsWith("/3",StringComparison.Ordinal);

    // Sample in metres, not model units: a single quad can span hundreds of metres.
    // Store the initial world positions so placement edits need just a delta matrix.
    private static Patch[] SurfacePatches(IEnumerable<VisualModelMesh> meshes, Matrix4x4 world, bool torch, CancellationToken cancel,
        bool sand=false, bool pile=false)
    {
        static Vector3 Cell(Vector3 p) => new(MathF.Floor(p.X),MathF.Floor(p.Y),MathF.Floor(p.Z));
        var points = new Dictionary<Vector3,Vector4>();
        var random = new Random(sand ? 193+(int)world.M41*397+(int)world.M43 : 193);
        foreach (var mesh in meshes)
        {
            int mode=mesh.Material.Totk?.Integers.GetValueOrDefault("totkLava") ?? 0;
            if (sand ? !pile && mesh.Material.Totk?.Integers.GetValueOrDefault("totkDesertSurface")!=1 :
                !torch && mode==0 && !LavaTile(mesh)) continue;
            var v=mesh.Vertices;
            Vector3 Point(int index) => Vector3.Transform(new(v.AsSpan(index*8,3)),world);
            if (torch)
            {
                if (v.Length==0 || !(mesh.Name.StartsWith("Firewood_0__",StringComparison.Ordinal) ||
                    mesh.Name.StartsWith("Zonau__",StringComparison.Ordinal))) continue;
                var min=Point(0); var max=min;
                for (int j=1;j<v.Length/8;j++)
                {
                    var vertex=Point(j);
                    min=Vector3.Min(vertex,min); max=Vector3.Max(vertex,max);
                }
                var wick=(min+max)*.5f+Vector3.UnitY*Math.Clamp((max-min).Length()*.42f,.25f,4);
                points[wick]=new(wick,2+random.NextSingle());
                continue;
            }
            var indices=mesh.Indices;
            for (int i=0;i+2<indices.Length;i+=3)
            {
                if ((i&1023)==0) cancel.ThrowIfCancellationRequested();
                var a=Point((int)indices[i]); var b=Point((int)indices[i+1]); var c=Point((int)indices[i+2]);
                var cross=Vector3.Cross(b-a,c-a);
                float area=cross.Length()*.5f;
                if (!(area>.0001f) || !float.IsFinite(area)) continue;
                if (sand && (Vector3.TransformNormal(new Vector3(v.AsSpan((int)indices[i]*8+3,3)),world).Y<=.25f ||
                    MathF.Abs(cross.Y)<area)) continue;
                bool fall=!sand && (mode is 2 or 3 || MathF.Abs(cross.Y)<area);
                int count=(int)Math.Min(16384,area/(pile ? 7 : sand ? 26 : fall ? 16 : 68)+random.NextSingle());
                for (int j=0;j<count && points.Count<32768;j++)
                {
                    float u=MathF.Sqrt(random.NextSingle());
                    var p=Vector3.Lerp(a,Vector3.Lerp(b,c,random.NextSingle()),u);
                    // Integer part distinguishes pools, falling sheets and torches.
                    points.TryAdd(Cell(p/(pile ? 2 : sand ? 4 : fall ? 3 : 6)),new(p,(fall || pile ? 1 : 0)+random.NextSingle()));
                }
            }
        }
        List<Patch> batches=[];
        foreach (var cell in points.Values.GroupBy(p=>Cell(p.AsVector3()/48)))
        foreach (var batch in cell.Chunk(64))
        {
            var center=Vector3.Zero;
            foreach (var p in batch) center+=p.AsVector3();
            center/=batch.Length;
            batches.Add(new(batch,center,12+batch.Max(p=>Vector3.Distance(center,p.AsVector3()))));
        }
        return [..batches];
    }

    // The environment banks describe volumes, not individual placements. Seed
    // visible triangles only. Ground points stay fixed; bark points stay local.
    private static IEnumerable<Patch> GloomPatches(VisualModelData model, VisualModelTexture? map, CancellationToken cancel)
    {
        var random = new Random(731);
        var points = new List<Vector4>();
        foreach (var mesh in model.Meshes)
        {
            bool ground = map != null;
            if (ground ? !mesh.Name.StartsWith("terrain:MinusField/",StringComparison.Ordinal) :
                mesh.Material.Totk?.Integers.GetValueOrDefault("totkGloom") != 1) continue;
            cancel.ThrowIfCancellationRequested();
            var v = mesh.Vertices;
            Vector3 Read(int corner,int offset) => new(v.AsSpan((int)mesh.Indices[corner]*8+offset,3));
            for (int i=0;i+2<mesh.Indices.Length;i+=3)
            {
                // Terrain triangles cover two square metres; bark triangles vary with LOD.
                if (ground && random.Next(32)!=0) continue;
                var a=Read(i,0); var b=Read(i+1,0); var c=Read(i+2,0);
                var p=(a+b+c)/3;
                var n=Read(i,3)+Read(i+1,3)+Read(i+2,3);
                if (!float.IsFinite(p.LengthSquared()) || !(n.LengthSquared()>.001f)) continue;
                n=Vector3.Normalize(n);
                if (map != null)
                {
                    if (n.Y<.65f || Coverage(map,p)<.54f) continue;
                }
                else
                {
                    float area=.5f*Vector3.Cross(b-a,c-a).Length();
                    if (random.NextSingle()*52>area) continue;
                    p+=n*.42f;
                }
                points.Add(new(p,random.NextSingle()));
            }
            // One uniform upload per batch, independent of the number of particles.
            foreach (var batch in points.Chunk(64))
            {
                Vector3 center=Vector3.Zero;
                foreach (var p in batch) center+=new Vector3(p.X,p.Y,p.Z);
                center/=batch.Length;
                yield return new(batch,center,batch.Max(p=>Vector3.Distance(center,new(p.X,p.Y,p.Z)))+8);
            }
            points.Clear();
        }
    }

    // Match the terrain shader's bilinear miasma_altitude2 sample, including
    // the scene-private MiasmaCancel clearings and the half-texel offset.
    internal static float Coverage(VisualModelTexture map, Vector3 p)
    {
        float x=Math.Clamp(p.X/10+map.Width*.5f-.5f,0,map.Width-1);
        float z=Math.Clamp(p.Z/10+map.Height*.5f-.5f,0,map.Height-1);
        int ix=(int)x, iz=(int)z;
        float Row(int row)
        {
            int start=row*map.Width;
            return float.Lerp(map.Pixels[(start+ix)*4],map.Pixels[(start+Math.Min(ix+1,map.Width-1))*4],x-ix);
        }
        return float.Lerp(Row(iz),Row(Math.Min(iz+1,map.Height-1)),z-iz)/255;
    }

    // Shared bottom effects have no actor-specific socket. Fit the preview to the
    // local waterline; some banks sit behind the curtain if placed at the root.
    private static Layer[] FitImpact(Layer[] layers, VisualModelData model)
    {
        if (!layers.Any(l=>l.Mode==Kind.Impact) || layers.Any(l=>Math.Abs(l.Position.X)>.01f || Math.Abs(l.Position.Z)>.01f))
            return layers;
        var min=new Vector3(float.MaxValue);
        var max=new Vector3(float.MinValue);
        foreach (var mesh in model.Meshes)
        {
            if (!mesh.Name.Contains("WaterFall",StringComparison.OrdinalIgnoreCase)) continue;
            var v=mesh.Vertices;
            for (int i=0;i<v.Length;i+=8)
            {
                if (Math.Abs(v[i+1])>.5f) continue;
                var p=new Vector3(v[i],0,v[i+2]);
                min=Vector3.Min(min,p);
                max=Vector3.Max(max,p);
            }
        }
        if (max.X<=min.X) return layers;
        var center=(min+max)*.5f;
        float halfWidth=layers.Where(l=>l.Mode==Kind.Impact && l.Shape is 12 or 13)
            .Select(l=>Math.Abs(Vector3.Transform(l.Radius,Orient(l.Rotation)).X)).DefaultIfEmpty().Max();
        float stretch=halfWidth>0 ? Math.Clamp(.46f*(max.X-min.X)/halfWidth,1,3) : 1;
        return layers.Select(l=>l.Shape is 12 or 13
            ? l with { Position=l.Position+center, Radius=l.Radius*stretch, Count=Math.Min(512,(int)MathF.Ceiling(l.Count*stretch)) }
            : l with { Position=l.Position+center }).ToArray();
    }

    private static Layer[] Read(byte[] data, Dictionary<uint,string> names, string root, Func<string,string> resolve,
        Func<string,VisualModelTexture?> texture, List<string> warnings, CancellationToken cancel, bool waterfall,
        Dictionary<string,VisualModelTexture?> images, bool weatherBank, bool skyBank, string actor, Climate climate, bool gloomBank)
    {
        int Int(int n) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(n,4));
        int Link(int node,int field)
        {
            int offset = Int(node+field);
            if (offset == -1) return -1;
            if (offset < 32 || offset > data.Length-node-32) throw new InvalidDataException("Bad particle section offset.");
            return node+offset;
        }
        string Tag(int n) => Encoding.ASCII.GetString(data,n,4);
        string Name(int n)
        {
            var span = data.AsSpan(n,Math.Min(128,data.Length-n));
            int end = span.IndexOf((byte)0);
            return Encoding.ASCII.GetString(end<0 ? span : span[..end]);
        }
        if (Tag(0)!="VFXB" || Tag(64)!="ESTA") throw new InvalidDataException("Unsupported VFXB layout.");
        var meshes = new Dictionary<uint,Geometry>();
        // The shared field bank includes unrelated model effects. Weather uses
        // instanced sprites and ribbons, so skip its entire embedded mesh table.
        bool thermal=FireSource(actor)!=null || SteamSource(actor);
        bool puzzle=PuzzleBank(actor)!=null;
        for (int n=64; !puzzle && !thermal && !weatherBank && !skyBank && actor!=FieldWeather && n>=0; n=Link(n,12))
        {
            if (Tag(n)!="G3PR") continue;
            int table = Link(n,8);
            if (table<0 || Tag(table)!="G3NT") continue;
            int fres = Link(n,20);
            if (fres<0 || Tag(fres)!="FRES") continue;
            var file = new Res.ResFile(new MemoryStream(data.AsSpan(fres,Int(fres+28)).ToArray(),false));
            int start = Link(table,20);
            for (int i=0; i<file.Models.Count && i<Int(table+4)/24; i++)
            {
                cancel.ThrowIfCancellationRequested();
                var model = file.Models[i];
                var shape = model.Shapes[0];
                var attributes = new Res.Helpers.VertexBufferHelper(model.VertexBuffers[shape.VertexBufferIndex])
                    .Attributes.ToDictionary(a=>a.Name,a=>a.Data);
                var positions = attributes["_p0"];
                var uv = attributes["_u0"];
                var index = attributes.GetValueOrDefault("_u1");
                var paint = attributes.GetValueOrDefault("_c0");
                var mesh = shape.Meshes[0];
                var faces = mesh.GetIndices().ToArray();
                if (faces.Length > 1_000_000 || faces.Length%3!=0) continue;
                var vertices = new float[faces.Length*10];
                int k=0;
                foreach (var face in faces)
                {
                    int j = checked((int)face+(int)mesh.FirstVertex);
                    var p=positions[j];
                    vertices[k++]=p.X; vertices[k++]=p.Y; vertices[k++]=p.Z;
                    vertices[k++]=index?[j].X ?? 0;
                    vertices[k++]=uv[j].X; vertices[k++]=uv[j].Y;
                    vertices[k++]=paint?[j].X ?? 1; vertices[k++]=paint?[j].Y ?? 1;
                    vertices[k++]=paint?[j].Z ?? 1; vertices[k++]=paint?[j].W ?? 1;
                }
                meshes[(uint)Int(start+i*24)] = new(vertices);
            }
            break;
        }

        VisualModelTexture? Image(string? id)
        {
            if (id==null || Path.GetFileName(id)!=id) return null;
            if (images.TryGetValue(id,out var image)) return image;
            image=texture(id);
            if (image==null && (id=="FieldFire_Fia" || puzzle))
            {
                string file=resolve(Path.Combine(root,"TexToGo",id+".bntx.zs"));
                if (File.Exists(file))
                {
                    try { image=TexToGoTexture.DecodeBntx(BphscDocument.ReadResource(file,[root]),id); }
                    catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
                    { warnings.Add("PTCL "+id+": "+ex.Message); }
                }
            }
            images[id]=image;
            return image;
        }
        var paths = new Dictionary<string,Animation>();
        List<Layer> layers = [];
        for (int set=Link(64,8); set>=0 && Tag(set)=="ESET"; set=Link(set,12))
        {
            string effect = Name(Link(set,20)+16);
            if (thermal && (effect.Contains("Boost",StringComparison.Ordinal) || effect.Contains("_Far",StringComparison.Ordinal))) continue;
            if (climate!=Climate.Clear && effect is not ("Env_HeavySnow_Rito" or "Env_SandStorm" or
                "Field_DesertSand_Lv2" or "Env_SandStormDistance_Before_Pyramid")) continue;
            if (gloomBank && effect.Contains("_Far",StringComparison.Ordinal)) continue;
            if (weatherBank && effect is not ("FieldRain02a" or "FieldRain02b" or "Chm_Lightning" or
                "Chm_LightningSign" or "Env_ThuderCloud_Hide_DragonHead_03")) continue;
            bool timeDoor = effect == "Obj_DungeonEntrance_Active_TimeDoor";
            if (timeDoor) effect = "Obj_DungeonEntrance_Active";
            if (waterfall && (effect.StartsWith("Ply_",StringComparison.Ordinal) ||
                effect.EndsWith("_Far",StringComparison.Ordinal) || effect.Contains("_StartSplash") || effect.Contains("_EndSplash"))) continue;
            for (int node=Link(set,8); node>=0 && Tag(node)=="EMTR"; node=Link(node,12))
            {
                cancel.ThrowIfCancellationRequested();
                int addr = Link(node,20);
                if (addr<0 || addr+0x1028>data.Length) continue;
                string emitter = Name(addr+16);
                string? Slot(int slot) => names.GetValueOrDefault((uint)Int(addr+0xf98+slot*24));
                if (puzzle)
                {
                    // Preview only the sustained state, not the solve, impact or destruction bursts.
                    (Kind Mode,int Slot,int Count,Vector3 Socket)? preview=(effect,emitter) switch
                    {
                        ("Obj_DragonTears_Water","WaterSample_06_DepthDis")=>(Kind.TearPool,0,1,new(0,.04f,0)),
                        ("Obj_DragonTears_Water","DustFloat")=>(Kind.TearMotes,1,44,default),
                        ("Korog_GoalSign_on","Glow")=>(Kind.GoalLights,0,22,default),
                        ("Korog_GoalSign_on","GuruGuru")=>(Kind.GoalSwirl,0,1,default),
                        ("Korog_Sign_toGoal","Grass")=>(Kind.Leaves,0,16,actor=="FldObj_KorokGoal_A_01" ? default : new(0,1.26f,0)),
                        ("Korog_Sign_toGoal","kirakira")=>(Kind.Twinkle,0,12,actor=="FldObj_KorokGoal_A_01" ? default : new(0,1.26f,0)),
                        ("Obj_KorokGoalBlock_GoalSign","Ring_02")=>(Kind.BlockRing,1,3,new(0,1.26f,0)),
                        ("Obj_KorokGoalBlock_GoalSign","Long_Ray_01")=>(Kind.BlockRay,0,2,new(0,1.26f,0)),
                        ("KorokPinwheel_PointLight","Glow")=>(Kind.PuzzleGlow,0,1,new(0,1.12f,.15f)),
                        ("Obj_KorokStartingBlock_Spark_Trail","Glow_00")=>(Kind.PuzzleGlow,0,1,new(0,.61f,0)),
                        ("Obj_KorokStartingBlock_Spark_Trail","Spark_00")=>(Kind.StartTrail,0,15,new(0,.61f,0)),
                        ("Npc_HiddenKorok_DivingCatch_SlowFall","CenterGlow_00")=>(Kind.PuzzleGlow,0,1,new(0,-.15f,0)),
                        ("Npc_HiddenKorok_DivingCatch_SlowFall","Grass_SlowFall_00")=>(Kind.Leaves,0,9,new(0,-.15f,0)),
                        ("Npc_HiddenKorok_DivingCatch_SlowFall","Star_SlowFall_00")=>(Kind.Twinkle,0,8,new(0,-.15f,0)),
                        ("Plant_Korog_Appear","Grass")=>(Kind.Leaves,0,5,new(0,.55f,0)),
                        ("Plant_Korog_Appear","Kira")=>(Kind.Twinkle,0,5,new(0,.55f,0)),
                        ("Obj_FlashLight_SpotLight_Bloom","Center_Glow")=>(Kind.LampLens,0,1,new(0,0,.56f)),
                        ("Obj_FlashLight_SpotLight_Occulusion","Cone_Over_01")=>(Kind.LampBeam,0,1,new(0,0,.56f)),
                        ("Obj_LiftGeneratorWing_A_01_Tail","Wind_C")=>(Kind.WingTip,0,4,default),
                        ("Obj_SpecialPartsRocket_Fire","Fire_Outer_Front")=>(Kind.RocketFlame,0,2,default),
                        ("Obj_SpecialPartsRocket_Fire","Center_Glow")=>(Kind.RocketGlow,1,1,default),
                        ("Obj_SpecialPartsRocket_Fire","Particle")=>(Kind.RocketChip,0,26,default),
                        ("Chm_Electric_GeneratorRod","Glow02")=>(Kind.ShockGlow,0,1,new(0,.48f,.50f)),
                        ("Chm_Electric_GeneratorRod","Elec01")=>(Kind.ShockArc,1,3,new(0,.48f,.50f)),
                        ("Obj_FloatingStone_A_01_SwitchOn","Wind_a")=>(Kind.HoverWind,0,3,default),
                        ("Obj_FloatingStone_A_01_SwitchOn","DistZ_Ring_a")=>(Kind.HoverRing,1,2,default),
                        ("Obj_Pile_Connection","Connection_04_AddNoise_NoShade_DarkEmission_Opa_AvoidBug")=>(Kind.StakeGlow,1,1,default),
                        _=>null
                    };
                    if (preview is {} p && Image(Slot(p.Slot)) is {} atlas && !layers.Any(l=>l.Mode==p.Mode))
                        layers.Add(new(p.Mode,null,atlas,null,p.Socket,Vector3.Zero,V(0xf68)*V(0xcf0),V(0xdb4),Vector3.Zero,
                            C(0xf48),C(0xf58),[],[],[],Math.Clamp(Int(addr+0xe08),1,3600),p.Count,0,
                            Detail:p.Mode==Kind.TearPool ? Image(Slot(2)) : null));
                    continue;
                }
                // Several splash emitters are named Smoke. Identify the material by
                // its actual sampler set, not the artist's label.
                Kind? mode = thermal ? (effect,emitter) switch
                {
                    ("Env_Steam_Hotspring","Haze")=>Kind.SpringMist,
                    ("EftLoc_Goron_Steam_HotSpring_01_Steam","Steam_near")=>Kind.SpringPlume,
                    ("EftLoc_Goron_Steam_HotSpring_01_Steam","Steam_far")=>Kind.SpringDistant,
                    ("EftLoc_HotWater_Steam_CaveHebura","Steam_A_01" or "Steam_B_01")=>Kind.CaveSteam,
                    ("EftLoc_HotWater_Steam_CaveHebura","Bubble_A_01" or "Bubble_B_01")=>Kind.SpringBubble,
                    ("Obj_GoronTable_Steam","SteamRe")=>Kind.TableSteam,
                    ("Chemical_Fire_SignalFireWood" or "Obj_SignalFireWood_Uotori_Smoke_Near" or
                        "Obj_SignalFireWood_ForWell_Smoke_Near","Near" or "Smoke_Near_Curve_00")=>Kind.SignalSmoke,
                    ("Chm_Fire_FireWood" or "Chm_SignalFireWood_Fire","Smoke_Single" or "Smoke_Single_01")=>Kind.HearthSmoke,
                    (_,"Fire_Spark_01" or "Spark" or "FurikakeLowRate_01")=>Kind.HearthEmber,
                    (_,"ObjectFire" or "ObjectFire_01" or "ObjectFire_01_CombinePL" or "ObjectFire_LowCalc" or
                        "Fire_Outside_With_Light_00" or "Fire_OutSide_With_Light_00" or "MainFire" or "Fire_Front_Out_Re_Combine_00")=>Kind.HearthFlame,
                    _=>null
                } : climate!=Climate.Clear ? (climate,effect,emitter) switch
                {
                    (Climate.Hebra,"Env_HeavySnow_Rito","Flake_Near_A_LowCalc")=>Kind.SnowLocal,
                    (Climate.Hebra,"Env_HeavySnow_Rito","Flake_Far_A_LowCalc_01")=>Kind.SnowDistant,
                    (Climate.Hebra,"Env_HeavySnow_Rito","Flake_Far_Mist_B_LowCalc")=>Kind.SnowSquall,
                    (Climate.Gerudo,"Env_SandStormDistance_Before_Pyramid","Roof_Combine_06_LowCalc")=>Kind.SandRoof,
                    (Climate.Gerudo,"Env_SandStormDistance_Before_Pyramid","SandStormReact_12_LowCalc" or "AddSandSmoke__Add_02_LowCalc")=>Kind.SandWall,
                    (Climate.Gerudo,"Env_SandStorm","Moya")=>Kind.SandGust,
                    (Climate.Gerudo,"Env_SandStorm","Chip_01")=>Kind.SandGrainAir,
                    _=>null
                } : gloomBank ? (effect,emitter) switch
                {
                    ("Env_Miasma_OpeningField_Spark_Red","MiasmaSpark_RedOnly_02")=>Kind.GroundSpark,
                    ("Env_DeathMountainMiasma_RootSmoke","Root_01" or "Root_02") or
                    ("Env_DeathMountainMiasma_Tube_Near","Tube_LowColor" or "SmallTube") or
                    ("Env_HyruleCastleMiasma_LowColor","MiasmaTube_A_08_LowColor_AlphaOut" or "MiasmaTube_B_08_LowColor")=>Kind.GloomCoil,
                    _ when emitter.StartsWith("MiasmaSpark",StringComparison.Ordinal)=>Kind.ChasmSpark,
                    _ when emitter.StartsWith("MiasmaHaze",StringComparison.Ordinal) ||
                        emitter.StartsWith("MiasmaFloor_Horizon",StringComparison.Ordinal)=>Kind.GloomHaze,
                    _ when Slot(0)=="MiasmaTentacle_04_Fia" && Slot(2)=="MakeFlowMap_00" =>
                        emitter.Contains("Under",StringComparison.Ordinal) ? Kind.ChasmBed :
                        emitter.Contains("Smoke",StringComparison.Ordinal) ? Kind.ChasmSmoke : Kind.ChasmRibbon,
                    _=>null
                } : skyBank ? (effect,emitter) switch
                {
                    (_,_) when Slot(0)=="Cloud_Impostor_Fia" && Slot(2)=="Vat_CloudImposter_03_Vsp" => Kind.CloudPuff,
                    ("Obj_ChallengeChainRing_Target_LowCalc","Ring_Basic00") => Kind.Hoop,
                    ("Obj_ChallengeChainRing_Target_LowCalc","LoopDust") => Kind.HoopDust,
                    ("Obj_ChallengeChainRing_Target_Last_NoTimeLimit_LowCalc","loopmark_outside") => Kind.FinishScript,
                    ("Obj_ZonauShrine_KeyCrystal_Appear","CenterGlow_00") => Kind.CrystalGlow,
                    ("Obj_ZonauShrine_KeyCrystal_Appear","ZonauDust_00") => Kind.CrystalDust,
                    ("Obj_ZonauShrine_KeyCrystal_Appear","ZonauRing_A_00") => Kind.CrystalAura,
                    ("Obj_ZonauShrineCompassBeam_Wait","ComplexLine_04_NoiseCut_FadeIn") => Kind.GuideBeam,
                    _=>null
                } : weatherBank ? (effect,emitter) switch
                {
                    ("Env_ThuderCloud_Hide_DragonHead_03","SoftZ_CloudFlat" or "Z_CloudFlat_b_Plus1" or "Z_CloudFlat_b_Plus2") => Kind.Supercell,
                    ("Env_ThuderCloud_Hide_DragonHead_03","LightningFlash_a") => Kind.CloudFlash,
                    ("Env_ThuderCloud_Hide_DragonHead_03","Soft_Lightning_a") => Kind.SheetBolt,
                    ("Chm_LightningSign","LightningTex_A") => Kind.Charge,
                    ("Chm_Lightning","Lightning") => Kind.Strike,
                    ("Chm_Lightning","LightningSpike") => Kind.StrikeSpike,
                    ("Chm_Lightning","Spark_Lightning") => Kind.StrikeSpark,
                    ("Chm_Lightning","Steam_01") => Kind.StrikeSteam,
                    ("FieldRain02a","rain_near") => Kind.RainNear,
                    ("FieldRain02a","rain_far") => Kind.RainFar,
                    ("FieldRain02b","rain_middle") => Kind.RainMist,
                    _=>null
                } : waterfall ? (Slot(0),Slot(1),Slot(2)) switch
                {
                    ("FallForm","HazeMask",_) => Kind.Impact,
                    ("Abstract03","HugeSmokeTexA_Alb",_) => Kind.Mist,
                    ("Abstract09","WaterSplash01",_) => Kind.Spray,
                    ("Bsc_Abstract_13_Fi","Abstract03","CloudPtcl02" or "Smoke_01_Fia") => Kind.Plume,
                    _ => null
                } : (effect,emitter) switch
                {
                    ("Obj_DungeonEntrance_WarpIn_Wait_Advance","WarpWait_Back_04_RandomFixed") => Kind.Portal,
                    ("Obj_DungeonEntrance_WarpIn_Wait_Advance","ZonauParticleJailBreak_03") => Kind.PortalMotes,
                    ("Obj_TerminalHalf_Screen","Beam_D_02" or "Beam_E_02") or
                    ("Obj_Terminal_Screen","Beam_A_02" or "Beam_B_02") => Kind.Screen,
                    ("Obj_GoalSystem_ZonauEnergy_LowCalc","ZonauAura_02_LowCalc") => Kind.Aura,
                    ("Obj_GoalSystem_ZonauEnergy_LowCalc","ZonauString_03_LowCalc_Double") => Kind.String,
                    ("Obj_GoalSystem_ZonauEnergy_LowCalc","PointLoop_VtxW_Move_04_ColorAdjust") => Kind.Glyphs,
                    ("Obj_GoalSystem_ZonauEnergy_LowCalc","DustLoop_02_Chip") => Kind.Sparks,
                    ("Obj_ZonauBand","WaveAura_Back" or "WaveAura_Front") => Kind.BandVeil,
                    ("Obj_ZonauBand","WaveLineA" or "WaveLineB") => Kind.BandLine,
                    ("Env_KorokRayshaft" or "Env_KorokRayshaftNarrow","ura") => Kind.SunShaft,
                    ("EftLoc_LostForest_BlackMist","LargeShapeMist_04_ReShape_Back") => Kind.ForestMist,
                    ("Chemical_Fire_Chimney_near","Near") or
                    ("EftLoc_CookSet_Smoke_InWell","BlackSmoke_Near_Curve_00" or "BlackSmoke_Near_Up_00") or
                    ("Obj_StableHostel_Smoke","Smoke_Mouse" or "Smoke") => Kind.Chimney,
                    ("Obj_RaumiLabo_Barrier","Board_03_Side") => Kind.BarrierScreen,
                    ("Obj_RaumiLabo_BarbedWire","Spark_01" or "Spark_02") => Kind.WireSpark,
                    ("Obj_RaumiFacility_Lamp_LightON","Glow_Cone_00") => Kind.LampCone,
                    ("Obj_RaumiFacility_Lamp_LightON","Dust_00") => Kind.LampDust,
                    ("Obj_SecretStone_Spirit_Aura","BackGlow_01") => Kind.SpiritGlow,
                    ("Obj_SecretStone_Spirit_Aura","AuraRing1") => Kind.SpiritRing,
                    ("Obj_SecretStone_Spirit_Aura","Aura02") => Kind.SpiritWave,
                    ("Obj_SecretStone_Spirit_Aura","Particle") => Kind.SpiritDust,
                    ("Npc_RaumiGolem_Sage_ZonauParticle_01","ZonouDust_c") => Kind.ConstructDust,
                    ("Npc_RaumiGolem_Sage_HeadLight_Root","BackGlow_00") => Kind.EyeGlow,
                    ("Npc_RaumiGolem_Sage_HeadLight_Root","Halo_00") => Kind.EyeHalo,
                    ("Obj_RaumiGolemCompassBeam_Wait","ComplexLine_03_NoiseCut") => Kind.SocketTrace,
                    ("Obj_ElectricFragmentsSand_SandScatter","Z_SandSmoke_01") => Kind.SandHaze,
                    ("Obj_ElectricFragmentsSand_SandScatter","Z_Sand_01") => Kind.SandGrain,
                    ("Chm_Updraft_AscendingCurrent_LargeDungeonThunder","Soft_Wind_main") => Kind.SandLift,
                    ("Chm_Light_LargeMirror_Root_Glow","CenterGlow_01_Grenn") => Kind.BeamGlow,
                    ("Obj_LightMirror_Absorb_Keep","SoftZ_CenterAura_00") => Kind.MirrorAura,
                    ("Obj_LightMirror_Absorb_Keep","SmallGlow_01") => Kind.BeamDust,
                    ("Chm_Updraft_LargeDungeonWind_PosAlpha_LowCalc","BottomCircle_03") => Kind.WindArc,
                    ("Chm_Updraft_LargeDungeonWind_PosAlpha_LowCalc","Wind_Cylinder_UpperLook_01") or
                    ("Chm_Updraft_LargeDungeonWind_Weak","Wind_Cylinder_02") => Kind.WindColumn,
                    ("Chm_Updraft_LargeDungeonWind_PosAlpha_LowCalc" or "Chm_Updraft_LargeDungeonWind_Weak","Wind_Main_02") => Kind.WindTrail,
                    ("Chm_Updraft_LargeDungeonWind_Snow","Snow_02_LowCalc") or
                    ("Chm_Updraft_LargeDungeonWind_Weak","Snow_00") => Kind.LiftSnow,
                    ("Env_SeaOfClouds_HeburaMountain_01","Cloud_In_00") => Kind.StormWall,
                    ("EftLoc_SeaOfClouds_HeburaMountain_Invasion","Camera_Cloud_02_LowAlpha") => Kind.Squall,
                    // The far bank repeats the same aura and stripe meshes.
                    (RootEffect,"RootGlow_00") => Kind.RootGlow,
                    (RootEffect,"ZonauAura_A_02_BU") => Kind.RootAura,
                    (RootEffect,"ZonauStripe_A_02_BU") => Kind.RootStripe,
                    (RootEffect,"ZonauDust_Fall_01") => Kind.RootFall,
                    (RootEffect,"ZonauDust_Circle_01") => Kind.RootCircle,
                    (RootEffect,"Zonau_Ring_Combine_00") => Kind.RootRing,
                    (RootEffect,"Zonau_Ring_LineMulti_00") => Kind.RootLine,
                    (RootEffect,"HandMark_Only_Combine") => Kind.RootMark,
                    ("Env_Miasma_OpeningField_Crawl","Miasma_Root") => Kind.MiasmaCrawl,
                    ("Env_Miasma_OpeningField_Crawl","Miasma_Vertical") => Kind.MiasmaSmoke,
                    ("Env_Miasma_OpeningField_Spark_Black","MiasmaSpark_BlackOnly_01") => Kind.MiasmaAsh,
                    ("Env_Miasma_OpeningField_Spark_Red","MiasmaSpark_RedOnly_02") => Kind.MiasmaSpark,
                    ("EftLoc_LostForest_Mist_UnderGround_01","LargeShapeMist_10_Bright") => Kind.DarkMist,
                    ("EftLoc_LostForest_WhiteMist_UnderGround_01","LargeShapeMist_09_Hole_Bright") => Kind.PaleMist,
                    ("EftLoc_Blast_Furnace_Smoke","Smoke_Near_00" or "Smoke_Far_00") => Kind.Furnace,
                    ("EftLoc_Blast_Furnace_Smoke","Zonau_Chip_Near_00" or "Zonau_Chip_Far_00") => Kind.FurnaceChip,
                    ("Env_MiasmaAppearance_15","MiasmaDastPink") => Kind.CastleSpark,
                    ("Env_MiasmaAppearance_15","MiasmaDastRedBlack") => Kind.CastleAsh,
                    ("Env_MiasmaAppearance_15","AirSmoke") => Kind.CastleHaze,
                    ("Env_LavaHaze_01","Haze") => Kind.LavaHaze,
                    ("Env_BlackSmoke","Near") => Kind.LavaSmoke,
                    ("EftLoc_WellMouth_FireSpark","FireSpark_00") => Kind.LavaEmber,
                    ("Chm_Obj_Fire_WallBigTorchOn_A_01_Fire_Boost","Spark") => Kind.TorchSpark,
                    ("Obj_FloatingWater_Disappear_S" or "Obj_FloatingWater_Disappear_L","Ring_Center_01") => Kind.BurstRing,
                    ("Obj_FloatingWater_Disappear_S" or "Obj_FloatingWater_Disappear_L","Ref_Water_Splash_a" or
                        "Ref_Water_Splash_b" or "Splash_spherical") => Kind.BurstSheet,
                    ("Obj_FloatingWater_Disappear_S","ptcl") => Kind.BurstDrop,
                    ("Obj_ZonauShrineEntrance_ZonauSpiral_Near_LowCalc",_) when emitter.StartsWith("SpiralAura_") => Kind.Aura,
                    ("Obj_ZonauShrineEntrance_ZonauSpiral_Near_LowCalc",_) when emitter.StartsWith("SpiralString_") => Kind.String,
                    ("Obj_ZonauShrineEntrance_ZonauSpiral_Near_LowCalc",_) when emitter.StartsWith("SpiralDust_") => Kind.Sparks,
                    ("Obj_ZonauShrineEntrance_ZonauSpiral_Near_LowCalc",_) when emitter.StartsWith("SpiralPointLoop_") => Kind.Glyphs,
                    ("Obj_ShrineEntrance_ZonauSpiral_Far",_) when emitter.StartsWith("StringSpiral_") => Kind.Far,
                    ("Obj_DungeonEntrance_Warp_Wait_BackAura_Advance",_) when emitter.StartsWith("WarpWait_Back_") => Kind.Warp,
                    ("Obj_DungeonEntrance_Warp_Wait_BackAura_Advance",_) when emitter.StartsWith("ZonauParticle") => Kind.Dust,
                    ("Obj_DungeonEntrance_Active","HandMark") => Kind.Mark,
                    ("Obj_DungeonEntrance_ScreenActive","Beam_A_03_LowCalc" or "Beam_B_03_LowCalc") => Kind.Screen,
                    ("Obj_SecretStone_Time_Aura","BackGlow_01") => Kind.StoneGlow,
                    ("Obj_SecretStone_Time_Aura","AuraRing1" or "AuraRing2") => Kind.StoneRing,
                    ("Obj_SecretStone_Time_Aura","Particle") => Kind.StoneDust,
                    ("Obj_DungeonEntrance_Active","String_Base_IN" or "String_Base_OUT") => Kind.Letters,
                    ("Obj_DungeonEntrance_Active","StringBackAura_IN" or "StringBackAura_OUT") => Kind.Ring,
                    ("Obj_DungeonEntrance_Active",_) when emitter.StartsWith("PatternDust_") => Kind.GateDust,
                    _ => null
                };
                if (mode == null || waterfall && data[addr+0xd48]!=0) continue;
                bool stone = mode is Kind.StoneGlow or Kind.StoneRing or Kind.StoneDust;
                bool checkpoint = effect == RootEffect;
                bool miasma = mode is Kind.MiasmaCrawl or Kind.MiasmaSmoke or Kind.MiasmaAsh or Kind.MiasmaSpark;
                bool mist = mode is Kind.DarkMist or Kind.PaleMist;
                bool burst = mode is Kind.BurstRing or Kind.BurstSheet or Kind.BurstDrop;
                bool wind = mode is Kind.WindColumn or Kind.WindTrail or Kind.LiftSnow or Kind.StormWall or Kind.Squall or Kind.WindArc;
                bool desert = mode is >= Kind.SandHaze and <= Kind.MirrorAura;
                bool spirit = mode is >= Kind.BarrierScreen and <= Kind.SocketTrace;
                bool volume = mode is Kind.Furnace or Kind.FurnaceChip or Kind.Chimney or Kind.CastleHaze or Kind.CastleAsh or Kind.CastleSpark
                    or Kind.LavaHaze or Kind.LavaSmoke or Kind.LavaEmber or Kind.TorchSpark;
                int slot = mode switch
                {
                    Kind.HearthFlame when Slot(2)=="Torch_Fire"=>2,
                    Kind.HearthFlame when Slot(0)=="FieldFire_Fia"=>0,
                    Kind.SignalSmoke or Kind.TableSteam=>0,
                    Kind.SpringPlume or Kind.SpringDistant=>2,
                    Kind.Mark or Kind.Ring or Kind.StoneGlow or Kind.StoneDust or Kind.RootGlow or Kind.FurnaceChip
                        or Kind.BurstRing or Kind.BurstSheet or Kind.BurstDrop => 0,
                    Kind.WireSpark or Kind.LampCone or Kind.SpiritGlow or Kind.SpiritDust or Kind.ConstructDust or Kind.EyeHalo => 0,
                    Kind.SheetBolt or Kind.Charge or Kind.HoopDust or Kind.CrystalGlow => 0,
                    Kind.SnowLocal or Kind.SnowDistant or Kind.SandGrainAir => 0,
                    Kind.Plume or Kind.LampDust or Kind.Strike => 2,
                    _ => 1
                };
                var image = Image(Slot(slot));
                if (mode==Kind.HearthFlame && image==null) image=Image(Slot(1));
                if (image==null) continue;
                var geometry = meshes.GetValueOrDefault((uint)Int(addr+0xe18));
                if (skyBank || weatherBank || spirit || desert || wind || stone || miasma || volume || burst ||
                    thermal || mode is Kind.ChasmSpark or Kind.GloomHaze or Kind.GroundSpark or >=Kind.SandGust and <=Kind.SnowLocal or
                    Kind.Sparks or Kind.Dust or Kind.GateDust or Kind.RootGlow or Kind.RootFall or Kind.RootCircle or Kind.PortalMotes) geometry=null;
                else if (!waterfall && geometry==null) continue;
                Animation? vat = null;
                if (!waterfall && Slot(2) is {} key && Path.GetFileName(key)==key && (key.EndsWith("_Vsp") || mode is Kind.Sparks or Kind.HoopDust))
                {
                    if (!paths.TryGetValue(key,out vat))
                    {
                        var source = resolve(Path.Combine(root,"TexToGo",key+".bntx.zs"));
                        if (File.Exists(source))
                        {
                            try { paths[key]=vat=ReadAnimation(BphscDocument.ReadResource(source,[root])); }
                            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
                            { warnings.Add("PTCL "+key+": "+ex.Message); }
                        }
                    }
                    if (mode==Kind.Sparks && vat==null) continue;
                }
                float F(int at) => BitConverter.Int32BitsToSingle(Int(addr+at));
                Vector3 V(int at) => new(F(at),F(at+4),F(at+8));
                Vector4 C(int at) => new(V(at),F(at+12));
                Vector4[] Keys(int count,int at) => Enumerable.Range(0,Math.Clamp(Int(addr+count),0,8)).Select(i=>C(at+i*16)).ToArray();
                int life = Math.Clamp(Int(addr+0xe08),1,3600);
                float rate = Math.Clamp(F(0xd58),0,512);
                int count = geometry==null || waterfall ? (int)MathF.Ceiling(rate*life/(1+Math.Clamp(Int(addr+0xd60),0,3600))) :
                    mode is Kind.Letters or Kind.Glyphs ? (int)rate : 1;
                if (count<=0) continue;
                if (thermal) count=mode switch
                {
                    Kind.HearthSmoke=>Math.Min(10,count), Kind.SignalSmoke=>Math.Min(30,count),
                    Kind.SpringPlume=>14, Kind.SpringDistant=>5, Kind.SpringMist=>10,
                    Kind.CaveSteam=>24, Kind.SpringBubble=>34, Kind.TableSteam=>10, _=>1
                };
                if (climate!=Climate.Clear || gloomBank) count=mode switch
                {
                    Kind.ChasmRibbon=>Math.Clamp((int)MathF.Ceiling(rate*life/(1+Math.Max(0,Int(addr+0xd60)))),2,10),
                    Kind.ChasmSmoke=>3, Kind.ChasmSpark=>Math.Min(count,144), Kind.GroundSpark=>14,
                    Kind.GloomHaze=>Math.Min(count,18),
                    Kind.SandWall=>16, Kind.SandGust=>50, Kind.SandGrainAir=>960,
                    Kind.SnowLocal=>1600, Kind.SnowDistant=>2200, Kind.SnowSquall=>38,
                    _=>1
                };
                if (skyBank) count=mode switch
                {
                    Kind.CloudPuff=>Math.Clamp((int)rate,1,4), Kind.HoopDust=>count,
                    Kind.CrystalDust=>42, Kind.CrystalAura=>2, _=>1
                };
                if (weatherBank) count=mode switch
                {
                    Kind.Supercell=>3, Kind.CloudFlash or Kind.SheetBolt=>1,
                    Kind.Strike=>5*64, Kind.Charge=>4, Kind.StrikeSpike=>14, Kind.StrikeSpark=>72, Kind.StrikeSteam=>6,
                    Kind.RainMist=>8, _=>count*2
                };
                if (spirit) count=mode switch
                {
                    Kind.LampDust=>Math.Min(count,20), Kind.SpiritDust=>Math.Min(count,54),
                    Kind.SpiritWave=>6, _=>1
                };
                // Preview intermittent scatter as sparse drift, not continuous destruction.
                if (desert) count=mode switch
                {
                    Kind.SandHaze=>2, Kind.SandGrain=>12, Kind.BeamDust=>128,
                    Kind.SandLift=>count*3, _=>1
                };
                if (wind) count=mode switch
                {
                    Kind.WindColumn=>16, Kind.StormWall=>24, Kind.Squall=>32,
                    Kind.WindTrail=>count*3, _=>count
                };
                if (mode == Kind.StoneGlow) count=1;
                if (mode == Kind.Chimney) count=Math.Min(count,32);
                if (mode == Kind.StoneRing) count=(int)rate;
                if (mode == Kind.RootGlow) count=1;
                if (burst) count = mode==Kind.BurstRing ? 1 : Math.Clamp((int)rate,1,200);
                if (mode is Kind.LavaHaze or Kind.LavaSmoke) count=1;
                if (mode is Kind.LavaEmber or Kind.TorchSpark) count=mode==Kind.TorchSpark ? 10 : 4;
                if (mode is Kind.RootAura or Kind.RootStripe) count=3;
                // Scale the 20 m spark volume down to one terrain sample.
                if (miasma) count = mode is Kind.MiasmaAsh or Kind.MiasmaSpark ? Math.Clamp((int)rate,1,16) : 1;
                // ELink2 standing event offsets are relative to the actor root.
                // Gate effects attach to the Ef_Authentication bone instead.
                // Only the screen and seal follow Ef_Authentication. The large
                // spiral is animated in the goal's root space.
                Vector3 socket = actor switch
                {
                    // WarpIn has no socket. Match the sloped back-aura mesh at the floor lip.
                    WarpIn => new(0,.65f,-6.35f),
                    Goal when effect != "Obj_GoalSystem_ZonauEnergy_LowCalc" => new(0,2.7573f,6.8f),
                    Terminal or HalfTerminal => new(0,1.7823f,.8f),
                    _ when checkpoint => new(0,2.5f,0),
                    _ when timeDoor => new(0,1.6030432f,1.025f),
                    Entrance or Gate when mode is Kind.Warp or Kind.Dust => new(0,-.25f,-7),
                    Entrance or Gate when mode is Kind.Mark or Kind.Letters or Kind.GateDust or Kind.Ring or Kind.Screen => new(0,2.036405f,-2.45f),
                    Entrance or Gate => new(0,6.25f,-7.25f),
                    _ => Vector3.Zero
                };
                var position = socket + V(0xcc0);
                if (mode==Kind.Screen) position.Z=socket.Z-F(0xcc8);
                var rotation = V(0xcd8);
                int shape = data[addr+0xd90];
                var radius = V(0xdb4);
                WaterMotion? water = null;
                if (waterfall)
                {
                    if (Image(Slot(0)) is not {} noise) continue;
                    var scale = V(0xdc0);
                    radius *= scale;
                    if (shape is 12 or 13)
                    {
                        radius = new(0,0,F(0xdb0)*scale.Z*.5f);
                        position -= Vector3.Transform(radius*F(0xdac),Orient(rotation));
                    }
                    water = new(noise,mode==Kind.Impact ? Image(Slot(2)) : null,V(0xd70)*F(0xd6c),
                        Math.Clamp(F(0xf0),0.01f,1),F(0xefc),F(0xf24)*MathF.PI/180,F(0xd68),F(0xd98),F(0xda0));
                }
                layers.Add(new(mode.Value,geometry,image,vat,position,rotation,V(0xf68)*V(0xcf0),radius,
                    V(0xf04)*F(0xf00),C(0xf48),C(0xf58),Keys(0x80,0x690),Keys(0x84,0x710),Keys(0x90,0x8d0),
                    life,Math.Min(count,climate==Climate.Clear ? 512 : 2400),shape,Water:water,
                    Noise:burst || thermal && slot==0 ? Image(Slot(1)) : mode >= Kind.Portal || desert || wind || checkpoint || miasma || mist || volume ||
                        mode is Kind.BarrierScreen or Kind.SpiritRing or Kind.SpiritWave or Kind.SocketTrace or Kind.Supercell or
                            Kind.StrikeSteam or Kind.RainMist or Kind.CloudPuff or Kind.Hoop or Kind.CrystalAura or Kind.GuideBeam ? Image(Slot(0)) : null,
                    Detail:mode is Kind.Screen or Kind.SunShaft or Kind.Portal or Kind.SandRoof or Kind.SandWall or
                        Kind.ChasmBed or Kind.ChasmRibbon or Kind.ChasmSmoke or Kind.GloomCoil || checkpoint || miasma || mist || volume || burst ||
                        mode is Kind.BarrierScreen or Kind.SpiritWave or Kind.SocketTrace or Kind.Supercell or
                            Kind.CloudFlash or Kind.StrikeSteam or Kind.CrystalAura or Kind.GuideBeam ? Image(Slot(2)) : null));
            }
        }
        // The glyph VSP is a local deformation. Its instances share the VPP
        // trajectories used by the dust emitter in the same spiral.
        var motion=layers.FirstOrDefault(l=>l.Mode==Kind.Sparks)?.Path;
        for (int i=layers.Count-1;i>=0;i--)
            if (layers[i].Mode==Kind.Glyphs)
            {
                if (motion==null || layers[i].Path==null) layers.RemoveAt(i);
                else layers[i]=layers[i] with { Motion=motion, Count=Math.Min(motion.Height,layers[i].Count) };
            }
        return [..layers];
    }

    // The entrance's companion room is in portal space, not a map placement.
    // Decode once per section and share its buffers across all visible shrines.
    private static Layer[] ShrineRoom(string root,Func<string,string> resolve,
        Func<string,VisualModelTexture?> texture,CancellationToken cancel)
    {
        const string modelName=Entrance+"_Dungeon";
        var file=resolve(Path.Combine(root,"Model","DgnObj_ZonauShrineEntrance_A."+modelName+".bfres.mc"));
        if (!File.Exists(file)) return [];
        cancel.ThrowIfCancellationRequested();
        var doc=new ToolboxBfresDocument(TotkMeshCodec.Decode(TotkTerrain.ReadBounded(file,32<<20)));
        var model=((Res.ResFile)doc.Resource).Models.First(m=>m.Name==modelName);
        List<Layer> room=[];
        int remaining=1_500_000;
        foreach (var shape in model.Shapes)
        {
            cancel.ThrowIfCancellationRequested();
            // Exclude the duplicate outer rock, entrance trim and projected decals.
            if (shape.Name.StartsWith("EntranceRock_") || shape.Name.StartsWith("Torii_") ||
                shape.Name.StartsWith("Ground_Decal_") || shape.Name.Contains("Seal_")) continue;
            var refs=model.Materials[shape.MaterialIndex].TextureRefs;
            var id=refs.FirstOrDefault(t=>t.EndsWith("_Alb",StringComparison.Ordinal)) ??
                (shape.Name.StartsWith("Handrail_",StringComparison.Ordinal) ? refs.FirstOrDefault() : null);
            if (id==null || Path.GetFileName(id)!=id || texture(id) is not {} image) continue;
            var mesh=shape.Meshes[0];
            var indices=mesh.GetIndices().ToArray();
            if (indices.Length%3!=0 || indices.Length>remaining) throw new InvalidDataException("Invalid portal triangle count.");
            remaining-=indices.Length;
            var attributes=new Res.Helpers.VertexBufferHelper(model.VertexBuffers[shape.VertexBufferIndex])
                .Attributes.ToDictionary(a=>a.Name,a=>a.Data);
            var positions=attributes["_p0"]; var uv=attributes["_u0"]; var normals=attributes["_n0"];
            var vertices=new float[indices.Length*10];
            int k=0;
            foreach(var index in indices)
            {
                int j=checked((int)index+(int)mesh.FirstVertex);
                var p=positions[j]; var n=normals[j];
                vertices[k++]=p.X; vertices[k++]=p.Y-.44f; vertices[k++]=p.Z-7.25f; vertices[k++]=1;
                vertices[k++]=uv[j].X; vertices[k++]=uv[j].Y;
                vertices[k++]=n.X; vertices[k++]=n.Y; vertices[k++]=n.Z; vertices[k++]=1;
            }
            room.Add(new(Kind.ShrineInterior,new(vertices),image,null,Vector3.Zero,Vector3.Zero,Vector3.One,
                Vector3.Zero,Vector3.Zero,Vector4.One,Vector4.One,[],[],[],1,1,0));
        }
        return [..room];
    }

    private static Layer[] FitSpirit(string name,Layer[] bank,VisualModelData? model,Layer[]? trace)
    {
        if (FacilityLamp(name))
        {
            float height=name==Lamp ? 1.93f : name.Contains("_A_05",StringComparison.Ordinal) ? 1.32f : 2.2f;
            float k=name==Lamp ? 1 : .56f;
            return bank.Select(l=>l with { Position=Vector3.UnitY*height,Scale=l.Scale*k }).ToArray();
        }
        List<Layer> layers=[];
        if (name is Sage or HeadA or HeadB)
        {
            var eye=name==Sage ? new Vector3(.01f,5.5f,.44f) : new Vector3(0,.24f,.15f);
            foreach (var l in bank.Where(l=>l.Mode is Kind.EyeGlow or Kind.EyeHalo))
                layers.Add(l with { Position=eye });
        }
        if (model==null) return [..layers];

        // Sample local attachment points once, not the merged world mesh. Each
        // storage socket also gets its own trace fitted to its front face.
        string material=name switch
        {
            Fence=>"__Mt_Metal_DgnObj_Zonau_Rope_A__", Sage=>"__Mt_ZonauStringBase__",
            Storage=>"__Mt_Rock_LightMineruGolemStorage_", _=>"__Mt_Etc_EggCapsule_A__"
        };
        List<Vector4> anchors=[];
        List<Vector4> sockets=[];
        var random=new Random(901);
        int limit=name switch { Fence=>64, Storage=>10, _=>32 };
        foreach (var mesh in model.Meshes)
        {
            if (!mesh.Name.Contains(material,StringComparison.Ordinal)) continue;
            var v=mesh.Vertices;
            int n=v.Length/8;
            if (n==0) continue;
            Vector3 Point(int i)=>new(v.AsSpan(i*8,3));
            var lo=Point(0); var hi=lo;
            for (int i=1;i<n;i++)
            {
                var p=Point(i);
                lo=Vector3.Min(lo,p); hi=Vector3.Max(hi,p);
            }
            var mid=(lo+hi)*.5f;
            if (name==Storage && sockets.Count<64)
            {
                var half=(hi-lo)*.5f;
                sockets.Add(new(mid.X,mid.Y,hi.Z+.43f,half.X));
                sockets.Add(new(half.Y,random.NextSingle(),0,0));
            }
            for (int i=0;i<limit && anchors.Count<64;i++)
            {
                var p=Point((int)((i+random.NextDouble())*n/limit));
                if (name==Storage) p.Z=hi.Z+.4f;
                else if (Capsule(name)) p=mid+(p-mid)*1.07f;
                anchors.Add(new(p,random.NextSingle()));
            }
        }
        if (anchors.Count>0)
        {
            Vector4[] points=[..anchors];
            foreach (var l in bank.Where(l=>l.Mode is Kind.WireSpark or Kind.ConstructDust).DistinctBy(l=>l.Image))
                layers.Add(l with { Anchors=points,Count=points.Length });
        }
        if (sockets.Count>0 && trace?.FirstOrDefault(l=>l.Mode==Kind.SocketTrace) is {} line)
            layers.Add(line with { Anchors=[..sockets],Count=sockets.Count/2 });
        return [..layers];
    }

    internal static Matrix4x4 Orient(Vector3 r) => Matrix4x4.CreateRotationX(r.X) *
        Matrix4x4.CreateRotationY(r.Y) * Matrix4x4.CreateRotationZ(r.Z);

    private static Animation ReadAnimation(byte[] bytes)
    {
        var file = new Syroot.NintenTools.NSW.Bntx.BntxFile(new MemoryStream(bytes,false));
        var t = file.Textures[0];
        int width=(int)t.Width,height=(int)t.Height;
        // The shrine VAT is tagged as a depth/stencil resource but stores four
        // half floats per texel. Going through RGBA8 loses signed coordinates.
        if (width<1 || height<1 || width>4096 || height>4096 || width*height>1_048_576 ||
            t.Format.ToString()!="D32_FLOAT_S8X24_UINT") throw new InvalidDataException("Unsupported position texture.");
        return new(width,height,ToolboxActorTexture.Deswizzle(t.TextureData[0][0],width,height,8,(int)t.TileMode,(int)t.BlockHeightLog2));
    }
}
