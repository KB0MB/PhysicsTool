using System.Collections;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using HKCLTool;

internal static class ZoraFinWeighted
{
    private static readonly JsonSerializerOptions Json=new(){WriteIndented=true};
    private static bool PerVertex=>Environment.GetEnvironmentVariable("ZORA_WEIGHTED_VERTEX")=="1";
    private static int VertexGroup(int v)=>v switch{1 or 3=>0,4 or 5=>1,6 or 7=>2,8 or 9=>3,10 or 11=>4,12 or 13=>5,14=>6,_=>-1};
    internal sealed record LinkConflict(int ParticleA,int ParticleB,double Frame,float RestLength,float ReferenceDistance,float RadiusA,float RadiusB,float Deficit);
    internal sealed record Result(string Clip,float Range,float Link,float Penetration,float Deficit,int ConflictParticle,int ConflictCollider,double ConflictFrame,float LinkDeficit,LinkConflict? WorstLink,IReadOnlyList<LinkConflict> ConflictingLinks);
    internal sealed record Trial(float[] Neck,float[] Spine,float Score,float Range,float Link,float Deficit=0,float LinkDeficit=0);
    internal static void Run(string actor,ParticlePreviewData data,HkclPreviewSimulator originalSolver,
        List<(string Clip,double Frame,Dictionary<int,Matrix4x4> Deltas,Dictionary<int,CapsuleProfile> Colliders)> samples,string output)
    {
        bool verifying=Environment.GetEnvironmentVariable("ZORA_WEIGHTED_VERIFY") is { };
        if(verifying)
        {
            var service=new HkclService();service.Load(Environment.GetEnvironmentVariable("ZORA_WEIGHTED_VERIFY")!);
            int index=Enumerable.Range(0,service.GetClothSummaries().Count).Single(i=>service.GetClothName(i)=="Head_Fin_Havok");
            data=service.GetParticlePreview(index);BotwActorScene.AddParticlePoseReferences(data,service.GetParticleBoneAttachments(index));
        }
        var names=data.Bones.ToDictionary(b=>b.Name,b=>b.Index);
        var fin=Enumerable.Range(1,5).Select(i=>names[$"Head_Fin_{i}"]).ToArray();
        if(Environment.GetEnvironmentVariable("ZORA_WEIGHTED_REUSE")=="1")
        {
            using var saved=JsonDocument.Parse(File.ReadAllText(Path.Combine(output,"weighted-search.json")));
            var trial=saved.RootElement.GetProperty("best").Deserialize<Trial>()!;
            Export(actor,output,fin,names["Neck"],names["Spine_2"],trial.Neck,trial.Spine);return;
        }
        var lists=data.LocalRanges.Select(r=>(List:r.ReferenceBoneWeights,Vertex:r.ReferenceVertex)).Concat(data.ParticleAttachments.Select(a=>(List:a.BoneWeights,Vertex:a.ParticleIndex)))
            .DistinctBy(l=>l.List).Select(l=>(l.List,l.Vertex,Original:l.List.ToArray())).ToArray();
        var groups=samples.GroupBy(s=>s.Clip).Select(g=>g.Take(g.Count()-1).ToArray()).Where(g=>g.Length>0).ToArray();
        var particles=data.Particles.ToDictionary(p=>p.Index);
        var links=data.Links.Where(l=>l.Kind=="hclStandardLinkConstraintSet"&&l.RestLength.HasValue).ToArray();
        var colliders=particles.Values.ToDictionary(p=>p.Index,p=>data.Colliders.Where(c=>c.CollisionBit>=0&&c.CollisionBit<32&&(p.CollisionMask&(1u<<c.CollisionBit))!=0).ToArray());
        var trials=new List<Trial>();var cache=new Dictionary<string,(Trial Trial,List<Result> Results)>();
        (Trial Trial,List<Result> Results) Evaluate(float[] neck,float[] spine)
        {
            string key=string.Join(",",neck.Concat(spine).Select(v=>v.ToString("R",System.Globalization.CultureInfo.InvariantCulture)));
            if(cache.TryGetValue(key,out var cached))return cached;
            foreach(var list in lists)
            {
                list.List.Clear();list.List.AddRange(Blend(list.Original,fin,names["Neck"],names["Spine_2"],neck,spine,list.Vertex));
            }
            var solver=new HkclPreviewSimulator(data);solver.SetWindProfile(originalSolver.WindProfile);
            solver.SolverIterations=int.Parse(Environment.GetEnvironmentVariable("ZORA_WEIGHTED_ITERATIONS")??"1");
            var results=new List<Result>();
            foreach(var group in groups)
            {
                float range=0,link=0,penetration=0,deficit=0,linkDeficit=0;int conflictParticle=-1,conflictCollider=-1;double conflictFrame=0;
                LinkConflict? worstLinkConflict=null;
                var conflictingLinks=new Dictionary<(int,int),LinkConflict>();
                for(int step=0;step<group.Length*2;step++)
                {
                    var sample=group[step%group.Length];solver.SetInputBoneDeltas(sample.Deltas);
                    if(step==0)solver.Reset();else if(step%group.Length==0)solver.RebaseInputPose();
                    solver.Step(1f/60);var positions=solver.GetPositions();
                    var centers=new Dictionary<int,Vector3>();var radii=new Dictionary<int,float>();
                    foreach(var p in data.Particles.Where(p=>p.Fixed)){centers[p.Index]=positions[p.Index];radii[p.Index]=0;}
                    foreach(var r in data.LocalRanges)
                    {
                        var p=particles[r.ParticleIndex];if(p.Fixed)continue;
                        var center=r.ReferenceBoneWeights.Aggregate(Vector3.Zero,(v,w)=>v+Vector3.Transform(w.ReferencePosition??p.Position,sample.Deltas[w.BoneIndex])*w.Weight);
                        centers[p.Index]=center;radii[p.Index]=r.MaximumDistance;
                        range=Math.Max(range,Vector3.Distance(center,positions[p.Index])-r.MaximumDistance);
                        foreach(var c in colliders[p.Index])
                        {
                            penetration=Math.Max(penetration,p.Radius-sample.Colliders[c.Index].SignedDistance(positions[p.Index],Vector3.UnitX,out _));
                            float geometricConflict=p.Radius-sample.Colliders[c.Index].SignedDistance(center,Vector3.UnitX,out _)-r.MaximumDistance;
                            if(geometricConflict>deficit){deficit=geometricConflict;conflictParticle=p.Index;conflictCollider=c.Index;conflictFrame=sample.Frame;}
                        }
                    }
                    foreach(var l in links)
                    {
                        link=Math.Max(link,Math.Abs(Vector3.Distance(positions[l.ParticleA],positions[l.ParticleB])-l.RestLength!.Value));
                        if(centers.TryGetValue(l.ParticleA,out var a)&&centers.TryGetValue(l.ParticleB,out var b))
                        {
                            float distance=Vector3.Distance(a,b);
                            float gap=Math.Abs(distance-l.RestLength!.Value)-radii[l.ParticleA]-radii[l.ParticleB];
                            var failure=new LinkConflict(l.ParticleA,l.ParticleB,sample.Frame,l.RestLength.Value,distance,radii[l.ParticleA],radii[l.ParticleB],gap);
                            if(gap>linkDeficit){linkDeficit=gap;worstLinkConflict=failure;}
                            if(gap>0&&(!conflictingLinks.TryGetValue((l.ParticleA,l.ParticleB),out var prior)||gap>prior.Deficit))
                                conflictingLinks[(l.ParticleA,l.ParticleB)]=failure;
                        }
                    }
                    if(positions.Values.Any(p=>!float.IsFinite(p.LengthSquared())))throw new Exception("Nonfinite weighted solve.");
                }
                if(solver.NumericalResetCount!=0)throw new Exception("Weighted solve reset.");
                results.Add(new(group[0].Clip,range,link,penetration,deficit,conflictParticle,conflictCollider,conflictFrame,linkDeficit,worstLinkConflict,conflictingLinks.Values.OrderByDescending(c=>c.Deficit).ToArray()));
            }
            float worstRange=results.Max(r=>r.Range),worstLink=results.Max(r=>r.Link);
            float conflict=results.Max(r=>r.Deficit);
            float linkConflict=results.Max(r=>r.LinkDeficit);
            var trial=new Trial(neck.ToArray(),spine.ToArray(),worstRange+worstLink+100*(conflict+linkConflict)+10*results.Max(r=>r.Penetration),worstRange,worstLink,conflict,linkConflict);
            trials.Add(trial);Console.WriteLine($"WEIGHT {trials.Count} score={trial.Score} range={trial.Range} link={trial.Link}");
            return cache[key]=(trial,results);
        }
        int dimension=PerVertex?7:5;
        var baseline=Evaluate(new float[dimension],new float[dimension]);
        if(verifying)
        {
            File.WriteAllText(Path.Combine(output,"weighted-verification.json"),JsonSerializer.Serialize(new{iterations=Environment.GetEnvironmentVariable("ZORA_WEIGHTED_ITERATIONS")??"1",results=baseline.Results},Json));
            return;
        }
        var best=Evaluate(PerVertex?[0,.25f,.5f,.75f,.75f,.75f,1]:[0,0,1,1,1],new float[dimension]);
        if(Environment.GetEnvironmentVariable("ZORA_WEIGHTED_SEED") is { } seedPath)
        {
            using var seedJson=JsonDocument.Parse(File.ReadAllText(seedPath));var seed=seedJson.RootElement.GetProperty("best").Deserialize<Trial>()!;
            if(seed.Neck.Length!=dimension)throw new Exception("Weighted seed dimension differs.");
            var check=Evaluate(seed.Neck,seed.Spine);if(check.Trial.Score<best.Trial.Score)best=check;
        }
        var feasible=Evaluate(PerVertex?new float[7]:[1,0,0,0,0],PerVertex?Enumerable.Repeat(1f,7).ToArray():[0,1,1,1,1]);
        if(feasible.Trial.Score<best.Trial.Score)best=feasible;
        foreach(var start in PerVertex?new[]{new float[]{0,0,.25f,.5f,.75f,.75f,1}}:new[]{new float[]{0,.25f,.5f,.75f,1},new float[]{0,0,0,1,1}})
        {
            var check=Evaluate(start,new float[dimension]);if(check.Trial.Score<best.Trial.Score)best=check;
        }
        for(int pass=0;pass<4;pass++)
        {
            float before=best.Trial.Score;
            for(int bone=0;bone<dimension;bone++)
            {
                var seed=best.Trial;
                var choices=pass<2?Enumerable.Range(0,5).SelectMany(n=>Enumerable.Range(0,5-n).Select(s=>(N:n*.25f,S:s*.25f)))
                    :Enumerable.Range(-2,5).SelectMany(n=>Enumerable.Range(-2,5).Select(s=>(N:seed.Neck[bone]+n*.0625f,S:seed.Spine[bone]+s*.0625f)));
                foreach(var choice in choices.Where(c=>c.N>=0&&c.S>=0&&c.N+c.S<=1))
                {
                    var neck=seed.Neck.ToArray();var spine=seed.Spine.ToArray();neck[bone]=choice.N;spine[bone]=choice.S;
                    var check=Evaluate(neck,spine);if(check.Trial.Score<best.Trial.Score)best=check;
                }
            }
            Console.WriteLine($"PASS {pass}: score={best.Trial.Score}");
            if(pass>=2&&before-best.Trial.Score<1e-6)break;
        }
        foreach(var list in lists){list.List.Clear();list.List.AddRange(list.Original);}
        File.WriteAllText(Path.Combine(output,"weighted-search.json"),JsonSerializer.Serialize(new{baseline=baseline.Results,best=best.Trial,results=best.Results,trials,approvedForInstallation=false},Json));
        Export(actor,output,fin,names["Neck"],names["Spine_2"],best.Trial.Neck,best.Trial.Spine);
    }

