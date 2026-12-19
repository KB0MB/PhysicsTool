using System.Numerics;
using BymlLibrary;

namespace PhysicsTool.Core;

internal sealed record ShrineActorLink(ulong Destination, string Name);
internal sealed record ShrineActorGroup(ulong Hash, string Logic, IReadOnlyList<ulong> Members);
internal sealed record ChestSettings(string Drop, string Mimic);
internal sealed record ShrineActor(int Index, string Name, string Label, ulong Hash, Vector3 Position, Vector3 Rotation,
    Vector3 Scale, ulong PlacementId, uint GroupId, ulong GroupGuid, string MergedPath,
    IReadOnlyList<ShrineActorLink> Links, IReadOnlyList<string> Parameters)
{
    internal Matrix4x4 WorldTransform { get; init; } = Matrix4x4.Identity;
    internal string SourceScene { get; init; } = "";
    internal ChestSettings? Chest { get; init; }
    internal bool FlyingKorok { get; init; }
    internal float OrbitSpeed { get; init; } = 80;
    internal string DungeonIndex { get; init; } = "";
    internal TotkPtcl.WaterTap? WaterTap { get; init; }
    internal float CloudDisappearRatio { get; init; } = 1;
    internal string PresenceFlag { get; init; } = "";
    internal bool PresenceNegated { get; init; }
    // These three effects occupy the dungeon-emergence phase, before the clean falls replace them.
    private bool DungeonEmergenceWater => PresenceFlag == "SageOfZora_AppearDungeon" && Name is
        "SkyObj_WaterFallBottomDirty_A_01" or "SkyObj_WaterFall_LargeDirty_A_01" or "FldObj_WaterFallBottom_A_10" or "FldObj_WaterFallBottom_A_10_Far";
    private bool RitoSnow => PresenceFlag is "SageOfWind_IsRitoVillageSnow" or "SageOfWind_IsRitoPlazaSnow" or "KohgaFinalHint_WithSnow"
        || Name is "TwnObj_CloverCompanySnow_A_01" or "TwnObj_CloverCompanySnow_A_01_Far";
    internal bool CastleBattleCondition => PresenceFlag == "HyruleCastleIncident_Equal_DefeatBlackZelda_Exp";
    internal bool HiddenInSanctum(SanctumPhase phase)
    {
        if (phase == SanctumPhase.All) return false;
        bool battle = phase == SanctumPhase.Battle;
        // On the island the normal interior inherits this test from a merged
        // parent. In LargeDungeonHyruleCastle it is on the building itself.
        if (CastleBattleCondition) return battle == PresenceNegated;
        if (!Groups.Any(g => g.Logic.EndsWith("/Set_HyruleCastle_IslandGround_A_4071.logic.module.ain", StringComparison.Ordinal)))
            return false;
        return Name switch
        {
            "Npc_Zelda_Black_Chase" => phase != SanctumPhase.Approach,
            "Enemy_PhantomGanon" or "Enemy_Army_Manager_005" or "MiasmaLv1_Sphere_5" => !battle,
            "Obj_HeartUtuwa_A_01" => phase != SanctumPhase.Cleared,
            _ => false
        };
    }
    // F-2 tests EnemyKilled_AccidentOfDekutree in actor logic, not Presence.
    // Only preview the village branches; nearby shrine puzzles have their own progression.
    internal bool? ForestRestored
    {
        get
        {
            foreach (var group in Groups)
            {
                if (group.Logic == "Logic/Module/Cave_HyruleForest_0004/Cave_HyruleForest_0004_4199.logic.module.ain" &&
                    Name == "EftLoc_MiasmaAppearance_13") return false;
                if (!group.Logic.StartsWith("Logic/Root/F-2/", StringComparison.Ordinal)) continue;
                if (Name == "EftLoc_LostForest_BlackMist_UnderGround") return false;
                if (Name == "EftLoc_LostForest_WhiteMist_UnderGround") return true;
                if (Name.StartsWith("Npc_Kokiri", StringComparison.OrdinalIgnoreCase))
                    return Label is not ("BeforeEnemyKilled" or "Before_Enemykilled" or "Before_killedEnemy");
                if (Name.StartsWith("BackseatKorok_", StringComparison.Ordinal) ||
                    Name is "Npc_OldKorok" or "KorokRayShaft" or "KorokRayShaftNarrow" or "BGM_KorokVillage_Solved" ||
                    group.Logic.EndsWith("/F-2_0b2c.logic.root.ain", StringComparison.Ordinal)) // shop stock and leaf displays
                    return true;
                if (Name is "BGM_KorokVillage_Unsolved" or "EftLoc_MiasmaAppearance_09" or "EftLoc_LostForest_BlackMist" or "MayoiFogEftLocater" ||
                    Name == "Miasma_Sphere_5" && group.Logic.EndsWith("/F-2_c62c.logic.root.ain", StringComparison.Ordinal))
                    return false;
            }
            return null;
        }
    }
    private bool CraterGloom => Name is "EftLoc_MiasmaAppearace_00" or "EftLoc_MiasmaAppearace_01" or
        "EftLoc_MiasmaAppearance_02" or "EftLoc_MiasmaAppearance_11";
    internal bool RegionalCondition => ForestRestored.HasValue || PresenceCondition || CraterGloom;
    internal bool LightningExterior => Name is "DgnObj_LargeDungeonGerudo_A_02" or "DgnObj_LargeDungeonGerudo_A_02_Far";
    internal bool ThunderheadCondition => PresenceFlag == "GotoFironeZonauRemains_ZonauRemains_AppearsSkyIsland";
    private bool PresenceCondition => LightningExterior || DungeonEmergenceWater || RitoSnow || ThunderheadCondition || PresenceFlag is
        "SageOfWind_IsAfter_TouchSecretStone_Exp" or "SageOfWind_AbnormalWeatherDisappearDemo_Played" or "KohgaFinalHint_NoSnow"
        or "SageOfZora_WashAroundVillageSlime" or "SageOfZora_WashZoraDungeonSlime"
        or "SageOfZora_StatueSlimeCleaned" or "SageOfZora_IsAfter_TouchSecretStone_Exp"
        or "SageOfZora_IsAfter_MeetParkShido_Exp" or "SageOfZora_IsAfter_DefeatBoss_Exp" or "SageOfGerudo_IsAfter_DefeatBoss_Exp"
        or "SageOfGoron_IsAfter_DefeatBoss_Exp" or "SageOfRito_IsAfter_DefeatBoss_Exp";
    internal int SourceIndex { get; init; }
    internal bool HiddenInRegion(bool restored) => ForestRestored is bool state ? state != restored :
        CraterGloom ? restored :
        PresenceCondition && (DungeonEmergenceWater || RitoSnow ? !restored : restored) == PresenceNegated;
    internal int ParentIndex { get; init; } = -1;
    internal Vector3 LocalPosition { get; init; }
    internal IReadOnlyList<ShrineActorGroup> Groups { get; init; } = [];
    internal bool IsMergeParts => Name.StartsWith("FldObj_Tar_MergeParts_", StringComparison.Ordinal);
    public override string ToString() => string.IsNullOrWhiteSpace(Label) ? Name : Name + " / " + Label;
}

