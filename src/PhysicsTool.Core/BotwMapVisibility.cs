using System.Numerics;
using HKCLTool;

namespace PhysicsTool.Core;

internal sealed class BotwMapVisibility
{
    internal bool Actors = true, Invisible, Far, Links, Terrain = true, MapModel;
    internal enum FireStage { Battle, Patrol, Crater, Defeated }
    internal FireStage? Rudania;
    internal bool VariantVisible(BotwMapActor actor)
    {
        if (Rudania is not {} stage) return MedohVisible(actor.Name);
        string? Tag() => actor.Properties.FirstOrDefault(p=>p.Path=="UniqueName")?.Value;
        return actor.Name switch
        {
            "SitRemainsFire" or "SitRemainsFire_Far" => stage == FireStage.Defeated,
            "RemainsFire_Drone_A_01" => stage == FireStage.Battle &&
                Tag()?.StartsWith("Demo346_4_",StringComparison.Ordinal) != true,
            "VolcanoEruption" or "VolcanoPloom" => stage is FireStage.Battle or FireStage.Patrol,
            "RemainsFire" or "RemainsFire_Far" => Tag() switch
            {
                "RemainsFire_Battle" => stage == FireStage.Battle,
                "RemainsFire_Round" => stage == FireStage.Patrol,
                "RemainsFire_Dungeon" => stage == FireStage.Crater,
                _ => true
            },
            _ => true
        };
    }
    internal bool? MedohDefeated;
    internal bool MedohVisible(string name) => MedohDefeated == null || name switch
    {
        "SitRemainsWind" or "SitRemainsWind_Far" => MedohDefeated.Value,
        "RemainsWind" or "RemainsWind_Far" or "RemainsWind_Barrier_A_01" or "RemainsWind_Battery_A_01" or
            "DgnObj_Battery_A_02" => !MedohDefeated.Value,
        _ => true
    };
    internal const string PastPole = "TwnObj_HyruleCastleAncientPole_Past_A_01";
    private readonly HashSet<int> _hiddenVariants = [];

    // The flashback and present-day pillars share anchors, but some rotations differ.
    // Match only loaded pairs so standalone or moved mod placements remain visible.
    internal void ResolveCastlePoles(IReadOnlyList<BotwMapActor> actors, Func<BotwMapActor,bool> modeled, int? previewPast)
    {
        _hiddenVariants.Clear();
        var present = actors.Where(a => a.Name == "TwnObj_HyruleCastleAncientPole_A_01" && modeled(a)).ToArray();
        if (present.Length == 0) return;
        foreach (var past in actors)
        {
            if (past.Name != PastPole || !modeled(past)) continue;
            foreach (var pole in present)
                if (Vector3.DistanceSquared(past.Transform.Position, pole.Transform.Position) < .01f * .01f)
                    _hiddenVariants.Add(previewPast == past.Index ? pole.Index : past.Index);
        }
    }
    internal static bool IsMapModel(VisualModelMesh mesh) => mesh.Material.Botw is {} material &&
        material.Options.GetValueOrDefault("uking_enable_hide_normal_pass") == 1 &&
        (material.Options.GetValueOrDefault("uking_enable_map_rendering") == 1 ||
         material.Options.GetValueOrDefault("uking_map_color") != 0);
    internal bool ActorVisible(BotwMapActor actor, bool modeled) => (modeled ? Actors : Invisible) &&
        (!actor.Name.EndsWith("_Far", StringComparison.Ordinal) || Far) && !_hiddenVariants.Contains(actor.Index) && VariantVisible(actor);
    internal bool MeshVisible(VisualModelMesh mesh, IReadOnlyList<BotwMapActor> actors)
    {
        // The authored shell is a particle surface, not an opaque wall.
        if (mesh.Name.Contains(":RemainsWind_Barrier_A_01/", StringComparison.Ordinal)) return false;
        if (mesh.Material.Field != null) return Terrain;
        if (mesh.Material.Botw is { MainPass: false }) return false;
        if (IsMapModel(mesh) && !MapModel) return false;
        if (mesh.Name.StartsWith(BotwMapClusters.Prefix, StringComparison.Ordinal)) return Actors;
        return ShrineSceneAssets.MeshActorIndex(mesh) is not {} id || ActorVisible(actors[id], !BotwMapMarker.IsMarker(mesh));
    }
}