    private static ParticlePreviewBoneWeight[] Blend(IEnumerable<ParticlePreviewBoneWeight> original,int[] fin,int neckBone,int spineBone,float[] neck,float[] spine,int vertex=-1)
    {
        var expanded=new List<ParticlePreviewBoneWeight>();
        void Add(int bone,float weight,Vector3? reference){if(weight>1e-7f)expanded.Add(new(){BoneIndex=bone,Weight=weight,ReferencePosition=reference});}
        foreach(var w in original)
        {
            int index=Array.IndexOf(fin,w.BoneIndex);
            if(index>=0&&PerVertex)index=VertexGroup(vertex);
            if(index<0){Add(w.BoneIndex,w.Weight,w.ReferencePosition);continue;}
            Add(w.BoneIndex,w.Weight*(1-neck[index]-spine[index]),w.ReferencePosition);
            Add(neckBone,w.Weight*neck[index],w.ReferencePosition);Add(spineBone,w.Weight*spine[index],w.ReferencePosition);
        }
        var merged=expanded.GroupBy(w=>w.BoneIndex).Select(g=>new ParticlePreviewBoneWeight{
            BoneIndex=g.Key,Weight=g.Sum(w=>w.Weight),ReferencePosition=g.All(w=>w.ReferencePosition.HasValue)
                ?g.Aggregate(Vector3.Zero,(p,w)=>p+w.ReferencePosition!.Value*w.Weight)/g.Sum(w=>w.Weight):null}).OrderBy(w=>w.BoneIndex).ToArray();
        float total=merged.Sum(w=>w.Weight);var raw=merged.Select(w=>w.Weight/total*255).ToArray();var quantized=raw.Select(v=>(int)MathF.Floor(v)).ToArray();
        foreach(int i in Enumerable.Range(0,raw.Length).OrderByDescending(i=>raw[i]-quantized[i]).Take(255-quantized.Sum()))quantized[i]++;
        for(int i=0;i<merged.Length;i++)merged[i].Weight=quantized[i]/255f;
        return merged.Where(w=>w.Weight>0).ToArray();
    }

