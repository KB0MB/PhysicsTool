using System.Collections;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using HKCLTool;

internal static class ZoraFinCloth
{
    internal static void Run(string actor,string animationFile,string output)
    {
        Directory.CreateDirectory(output);
        using var scene=BotwActorScene.Load(actor);
        var document=new ToolboxBfresDocument(File.ReadAllBytes(animationFile),animationFile);
        var clips=document.SkeletalAnimations.Select(a=>new ToolboxActorAnimation(a,animationFile)).Where(c=>
            c.Name.StartsWith("Squat_Move_")||c.Name.StartsWith("Squat_Wait_")||c.Name.StartsWith("Swim_Move_")||
            c.Name is "Nml_Wait" or "Nml_Move_Walk" or "Nml_Move_Run" or "Nml_Move_Dash").ToArray();
        if(Environment.GetEnvironmentVariable("ZORA_FIN_EXTENDED")=="1")
            clips=document.SkeletalAnimations.Select(a=>new ToolboxActorAnimation(a,animationFile)).Where(c=>
                c.Name.StartsWith("Squat_")||c.Name.StartsWith("Swim_")||c.Name.StartsWith("Nml_Wait_")||
                c.Name is "Nml_Move_Walk" or "Nml_Move_Run" or "Nml_Move_Dash")
                .Concat(scene.Animations.Where(c=>c.Name=="Default_Wait"||c.Name.StartsWith("Common_Crouch"))).ToArray();
        var layers=((IEnumerable)typeof(BotwActorScene).GetField("_layers",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(scene)!).Cast<object>();
        var layer=layers.Single(l=>((HkclPreviewSimulator)l.GetType().GetProperty("Solver")!.GetValue(l)!).WindProfile?.Cloth.Name.Contains("Head_Fin")==true);
        var data=(ParticlePreviewData)layer.GetType().GetProperty("Source")!.GetValue(layer)!;
        var solver=(HkclPreviewSimulator)layer.GetType().GetProperty("Solver")!.GetValue(layer)!;
        var field=typeof(HkclPreviewSimulator).GetField("_inputBoneDeltas",BindingFlags.NonPublic|BindingFlags.Instance)!;
        var names=data.Bones.ToDictionary(b=>b.Name,b=>b.Index);
        var samples=new List<(string Clip,double Frame,Dictionary<int,Matrix4x4> Deltas,Dictionary<int,CapsuleProfile> Colliders)>();
        foreach(var clip in clips)
        for(double frame=0;frame<=clip.FrameCount;frame+=.5)
        {
            scene.Update(clip,frame,false,0,true);
            samples.Add((clip.Name,frame,new((Dictionary<int,Matrix4x4>)field.GetValue(solver)!),solver.GetColliderPoses().ToDictionary(p=>p.Key,p=>CapsuleProfile.Create(p.Value))));
        }
        var maps=new Dictionary<string,string[]> {
            ["original"]=["Head_Fin_1","Head_Fin_2","Head_Fin_3","Head_Fin_4","Head_Fin_5"],
            ["neck"]=["Neck","Neck","Neck","Neck","Neck"],
            ["lower-neck"]=["Head_Fin_1","Head_Fin_2","Head_Fin_3","Neck","Neck"],
            ["upper-torso"]=["Neck","Spine_2","Spine_2","Spine_2","Spine_2"],
            ["torso-chain"]=["Neck","Spine_2","Spine_2","Spine_1","Waist"],
            ["lower-torso"]=["Neck","Spine_2","Spine_1","Spine_1","Spine_1"],
            ["head-to-torso"]=["Head","Neck","Spine_2","Spine_1","Waist"]
        };
        var results=new List<object>();
        string mapping=Environment.GetEnvironmentVariable("ZORA_FIN_MAPPING")
            ??throw new ArgumentException("Set ZORA_FIN_MAPPING explicitly. This command produces experimental cloth candidates, not a validated game fix.");
        Console.WriteLine("EXPERIMENTAL CLOTH STUDY: no candidate is approved for installation by this diagnostic.");
        if(mapping=="feasibility")
        {
            ZoraFinFeasibility.Export(data,samples,output);
            return;
        }
        if(mapping=="weighted")
        {
            ZoraFinWeighted.Run(actor,data,solver,samples,output);
            return;
        }
        if(mapping=="binding-search")
        {
            var originals=data.LocalRanges.SelectMany(r=>r.ReferenceBoneWeights).Concat(data.ParticleAttachments.SelectMany(a=>a.BoneWeights))
                .Distinct().Select(w=>(Weight:w,Bone:w.BoneIndex)).ToArray();
            var selected=samples.GroupBy(s=>s.Clip).Select(g=>g.Take(g.Count()-1).ToArray()).Where(g=>g.Length>0).ToArray();
            var search=new List<object>();
            for(int combination=0;combination<243;combination++)
            {
                int code=combination;var target=new string[5];
                for(int i=0;i<5;i++){target[i]=(code%3) switch{0=>$"Head_Fin_{i+1}",1=>"Neck",_=>"Spine_2"};code/=3;}
                var remap=Enumerable.Range(1,5).ToDictionary(i=>names[$"Head_Fin_{i}"],i=>names[target[i-1]]);
                foreach(var entry in originals)entry.Weight.BoneIndex=remap.GetValueOrDefault(entry.Bone,entry.Bone);
                var test=new HkclPreviewSimulator(data);test.SetWindProfile(solver.WindProfile);
                float rangeError=0,linkError=0,penetration=0;var perClip=new List<object>();
                foreach(var group in selected)
                {
                    float clipRange=0,clipLink=0;
                    for(int step=0;step<group.Length*2;step++)
                    {
                        var sample=group[step%group.Length];test.SetInputBoneDeltas(sample.Deltas);
                        if(step==0)test.Reset();else if(step%group.Length==0)test.RebaseInputPose();
                        test.Step(1f/60);var positions=test.GetPositions();
                        foreach(var r in data.LocalRanges)
                        {
                            var p=data.Particles.Single(p=>p.Index==r.ParticleIndex);if(p.Fixed)continue;
                            var center=r.ReferenceBoneWeights.Aggregate(Vector3.Zero,(v,w)=>v+Vector3.Transform(w.ReferencePosition??p.Position,sample.Deltas[w.BoneIndex])*w.Weight)/r.ReferenceBoneWeights.Sum(w=>w.Weight);
                            clipRange=Math.Max(clipRange,Vector3.Distance(center,positions[p.Index])-r.MaximumDistance);
                            foreach(var c in data.Colliders.Where(c=>c.CollisionBit>=0&&c.CollisionBit<32&&(p.CollisionMask&(1u<<c.CollisionBit))!=0))
                                penetration=Math.Max(penetration,p.Radius-sample.Colliders[c.Index].SignedDistance(positions[p.Index],Vector3.UnitX,out _));
                        }
                        foreach(var l in data.Links.Where(l=>l.Kind=="hclStandardLinkConstraintSet"&&l.RestLength.HasValue))
                            clipLink=Math.Max(clipLink,Math.Abs(Vector3.Distance(positions[l.ParticleA],positions[l.ParticleB])-l.RestLength!.Value));
                    }
                    perClip.Add(new{clip=group[0].Clip,range=clipRange,link=clipLink});
                    rangeError=Math.Max(rangeError,clipRange);linkError=Math.Max(linkError,clipLink);
                }
                search.Add(new{combination,target,rangeError,linkError,penetration,perClip});
                Console.WriteLine($"SEARCH {combination}: range={rangeError} link={linkError}");
            }
            foreach(var entry in originals)entry.Weight.BoneIndex=entry.Bone;
            File.WriteAllText(Path.Combine(output,"binding-search.json"),JsonSerializer.Serialize(search,new JsonSerializerOptions{WriteIndented=true}));
            return;
        }
        var fixedPoints=data.Particles.Where(p=>p.Fixed).Select(p=>p.Position).ToArray();
        var pivot=fixedPoints[0];var axis=Vector3.Normalize(fixedPoints[1]-pivot);
        Matrix4x4 Turn(float degrees)=>Matrix4x4.CreateTranslation(-pivot)*Matrix4x4.CreateFromAxisAngle(axis,degrees*MathF.PI/180)*Matrix4x4.CreateTranslation(pivot);
        Matrix4x4 referenceTurn=Matrix4x4.Identity;float chosenAngle=0;
        if(mapping=="reference-shape")
        {
            var finBones=Enumerable.Range(1,5).Select(i=>names[$"Head_Fin_{i}"]).ToHashSet();
            var sweep=new List<object>();float bestDeficit=float.MaxValue;
            var angles=Environment.GetEnvironmentVariable("ZORA_FIN_ANGLE") is { } angle
                ? new[]{float.Parse(angle,System.Globalization.CultureInfo.InvariantCulture)}
                : Enumerable.Range(-90,181).OrderBy(Math.Abs).Select(n=>(float)n);
            foreach(float degrees in angles)
            {
                var turn=Turn(degrees);float deficit=0;
                foreach(var sample in samples)
                foreach(var range in data.LocalRanges)
                {
                    var p=data.Particles.Single(p=>p.Index==range.ParticleIndex);if(p.Fixed)continue;
                    var weights=range.ReferenceBoneWeights;float total=weights.Sum(w=>w.Weight);
                    var center=weights.Aggregate(Vector3.Zero,(v,w)=>v+Vector3.Transform(finBones.Contains(w.BoneIndex)?Vector3.Transform(w.ReferencePosition??p.Position,turn):w.ReferencePosition??p.Position,sample.Deltas[w.BoneIndex])*w.Weight)/total;
                    foreach(var c in data.Colliders.Where(c=>c.CollisionBit>=0&&c.CollisionBit<32&&(p.CollisionMask&(1u<<c.CollisionBit))!=0))
                        deficit=Math.Max(deficit,-sample.Colliders[c.Index].SignedDistance(center,Vector3.UnitX,out _)+p.Radius-range.MaximumDistance);
                }
                sweep.Add(new{degrees,deficit});
                if(deficit<bestDeficit){bestDeficit=deficit;chosenAngle=degrees;referenceTurn=turn;}
            }
            File.WriteAllText(Path.Combine(output,"reference-shape-sweep.json"),JsonSerializer.Serialize(new{chosenAngle,bestDeficit,sweep},new JsonSerializerOptions{WriteIndented=true}));
            Console.WriteLine($"REFERENCE SHAPE angle={chosenAngle}, deficit={bestDeficit}");
        }
        foreach(var map in maps)
        {
            var remap=Enumerable.Range(1,5).ToDictionary(i=>names[$"Head_Fin_{i}"],i=>names[map.Value[i-1]]);
            foreach(var group in samples.GroupBy(s=>s.Clip))
            {
                float deficit=0,clearance=float.MaxValue;double worstFrame=0;int worstParticle=-1;
                foreach(var sample in group)
                foreach(var range in data.LocalRanges)
                {
                    var particle=data.Particles.Single(p=>p.Index==range.ParticleIndex);if(particle.Fixed)continue;
                    var weights=range.ReferenceBoneWeights;float total=weights.Sum(w=>w.Weight);
                    var center=weights.Aggregate(Vector3.Zero,(v,w)=>v+Vector3.Transform(w.ReferencePosition??particle.Position,sample.Deltas[remap.GetValueOrDefault(w.BoneIndex,w.BoneIndex)])*w.Weight)/total;
                    foreach(var collider in data.Colliders.Where(c=>c.CollisionBit>=0&&c.CollisionBit<32&&(particle.CollisionMask&(1u<<c.CollisionBit))!=0))
                    {
                        float separation=sample.Colliders[collider.Index].SignedDistance(center,Vector3.UnitX,out _)-particle.Radius;
                        clearance=Math.Min(clearance,separation);
                        float conflict=-separation-range.MaximumDistance;
                        if(conflict>deficit){deficit=conflict;worstFrame=sample.Frame;worstParticle=particle.Index;}
                    }
                }
                results.Add(new{mapping=map.Key,clip=group.Key,deficit,clearance,worstFrame,worstParticle});
                Console.WriteLine($"MAP {map.Key} {group.Key}: deficit={deficit}, clearance={clearance}");
            }
        }
        File.WriteAllText(Path.Combine(output,"cloth-reference-probes.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        var resources=new BotwActorResources(actor);
        string resource=resources.PhysicsFiles.Single(f=>f.EndsWith("Npc_Zora_Hero.hkcl",StringComparison.OrdinalIgnoreCase));
        string originalPath=Path.Combine(output,"original.hkcl");File.WriteAllBytes(originalPath,resources.Read(resource)!);
        var service=new HkclService();service.Load(originalPath);
        int index=Enumerable.Range(0,service.GetClothSummaries().Count).Single(i=>service.GetClothName(i)=="Head_Fin_Havok");
        var originalState=service.CaptureState();
        var frames=BoneEditGeometry.WorldTransforms(service.GetBoneRows(index));
        var skin=service.GetSkinOperatorData(index).Single();
        var nativeNames=service.GetBoneRows(index).ToDictionary(b=>b.Index,b=>b.Name);
        object Cloth(HkclService s)
        {
            var root=typeof(HkclService).GetField("_root",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(s)!;
            var cloths=(IReadOnlyList<object>)typeof(HkclService).GetMethod("GetClothDatas",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,new[]{root})!;
            return cloths[index];
        }
        object Value(object o,string name)=>typeof(HkclService).GetMethod("GetValue",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,new[]{o,name})!;
        object Operator(HkclService s)=>((IEnumerable)Value(Cloth(s),"operators")).Cast<object>().ElementAt(skin.OperatorIndex);
        IList[] ReadMasks(HkclService s)=>((IEnumerable)Value(Cloth(s),"clothStateDatas")).Cast<object>()
            .SelectMany(state=>((IEnumerable)Value(state,"usedTransformSets")).Cast<object>())
            .Where(access=>Convert.ToInt32(Value(access,"transformSetIndex"))==skin.TransformSetIndex)
            .Select(access=>((IEnumerable)Value(Value(access,"transformSetUsage"),"perComponentTransformTrackers")).Cast<object>().First())
            .SelectMany(tracker=>new[]{"read","readBeforeWrite"}.Select(member=>(IList)Value(Value(Value(tracker,member),"storage"),"words"))).ToArray();
        var op=Operator(service);var subset=(IList)Value(op,"transformSubset");var matrices=(IList)Value(op,"boneFromSkinMeshTransforms");
        var targets=Enumerable.Range(1,5).ToDictionary(i=>$"Head_Fin_{i}",i=>maps[mapping=="reference-shape"?"original":mapping][i-1]);
        int changed=0;
        for(int i=0;i<skin.TransformSubset.Count;i++)
        {
            int old=skin.TransformSubset[i];if(!targets.TryGetValue(nativeNames[old],out var target))continue;
            int next=nativeNames.Single(n=>n.Value==target).Key;
            if(!Matrix4x4.Invert(frames[next],out var inverse))throw new Exception("Invalid target bind matrix.");
            subset[i]=(ushort)next;matrices[i]=referenceTurn*skin.BoneFromSkinMeshTransforms[i]*frames[old]*inverse;
            changed++;
        }
        if(changed!=targets.Count)throw new Exception($"Expected {targets.Count} binding changes, got {changed}.");
        var readMasks=ReadMasks(service);var oldMasks=readMasks.Select(words=>words.Cast<uint>().ToArray()).ToArray();
        // Initialization states must import every transform used by the edited Skin operator.
        foreach(var words in readMasks)
        foreach(ushort bone in subset)words[bone/32]=(uint)words[bone/32]!|(1u<<(bone%32));
        string patchedPath=Path.Combine(output,"Npc_Zora_Hero.hkcl");service.SaveHkcl(patchedPath,HkclPlatform.WiiU);
        var reloaded=new HkclService();reloaded.Load(patchedPath);
        var editedSkin=reloaded.GetSkinOperatorData(index).Single();
        var reloadedOp=Operator(reloaded);var reloadedSubset=(IList)Value(reloadedOp,"transformSubset");var reloadedMatrices=(IList)Value(reloadedOp,"boneFromSkinMeshTransforms");
        var loadedMasks=ReadMasks(reloaded);var editedMasks=loadedMasks.Select(words=>words.Cast<uint>().ToArray()).ToArray();
        for(int m=0;m<loadedMasks.Length;m++)for(int w=0;w<loadedMasks[m].Count;w++)loadedMasks[m][w]=oldMasks[m][w];
        // Undo only the intended skin binding fields in memory. Everything else
        // must round-trip identically, including all other cloths and constraints.
        for(int i=0;i<skin.TransformSubset.Count;i++){reloadedSubset[i]=skin.TransformSubset[i];reloadedMatrices[i]=skin.BoneFromSkinMeshTransforms[i];}
        if(reloaded.CaptureState()!=originalState)throw new Exception("HKCL changed outside the intended reference skin binding.");
        for(int m=0;m<loadedMasks.Length;m++)for(int w=0;w<loadedMasks[m].Count;w++)loadedMasks[m][w]=editedMasks[m][w];
        foreach(var words in loadedMasks)foreach(ushort bone in editedSkin.TransformSubset)
            if(((uint)words[bone/32]!&(1u<<(bone%32)))==0)throw new Exception("Missing native transform input dependency.");
        for(int i=0;i<skin.TransformSubset.Count;i++){reloadedSubset[i]=editedSkin.TransformSubset[i];reloadedMatrices[i]=editedSkin.BoneFromSkinMeshTransforms[i];}
        var newData=reloaded.GetParticlePreview(index);
        BotwActorScene.AddParticlePoseReferences(newData,reloaded.GetParticleBoneAttachments(index));
        BotwActorScene.BindPreviewBoneNames(newData,scene.RestModel.Bones);
        var newSolver=new HkclPreviewSimulator(newData);newSolver.SetWindProfile(solver.WindProfile);
        float restError=0;
        foreach(var range in newData.LocalRanges)
        {
            var before=data.LocalRanges.Single(r=>r.ParticleIndex==range.ParticleIndex);
            Vector3 Center(ParticlePreviewLocalRange r)=>r.ReferenceBoneWeights.Aggregate(Vector3.Zero,(v,w)=>v+w.ReferencePosition!.Value*w.Weight)/r.ReferenceBoneWeights.Sum(w=>w.Weight);
            restError=Math.Max(restError,Vector3.Distance(Center(range),Center(before)));
        }
        if(mapping!="reference-shape"&&restError>1e-5f)throw new Exception("Cloth rest reference changed.");
        var comparisons=new List<object>();
        foreach(bool patched in new[]{false,true})
        {
            var activeData=patched?newData:data;var activeSolver=patched?newSolver:solver;
            layer.GetType().GetProperty("Source")!.SetValue(layer,activeData);layer.GetType().GetProperty("Solver")!.SetValue(layer,activeSolver);
            foreach(var clip in clips)
            {
                float rangeError=0,penetration=0,linkError=0,jump=0,settledJump=0;Dictionary<int,Vector3>? previous=null;
                for(int step=0;step<clip.FrameCount*4;step++)
                {
                    double frame=step*.5%clip.FrameCount;scene.Update(clip,frame,true,1f/60,step==0);
                    var deltas=(Dictionary<int,Matrix4x4>)field.GetValue(activeSolver)!;var positions=activeSolver.GetPositions();
                    var colliders=activeSolver.GetColliderPoses().ToDictionary(p=>p.Key,p=>CapsuleProfile.Create(p.Value));
                    foreach(var range in activeData.LocalRanges)
                    {
                        var p=activeData.Particles.Single(p=>p.Index==range.ParticleIndex);if(p.Fixed)continue;
                        float total=range.ReferenceBoneWeights.Sum(w=>w.Weight);
                        var center=range.ReferenceBoneWeights.Aggregate(Vector3.Zero,(v,w)=>v+Vector3.Transform(w.ReferencePosition??p.Position,deltas[w.BoneIndex])*w.Weight)/total;
                        rangeError=Math.Max(rangeError,Vector3.Distance(center,positions[p.Index])-range.MaximumDistance);
                        if(previous!=null&&frame>0)jump=Math.Max(jump,Vector3.Distance(previous[p.Index],positions[p.Index]));
                        if(previous!=null&&frame>0&&step>=clip.FrameCount*2)settledJump=Math.Max(settledJump,Vector3.Distance(previous[p.Index],positions[p.Index]));
                        foreach(var c in activeData.Colliders.Where(c=>c.CollisionBit>=0&&c.CollisionBit<32&&(p.CollisionMask&(1u<<c.CollisionBit))!=0))
                            penetration=Math.Max(penetration,p.Radius-colliders[c.Index].SignedDistance(positions[p.Index],Vector3.UnitX,out _));
                    }
                    foreach(var link in activeData.Links.Where(l=>l.Kind=="hclStandardLinkConstraintSet"&&l.RestLength.HasValue))linkError=Math.Max(linkError,Math.Abs(Vector3.Distance(positions[link.ParticleA],positions[link.ParticleB])-link.RestLength!.Value));
                    if(positions.Values.Any(p=>!float.IsFinite(p.LengthSquared())))throw new Exception("Nonfinite cloth position.");
                    previous=new(positions);
                }
                if(activeSolver.NumericalResetCount!=0)throw new Exception("Cloth numerical reset.");
                comparisons.Add(new{patched,clip=clip.Name,rangeError,penetration,linkError,jump,settledJump});
                Console.WriteLine($"CLOTH patched={patched} {clip.Name}: range={rangeError}, penetration={penetration}, link={linkError}, jump={jump}");
            }
        }
        File.WriteAllText(Path.Combine(output,"cloth-only-validation.json"),JsonSerializer.Serialize(new{restError,targets,chosenAngle,comparisons,onlyReferenceBindingAndDependenciesChanged=true,approvedForInstallation=false},new JsonSerializerOptions{WriteIndented=true}));
    }
}
