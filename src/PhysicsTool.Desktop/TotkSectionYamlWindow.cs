using PhysicsTool.Core;

namespace PhysicsTool.Desktop;

internal sealed class TotkSectionYamlWindow(string root,TotkMapOverlay? overlay,string mod,ShrineSceneEntry entry,string title)
    : PlacementYamlWindow<TotkSectionYaml.Source>(title,mod,
        ShrineSceneCatalog.Companion(entry.Path,overlay)==null && Path.GetFileName(entry.Path).Contains("_Static.") ? "Static" : "Dynamic")
{
    protected override (TotkSectionYaml.Source File,string Text)? ReadLayer(string layer)
    {
        var current=ModPath.Length==0 ? null : new TotkMapOverlay(root,ModPath);
        return TotkSectionYaml.Read(root,current,entry,layer) is {} file ? (file,TotkSectionYaml.Format(file,root)) : null;
    }
    protected override string Describe(TotkSectionYaml.Source file)=>file.Path;
    protected override async Task<TotkSectionYaml.Source?> WriteLayer(string mod,string layer,TotkSectionYaml.Source original,string yaml)=>
        await Task.Run(()=>TotkSectionYaml.Save(root,new TotkMapOverlay(root,mod),entry,layer,original,yaml));
}
