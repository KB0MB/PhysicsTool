using HKCLTool;
using PhysicsTool.Desktop.Rendering;
using Wii = Syroot.NintenTools.Bfres;

internal static class BotwFieldMaterialChecks
{
    internal static void Run(string[] files)
    {
        var field = BotwShaderSource.Fields.Single(f => f.Name == "mat.texture_array_index0");
        if (!BotwShaderSource.ParameterValues(field, [48]).SequenceEqual(new float[] { 48, 0 }))
            throw new Exception("Scalar terrain layer was lost when uploading a vec2 uniform.");
        var native = new float[] { 17, 2 };
        if (!ReferenceEquals(BotwShaderSource.ParameterValues(field, native), native))
            throw new Exception("Complete native shader parameters must remain unchanged.");
        Console.WriteLine("PASS: scalar terrain array indices and native vector shader parameters.");
        string shader = BotwShaderSource.Build("Material.frag", "#define PT_FIELD_SCENE 1\n", false);
        foreach (string sampler in new[] { "ptReadSceneDepth", "ptReadSceneColor" })
        {
            int start = shader.IndexOf("vec4 " + sampler + "(vec2 uv) {", StringComparison.Ordinal);
            int end = shader.IndexOf('}', start);
            if (!shader[start..end].Contains("uv.y=1.0-uv.y;", StringComparison.Ordinal))
                throw new Exception("Native scene sampling must convert top-left coordinates to OpenGL coordinates.");
        }
        Console.WriteLine("PASS: native scene color and depth use the matching framebuffer orientation.");
        if (!shader.Contains("n*f/(n+(1.0-d)*(f-n))") || !shader.Contains("c.rgb/=max(ptSceneExposure,0.0001)"))
            throw new Exception("Native refraction lost stable depth or inverse preview exposure.");
        foreach (float exposure in new[] { .25f, 1f, 2f })
        foreach (float radiance in new[] { 0f, .02f, .3f, .75f, 1f, 2f })
        {
            double lit=radiance*exposure;
            double mapped=Math.Min(lit,.75)+.25*(1-Math.Exp(-Math.Max(lit-.75,0)*4));
            double recovered=(Math.Min(mapped,.75)-.25*Math.Log(Math.Max(.0001,1-Math.Max(mapped-.75,0)*4)))/exposure;
            // Values beyond the display shoulder saturate; unsaturated refraction must round-trip.
            if (lit < 3 && Math.Abs(recovered-radiance)>1e-8) throw new Exception("Preview refraction exposure does not round-trip.");
        }
        Console.WriteLine("PASS: refraction reverses preview exposure and uses cancellation-resistant depth reconstruction.");
        var vegetation = new BotwPreviewMaterial();
        vegetation.Options["uking_enable_wind_vtx_transform"] = 1;
        vegetation.Options["uking_enable_lumberjack"] = 1;
        foreach (string option in vegetation.Options.Keys)
        {
            if (!BotwShaderSource.Defines(vegetation, true, field: true).Contains($"#define {option} 0\n") ||
                !BotwShaderSource.Defines(vegetation, true).Contains($"#define {option} 1\n"))
                throw new Exception("World-space map plants must not run local-space gameplay deformation; actor previews must retain it.");
        }
        Console.WriteLine("PASS: static map vegetation matches Ice Spear without changing actor shader options.");
        foreach (string file in files)
        {
            if (file.EndsWith(".sbactorpack", StringComparison.OrdinalIgnoreCase))
            {
                var archive = BotwSarcArchive.Parse(File.ReadAllBytes(file));
                foreach (var entry in archive.Entries.Where(e => e.Name.Contains("/AS/") || e.Name.Contains("/ASList/") || e.Name.Contains("/ModelList/")))
                    Console.WriteLine($"PACK {entry.Name}: {string.Join(';', System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(archive.Read(entry).ToArray()), "[ -~]{4,}").Select(m => m.Value))}");
                continue;
            }
            var doc = new ToolboxBfresDocument(File.ReadAllBytes(file));
            if (doc.Resource is not Wii.ResFile resource) continue;
            Console.WriteLine($"RESOURCE {Path.GetFileName(file)} animations: {string.Join(',',resource.ShaderParamAnims.Keys.Concat(resource.ColorAnims.Keys).Concat(resource.TexSrtAnims.Keys))}");
            Console.WriteLine("EXTERNAL " + string.Join(';', resource.ExternalFiles.Keys));
            foreach (var animation in resource.ShaderParamAnims.Values.Concat(resource.ColorAnims.Values).Concat(resource.TexSrtAnims.Values))
            {
                Console.WriteLine($"ANIM {animation.Name} bind={animation.BindModel?.Name} frames={animation.FrameCount} tracks={string.Join(';', animation.ShaderParamMatAnims.Select(m => m.Name + ':' + string.Join(',', m.ParamAnimInfos.Select(p => p.Name))))}");
                foreach (var track in animation.ShaderParamMatAnims)
                foreach (var param in track.ParamAnimInfos)
                    Console.WriteLine($" PARAM {track.Name}/{param.Name}: {string.Join(',', track.Constants.Skip(param.BeginConstant).Take(param.ConstantCount).Select(c => c.AnimDataOffset + "=" + (float)c.Value))}");
            }
            foreach (var model in resource.Models.Values)
            {
                if (model.Name.Contains("WaterFall", StringComparison.Ordinal))
                {
                    var preview = new ToolboxActorModel(doc, model.Name, new(), ToolboxActorAppearance.Read(doc, "", 0, []), []).RestPose;
                    foreach (var mesh in preview.Meshes)
                    {
                        var colors = mesh.Material.Botw?.VertexColors ?? [];
                        Console.WriteLine($"WATER COLORS {mesh.Name}: {colors.Length} alpha {string.Join(',',colors.Select(c=>c.W).Distinct().Order().Take(20))}");
                    }
                }
            foreach (var material in model.Materials.Values)
            {
                Console.WriteLine($"SOURCE {model.Name}/{material.Name} shader={material.ShaderAssign?.ShaderArchiveName} textures={string.Join(',', material.TextureRefs.Select(t=>t.Name))}");
                var state = material.RenderState;
                foreach (var r in material.RenderInfos.Values)
                    Console.WriteLine(" RENDER " + r.Name + "=" + (r.Type == Wii.RenderInfoType.String ? string.Join(';',r.GetValueStrings()) : r.Type == Wii.RenderInfoType.Single ? string.Join(';',r.GetValueSingles()) : string.Join(';',r.GetValueInt32s())));
                var mesh = new VisualModelMesh();
                BotwPreviewMaterial.Apply(material, mesh, new(), null, null);
                if (mesh.Material.Botw is not {} nativeMaterial) continue;
                foreach (var option in nativeMaterial.Options) Console.WriteLine($" OPTION {option.Key}={option.Value}");
                foreach (var parameter in nativeMaterial.Parameters) Console.WriteLine($" VALUE {parameter.Key}={string.Join(';',parameter.Value)}");
                bool expectedBlend = state?.FlagsMode.ToString() is "Translucent" or "Custom";
                if (nativeMaterial.Translucent != expectedBlend)
                    throw new Exception($"{material.Name}: native GX2 blend state was ignored.");
                if (state != null && (nativeMaterial.DepthTest != state.DepthControl.DepthTestEnabled ||
                    nativeMaterial.DepthWrite != state.DepthControl.DepthWriteEnabled || nativeMaterial.DepthFunction != (int)state.DepthControl.DepthFunc))
                    throw new Exception($"{material.Name}: native GX2 depth state was ignored.");
                var clone = nativeMaterial.Clone();
                if (clone.DepthTest != nativeMaterial.DepthTest || clone.DepthWrite != nativeMaterial.DepthWrite || clone.DepthFunction != nativeMaterial.DepthFunction || clone.Priority != nativeMaterial.Priority)
                    throw new Exception("Animated material clones lost native depth state.");
                int expectedPriority = material.RenderInfos.TryGetValue("gsys_priority", out var priorityInfo) ? priorityInfo.GetValueInt32s()[0] : 0;
                if (nativeMaterial.Priority != expectedPriority) throw new Exception("Native material draw priority was lost.");
                Console.WriteLine($"{model.Name}/{material.Name}: mode={state?.FlagsMode}, translucent={nativeMaterial.Translucent}, seal={nativeMaterial.IsSeal}, mainPass={nativeMaterial.MainPass}");
                Console.WriteLine($" STATE depth={state?.DepthControl.DepthTestEnabled}/{state?.DepthControl.DepthWriteEnabled}/{state?.DepthControl.DepthFunc} blend={state?.FlagsBlendMode}/{state?.BlendControl.ColorSourceBlend}/{state?.BlendControl.ColorDestinationBlend}/{state?.BlendControl.ColorCombine} face={nativeMaterial.DisplayFace} offset={state?.PolygonControl.PolygonOffsetFrontEnabled}/{state?.PolygonControl.PolygonOffsetBackEnabled}");
            }
            }
        }
    }
}
