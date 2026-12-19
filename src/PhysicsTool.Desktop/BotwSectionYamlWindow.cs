using Avalonia.Controls;
using BymlLibrary;
using PhysicsTool.Core;

namespace PhysicsTool.Desktop;

internal sealed class BotwSectionYamlWindow(BotwMapSources sources,string section,string dump,string mod)
    : PlacementYamlWindow<BotwMapSource>(section,mod)
{
    internal static string FormatYaml(byte[] bytes) => Byml.FromBinary(BotwMapDocument.Decode(bytes)).ToYaml();
    protected override (BotwMapSource File,string Text)? ReadLayer(string layer) =>
        sources.Section(section,layer) is {} file ? (file,FormatYaml(file.Bytes)) : null;
    protected override string Describe(BotwMapSource file) => file.Entry==null ? file.Path : file.Path+" :: "+file.Entry;
    protected override async Task<BotwMapSource?> WriteLayer(string mod,string layer,BotwMapSource original,string yaml)
    {
        var plan=!BotwMapSources.IsIndoor(section) && BotwMapDocument.CemuMainFieldRoot(mod)!=null ?
            await Task.Run(()=>BotwMapDocument.ExportPackPlan(mod,dump)):null;
        if(plan?.Unreadable==true && !await Dialogs.Confirm(this,"Prepare loose MainField",plan.Message+"\n\n"+plan.Target))return null;
        return await Task.Run(()=>BotwSectionYaml.Save(dump,mod,section,layer,original,yaml,plan));
    }
}
