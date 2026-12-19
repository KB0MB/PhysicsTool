using System.Numerics;
using HKCLTool;

namespace PhysicsTool.Core;

public enum BotwFixKind { CollisionRadius, LocalTravel, RestPose, HelperResponse }
public sealed record BotwCompatibilityFix(BotwFixKind Kind, int Index, string Target, string Change);
public sealed record BotwCompatibilityReport(IReadOnlyList<BotwCompatibilityFix> Fixes, IReadOnlyList<string> Notes);

internal static class BotwCompatibility
{
    // Empirical headgear tuning, not format conversion constants. Every change requires review.
    private const float RadiusScale = .25f, TravelScale = .35f, ResponseScale = .20f;

    internal static BotwCompatibilityReport Review(string path, PhysicsConversionTarget target,
        IReadOnlyList<VisualModelBone>? bones, HkclPlatform platform, IReadOnlyCollection<BotwCompatibilityFix> selected)
    {
        var edits = new Dictionary<BotwCompatibilityFix, Action>();
        var notes = new List<string>();
        Action save;
        if (target == PhysicsConversionTarget.Hkcl)
        {
            var cloth = new HkclService();
            cloth.Load(path);
            InspectCloth(cloth, edits);
            save = () => cloth.SaveHkcl(path, platform);
        }
        else
        {
            save = InspectSupport(path, bones, edits, notes);
        }

        // Recompute against the export rather than trusting indices or values supplied by the UI.
        if (selected.Any(f => !edits.ContainsKey(f)))
            throw new InvalidOperationException("The selected fixes no longer match this conversion. Review compatibility again.");
        foreach (var fix in selected.Distinct()) edits[fix]();
        if (selected.Count > 0) save();
        return new(edits.Keys.ToArray(), notes);
    }

    internal static bool CollarRisk(ParticlePreviewData preview, out float radius, out float travel)
    {
        radius = travel = 0;
        var bones = preview.Bones.ToDictionary(b => b.Index);
        var heads = bones.Values.Where(b => BotwSkeletonNames.Local(b.Name) == "Head").ToArray();
        if (heads.Length != 1 || !bones.TryGetValue(heads[0].ParentIndex, out var neck) ||
            BotwSkeletonNames.Local(neck.Name) != "Neck") return false;
        var head = heads[0];
        var length = Vector3.Distance(head.Position, neck.Position);
        if (!float.IsFinite(length) || length < .001f) return false;
        // Require an actual head attachment, not just a Head collider in a cape's skeleton.
        if (!preview.BoneBindings.Any(binding => bones.TryGetValue(binding.BoneIndex, out var b) &&
                b.ParentIndex == head.Index)) return false;
        uint mask = 0;
        foreach (var c in preview.Colliders)
            if (c.CollisionBit is >= 0 and < 32 && bones.TryGetValue(c.BoneIndex, out var b) &&
                BotwSkeletonNames.Local(b.Name) is "Neck" or "Spine_2" or "Clavicle_L" or "Clavicle_R")
                mask |= 1u << c.CollisionBit;
        var contacts = preview.Particles.Where(p => !p.Fixed && (p.CollisionMask & mask) != 0).ToArray();
        if (contacts.Length == 0 || !contacts.Any(p => p.Position.Y <= head.Position.Y + .1f * length)) return false;
        radius = contacts.Max(p => p.Radius);
        travel = preview.LocalRanges.Select(r => r.MaximumDistance).DefaultIfEmpty().Max();
        return float.IsFinite(radius) && float.IsFinite(travel) && radius >= .4f * length && travel >= length;
    }

