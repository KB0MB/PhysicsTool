using HKCLTool;
using PhysicsTool.Core;
using SkiaSharp;
using System.Runtime.InteropServices;

internal static class ShrineTextureChecks
{
    internal static void Audit(string root,string output,IEnumerable<string> scenes)
    {
        Directory.CreateDirectory(output);
        foreach(var scene in scenes) {
            var file=Path.Combine(root,"Banc",scene+"_Static.bcett.byml.zs");
            if(!File.Exists(file))file=file.Replace("_Static.bcett","_Dynamic.bcett");
            var assets=ShrineSceneAssets.Load(file,root);
            var warnings=assets.Warnings.Distinct().Order().ToArray();
            File.WriteAllLines(Path.Combine(output,scene.Replace('/','_')+".txt"),warnings);
            Console.WriteLine($"{scene}: {assets.RenderedActors} modeled actors, {assets.Model.TriangleCount} triangles; {warnings.Length} notices.");
        }
    }
    internal static void CheckFormatVariants(string root)
    {
        CheckAstcFootprint(0x105, 0x7f43, 5, 4);
        CheckAstcFootprint(0x102, 0x7f94, 10, 5);
        int total=0,checkedTextures=0;
        var tags=new HashSet<ushort>(); var failures=new List<string>();
        byte[] header=new byte[80];
        foreach(var file in Directory.EnumerateFiles(Path.Combine(root,"TexToGo"),"*.txtg"))
        {
            using var stream=File.OpenRead(file); stream.ReadExactly(header); total++;
            var format=System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(60));
            if(format is not (0x106 or 0x107 or 0x10A or 0x10C or 0x305 or 0x609 or 0x709 or 0xA0A or 0xB0B or 0xC0C))continue;
            tags.Add(format);
            var name=Path.GetFileNameWithoutExtension(file);
            try {
                var data=File.ReadAllBytes(file);
                int layers=System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(12));
                for(int i=0;i<layers;i++) {
                    var t=TexToGoTexture.Decode(data,name,i);
                    if(t.Pixels.Length!=4*t.Width*t.Height)throw new InvalidDataException("Invalid decoded image");
                }
            } catch(Exception ex) when(ex is not OutOfMemoryException) { failures.Add(name+": "+ex.Message); }
            checkedTextures++;
        }
        if(failures.Count!=0)throw new InvalidDataException(string.Join("\n",failures));
        Console.WriteLine($"PASS scanned {total:N0} native TXTG headers; decoded all surfaces of {checkedTextures} textures across {tags.Count} newly supported formats.");
    }
    internal static void Run(string root, string output)
    {
        Directory.CreateDirectory(output);
        foreach (string name in new[] { "CmnTex_BakeDefault", "Mt_WarpHole_00_Gn4", "TBox_Zonau_Stone_Emm" })
        {
            var bytes = BphscDocument.ReadResource(Path.Combine(root, "TexToGo", name + ".bntx.zs"), [root]);
            Save(TexToGoTexture.DecodeBntx(bytes, name), output, name);
        }
        foreach (string name in new[] { "Etc_DgnObjRopeWireA_A_Alb", "DgnObj_Small_BoxPartsFloor_X_Alb" })
        {
            var bytes = File.ReadAllBytes(Path.Combine(root, "TexToGo", name + ".txtg"));
            var decoded = TexToGoTexture.Decode(bytes, name);
            Save(decoded, output, name);
            // The native surface footprint and visual reference identify 4x4 blocks.
            bytes[60] = 1;
            if (!decoded.Pixels.SequenceEqual(TexToGoTexture.Decode(bytes, name).Pixels)) throw new Exception("ASTC variant was decoded with the wrong block size");
        }
        foreach (string name in new[] { "DgnObj_SkyAntiZonau_B_Gn1", "DgnObj_Small_Black02_Alb" })
        {
            var bytes = File.ReadAllBytes(Path.Combine(root, "TexToGo", name + ".txtg"));
            var decoded = TexToGoTexture.Decode(bytes, name);
            bytes[60] = bytes[61] == 7 ? (byte)7 : (byte)6;
            if (!decoded.Pixels.SequenceEqual(TexToGoTexture.Decode(bytes, name).Pixels)) throw new Exception("BC format variant mismatch");
            Save(decoded, output, name);
        }
        foreach (var name in new[]{"Bokoblin_Red_Eye_Spm","FldObj_MinusFieldCheckPointEmissiveDevicePattern_A_01_Emm","Carp_Eye_Alb","Stone_HyrianLetter_A_Alb","ForReplace_Lumberjack"})
        {
            var texture=TexToGoTexture.Decode(File.ReadAllBytes(Path.Combine(root,"TexToGo",name+".txtg")),name);
            if(name=="Bokoblin_Red_Eye_Spm" && texture.Pixels[0]!=128)throw new Exception("Wrong ASTC constant block");
            if(name=="ForReplace_Lumberjack" && Enumerable.Range(0,texture.Width*texture.Height).Any(i=>
                texture.Pixels[4*i]!=(i<texture.Width ? 255 : 0) || texture.Pixels[4*i+3]!=255))throw new Exception("R8 mask layout or channel swizzle changed");
            Save(texture,output,name);
        }
        foreach (var name in new[]{"Rock_WallPainting_7_Alb","Rock_WallPainting_7_Nrm"})
        {
            var texture = TexToGoTexture.Decode(File.ReadAllBytes(Path.Combine(root,"TexToGo",name+".txtg")),name);
            if (texture.Width!=3686 || texture.Height!=1843 || texture.Pixels.Length!=texture.Width*texture.Height*4)
                throw new Exception("Wrong preview mip for the opening mural: "+name);
        }
        foreach (var suffix in new[]{"","_Far"})
        {
            var name = "FldObj_CliffWhiteWaterFall_A_01"+suffix;
            var model = ShrineSceneAssets.LoadModel(Path.Combine(root,"Pack","Actor",name+".pack.zs"),root,new(),new(),default);
            if (!model.Meshes.Any(m => m.Material.Totk?.Textures.Any(t=>t!=null)==true || m.Texture!=null))
                throw new Exception("Unrecognized optional FMAA parameter hid the waterfall: "+name);
        }
        const string floorSwitch = "FldObj_AncientPillarSwitch_A_01";
        var warnings = new List<string>();
        var switchModel = ShrineSceneAssets.LoadModel(Path.Combine(root,"Pack","Actor",floorSwitch+".pack.zs"), root, new(), warnings, default);
        if (!switchModel.Meshes.Any(m => m.Texture != null || m.Material.Totk?.Textures.Any(t => t != null) == true))
            throw new Exception("Empty optional animation reference hid the textured Ancient Pillar switch.");
        Console.WriteLine("PASS: standalone BNTX, ASTC, BC1, R8 and textured actors with no animation reference.");
    }

    private static void CheckAstcFootprint(ushort tag,ushort layout,int blockWidth,int blockHeight)
    {
        // Two constant-color blocks on the first Tegra GOB row, at byte offsets 0 and 32.
        var tiled = new byte[512];
        byte[] red = Convert.FromHexString("FCFDFFFFFFFFFFFFFFFF00000000FFFF");
        byte[] green = Convert.FromHexString("FCFDFFFFFFFFFFFF0000FFFF0000FFFF");
        red.CopyTo(tiled,0); green.CopyTo(tiled,32);
        using var encoder = new ZstdSharp.Compressor();
        byte[] frame = encoder.Wrap(tiled).ToArray();
        var data = new byte[92+frame.Length];
        void U16(int pos,int value) => System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(pos),checked((ushort)value));
        U16(0,80); U16(2,0x11); "6PK0"u8.CopyTo(data.AsSpan(4));
        U16(8,2*blockWidth); U16(10,blockHeight); U16(12,1); data[14]=1;
        data[25]=1; data[26]=2; data[27]=3; U16(60,tag); U16(68,layout);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(84),frame.Length);
        frame.CopyTo(data,92);
        var texture=TexToGoTexture.Decode(data,"test");
        for (int y=0;y<blockHeight;y++) for (int x=0;x<2*blockWidth;x++)
        {
            int i=(texture.Width*y+x)*4;
            if (texture.Pixels[i]!=(x<blockWidth?255:0) || texture.Pixels[i+1]!=(x<blockWidth?0:255))
                throw new Exception($"Wrong ASTC {blockWidth}x{blockHeight} block at {x},{y}");
        }
    }

    private static void Save(VisualModelTexture texture, string output, string name)
    {
        if (texture.Pixels.Length != texture.Width * texture.Height * 4) throw new Exception("Decoded pixel size mismatch");
        using var bitmap = new SKBitmap(texture.Width, texture.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        Marshal.Copy(texture.Pixels, 0, bitmap.GetPixels(), texture.Pixels.Length);
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(output, name + ".png"), png.ToArray());
    }
}
