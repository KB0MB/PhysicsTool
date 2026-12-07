using System.Collections;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using HKCLTool;

internal static class ZoraFinSquat
{
    internal static void Run(string actor,string animationFile,string output)
    {
        Directory.CreateDirectory(output);
        var document=new ToolboxBfresDocument(File.ReadAllBytes(animationFile),animationFile);
        if(document.IsSwitch)throw new NotSupportedException("This diagnostic expects the supplied Wii U animation.");
        var native=(Syroot.NintenTools.Bfres.SkeletalAnim)document.SkeletalAnimations.Single(a=>(string)a.Name=="Squat_Move_Walk");
        var originals=document.SkeletalAnimations.Select(a=>new ToolboxActorAnimation(a,animationFile)).ToDictionary(a=>a.Name);
        var original=new ToolboxActorAnimation(native,animationFile);
        if(original.BoneNames.Any(n=>n.StartsWith("Head_Fin_")))throw new InvalidOperationException("Do not replace existing fin animation.");
        using var scene=BotwActorScene.Load(actor);
        var layers=((IEnumerable)typeof(BotwActorScene).GetField("_layers",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(scene)!).Cast<object>();
        var layer=layers.Single(l=>((HkclPreviewSimulator)l.GetType().GetProperty("Solver")!.GetValue(l)!).WindProfile?.Cloth.Name.Contains("Head_Fin")==true);
        var data=(ParticlePreviewData)layer.GetType().GetProperty("Source")!.GetValue(layer)!;
        var solver=(HkclPreviewSimulator)layer.GetType().GetProperty("Solver")!.GetValue(layer)!;
        var field=typeof(HkclPreviewSimulator).GetField("_inputBoneDeltas",BindingFlags.NonPublic|BindingFlags.Instance)!;
        var finIndices=data.Bones.Where(b=>b.Name.StartsWith("Head_Fin_")).Select(b=>b.Index).ToHashSet();
        var inputs=new List<(Matrix4x4 Root,Dictionary<int,Matrix4x4> Deltas,Dictionary<int,CapsuleProfile> Colliders)>();
        for(double frame=0;frame<=original.FrameCount;frame+=.25)
        {
            scene.Update(original,frame,false,0,true);
            inputs.Add((scene.CurrentModel.Bones.Single(b=>b.Name=="Head_Fin_1").WorldMatrix,
                new((Dictionary<int,Matrix4x4>)field.GetValue(solver)!),
                solver.GetColliderPoses().ToDictionary(p=>p.Key,p=>CapsuleProfile.Create(p.Value))));
        }
        float Clearance(float angle)
        {
            float minimum=float.MaxValue;
            foreach(var input in inputs)
            {
                Matrix4x4.Invert(input.Root,out var inverse);
                var correction=inverse*Matrix4x4.CreateRotationZ(angle)*input.Root;
                foreach(var range in data.LocalRanges)
                {
                    var p=data.Particles.Single(p=>p.Index==range.ParticleIndex);
                    if(p.Fixed)continue;
                    float total=range.ReferenceBoneWeights.Sum(w=>w.Weight);
                    if(total<=0)throw new InvalidOperationException("Missing authored reference weights.");
                    var center=range.ReferenceBoneWeights.Aggregate(Vector3.Zero,(v,w)=>v+Vector3.Transform(w.ReferencePosition??p.Position,input.Deltas[w.BoneIndex]*(finIndices.Contains(w.BoneIndex)?correction:Matrix4x4.Identity))*w.Weight)/total;
                    foreach(var c in data.Colliders.Where(c=>c.CollisionBit>=0&&c.CollisionBit<32&&(p.CollisionMask&(1u<<c.CollisionBit))!=0))
                        minimum=Math.Min(minimum,input.Colliders[c.Index].SignedDistance(center,Vector3.UnitX,out _)-p.Radius);
                }
            }
            return minimum;
        }
        // Find the least root rotation with clear reference vertices over the
        // complete clip. This edits the pose, never the authored constraints.
        float chosen=float.NaN;
        foreach(int sign in new[]{1,-1})
        for(int degrees=1;degrees<=90;degrees++)
        {
            float high=degrees*MathF.PI/180,low=(degrees-1)*MathF.PI/180;
            if(Clearance(sign*high)<1e-5f)continue;
            for(int iteration=0;iteration<20;iteration++)
            {
                float mid=(low+high)*.5f;
                if(Clearance(sign*mid)>=1e-5f)high=mid;else low=mid;
            }
            if(!float.IsFinite(chosen)||high<Math.Abs(chosen))chosen=sign*high;
            break;
        }
        if(!float.IsFinite(chosen))throw new InvalidOperationException("No collision-free fin root correction found.");
        var rest=scene.RestModel.Bones.Single(b=>b.Name=="Head_Fin_1");
        var parent=scene.RestModel.Bones.Single(b=>b.Index==rest.ParentIndex);
        Matrix4x4.Invert(parent.WorldMatrix,out var parentInverse);
        var local=Matrix4x4.CreateRotationZ(chosen)*rest.WorldMatrix*parentInverse;
        if(Math.Abs(local.M13)+Math.Abs(local.M23)+Math.Abs(local.M31)+Math.Abs(local.M32)>1e-4f)
            throw new InvalidOperationException("Expected planar Mipha fin root.");
        var track=new Syroot.NintenTools.Bfres.BoneAnim { Name="Head_Fin_1", FlagsBase=Syroot.NintenTools.Bfres.BoneAnimFlagsBase.Rotate,
            BaseData=new(){Rotate=new(0,0,MathF.Atan2(local.M12,local.M11),1)} };
        native.BoneAnims.Add(track);
        native.BindIndices=native.BindIndices.Concat(new[]{ushort.MaxValue}).ToArray();
        string path=Path.Combine(output,"Squat_Move_Walk.bfska");
        native.Export(path,(Syroot.NintenTools.Bfres.ResFile)document.Resource);
        var corrected=PhysicsTool.Core.IconBfska.Load(File.ReadAllBytes(path));
        float bodyError=0,rootError=0;
        for(double frame=0;frame<=original.FrameCount;frame+=.25)
        {
            var before=scene.Update(original,frame,false,0,true).Bones.ToDictionary(b=>b.Name);
            var after=scene.Update(corrected,frame,false,0,true).Bones;
            foreach(var bone in after.Where(b=>!b.Name.StartsWith("Head_Fin_")))
            {
                bodyError=Math.Max(bodyError,Vector3.Distance(bone.Position,before[bone.Name].Position));
                if(Math.Abs(Quaternion.Dot(bone.Rotation,before[bone.Name].Rotation))<.99999f)throw new Exception("Body rotation changed.");
            }
            var expected=Matrix4x4.CreateRotationZ(chosen)*before[rest.Name].WorldMatrix;
            var actual=after.Single(b=>b.Name==rest.Name).WorldMatrix;
            foreach(var p in new[]{Vector3.Zero,Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ})rootError=Math.Max(rootError,Vector3.Distance(Vector3.Transform(p,expected),Vector3.Transform(p,actual)));
        }
        if(bodyError>1e-5f||rootError>1e-4f)throw new Exception($"Round-trip pose mismatch: body={bodyError}, fin={rootError}");
        var comparisons=new List<object>();
        foreach(var clip in new[]{original,corrected})
        {
            float rangeError=0,penetration=0,linkError=0,jump=0;
            Dictionary<int,Vector3>? previous=null;
            for(int step=0;step<original.FrameCount*2*12;step++)
            {
                double frame=step*.5%original.FrameCount;
                scene.Update(clip,frame,true,1f/60,step==0);
                var deltas=(Dictionary<int,Matrix4x4>)field.GetValue(solver)!;
                var positions=solver.GetPositions();
                var colliders=solver.GetColliderPoses().ToDictionary(p=>p.Key,p=>CapsuleProfile.Create(p.Value));
                foreach(var range in data.LocalRanges)
                {
                    var p=data.Particles.Single(p=>p.Index==range.ParticleIndex);if(p.Fixed)continue;
                    float total=range.ReferenceBoneWeights.Sum(w=>w.Weight);
                    var center=range.ReferenceBoneWeights.Aggregate(Vector3.Zero,(v,w)=>v+Vector3.Transform(w.ReferencePosition??p.Position,deltas[w.BoneIndex])*w.Weight)/total;
                    rangeError=Math.Max(rangeError,Vector3.Distance(center,positions[p.Index])-range.MaximumDistance);
                    if(previous!=null&&frame>0)jump=Math.Max(jump,Vector3.Distance(previous[p.Index],positions[p.Index]));
                    foreach(var c in data.Colliders.Where(c=>c.CollisionBit>=0&&c.CollisionBit<32&&(p.CollisionMask&(1u<<c.CollisionBit))!=0))
                        penetration=Math.Max(penetration,p.Radius-colliders[c.Index].SignedDistance(positions[p.Index],Vector3.UnitX,out _));
                }
                foreach(var link in data.Links.Where(l=>l.Kind=="hclStandardLinkConstraintSet"&&l.RestLength.HasValue))
                    linkError=Math.Max(linkError,Math.Abs(Vector3.Distance(positions[link.ParticleA],positions[link.ParticleB])-link.RestLength!.Value));
                if(positions.Values.Any(p=>!float.IsFinite(p.LengthSquared())))throw new Exception("Nonfinite squat particle.");
                previous=new(positions);
            }
            if(solver.NumericalResetCount!=0)throw new Exception("Squat simulation reset.");
            comparisons.Add(new{corrected=ReferenceEquals(clip,corrected),maximumRangeViolation=rangeError,maximumColliderPenetration=penetration,maximumStandardLinkError=linkError,maximumNonLoopStep=jump});
            Console.WriteLine($"SQUAT corrected={ReferenceEquals(clip,corrected)} range={rangeError} collision={penetration} link={linkError} jump={jump}");
        }
        string resourcePath=Path.Combine(output,"Player_Animation.sbfres");
        using(var stream=new MemoryStream())
        {
            ((Syroot.NintenTools.Bfres.ResFile)document.Resource).Save(stream,true);
            File.WriteAllBytes(resourcePath,BotwYaz0.Encode(stream.ToArray()));
        }
        var reloaded=new ToolboxBfresDocument(File.ReadAllBytes(resourcePath),resourcePath);
        var roundTrip=reloaded.SkeletalAnimations.Select(a=>new ToolboxActorAnimation(a,resourcePath)).ToDictionary(a=>a.Name);
        if(!originals.Keys.Order().SequenceEqual(roundTrip.Keys.Order()))throw new Exception("Animation list changed.");
        foreach(var pair in originals)
        {
            var next=roundTrip[pair.Key];
            if(next.FrameCount!=pair.Value.FrameCount)throw new Exception("Clip duration changed.");
            foreach(string bone in pair.Value.BoneNames)
            foreach(double frame in new[]{0d,pair.Value.FrameCount*.5,pair.Value.FrameCount-1d})
            {
                var p0=Vector3.Zero;var p1=p0;var r0=new Vector4(0,0,0,1);var r1=r0;var s0=Vector3.One;var s1=s0;bool e0=true,e1=true;
                pair.Value.Sample(bone,frame,ref p0,ref r0,ref s0,ref e0);
                next.Sample(bone,frame,ref p1,ref r1,ref s1,ref e1);
                if(Vector3.Distance(p0,p1)>1e-5f||Vector4.Distance(r0,r1)>1e-5f||Vector3.Distance(s0,s1)>1e-5f||e0!=e1)
                    throw new Exception($"An existing animation track changed: {pair.Key}/{bone}");
            }
        }
        File.WriteAllText(Path.Combine(output,"candidate.json"),JsonSerializer.Serialize(new{chosenDegrees=chosen*180/MathF.PI,minimumReferenceClearance=Clearance(chosen),bodyError,rootError,preservedAnimationCount=originals.Count,comparisons,status="Separate animation candidate; in-game validation required; no cloth parameters changed."},new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine($"PASS squat candidate: {chosen*180/MathF.PI} degrees, reference clearance {Clearance(chosen)}, body error {bodyError}, root error {rootError}");
    }
}