    private static void InspectCloth(HkclService cloth, Dictionary<BotwCompatibilityFix, Action> edits)
    {
        foreach (var i in Enumerable.Range(0, cloth.GetClothSummaries().Count))
        {
            if (!CollarRisk(cloth.GetParticlePreview(i), out var radius, out var travel)) continue;
            var name = cloth.GetClothName(i);
            edits.Add(new(BotwFixKind.CollisionRadius, i, name,
                $"Particle radii to 25% (max active radius {radius * 1000:F1} to {radius * RadiusScale * 1000:F1} mm)"), () =>
            {
                var particles = cloth.GetParticleRows(i);
                foreach (var p in particles) p.Radius *= RadiusScale;
                cloth.UpdateParticleRows(i, particles);
            });
            edits.Add(new(BotwFixKind.LocalTravel, i, name,
                $"Local travel to 35% (peak {travel * 1000:F1} to {travel * TravelScale * 1000:F1} mm)"), () =>
            {
                var rows = cloth.GetParticleRows(i).SelectMany(p => cloth.GetParticleRelationships(i, p.Index))
                    .Where(r => r.LocalConstraintIndex >= 0 && r.MaximumDistance > 0).ToArray();
                if (rows.Length == 0) throw new InvalidDataException($"No editable local travel for {name}.");
                foreach (var r in rows) r.MaximumDistance *= TravelScale;
                cloth.UpdateParticleRelationshipRows(i, rows);
            });
        }
    }

    internal static bool RestDifference(BphyssbPoseBone pose, VisualModelBone bone, VisualModelBone parent,
        out Vector3 position, out Vector4 rotation, out float distance, out float angle)
    {
        position = default; rotation = default; distance = angle = 0;
        if (bone.ParentIndex != parent.Index || bone.Index == parent.Index ||
            !Matrix4x4.Invert(parent.WorldMatrix, out var inv) ||
            !Matrix4x4.Decompose(bone.WorldMatrix * inv, out var scale, out var q, out position) ||
            Vector3.DistanceSquared(scale, Vector3.One) > .0001f) return false;
        rotation = new(q.X, q.Y, q.Z, q.W);
        if (rotation.W < 0) rotation = -rotation;
        distance = Vector3.Distance(position, pose.Translation);
        var dot = MathF.Abs(Vector4.Dot(Vector4.Normalize(rotation), Vector4.Normalize(pose.Rotation)));
        angle = 2 * MathF.Acos(MathF.Min(1, dot)) * 180 / MathF.PI;
        return float.IsFinite(distance) && float.IsFinite(angle) && (distance >= .02f || angle >= 15);
    }

    private static SidecarCurveRow? HeadResponse(HelperConnectionRow output, float threshold,
        Dictionary<int, SidecarCurveRow> curves, Dictionary<int, int> uses)
    {
        // Only single, full-weight curve handles. A shared curve would also
        // change an unselected helper, so never adjust it here.
        const int curveHandle = 1;
        if (output.Second != -1 || output.FirstWeight != 1 || output.First >> 16 != curveHandle)
            return null;

        int index = output.First & 0xffff;
        if (!curves.TryGetValue(index, out var curve) || uses[index] != 1 || !curve.Editable)
            return null;
        if (curve.Attribute is < 0 or > 2 || BotwSkeletonNames.Local(curve.DriverName) != "Head")
            return null;

        bool neutralAtRest = curve.Keys.Any(key => key.X == 0 && key.Y == 0);
        return neutralAtRest && curve.Keys.Max(key => Math.Abs(key.Y)) >= threshold ? curve : null;
    }

    private static Vector4[] DampenResponse(SidecarCurveRow curve)
    {
        // X is the input angle. Scale the output and both spline slopes together.
        return curve.Keys.Select(key => new Vector4(key.X, key.Y * ResponseScale,
            key.Z * ResponseScale, key.W * ResponseScale)).ToArray();
    }

