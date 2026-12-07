using System.Collections;
using System.Numerics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using HKCLTool;

internal static class ZoraFinStudy
{
    private static readonly JsonSerializerOptions Json=new(){WriteIndented=true,IncludeFields=true,NumberHandling=JsonNumberHandling.AllowNamedFloatingPointLiterals};
    internal static void Bindings(string actor, string animationFile, string output, string[] modelFiles)
    {
        Directory.CreateDirectory(output);
        var animation = new ToolboxBfresDocument(File.ReadAllBytes(animationFile), animationFile);
        var clips = animation.SkeletalAnimations.Select(a => new ToolboxActorAnimation(a, animationFile))
            .Where(a => a.Name == "Squat_Move_Walk" || a.Name.StartsWith("Swim_Move", StringComparison.Ordinal)).ToArray();
        var models = new List<object>();
        foreach (var path in modelFiles)
        {
            byte[] modelBytes;
            if(path.EndsWith(".pack",StringComparison.OrdinalIgnoreCase))
            {
                var archive=BotwSarcArchive.OpenIndexed(path);
                var entry=archive.Entries.Single(e=>e.Name=="Model/Link.sbfres");
                modelBytes=archive.Read(entry).ToArray();
                foreach(var entryName in new[]{"Model/Link.sbfres","Actor/Pack/GameROMPlayer.sbactorpack"})
                {
                    var item=archive.Entries.FirstOrDefault(e=>e.Name==entryName);
                    if(item!=null)File.WriteAllBytes(Path.Combine(output,Path.GetFileName(entryName)),archive.Read(item).ToArray());
                }
            }
            else modelBytes=File.ReadAllBytes(path);
            var document = new ToolboxBfresDocument(modelBytes, path);
            foreach (dynamic model in document.Models)
            {
                var bones = ToolboxBfresDocument.Items((object)model.Skeleton.Bones);
                var names = bones.Select(b => (string)b.Name).ToHashSet(StringComparer.Ordinal);
                models.Add(new {
                    path, name=(string)model.Name,
                    bones=bones.Select((b,i) => new { index=i, name=(string)b.Name, parent=(int)b.ParentIndex,
                        position=(object)b.Position, rotation=(object)b.Rotation, scale=(object)b.Scale }).ToArray(),
                    tracks=clips.Select(c => new {c.Name, finTracks=c.BoneNames.Where(n=>n.Contains("Head_Fin")).ToArray(),
                        unmatchedFinTracks=c.BoneNames.Where(n=>n.Contains("Head_Fin") && !names.Contains(n)).ToArray()}).ToArray()
                });
                Console.WriteLine($"MODEL {path}: {(string)model.Name}, {bones.Length} bones, fin: {string.Join(",",names.Where(n=>n.Contains("Head_Fin")))}");
            }
        }
        File.WriteAllText(Path.Combine(output,"model-bindings.json"),JsonSerializer.Serialize(models,Json));
        var resources = new BotwActorResources(actor);
        foreach (var file in resources.PhysicsFiles.Where(f=>f.EndsWith(".hkcl",StringComparison.OrdinalIgnoreCase)))
        {
            var path=Path.Combine(output,Path.GetFileName(file));File.WriteAllBytes(path,resources.Read(file)!);
            var service=new HkclService();service.Load(path);
            for(int i=0;i<service.GetClothSummaries().Count;i++)
            {
                if(!service.GetClothName(i).Contains("Head_Fin"))continue;
                File.WriteAllText(Path.Combine(output,"native-operator-bindings.json"),JsonSerializer.Serialize(new {
                    name=service.GetClothName(i), bones=service.GetBoneRows(i),
                    runtime=service.GetClothRuntimeData(i), skins=service.GetSkinOperatorData(i)
                },Json));
            }
        }
        using var scene=BotwActorScene.Load(actor);
        var layers=((IEnumerable)typeof(BotwActorScene).GetField("_layers",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(scene)!).Cast<object>();
        var layer=layers.Single(l=>((HkclPreviewSimulator)l.GetType().GetProperty("Solver")!.GetValue(l)!).WindProfile?.Cloth.Name.Contains("Head_Fin")==true);
        var data=(ParticlePreviewData)layer.GetType().GetProperty("Source")!.GetValue(layer)!;
        var solver=(HkclPreviewSimulator)layer.GetType().GetProperty("Solver")!.GetValue(layer)!;
        var probes=new List<object>();
        CheckReferenceInput(scene, data, solver);
        foreach(var source in animation.SkeletalAnimations.Where(a=>((string)a.Name).StartsWith("Swim_Move",StringComparison.Ordinal)))
        foreach(var mode in new[]{"original","full-alias","rotation-only"})
        {
            var clip=new ToolboxActorAnimation(source,animationFile);
            var tracks=(IDictionary)typeof(ToolboxActorAnimation).GetField("_tracks",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(clip)!;
            var dummy=clip.BoneNames.Where(n=>n.StartsWith("Head_Fin_",StringComparison.Ordinal)&&n.EndsWith("_Dummy",StringComparison.Ordinal)).ToArray();
            if(dummy.Length==0)continue;
            // Deliberately diagnostic-only: a suffix is not a native binding rule.
            if(mode!="original")foreach(var name in dummy)
            {
                var track=tracks[name]!;
                if(mode=="rotation-only")
                {
                    track=track.GetType().GetMethod("<Clone>$")!.Invoke(track,null)!;
                    var flags=track.GetType().GetProperty("BaseFlags")!;
                    flags.SetValue(track,((string)flags.GetValue(track)!).Replace("Translate","").Replace("Scale",""));
                    var curves=track.GetType().GetProperty("Curves")!;
                    curves.SetValue(track,((ToolboxActorAnimation.Curve[])curves.GetValue(track)!).Where(c=>c.Target>=0x20&&c.Target<=0x2c).ToArray());
                }
                tracks[name[..^6]]=track;tracks.Remove(name);
            }
            if(mode=="rotation-only") CheckAnimatedReferenceInput(scene,solver,clip);
            float worst=0,minLength=float.MaxValue,maxLength=0;double worstFrame=0;
            for(double frame=0;frame<clip.FrameCount;frame+=.5)
            {
                scene.Update(clip,frame,false,0,true);
                var deltas=(Dictionary<int,Matrix4x4>)typeof(HkclPreviewSimulator).GetField("_inputBoneDeltas",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(solver)!;
                var colliders=solver.GetColliderPoses();
                foreach(var range in data.LocalRanges)
                {
                    var p=data.Particles.Single(p=>p.Index==range.ParticleIndex);
                    float total=range.ReferenceBoneWeights.Sum(w=>w.Weight);if(total<=0)continue;
                    var center=range.ReferenceBoneWeights.Aggregate(Vector3.Zero,(v,w)=>v+Vector3.Transform(w.ReferencePosition??p.Position,deltas.GetValueOrDefault(w.BoneIndex,Matrix4x4.Identity))*w.Weight)/total;
                    foreach(var c in data.Colliders.Where(c=>(p.CollisionMask&(1u<<c.CollisionBit))!=0))
                    {
                        float conflict=p.Radius-CapsuleProfile.Create(colliders[c.Index]).SignedDistance(center,Vector3.UnitX,out _)-range.MaximumDistance;
                        if(conflict>worst){worst=conflict;worstFrame=frame;}
                    }
                }
                for(int i=2;i<=5;i++)
                {
                    var child=scene.CurrentModel.Bones.Single(b=>b.Name==$"Head_Fin_{i}");
                    var parent=scene.CurrentModel.Bones.Single(b=>b.Name==$"Head_Fin_{i-1}");
                    var restChild=scene.RestModel.Bones.Single(b=>b.Name==child.Name);
                    var restParent=scene.RestModel.Bones.Single(b=>b.Name==parent.Name);
                    float ratio=Vector3.Distance(child.Position,parent.Position)/Vector3.Distance(restChild.Position,restParent.Position);
                    minLength=Math.Min(minLength,ratio);maxLength=Math.Max(maxLength,ratio);
                }
            }
            probes.Add(new{clip.Name,mode,worst,worstFrame,minLength,maxLength});
            Console.WriteLine($"ALIAS PROBE {clip.Name} mode={mode} conflict={worst} lengths={minLength}..{maxLength}");
        }
        File.WriteAllText(Path.Combine(output,"dummy-alias-experiment.json"),JsonSerializer.Serialize(probes,Json));
    }
    private static void CheckAnimatedReferenceInput(BotwActorScene scene,HkclPreviewSimulator solver,ToolboxActorAnimation clip)
    {
        var field=typeof(HkclPreviewSimulator).GetField("_inputBoneDeltas",BindingFlags.NonPublic|BindingFlags.Instance)!;
        foreach(var frame in new[]{0d,clip.FrameCount*.5,clip.FrameCount-1})
        {
            scene.Update(clip,frame,false,0,true);
            var expected=new Dictionary<int,Matrix4x4>((Dictionary<int,Matrix4x4>)field.GetValue(solver)!);
            scene.Update(clip,frame,true,1f/60,true);
            var actual=(Dictionary<int,Matrix4x4>)field.GetValue(solver)!;
            foreach(var pair in expected)
            foreach(var point in new[]{Vector3.Zero,Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ})
                if(Vector3.Distance(Vector3.Transform(point,pair.Value),Vector3.Transform(point,actual[pair.Key]))>1e-5f)
                    throw new Exception($"Cloth suppressed its incoming animation: {clip.Name}, frame {frame}, bone {pair.Key}");
        }
        Console.WriteLine($"PASS: animated reference matrices preserved for {clip.Name} (diagnostic alias only).");
    }
    private static void CheckReferenceInput(BotwActorScene scene, ParticlePreviewData data, HkclPreviewSimulator solver)
    {
        var fin=scene.RestModel.Bones.Single(b=>b.Name=="Head_Fin_3");
        var pose=new Dictionary<string,VisualBoneOverride> {
            [fin.Name]=new(fin.Name,fin.Position,Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY,.15f)*fin.Rotation),fin.Scale)
        };
        var field=typeof(HkclPreviewSimulator).GetField("_inputBoneDeltas",BindingFlags.NonPublic|BindingFlags.Instance)!;
        scene.Update(null,0,false,0,true,pose);
        var expected=new Dictionary<int,Matrix4x4>((Dictionary<int,Matrix4x4>)field.GetValue(solver)!);
        foreach(var reset in new[]{true,false,false})
        {
            scene.Update(null,0,true,1f/60,reset,pose);
            var actual=(Dictionary<int,Matrix4x4>)field.GetValue(solver)!;
            foreach(var bone in data.Bones)
            foreach(var point in new[]{Vector3.Zero,Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ})
                if(Vector3.Distance(Vector3.Transform(point,expected[bone.Index]),Vector3.Transform(point,actual[bone.Index]))>1e-5f)
                    throw new Exception($"Cloth reference input changed when simulation was enabled: {bone.Name}");
        }
        scene.Update(null,0,true,0,true);
        var restored=(Dictionary<int,Matrix4x4>)field.GetValue(solver)!;
        foreach(var matrix in restored.Values)
            if(Vector3.Distance(Vector3.Transform(Vector3.UnitX,matrix),Vector3.UnitX)>1e-5f)
                throw new Exception("Previous cloth output leaked into the next reference pose");
        Console.WriteLine("PASS: cloth-owned pose input survives reset and repeated solves without output feedback.");
    }
    internal static void Run(string actor,string animationFile,string output)
    {
        Directory.CreateDirectory(output);
        var actorHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(actor)));
        var animationHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(animationFile)));
        var resources=new BotwActorResources(actor);
        Console.WriteLine("ACTOR "+resources.ActorName+" Switch="+resources.IsSwitch);
        foreach(var m in resources.Models)Console.WriteLine("MODEL "+m);
        if(resources.PhysicsParameters is {} parameters)
        {
            var path=Path.Combine(output,"source.bphysics");File.WriteAllBytes(path,parameters);
            File.WriteAllText(Path.Combine(output,"bphysics.json"),JsonSerializer.Serialize(BphysicsService.Load(path),Json));
        }
        foreach(var file in resources.PhysicsFiles)
        {
            Console.WriteLine("PHYSICS "+file);
            if(resources.Read(file) is not {} bytes)continue;
            var path=Path.Combine(output,Path.GetFileName(file));File.WriteAllBytes(path,bytes);
            var service=new HkclService();service.Load(path);if(service.IsHelperBoneSidecar){File.WriteAllText(Path.Combine(output,"support.json"),JsonSerializer.Serialize(service.GetSidecarDriverGroups(),Json));continue;}
            for(int i=0;i<service.GetClothSummaries().Count;i++)
            {
                var source=service.GetParticlePreview(i);Console.WriteLine($"CLOTH {i} {service.GetClothName(i)}: {source.Particles.Count} particles, {source.Colliders.Count} collider slots, {source.LocalRanges.Count} ranges");
                if(service.GetClothName(i).Contains("Head_Fin"))File.WriteAllText(Path.Combine(output,"fin-authored.json"),JsonSerializer.Serialize(source,Json));
            }
        }
        var document=new ToolboxBfresDocument(File.ReadAllBytes(animationFile));
        var clips=document.SkeletalAnimations.Select(a=>new ToolboxActorAnimation(a,animationFile)).ToArray();
        File.WriteAllLines(Path.Combine(output,"animations.txt"),clips.Select(a=>$"{a.Name}: {a.FrameCount}, {a.FramesPerSecond}"));
        using var scene=BotwActorScene.Load(actor);
        File.WriteAllLines(Path.Combine(output,"native-animations.txt"),scene.Animations.Select(a=>$"{a.Name}: {a.FrameCount}"));
        Console.WriteLine("WARNINGS "+string.Join("; ",scene.Resources.Warnings));
        var layers=((IEnumerable)typeof(BotwActorScene).GetField("_layers",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(scene)!).Cast<object>().ToArray();
        var layer=layers.Single(l=>((HkclPreviewSimulator)l.GetType().GetProperty("Solver")!.GetValue(l)!).WindProfile?.Cloth.Name.Contains("Head_Fin")==true);
        var sourceData=(ParticlePreviewData)layer.GetType().GetProperty("Source")!.GetValue(layer)!;
        var solver=(HkclPreviewSimulator)layer.GetType().GetProperty("Solver")!.GetValue(layer)!;
        File.WriteAllText(Path.Combine(output,"fin-bound.json"),JsonSerializer.Serialize(sourceData,Json));
        var boneNames=sourceData.Bones.ToDictionary(b=>b.Index,b=>b.Name);
        foreach(var collider in sourceData.Colliders)Console.WriteLine($"COLLIDER bit {collider.CollisionBit} bone {boneNames.GetValueOrDefault(collider.BoneIndex)} {collider.Kind} {collider.Start} -> {collider.End} radius {collider.Radius}/{collider.EndRadius}");
        float restConflict=0;
        foreach(var range in sourceData.LocalRanges)
        {
            var p=sourceData.Particles.Single(p=>p.Index==range.ParticleIndex);
            foreach(var c in sourceData.Colliders.Where(c=>(p.CollisionMask&(1u<<c.CollisionBit))!=0))
                restConflict=Math.Max(restConflict,p.Radius-CapsuleProfile.Create(c).SignedDistance(p.Position,Vector3.UnitX,out _)-range.MaximumDistance);
        }
        Console.WriteLine("REST reference conflict="+restConflict);
        var selected=clips.Where(a=>a.Name=="Squat_Move_Walk" || a.Name.Equals("Wait",StringComparison.OrdinalIgnoreCase) || a.Name.Equals("Nml_Wait",StringComparison.OrdinalIgnoreCase) || a.Name.Contains("Swim_Move")).Take(8).ToArray();
        var references=new List<object>();
        var candidates=new Dictionary<string,float>();
        foreach(var clip in selected.Where(c=>c.Name is "Squat_Move_Walk" or "Swim_Move_Dash" or "Swim_Move_Fast_F"))
        {
            var conflicts=new float[181];var clearances=new float[181];
            for(double frame=0;frame<clip.FrameCount;frame+=.5)
            {
                scene.Update(clip,frame,false,0,true);
                var deltas=(Dictionary<int,Matrix4x4>)typeof(HkclPreviewSimulator).GetField("_inputBoneDeltas",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(solver)!;
                var root=scene.CurrentModel.Bones.Single(b=>b.Name=="Head_Fin_1");var colliders=solver.GetColliderPoses();
                for(int degrees=-90;degrees<=90;degrees++)
                {
                    var rotate=Matrix4x4.CreateTranslation(-root.Position)*Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(root.AxisZ),degrees*MathF.PI/180)*Matrix4x4.CreateTranslation(root.Position);
                    foreach(var range in sourceData.LocalRanges)
                    {
                        var p=sourceData.Particles.Single(p=>p.Index==range.ParticleIndex);var weights=range.ReferenceBoneWeights;float total=weights.Sum(w=>w.Weight);if(total<=0)continue;
                        var center=weights.Aggregate(Vector3.Zero,(v,w)=>v+Vector3.Transform(w.ReferencePosition??p.Position,deltas.GetValueOrDefault(w.BoneIndex,Matrix4x4.Identity)*(boneNames[w.BoneIndex].StartsWith("Head_Fin_")?rotate:Matrix4x4.Identity))*w.Weight)/total;
                        foreach(var c in sourceData.Colliders.Where(c=>c.CollisionBit is >=0 and <32 && (p.CollisionMask&(1u<<c.CollisionBit))!=0))
                        {
                            float penetration=p.Radius-CapsuleProfile.Create(colliders[c.Index]).SignedDistance(center,Vector3.UnitX,out _);
                            float conflict=penetration-range.MaximumDistance;
                            conflicts[degrees+90]=Math.Max(conflicts[degrees+90],conflict);
                            clearances[degrees+90]=Math.Max(clearances[degrees+90],penetration);
                        }
                    }
                }
            }
            var feasible=Enumerable.Range(-90,181).Where(d=>conflicts[d+90]<1e-5).OrderBy(Math.Abs).ToArray();
            var clear=Enumerable.Range(-90,181).Where(d=>clearances[d+90]<1e-5).OrderBy(Math.Abs).ToArray();
            Console.WriteLine($"REFERENCE {clip.Name}: zeroAngleConflict={conflicts[90]}, smallestFeasibleRootZ={(feasible.Length>0?feasible[0].ToString():"none")}");
            Console.WriteLine($"CLEAR {clip.Name}: smallestClearRootZ={(clear.Length>0?clear[0].ToString():"none")}");
            if(clear.Length>0)candidates[clip.Name]=clear[0];
            references.Add(new{clip.Name,conflicts,feasible,clearances,clear});
        }
        File.WriteAllText(Path.Combine(output,"reference-pose-sweep.json"),JsonSerializer.Serialize(references,Json));
        var results=new List<object>();
        foreach(var clip in selected)
        {
            var driven=solver.DrivenBoneIndices.Select(i=>boneNames[i]).ToArray();
            Console.WriteLine($"CLIP {clip.Name} {clip.FrameCount} frames; cloth tracks: {string.Join(",",clip.BoneNames.Intersect(driven))}");
            Console.WriteLine("FIN TRACKS "+string.Join(",",clip.BoneNames.Where(n=>n.Contains("Head_Fin"))));
            scene.Update(clip,0,false,0,true);
            float maxJump=0,maxRangeConflict=0,maxPenetration=0;int conflictCount=0;var previous=solver.GetPositions();var samples=new List<object>();object? worst=null;
            for(int step=0;step<Math.Min(600,clip.FrameCount*4);step++)
            {
                double frame=(step*.5)%clip.FrameCount;scene.Update(clip,frame,true,1f/60,step==0);
                var positions=solver.GetPositions();var colliders=solver.GetColliderPoses();
                var deltas=(Dictionary<int,Matrix4x4>)typeof(HkclPreviewSimulator).GetField("_inputBoneDeltas",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(solver)!;
                foreach(var p in sourceData.Particles.Where(p=>!p.Fixed))
                {
                    if(step>0)maxJump=Math.Max(maxJump,Vector3.Distance(positions[p.Index],previous[p.Index]));
                    foreach(var c in sourceData.Colliders.Where(c=>c.CollisionBit is >=0 and <32 && (p.CollisionMask & (1u<<c.CollisionBit))!=0 && c.Kind is ColliderPreviewKind.Capsule or ColliderPreviewKind.TaperedCapsule or ColliderPreviewKind.Sphere))
                    {
                        var profile=CapsuleProfile.Create(colliders[c.Index]);
                        maxPenetration=Math.Max(maxPenetration,p.Radius-profile.SignedDistance(positions[p.Index],Vector3.UnitX,out _));
                        foreach(var range in sourceData.LocalRanges.Where(r=>r.ParticleIndex==p.Index && r.ReferenceBoneWeights.Count>0))
                        {
                            float sum=range.ReferenceBoneWeights.Sum(w=>w.Weight);if(sum<=0)continue;
                            var center=range.ReferenceBoneWeights.Aggregate(Vector3.Zero,(v,w)=>v+Vector3.Transform(w.ReferencePosition??p.Position,deltas.GetValueOrDefault(w.BoneIndex,Matrix4x4.Identity))*w.Weight)/sum;
                            float conflict=p.Radius-profile.SignedDistance(center,Vector3.UnitX,out _)-range.MaximumDistance;
                            if(conflict>1e-5){conflictCount++;if(conflict>maxRangeConflict){maxRangeConflict=conflict;worst=new{frame,particle=p.Index,collider=c.Name,bone=boneNames[c.BoneIndex],center,range.MaximumDistance,conflict};}}
                        }
                    }
                }
                if(step%10==0)samples.Add(new{frame,positions,colliders});previous=positions;
            }
            Console.WriteLine($"RESULT {clip.Name}: maxJump={maxJump} penetration={maxPenetration} infeasibleRange={maxRangeConflict} conflictCount={conflictCount} resets={solver.NumericalResetCount}");
            Console.WriteLine("WORST "+JsonSerializer.Serialize(worst));
            results.Add(new{clip.Name,maxJump,maxPenetration,maxRangeConflict,conflictCount,worst,samples});
        }
        File.WriteAllText(Path.Combine(output,"motion.json"),JsonSerializer.Serialize(results,Json));
        var candidateResults = new List<object>();
        foreach(var clip in selected.Where(c=>candidates.ContainsKey(c.Name)))
        {
            var inputs=new List<Dictionary<string,VisualBoneOverride>>();
            for(double frame=0;frame<clip.FrameCount;frame+=.5)
            {
                scene.Update(clip,frame,false,0,true);
                var root=scene.CurrentModel.Bones.Single(b=>b.Name=="Head_Fin_1");
                var transformed=Matrix4x4.CreateRotationZ(candidates[clip.Name]*MathF.PI/180)*root.WorldMatrix;
                Matrix4x4.Decompose(transformed,out var scale,out var rotation,out var position);
                inputs.Add(new(){[root.Name]=new(root.Name,position,rotation,scale)});
            }
            foreach(bool corrected in new[]{false,true})
            {
                float maximumJump=0,maximumPenetration=0;var previous=solver.GetPositions();
                for(int step=0;step<inputs.Count*4;step++)
                {
                    int i=step%inputs.Count;scene.Update(clip,i*.5,true,1f/60,step==0,corrected?inputs[i]:null);
                    var positions=solver.GetPositions();var colliders=solver.GetColliderPoses();
                    foreach(var p in sourceData.Particles.Where(p=>!p.Fixed))
                    {
                        if(step>0 && i>0)maximumJump=Math.Max(maximumJump,Vector3.Distance(positions[p.Index],previous[p.Index]));
                        foreach(var c in sourceData.Colliders.Where(c=>(p.CollisionMask&(1u<<c.CollisionBit))!=0))maximumPenetration=Math.Max(maximumPenetration,p.Radius-CapsuleProfile.Create(colliders[c.Index]).SignedDistance(positions[p.Index],Vector3.UnitX,out _));
                    }
                    previous=positions;
                }
                Console.WriteLine($"CANDIDATE {clip.Name} corrected={corrected} angle={candidates[clip.Name]} noLoopJump={maximumJump} penetration={maximumPenetration}");
                candidateResults.Add(new { clip.Name, corrected, rootLocalZDegrees=candidates[clip.Name], maximumJump, maximumPenetration });
            }
        }
        bool unchanged = actorHash == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(actor))) &&
            animationHash == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(animationFile)));
        File.WriteAllText(Path.Combine(output,"study-summary.json"), JsonSerializer.Serialize(new
        {
            actor, actorHash, animationFile, animationHash, sourceFilesUnchanged=unchanged,
            scope="Original dump NPC rig with supplied player animations; not a capture of native game simulation.",
            limitations=new[] {
                "The actual player replacement rig and its Dummy-bone mappings have not been verified.",
                "Reference-range feasibility is necessary, not sufficient, for the complete cloth constraints.",
                "Candidate angles are experimental reference-pose tests, not validated game patches.",
                "Particle clearance does not prove that the complete rendered fin mesh cannot intersect the body."
            },
            restConflict, candidateResults
        }, Json));
        if (!unchanged) throw new InvalidOperationException("Input files changed during the study.");
    }
}
