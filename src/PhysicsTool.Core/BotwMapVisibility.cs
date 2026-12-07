using HKCLTool;

namespace PhysicsTool.Core;

internal sealed class BotwMapVisibility
{
    internal bool Actors = true, Invisible, Far, Links, Terrain = true, MapModel;
    internal static bool IsMapModel(VisualModelMesh mesh) => mesh.Material.Botw is {} material &&
        material.Options.GetValueOrDefault("uking_enable_hide_normal_pass") == 1 &&
        (material.Options.GetValueOrDefault("uking_enable_map_rendering") == 1 ||
         material.Options.GetValueOrDefault("uking_map_color") != 0);
    internal bool ActorVisible(BotwMapActor actor, bool modeled) => (modeled ? Actors : Invisible) &&
        (!actor.Name.EndsWith("_Far", StringComparison.Ordinal) || Far);
    internal bool MeshVisible(VisualModelMesh mesh, IReadOnlyList<BotwMapActor> actors)
    {
        if (mesh.Material.Field != null) return Terrain;
        if (mesh.Material.Botw is { MainPass: false }) return false;
        if (IsMapModel(mesh) && !MapModel) return false;
        return ShrineSceneAssets.MeshActorIndex(mesh) is not {} id || ActorVisible(actors[id], !BotwMapMarker.IsMarker(mesh));
    }
}