    private static Action InspectSupport(string path, IReadOnlyList<VisualModelBone>? bones,
        Dictionary<BotwCompatibilityFix, Action> edits, List<string> notes)
    {
        var doc = BphyssbBridge.Load(path);
        if (doc.Graph is not { } graph || doc.Archive is not { } archive)
            throw new InvalidDataException("Cannot inspect this support graph.");
        var model = (bones ?? []).Where(b => b.Sources.HasFlag(VisualBoneSource.Model))
            .GroupBy(b => BotwSkeletonNames.Local(b.Name)).Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.Single());
        var unique = graph.Bones.Select(BotwSkeletonNames.Local).GroupBy(n => n)
            .Where(g => g.Count() == 1).Select(g => g.Key).ToHashSet();
        var data = SidecarConnectionEditing.Clone(archive.Root.Children.Single());
        var poses = graph.SupportBones;
        var connections = poses.Select(p => SidecarConnectionEditing.Read(data, p.BoneId, false)).ToArray();
        var uses = connections.SelectMany(rows => rows).SelectMany(r => new[] { r.First, r.Second })
            .Where(h => (h >> 16) == 1).CountBy(h => h & 0xffff).ToDictionary();
        var curves = BphyssbBridge.GetDriverGroups(doc).SelectMany(g => SidecarCurveEditing.Read(archive, g, false))
            .DistinctBy(c => c.Index).ToDictionary(c => c.Index);
        var poseEdits = new Dictionary<int, BphyssbPoseBone>();
        var curveEdits = new Dictionary<int, Vector4[]>();
        var mainBones = graph.MainBones.Select(b => b.BoneId).ToHashSet();
        int matched = 0;
        for (var i = 0; i < poses.Count; i++)
        {
            var pose = poses[i];
            var id = pose.BoneId;
            if ((uint)id >= graph.Bones.Count || mainBones.Contains(id)) continue;
            var name = graph.Bones[id];
            var local = BotwSkeletonNames.Local(name);
            if (!unique.Contains(local)) continue;
            var space = (uint)pose.SpaceId < graph.Bones.Count ? BotwSkeletonNames.Local(graph.Bones[pose.SpaceId]) : null;
            if (model.TryGetValue(local, out var bone))
            {
                if (pose.SpaceId == -1) space = model.FirstOrDefault(kv => kv.Value.Index == bone.ParentIndex).Key;
                if (space != null && (pose.SpaceId == -1 || unique.Contains(space)) &&
                    model.TryGetValue(space, out var parent) && parent.Index == bone.ParentIndex)
                {
                    matched++;
                    if (RestDifference(pose, bone, parent, out var position, out var rotation, out var distance, out var angle))
                        edits.Add(new(BotwFixKind.RestPose, id, name,
                            $"Match model rest pose in {space} space ({distance * 1000:F1} mm, {angle:F1} deg difference)"),
                            () => poseEdits.Add(id, pose with { Translation = position, Rotation = rotation }));
                }
            }

            // Only a coupled, strong head bend and vertical lift. Leave linear, mixed,
            // shared and non-neutral curves intact, including independent lateral motion.
            if (space != "Head" || !(local.Contains("Hair", StringComparison.OrdinalIgnoreCase) ||
                local.EndsWith("_Armor", StringComparison.OrdinalIgnoreCase))) continue;
            const int bendVertical = 2, translateY = 4;
            var bend = HeadResponse(connections[i][bendVertical], 1f, curves, uses);
            var lift = HeadResponse(connections[i][translateY], .10f, curves, uses);
            if (bend == null || lift == null ||
                bend.DriverIndex != lift.DriverIndex || bend.Attribute != lift.Attribute) continue;
            edits.Add(new(BotwFixKind.HelperResponse, id, name,
                $"Bend V and Y response to 20% (peak Y key {lift.Keys.Max(k => Math.Abs(k.Y)) * 1000:F1} mm)"), () =>
            {
                curveEdits.Add(bend.Index, DampenResponse(bend));
                curveEdits.Add(lift.Index, DampenResponse(lift));
            });
        }
        if (model.Count == 0) notes.Add("Load the matching armor model to compare rest poses. Curve checks are independent.");
        else if (matched < poses.Count) notes.Add($"Rest poses matched: {matched}/{poses.Count}. Unmatched or ambiguous bindings skipped.");
        return () =>
        {
            var updated = BphyssbBridge.ApplySupportAdjustments(doc, poseEdits, curveEdits);
            BphyssbBridge.Save(updated, path);
            BphyssbBridge.Validate(path);
        };
    }
}
