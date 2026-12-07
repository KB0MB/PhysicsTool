using Avalonia.Controls;
using Avalonia.LogicalTree;
using HKCLTool;
using PhysicsTool.Desktop;

internal static class NpcEquipmentChecks
{
    internal static void Run(string[] actors)
    {
        foreach(var actor in actors)
        {
            using var scene=Task.Run(()=>BotwActorScene.Load(actor)).GetAwaiter().GetResult();
            var catalog=scene.WeaponCatalog??throw new Exception("NPC equipment catalog missing.");
            if(scene.ArmorCatalog!=null||scene.EquippedArmor.Count!=0)throw new Exception("NPC acquired player armor.");
            Console.WriteLine("NPC "+scene.Resources.ActorName+" attachments: "+string.Join(',',catalog.AttachmentBones!.Where(n=>n.Contains("Weapon")||n.Contains("Pod"))));
            var window=new PlayerArmorWindow(null,scene.EquippedArmor,(_,_)=>Task.CompletedTask,catalog,scene.Weapons);
            window.Show();
            var tabs=window.GetLogicalDescendants().OfType<TabControl>().Single();
            if(tabs.Items.Count!=1||((TabItem)tabs.Items[0]!).Header?.ToString()!="Weapons")throw new Exception("NPC equipment must contain only Weapons.");
            if(window.GetLogicalDescendants().OfType<ComboBox>().Any(c=>c.Name?.StartsWith("PlayerArmor")==true))throw new Exception("NPC armor controls present.");
            var panel=window.GetLogicalDescendants().OfType<PlayerWeaponsPanel>().Distinct().Single();
            var animations=scene.Animations.ToArray();int particles=scene.Overlay.Particles.Count;
            int equipped=0;
            foreach(var kind in Enum.GetValues<PlayerWeaponKind>())
            {
                var combo=window.GetLogicalDescendants().OfType<ComboBox>().Distinct().Single(c=>c.Name=="PlayerWeapon"+kind);
                var entry=combo.Items.OfType<PlayerWeaponEntry>().FirstOrDefault(e=>e.Name==$"Weapon_{kind}_001")??combo.Items.OfType<PlayerWeaponEntry>().FirstOrDefault();
                if(entry==null)continue;
                panel.Clear();combo.SelectedItem=entry;
                var selection=panel.Selection;
                if(!selection.TryGetValue(kind,out var chosen)||!catalog.CanAttach(kind,chosen.Equipped))throw new Exception("NPC controls selected an unavailable attachment.");
                Task.Run(()=>scene.ChangeWeapons(selection)).GetAwaiter().GetResult();
                foreach(var frame in new[]{0,5,12})
                {
                    scene.Update(scene.Animations.FirstOrDefault(),frame,false,0,frame==0);
                    if(scene.EquipmentAttachments.Values.Any(a=>!catalog.CanAttach(a.Bone)))throw new Exception("NPC accessory references a missing bone.");
                    if(scene.CurrentModel.Meshes.SelectMany(m=>m.Vertices).Any(v=>!float.IsFinite(v)))throw new Exception("Invalid NPC equipment geometry.");
                }
                if(!scene.Animations.SequenceEqual(animations)||scene.Overlay.Particles.Count!=particles)throw new Exception("Weapon swap rebuilt NPC animation/physics.");
                Console.WriteLine($"PASS {scene.Resources.ActorName}: {entry.Name}, {(chosen.Equipped?"drawn":"stowed")}, {scene.EquipmentAttachments.Count} attachments");
                var state=window.GetLogicalDescendants().OfType<ComboBox>().Distinct().Single(c=>c.Name=="PlayerWeaponState"+kind);
                if(catalog.CanAttach(kind,!chosen.Equipped))
                {
                    state.SelectedIndex=chosen.Equipped?0:1;
                    var alternate=panel.Selection;
                    Task.Run(()=>scene.ChangeWeapons(alternate)).GetAwaiter().GetResult();
                    scene.Update(scene.Animations.FirstOrDefault(),5,false,0,true);
                    if(scene.Weapons[kind].Equipped==chosen.Equipped)throw new Exception("NPC drawn/stowed state did not change.");
                    Console.WriteLine($"PASS {scene.Resources.ActorName}: {entry.Name}, alternate attachment state");
                }
                equipped++;
            }
            Task.Run(()=>scene.ChangeWeapons(new Dictionary<PlayerWeaponKind,PlayerWeaponSelection>())).GetAwaiter().GetResult();
            scene.Update(null,0,false,0,true);
            if(scene.EquipmentAttachments.Count!=0||equipped==0)throw new Exception("NPC equipment apply/clear failed.");
            window.Close();
        }
    }
}