internal enum SanctumPhase { Approach, Battle, Cleared, All }

internal sealed class ShrineSceneDocument
{
    internal IReadOnlyList<ShrineActor> Actors { get; }
    internal int UnresolvedLinkCount { get; }
    internal ShrineSceneDocument(List<ShrineActor> actors)
    {
        Actors = actors;
        var hashes = actors.Select(a => a.Hash).ToHashSet();
        UnresolvedLinkCount = actors.Sum(a => a.Links.Count(l => !hashes.Contains(l.Destination)));
    }
    internal static ShrineSceneDocument Load(string path, IEnumerable<string>? roots = null, bool allowMissingActors = false) => Parse(BphscDocument.ReadResource(path, roots), allowMissingActors);
    internal static ShrineSceneDocument Parse(byte[] bytes, bool allowMissingActors = false)
    {
        var root = Byml.FromBinary(bytes).GetMap();
        if (!root.TryGetValue("Actors", out var array))
        {
            if (allowMissingActors) return new([]);
            throw new InvalidDataException("This BANC does not contain an Actors list.");
        }
        if (array.Type != BymlNodeType.Array) throw new InvalidDataException("This BANC has an invalid Actors list.");
        if (array.GetArray().Count > 100000) throw new InvalidDataException("Scene exceeds the 100,000 actor limit.");
        var actors = new List<ShrineActor>();
        foreach (var item in array.GetArray())
        {
            var map = item.GetMap(); var phive = Child(map, "Phive"); var placement = Child(phive, "Placement"); var dynamic = Child(map, "Dynamic");
            var links = new List<ShrineActorLink>();
            if (map.TryGetValue("Links", out var node))
                foreach (var link in node.GetArray()) links.Add(new(Unsigned(link.GetMap(), "Dst"), Text(link.GetMap(), "Name")));
            bool chest = Text(map, "Gyaml").StartsWith("TBox_", StringComparison.Ordinal) &&
                (!dynamic.TryGetValue("Drop__DropActor", out var drop) || drop.Type == BymlNodeType.String) &&
                (!dynamic.TryGetValue("MimicTexture", out var mimic) || mimic.Type == BymlNodeType.String);
            var parameters = dynamic.Where(p => !chest || p.Key is not ("Drop__DropActor" or "MimicTexture"))
                .Select(p => p.Key + ": " + Display(p.Value)).ToArray();
            var presence = Child(map,"Presence");
            float Scalar(string key, float fallback) => !dynamic.TryGetValue(key,out var value) ? fallback :
                value.Type == BymlNodeType.Float ? value.GetFloat() : value.Type == BymlNodeType.Int ? value.GetInt() : fallback;
            actors.Add(new(actors.Count, Text(map, "Gyaml"), Text(map, "Name"), Unsigned(map, "Hash"),
                Vector(map, "Translate", Vector3.Zero), Vector(map, "Rotate", Vector3.Zero), Vector(map, "Scale", Vector3.One),
                Unsigned(placement, "ID"), checked((uint)Unsigned(placement, "GroupID")), Unsigned(placement, "GroupGUID"), Text(dynamic, "BancPath"), links, parameters)
                { Chest = chest ? new(Text(dynamic, "Drop__DropActor"), Text(dynamic, "MimicTexture")) : null,
                  OrbitSpeed = Scalar("Actor_ChallengeChainRing_OrbitSpeed",80),
                  DungeonIndex = Text(dynamic,"DungeonIndexStr"),
                  WaterTap = Text(map,"Gyaml") is TotkPtcl.SmallTap or TotkPtcl.LargeTap
                      ? new(Vector(dynamic,"StartSpeed",new(0,3,0)),Math.Max(0,Scalar("IntervalTime",3))) : null,
                  CloudDisappearRatio = Math.Clamp(Scalar("CloudDisappearRatio",1),0,1),
                  FlyingKorok = Text(map, "Gyaml").StartsWith("BackseatKorok_", StringComparison.Ordinal) &&
                      dynamic.TryGetValue("PlacementType", out var type) && type.Type == BymlNodeType.Int && type.GetInt() == 1,
                  PresenceFlag=Text(presence,"FlagName"), PresenceNegated=presence.TryGetValue("IsNegation",out var negated) && negated.GetBool() });
        }
        if (actors.Select(a => a.Hash).Distinct().Count() != actors.Count) throw new InvalidDataException("Duplicate actor hashes in this BANC; scene selection would be ambiguous.");
        var groupsByActor = new Dictionary<ulong, List<ShrineActorGroup>>();
        if (root.TryGetValue("AiGroups", out var groups) && groups.Type == BymlNodeType.Array)
        {
            foreach (var item in groups.GetArray())
            {
                var map = item.GetMap();
                if (!map.TryGetValue("References", out var references) || references.Type != BymlNodeType.Array) continue;
                var members = references.GetArray().Select(r => r.GetMap()).Where(r => r.ContainsKey("Reference"))
                    .Select(r => Unsigned(r, "Reference")).Distinct().ToArray();
                var group = new ShrineActorGroup(Unsigned(map, "Hash"), Text(map, "Logic"), members);
                foreach (ulong hash in members)
                {
                    if (!groupsByActor.TryGetValue(hash, out var list)) groupsByActor[hash] = list = [];
                    list.Add(group);
                }
            }
        }
        for (int i = 0; i < actors.Count; i++)
            if (groupsByActor.TryGetValue(actors[i].Hash, out var membership)) actors[i] = actors[i] with { Groups = membership };
        return new(actors);
    }
    private static IDictionary<string, Byml> Child(IDictionary<string, Byml> map, string key) => map.TryGetValue(key, out var node) ? node.GetMap() : new Dictionary<string, Byml>();
    private static string Text(IDictionary<string, Byml> map, string key) => map.TryGetValue(key, out var node) ? node.GetString() : "";
    private static ulong Unsigned(IDictionary<string, Byml> map, string key) => map.TryGetValue(key, out var node) ? node.Type switch
    { BymlNodeType.UInt64 => node.GetUInt64(), BymlNodeType.UInt32 => node.GetUInt32(), BymlNodeType.Int64 => checked((ulong)node.GetInt64()), BymlNodeType.Int => checked((ulong)node.GetInt()), _ => throw new InvalidDataException("Invalid actor identifier: " + key) } : 0;
    private static Vector3 Vector(IDictionary<string, Byml> map, string key, Vector3 fallback)
    {
        if (!map.TryGetValue(key, out var node)) return fallback;
        var values = node.GetArray(); if (values.Count != 3) throw new InvalidDataException(key + " must have three coordinates.");
        float Number(Byml v) => v.Type == BymlNodeType.Int ? v.GetInt() : v.GetFloat();
        var result = new Vector3(Number(values[0]), Number(values[1]), Number(values[2]));
        if (!float.IsFinite(result.X) || !float.IsFinite(result.Y) || !float.IsFinite(result.Z)) throw new InvalidDataException("Nonfinite actor coordinates.");
        return result;
    }
    private static string Display(Byml node) => node.Type switch
    {
        BymlNodeType.String => node.GetString(), BymlNodeType.Bool => node.GetBool() ? "true" : "false",
        BymlNodeType.Float => node.GetFloat().ToString("G7", System.Globalization.CultureInfo.InvariantCulture),
        BymlNodeType.Int => node.GetInt().ToString(), BymlNodeType.UInt32 => node.GetUInt32().ToString(),
        BymlNodeType.UInt64 => $"0x{node.GetUInt64():x16}", _ => "[" + node.Type + "]"
    };
}