    private static object Value(object o,string name)=>typeof(HkclService).GetMethod("GetValue",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,[o,name])!;
    private static object Cloth(HkclService service,int index)
    {
        var root=typeof(HkclService).GetField("_root",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(service)!;
        return ((IReadOnlyList<object>)typeof(HkclService).GetMethod("GetClothDatas",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,[root])!)[index];
    }
    private static IList[] Masks(object cloth)=>((IEnumerable)Value(cloth,"clothStateDatas")).Cast<object>()
        .SelectMany(s=>((IEnumerable)Value(s,"usedTransformSets")).Cast<object>())
        .Where(a=>Convert.ToInt32(Value(a,"transformSetIndex"))==0)
        .Select(a=>((IEnumerable)Value(Value(a,"transformSetUsage"),"perComponentTransformTrackers")).Cast<object>().First())
        .SelectMany(t=>new[]{"read","readBeforeWrite"}.Select(m=>(IList)Value(Value(Value(t,m),"storage"),"words"))).ToArray();

    private static void Export(string actor,string output,int[] fin,int neckBone,int spineBone,float[] neck,float[] spine)
    {
        var resources=new BotwActorResources(actor);string resource=resources.PhysicsFiles.Single(f=>f.EndsWith("Npc_Zora_Hero.hkcl",StringComparison.OrdinalIgnoreCase));
        string originalPath=Path.Combine(output,"original.hkcl");File.WriteAllBytes(originalPath,resources.Read(resource)!);
        var original=new HkclService();original.Load(originalPath);var service=new HkclService();service.Load(originalPath);
        int index=Enumerable.Range(0,service.GetClothSummaries().Count).Single(i=>service.GetClothName(i)=="Head_Fin_Havok");
        var skin=service.GetSkinOperatorData(index).Single();var frames=BoneEditGeometry.WorldTransforms(service.GetBoneRows(index));
        var block=skin.BlendArrays.Single(b=>b.Blocks.Count>0);
        if(block.Blocks.Count!=1||skin.LocalUnpackedPositionBlocks.Count!=1||skin.ControlBytes.Count!=1||skin.ControlBytes[0]!=0)
            throw new Exception("Unexpected native fin skin layout.");
        var op=((IList)Value(Cloth(service,index),"operators"))[skin.OperatorIndex]!;
        var subset=(IList)Value(op,"transformSubset");var matrices=(IList)Value(op,"boneFromSkinMeshTransforms");
        foreach(int bone in new[]{neckBone,spineBone})
        {
            if(!Matrix4x4.Invert(frames[bone],out var inverse))throw new Exception("Singular skin bind.");
            subset.Add((ushort)bone);matrices.Add(inverse);
        }
        var ids=subset.Cast<ushort>().ToArray();var source=block.Blocks.Single();
        var bytes=new byte[32+16*8*3];var expected=new Dictionary<int,ParticlePreviewBoneWeight[]>();
        for(int slot=0;slot<16;slot++)
        {
            ushort vertex=source.VertexIndices[slot];System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(slot*2),vertex);
            var weights=Enumerable.Range(0,block.BlendCount).Select(i=>new ParticlePreviewBoneWeight{BoneIndex=skin.TransformSubset[source.BoneIndices[slot*block.BlendCount+i]],Weight=source.BoneWeights[slot*block.BlendCount+i]/255f});
            var blended=Blend(weights,fin,neckBone,spineBone,neck,spine,vertex);expected[vertex]=blended;
            if(blended.Length>8)throw new Exception("Too many native influences.");
            for(int i=0;i<8;i++)
            {
                int packed=slot*8+i;ushort bone=(ushort)(i<blended.Length?Array.IndexOf(ids,(ushort)blended[i].BoneIndex):0);
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(32+packed*2),bone);
                bytes[32+256+packed]=i<blended.Length?(byte)MathF.Round(blended[i].Weight*255): (byte)0;
            }
        }
        var packedArray=new NativeBphclPackedArray("hclObjectSpaceDeformer::EightBlendEntryBlock",bytes.Length,bytes);
        // Control 5 dispatches an eight-blend block; control 0 selects four-blend.
        var deformer=new NativeBphclObjectSpaceDeformer([packedArray],[],[],[],[],[],[],[],new byte[]{5},skin.StartVertexIndex,skin.EndVertexIndex,skin.PartialWrite);
        typeof(HkclService).GetMethod("ApplyBphclObjectSpaceDeformer",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,[Value(op,"objectSpaceDeformer"),deformer]);
        foreach(var words in Masks(Cloth(service,index)))foreach(ushort bone in ids)words[bone/32]=(uint)words[bone/32]!|(1u<<(bone%32));
        string path=Path.Combine(output,"candidate.hkcl");service.SaveHkcl(path,HkclPlatform.WiiU);
        var reloaded=new HkclService();reloaded.Load(path);var after=reloaded.GetParticlePreview(index);var before=original.GetParticlePreview(index);
        var nativeSkin=reloaded.GetSkinOperatorData(index).Single();
        if(nativeSkin.OutputBufferIndex!=skin.OutputBufferIndex||nativeSkin.TransformSetIndex!=skin.TransformSetIndex||
            nativeSkin.StartVertexIndex!=skin.StartVertexIndex||nativeSkin.EndVertexIndex!=skin.EndVertexIndex||
            !nativeSkin.LocalUnpackedPositionBlocks.SelectMany(b=>b.Positions).SequenceEqual(skin.LocalUnpackedPositionBlocks.SelectMany(b=>b.Positions)))
            throw new Exception("Native skin positions or buffer binding changed.");
        var nativeBlock=nativeSkin.BlendArrays.Single(a=>a.Blocks.Count>0).Blocks.Single();
        if(!nativeBlock.VertexIndices.SequenceEqual(source.VertexIndices))throw new Exception("Skin vertex order changed.");
        for(int slot=0;slot<16;slot++)
            if(nativeBlock.BoneWeights.Skip(slot*8).Take(8).Sum(w=>(int)w)!=255)throw new Exception("Native skin weights do not sum to 255.");
        foreach(var anchor in before.ParticleAttachments)
        {
            var loadedAnchor=after.ParticleAttachments.Single(a=>a.ParticleIndex==anchor.ParticleIndex);
            foreach(var w in anchor.BoneWeights)
            {
                var loadedWeight=loadedAnchor.BoneWeights.Single(x=>x.BoneIndex==w.BoneIndex);
                if(Math.Abs(loadedWeight.Weight-w.Weight)>1e-6f||Vector3.Distance(loadedWeight.ReferencePosition!.Value,w.ReferencePosition!.Value)>1e-6f)
                    throw new Exception("Fixed head anchor changed.");
            }
        }
        float restError=0,weightError=0;
        foreach(var range in after.LocalRanges)
        {
            var old=before.LocalRanges.Single(r=>r.ParticleIndex==range.ParticleIndex);
            Vector3 Center(ParticlePreviewLocalRange r)=>r.ReferenceBoneWeights.Aggregate(Vector3.Zero,(v,w)=>v+w.ReferencePosition!.Value*w.Weight);
            restError=Math.Max(restError,Vector3.Distance(Center(range),Center(old)));
            foreach(var w in expected[range.ReferenceVertex])weightError=Math.Max(weightError,Math.Abs(w.Weight-range.ReferenceBoneWeights.Single(x=>x.BoneIndex==w.BoneIndex).Weight));
        }
        var loaded=Cloth(reloaded,index);var operators=(IList)Value(loaded,"operators");var savedOp=operators[skin.OperatorIndex]!;
        var masks=Masks(loaded);var savedMasks=masks.Select(m=>m.Cast<uint>().ToArray()).ToArray();var oldMasks=Masks(Cloth(original,index));
        operators[skin.OperatorIndex]=((IList)Value(Cloth(original,index),"operators"))[skin.OperatorIndex];
        for(int i=0;i<masks.Length;i++)for(int w=0;w<masks[i].Count;w++)masks[i][w]=oldMasks[i][w];
        if(reloaded.CaptureState()!=original.CaptureState())throw new Exception("Unrelated HKCL data changed.");
        operators[skin.OperatorIndex]=savedOp;
        for(int i=0;i<masks.Length;i++)for(int w=0;w<masks[i].Count;w++)masks[i][w]=savedMasks[i][w];
        if(restError>1e-5f||weightError>1e-6f)throw new Exception("Weighted round-trip mismatch.");
        File.WriteAllText(Path.Combine(output,"weighted-roundtrip.json"),JsonSerializer.Serialize(new{restError,weightError,fixedAnchorsUnchanged=true,skinPositionsUnchanged=true,byteWeightsSum255=true,constraintsUnchanged=true,otherClothsUnchanged=true,approvedForInstallation=false},Json));
    }
}
