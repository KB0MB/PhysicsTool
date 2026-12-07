using Avalonia.Controls;
using HKCLTool;

namespace PhysicsTool.Desktop;

public sealed partial class MainWindow
{
    private Button _playerArmor = null!;

    private async Task ShowPlayerArmor()
    {
        if (_actorScene?.WeaponCatalog == null) return;
        await new PlayerArmorWindow(_actorScene.ArmorCatalog, _actorScene.EquippedArmor, SwapPlayerArmorAsync,
            _actorScene.WeaponCatalog, _actorScene.Weapons, SwapPlayerEquipmentAsync).ShowDialog(this);
    }

    internal Task SwapPlayerArmorAsync(IReadOnlyDictionary<PlayerArmorSlot, string> armor, CancellationToken cancellation) =>
        SwapPlayerEquipmentAsync(armor, _actorScene?.Weapons ?? new(), cancellation);

    internal async Task SwapPlayerEquipmentAsync(IReadOnlyDictionary<PlayerArmorSlot, string> armor,
        IReadOnlyDictionary<PlayerWeaponKind, PlayerWeaponSelection> weapons, CancellationToken cancellation)
    {
        var old = _actorScene;
        if (old?.WeaponCatalog == null || _modelLoading) throw new InvalidOperationException("Equipment is not available while another model is loading.");
        if (old.ArmorCatalog == null && armor.Count != 0) throw new InvalidOperationException("NPC equipment supports weapons only.");
        var request = ++_modelRequest;
        var clipName = ActorAnimation?.Name; var clipResource = ActorAnimation?.ResourceName;
        _actorTimer.Stop(); _modelLoading = true; UpdateModelActions();
        BotwActorScene? replacement = null;
        try
        {
            var progress = new Progress<string>(message => { if (request == _modelRequest) _status.Text = message; });
            var sameArmor = armor.Count == old.EquippedArmor.Count && armor.All(p =>
                old.EquippedArmor.TryGetValue(p.Key, out var current) &&
                old.ArmorCatalog!.VisibleEntry(p.Key, current)?.Name == old.ArmorCatalog.VisibleEntry(p.Key, p.Value)?.Name);
            if (sameArmor)
            {
                await Task.Run(() => old.ChangeWeapons(weapons, progress, cancellation), cancellation);
                _viewport.HiddenMeshes.Clear(); _viewport.Selected.Clear();
                PoseActor(false, 0); UpdateActions();
                _status.Text = "Equipment updated. " + string.Join(" / ", old.Weapons.Values.Select(w => w.Name));
                return;
            }
            replacement = await Task.Run(() => BotwActorScene.Load(old.Resources.SourcePath, old.Resources.Roots,
                progress, cancellation, old.Resources.SourceEntry, armor, weapons), cancellation);
            cancellation.ThrowIfCancellationRequested();
            if (request != _modelRequest || !ReferenceEquals(old, _actorScene)) throw new OperationCanceledException();
            // Prepare the new pose before replacing the currently usable outfit.
            MergeActorAnimations(replacement.Animations, _actorImportedAnimations);
            var clip = replacement.Animations.FirstOrDefault(a => a.Name == clipName && a.ResourceName == clipResource);
            var frame = Math.Clamp(_actorFrame, 0, clip?.FrameCount ?? 0);
            replacement.ConfigureSimulation(SimulationOptions.ApplyTo);
            replacement.Update(clip, frame, _actorSimulating, 0, true);
            _actorScene = replacement; replacement = null; _actorFrame = frame;
            _updatingTimeline = true;
            try
            {
                _animations.ItemsSource = new[] { "Rest pose" }.Concat(_actorScene.Animations.Select(a => a.Name)).ToArray();
                _animations.SelectedIndex = clip == null ? 0 : _actorScene.Animations.IndexOf(clip) + 1;
            }
            finally { _updatingTimeline = false; }
            _viewport.HiddenMeshes.Clear(); _viewport.Selected.Clear();
            _viewport.Data = _actorScene.Overlay; _viewport.SetModelPose(_actorScene.CurrentModel);
            old.Dispose();
            PoseActor(true, 0); UpdateActions();
            _status.Text = $"Player: {_actorScene.ClothCount} cloths, {_actorScene.SupportCount} helper groups. " +
                string.Join(" / ", _actorScene.EquippedArmor.Values.Concat(_actorScene.Weapons.Values.Select(w => w.Name)));
            var physicsWarnings = _actorScene.Resources.Warnings.Where(w => w.StartsWith("Physics ") || w.StartsWith("Cloth ") || w.StartsWith("Missing "));
            if (physicsWarnings.Any()) _status.Text += " " + string.Join(" ", physicsWarnings.Take(2));
        }
        finally
        {
            replacement?.Dispose();
            if (request == _modelRequest)
            {
                _modelLoading = false; UpdateModelActions(); UpdateActorPlayback();
            }
        }
    }
}
