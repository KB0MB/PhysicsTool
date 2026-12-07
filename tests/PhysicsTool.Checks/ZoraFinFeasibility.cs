using System.Numerics;
using System.Text.Json;
using HKCLTool;

internal static class ZoraFinFeasibility
{
    internal static void Export(ParticlePreviewData data,
        List<(string Clip,double Frame,Dictionary<int,Matrix4x4> Deltas,Dictionary<int,CapsuleProfile> Colliders)> samples,string output)
    {
        var names=data.Bones.ToDictionary(b=>b.Name,b=>b.Index);
        string[] targets=["Neck","Spine_2","Spine_1","Waist"];
        var fin=Enumerable.Range(1,5).Select(i=>names[$"Head_Fin_{i}"]).ToHashSet();
        var particles=data.Particles.OrderBy(p=>p.Index).ToArray();
        var weights=particles.Select(p=>p.Fixed
            ? data.ParticleAttachments.Single(a=>a.ParticleIndex==p.Index).BoneWeights
            : data.LocalRanges.Single(r=>r.ParticleIndex==p.Index).ReferenceBoneWeights).ToArray();
        static float[] V(Vector3 v)=>[v.X,v.Y,v.Z];
        var frames=samples.Select(s=>new{
            s.Clip,s.Frame,
            Points=particles.Select((p,i)=>new[]{(string?)null}.Concat(targets).Select(target=>V(weights[i].Aggregate(Vector3.Zero,(v,w)=>
                v+Vector3.Transform(w.ReferencePosition??p.Position,s.Deltas[target!=null&&fin.Contains(w.BoneIndex)?names[target]:w.BoneIndex])*w.Weight))).ToArray()).ToArray(),
            Colliders=data.Colliders.Select(c=>new{c.Index,Profile=s.Colliders[c.Index]}).ToArray()
        }).ToArray();
        var definition=new{
            targets,
            particles=particles.Select(p=>new{p.Index,p.Fixed,p.Radius,
                Range=p.Fixed?0:data.LocalRanges.Single(r=>r.ParticleIndex==p.Index).MaximumDistance,
                Colliders=data.Colliders.Where(c=>c.CollisionBit>=0&&c.CollisionBit<32&&(p.CollisionMask&(1u<<c.CollisionBit))!=0).Select(c=>c.Index).ToArray()}).ToArray(),
            links=data.Links.Where(l=>l.Kind=="hclStandardLinkConstraintSet"&&l.RestLength.HasValue).Select(l=>new{l.ParticleA,l.ParticleB,l.RestLength}).ToArray(),
            frames
        };
        File.WriteAllText(Path.Combine(output,"feasibility-inputs.json"),JsonSerializer.Serialize(definition,new JsonSerializerOptions{IncludeFields=true}));
        Console.WriteLine($"Exported {frames.Length} native input poses for binding feasibility analysis.");
    }
}
